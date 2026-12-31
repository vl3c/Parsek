using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// Manages crew reservation and replacement for deferred vessel spawns.
    /// Reserves crew from committed recording snapshots so they can't be placed
    /// on new craft, hires replacements to keep the available pool constant,
    /// and swaps reserved crew out of the active flight vessel.
    /// </summary>
    internal static partial class CrewReservationManager
    {
        #region Static State

        // Maps reserved kerbal name → replacement kerbal name
        private static Dictionary<string, string> crewReplacements = new Dictionary<string, string>();

        /// <summary>
        /// Read-only access to current replacement mappings. For testing/diagnostics.
        /// </summary>
        internal static IReadOnlyDictionary<string, string> CrewReplacements => crewReplacements;

        #endregion

        #region Public Methods

        /// <summary>
        /// Clean up replacement kerbals for crew in a snapshot.
        /// Call when discarding, recovering, or wiping recordings.
        ///
        /// No rosterStatus changes — reserved kerbals stay at their natural status
        /// (typically Available). The crew dialog greys and refuses them (StockUiCrewDialogDecoration).
        /// </summary>
        public static void UnreserveCrewInSnapshot(ConfigNode snapshot)
        {
            if (snapshot == null)
            {
                ParsekLog.Verbose("CrewReservation", "UnreserveCrewInSnapshot: null snapshot — skipping");
                return;
            }
            var roster = HighLogic.CurrentGame?.CrewRoster;
            if (roster == null)
            {
                ParsekLog.Verbose("CrewReservation", "UnreserveCrewInSnapshot: no crew roster — skipping");
                return;
            }

            using (SuppressionGuard.Crew())
            {
                foreach (ConfigNode partNode in snapshot.GetNodes("PART"))
                {
                    foreach (string name in partNode.GetValues("crew"))
                    {
                        if (!string.IsNullOrEmpty(name))
                            CleanUpReplacement(name, roster, snapshot);
                    }
                }
            }
        }

        /// <summary>
        /// Swap reserved crew out of the active flight vessel, replacing them
        /// with their hired replacements. Prevents the player from recording
        /// with a reserved kerbal again after revert.
        ///
        /// Two passes (bug #277):
        ///   Pass 1: walk active vessel parts and swap any reserved kerbal currently
        ///           in a seat (the legacy path — handles the common in-pod case).
        ///   Pass 2: for any reservation whose original is NOT in the active vessel
        ///           (typically because the kerbal is on a separate EVA vessel), look
        ///           up the recording snapshot that originally seated them, find the
        ///           matching part in the active vessel by persistentId/name, and
        ///           place the stand-in into a free seat there. This catches the
        ///           common scenario where the player EVA'd one of the launch crew
        ///           before merge.
        ///
        /// Seat resolution lives at swap time (not at SetReplacement time) because
        /// SetReplacement runs on every commit/recalculate cycle and would pay the
        /// snapshot-walk cost on hot paths even when no orphan exists. The orphan
        /// pass only runs when the swap actually fails to place every replacement.
        ///
        /// Pass 2 is suppressed when the active vessel is the fresh VAB/SPH rollout
        /// for this scene (<see cref="SceneEntryVesselScope.SceneEntryFreshRolloutVesselPid"/>,
        /// 0 outside a fresh launch). A fresh launch is never a continuation of a
        /// prior recording, so it has no orphaned crew to reclaim, and reclaiming
        /// would mis-seat stand-ins through KSP's craft-stable part persistentId
        /// reuse (see <see cref="ShouldSuppressOrphanPlacementForFreshRollout"/>).
        /// This applies to every call site (flight-ready, chain-commit, tree-commit),
        /// since any of them can fire while the fresh-rollout vessel is still active.
        /// </summary>
        public static int SwapReservedCrewInFlight()
        {
            // Pure-data short-circuit first: cheaper than touching FlightGlobals,
            // and lets unit tests reach this method without triggering the
            // FlightGlobals static cctor (which depends on Unity engine modules).
            // A stand-in held for his own recorded flight is reserved like the kerbal he covers, and
            // so is a kerbal on a saved flight whom nobody covers.
            KerbalsModule kerbals = LedgerOrchestrator.Kerbals;
            IReadOnlyDictionary<string, string> reserved = kerbals != null
                ? kerbals.WithHeldStandIns(crewReplacements) : crewReplacements;
            if (reserved.Count == 0)
            {
                ParsekLog.Verbose("CrewReservation", "SwapReservedCrewInFlight: no crew replacements — skipping");
                return 0;
            }
            Vessel playerShip = FarWatchPlayerVessel.Resolve();
            if (playerShip == null)
            {
                ParsekLog.Verbose("CrewReservation", "SwapReservedCrewInFlight: no active vessel — skipping");
                return 0;
            }

            var roster = HighLogic.CurrentGame?.CrewRoster;
            if (roster == null)
            {
                ParsekLog.Verbose("CrewReservation", "SwapReservedCrewInFlight: no crew roster — skipping");
                return 0;
            }

            // Guard: skip crew swap entirely for Parsek-spawned vessels. Their crew
            // was definitively set by VesselSpawner (RemoveDeadCrewFromSnapshot,
            // RemoveSpecificCrewFromSnapshot for EVA'd crew, UnreserveCrewInSnapshot).
            // Swapping or orphan-placing into a spawned vessel is always wrong — it
            // fills empty seats that are intentionally empty (crew who EVA'd or died).
            // [Phase 3] ERS-routed: spawned-PID set is derived from the Effective
            // Recording Set so NotCommitted / superseded / session-suppressed
            // recordings no longer claim active-vessel spawn attribution.
            // #976-class: an adoption-stamped recording carries SpawnedVesselPersistentId ==
            // its craft-baked VesselPersistentId, which a relaunch of the same craft reuses.
            // So a bare pid match would wrongly classify a fresh relaunch as "Parsek-spawned"
            // and skip the whole swap, leaving reserved crew on the player's new ship. Require
            // the matching adoption-stamped recording to be the SAME launch (guid) as the active
            // vessel; real spawns use a KSP-unique pid and stay pid-only (see ActiveVesselIsParsekSpawned).
            var ers = EffectiveState.ComputeERS();
            var spawnedPids = BuildSpawnedVesselPidSet(ers);
            uint activePid = playerShip.persistentId;
            string activeGuid = playerShip.id != Guid.Empty
                ? playerShip.id.ToString("N")
                : null;
            if (ActiveVesselIsParsekSpawned(ers, activePid, activeGuid))
            {
                ParsekLog.Info("CrewReservation",
                    $"SwapReservedCrewInFlight skipped: active vessel pid={activePid} " +
                    "is a Parsek-spawned vessel (crew already set by spawn path)");
                RemoveReservedEvaVessels(reserved, ers, spawnedPids);
                return 0;
            }

            int swapCount = 0;
            int failCount = 0;
            var swappedOriginals = new HashSet<string>();
            // Pass-1 swaps only: a reserved kerbal the player (or KSP's auto-crew) seated
            // in this craft, taken out of it. That is the event the player did not ask for
            // and has no other way to learn about; Pass 2 fills an EMPTY seat left by an
            // EVA'd original at merge and removes nobody from the player's craft.
            var seatSwaps = new List<KeyValuePair<string, string>>();

            // Pass 1 — legacy path: kerbals currently seated in the active vessel.
            foreach (Part part in playerShip.parts)
            {
                // Iterate a copy because RemoveCrewmember modifies the list
                var crewList = new List<ProtoCrewMember>(part.protoModuleCrew);
                for (int i = 0; i < crewList.Count; i++)
                {
                    ProtoCrewMember original = crewList[i];
                    if (!TryResolveSeatSwap(original.name, crewReplacements, reserved,
                            playerShip.situation == Vessel.Situations.PRELAUNCH, out string replacementName))
                        continue;

                    // Find the replacement in the roster
                    ProtoCrewMember replacement = null;
                    foreach (ProtoCrewMember pcm in roster.Crew)
                    {
                        if (pcm.name == replacementName)
                        {
                            replacement = pcm;
                            break;
                        }
                    }

                    if (replacement == null)
                    {
                        CrewLog($"Cannot swap '{original.name}': replacement '{replacementName}' not in roster");
                        failCount++;
                        continue;
                    }

                    // An Assigned stand-in is already aboard a live vessel —
                    // adding them to this part would seat the same kerbal on
                    // two vessels at once. Dead is permanent. Leave the
                    // reserved original seated instead — same failure handling
                    // as replacement-not-in-roster above. A Missing stand-in is
                    // rescued to Available first (the agreed Missing-rescue
                    // convention; see ClassifyStandInForPlacement).
                    var placementCheck = ClassifyStandInForPlacement(true, replacement.rosterStatus);
                    if (placementCheck == StandInPlacementCheck.SkipAssigned
                        || placementCheck == StandInPlacementCheck.SkipDead)
                    {
                        CrewLog($"Cannot swap '{original.name}': stand-in '{replacementName}' " +
                            $"is {replacement.rosterStatus}" +
                            (placementCheck == StandInPlacementCheck.SkipAssigned
                                ? " (aboard another vessel — placing would duplicate the kerbal)"
                                : " (Dead is permanent)") +
                            " — leaving original seated");
                        failCount++;
                        continue;
                    }
                    if (placementCheck == StandInPlacementCheck.PlaceAfterMissingRescue)
                    {
                        replacement.rosterStatus = ProtoCrewMember.RosterStatus.Available;
                        CrewLog($"Rescued Missing stand-in '{replacementName}' → Available before in-flight swap");
                    }

                    int seatIndex = part.protoModuleCrew.IndexOf(original);
                    if (seatIndex < 0)
                    {
                        CrewLog($"Cannot swap '{original.name}': not found in part crew list");
                        failCount++;
                        continue;
                    }
                    part.RemoveCrewmember(original);
                    part.AddCrewmemberAt(replacement, seatIndex);
                    swapCount++;
                    swappedOriginals.Add(original.name);
                    seatSwaps.Add(new KeyValuePair<string, string>(original.name, replacement.name));
                    CrewLog($"Swapped '{original.name}' → '{replacement.name}' in part '{part.partInfo.title}'");
                }
            }

            // Pass 2 — bug #277 orphan placement: reserved kerbals NOT seated in
            // the active vessel (typically EVA'd before merge). Look up where the
            // recording snapshot originally seated them and place the stand-in there.
            //
            // Suppressed for a fresh-rollout active vessel (VAB/SPH launch): a ship
            // just rolled out is not a continuation or merge of any prior recording,
            // so it has no orphaned crew to reclaim. Running orphan placement here
            // mis-injects stand-ins because KSP reuses craft part persistentIds across
            // relaunches of the same .craft — a brand-new launch's command pod can
            // share the persistentId of an old recording's pod, so the pid-tier
            // matcher seats the stand-in into the fresh vessel the player just crewed.
            // Pass 1 still runs, so a reserved kerbal that KSP auto-assigned onto the
            // fresh launch is swapped for its stand-in as usual.
            int orphanPlaced = 0;
            uint freshRolloutPid = SceneEntryVesselScope.SceneEntryFreshRolloutVesselPid;
            if (ShouldSuppressOrphanPlacementForFreshRollout(activePid, freshRolloutPid))
            {
                ParsekLog.Info("CrewReservation",
                    $"Orphan placement skipped: active vessel pid={activePid} is a fresh-rollout " +
                    "launch (new mission has no orphaned crew to reclaim; avoids craft-pid-reuse " +
                    "stand-in mis-injection)");
            }
            else
            {
                orphanPlaced = PlaceOrphanedReplacements(roster, swappedOriginals,
                    SelectKerbalsKeptOutside(ReadLiveEvaVessels(playerShip), reserved,
                        ers, spawnedPids, Planetarium.GetUniversalTime()));
            }
            swapCount += orphanPlaced;

            if (swapCount > 0)
            {
                playerShip.SpawnCrew();
                GameEvents.onVesselCrewWasModified.Fire(playerShip);
                CrewLog($"Crew swap complete: {swapCount} succeeded" +
                    (failCount > 0 ? $", {failCount} failed" : "") +
                    " — refreshed vessel crew display");
            }
            else if (failCount > 0)
            {
                CrewLog($"Crew swap: 0 succeeded, {failCount} failed");
            }

            // One screen message per swap call that actually took a reserved kerbal out of
            // a seat - an event that changed the craft, never a standing condition, and
            // never on a call that swapped nobody.
            string swapMessage = FormatReservedCrewSwapMessage(seatSwaps);
            if (swapMessage != null)
            {
                ParsekLog.Info("CrewReservation",
                    $"Reserved-crew swap screen message shown: swaps={seatSwaps.Count} text=\"{swapMessage}\"");
                ParsekLog.ScreenMessage(swapMessage, ReservedCrewSwapMessageSeconds);
            }

            RemoveReservedEvaVessels(reserved, ers, spawnedPids);

            return swapCount;
        }

        /// <summary>How long the reserved-crew swap message stays on screen.</summary>
        internal const float ReservedCrewSwapMessageSeconds = 6f;

        /// <summary>
        /// The one-shot screen message for a swap call that took reserved kerbals out of
        /// the active craft's seats, or null when it took none (no message for a no-op).
        /// Worded in the Kerbals window's vocabulary: the kerbal is RESERVED by a committed
        /// flight, and his stand-in takes the seat. Before this message the swap was
        /// silent, so a player who crewed Jebediah in the VAB found Debwig at the launch
        /// pad and nothing said why (the 2026-09-22 review, recommendation 6).
        /// </summary>
        /// <param name="swaps">(reserved original, stand-in) pairs, in seat order.</param>
        internal static string FormatReservedCrewSwapMessage(
            IList<KeyValuePair<string, string>> swaps)
        {
            if (swaps == null || swaps.Count == 0) return null;
            if (swaps.Count == 1)
            {
                return swaps[0].Key + " is reserved by timeline; "
                       + swaps[0].Value + " takes the seat.";
            }
            return swaps.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                   + " kerbals are reserved by timeline; their stand-ins take the seats.";
        }

        /// <summary>
        /// Pure: who takes the seat of the kerbal sitting in it, or false when he stays. A held
        /// owner is swapped wherever the ship is; a held stand-in only on the pad, where the ship
        /// is a new launch (or one put back there by a revert). In flight he is the crew of the
        /// flight that books him, or of one that began before it, and nobody takes his place.
        /// </summary>
        internal static bool TryResolveSeatSwap(
            string seatedName, IReadOnlyDictionary<string, string> replacements,
            IReadOnlyDictionary<string, string> withHeldStandIns, bool onPad, out string replacementName)
        {
            replacementName = null;
            if (string.IsNullOrEmpty(seatedName)) return false;
            if (replacements != null && replacements.TryGetValue(seatedName, out replacementName))
                return true;
            if (withHeldStandIns == null
                || !withHeldStandIns.TryGetValue(seatedName, out string standInCover) || standInCover == null)
                return false;
            if (!onPad)
            {
                CrewLog($"Held stand-in '{seatedName}' stays aboard: the ship is under way " +
                    $"('{standInCover}' covers the seat he stands in)");
                return false;
            }
            replacementName = standInCover;
            return true;
        }

        /// <summary>
        /// Pure decision: suppress Pass-2 orphan crew placement when the active
        /// vessel is the just-rolled-out fresh launch (VAB/SPH). A fresh launch is
        /// never a continuation/merge of a prior recording, so it has no orphaned
        /// reserved crew to reclaim — and reclaiming would mis-seat a stand-in via
        /// KSP's craft-stable part persistentId reuse (a relaunch of the same .craft
        /// reuses the old recording's pod persistentId, which the pid-tier matcher
        /// then false-matches). Returns false when no fresh-rollout pid was captured
        /// (<paramref name="freshRolloutVesselPid"/> == 0), i.e. for merge /
        /// chain-commit / resumed-save call sites where orphan placement is intended.
        ///
        /// Body mirrors <c>ParsekFlight.ShouldSkipCommittedTreeRestoreForFreshLaunch</c>
        /// (same fresh-rollout identity test); kept separate because the two are
        /// distinct decisions that may diverge, and this one lives with the crew
        /// manager rather than the Unity flight controller for direct unit testing.
        /// </summary>
        internal static bool ShouldSuppressOrphanPlacementForFreshRollout(
            uint activeVesselPid, uint freshRolloutVesselPid)
        {
            return activeVesselPid != 0 && activeVesselPid == freshRolloutVesselPid;
        }

        /// <summary>
        /// Bug #277 second pass: for each replacement whose original is NOT in
        /// the active vessel (e.g. because the original is on a separate EVA
        /// vessel that's about to be removed), look up the recording snapshot
        /// that originally seated them and place the stand-in into a matching
        /// part on the active vessel.
        ///
        /// Adds successfully-placed originals to <paramref name="swappedOriginals"/>
        /// so RemoveReservedEvaVessels can proceed cleanly afterwards.
        /// A kerbal of <paramref name="keptOutside"/> (<see cref="SelectKerbalsKeptOutside"/>) keeps
        /// his empty seat: he is outside on his own EVA vessel and can board again.
        /// Returns the number of placements completed.
        ///
        /// `internal` rather than `private` so the in-game integration test
        /// (`Bug277_PlaceOrphanedReplacements_PlacesStandinFromSnapshot`) can
        /// invoke just the orphan-pass without triggering the surrounding
        /// SpawnCrew + RemoveReservedEvaVessels side effects.
        /// </summary>
        internal static int PlaceOrphanedReplacements(
            KerbalRoster roster, HashSet<string> swappedOriginals, ICollection<string> keptOutside = null)
        {
            int placed = 0;
            int orphanCount = 0;

            // Distinct skip/fail counters (per PR #175 review): keep infrastructural
            // failures separated from placement-impossible cases for diagnostics.
            int rescuedFromMissing = 0;
            int skippedDeadOrMissingReplacement = 0;     // Warn: alarming
            int skippedReplacementNotInRoster = 0;       // Warn: alarming
            int skippedAlreadyOnActiveVessel = 0;        // Info: nothing to do, expected sometimes
            int skippedAssignedToOtherVessel = 0;        // Info: stand-in busy on another live vessel — placing would duplicate
            int skippedOriginalStillOnActiveVessel = 0;  // Info: defensive — Pass 1 didn't swap them but they're seated
            int skippedOriginalOutside = 0;              // Info: he is on EVA and keeps his seat
            int skippedSnapshotMiss = 0;                 // Warn: orphan but no snapshot trail
            int skippedNoMatchingPart = 0;               // Warn: snapshot found but no live part

            // Bug #456 telemetry: count how each placement actually resolved the
            // live part — pid-hits vs name-hit fallbacks. A synthetic pid=100000
            // showcase ghost can never pid-match a freshly-launched real vessel
            // (KSP picks a random part pid at spawn), so name-hit fallbacks are
            // the only path for those cases. Surfaces in the summary line so
            // future playtests distinguish pid vs name resolution at a glance.
            int pidHits = 0;
            int nameHitFallbacks = 0;

            // Build the snapshot list once. Use GhostVisualSnapshot (recording-start
            // state) — VesselSnapshot is end-of-recording and would not contain a
            // crew member who EVA'd mid-recording.
            var snapshots = new List<ConfigNode>();
            // [Phase 3] ERS-routed: orphan crew placement walks visible recordings
            // (design §3.4 crew reservations reader). NotCommitted / superseded
            // recordings no longer contribute ghost snapshots.
            var committed = EffectiveState.ComputeERS();
            if (committed != null)
            {
                for (int i = 0; i < committed.Count; i++)
                {
                    var snap = committed[i].GhostVisualSnapshot;
                    if (snap != null) snapshots.Add(snap);
                }
            }

            // Build the active-vessel crew name set ONCE up front (PR #175 review):
            // O(parts × crew) build, then O(1) per orphan lookup, vs the previous
            // O(parts × crew) per orphan. Negligible at small N but cleaner for
            // pathological multi-pod cases.
            var activeVesselCrewNames = BuildActiveVesselCrewNameSet();
            KerbalsModule kerbals = LedgerOrchestrator.Kerbals;

            // Snapshot crew lists may contain stand-in names from earlier
            // recordings (see KerbalsModule.ReverseMapCrewNames). Pass the
            // current crewReplacements as the reverse-map source.
            foreach (var kvp in crewReplacements)
            {
                string originalName = kvp.Key;
                string replacementName = kvp.Value;

                if (swappedOriginals.Contains(originalName))
                    continue;

                orphanCount++;

                // Defensive guard (PR #175 review): a Pass 1 failCount path (e.g.
                // replacement-not-in-roster) leaves the original seated and out of
                // swappedOriginals, so Pass 2 would re-process it and potentially
                // double-place. Check directly against the active-vessel crew set
                // to short-circuit before snapshot scan.
                if (activeVesselCrewNames.Contains(originalName))
                {
                    CrewLog($"Orphan placement: '{originalName}' is still seated on the active vessel — skipping (Pass 1 left it unprocessed)");
                    skippedOriginalStillOnActiveVessel++;
                    continue;
                }

                if (keptOutside != null && keptOutside.Contains(originalName))
                {
                    CrewLog($"Orphan placement: '{originalName}' is outside on EVA - his seat stays free, " +
                        $"stand-in '{replacementName}' not placed");
                    skippedOriginalOutside++;
                    continue;
                }

                // A stand-in of his is in the seat, or outside and can board again: the seat is
                // taken, whoever covers it on the timeline now.
                string seatedStandIn = kerbals?.FindStandInAmong(originalName, activeVesselCrewNames);
                string outsideStandIn = seatedStandIn == null
                    ? kerbals?.FindStandInAmong(originalName, keptOutside) : null;
                if (seatedStandIn != null || outsideStandIn != null)
                {
                    CrewLog($"Orphan placement: skipping '{originalName}' -> '{replacementName}': his stand-in " +
                        $"'{seatedStandIn ?? outsideStandIn}' is " +
                        (seatedStandIn != null ? "already on active vessel" : "outside on EVA and keeps the seat"));
                    if (seatedStandIn != null)
                    {
                        swappedOriginals.Add(originalName);
                        skippedAlreadyOnActiveVessel++;
                    }
                    else skippedOriginalOutside++;
                    continue;
                }

                // Resolve replacement in the roster — must exist, not Dead, and
                // not Missing (the shared Missing-rescue convention).
                ProtoCrewMember replacement = null;
                foreach (ProtoCrewMember pcm in roster.Crew)
                {
                    if (pcm.name == replacementName)
                    {
                        replacement = pcm;
                        break;
                    }
                }
                if (replacement == null)
                {
                    ParsekLog.Warn("CrewReservation",
                        $"Orphan placement: cannot place '{originalName}' → '{replacementName}': replacement not in roster");
                    skippedReplacementNotInRoster++;
                    continue;
                }
                var placementCheck = ClassifyStandInForPlacement(true, replacement.rosterStatus);
                if (placementCheck == StandInPlacementCheck.SkipDead)
                {
                    ParsekLog.Warn("CrewReservation",
                        $"Orphan placement: skipping '{originalName}' → '{replacementName}': replacement is Dead");
                    skippedDeadOrMissingReplacement++;
                    continue;
                }
                if (placementCheck == StandInPlacementCheck.PlaceAfterMissingRescue)
                {
                    // The shared Missing-rescue convention: a
                    // Missing reserved kerbal is alive but orphaned from a removed
                    // vessel. Rescue them by setting back to Available before
                    // placing them.
                    //
                    // Asymmetry note: this state mutation is NOT rolled back on a
                    // later failure (snapshot miss / no matching part / etc.).
                    // Available is a valid terminal state for an unused stand-in,
                    // and Missing was the broken state to begin with — leaving the
                    // kerbal Available regardless of placement outcome is strictly
                    // an improvement, not a regression. Other skip paths leave
                    // state untouched only because they have no state to fix.
                    replacement.rosterStatus = ProtoCrewMember.RosterStatus.Available;
                    rescuedFromMissing++;
                    CrewLog($"Orphan placement: rescued Missing replacement '{replacementName}' → Available before placement");
                }
                if (activeVesselCrewNames.Contains(replacementName))
                {
                    CrewLog($"Orphan placement: skipping '{originalName}' → '{replacementName}': replacement already on active vessel");
                    swappedOriginals.Add(originalName);
                    skippedAlreadyOnActiveVessel++;
                    continue;
                }

                // The active-vessel check above only sees the active vessel's
                // crew. An Assigned stand-in who is NOT on the active vessel is
                // aboard some OTHER live vessel (loaded or persisted) — placing
                // them here would seat the same kerbal on two vessels at once.
                // Leave the stand-in where they are; the orphan stays
                // unplaced and can be reclaimed on a later pass if the
                // stand-in frees up. (Checked AFTER the active-vessel skip so
                // the skippedAlreadyOnActiveVessel bucket keeps its meaning —
                // a stand-in on the active vessel is Assigned too.)
                if (placementCheck == StandInPlacementCheck.SkipAssigned)
                {
                    CrewLog($"Orphan placement: skipping '{originalName}' → '{replacementName}': " +
                        "stand-in is Assigned aboard another vessel — placing would duplicate the kerbal");
                    skippedAssignedToOtherVessel++;
                    continue;
                }

                // Find seat in committed snapshots.
                var seat = ResolveOrphanSeatFromSnapshots(originalName, snapshots, crewReplacements);
                if (!seat.Found)
                {
                    ParsekLog.Warn("CrewReservation",
                        $"Orphan placement: no snapshot contains original '{originalName}' " +
                        $"— stand-in '{replacementName}' left unplaced in roster");
                    skippedSnapshotMiss++;
                    continue;
                }

                // Find a matching part on the active vessel. Two-tier match
                // (PR #175 review → bug #456): persistentId → partInfo.name (prefer
                // the part with the FEWEST free seats, i.e. the tightest fit).
                // The previous tier-3 "any part with free capacity" fallback was
                // removed in PR #175 because a misplaced stand-in (e.g. dropped into
                // a passenger cabin instead of the command pod) is arguably worse
                // than an unplaced one and would silently mask the bug it's trying
                // to fix. The tightest-fit rule keeps that guarantee even when
                // multiple parts share the snapshot part name (the cockpit typically
                // has fewer seats than a passenger cabin).
                Part target = FindTargetPartForOrphan(
                    seat.PartPid, seat.PartName, out SeatMatchKind matchKind,
                    out SeatMatchMissDiagnostic missDiagnostic);
                if (target == null)
                {
                    LogOrphanPlacementDeferred(originalName, replacementName,
                        seat.PartPid, seat.PartName, missDiagnostic,
                        pidHits, nameHitFallbacks);
                    skippedNoMatchingPart++;
                    continue;
                }

                // Use the non-indexed AddCrewmember overload — KSP picks a free seat
                // in the part. Avoids the AddCrewmemberAt-on-empty-seat behavior
                // which is unverified for our case.
                target.AddCrewmember(replacement);
                placed++;
                swappedOriginals.Add(originalName);
                // Keep the local activeVesselCrewNames set in sync so a subsequent
                // orphan that maps to the same kerbal doesn't false-collide.
                activeVesselCrewNames.Add(replacementName);

                // Bug #456: call out which matcher tier actually fired. A name-hit
                // fallback is the signal that a synthetic-pid snapshot (typically
                // a showcase ghost with pid=100000) landed in a real vessel whose
                // KSP-assigned pid doesn't match — the placement still worked but
                // future playtests should be able to grep for this line to confirm
                // the fallback path is load-bearing.
                if (matchKind == SeatMatchKind.PidHit)
                {
                    pidHits++;
                    CrewLog($"Orphan placement: '{originalName}' → '{replacement.name}' " +
                        $"placed in part '{target.partInfo.title}' " +
                        $"(snapshot pid={seat.PartPid}, live pid={target.persistentId}, match=pid)");
                }
                else
                {
                    nameHitFallbacks++;
                    ParsekLog.Info("CrewReservation",
                        $"Orphan placement: '{originalName}' → '{replacement.name}' " +
                        $"placed in part '{target.partInfo.title}' " +
                        $"(snapshot pid={seat.PartPid} name='{seat.PartName}', " +
                        $"live pid={target.persistentId}, match=name-fallback)");
                }
            }

            if (orphanCount > 0)
            {
                CrewLog($"Orphan placement pass: orphans={orphanCount} placed={placed} " +
                    $"pidHits={pidHits} nameHitFallbacks={nameHitFallbacks} " +
                    $"rescuedFromMissing={rescuedFromMissing} " +
                    $"skippedReplacementNotInRoster={skippedReplacementNotInRoster} " +
                    $"skippedDeadOrMissingReplacement={skippedDeadOrMissingReplacement} " +
                    $"skippedAlreadyOnActiveVessel={skippedAlreadyOnActiveVessel} " +
                    $"skippedAssignedToOtherVessel={skippedAssignedToOtherVessel} " +
                    $"skippedOriginalStillOnActiveVessel={skippedOriginalStillOnActiveVessel} " +
                    $"skippedOriginalOutside={skippedOriginalOutside} " +
                    $"skippedSnapshotMiss={skippedSnapshotMiss} " +
                    $"skippedNoMatchingPart={skippedNoMatchingPart}");
            }

            return placed;
        }

        /// <summary>
        /// Build a set of crew names currently seated on the active vessel.
        /// O(parts × crew) once, then O(1) lookups inside the orphan loop
        /// (PR #175 review).
        /// </summary>
        private static HashSet<string> BuildActiveVesselCrewNameSet()
        {
            var set = new HashSet<string>();
            var av = FarWatchPlayerVessel.Resolve();
            if (av == null) return set;
            for (int p = 0; p < av.parts.Count; p++)
            {
                var crew = av.parts[p].protoModuleCrew;
                for (int c = 0; c < crew.Count; c++)
                {
                    var pcm = crew[c];
                    if (pcm != null && !string.IsNullOrEmpty(pcm.name))
                        set.Add(pcm.name);
                }
            }
            // Frozen aboard: he has his place, and nobody stands in for him here.
            FrozenCrewReader.FrozenShips frozen = FrozenCrewReader.ReadShips();
            if (frozen != null)
                set.UnionWith(frozen.Aboard(av));
            return set;
        }

        /// <summary>
        /// Walks the active vessel looking for a part to place an orphan stand-in into.
        /// Two-tier match (PR #175 review → bug #456): persistentId → partInfo.name
        /// + free seat, preferring the part with the FEWEST free seats (tightest fit).
        ///
        /// The tier-3 "any free seat" match was removed in PR #175 because a
        /// misplaced stand-in (e.g. dropped into a passenger cabin instead of the
        /// command pod) is arguably worse than an unplaced one and would silently
        /// mask the bug we're fixing. Bug #456 adds the tightest-fit rule on the
        /// tier-2 name match: when multiple parts share the snapshot part name,
        /// pick the one with the fewest free seats so single-seat cockpits win
        /// over multi-seat passenger cabins.
        ///
        /// Returns null if no matching part has a free seat.
        /// </summary>
        private static Part FindTargetPartForOrphan(
            uint snapshotPartPid,
            string snapshotPartName,
            out SeatMatchKind matchKind,
            out SeatMatchMissDiagnostic missDiagnostic)
        {
            matchKind = SeatMatchKind.None;
            missDiagnostic = default(SeatMatchMissDiagnostic);
            var av = FarWatchPlayerVessel.Resolve();
            if (av == null) return null;

            // Build a lightweight snapshot of the live vessel's parts so the
            // decision logic (pid-hit vs name-hit with tightest-fit) can run in
            // a pure helper that unit tests exercise without a live KSP vessel.
            var candidates = new List<ActivePartSeat>(av.parts.Count);
            for (int p = 0; p < av.parts.Count; p++)
            {
                var part = av.parts[p];
                int freeSeats = PartFreeSeats(part);
                candidates.Add(new ActivePartSeat
                {
                    PersistentId = part.persistentId,
                    PartName = part.partInfo != null ? part.partInfo.name : null,
                    FreeSeats = freeSeats
                });
            }

            int matchIdx = TryResolveActiveVesselPartForSeat(
                snapshotPartPid, snapshotPartName, candidates, out matchKind,
                out missDiagnostic);
            return matchIdx >= 0 ? av.parts[matchIdx] : null;
        }

        /// <summary>
        /// Returns the number of free crew seats on a live part (0 if none or
        /// the part has no crew capacity). Matches the test-time
        /// <see cref="ActivePartSeat.FreeSeats"/> so the pure helper and the
        /// live path agree on what counts as "has a free seat".
        /// </summary>
        private static int PartFreeSeats(Part part)
        {
            if (part == null || part.CrewCapacity <= 0) return 0;
            int occupied = part.protoModuleCrew != null ? part.protoModuleCrew.Count : 0;
            int free = part.CrewCapacity - occupied;
            return free > 0 ? free : 0;
        }

        #endregion

        #region Private Methods

        /// <summary>
        /// The mapping half of <see cref="CleanUpReplacement"/>: drop the
        /// original-to-stand-in entry and hand back the stand-in name, WITHOUT
        /// touching the rescue-placed marker (see the contract note in
        /// CleanUpReplacement below). Shared with the xUnit seam
        /// <c>CleanUpReplacementForTesting</c> so the marker invariant is pinned
        /// on the code the game runs, not on a copy of it: the roster half needs a
        /// live KerbalRoster and cannot run headlessly.
        /// Returns false when there was no mapping for the name.
        /// </summary>
        internal static bool TryRemoveReplacementMappingPreservingRescueMarker(
            string originalName, out string replacementName)
        {
            if (originalName == null
                || !crewReplacements.TryGetValue(originalName, out replacementName))
            {
                replacementName = null;
                return false;
            }

            // Always remove the mapping
            crewReplacements.Remove(originalName);
            return true;
        }

        /// <summary>
        /// Drops the stand-in mapping of a kerbal named in <paramref name="snapshot"/> and
        /// removes his stand-in from the roster when he is unused: Available, in no committed
        /// flight, not seated in the snapshot and aboard no ship.
        /// The status alone does not say that: a rewind frees
        /// everybody (<see cref="RescueOrphanedCrew"/>), and stock makes the crew of a ship
        /// created outside the launch flow Assigned only at the next save
        /// (KerbalRoster.ValidateAssignments). A seated kerbal who leaves the roster is a null in
        /// the crew of the ship that names him (ProtoPartSnapshot reads the roster by name), and
        /// is made again as another random kerbal of that name.
        /// </summary>
        private static void CleanUpReplacement(string originalName, KerbalRoster roster, ConfigNode snapshot)
        {
            if (LedgerOrchestrator.Kerbals?.KeepsStandInWhenShipAppears(originalName) == true)
            {
                CrewLog($"Stand-in of '{originalName}' stays although his ship appears: " +
                    "he has another saved flight ahead, or an older build gave the stand-in");
                return;
            }
            if (!TryRemoveReplacementMappingPreservingRescueMarker(
                    originalName, out string replacementName))
                return;

            // #615 P1 review (third pass): the rescue-placed marker is
            // INTENTIONALLY NOT cleared here. The Re-Fly spawn pipeline runs
            // RescueReservedMissingCrewInSnapshot (sets the marker) and then
            // immediately runs UnreserveCrewInSnapshot on the same snapshot —
            // the original code path that landed in this method. Clearing the
            // marker here wiped it before the next ApplyToRoster walk could
            // observe it, and the stand-in churning bug PR #595 was meant to
            // fix returned in production. The marker is PERSISTENT across
            // ApplyToRoster walks (the guard does not consume it on fire
            // either; see KerbalsModule.cs and the ClearRescuePlaced doc
            // for the full lifecycle) and is bulk-cleared only on session /
            // rewind / wipe-all boundaries by Load / Restore / Clear /
            // Reset paths.

            // Find the replacement in the roster
            ProtoCrewMember replacement = null;
            foreach (ProtoCrewMember pcm in roster.Crew)
            {
                if (pcm.name == replacementName)
                {
                    replacement = pcm;
                    break;
                }
            }

            if (replacement == null)
            {
                CrewLog($"Replacement '{replacementName}' not found in roster (already removed?)");
                return;
            }

            string seat = null;
            if (replacement.rosterStatus == ProtoCrewMember.RosterStatus.Available)
                seat = LedgerOrchestrator.Kerbals?.IsKerbalInAnyRecording(replacementName) == true
                    ? "flew a committed flight"
                    : ExtractCrewFromSnapshot(snapshot).Contains(replacementName)
                        ? "seated in this snapshot"
                        : DescribeShipCarrying(replacementName);

            if (replacement.rosterStatus == ProtoCrewMember.RosterStatus.Available && seat == null)
            {
                roster.Remove(replacement);
                CrewLog($"Removed replacement '{replacementName}' (was unused)");
            }
            else
            {
                CrewLog($"Kept replacement '{replacementName}' " +
                    $"(status: {replacement.rosterStatus}{(seat != null ? ", " + seat : "")} — now a real kerbal)");
            }
        }

        /// <summary>
        /// <c>aboard "name" (pid=N)</c> for the first real ship that carries the kerbal, or null:
        /// the live vessels, then the saved ones (the live list can be empty at the Space Center).
        /// Ghost map vessels are no ships.
        /// </summary>
        private static string DescribeShipCarrying(string kerbalName)
        {
            string live = null;
            try
            {
                live = DescribeLiveShipCarryingCore(kerbalName);
            }
            catch (Exception ex)
            {
                ParsekLog.Verbose("CrewReservation",
                    $"Live vessels not readable ({ex.GetType().Name}); reading the saved ones for '{kerbalName}'");
            }
            if (live != null)
                return live;

            List<ProtoVessel> saved = HighLogic.CurrentGame?.flightState?.protoVessels;
            for (int v = 0; saved != null && v < saved.Count; v++)
            {
                ProtoVessel pv = saved[v];
                if (pv?.protoPartSnapshots == null || GhostMapPresence.IsGhostMapVessel(pv.persistentId))
                    continue;
                for (int p = 0; p < pv.protoPartSnapshots.Count; p++)
                    if (pv.protoPartSnapshots[p]?.protoCrewNames?.Contains(kerbalName) == true)
                        return DescribeShip(pv.vesselName, pv.persistentId);
            }
            return null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string DescribeLiveShipCarryingCore(string kerbalName)
        {
            List<Vessel> vessels = FlightGlobals.Vessels;
            for (int v = 0; vessels != null && v < vessels.Count; v++)
            {
                Vessel vessel = vessels[v];
                if (vessel == null || GhostMapPresence.IsGhostMapVessel(vessel.persistentId))
                    continue;
                List<ProtoCrewMember> crew = vessel.GetVesselCrew();
                for (int c = 0; c < crew.Count; c++)
                    if (crew[c] != null && crew[c].name == kerbalName)
                        return DescribeShip(vessel.vesselName, vessel.persistentId);
            }
            return null;
        }

        private static string DescribeShip(string name, uint pid) =>
            $"aboard \"{name ?? "(unnamed)"}\" (pid={pid})";

        /// <summary>
        /// Removes EVA vessels whose crew is reserved (in <paramref name="reserved"/>: the
        /// replacements dict and the held stand-ins).
        /// Reserved crew on EVA are separate vessels, not in ActiveVessel.parts.
        /// Removing them prevents duplicates at ghost EndUT spawn: a stale EVA vessel a
        /// revert or rewind save still carries, while the recording that will spawn the
        /// kerbal at its end has not ended yet (bug #26). An EVA vessel that is the live
        /// continuation of a committed recording that has already ended (the kerbal left
        /// floating when the player went to the Space Center) is the kerbal himself, not a
        /// duplicate, and is kept (todo RESERVED-EVA-REMOVAL-DELETES-LIVE-EVA).
        /// </summary>
        private static void RemoveReservedEvaVessels(
            IReadOnlyDictionary<string, string> reserved,
            IReadOnlyList<Recording> ers = null, HashSet<uint> spawnedPids = null)
        {
            // [Phase 3] ERS-routed: see Phase 3 comment on BuildSpawnedVesselPidSet
            // usage above; same reasoning applies here.
            if (ers == null)
                ers = EffectiveState.ComputeERS();
            // Bug #233: build set of PIDs spawned by committed recordings so we
            // don't delete EVA vessels that Parsek intentionally created.
            // Accept pre-built set to avoid redundant iteration when caller already has one.
            if (spawnedPids == null)
                spawnedPids = BuildSpawnedVesselPidSet(ers);
            double currentUT = Planetarium.GetUniversalTime();
            int liveContinuationKept = 0;

            int evaRemoved = 0;
            var removedCrew = new HashSet<string>(StringComparer.Ordinal);
            int loadedKept = 0;
            int pidKept = 0;
            var allVessels = FlightGlobals.Vessels;
            Vessel playerShip = FarWatchPlayerVessel.Resolve();
            for (int v = allVessels.Count - 1; v >= 0; v--)
            {
                Vessel vessel = allVessels[v];
                if (vessel == playerShip) continue;
                if (GhostMapPresence.IsGhostMapVessel(vessel.persistentId)) continue;
                if (!vessel.isEVA) continue;

                // Bug #46: don't remove loaded EVA vessels — they're actively in the
                // physics bubble (player-created or recently spawned). Only remove
                // packed/unloaded stale EVA vessels from quicksave.
                if (vessel.loaded)
                {
                    string loadedName = GetEvaCrewName(vessel);
                    if (reserved.ContainsKey(loadedName ?? ""))
                    {
                        loadedKept++;
                        CrewLog($"Kept loaded EVA vessel '{loadedName}' (pid={vessel.persistentId}) — in physics bubble");
                    }
                    continue;
                }

                string evaCrewName = GetEvaCrewName(vessel);
                string evaGuid = vessel.id != Guid.Empty ? vessel.id.ToString("N") : null;
                bool liveContinuation = false;
                if (reserved.ContainsKey(evaCrewName ?? "")
                    && IsLiveContinuationOfEndedRecording(
                        ers, vessel.persistentId, evaGuid, currentUT,
                        out string continuedRecordingId, out double continuedEndUT))
                {
                    liveContinuation = true;
                    liveContinuationKept++;
                    CrewLog($"Kept reserved EVA vessel '{evaCrewName}' (pid={vessel.persistentId}) - " +
                        $"live continuation of committed recording {continuedRecordingId} " +
                        $"(ended UT={continuedEndUT.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)}, " +
                        $"now UT={currentUT.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)})");
                }
                if (!ShouldRemoveEvaVessel(true, evaCrewName, reserved,
                    vessel.persistentId, spawnedPids, liveContinuation))
                {
                    if (liveContinuation)
                        continue;
                    if (reserved.ContainsKey(evaCrewName ?? ""))
                        pidKept++;
                    continue;
                }

                CrewLog($"Removing reserved EVA vessel '{evaCrewName}' (pid={vessel.persistentId})");

                // 1. Remove ProtoVessel to prevent re-spawn on save/load
                var flightState = HighLogic.CurrentGame?.flightState;
                if (flightState != null && vessel.protoVessel != null)
                    flightState.protoVessels.Remove(vessel.protoVessel);

                // 2. Remove from active vessel list
                allVessels.RemoveAt(v);

                // 3. Unload parts/modules/physics, then destroy GameObject
                vessel.Unload();
                if (vessel.gameObject != null)
                {
                    vessel.gameObject.SetActive(false);
                    UnityEngine.Object.Destroy(vessel.gameObject);
                }
                evaRemoved++;
                removedCrew.Add(evaCrewName);
            }

            if (loadedKept > 0)
                CrewLog($"Kept {loadedKept} loaded EVA vessel(s) (in physics bubble)");
            if (pidKept > 0)
                CrewLog($"Kept {pidKept} EVA vessel(s) (matched committed recording PID)");
            if (liveContinuationKept > 0)
                CrewLog($"Kept {liveContinuationKept} reserved EVA vessel(s) (live continuation of an ended committed recording)");

            if (evaRemoved > 0)
            {
                CrewLog($"Removed {evaRemoved} reserved EVA vessel(s)");
                RescueReservedCrewAfterEvaRemoval(reserved, removedCrew, ReadCrewNamesAboard(allVessels));
            }
        }

        /// <summary>
        /// Frees the reserved kerbals the EVA cleanup left with no vessel. Stock leaves a
        /// removed EVA's kerbal Assigned, and its next save sets him Missing with a 2000 s timer
        /// (<c>KerbalRoster.ValidateAssignments</c> -> <c>StartRespawnPeriod(2000.0)</c>,
        /// decompiled). When that runs out before his recording's end brings him back, a game
        /// with crew respawn off (the Moderate and Hard presets) kills him
        /// (<c>ProtoCrewMember.CheckRespawnTimer</c>), and the end spawn refuses a dead crew. So
        /// he goes Available at once, as <c>ClaimedVesselRemoval</c> does; his reservation keeps
        /// him out of the crew lists. A reserved kerbal already Missing is freed too (#137).
        /// Must be called after RemoveReservedEvaVessels when EVA vessels were removed.
        /// </summary>
        private static void RescueReservedCrewAfterEvaRemoval(IReadOnlyDictionary<string, string> reserved,
            HashSet<string> removedEvaCrew, HashSet<string> crewAboard)
        {
            var roster = HighLogic.CurrentGame?.CrewRoster;
            if (roster == null)
            {
                CrewLog("RescueReservedCrewAfterEvaRemoval: no crew roster — skipping");
                return;
            }

            using (SuppressionGuard.Crew())
            {
                int rescued = FreeKerbalsLeftByEvaRemoval(roster.Crew, reserved, removedEvaCrew, crewAboard);
                if (rescued > 0)
                    CrewLog($"Rescued {rescued} reserved crew member(s) after EVA vessel removal");
            }
        }

        /// <summary>The roster half of <see cref="RescueReservedCrewAfterEvaRemoval"/>: returns
        /// how many kerbals went Available.</summary>
        internal static int FreeKerbalsLeftByEvaRemoval(
            IEnumerable<ProtoCrewMember> crew, IReadOnlyDictionary<string, string> reserved,
            HashSet<string> removedEvaCrew, HashSet<string> crewAboard)
        {
            int rescued = 0;
            foreach (ProtoCrewMember pcm in crew)
            {
                ProtoCrewMember.RosterStatus was = pcm.rosterStatus;
                // Missing and aboard all the same: frozen in a cryo tank.
                if (was == ProtoCrewMember.RosterStatus.Missing && crewAboard != null && crewAboard.Contains(pcm.name))
                    continue;
                if (!ShouldRescueFromMissing(was, pcm.name, reserved)
                    && !ShouldFreeRemovedEvaKerbal(was, pcm.name, removedEvaCrew, crewAboard))
                    continue;

                pcm.rosterStatus = ProtoCrewMember.RosterStatus.Available;
                rescued++;
                CrewLog($"Rescued {was} crew '{pcm.name}' → Available " +
                    $"(was orphaned by EVA vessel removal)");
            }
            return rescued;
        }

        /// <summary>The names of everyone aboard the given live vessels, ghosts left out.</summary>
        private static HashSet<string> ReadCrewNamesAboard(List<Vessel> vessels)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            FrozenCrewReader.FrozenShips frozen = FrozenCrewReader.ReadShips();
            for (int v = 0; v < vessels.Count; v++)
            {
                if (vessels[v] == null || GhostMapPresence.IsGhostMapVessel(vessels[v].persistentId))
                    continue;
                List<ProtoCrewMember> crew = vessels[v].GetVesselCrew();
                for (int i = 0; i < crew.Count; i++)
                    if (crew[i] != null && !string.IsNullOrEmpty(crew[i].name))
                        names.Add(crew[i].name);
                if (frozen != null)
                    names.UnionWith(frozen.Aboard(vessels[v]));
            }
            return names;
        }

        /// <summary>
        /// Rescues crew orphaned by vessel stripping during rewind/revert (#116).
        /// Any crew member with Assigned status who is not on a surviving ProtoVessel
        /// is set to Available. Dead crew are skipped. Must be called after
        /// StripOrphanedSpawnedVessels / StripFuturePrelaunchVessels.
        /// </summary>
        internal static int RescueOrphanedCrew(List<ProtoVessel> survivingVessels)
        {
            if (survivingVessels == null) return 0;
            var roster = HighLogic.CurrentGame?.CrewRoster;
            if (roster == null)
            {
                CrewLog("RescueOrphanedCrew: no crew roster — skipping");
                return 0;
            }

            // Build set of crew names still referenced by surviving vessels
            var survivingCrew = new HashSet<string>();
            for (int i = 0; i < survivingVessels.Count; i++)
            {
                var crew = survivingVessels[i].GetVesselCrew();
                for (int j = 0; j < crew.Count; j++)
                    if (!string.IsNullOrEmpty(crew[j].name))
                        survivingCrew.Add(crew[j].name);
            }

            using (SuppressionGuard.Crew())
            {
                int rescued = 0;
                foreach (ProtoCrewMember pcm in roster.Crew)
                {
                    if (pcm.rosterStatus != ProtoCrewMember.RosterStatus.Assigned)
                        continue;
                    if (survivingCrew.Contains(pcm.name))
                        continue;

                    pcm.rosterStatus = ProtoCrewMember.RosterStatus.Available;
                    rescued++;
                    CrewLog($"Rescued orphaned crew '{pcm.name}' → Available " +
                        $"(was Assigned but no vessel references them)");
                }

                if (rescued > 0)
                    ParsekLog.Info("Crew",
                        $"Rescued {rescued} orphaned crew member(s) from vessel strip → Available");
                return rescued;
            }
        }

        /// <summary>The live EVA vessels other than <paramref name="playerShip"/>, ghost map
        /// vessels left out: the set <c>RemoveReservedEvaVessels</c> walks.</summary>
        private static List<EvaVesselFacts> ReadLiveEvaVessels(Vessel playerShip)
        {
            var result = new List<EvaVesselFacts>();
            List<Vessel> vessels = FlightGlobals.Vessels;
            for (int v = 0; vessels != null && v < vessels.Count; v++)
            {
                Vessel vessel = vessels[v];
                if (vessel == null || vessel == playerShip || !vessel.isEVA
                    || GhostMapPresence.IsGhostMapVessel(vessel.persistentId))
                    continue;
                result.Add(new EvaVesselFacts
                {
                    Pid = vessel.persistentId,
                    Guid = vessel.id != Guid.Empty ? vessel.id.ToString("N") : null,
                    CrewName = GetEvaCrewName(vessel),
                    Loaded = vessel.loaded,
                });
            }
            return result;
        }

        /// <summary>
        /// Returns the single crew member's name from an EVA vessel, or null.
        /// Uses GetVesselCrew() for robustness with both packed and unpacked vessels.
        /// </summary>
        private static string GetEvaCrewName(Vessel evaVessel)
        {
            var crew = evaVessel.GetVesselCrew();
            return crew.Count > 0 ? crew[0].name : null;
        }

        private static void CrewLog(string message)
        {
            ParsekLog.Info("CrewReservation", message ?? "(empty)");
        }

        #endregion

        #region Bridge Methods (KerbalsModule)

        /// <summary>
        /// Set a crew replacement mapping. Called by KerbalsModule.ApplyToRoster
        /// to bridge derived state to SwapReservedCrewInFlight.
        /// </summary>
        internal static void SetReplacement(string originalName, string replacementName)
        {
            crewReplacements[originalName] = replacementName;
        }

        /// <summary>
        /// Clear all replacements without roster access. For KerbalsModule use.
        /// </summary>
        internal static void ClearReplacementsInternal()
        {
            crewReplacements.Clear();
        }

        #endregion

        #region Phase 9 reservation recompute after tombstones (design §6.6 step 6 / §7.16)

        /// <summary>
        /// Phase 9 of Rewind-to-Staging (design §6.6 step 6 / §7.16 / §10.4):
        /// re-derives the crew reservation dictionary after
        /// <see cref="SupersedeCommit.CommitTombstones"/> has appended new
        /// <see cref="LedgerTombstone"/>s.
        ///
        /// <para>
        /// Walks the Effective Ledger Set (tombstoned actions filtered out per
        /// §3.2) and replays every surviving kerbal assignment / roster-creation
        /// action through <see cref="KerbalsModule.ProcessAction"/>, then calls
        /// <see cref="KerbalsModule.PostWalk"/> and
        /// <see cref="KerbalsModule.ApplyToRoster"/> so the
        /// <see cref="CrewReservationManager"/> replacement dictionary is
        /// refreshed. Kerbals whose <see cref="KerbalEndState.Dead"/> action
        /// was just tombstoned fall out of the reservation set and their
        /// stand-ins get cleaned up through the usual <see cref="ApplyToRoster"/>
        /// step.
        /// </para>
        ///
        /// <para>
        /// Safe to call with no module wired (e.g. early boot, unit tests): the
        /// method short-circuits with a Verbose log.
        /// </para>
        /// </summary>
        public static void RecomputeAfterTombstones()
        {
            RecomputeFromEffectiveLedger("after tombstones", null, applyToRoster: true, walkNowUT: null);
        }

        internal static void RecomputeAfterCutoffWalk(double utCutoff)
        {
            RecomputeFromEffectiveLedger(
                "after cutoff walk",
                "cutoffUT=" + utCutoff.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
                applyToRoster: false,
                walkNowUT: utCutoff);
        }

        /// <param name="walkNowUT">The clock the rebuilt reservations are judged against
        /// (<c>KerbalsModule.ResolveWalkClockUT</c>): the cutoff of the walk this
        /// recompute follows, so a rewind / time-jump walk judges "is he reserved now"
        /// at its own target, not at whatever Planetarium still reads.</param>
        private static void RecomputeFromEffectiveLedger(
            string reason,
            string detail,
            bool applyToRoster,
            double? walkNowUT)
        {
            var kerbals = LedgerOrchestrator.Kerbals;
            if (kerbals == null)
            {
                ParsekLog.Verbose("CrewReservations",
                    $"RecomputeFromEffectiveLedger: no KerbalsModule — skipping ({reason})");
                return;
            }

            // ELS = ledger minus tombstones (design §3.2). This is the only
            // source of truth for "which kerbal actions are still effective."
            // Feed roster-creation rows as well as assignments so tombstoned
            // roster cleanup can preserve kerbals still created by surviving ELS,
            // and dismissals so a dismissed stand-in stays out of his chain.
            // VesselTerminated and VesselDestroyed rows end the lost vessel's crew holds,
            // VesselDamaged rows those of the crew they name
            // (KerbalsModule.CollectTerminationClosures).
            var els = EffectiveState.ComputeELS();
            var kerbalActions = new List<GameAction>();
            if (els != null)
            {
                for (int i = 0; i < els.Count; i++)
                {
                    var a = els[i];
                    if (a == null) continue;
                    if (a.Type != GameActionType.KerbalAssignment
                        && a.Type != GameActionType.KerbalHire
                        && a.Type != GameActionType.KerbalRescue
                        && a.Type != GameActionType.KerbalStandIn
                        && a.Type != GameActionType.KerbalDismissal
                        && a.Type != GameActionType.KerbalRecovered
                        && a.Type != GameActionType.VesselTerminated
                        && a.Type != GameActionType.VesselDestroyed
                        && a.Type != GameActionType.VesselDamaged)
                        continue;
                    kerbalActions.Add(a);
                }
            }

            kerbals.Reset();
            kerbals.PrePass(kerbalActions, walkNowUT);
            for (int i = 0; i < kerbalActions.Count; i++)
                kerbals.ProcessAction(kerbalActions[i]);
            kerbals.PostWalk();

            // ApplyToRoster refreshes the replacement dictionary via
            // ClearReplacementsInternal + SetReplacement. Cutoff recalculations
            // defer roster mutation to LedgerOrchestrator's normal patch gate so
            // post-rewind flight-load and pending-tree paths still honor KSP state
            // patch deferral.
            if (applyToRoster)
                kerbals.ApplyToRoster(HighLogic.CurrentGame?.CrewRoster);

            int remaining = kerbals.Reservations.Count;

            // Permanent/temporary split. The bare count cannot discriminate a
            // tombstone that released a death-derived reservation from one that
            // did nothing: a same-crew re-fly always leaves at least one entry
            // (ProcessAction adds one for every surviving KerbalAssignment), so
            // "0 reservations remain" is structurally unreachable there. What the
            // release actually moves is IsPermanent — the Dead row's merge sets it
            // true, and stripping that row demotes the entry to temporary. Emit
            // both counts so the strip is observable from the log alone.
            // A death recorded with stock respawn on is a TEMPORARY hold ending at its
            // respawn instant (owner ruling S8), so it is counted as respawnDeath= inside
            // temporary: a tombstone that strips such a row moves that term, not permanent=.
            // The term is printed only when non-zero so the respawn-off line stays
            // byte-identical for the specs that pin it.
            int permanent = 0;
            int temporary = 0;
            int respawnDeath = 0;
            foreach (var reservation in kerbals.Reservations.Values)
            {
                if (reservation == null) continue;
                if (reservation.IsPermanent) permanent++;
                else temporary++;
                if (!reservation.IsPermanent && !double.IsNaN(reservation.DeathRespawnUT))
                    respawnDeath++;
            }

            // The count is the RAW reservation set (harness specs and tests pin this line
            // verbatim); how many of those are still held at the walk's clock is the
            // PostWalk summary's released= term.
            string detailPart = string.IsNullOrEmpty(detail) ? "" : $" ({detail})";
            string respawnPart = respawnDeath > 0 ? $" respawnDeath={respawnDeath}" : "";
            ParsekLog.Info("CrewReservations",
                $"Recomputed {reason}: {remaining} reservations remain " +
                $"(permanent={permanent} temporary={temporary}{respawnPart}){detailPart}.");
        }

        #endregion

        #region Phase 7 dual-residence carve-out (design §3.3.1)

        /// <summary>
        /// Phase 7 of Rewind-to-Staging (design §3.3.1 kerbal dual-residence
        /// carve-out): returns true iff a re-fly session is live AND the given
        /// kerbal is currently embodied on <see cref="FlightGlobals.ActiveVessel"/>'s
        /// crew list AND the active vessel is the provisional re-fly vessel
        /// (identified by <see cref="ReFlySessionMarker.ActiveReFlyRecordingId"/>
        /// resolving to a committed recording whose
        /// <see cref="Recording.VesselPersistentId"/> matches the active vessel's
        /// persistentId).
        ///
        /// <para>Without this carve-out, a kerbal whose ledger
        /// <see cref="KerbalDeath"/> event is still in ELS (tombstone lands at
        /// merge) would be reservation-locked as dead, silently blocking EVA or
        /// crew transfer during the re-fly.</para>
        ///
        /// <para>The overload taking a marker is the underlying decision — used
        /// by the no-marker overload and by tests that want to inject a synthetic
        /// marker without touching <see cref="ParsekScenario"/>.</para>
        /// </summary>
        internal static bool IsLiveReFlyCrew(ProtoCrewMember kerbal, ReFlySessionMarker marker)
        {
            if (kerbal == null) return false;
            if (marker == null) return false;

            var active = FarWatchPlayerVessel.Resolve();
            if (active == null) return false;
            if (!ActiveVesselMatchesReFlyRecording(active, marker))
                return false;

            var crew = active.GetVesselCrew();
            if (crew == null) return false;
            for (int i = 0; i < crew.Count; i++)
            {
                var pcm = crew[i];
                if (pcm == null) continue;
                if (string.Equals(pcm.name, kerbal.name, System.StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Reads the live scenario's marker. Kept as a thin wrapper so callers
        /// don't have to reach into <see cref="ParsekScenario"/> themselves.
        /// </summary>
        internal static bool IsLiveReFlyCrew(ProtoCrewMember kerbal)
        {
            return IsLiveReFlyCrew(kerbal, ParsekScenario.Instance?.ActiveReFlySessionMarker);
        }

        /// <summary>
        /// Pure decision: does <paramref name="activeVessel"/>'s persistentId
        /// match the provisional re-fly recording referenced by the marker? The
        /// recording is resolved via <see cref="RecordingStore"/> (raw read —
        /// session-provisional records sit in the same list as committed ones).
        /// Exposed internally for test injection without a live FlightGlobals.
        /// </summary>
        internal static bool ActiveVesselMatchesReFlyRecording(Vessel activeVessel, ReFlySessionMarker marker)
        {
            if (activeVessel == null || marker == null) return false;
            string reflyId = marker.ActiveReFlyRecordingId;
            if (string.IsNullOrEmpty(reflyId)) return false;

            // Raw read: the provisional re-fly recording is intentionally
            // NotCommitted and therefore NOT in ERS. We specifically want to
            // find it so we can correlate its VesselPersistentId against the
            // active vessel. Allowlisted under the existing CrewReservationManager
            // entry in the grep-audit allowlist.
            // [ERS-exempt — Phase 7] The provisional re-fly recording sits in
            // CommittedRecordings with MergeState=NotCommitted; ERS filters it
            // out by definition (design §3.1), so routing this lookup through
            // EffectiveState.ComputeERS() would return null and break the
            // dual-residence carve-out.
            var committed = RecordingStore.CommittedRecordings;
            if (committed == null) return false;
            uint activePid = activeVessel.persistentId;
            for (int i = 0; i < committed.Count; i++)
            {
                var rec = committed[i];
                if (rec == null) continue;
                if (!string.Equals(rec.RecordingId, reflyId, System.StringComparison.Ordinal))
                    continue;
                return rec.VesselPersistentId == activePid;
            }
            return false;
        }

        #endregion
    }
}
