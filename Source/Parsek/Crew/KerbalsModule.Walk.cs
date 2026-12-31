using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // The ledger walk: pre-pass, per-action processing, recovery and KSC retirement closures, post-walk, the next release UT and the reservation transition log.
    internal partial class KerbalsModule : IResourceModule
    {
        internal static string FormatPrePassSummary(
            int examined,
            int cached,
            int nullRecordings,
            int missingRecordingIds,
            int rawCrewRecordings,
            int rawCrewMembers,
            int loopingChains)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "PrePass summary: examined={0} cached={1} nullRecordings={2} missingIds={3} rawCrewRecordings={4} rawCrewMembers={5} loopingChains={6}",
                examined,
                cached,
                nullRecordings,
                missingRecordingIds,
                rawCrewRecordings,
                rawCrewMembers,
                loopingChains);
        }

        internal static string FormatPostWalkSummary(
            int reservationCount,
            int permanentReservations,
            int temporaryReservations,
            int slotCount,
            int retiredCount,
            int slotsCreated,
            int releasedReservations = 0,
            int respawnPendingReservations = 0)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "PostWalk summary: reservations={0} permanent={1} temporary={2} slots={3} retired={4} slotsCreated={5} released={6} respawnPending={7}",
                reservationCount,
                permanentReservations,
                temporaryReservations,
                slotCount,
                retiredCount,
                slotsCreated,
                releasedReservations,
                respawnPendingReservations);
        }

        /// <summary>
        /// Builds recording metadata cache from RecordingStore.CommittedRecordings.
        /// This is necessary because loop/disabled/chain status is mutable (users can
        /// toggle at runtime) and is not encoded in GameAction fields.
        /// </summary>
        public bool PrePass(List<GameAction> actions, double? walkNowUT = null)
        {
            // walkNowUT: the walk's cutoff when it has one. The recording-metadata cache
            // below comes from RecordingStore, not from action UTs; the walk clock is
            // captured ONCE here so every "is he reserved now" answer of this walk (and
            // of every consumer until the next walk) judges against the same instant.
            walkClockUT = ResolveWalkClockUT(walkNowUT);

            var recordings = RecordingStore.CommittedRecordings;
            if (recordings == null) return false;

            int examined = 0;
            int nullRecordings = 0;
            int missingRecordingIds = 0;
            int rawCrewRecordings = 0;
            int rawCrewMembers = 0;
            var kscRetiredEndUTs = new Dictionary<string, double>(StringComparer.Ordinal);
            var takenOutByRecording = new Dictionary<string, Recording>(StringComparer.Ordinal);
            for (int i = 0; i < recordings.Count; i++)
            {
                examined++;
                var rec = recordings[i];
                if (rec == null)
                {
                    nullRecordings++;
                    continue;
                }
                if (string.IsNullOrEmpty(rec.RecordingId))
                {
                    missingRecordingIds++;
                    continue;
                }

                bool isLoop = rec.LoopPlayback;
                bool isChain = rec.IsChainRecording;
                string chainId = rec.ChainId;

                recordingMeta[rec.RecordingId] = new RecordingMeta
                {
                    IsLoop = isLoop,
                    IsChainRecording = isChain,
                    ChainId = chainId,
                    TreeId = rec.TreeId,
                    StartUT = rec.StartUT,
                    EndUT = rec.EndUT,
                    RecoveryEndUT = RecoveryHoldEndUT(rec),
                    ParentBranchPointId = rec.ParentBranchPointId,
                    ChildBranchPointId = rec.ChildBranchPointId,
                    VesselPid = rec.VesselPersistentId,
                    VesselGuid = rec.RecordedVesselGuid,
                    DeathRespawns = rec.CrewDeathRespawns,
                    DeathRespawnSeconds = rec.CrewDeathRespawnSeconds
                };

                var rawCrew = CrewNamesOf(rec);
                if (rawCrew.Count > 0)
                {
                    rawRecordingCrew[rec.RecordingId] = new HashSet<string>(rawCrew);
                    rawCrewRecordings++;
                    rawCrewMembers += rawCrew.Count;
                }
                NoteRecordedSeats(rec, rawCrew);
                if (rec.CrewTakenOutAlive != null)
                    takenOutByRecording[rec.RecordingId] = rec;

                // Count chains that contain a looping segment (diagnostic only)
                if (isLoop && isChain && !string.IsNullOrEmpty(chainId))
                    loopingChainIds.Add(chainId);

                // KSC retirement (operator ruling 2026-09-23): a final segment whose flight
                // ended parked in the KSC exclusion zone never becomes a real vessel, so its
                // aboard crew are freed at its EndUT as if recovered. A looped recording's
                // first run is the real flight (design 12.7), so it retires like any other;
                // a crewless one has nobody to free.
                if (rawCrew.Count > 0 && VesselSpawner.IsKscRetiredFinalFlight(rec))
                    kscRetiredEndUTs[rec.RecordingId] = rec.EndUT;
            }

            ParsekLog.Verbose(Tag,
                FormatPrePassSummary(
                    examined,
                    recordingMeta.Count,
                    nullRecordings,
                    missingRecordingIds,
                    rawCrewRecordings,
                    rawCrewMembers,
                    loopingChainIds.Count)
                + " walkClockUT=" + FormatClockUT(walkClockUT)
                + TakeCrewNameCacheCounts());

            NoteRosterRows(actions);

            // The holds and what ends them are resolved per kerbal who flew. A row an older build
            // filed under the owner of the seat is read as the stand-in who sat in it.
            kerbalsNamedByRows = recordedSeats.Count > 0 && actions != null
                ? KerbalsNamedByCrewRows(actions) : null;
            IReadOnlyList<GameAction> crewRows = recordedSeats.Count > 0
                ? RowsByWhoFlew(actions, RecordedSeatsOf) : actions;
            if (!ReferenceEquals(crewRows, actions))
                ParsekLog.Verbose(Tag,
                    "PrePass: crew rows filed under the owner of a seat are read as the stand-in who sat in it " +
                    $"(rows={actions.Count.ToString(CultureInfo.InvariantCulture)} " +
                    $"readAs={crewRows.Count.ToString(CultureInfo.InvariantCulture)})");

            int closureRows = CollectRecoveryClosures(crewRows, recoveryClosures);
            if (closureRows > 0)
            {
                ParsekLog.Verbose(Tag,
                    $"PrePass: {closureRows.ToString(CultureInfo.InvariantCulture)} KerbalRecovered " +
                    $"row(s) for {recoveryClosures.Count.ToString(CultureInfo.InvariantCulture)} kerbal(s)");
            }

            int terminationClosures = CollectTerminationClosures(crewRows, recoveryClosures, takenOutByRecording);
            if (terminationClosures > 0)
            {
                ParsekLog.Verbose(Tag,
                    $"PrePass: {terminationClosures.ToString(CultureInfo.InvariantCulture)} aboard crew " +
                    "hold(s) end at a VesselTerminated, VesselDestroyed or VesselDamaged row (not a recovery)");
            }

            int takenOutClosures = 0;
            if (takenOutByRecording.Count > 0)
            {
                ParsekScenario scenario = ParsekScenario.Instance;
                takenOutClosures = CollectTakenOutClosures(crewRows, takenOutByRecording,
                    EffectiveState.ComputeSupersededRecordingIdsByRelation(recordings,
                        ReferenceEquals(scenario, null) ? null : scenario.RecordingSupersedes),
                    recoveryClosures);
            }
            if (takenOutClosures > 0)
            {
                ParsekLog.Verbose(Tag,
                    $"PrePass: {takenOutClosures.ToString(CultureInfo.InvariantCulture)} kerbal(s) taken out of a " +
                    "ship alive are free once that recording is over");
            }

            if (kscRetiredEndUTs.Count > 0)
            {
                var treeIdByRecordingId = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var kvp in recordingMeta)
                    treeIdByRecordingId[kvp.Key] = kvp.Value.TreeId;
                int recoveryRowWins;
                int retiredClosures = CollectKscRetirementClosures(
                    crewRows, kscRetiredEndUTs, recoveryClosures, treeIdByRecordingId,
                    out recoveryRowWins, takenOutByRecording);
                ParsekLog.Verbose(Tag,
                    $"PrePass: {kscRetiredEndUTs.Count.ToString(CultureInfo.InvariantCulture)} KSC-retired " +
                    $"recording(s) free {retiredClosures.ToString(CultureInfo.InvariantCulture)} aboard crew " +
                    "hold(s) at their EndUT (no ledger row); " +
                    $"recordedRecoveryWins={recoveryRowWins.ToString(CultureInfo.InvariantCulture)}");
            }

            int claimCount = CollectDockClaims(RecordingStore.CommittedTrees, crewRows);
            if (claimCount > 0)
            {
                ParsekLog.Verbose(Tag,
                    $"PrePass: {claimCount.ToString(CultureInfo.InvariantCulture)} dock claim(s) on " +
                    "recorded vessels can end an open-ended hold the claimed vessel carried");
            }

            int splitParents = CollectSplitBranchPointsByParent(RecordingStore.CommittedTrees);
            if (splitParents > 0)
            {
                ParsekLog.Verbose(Tag,
                    $"PrePass: {splitParents.ToString(CultureInfo.InvariantCulture)} recording(s) are " +
                    "the parent of a split branch point (a kerbal a child carried away mid-flight " +
                    "ends that recording's hold at the child's start)");
            }

            int handoffs = CollectSplitHandoffs(crewRows);
            if (handoffs > 0)
            {
                ParsekLog.Verbose(Tag,
                    $"PrePass: {handoffs.ToString(CultureInfo.InvariantCulture)} split-child crew " +
                    "row(s) can end their parent's open-ended hold at the split");
            }

            // The kerbals module never mutates the action list, so no re-sort is needed.
            return false;
        }

        /// <summary>
        /// Processes kerbal ledger actions. KerbalAssignment builds crew
        /// reservations; roster-creating rows are tracked so a tombstone-triggered
        /// roster cleanup only removes kerbals whose surviving ELS no longer has a
        /// matching creation row.
        /// </summary>
        public void ProcessAction(GameAction action)
        {
            if (action == null)
                return;

            NoteUntaggedRecoveryFunds(action);

            string rosterKerbalName;
            if (TryGetRosterCreatedKerbalName(action, out rosterKerbalName))
            {
                ledgerCreatedKerbals.Add(rosterKerbalName);
                // The latest roster-creating row decides whether the name is a rescued
                // kerbal (stock reuses names: a later hire or stand-in is somebody else).
                if (action.Type == GameActionType.KerbalRescue)
                    rescueRecordingByKerbal[rosterKerbalName] = action.RecordingId ?? "";
                else
                    rescueRecordingByKerbal.Remove(rosterKerbalName);
                ParsekLog.Verbose(Tag,
                    $"Roster-created kerbal retained by ledger: '{rosterKerbalName}' type={action.Type}");
                return;
            }

            if (action.Type == GameActionType.KerbalExperience)
            {
                AccumulateCareerEntries(action);
                return;
            }

            if (action.Type != GameActionType.KerbalAssignment)
                return;

            // A tourist row is tourist evidence whether or not it holds him: the spawn path
            // re-creates a missing tourist as a tourist, never as hired crew.
            bool touristRow = IsTouristRole(action.KerbalRole);
            if (touristRow && !string.IsNullOrEmpty(action.KerbalName))
                touristPassengers.Add(action.KerbalName);

            if (!RoleHoldsKerbal(action.KerbalRole))
                return;

            string recordingId = action.RecordingId;
            if (string.IsNullOrEmpty(recordingId)) return;

            // Look up recording metadata (skip if not found — orphaned action)
            RecordingMeta meta;
            if (!recordingMeta.TryGetValue(recordingId, out meta))
                return;

            string name = action.KerbalName;
            if (string.IsNullOrEmpty(name)) return;

            // A looped recording holds its crew exactly like a non-looping one, for the span
            // its real first run occupied (LOOP-RECORDING-CREW-NEVER-RESERVED; design 12.7,
            // operator ruling 2026-09-27: the per-recording Loop toggle is visual only). The
            // later loop replays are ghosts and reserve nobody: the hold is built once from
            // this row and the recording's own StartUT / EndUT, never per cycle.
            if (meta.IsLoop)
            {
                ParsekLog.Verbose(Tag,
                    $"Loop recording holds crew like its real first run: '{name}' recording '{recordingId}' " +
                    $"span={FormatClockUT(meta.StartUT)}..{FormatClockUT(meta.EndUT)} " +
                    $"endState={action.KerbalEndStateField} (loop replays are ghost-only, no per-cycle hold)");
            }

            KerbalEndState endState = action.KerbalEndStateField;
            NoteSeatedStandIns(recordingId, meta.EndUT, endState);

            // The flight holds the kerbal who flew it (design 9.2).
            HashSet<string> namedByRows = null;
            if (kerbalsNamedByRows != null) kerbalsNamedByRows.TryGetValue(recordingId, out namedByRows);
            List<CrewSeat> seats = RecordedSeatsOf(recordingId);
            List<string> fliers = FliersOfRow(name, seats, namedByRows);
            NoteWhoFlew(recordingId, seats, fliers == null ? name : null);
            if (fliers == null)
            {
                HoldForFlight(name, meta, recordingId, endState, touristRow);
                return;
            }
            for (int i = 0; i < fliers.Count; i++)
                HoldForFlight(fliers[i], meta, recordingId, endState, touristRow);
        }

        /// <summary>Keeps who flew a flight, for O(1) lookup in ComputeRetiredSet: the kerbals who
        /// sat in its seats, and the one a row names that stands as it is. A flight that does not
        /// say who sat there gives the names in its crew.</summary>
        private void NoteWhoFlew(string recordingId, List<CrewSeat> seats, string rowName)
        {
            if (rowName != null) allRecordingCrew.Add(rowName);
            for (int i = 0; seats != null && i < seats.Count; i++)
                allRecordingCrew.Add(seats[i].Flier);
            HashSet<string> rawCrew;
            if (seats == null && rawRecordingCrew.TryGetValue(recordingId, out rawCrew))
                allRecordingCrew.UnionWith(rawCrew);
        }

        /// <summary>
        /// Resolves the hold one recorded flight puts on a kerbal aboard it, from its end state and
        /// everything that can end it early, and files it (<see cref="MergeHold"/>).
        /// </summary>
        private void HoldForFlight(string name, RecordingMeta meta, string recordingId,
            KerbalEndState endState, bool touristRow)
        {
            if (IsFlightOfAGoneStandIn(name, meta, recordingId, endState))
                return;

            // Map end states to reservation parameters:
            //   Dead      -> stock respawn on at the death (stamped on the recording):
            //                temporary, endUT = death UT (rec.EndUT) + stamped timer;
            //                respawn off or no stamp -> permanent,
            //                endUT = infinity (an open-ended co-row makes it permanent
            //                too, decided after the merge in ResolveOpenEndedRespawnDeaths)
            //   Recovered -> temporary, endUT = rec.EndUT
            //   Aboard    -> open-ended temporary, endUT = infinity (crew still on vessel)
            //   Unknown   -> open-ended temporary (conservative); Aboard / Unknown end at
            //                the split when a child of this recording carries the kerbal on
            // A loop changes none of this, on this recording or elsewhere in its chain: the
            // loop is visual only, the first run is the real flight and its tip spawns
            // (design 12.7, operator ruling 2026-09-27).
            bool dead = endState == KerbalEndState.Dead;
            double deathRespawnUT = double.NaN;
            string deathPolicy = null;
            if (dead)
            {
                deathRespawnUT = ResolveDeathRespawnUT(
                    meta.DeathRespawns, meta.DeathRespawnSeconds, meta.EndUT, out deathPolicy);
            }
            bool permanent = dead && double.IsNaN(deathRespawnUT);
            GameAction terminatedRow = null;
            double terminatedUT = double.NaN;
            // Use recording's double-precision EndUT (not action's float EndUT)
            double endUT = endState == KerbalEndState.Recovered
                ? meta.EndUT : double.PositiveInfinity;
            if (dead && !permanent)
                endUT = deathRespawnUT;

            if (dead)
            {
                ParsekLog.Verbose(Tag,
                    permanent
                        ? $"Death hold: '{name}' recording '{recordingId}' is permanent " +
                          $"(respawn suppressed: {deathPolicy})"
                        : $"Death hold: '{name}' recording '{recordingId}' respawn scheduled " +
                          $"deathUT={FormatClockUT(meta.EndUT)} respawnUT={FormatClockUT(deathRespawnUT)} " +
                          $"timer={meta.DeathRespawnSeconds.ToString("R", CultureInfo.InvariantCulture)} " +
                          $"({deathPolicy})");
            }

            // Design 9.3: an open-ended (Aboard / Unknown) hold ends when the kerbal is
            // recovered from a real vessel continuing this flight's tree
            // (KERBAL-ABOARD-RESERVATION-OUTLIVES-THE-REAL-VESSEL).
            // A recording that ended at a split (staging, undock, EVA, dock) handed the kerbal
            // to the child of that branch point that carries him on: its Aboard / Unknown row
            // ends at the split and the child's own row (Dead with or without respawn,
            // Recovered, still Aboard) decides the rest. Without this the parent's Unknown
            // row, which starts before any death on the child, kept the hold open-ended.
            bool handedOff = false;
            if (!permanent
                && (endState == KerbalEndState.Aboard || endState == KerbalEndState.Unknown))
            {
                string handoffChild;
                bool atMergePastTolerance;
                double handoffUT = ResolveSplitHandoffUT(
                    splitHandoffs, meta.TreeId, meta.ChildBranchPointId, meta.EndUT, name,
                    out handoffChild, out atMergePastTolerance);
                if (!double.IsPositiveInfinity(handoffUT))
                {
                    endUT = handoffUT;
                    handedOff = true;
                    ParsekLog.Verbose(Tag,
                        $"Reservation bounded by split handoff: '{name}' recording '{recordingId}' " +
                        $"({endState}) endUT={handoffUT.ToString("F1", CultureInfo.InvariantCulture)} " +
                        $"bp='{meta.ChildBranchPointId}' child='{handoffChild}'" +
                        (atMergePastTolerance
                            ? " (merge parent ended past the child start: accepted at a Dock / Board point)"
                            : ""));
                }
            }

            // The recording flew on past a split whose child carried the kerbal away (a
            // decoupled crew cabin): its Unknown row ends at that child's start.
            if (!permanent && !handedOff && endState == KerbalEndState.Unknown)
            {
                List<string> splitBps;
                if (splitBranchPointsByParent.TryGetValue(recordingId, out splitBps))
                {
                    string midChild, midBp;
                    double windowStartUT = meta.StartUT;
                    double chainStartUT;
                    if (splitChainStartByRecording.TryGetValue(recordingId, out chainStartUT)
                        && (double.IsNaN(windowStartUT) || chainStartUT < windowStartUT))
                        windowStartUT = chainStartUT;
                    double midUT = ResolveMidFlightSplitHandoffUT(
                        splitHandoffs, meta.TreeId, splitBps, windowStartUT, meta.EndUT, name,
                        out midChild, out midBp);
                    if (!double.IsPositiveInfinity(midUT))
                    {
                        endUT = midUT;
                        handedOff = true;
                        ParsekLog.Verbose(Tag,
                            $"Reservation bounded by mid-flight split handoff: '{name}' recording '{recordingId}' " +
                            $"({endState}) endUT={midUT.ToString("F1", CultureInfo.InvariantCulture)} " +
                            $"bp='{midBp}' child='{midChild}'");
                    }
                }
            }

            // A later dock claims the vessel this recording left the kerbal on, and the
            // docked recording carries him on (a rescue that docks and takes him aboard, in
            // this tree or another): the hold ends at the dock and the docking mission's own
            // rows decide the rest (CROSS-TREE-CREW-TRANSFER-STRANDS-RESERVATION). A later
            // mission that records the vessel itself (it joined that mission's tree, e.g.
            // after a `]` switch) claims it the same way at that recording's start
            // (GC6-FOREIGN-TREE-RECORDING-KEEPS-OPEN-HOLD).
            if (!permanent && !handedOff
                && (endState == KerbalEndState.Aboard || endState == KerbalEndState.Unknown))
            {
                DockClaim claim;
                double dockUT = ResolveDockClaimHandoffUT(
                    dockClaims, rowKerbalsByRecording, recordingId, meta.TreeId,
                    meta.VesselPid, meta.VesselGuid, meta.EndUT, name, out claim);
                if (!double.IsPositiveInfinity(dockUT))
                {
                    endUT = dockUT;
                    handedOff = true;
                    ParsekLog.Verbose(Tag,
                        claim.ForeignVesselRecording
                            ? $"Reservation bounded by foreign recording of the vessel: '{name}' recording '{recordingId}' " +
                              $"({endState}) endUT={dockUT.ToString("F1", CultureInfo.InvariantCulture)} " +
                              $"tree='{claim.TreeId}' child='{claim.MergedChildRecordingId}' " +
                              $"pid={claim.TargetPid.ToString(CultureInfo.InvariantCulture)}"
                            : $"Reservation bounded by cross-tree dock handoff: '{name}' recording '{recordingId}' " +
                              $"({endState}) endUT={dockUT.ToString("F1", CultureInfo.InvariantCulture)} " +
                              $"bp='{claim.BranchPointId}' tree='{claim.TreeId}' child='{claim.MergedChildRecordingId}'");
                }
            }

            if (!permanent && !handedOff
                && (endState == KerbalEndState.Aboard || endState == KerbalEndState.Unknown))
            {
                RecoveryClosure closing;
                double closedAtUT = ResolveRecoveryClosureUT(name, recordingId, meta, endState, out closing);
                if (!double.IsPositiveInfinity(closedAtUT))
                {
                    endUT = closedAtUT;
                    string closedBy = closing.IsKscRetirement ? "KSC retirement"
                        : closing.IsTermination
                            ? closing.TerminatedRow?.Type == GameActionType.VesselDestroyed ? "loss of the ship"
                                : closing.TerminatedRow?.Type == GameActionType.VesselDamaged ? "loss of the part he was in"
                                : "termination"
                        : closing.IsTakenOut ? "leaving the ship" : "recovery";
                    ParsekLog.Verbose(Tag,
                        $"Reservation bounded by {closedBy}: '{name}' recording '{recordingId}' " +
                        $"({endState}) endUT={closedAtUT.ToString("F1", CultureInfo.InvariantCulture)} " +
                        $"owner='{closing.OwnerRecordingId}'");
                    terminatedRow = closing.TerminatedRow;
                    terminatedUT = closedAtUT;
                    ResolveTerminationLoss(terminatedRow, name, recordingId, ref permanent, ref endUT, ref deathRespawnUT);
                }
            }

            // An open-ended non-death row: remember when it starts, so the post-merge rule
            // can tell a row that spans the dead window from a post-respawn reuse.
            double openEndedStartUT = (!dead && !permanent && double.IsPositiveInfinity(endUT))
                ? meta.StartUT : double.NaN;

            MergeHold(name, meta, recordingId, endState, permanent, endUT, deathRespawnUT,
                openEndedStartUT, touristRow);

            // A death row already names the kerbal who sat there, so the owner's end is not his.
            if (!dead)
                HoldStandInsNamedAboard(name, meta, recordingId, endState, terminatedRow != null ? terminatedUT : endUT,
                    openEndedStartUT, terminatedRow);
        }

        /// <summary>
        /// Stock made the kerbals aboard a terminated ship Missing, and killed those aboard a
        /// destroyed one, with the same respawn time: one the row names is lost until
        /// his respawn, or for good, exactly as a recorded death (owner ruling S8). Anybody else
        /// keeps the end he has: the termination.
        /// </summary>
        private static void ResolveTerminationLoss(GameAction terminated, string name, string recordingId,
            ref bool permanent, ref double endUT, ref double deathRespawnUT)
        {
            if (terminated == null || !terminated.CrewRespawns.HasValue || !terminated.LosesKerbal(name))
                return;
            string policy;
            deathRespawnUT = ResolveDeathRespawnUT(
                terminated.CrewRespawns, terminated.CrewRespawnSeconds, terminated.UT, out policy);
            permanent = double.IsNaN(deathRespawnUT);
            endUT = permanent ? double.PositiveInfinity : deathRespawnUT;
            ParsekLog.Verbose(Tag,
                $"Termination hold: '{name}' recording '{recordingId}' terminatedUT={FormatClockUT(terminated.UT)} " +
                (permanent ? "is permanent" : $"respawnUT={FormatClockUT(deathRespawnUT)}") + $" ({policy})");
        }

        /// <summary>
        /// Files one flight's resolved hold under <paramref name="name"/>: a new reservation, or
        /// the merge into the one he has (latest end, permanent wins, latest respawn instant,
        /// earliest open-ended co-row start).
        /// </summary>
        private void MergeHold(string name, RecordingMeta meta, string recordingId, KerbalEndState endState,
            bool permanent, double endUT, double deathRespawnUT, double openEndedStartUT, bool touristRow)
        {
            bool dead = endState == KerbalEndState.Dead;
            NoteFlightSpan(name, meta, permanent, endUT);
            NoteHoldBeforeHeJoinsAgain(name, meta.StartUT, permanent ? double.PositiveInfinity : endUT);
            string standsInFor = dead ? null : FindChainOwner(name);
            if (standsInFor != null)
                ParsekLog.Verbose(Tag,
                    $"Stand-in hold: '{name}' flew recording '{recordingId}' in the seat of '{standsInFor}' " +
                    $"and is held to its end (endUT={FormatClockUT(endUT)} {endState})");
            KerbalReservation existing;
            if (reservations.TryGetValue(name, out existing))
            {
                // Merge: take max endUT, permanent wins, latest respawn instant kept,
                // earliest open-ended co-row start kept
                if (permanent) existing.IsPermanent = true;
                if (touristRow) existing.IsTouristPassenger = true;
                AddRowTreeEnd(existing.RowTreeEndUT, meta);
                if (!double.IsNaN(openEndedStartUT)
                    && (double.IsNaN(existing.OpenEndedCoRowStartUT)
                        || openEndedStartUT < existing.OpenEndedCoRowStartUT))
                    existing.OpenEndedCoRowStartUT = openEndedStartUT;
                if (endUT > existing.ReservedUntilUT) existing.ReservedUntilUT = endUT;
                if (!double.IsNaN(deathRespawnUT)
                    && (double.IsNaN(existing.DeathRespawnUT) || deathRespawnUT > existing.DeathRespawnUT))
                    existing.DeathRespawnUT = deathRespawnUT;
                existing.LatestRowStartUT = LaterRowStartUT(existing.LatestRowStartUT, meta.StartUT);
                int extendedRows;
                extendedRowCounts.TryGetValue(name, out extendedRows);
                extendedRowCounts[name] = extendedRows + 1;
            }
            else
            {
                reservations[name] = new KerbalReservation
                {
                    KerbalName = name,
                    ReservedUntilUT = endUT,
                    IsPermanent = permanent,
                    DeathRespawnUT = deathRespawnUT,
                    OpenEndedCoRowStartUT = openEndedStartUT,
                    IsTouristPassenger = touristRow,
                    LatestRowStartUT = LaterRowStartUT(double.NaN, meta.StartUT)
                };
                AddRowTreeEnd(reservations[name].RowTreeEndUT, meta);
                ParsekLog.Verbose(Tag,
                    $"Reservation: '{name}' endUT={( permanent ? "INDEFINITE" : endUT.ToString("F1") )} " +
                    $"({endState}" +
                    $"{(dead && !permanent ? ", respawn at " + FormatClockUT(deathRespawnUT) : "")}), " +
                    $"recording '{recordingId}'" +
                    (touristRow ? " (tourist passenger: held, no stand-in)" : ""));
            }
        }

        /// <summary>
        /// Collects the <see cref="GameActionType.KerbalRecovered"/> rows of a walk's action
        /// list into <paramref name="into"/> (kerbal -> closures). Rows without a kerbal
        /// name, owner recording or finite UT are ignored. Returns the rows collected. Pure.
        /// </summary>
        internal static int CollectRecoveryClosures(
            IReadOnlyList<GameAction> actions,
            Dictionary<string, List<RecoveryClosure>> into)
        {
            if (actions == null || into == null) return 0;
            int collected = 0;
            for (int i = 0; i < actions.Count; i++)
            {
                var a = actions[i];
                if (a == null || a.Type != GameActionType.KerbalRecovered) continue;
                if (string.IsNullOrEmpty(a.KerbalName) || string.IsNullOrEmpty(a.RecordingId))
                    continue;
                if (double.IsNaN(a.UT) || double.IsInfinity(a.UT)) continue;

                List<RecoveryClosure> list;
                if (!into.TryGetValue(a.KerbalName, out list))
                {
                    list = new List<RecoveryClosure>();
                    into[a.KerbalName] = list;
                }
                list.Add(new RecoveryClosure { OwnerRecordingId = a.RecordingId, RecoveryUT = a.UT });
                collected++;
            }
            return collected;
        }

        /// <summary>
        /// Crew side of a player termination (SPAWNED-VESSEL-TERMINATED-RESPAWNS): for every
        /// <see cref="GameActionType.VesselTerminated"/> row (owner recording, finite UT) and
        /// every <see cref="GameActionType.KerbalAssignment"/> row of that owner whose kerbal
        /// is still aboard at the end (Aboard, or Unknown) and is held
        /// (<see cref="RoleHoldsKerbal(string)"/>), adds a closure owned by the owner at the
        /// row's UT, flagged <see cref="RecoveryClosure.IsTermination"/>.
        /// <see cref="RecoveryClosesHold"/> then scopes it exactly like a recovery (the owner
        /// and the earlier segments of its tree), except on a ship that came off the terminated one
        /// and has him aboard (<see cref="IsShipHeLeft"/>). Without it the hold of a terminated
        /// vessel's crew stayed open forever, since the vessel no longer respawns for a later
        /// recovery to close it. It is not a recovery. The closure carries the row, which
        /// <see cref="HoldForFlight"/> turns into the loss stock gave each kerbal really aboard.
        /// A tombstoned row is absent from the walk's action list, so the hold reopens with
        /// it. One closure per (kerbal, owner): the earliest row. A kerbal a crew mod had taken
        /// out before was not aboard and gets none (<see cref="IsTakenOutAliveRow"/>). Returns the
        /// closures added.
        /// <para>A <see cref="GameActionType.VesselDestroyed"/> row does the same for the recording of
        /// the ship that was lost (<see cref="GameAction.LostRecordingId"/>; its own recording is the
        /// flight that did it). One without the crew stamp, from before it, closes nothing: nobody
        /// knows whether the crew died with the ship.</para>
        /// <para>A <see cref="GameActionType.VesselDamaged"/> row closes only the holds of the kerbals
        /// it names (<see cref="GameAction.LosesKerbal"/>): the ship and everybody else aboard live on
        /// until a later row of the three.</para>
        /// Pure.
        /// </summary>
        internal static int CollectTerminationClosures(
            IReadOnlyList<GameAction> actions,
            Dictionary<string, List<RecoveryClosure>> into,
            IReadOnlyDictionary<string, Recording> takenOutByRecording = null)
        {
            if (actions == null || into == null) return 0;
            var terminatedByOwner = new Dictionary<string, GameAction>(StringComparer.Ordinal);
            List<GameAction> damages = null;
            for (int i = 0; i < actions.Count; i++)
            {
                var a = actions[i];
                if (a == null) continue;
                string owner = a.Type == GameActionType.VesselTerminated ? a.RecordingId
                    : (a.Type == GameActionType.VesselDestroyed || a.Type == GameActionType.VesselDamaged)
                        && a.CrewRespawns.HasValue ? a.LostRecordingId : null;
                if (string.IsNullOrEmpty(owner)) continue;
                if (double.IsNaN(a.UT) || double.IsInfinity(a.UT)) continue;
                if (a.Type == GameActionType.VesselDamaged)
                {
                    (damages ?? (damages = new List<GameAction>())).Add(a);
                    continue;
                }
                GameAction prior;
                if (!terminatedByOwner.TryGetValue(owner, out prior) || a.UT < prior.UT)
                    terminatedByOwner[owner] = a;
            }
            if (terminatedByOwner.Count == 0 && damages == null) return 0;

            int added = 0;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < actions.Count; i++)
            {
                var a = actions[i];
                if (a == null || a.Type != GameActionType.KerbalAssignment) continue;
                if (string.IsNullOrEmpty(a.KerbalName) || string.IsNullOrEmpty(a.RecordingId)) continue;
                if (!RoleHoldsKerbal(a.KerbalRole)) continue;
                if (a.KerbalEndStateField != KerbalEndState.Aboard
                    && a.KerbalEndStateField != KerbalEndState.Unknown)
                    continue;
                if (IsTakenOutAliveRow(a, takenOutByRecording)) continue;
                GameAction terminated;
                terminatedByOwner.TryGetValue(a.RecordingId, out terminated);
                for (int d = 0; damages != null && d < damages.Count; d++)
                    if (string.Equals(damages[d].LostRecordingId, a.RecordingId, StringComparison.Ordinal)
                        && damages[d].LosesKerbal(a.KerbalName)
                        && (terminated == null || damages[d].UT < terminated.UT))
                        terminated = damages[d];
                if (terminated == null) continue;
                if (!seen.Add(a.KerbalName + "|" + a.RecordingId)) continue;

                List<RecoveryClosure> list;
                if (!into.TryGetValue(a.KerbalName, out list))
                {
                    list = new List<RecoveryClosure>();
                    into[a.KerbalName] = list;
                }
                list.Add(new RecoveryClosure
                {
                    OwnerRecordingId = a.RecordingId,
                    RecoveryUT = terminated.UT,
                    IsTermination = true,
                    TerminatedRow = terminated,
                });
                added++;
            }
            return added;
        }

        /// <summary>
        /// Is <paramref name="row"/> the open row of a kerbal a crew mod took out of that ship alive?
        /// What happens to the ship afterwards (terminated, parked at the KSC) is not his, and a
        /// closure for it would also end his hold on another ship of the mission he boarded since:
        /// <see cref="CollectTakenOutClosures"/> alone ends his holds. Pure.
        /// </summary>
        private static bool IsTakenOutAliveRow(
            GameAction row, IReadOnlyDictionary<string, Recording> takenOutByRecording)
        {
            Recording rec;
            return takenOutByRecording != null
                && row.KerbalEndStateField == KerbalEndState.Unknown
                && takenOutByRecording.TryGetValue(row.RecordingId, out rec)
                && CrewTakenOutList.Contains(rec.CrewTakenOutAlive, row.KerbalName);
        }

        /// <summary>
        /// Crew side of a kerbal a crew mod took out of his ship alive
        /// (<see cref="Recording.CrewTakenOutAlive"/>): for every
        /// <see cref="GameActionType.KerbalAssignment"/> row of a recording that carries the entry
        /// and does not say he is aboard or dead, adds up to two closures flagged
        /// <see cref="RecoveryClosure.IsTakenOut"/>.
        /// <para>One at the recording's EndUT for that recording's own open hold alone
        /// (<see cref="RecoveryClosure.OwnHoldOnly"/>).</para>
        /// <para>One at the UT he left, for the open holds of the earlier parts of the same flight,
        /// which no <see cref="GameActionType.KerbalRecovered"/> row ever ends;
        /// <see cref="RecoveryClosesHold"/> scopes it like a recovery. Never at the EndUT: he may be
        /// aboard another ship of the mission by then. An entry at the recording's start is the copy a
        /// cut leaves on the later half (<see cref="CrewTakenOutList.SplitAtUT"/>) and adds none: the
        /// earlier half carries the real time. A recording in
        /// <paramref name="supersededRecordingIds"/> adds none either: a flight a Re-Fly replaced can
        /// have a crew row again after a load, and he did not leave the new flight.</para>
        /// Returns the kerbals freed. Pure.
        /// </summary>
        internal static int CollectTakenOutClosures(
            IReadOnlyList<GameAction> actions,
            IReadOnlyDictionary<string, Recording> takenOutByRecording,
            ICollection<string> supersededRecordingIds,
            Dictionary<string, List<RecoveryClosure>> into)
        {
            if (actions == null || into == null || takenOutByRecording == null || takenOutByRecording.Count == 0)
                return 0;
            int freed = 0;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < actions.Count; i++)
            {
                var a = actions[i];
                if (a == null || a.Type != GameActionType.KerbalAssignment
                    || (a.KerbalEndStateField != KerbalEndState.Unknown
                        && a.KerbalEndStateField != KerbalEndState.Recovered)) continue;
                if (string.IsNullOrEmpty(a.KerbalName) || string.IsNullOrEmpty(a.RecordingId)) continue;
                Recording rec;
                if (!takenOutByRecording.TryGetValue(a.RecordingId, out rec)) continue;
                int at = CrewTakenOutList.IndexOf(rec.CrewTakenOutAlive, a.KerbalName);
                if (at < 0 || !seen.Add(a.KerbalName + "|" + a.RecordingId)) continue;

                List<RecoveryClosure> list;
                if (!into.TryGetValue(a.KerbalName, out list))
                {
                    list = new List<RecoveryClosure>();
                    into[a.KerbalName] = list;
                }
                list.Add(new RecoveryClosure
                {
                    OwnerRecordingId = a.RecordingId,
                    RecoveryUT = rec.EndUT,
                    IsTakenOut = true,
                    OwnHoldOnly = true,
                });
                freed++;

                double leftUT = rec.CrewTakenOutAlive[at].UT;
                if (leftUT <= rec.StartUT
                    || (supersededRecordingIds != null && supersededRecordingIds.Contains(a.RecordingId)))
                    continue;
                list.Add(new RecoveryClosure
                {
                    OwnerRecordingId = a.RecordingId,
                    RecoveryUT = leftUT,
                    IsTakenOut = true,
                });
            }
            return freed;
        }

        /// <summary>
        /// Crew side of the KSC retirement ruling (operator, 2026-09-23): for every
        /// <see cref="GameActionType.KerbalAssignment"/> row of a retired recording
        /// (<paramref name="retiredEndUTByRecordingId"/>: recording id -> its EndUT) whose
        /// kerbal is still aboard at the end (Aboard, or Unknown), adds an in-memory closure
        /// owned by that recording at its EndUT. <see cref="RecoveryClosesHold"/> then ends
        /// the kerbal's open-ended hold from the retired recording itself and from the
        /// earlier segments of the same flight (same tree, ended by then) at EndUT, exactly
        /// as a <see cref="GameActionType.KerbalRecovered"/> row would, while a later flight
        /// keeps its own hold. Dead / Recovered rows and rows that hold nobody
        /// (<see cref="RoleHoldsKerbal(string)"/>) are untouched, no ledger row is written,
        /// and one closure is added per (kerbal, recording).
        ///
        /// <para>A kerbal whose committed timeline already records his recovery from this
        /// flight (a <see cref="GameActionType.KerbalRecovered"/> row that
        /// <see cref="RecoveryClosesHold"/> puts in the retired recording's scope: the vessel
        /// WAS real until the player recovered it, later than the trimmed EndUT) gets no
        /// synthetic closure and is bounded by that recorded recovery; the ruling covers a
        /// parked flight that never becomes a real vessel
        /// (<paramref name="recordedRecoveryWins"/>). A tourist is treated exactly like crew:
        /// held until his recorded recovery when there is one (a held tourist stays Assigned
        /// after a rewind, owner ruling 2026-10-25), else closed at EndUT, so no tourist hold
        /// is left without an end. <paramref name="treeIdByRecordingId"/>
        /// (committed recording id -> tree id) scopes a recovery row owned by another
        /// recording of the same tree; null scopes only the retired recording's own rows.
        /// Returns the closures added. Pure.</para>
        /// </summary>
        internal static int CollectKscRetirementClosures(
            IReadOnlyList<GameAction> actions,
            IReadOnlyDictionary<string, double> retiredEndUTByRecordingId,
            Dictionary<string, List<RecoveryClosure>> into,
            IReadOnlyDictionary<string, string> treeIdByRecordingId,
            out int recordedRecoveryWins,
            IReadOnlyDictionary<string, Recording> takenOutByRecording = null)
        {
            recordedRecoveryWins = 0;
            if (actions == null || retiredEndUTByRecordingId == null || into == null)
                return 0;
            if (retiredEndUTByRecordingId.Count == 0)
                return 0;

            // The recorded recoveries, read from the actions (not from `into`, which may
            // already hold synthetic closures).
            var recorded = new Dictionary<string, List<RecoveryClosure>>(StringComparer.Ordinal);
            CollectRecoveryClosures(actions, recorded);

            int added = 0;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < actions.Count; i++)
            {
                var a = actions[i];
                if (a == null || a.Type != GameActionType.KerbalAssignment) continue;
                if (string.IsNullOrEmpty(a.KerbalName) || string.IsNullOrEmpty(a.RecordingId)) continue;
                if (!RoleHoldsKerbal(a.KerbalRole)) continue;
                if (a.KerbalEndStateField != KerbalEndState.Aboard
                    && a.KerbalEndStateField != KerbalEndState.Unknown)
                    continue;
                if (IsTakenOutAliveRow(a, takenOutByRecording)) continue;

                double endUT;
                if (!retiredEndUTByRecordingId.TryGetValue(a.RecordingId, out endUT)) continue;
                if (double.IsNaN(endUT) || double.IsInfinity(endUT)) continue;
                if (!seen.Add(a.KerbalName + "|" + a.RecordingId)) continue;

                double recoveryUT;
                string recoveryOwner;
                if (TryFindRecordedRecoveryInScope(recorded, a.KerbalName, a.RecordingId, endUT,
                        treeIdByRecordingId, out recoveryOwner, out recoveryUT))
                {
                    recordedRecoveryWins++;
                    ParsekLog.Verbose(Tag,
                        $"KSC retirement: '{a.KerbalName}' of recording '{a.RecordingId}' keeps his " +
                        $"recorded recovery (owner='{recoveryOwner}' " +
                        $"recoveryUT={recoveryUT.ToString("F1", CultureInfo.InvariantCulture)}) instead of " +
                        $"a closure at EndUT={endUT.ToString("F1", CultureInfo.InvariantCulture)}");
                    continue;
                }

                List<RecoveryClosure> list;
                if (!into.TryGetValue(a.KerbalName, out list))
                {
                    list = new List<RecoveryClosure>();
                    into[a.KerbalName] = list;
                }
                list.Add(new RecoveryClosure
                {
                    OwnerRecordingId = a.RecordingId,
                    RecoveryUT = endUT,
                    IsKscRetirement = true,
                    AboardRetiredShip = a.KerbalEndStateField == KerbalEndState.Aboard,
                });
                added++;
            }
            return added;
        }

        /// <summary>
        /// True when <paramref name="recorded"/> (kerbal -> recorded
        /// <see cref="GameActionType.KerbalRecovered"/> closures) holds a recovery of
        /// <paramref name="kerbalName"/> that <see cref="RecoveryClosesHold"/> puts in the
        /// scope of the hold from <paramref name="holdRecordingId"/> ending at
        /// <paramref name="holdEndUT"/>; reports the earliest such recovery. A recovery owned
        /// by a recording <paramref name="treeIdByRecordingId"/> does not know (not
        /// committed) counts only when it is the hold's own recording. Pure.
        /// </summary>
        internal static bool TryFindRecordedRecoveryInScope(
            IReadOnlyDictionary<string, List<RecoveryClosure>> recorded,
            string kerbalName,
            string holdRecordingId,
            double holdEndUT,
            IReadOnlyDictionary<string, string> treeIdByRecordingId,
            out string ownerRecordingId,
            out double recoveryUT)
        {
            ownerRecordingId = null;
            recoveryUT = double.PositiveInfinity;
            if (recorded == null || string.IsNullOrEmpty(kerbalName)) return false;
            List<RecoveryClosure> closures;
            if (!recorded.TryGetValue(kerbalName, out closures) || closures == null) return false;

            string holdTreeId = null;
            if (treeIdByRecordingId != null)
                treeIdByRecordingId.TryGetValue(holdRecordingId ?? "", out holdTreeId);
            for (int i = 0; i < closures.Count; i++)
            {
                var c = closures[i];
                if (c.IsKscRetirement || c.IsTermination || c.IsTakenOut) continue;
                string ownerTreeId = null;
                bool ownerKnown = treeIdByRecordingId != null
                    && treeIdByRecordingId.TryGetValue(c.OwnerRecordingId ?? "", out ownerTreeId);
                if (!ownerKnown
                    && !string.Equals(c.OwnerRecordingId, holdRecordingId, StringComparison.Ordinal))
                    continue;
                if (!RecoveryClosesHold(holdRecordingId, holdTreeId, holdEndUT,
                        c.OwnerRecordingId, ownerTreeId, c.RecoveryUT))
                    continue;
                if (c.RecoveryUT < recoveryUT)
                {
                    recoveryUT = c.RecoveryUT;
                    ownerRecordingId = c.OwnerRecordingId;
                }
            }
            return ownerRecordingId != null;
        }

        /// <summary>
        /// Does a recovery (owner recording <paramref name="ownerRecordingId"/> in tree
        /// <paramref name="ownerTreeId"/>, at <paramref name="recoveryUT"/>) end the
        /// open-ended hold a flight (<paramref name="holdRecordingId"/>, tree
        /// <paramref name="holdTreeId"/>, ending <paramref name="holdEndUT"/>) put on the
        /// recovered kerbal?
        ///
        /// <para>Scope is the owner's own mission: the owner recording itself, or any
        /// recording of the same tree (the chain segments and optimizer splits of one
        /// launch, an EVA that re-boarded, a crew transfer inside the mission). A flight in
        /// ANOTHER tree is never closed - a kerbal the player stranded on another mission
        /// stays stranded until that mission's own vessel comes home, and a stand-in whose
        /// recovered name reverse-maps to that owner cannot free him. The held flight must
        /// also have ENDED by the recovery (within
        /// <see cref="RecoveryClosureEndToleranceSeconds"/>): a later flight keeps its own
        /// hold and the reservation keeps its max-end merge. Pure.</para>
        /// </summary>
        internal static bool RecoveryClosesHold(
            string holdRecordingId,
            string holdTreeId,
            double holdEndUT,
            string ownerRecordingId,
            string ownerTreeId,
            double recoveryUT)
        {
            if (string.IsNullOrEmpty(holdRecordingId) || string.IsNullOrEmpty(ownerRecordingId))
                return false;
            if (double.IsNaN(recoveryUT) || double.IsInfinity(recoveryUT)) return false;
            if (double.IsNaN(holdEndUT) || holdEndUT > recoveryUT + RecoveryClosureEndToleranceSeconds)
                return false;
            if (string.Equals(holdRecordingId, ownerRecordingId, StringComparison.Ordinal))
                return true;
            return !string.IsNullOrEmpty(ownerTreeId)
                && string.Equals(holdTreeId, ownerTreeId, StringComparison.Ordinal);
        }

        /// <summary>
        /// The earliest recovery (this walk's <see cref="GameActionType.KerbalRecovered"/>
        /// rows) that closes <paramref name="kerbalName"/>'s open-ended hold from
        /// <paramref name="recordingId"/>, or +inf when none does. An owner recording that
        /// is no longer committed closes nothing. The termination of a ship he was not aboard
        /// (its row names others) yields to any other closure of his: he flew on elsewhere. The
        /// termination or KSC retirement of the ship he left in this very recording's ship (<see cref="IsShipHeLeft"/>)
        /// does not close this hold at all.
        /// </summary>
        private double ResolveRecoveryClosureUT(
            string kerbalName, string recordingId, RecordingMeta holdMeta, KerbalEndState endState,
            out RecoveryClosure closing)
        {
            closing = default(RecoveryClosure);
            List<RecoveryClosure> closures;
            if (!recoveryClosures.TryGetValue(kerbalName, out closures))
                return double.PositiveInfinity;

            double best = double.PositiveInfinity;
            bool bestIsElsewhere = false;
            int shipsHeLeft = 0;
            string shipHeLeft = null;
            bool shipHeLeftRetired = false;
            for (int i = 0; i < closures.Count; i++)
            {
                var c = closures[i];
                RecordingMeta ownerMeta;
                if (!recordingMeta.TryGetValue(c.OwnerRecordingId, out ownerMeta))
                    continue;
                if (c.OwnHoldOnly
                    && !string.Equals(c.OwnerRecordingId, recordingId, StringComparison.Ordinal))
                    continue;
                // A predicted touchdown is measured from its predicted descent start, the
                // same end the recovery row writer picked its owner by.
                if (!RecoveryClosesHold(recordingId, holdMeta.TreeId, holdMeta.RecoveryEndUT,
                        c.OwnerRecordingId, ownerMeta.TreeId, c.RecoveryUT))
                    continue;
                if (IsShipHeLeft(c, ownerMeta, kerbalName, recordingId, holdMeta, endState))
                {
                    shipsHeLeft++;
                    shipHeLeft = c.OwnerRecordingId;
                    shipHeLeftRetired = c.IsKscRetirement;
                    continue;
                }
                bool elsewhere = c.TerminatedRow != null && c.TerminatedRow.CrewRespawns.HasValue
                    && !c.TerminatedRow.LosesKerbal(kerbalName);
                if (double.IsInfinity(best) || (elsewhere == bestIsElsewhere ? c.RecoveryUT < best : bestIsElsewhere))
                {
                    best = c.RecoveryUT;
                    bestIsElsewhere = elsewhere;
                    closing = c;
                }
            }
            if (shipsHeLeft > 0)
                ParsekLog.Verbose(Tag,
                    $"{(shipHeLeftRetired ? "KSC retirement" : "Termination")} does not end the hold: '{kerbalName}' is aboard recording '{recordingId}', " +
                    $"which came off the ship that ended (last='{shipHeLeft}' " +
                    $"shipsHeLeft={shipsHeLeft.ToString(CultureInfo.InvariantCulture)} " +
                    $"closures={closures.Count.ToString(CultureInfo.InvariantCulture)} " +
                    $"endUT={FormatClockUT(best)})");
            return best;
        }

        /// <summary>
        /// Is <paramref name="c"/> the end (terminated, destroyed by another flight, or retired at KSC) of a ship
        /// <paramref name="kerbalName"/> had left in the ship of <paramref name="recordingId"/>, the
        /// recording whose hold is being resolved? That end is not his: his own ship's recovery,
        /// termination or loss ends this hold (TERMINATED-PARENT-FREES-THE-KERBAL-IN-ITS-CABIN).
        /// <para>Only on positive evidence: this recording's end snapshot has him aboard
        /// (<see cref="KerbalEndState.Aboard"/>), it still counts (not replaced by a Re-Fly, not
        /// retired by a rewind) and its ship came off that ship (<see cref="CameOffShip"/>). Never
        /// when the row says he was lost with that ship or the retired ship ended with him aboard (he had gone back), and never for that
        /// ship's own recordings. Anything else keeps the end he had: a row that does not name him is
        /// no evidence by itself, since the owner of a seat an older build's stand-in flew in is not
        /// named either and nothing else would ever end his hold.</para>
        /// </summary>
        private bool IsShipHeLeft(RecoveryClosure c, RecordingMeta endedShip, string kerbalName,
            string recordingId, RecordingMeta holdMeta, KerbalEndState endState)
        {
            if (!(c.IsTermination || (c.IsKscRetirement && !c.AboardRetiredShip)) || endState != KerbalEndState.Aboard
                || string.Equals(c.OwnerRecordingId, recordingId, StringComparison.Ordinal)
                || IsLostWithShip(c.TerminatedRow, kerbalName, recordingId))
                return false;
            bool sameShip = VesselLaunchIdentity.GuidsPositivelySameIdentity(holdMeta.VesselGuid, endedShip.VesselGuid)
                || (holdMeta.VesselPid != 0 && holdMeta.VesselPid == endedShip.VesselPid
                    && !VesselLaunchIdentity.GuidsConclusivelyDiffer(holdMeta.VesselGuid, endedShip.VesselGuid));
            return !sameShip
                && CameOffShip(RecordingStore.FindCommittedTreeById(holdMeta.TreeId), recordingId, c.OwnerRecordingId)
                && EffectiveState.IsOnLiveTimeline(RecordingStore.CommittedRecordings, recordingId);
        }

        /// <summary>
        /// Whether the row names the kerbal as lost with the ship, or names a stand-in of his whom
        /// this recording, an older build's, carries in the seat it files under him.
        /// </summary>
        private bool IsLostWithShip(GameAction terminated, string kerbalName, string recordingId)
        {
            if (terminated == null) return false;
            if (terminated.LosesKerbal(kerbalName)) return true;
            KerbalSlot slot;
            HashSet<string> named;
            if (!slots.TryGetValue(kerbalName, out slot) || slot.Chain == null
                || !rawRecordingCrew.TryGetValue(recordingId, out named)) return false;
            for (int i = 0; i < slot.Chain.Count; i++)
                if (!string.IsNullOrEmpty(slot.Chain[i]) && named.Contains(slot.Chain[i])
                    && terminated.LosesKerbal(slot.Chain[i])) return true;
            return false;
        }

        /// <summary>
        /// Post-walk: builds replacement chains and computes retired set.
        /// Must run after all ProcessAction calls (needs complete reservation dict).
        /// </summary>
        public void PostWalk()
        {
            // The exits come first: a stand-in who left the chain has no seat to be held for.
            ResolveChainExits();
            int standInHolds = 0;
            LogExtendedReservations();

            // A provisional walk sees only the rows up to its cutoff. The seats stay as the last
            // whole walk left them; the one that follows judges them.
            bool provisional = nextWalkProvisional;
            nextWalkProvisional = false;

            // Permanent-loss state is derived from the current reservation walk, not
            // sticky historical state. Rebuild it each pass from the current timeline.
            foreach (var slot in slots.Values)
            {
                if (provisional) break;
                slot.OwnerPermanentlyGone = false;
                slot.OwnerNotOnCrewYet = false;
            }

            // 0. A respawn-on death merged with an open-ended co-row is a permanent loss
            // (decided on the merged set, so it never depends on row order).
            ResolveOpenEndedRespawnDeaths(reservations);

            // 1. Build/update chains for temporary reservations
            int permanentReservations = 0;
            int temporaryReservations = 0;
            int releasedReservations = 0;
            int respawnPendingReservations = 0;
            int touristHolds = 0;
            var mayGetStandIn = new HashSet<string>(StringComparer.Ordinal);
            int rescueHolds = 0;
            int hireHolds = 0;
            foreach (var kvp in reservations)
            {
                if (kvp.Value.IsPermanent)
                    permanentReservations++;
                else
                    temporaryReservations++;

                // Released (design 9.3 / 9.4): the clock has reached the Recovered
                // flight's end (or a recorded death's stock respawn instant), so the owner
                // holds his own seat again. No slot is created for him and no chain depth
                // is demanded; an EXISTING slot keeps its chain names (a rewind before the
                // end reuses them), and ApplyToRoster's displacement pass deletes the
                // unused stand-in / retires a used one.
                if (!IsHoldInForce(kvp.Key, kvp.Value, walkClockUT))
                {
                    releasedReservations++;
                    continue;
                }

                // A recorded death waiting for its stock respawn reads Lost on every surface
                // until then, also when a LATER flight extends the same hold (G6).
                if (!kvp.Value.IsPermanent && IsLossHoldAt(kvp.Value, walkClockUT))
                {
                    respawnPendingReservations++;
                    if (!IsRespawnPendingHold(kvp.Value))
                    {
                        kvp.Value.LossAtWalkClock = true;
                        ParsekLog.Verbose(Tag,
                            $"Death hold: '{kvp.Key}' lost until the respawn although a later flight " +
                            $"extends the hold (respawnUT={FormatClockUT(kvp.Value.DeathRespawnUT)} " +
                            $"holdEndUT={FormatClockUT(kvp.Value.ReservedUntilUT)} " +
                            $"walkClockUT={FormatClockUT(walkClockUT)})");
                    }
                }

                // Once his saved flights are over a dead kerbal is covered by nobody, matching
                // stock (design 9.5); until then he is covered like any other (design 9.4.1).
                if (WhereaboutsOf(kvp.Key) == CrewWhereabouts.Lost)
                {
                    KerbalSlot goneSlot;
                    if (!provisional && slots.TryGetValue(kvp.Key, out goneSlot))
                        goneSlot.OwnerPermanentlyGone = true;
                    continue;
                }

                // A tourist is a passenger of the flight that carried him: the hold keeps
                // him off a second vessel, but nobody stands in for him (a stand-in would be
                // a free hired kerbal, GC-12).
                if (kvp.Value.IsTouristPassenger)
                {
                    touristHolds++;
                    ParsekLog.Verbose(Tag,
                        $"Tourist hold: '{kvp.Key}' held until " +
                        $"{FormatClockUT(kvp.Value.ReservedUntilUT)} - passenger, no slot or stand-in");
                    continue;
                }

                // A rescued kerbal (todo REWOUND-RESCUE-KERBAL-NEVER-JOINS-ROSTER, rewind
                // design section 1.8 rule 7): his fate is sealed on the committed timeline,
                // so until the flight that rescued him ends he is still the stranded kerbal:
                // unusable, and nobody stands in for him (a stand-in would be a free hired
                // kerbal, as for a tourist). From that end on, ordinary rules: a later
                // flight's hold gets its slot and stand-in.
                string rescueTreeId;
                if (TryGetRescueTreeId(kvp.Key, out rescueTreeId))
                {
                    double rescueEndUT = ResolveRescueFlightEndUT(kvp.Key, rescueTreeId, kvp.Value);
                    if (IsFiniteUT(rescueEndUT))
                        kvp.Value.RescueFlightEndUT = rescueEndUT;
                    if (IsStrandedByRescueFlight(walkClockUT, rescueEndUT, rescueTreeId,
                            kvp.Value.RowTreeEndUT.Keys))
                    {
                        rescueHolds++;
                        if (!provisional) KeepSeatClosed(kvp.Key);
                        ParsekLog.Verbose(Tag,
                            $"Rescued kerbal hold: '{kvp.Key}' stranded until the flight that rescued " +
                            $"him ends (tree '{rescueTreeId}' endUT={FormatClockUT(rescueEndUT)} " +
                            $"walkClockUT={FormatClockUT(walkClockUT)} holdEndUT=" +
                            $"{FormatClockUT(kvp.Value.ReservedUntilUT)}) - no slot or stand-in");
                        continue;
                    }
                }

                // A held stand-in is replaced in the seat he covers: the owner's own chain
                // demands the next name, so he opens no slot and no chain of his own.
                if (IsHeldAsStandIn(kvp.Key))
                {
                    standInHolds++;
                    continue;
                }

                // A kerbal hired later (after a rewind to before his hire): his seat does not
                // exist yet, so a stand-in there would be a free hired kerbal, as for a tourist
                // and a rescued kerbal. Crossing the hire row recalculates, and he gets one then.
                double hireUT;
                if (IsHireStillAhead(kvp.Key, out hireUT))
                {
                    hireHolds++;
                    if (!provisional) KeepSeatClosed(kvp.Key);
                    ParsekLog.Verbose(Tag,
                        $"Not hired yet: '{kvp.Key}' held until {FormatClockUT(kvp.Value.ReservedUntilUT)}, " +
                        $"no stand-in before his hire (hireUT={FormatClockUT(hireUT)} " +
                        $"walkClockUT={FormatClockUT(walkClockUT)})");
                    continue;
                }

                mayGetStandIn.Add(kvp.Key);
            }
            int slotsCreated = provisional ? 0 : ResolveCovers(mayGetStandIn);

            // 2. Identify retired stand-ins
            ComputeRetiredSet();

            // 3. Time-based release bookkeeping: the one-per-transition release /
            // re-reserve lines, and the earliest pending release the scene-level
            // crossed-an-end checks compare the live clock with.
            if (!provisional)
                RecordReservationTransitions();
            nextReservationReleaseUT = Math.Min(
                ComputeNextReleaseUT(ActiveReservations.Values, walkClockUT), NextCoverChangeUT());
            crewUnderWay = null;
            crewOfHeldShips = null;
            unchecked { postWalkCount++; }

            // 4. Log summary
            ParsekLog.Info(Tag,
                FormatPostWalkSummary(
                    reservations.Count,
                    permanentReservations,
                    temporaryReservations,
                    slots.Count,
                    retiredKerbals.Count,
                    slotsCreated,
                    releasedReservations,
                    respawnPendingReservations)
                + (touristHolds > 0
                    ? " touristHolds=" + touristHolds.ToString(CultureInfo.InvariantCulture)
                    : "")
                + (rescueHolds > 0
                    ? " rescueHolds=" + rescueHolds.ToString(CultureInfo.InvariantCulture)
                    : "")
                + (hireHolds > 0
                    ? " hireHolds=" + hireHolds.ToString(CultureInfo.InvariantCulture)
                    : "")
                + (standInHolds > 0
                    ? " standInHolds=" + standInHolds.ToString(CultureInfo.InvariantCulture)
                    : "")
                + (provisional ? " provisional=True" : "")
                + " walkClockUT=" + FormatClockUT(walkClockUT)
                + " nextReleaseUT=" + FormatClockUT(nextReservationReleaseUT));
        }

        /// <summary>A slot from later on the timeline (a plain rewind keeps them) offers nobody while
        /// its owner is not on the crew yet.</summary>
        private void KeepSeatClosed(string ownerName)
        {
            KerbalSlot slot;
            if (slots.TryGetValue(ownerName, out slot)) slot.OwnerNotOnCrewYet = true;
        }

        /// <summary>
        /// One line per kerbal whose reservation later rows of this walk extended, with the
        /// merged reservation as the rows left it (the reserved-until UT only grows, so the
        /// line says what the last per-row line used to), then forgets the counts.
        /// </summary>
        private void LogExtendedReservations()
        {
            if (extendedRowCounts.Count == 0)
                return;
            foreach (var kvp in reservations)
            {
                if (!ParsekLog.WritesVerbose)
                    break;
                int rows;
                if (!extendedRowCounts.TryGetValue(kvp.Key, out rows))
                    continue;
                ParsekLog.Verbose(Tag, FormatReservationExtended(kvp.Key, kvp.Value, rows));
            }
            extendedRowCounts.Clear();
        }

        internal static string FormatReservationExtended(string name, KerbalReservation reservation, int rows)
        {
            return $"Reservation extended: '{name}' endUT->{reservation.ReservedUntilUT.ToString("F1", CultureInfo.InvariantCulture)} " +
                $"(permanent={reservation.IsPermanent})" +
                (double.IsNaN(reservation.DeathRespawnUT)
                    ? ""
                    : $" respawnUT={FormatClockUT(reservation.DeathRespawnUT)}") +
                " rows=" + rows.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// The tree of the recording behind <paramref name="kerbalName"/>'s rescue row, when
        /// the walk's latest roster-creating row for that name is a
        /// <see cref="GameActionType.KerbalRescue"/> tagged to a known recording.
        /// </summary>
        private bool TryGetRescueTreeId(string kerbalName, out string treeId)
        {
            treeId = null;
            string recordingId;
            RecordingMeta meta;
            if (string.IsNullOrEmpty(kerbalName)
                || !rescueRecordingByKerbal.TryGetValue(kerbalName, out recordingId)
                || string.IsNullOrEmpty(recordingId)
                || !recordingMeta.TryGetValue(recordingId, out meta)
                || string.IsNullOrEmpty(meta.TreeId))
                return false;
            treeId = meta.TreeId;
            return true;
        }

        private static void AddRowTreeEnd(Dictionary<string, double> treeEnds, RecordingMeta meta)
        {
            if (treeEnds == null || string.IsNullOrEmpty(meta.TreeId)) return;
            double end = IsFiniteUT(meta.EndUT) ? meta.EndUT : double.NaN;
            double known;
            if (!treeEnds.TryGetValue(meta.TreeId, out known))
                treeEnds[meta.TreeId] = end;
            else if (!double.IsNaN(end) && (double.IsNaN(known) || end > known))
                treeEnds[meta.TreeId] = end;
        }

        private static bool IsFiniteUT(double ut)
        {
            return !double.IsNaN(ut) && !double.IsInfinity(ut);
        }

        /// <summary>
        /// The end of the flight that rescued <paramref name="kerbalName"/>: the latest
        /// EndUT among the rescue row's recording and the recordings of his rows in the
        /// rescue tree (the same reading as <c>LedgerOrchestrator.ResolveRescueFlightEndUT</c>).
        /// NaN when none is known.
        /// </summary>
        private double ResolveRescueFlightEndUT(string kerbalName, string rescueTreeId,
            KerbalReservation reservation)
        {
            double end = double.NaN;
            string recordingId;
            RecordingMeta meta;
            if (rescueRecordingByKerbal.TryGetValue(kerbalName, out recordingId)
                && !string.IsNullOrEmpty(recordingId)
                && recordingMeta.TryGetValue(recordingId, out meta)
                && IsFiniteUT(meta.EndUT))
                end = meta.EndUT;
            double treeEnd;
            if (reservation != null && reservation.RowTreeEndUT.TryGetValue(rescueTreeId, out treeEnd)
                && !double.IsNaN(treeEnd) && (double.IsNaN(end) || treeEnd > end))
                end = treeEnd;
            return end;
        }

        /// <summary>
        /// Pure: whether a rescued kerbal is still the stranded kerbal at
        /// <paramref name="walkClockUT"/>: before the end of the flight that rescued him
        /// (<paramref name="rescueFlightEndUT"/>). With no readable clock or no known end the
        /// time cannot be judged, so the hold counts as the rescue flight's only when every
        /// row comes from the rescue tree (<see cref="IsRescueFlightHold"/>).
        /// </summary>
        internal static bool IsStrandedByRescueFlight(double walkClockUT, double rescueFlightEndUT,
            string rescueTreeId, ICollection<string> rowTreeIds)
        {
            if (string.IsNullOrEmpty(rescueTreeId)) return false;
            if (double.IsNaN(walkClockUT) || double.IsInfinity(walkClockUT)
                || !IsFiniteUT(rescueFlightEndUT))
                return IsRescueFlightHold(rescueTreeId, rowTreeIds);
            return walkClockUT < rescueFlightEndUT;
        }

        /// <summary>
        /// Pure: a hold whose every row comes from the tree that rescued the kerbal
        /// (<paramref name="rescueTreeId"/>) is the rescue flight's own hold, which demands no
        /// stand-in. A hold with no known tree, or with a row from another tree, is not.
        /// </summary>
        internal static bool IsRescueFlightHold(string rescueTreeId, ICollection<string> rowTreeIds)
        {
            if (string.IsNullOrEmpty(rescueTreeId) || rowTreeIds == null || rowTreeIds.Count == 0)
                return false;
            foreach (string treeId in rowTreeIds)
                if (!string.Equals(treeId, rescueTreeId, StringComparison.Ordinal))
                    return false;
            return true;
        }

        /// <summary>
        /// The earliest finite end among the reservations still in force at
        /// <paramref name="nowUT"/> (all of the given ones when the clock is unknown; the
        /// walk passes its in-force view), or +inf when none will lapse by time alone. A
        /// recorded death's respawn instant strictly after a known clock counts as well,
        /// also when a later flight extends the hold past it (the Lost -> held-with-stand-in
        /// flip is a transition the clock must trigger), and so does the end of the flight
        /// that rescued the kerbal when a later flight extends the hold past it (the
        /// stranded -> held-with-stand-in flip). Pure.
        /// </summary>
        internal static double ComputeNextReleaseUT(
            IEnumerable<KerbalReservation> reservationSet, double nowUT)
        {
            double next = double.PositiveInfinity;
            if (reservationSet == null) return next;
            foreach (var reservation in reservationSet)
            {
                if (reservation == null || reservation.IsPermanent) continue;
                if (!IsReservationActiveAt(reservation, nowUT)) continue;
                double end = reservation.ReservedUntilUT;
                if (!double.IsNaN(end) && !double.IsInfinity(end) && end < next) next = end;
                // A respawn inside a hold a later flight extends (G6) is a transition too:
                // the kerbal stops reading Lost and a stand-in takes the later flight's
                // seat, so a clock crossing it must recalculate like a release. Only a
                // respawn strictly after a KNOWN clock: with the clock unknown the respawn
                // may already be behind the live clock, and a next-release at or before
                // now would re-trigger the crossed-release recalculation on every check
                // while walks keep reading no clock.
                double respawn = reservation.DeathRespawnUT;
                if (!double.IsNaN(respawn) && !double.IsInfinity(respawn)
                    && !double.IsNaN(nowUT) && nowUT < respawn
                    && respawn < next)
                    next = respawn;
                // The rescue flight's end is the same kind of transition, under the same
                // known-clock rule (the stranded rescued kerbal starts taking a stand-in).
                double rescueEnd = reservation.RescueFlightEndUT;
                if (!double.IsNaN(rescueEnd) && !double.IsInfinity(rescueEnd)
                    && !double.IsNaN(nowUT) && nowUT < rescueEnd
                    && rescueEnd < next)
                    next = rescueEnd;
            }
            return next;
        }

        /// <summary>
        /// Emits the release / re-reserve line once per ACTUAL transition of a kerbal's
        /// time-based hold, comparing with the state the previous clock-readable walk
        /// left. A walk whose clock is unknown changes nothing (it holds everyone, which
        /// is not a statement about the timeline). A name absent from this walk (a
        /// cutoff walk whose filtered list has not reached his flight yet) keeps its last
        /// state.
        /// </summary>
        private void RecordReservationTransitions()
        {
            if (double.IsNaN(walkClockUT)) return;
            foreach (var kvp in reservations)
            {
                var reservation = kvp.Value;
                if (reservation == null) continue;
                bool active = IsReservationActiveAt(reservation, walkClockUT);
                KnownHold last;
                bool known = lastKnownHold.TryGetValue(kvp.Key, out last);
                string transition = DescribeReservationTransition(known, last.Active, active);
                if (transition != null)
                {
                    ParsekLog.Info(Tag,
                        $"Reservation {transition}: '{kvp.Key}' " +
                        $"endUT={FormatClockUT(reservation.ReservedUntilUT)} " +
                        $"nowUT={FormatClockUT(walkClockUT)} " +
                        (active
                            ? (IsRespawnPendingHold(reservation)
                                ? "(held again at this clock: a rewind before the recorded death's stock respawn)"
                                : "(held again at this clock: a rewind before the end, or a later row extended the hold)")
                            : (IsRespawnPendingHold(reservation)
                                ? "(respawn applied: the clock has reached the recorded death's stock respawn instant - the kerbal is available again)"
                                : "(the clock has reached the Recovered flight's end - the kerbal is free again)")));
                }
                lastKnownHold[kvp.Key] = new KnownHold
                {
                    Active = active,
                    EndUT = reservation.ReservedUntilUT
                };
            }
        }

        /// <summary>
        /// Pure transition naming for <see cref="RecordReservationTransitions"/>:
        /// <c>released</c> when a hold that was in force (or never seen) is no longer,
        /// <c>re-reserved</c> when a released hold is in force again, else null.
        /// </summary>
        internal static string DescribeReservationTransition(bool known, bool wasActive, bool active)
        {
            if (!active && (!known || wasActive)) return "released";
            if (active && known && !wasActive) return "re-reserved";
            return null;
        }

        private static string FormatClockUT(double ut)
        {
            if (double.IsNaN(ut)) return "unknown";
            if (double.IsPositiveInfinity(ut)) return "INDEFINITE";
            return ut.ToString("F1", CultureInfo.InvariantCulture);
        }
    }
}
