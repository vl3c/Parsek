using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The release half of the rescue pickup hold (owner ruling 2026-11-30, interview answer
    /// Q4; todo REWOUND-RESCUE-POD-STAYS-LIVE). A rewind past a committed rescue holds the
    /// stranded vessel the rescued kerbal came from (<see cref="ReFlyInvokeHold.EvidenceRescue"/>,
    /// <see cref="ReFlyInvokeHold.CollectRescuePickupClaims"/>): it leaves the world and the
    /// flight scene draws its hold ghost until the pickup. No committed recording flies it, so
    /// nothing would bring it back; once the clock reaches the pickup it returns as the real,
    /// empty derelict the committed timeline left behind: the rewind save's copy of it, with the
    /// same identity, minus every kerbal a committed rescue took out of it. A ship another flight
    /// damages later (<see cref="ReFlyInvokeHold.CollectDamageClaims"/>) is held and put back the same
    /// way at its last hit, minus the parts it lost (flight recorder design 12.9.6).
    /// </summary>
    internal static partial class RewindVesselHold
    {
        /// <summary>
        /// Pure: true when <paramref name="hold"/> is a rescue pickup hold the clock has
        /// reached: rescue evidence, a rewind-save copy to bring back, no committed recording
        /// flying the vessel (that recording's own end spawn brings it back) and the first
        /// claim at or before <paramref name="nowUT"/>. Not a pod that waits for missing parts.
        /// </summary>
        internal static bool IsRescuePodDue(Hold hold, double nowUT)
        {
            ReFlyHoldEntry entry = hold?.Entry;
            if (entry == null || entry.Pid == 0u || hold.Snapshot == null || hold.WaitsForParts)
                return false;
            if (!string.Equals(entry.Evidence, ReFlyInvokeHold.EvidenceRescue, StringComparison.Ordinal))
                return false;
            if (entry.FlyingRecordingIds != null && entry.FlyingRecordingIds.Count > 0) return false;
            if (double.IsNaN(nowUT) || double.IsNaN(entry.FirstClaimUT)) return false;
            return entry.FirstClaimUT <= nowUT;
        }

        /// <summary>
        /// Makes the hold of a ship no saved flight uses any more, whose place is taken now, one that is due
        /// now: the release asks for its place again and again and puts it back. Its date is when it was taken
        /// out of the world, so a later rewind finds it due from then on. It names no recording
        /// (<see cref="IsUnusedShip"/>).
        /// </summary>
        internal static void WaitForItsPlace(Hold hold, double nowUT)
        {
            hold.Entry.Evidence = ReFlyInvokeHold.EvidenceRescue;
            hold.Entry.RecordingId = null;
            hold.Entry.FlyingRecordingIds.Clear();
            hold.Entry.FirstClaimUT = hold.HeldAtUT < nowUT ? hold.HeldAtUT : nowUT;
            hold.WaitsForPlace = true;
        }

        /// <summary>
        /// The hold of a ship that waits for its place, or could not be put back: one no flight uses
        /// (<see cref="IsUnusedShip"/>), due at once, so the release pass puts it back as soon as
        /// it can. Without the kerbals the decision took out: history moved them on. What stood beside it in
        /// <paramref name="captured"/>, the world before the rewind, is noted with it.
        /// </summary>
        internal static Hold HoldForItsPlace(
            UnrecordedWorldVessels.CopyDecision d, double landingUT, IReadOnlyList<CapturedWorldVessel> captured)
        {
            ConfigNode copy = d.Vessel.Node.CreateCopy();
            UnrecordedWorldVessels.TakeOut(copy, d.StrippedCrew);
            var hold = new Hold
            {
                Entry = new ReFlyHoldEntry { Pid = d.Vessel.Pid, LaunchGuid = d.Vessel.Guid },
                VesselName = d.Vessel.Name, Snapshot = copy, HeldAtUT = landingUT,
            };
            NoteBesideLive(hold, captured, landingUT);
            WaitForItsPlace(hold, landingUT);
            return hold;
        }

        /// <summary>Is this a ship no saved flight uses (<see cref="WaitForItsPlace"/>)? Every other hold
        /// that is released in place names the flight it waited for.</summary>
        internal static bool IsUnusedShip(Hold hold)
            => IsRescueHold(hold) && string.IsNullOrEmpty(hold.Entry.RecordingId);

        /// <summary>Pure: is a hold due that has not found its place taken yet? The others are asked again
        /// less often than every frame.</summary>
        internal static bool HasDueHoldNotYetAsked(IReadOnlyList<Hold> holds, double nowUT)
        {
            for (int i = 0; holds != null && i < holds.Count; i++)
                if (IsRescuePodDue(holds[i], nowUT) && !holds[i].WaitsForPlace) return true;
            return false;
        }

        /// <summary>Pure: whether any of <paramref name="holds"/> <see cref="IsRescuePodDue"/>.</summary>
        internal static bool HasDueRescuePod(IReadOnlyList<Hold> holds, double nowUT)
        {
            if (holds == null) return false;
            for (int i = 0; i < holds.Count; i++)
                if (IsRescuePodDue(holds[i], nowUT)) return true;
            return false;
        }

        /// <summary>
        /// Is <paramref name="hold"/> held for later damage to the ship of <paramref name="rec"/>? Its
        /// entry names the ship's own recording; a pure rescue hold names the rescuer's flight. A
        /// recording with no launch guid (an old one) is told by its pid.
        /// </summary>
        internal static bool IsDamageHoldOf(Hold hold, Recording rec)
        {
            return IsRescueHold(hold) && rec != null && !string.IsNullOrEmpty(rec.RecordingId)
                && string.Equals(hold.Entry.RecordingId, rec.RecordingId, StringComparison.Ordinal)
                && IsHoldOfTheShipOf(hold, rec);
        }

        internal static bool IsHoldOfTheShipOf(Hold hold, Recording rec)
        {
            return VesselLaunchIdentity.LiveVesselIsShipOfRecording(rec, hold.Entry.Pid, hold.Entry.LaunchGuid)
                || (VesselLaunchIdentity.NormalizeGuid(rec.RecordedVesselGuid) == null
                    && rec.VesselPersistentId != 0u && rec.VesselPersistentId == hold.Entry.Pid);
        }

        /// <summary>
        /// Is the ship of <paramref name="rec"/> out of the world for a use after <paramref name="ut"/>,
        /// whatever use that is? A hold for later damage stops naming the ship's own recording once a later
        /// flight gets the ship (<see cref="HoldForLaterUses"/>). A hold for an earlier use says nothing: it
        /// stays in the list after its flight brought the ship back.
        /// </summary>
        internal static bool HoldsShipForAUseAfter(Recording rec, double ut)
        {
            for (int i = 0; rec != null && i < holds.Count; i++)
                if (holds[i]?.Entry != null && holds[i].Entry.FirstClaimUT > ut
                    && IsHoldOfTheShipOf(holds[i], rec)) return true;
            return false;
        }

        /// <summary>
        /// Does a hold of <see cref="Holds"/> put back the damaged ship of <paramref name="rec"/>? The
        /// recording's own end spawn is refused as long as it does.
        /// </summary>
        internal static bool HoldsDamagedShipOf(Recording rec)
        {
            for (int i = 0; i < holds.Count; i++)
                if (IsDamageHoldOf(holds[i], rec)) return true;
            return false;
        }

        /// <summary>
        /// Does a hold of <see cref="Holds"/> keep the ship of <paramref name="rec"/> only because its place is
        /// taken (<see cref="IsUnusedShip"/>)? The hold puts it back, so the recording's own end spawn is refused
        /// as long as it does: the two would be one ship twice.
        /// </summary>
        internal static bool HoldsUnusedShipOf(Recording rec)
        {
            for (int i = 0; rec != null && i < holds.Count; i++)
                if (IsUnusedShip(holds[i]) && holds[i].Snapshot != null && IsHoldOfTheShipOf(holds[i], rec)) return true;
            return false;
        }

        /// <summary>
        /// The release pass failed as a whole at <paramref name="nowUT"/>: every due hold waits for the next try
        /// (<see cref="Hold.WaitsForPlace"/>), none is given up. Returns how many.
        /// </summary>
        internal static int KeepDueHoldsWaiting(double nowUT)
        {
            int kept = 0;
            for (int i = 0; i < holds.Count; i++)
            {
                if (!IsRescuePodDue(holds[i], nowUT)) continue;
                holds[i].WaitsForPlace = true;
                kept++;
            }
            return kept;
        }

        /// <summary>
        /// Moves the end of every hold for later damage to the ship's last hit as the ledger has it now
        /// (<paramref name="lastHitUT"/>, NaN for none): a hold a save carried can be older than a hit a
        /// later flight did. Never moves one earlier. Returns how many moved.
        /// </summary>
        internal static int ExtendDamageHolds(Func<string, Recording> recordingOf, Func<Recording, double> lastHitUT)
        {
            int moved = 0;
            for (int i = 0; recordingOf != null && lastHitUT != null && i < holds.Count; i++)
            {
                if (!IsRescueHold(holds[i])) continue;
                Recording ship = recordingOf(holds[i].Entry.RecordingId);
                if (!IsDamageHoldOf(holds[i], ship)) continue;
                double ut = lastHitUT(ship);
                if (!(ut > holds[i].Entry.FirstClaimUT)) continue;
                ParsekLog.Info(Tag, string.Format(ic,
                    "Damaged ship held on to a later hit: '{0}' pid={1} rec={2} fromUT={3:F1} hitUT={4:F1}",
                    holds[i].VesselName ?? "(unnamed)", holds[i].Entry.Pid, ship.RecordingId,
                    holds[i].Entry.FirstClaimUT, ut));
                holds[i].Entry.FirstClaimUT = ut;
                moved++;
            }
            return moved;
        }

        /// <summary>
        /// The rescue-evidence holds of <paramref name="carried"/> with the date and recording the
        /// classifier gives their ship now (<paramref name="uses"/>, by pid): the ship can have been hit
        /// since the hold was made. A later date only.
        /// </summary>
        internal static void RefreshCarriedDates(IReadOnlyList<Hold> carried, IReadOnlyList<ReFlyHoldEntry> uses)
        {
            for (int i = 0; carried != null && uses != null && i < carried.Count; i++)
            {
                if (!IsRescueHold(carried[i])) continue;
                for (int u = 0; u < uses.Count; u++)
                {
                    if (uses[u] == null || !uses[u].LaterDamage || uses[u].Pid != carried[i].Entry.Pid) continue;
                    carried[i].Entry.RecordingId = uses[u].RecordingId;
                    carried[i].Entry.FirstClaimUT = Math.Max(carried[i].Entry.FirstClaimUT, uses[u].FirstClaimUT);
                }
            }
        }

        /// <summary>
        /// The copy a due hold puts back: <paramref name="held"/> without the parts
        /// <paramref name="lostUids"/> names (the flightID a part has or the one it was launched with,
        /// <paramref name="originalUid"/>: a ship Parsek once put back has new ones). The held snapshot
        /// stays whole. When the parts cannot be taken out the whole ship is put back, with a Warn.
        /// </summary>
        internal static ConfigNode BuildDamagedCopy(
            Hold hold, ICollection<uint> lostUids, Func<uint, uint> originalUid, out int removed)
        {
            removed = 0;
            ConfigNode held = hold?.Snapshot;
            if (held == null || lostUids == null || lostUids.Count == 0)
                return held;
            ConfigNode copy = held.CreateCopy();
            string about = string.Format(ic, "'{0}' pid={1} rec={2} hitUT={3:F1} lostIds={4}",
                hold.VesselName ?? "(unnamed)", hold.Entry?.Pid ?? 0u, hold.Entry?.RecordingId ?? "(none)",
                hold.Entry?.FirstClaimUT ?? double.NaN, lostUids.Count);
            if (!SnapshotPartRemoval.TryRemoveParts(copy,
                    uid => lostUids.Contains(uid) || (originalUid != null && lostUids.Contains(originalUid(uid))),
                    out removed, out string reason))
            {
                removed = 0;
                ParsekLog.Warn(Tag, "Held ship is put back whole, its lost parts could not be taken out: "
                    + about + " reason=" + (reason ?? "(none)"));
                return held;
            }
            ParsekLog.Info(Tag, string.Format(ic, "Held ship stripped of its lost parts: {0} removed={1} of={2}",
                about, removed, held.GetNodes("PART").Length));
            return copy;
        }

        /// <summary>
        /// Pure: the kerbals seated in <paramref name="snapshot"/> (its PART <c>crew</c> values)
        /// that <paramref name="isRescued"/> names, the crew the released derelict leaves out.
        /// </summary>
        internal static HashSet<string> CollectRescuedCrew(ConfigNode snapshot, Func<string, bool> isRescued)
        {
            var result = new HashSet<string>(StringComparer.Ordinal);
            if (snapshot == null || isRescued == null) return result;
            ConfigNode[] parts = snapshot.GetNodes("PART");
            for (int p = 0; p < parts.Length; p++)
            {
                string[] crew = parts[p].GetValues("crew");
                for (int c = 0; c < crew.Length; c++)
                    if (!string.IsNullOrEmpty(crew[c]) && isRescued(crew[c]))
                        result.Add(crew[c]);
            }
            return result;
        }

        /// <summary>
        /// Releases every due rescue pickup hold of <see cref="Holds"/>:
        /// <paramref name="prepare"/> lets the scene drop its hold ghost for the pid, then
        /// <paramref name="spawn"/> brings the rewind-save copy back without the rescued crew
        /// (returns the spawned pid, 0 on failure), and the hold is dropped. A ship that could not be put
        /// back keeps its hold, its only copy, and waits for the next try like one whose place is taken. A pod
        /// <paramref name="alreadyInWorld"/> names is not spawned; its hold only goes. A pod
        /// <paramref name="waitsForParts"/> names keeps its hold and is not asked again in this
        /// session (S14-G1). One whose place is taken (<paramref name="waitsForPlace"/>, asked before the hold
        /// ghost goes) keeps its hold and is asked again. <paramref name="isDamagedShip"/> tells a hold for later damage, whose lines
        /// name it so; <paramref name="onStands"/> gets every such hold, and every one of a ship no flight uses
        /// (<see cref="IsUnusedShip"/>), whose ship stands in the world now,
        /// with its pid, BEFORE the hold goes: from then on only the recording's own spawn claim keeps
        /// its end spawn from a second ship. Returns how many spawned.
        /// </summary>
        internal static int ReleaseDueRescuePods(
            double nowUT,
            Func<string, bool> isRescued,
            Action<uint> prepare,
            Func<Hold, HashSet<string>, uint> spawn,
            Func<Hold, bool> alreadyInWorld = null,
            Func<Hold, bool> waitsForParts = null,
            Func<Hold, bool> isDamagedShip = null,
            Action<Hold, uint> onStands = null,
            Func<Hold, bool> waitsForPlace = null)
        {
            IReadOnlyList<Hold> holds = Holds;
            if (spawn == null || !HasDueRescuePod(holds, nowUT)) return 0;
            var due = new List<Hold>();
            for (int i = 0; i < holds.Count; i++)
                if (IsRescuePodDue(holds[i], nowUT)) due.Add(holds[i]);

            int released = 0, failed = 0, present = 0, waiting = 0, placeTaken = 0;
            for (int i = 0; i < due.Count; i++)
            {
                Hold hold = due[i];
                uint pid = hold.Entry.Pid;
                bool damaged = isDamagedShip != null && isDamagedShip(hold);
                string dateName = damaged ? "hitUT" : "pickupUT";
                if (alreadyInWorld != null && alreadyInWorld(hold))
                {
                    // The loaded world already holds the vessel (a save written after an
                    // earlier release, loaded under holds that predate it): a second copy
                    // would duplicate it, so the hold only goes.
                    present++;
                    prepare?.Invoke(pid);
                    ParsekLog.Info(RewindVesselHold.Tag, string.Format(ic,
                        "{5} release skipped: '{0}' pid={1} guid={2} is already in the loaded world; " +
                        "the hold is dropped and nothing spawns ({6}={3:F1} nowUT={4:F1})",
                        hold.VesselName ?? "(unnamed)", pid, hold.Entry.LaunchGuid ?? "(none)",
                        hold.Entry.FirstClaimUT, nowUT, damaged ? "Damaged ship" : "Rescue pod", dateName));
                    if (damaged || IsUnusedShip(hold)) onStands?.Invoke(hold, pid);
                    Remove(pid, "rescue-pod-already-in-world");
                    continue;
                }
                if (waitsForParts != null && waitsForParts(hold))
                {
                    waiting++;
                    hold.WaitsForParts = true;
                    continue;
                }
                hold.WaitsForPlace = waitsForPlace != null && waitsForPlace(hold);
                if (hold.WaitsForPlace)
                {
                    placeTaken++;
                    continue;
                }
                HashSet<string> leftOut = CollectRescuedCrew(hold.Snapshot, isRescued);
                prepare?.Invoke(pid);
                uint spawnedPid = 0u;
                try
                {
                    spawnedPid = spawn(hold, leftOut);
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn(RewindVesselHold.Tag, string.Format(ic,
                        "{3} release: spawn of pid={0} threw {1}: {2}", pid, ex.GetType().Name, ex.Message,
                        damaged ? "Damaged ship" : "Rescue pod"));
                    spawnedPid = 0u;
                }
                string crewText = leftOut.Count > 0 ? string.Join(",", new List<string>(leftOut).ToArray()) : "(none)";
                if (spawnedPid != 0u)
                {
                    released++;
                    ParsekLog.Info(RewindVesselHold.Tag, string.Format(ic,
                        "{7}: '{0}' pid={1} spawnedPid={2} {8}={3:F1} " +
                        "nowUT={4:F1} crewLeftOut={5} recording={6}",
                        hold.VesselName ?? "(unnamed)", pid, spawnedPid, hold.Entry.FirstClaimUT, nowUT,
                        crewText, hold.Entry.RecordingId ?? "(none)",
                        damaged ? "Damaged ship put back after the hit"
                            : IsUnusedShip(hold) ? "Held ship no flight uses put back"
                            : "Rescue pod released as its empty derelict",
                        dateName));
                    if (damaged || IsUnusedShip(hold)) onStands?.Invoke(hold, spawnedPid);
                }
                else
                {
                    // Its copy is the only one there is: kept, and tried again like a ship whose place is taken.
                    failed++;
                    hold.WaitsForPlace = true;
                    ParsekLog.WarnRateLimited(RewindVesselHold.Tag, "release-failed|" + pid.ToString(ic), string.Format(ic,
                        "{4} could not be put back, its hold stays and it is tried again: '{0}' pid={1} {5}={2:F1} " +
                        "nowUT={6:F1} crewLeftOut={3}",
                        hold.VesselName ?? "(unnamed)", pid, hold.Entry.FirstClaimUT, crewText,
                        damaged ? "Damaged ship" : IsUnusedShip(hold) ? "Held ship no flight uses" : "Rescue pod",
                        dateName, nowUT), 60.0);
                    continue;
                }
                Remove(pid, damaged ? "damaged-ship-released" : "rescue-pod-released");
            }
            string summary = string.Format(ic,
                "Rescue pod release pass: due={0} released={1} alreadyInWorld={2} failed={3} waitForParts={4} nowUT={5:F1} " +
                "waitForPlace={6}",
                due.Count, released, present, failed, waiting, nowUT, placeTaken);
            if (placeTaken + failed == due.Count)
                ParsekLog.InfoRateLimited(RewindVesselHold.Tag, "release-pass-place-taken|" + placeTaken.ToString(ic), summary);
            else
                ParsekLog.Info(RewindVesselHold.Tag, summary);
            return released;
        }

        /// <summary>
        /// The release pass over its reads, so a test drives what
        /// <c>ParsekScenario.ReleaseDueRescuePods</c> wires: nothing while a rewind's UT
        /// adjustment is pending (the clock is not yet the landing world's); a pod the loaded
        /// world already holds (<paramref name="world"/>, <see cref="IsHeldVesselInWorld"/>) is
        /// not spawned again; the derelict leaves out only the kerbals a committed rescue picked
        /// up at or before <paramref name="nowUT"/> (<see cref="CollectRescuedByUT"/>); a pod that
        /// another committed mission still uses (<paramref name="nextUseOf"/>: a dock, a board, a chain, a
        /// recovery) or takes another kerbal out of stays held (<see cref="HoldForLaterUses"/>), and
        /// <paramref name="heldForNextUse"/> tells the scene.
        /// </summary>
        internal static int RunRescuePodReleasePass(
            double nowUT,
            bool rewindPending,
            IReadOnlyList<GameAction> ledgerActions,
            IReadOnlyList<(uint pid, string guid)> world,
            Action<uint> prepare,
            Func<Hold, HashSet<string>, uint> spawn,
            Func<Hold, bool> waitsForParts = null,
            Func<Hold, bool> isDamagedShip = null,
            Action<Hold, uint> onStands = null,
            Action<Hold, HashSet<string>> heldForNextUse = null,
            Func<Hold, ReFlyHoldEntry> nextUseOf = null,
            Func<Hold, bool> waitsForPlace = null)
        {
            if (rewindPending || !HasDueRescuePod(Holds, nowUT)) return 0;
            HashSet<string> rescued = CollectRescuedByUT(ledgerActions, nowUT);
            HoldForLaterUses(nowUT, ledgerActions, rescued, world, isDamagedShip, heldForNextUse, nextUseOf);
            return ReleaseDueRescuePods(nowUT, rescued.Contains, prepare, spawn,
                hold => IsHeldVesselInWorld(hold?.Entry, world)
                    || (IsUnusedShip(hold) && IsPutBackAlready(hold.Entry.LaunchGuid, world)), waitsForParts, isDamagedShip, onStands,
                waitsForPlace);
        }

        /// <summary>
        /// A due pod that a later committed mission takes another kerbal out of stays held until that
        /// pickup: released now it would stand in the world with him aboard, free to be flown or rescued
        /// before the flight that does it. The hold becomes the later pickup's (its UT and recording, so
        /// a save, a rewind and the hold ghost follow it), and its copy loses the kerbals already picked
        /// up. A hold for later damage keeps the ship's own recording, which tells what it is
        /// (<see cref="IsDamageHoldOf"/>). When a committed flight uses the ship itself first or at the same
        /// time (<paramref name="nextUseOf"/>: it docks to it, boards it, flies it or recovers it), the hold
        /// becomes that use's: it is no pickup hold any more, so it is never released, and that flight brings
        /// the ship back or takes it away. Released as well, the ship would stand there twice.
        /// A pod the world already has is left to the release. Returns how many wait.
        /// </summary>
        private static int HoldForLaterUses(
            double nowUT, IReadOnlyList<GameAction> ledgerActions, HashSet<string> rescued,
            IReadOnlyList<(uint pid, string guid)> world, Func<Hold, bool> isDamagedShip,
            Action<Hold, HashSet<string>> heldForNextUse, Func<Hold, ReFlyHoldEntry> nextUseOf)
        {
            int waiting = 0;
            foreach (Hold hold in Holds)
            {
                if (!IsRescuePodDue(hold, nowUT) || IsHeldVesselInWorld(hold.Entry, world)) continue;
                GameAction next = FindNextPickup(hold.Snapshot, ledgerActions, rescued, nowUT);
                ReFlyHoldEntry use = ReadNextUse(hold, nextUseOf);
                bool usedItself = use != null && (next == null || use.FirstClaimUT <= next.UT);
                if (next == null && !usedItself) continue;
                double pickupUT = hold.Entry.FirstClaimUT;
                bool damaged = isDamagedShip != null && isDamagedShip(hold);
                HashSet<string> gone = CollectRescuedCrew(hold.Snapshot, rescued.Contains);
                VesselSnapshotOps.RemoveSpecificCrewFromSnapshot(hold.Snapshot, gone);
                string goneText = gone.Count > 0 ? string.Join(",", new List<string>(gone).ToArray()) : "(none)";
                waiting++;
                hold.WaitsForPlace = false;
                if (usedItself)
                {
                    hold.Entry.FirstClaimUT = use.FirstClaimUT;
                    hold.Entry.RecordingId = use.RecordingId;
                    hold.Entry.Evidence = use.Evidence;
                    hold.Entry.FlyingRecordingIds = new List<string>(use.FlyingRecordingIds);
                    heldForNextUse?.Invoke(hold, gone);
                    ParsekLog.Info(RewindVesselHold.Tag, string.Format(ic,
                        "{0} left to the flight that uses it next: '{1}' pid={2} {3}={4:F1} nowUT={5:F1} crewTakenOut={6} " +
                        "nextUseUT={7:F1} evidence={8} recording={9}",
                        damaged ? "Damaged ship" : "Rescue pod", hold.VesselName ?? "(unnamed)", hold.Entry.Pid,
                        damaged ? "hitUT" : "pickupUT", pickupUT, nowUT, goneText,
                        use.FirstClaimUT, use.Evidence, use.RecordingId ?? "(none)"));
                    continue;
                }
                hold.Entry.FirstClaimUT = next.UT;
                if (!damaged) hold.Entry.RecordingId = next.RecordingId;
                heldForNextUse?.Invoke(hold, gone);
                ParsekLog.Info(RewindVesselHold.Tag, string.Format(ic,
                    "Rescue pod held for its next pickup: '{0}' pid={1} pickupUT={2:F1} nowUT={3:F1} crewTakenOut={4} " +
                    "nextPickupUT={5:F1} nextKerbal={6} recording={7}",
                    hold.VesselName ?? "(unnamed)", hold.Entry.Pid, pickupUT, nowUT,
                    goneText, next.UT, next.KerbalName, next.RecordingId));
            }
            return waiting;
        }

        // The next committed use of the held ship other than a pickup out of it; null when there is none, or
        // the read failed (asked again every frame it would throw every frame).
        private static ReFlyHoldEntry ReadNextUse(Hold hold, Func<Hold, ReFlyHoldEntry> nextUseOf)
        {
            if (nextUseOf == null) return null;
            try
            {
                ReFlyHoldEntry use = nextUseOf(hold);
                return use == null || string.Equals(use.Evidence, ReFlyInvokeHold.EvidenceRescue, StringComparison.Ordinal)
                    ? null : use;
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(RewindVesselHold.Tag, string.Format(ic,
                    "Next use of the held ship pid={0} could not be read, only its pickups count: {1}: {2}",
                    hold.Entry.Pid, ex.GetType().Name, ex.Message));
                return null;
            }
        }

        /// <summary>
        /// Pure: the earliest <see cref="GameActionType.KerbalRescue"/> row after <paramref name="nowUT"/> of
        /// a recording that takes a kerbal seated in <paramref name="snapshot"/> and not yet
        /// <paramref name="rescued"/>; null when nobody aboard is picked up later.
        /// </summary>
        internal static GameAction FindNextPickup(
            ConfigNode snapshot, IReadOnlyList<GameAction> ledgerActions, HashSet<string> rescued, double nowUT)
        {
            GameAction next = null;
            if (ledgerActions == null) return null;
            HashSet<string> aboard = CollectRescuedCrew(snapshot, name => !rescued.Contains(name));
            for (int i = 0; aboard.Count > 0 && i < ledgerActions.Count; i++)
            {
                GameAction a = ledgerActions[i];
                if (a != null && a.Type == GameActionType.KerbalRescue && a.UT > nowUT
                    && !string.IsNullOrEmpty(a.RecordingId) && !string.IsNullOrEmpty(a.KerbalName)
                    && aboard.Contains(a.KerbalName) && (next == null || a.UT < next.UT))
                    next = a;
            }
            return next;
        }

        /// <summary>
        /// Pure: the kerbals a committed <see cref="GameActionType.KerbalRescue"/> row at or
        /// before <paramref name="nowUT"/> names: the ones the committed timeline has taken out
        /// of their vessel by then. A later pickup's kerbal is still aboard.
        /// </summary>
        internal static HashSet<string> CollectRescuedByUT(IReadOnlyList<GameAction> ledgerActions, double nowUT)
        {
            var result = new HashSet<string>(StringComparer.Ordinal);
            if (ledgerActions == null || double.IsNaN(nowUT)) return result;
            for (int i = 0; i < ledgerActions.Count; i++)
            {
                GameAction a = ledgerActions[i];
                if (a != null && a.Type == GameActionType.KerbalRescue
                    && !string.IsNullOrEmpty(a.KerbalName) && a.UT <= nowUT)
                    result.Add(a.KerbalName);
            }
            return result;
        }

        /// <summary>
        /// Pure: whether <paramref name="world"/> (the loaded game's vessels, pid and launch
        /// guid) already holds the held vessel. A pid is craft-baked, so a pid match counts
        /// only when the launch guids do not conclusively differ; an equal launch guid always
        /// counts.
        /// </summary>
        internal static bool IsHeldVesselInWorld(ReFlyHoldEntry entry, IReadOnlyList<(uint pid, string guid)> world)
        {
            if (entry == null || world == null) return false;
            bool heldGuidKnown = !string.IsNullOrEmpty(entry.LaunchGuid);
            for (int i = 0; i < world.Count; i++)
            {
                bool worldGuidKnown = !string.IsNullOrEmpty(world[i].guid);
                if (heldGuidKnown && worldGuidKnown
                    && string.Equals(world[i].guid, entry.LaunchGuid, StringComparison.OrdinalIgnoreCase))
                    return true;
                if (entry.Pid != 0u && world[i].pid == entry.Pid
                    && !(heldGuidKnown && worldGuidKnown))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Does the held ship stand in <paramref name="world"/> under another identity: put back from it by the
        /// end of a flight, or the ship it was itself put back from? A ship would wait for its own copy for ever.
        /// </summary>
        internal static bool IsPutBackAlready(string heldGuid, IReadOnlyList<(uint pid, string guid)> world)
        {
            string held = VesselLaunchIdentity.NormalizeGuid(heldGuid);
            if (held == null || world == null) return false;
            string from = VesselLaunchIdentity.PutBackFromGuid(heldGuid);
            for (int i = 0; i < world.Count; i++)
            {
                string other = VesselLaunchIdentity.NormalizeGuid(world[i].guid);
                if (other != null && (string.Equals(other, from, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(VesselLaunchIdentity.PutBackFromGuid(world[i].guid), held, StringComparison.OrdinalIgnoreCase)))
                    return true;
            }
            return false;
        }

        /// <summary>Pure: a rescue pickup hold (<see cref="ReFlyInvokeHold.EvidenceRescue"/>).</summary>
        internal static bool IsRescueHold(Hold hold)
        {
            return hold?.Entry != null
                && string.Equals(hold.Entry.Evidence, ReFlyInvokeHold.EvidenceRescue, StringComparison.Ordinal);
        }

        /// <summary>
        /// Pure: the holds an in-session load keeps. Every other hold stays memory's
        /// (LoadReconcilePolicy, RewindVesselHolds), but a rescue pickup hold is released in
        /// place, so whether its pod is still owed describes the world of the save, not memory:
        /// memory's rescue holds are replaced by the loaded node's (<paramref name="saved"/>).
        /// A revert to a launch made before the release gets its hold back (the launch save
        /// lacks the pod), and a save written after the release keeps none. The same for a pod memory has
        /// since left to the flight that uses it next (<see cref="HoldForLaterUses"/>): a save that still
        /// waits for an earlier pickup out of it has everybody aboard, so its hold wins.
        /// </summary>
        internal static List<Hold> MergeRescueHoldsFromSave(IReadOnlyList<Hold> memory, IList<Hold> saved)
        {
            var result = new List<Hold>();
            var pids = new HashSet<uint>();
            bool SaveWaitsForAnEarlierPickup(Hold m)
            {
                for (int i = 0; saved != null && i < saved.Count; i++)
                    if (IsRescueHold(saved[i]) && saved[i].Entry.Pid == m.Entry.Pid
                        && saved[i].Entry.FirstClaimUT < m.Entry.FirstClaimUT) return true;
                return false;
            }
            // The save is from before nothing used the ship any more: it waits for its place all the same.
            bool SaveHoldsItForAFlight(Hold m)
            {
                for (int i = 0; saved != null && i < saved.Count; i++)
                    if (saved[i]?.Entry != null && !IsRescueHold(saved[i]) && saved[i].Entry.Pid == m.Entry.Pid) return true;
                return false;
            }
            if (memory != null)
                for (int i = 0; i < memory.Count; i++)
                    if (memory[i]?.Entry != null
                        && (!IsRescueHold(memory[i]) || (IsUnusedShip(memory[i]) && SaveHoldsItForAFlight(memory[i])))
                        && !SaveWaitsForAnEarlierPickup(memory[i]) && pids.Add(memory[i].Entry.Pid))
                        result.Add(memory[i]);
            if (saved != null)
                for (int i = 0; i < saved.Count; i++)
                    if (IsRescueHold(saved[i]) && pids.Add(saved[i].Entry.Pid))
                        result.Add(saved[i]);
            return result;
        }

        /// <summary>
        /// Pure: the rescue pickup holds a load that drops or recomputes the holds (a plain
        /// rewind, a Re-Fly start, a Discard Re-fly) carries over: memory's and the loaded
        /// node's (one per pid, the earliest pickup: memory's hold moves on to a later pickup when the
        /// first one is due, <see cref="HoldForLaterUses"/>, and the landed world still owes that one;
        /// both while <paramref name="landingUT"/> is not known) whose pickup comes after <paramref name="landingUT"/>
        /// (every one when it is unusable) and whose pod <paramref name="world"/> (when given)
        /// lacks. The landed world may lack the pod because an earlier
        /// rewind held it (a rewind point or launch written while it was held), so a recompute
        /// over that world cannot find it again; an over-kept hold is harmless, since the
        /// release skips a pod the world already has (<see cref="IsHeldVesselInWorld"/>).
        /// </summary>
        internal static List<Hold> CarryRescueHolds(
            IReadOnlyList<Hold> memory, IList<Hold> saved, double landingUT,
            IReadOnlyList<(uint pid, string guid)> world = null)
        {
            var result = new List<Hold>();
            bool landingKnown = !double.IsNaN(landingUT) && !double.IsInfinity(landingUT);
            foreach (IEnumerable<Hold> holds in new[] { memory, (IEnumerable<Hold>)saved })
            {
                if (holds == null) continue;
                foreach (Hold h in holds)
                    if (IsCarriedRescueHold(h, landingUT, world)
                        && (landingKnown || !result.Exists(r => r.Entry.Pid == h.Entry.Pid && r.Entry.FirstClaimUT == h.Entry.FirstClaimUT)))
                    {
                        KeepTheEarlierHeldAt(h, saved);
                        AddEarliest(result, h, replace: landingKnown);
                    }
            }
            return result;
        }

        // One hold per pid, the earliest pickup; both are kept without <paramref name="replace"/>.
        private static bool AddEarliest(List<Hold> result, Hold hold, bool replace)
        {
            int at = replace ? result.FindIndex(r => r.Entry.Pid == hold.Entry.Pid) : -1;
            if (at < 0)
            {
                result.Add(hold);
                return true;
            }
            if (hold.Entry.FirstClaimUT < result[at].Entry.FirstClaimUT)
                result[at] = hold;
            return false;
        }

        /// <summary>
        /// The session's hold of a pod can be newer than the landed save's own of the same pod, which
        /// proves that the pod existed earlier (<see cref="Hold.HeldAtUT"/>). Returns whether it moved.
        /// </summary>
        private static bool KeepTheEarlierHeldAt(Hold hold, IList<Hold> landed)
        {
            bool moved = false;
            for (int i = 0; landed != null && i < landed.Count; i++)
                if (IsRescueHold(hold) && IsRescueHold(landed[i]) && IsSameShip(hold, landed[i])
                    && landed[i].HeldAtUT < hold.HeldAtUT)
                {
                    hold.HeldAtUT = landed[i].HeldAtUT;
                    moved = true;
                }
            return moved;
        }

        /// <summary>
        /// Pure: <paramref name="computed"/> (the holds a recompute found in the landed world)
        /// plus every <paramref name="carried"/> rescue hold whose pickup comes after
        /// <paramref name="landingUT"/>, whose pod <paramref name="world"/> lacks and whose pid
        /// the recompute did not hold; of two for one pid the earlier pickup.
        /// </summary>
        internal static List<Hold> MergeCarriedRescueHolds(
            IReadOnlyList<Hold> computed, IReadOnlyList<Hold> carried, double landingUT,
            IReadOnlyList<(uint pid, string guid)> world, out int added)
        {
            added = 0;
            var result = new List<Hold>();
            var pids = new HashSet<uint>();
            if (computed != null)
                for (int i = 0; i < computed.Count; i++)
                    if (computed[i]?.Entry != null)
                    {
                        result.Add(computed[i]);
                        pids.Add(computed[i].Entry.Pid);
                    }
            var kept = new List<Hold>();
            if (carried != null)
                for (int i = 0; i < carried.Count; i++)
                    if (IsCarriedRescueHold(carried[i], landingUT, world) && !pids.Contains(carried[i].Entry.Pid)
                        && AddEarliest(kept, carried[i], replace: true))
                        added++;
            result.AddRange(kept);
            return result;
        }

        /// <summary>
        /// Pure: the rescue pickup holds of <paramref name="parsekNode"/>'s
        /// <see cref="NodeName"/> (a landed save's own Parsek node), one per pid; empty when none.
        /// </summary>
        internal static List<Hold> ReadRescueHolds(ConfigNode parsekNode)
        {
            var result = new List<Hold>();
            var pids = new HashSet<uint>();
            List<Hold> all = LoadFrom(parsekNode);
            for (int i = 0; i < all.Count; i++)
                if (IsRescueHold(all[i]) && all[i].Entry.Pid != 0u && pids.Add(all[i].Entry.Pid))
                    result.Add(all[i]);
            return result;
        }

        /// <summary>
        /// Pure: adds to <paramref name="parsekNode"/>'s <see cref="NodeName"/> every
        /// <paramref name="landedRescueHolds"/> hold whose pid the node does not hold yet, or holds
        /// only for a later pickup or use (<see cref="HoldForLaterUses"/>: that copy has lost the kerbals
        /// the landed world still has aboard), and
        /// returns how many it added. A plain rewind's and a Discard Re-fly's OnLoad node is the
        /// session's node spliced around the landed world
        /// (<c>RevertInterceptor.SpliceLiveParsekScenarioNode</c>); a rescue pod released in the
        /// session is gone from that node, so the landed save's own rescue holds (a launch or a
        /// rewind point written while the pod was held) are what tells the load's carry
        /// (<see cref="CarryRescueHolds"/>) that the landed world still owes the pod. The carry
        /// keeps only a hold whose pickup is ahead of the landed clock and whose pod the landed
        /// world lacks (todo REWOUND-RESCUE-POD-LOST-AT-REWIND-TO-A-LAUNCH-MADE-WHILE-HELD).
        /// </summary>
        internal static int AddLandedRescueHolds(ConfigNode parsekNode, IList<Hold> landedRescueHolds)
        {
            if (parsekNode == null || landedRescueHolds == null || landedRescueHolds.Count == 0)
                return 0;
            List<Hold> present = LoadFrom(parsekNode);
            bool earlier = false;
            for (int i = 0; i < present.Count; i++)
                earlier |= KeepTheEarlierHeldAt(present[i], landedRescueHolds);
            ConfigNode root = parsekNode.GetNode(NodeName);
            if (earlier)
            {
                root.RemoveNodes(HoldNodeName);
                for (int i = 0; i < present.Count; i++)
                {
                    ConfigNode written = WriteHoldNode(root, present[i]);
                    if (present[i].InLandedSave) written.AddValue(LandedSaveHoldKey, "True");
                }
            }
            int added = 0;
            for (int i = 0; i < landedRescueHolds.Count; i++)
            {
                Hold h = landedRescueHolds[i];
                if (!IsRescueHold(h) || h.Entry.Pid == 0u || present.Exists(p => p.Entry.Pid == h.Entry.Pid
                        && p.Entry.FirstClaimUT <= h.Entry.FirstClaimUT))
                    continue;
                present.Add(h);
                if (root == null)
                    root = parsekNode.AddNode(NodeName);
                WriteHoldNode(root, h);
                added++;
            }
            return added;
        }

        /// <summary>Pure: the pod identities (pid, launch guid) of the rescue holds in <paramref name="holds"/>.</summary>
        internal static List<(uint pid, string guid)> CollectRescuePodIdentities(IReadOnlyList<Hold> holds)
        {
            var result = new List<(uint pid, string guid)>();
            if (holds == null) return result;
            for (int i = 0; i < holds.Count; i++)
                if (IsRescueHold(holds[i]) && holds[i].Entry.Pid != 0u)
                    result.Add((holds[i].Entry.Pid, holds[i].Entry.LaunchGuid));
            return result;
        }

        /// <summary>
        /// Pure: <paramref name="carried"/> without every rescue hold whose pod the committed
        /// future uses on its own: <paramref name="podUses"/> (the classifier run over the
        /// carried pods' identities: a committed recording flies or recovers it, or a dock or
        /// board names it) holds an entry for its pid with evidence other than
        /// <see cref="ReFlyInvokeHold.EvidenceRescue"/>, or a ghost chain is keyed on it
        /// (<paramref name="chainPids"/>). A hold carried from a save written before the release
        /// (<see cref="AddLandedRescueHolds"/>) predates whatever the session did with the
        /// released derelict; if a committed flight docked to it, recovered it or flew it, that
        /// flight's ghost and spawn carry the pod, and releasing the stale hold too would bring
        /// back a second copy or a pod the timeline recovered. Such a hold is dropped, the pod
        /// stays out of the world until that flight brings it back, and it is held for that flight
        /// like any other ship when the flight is its first use (<see cref="SelectPodsHeldForTheirOwnUse"/>). <paramref name="dropped"/>
        /// counts them.
        /// </summary>
        internal static List<Hold> DropRescueHoldsTheFutureUses(
            IReadOnlyList<Hold> carried, IReadOnlyList<ReFlyHoldEntry> podUses,
            ICollection<uint> chainPids, out int dropped)
        {
            dropped = 0;
            var result = new List<Hold>();
            if (carried == null) return result;
            var used = new HashSet<uint>();
            if (podUses != null)
                for (int i = 0; i < podUses.Count; i++)
                    if (podUses[i] != null && podUses[i].Pid != 0u
                        && !string.Equals(podUses[i].Evidence, ReFlyInvokeHold.EvidenceRescue, StringComparison.Ordinal))
                        used.Add(podUses[i].Pid);
            for (int i = 0; i < carried.Count; i++)
            {
                Hold h = carried[i];
                if (h?.Entry == null) continue;
                uint pid = h.Entry.Pid;
                if (IsRescueHold(h) && (used.Contains(pid) || (chainPids != null && chainPids.Contains(pid))))
                {
                    dropped++;
                    ParsekLog.Info(RewindVesselHold.Tag, string.Format(ic,
                        "Carried rescue pickup hold dropped: '{0}' pid={1} guid={2} pickupUT={3:F1}: the committed " +
                        "future uses the pod itself ({4}), so that flight brings it back, not the release",
                        h.VesselName ?? "(unnamed)", pid, h.Entry.LaunchGuid ?? "(none)", h.Entry.FirstClaimUT,
                        used.Contains(pid) ? "flies, recovers, docks or boards it" : "a ghost chain claims it"));
                    continue;
                }
                result.Add(h);
            }
            return result;
        }

        /// <summary>
        /// Pure: <paramref name="carried"/> without every hold for later damage whose ship
        /// (<paramref name="damagedShipOf"/>, null for any other hold) flies its own recording again after
        /// the landing (<paramref name="replays"/>): that recording shows the ship, its end spawn waits for
        /// the hit and leaves the lost parts out, and a hold kept beside it would show the ship before it
        /// was launched. The pid cannot tell (<see cref="DropRescueHoldsTheFutureUses"/>): a ship Parsek
        /// once put back has another one than its recording.
        /// </summary>
        internal static List<Hold> DropDamageHoldsTheirFlightBringsBack(
            IReadOnlyList<Hold> carried, double landingUT, Func<Hold, Recording> damagedShipOf,
            Func<Recording, bool> replays)
        {
            var result = new List<Hold>();
            for (int i = 0; carried != null && i < carried.Count; i++)
            {
                Recording ship = damagedShipOf(carried[i]);
                if (ship != null && landingUT < ship.EndUT && replays(ship))
                {
                    ParsekLog.Info(Tag, string.Format(ic,
                        "Carried hold of a damaged ship dropped: '{0}' pid={1} rec={2} hitUT={3:F1}: its own flight " +
                        "replays after the landing at {4:F1} and brings it back",
                        carried[i].VesselName ?? "(unnamed)", carried[i].Entry.Pid, ship.RecordingId,
                        carried[i].Entry.FirstClaimUT, landingUT));
                    continue;
                }
                result.Add(carried[i]);
            }
            return result;
        }

        // A ship on its launch site has only the time of its last loaded frame there, which says nothing.
        private static bool IsMadeAfter(ConfigNode ship, double ut)
        {
            double made = UnrecordedWorldVessels.ResolveCreationUT(
                CapturedWorldVessel.FromVesselNode(ship, isGhost: false), out UnrecordedWorldVessels.CreationBasis basis);
            return basis == UnrecordedWorldVessels.CreationBasis.LaunchTime && made > ut + UnrecordedWorldVessels.EpsilonSeconds;
        }

        // A carried hold needs its pickup still ahead of the landed clock and its pod absent
        // from the landed world (a pod the world has is left to the recompute, or stays live).
        private static bool IsCarriedRescueHold(
            Hold hold, double landingUT, IReadOnlyList<(uint pid, string guid)> world)
        {
            if (!IsRescueHold(hold) || hold.Entry.Pid == 0u) return false;
            if (world != null && IsHeldVesselInWorld(hold.Entry, world)) return false;
            if (double.IsNaN(landingUT) || double.IsInfinity(landingUT)) return true;
            // A ship made after the landing is no ship of that world, as for one that stood in the world.
            if (IsUnusedShip(hold) && IsMadeAfter(hold.Snapshot, landingUT)) return false;
            // One that waits for its place has a date in the past and is still owed.
            return hold.WaitsForPlace || hold.Entry.FirstClaimUT > landingUT;
        }

        /// <summary>
        /// Pure: when <paramref name="hold"/> puts its ship back. A pod more than one kerbal is taken out of comes
        /// back at the last pickup (<see cref="FindNextPickup"/>). NaN when it puts none back:
        /// another kind of hold, or a flight uses the ship itself next (<paramref name="usedItselfNext"/>), which is
        /// then held on for that flight.
        /// </summary>
        internal static double ReleaseUT(
            Hold hold, IReadOnlyList<GameAction> ledgerActions, Func<Hold, bool> usedItselfNext)
        {
            if (!IsRescueHold(hold) || hold.Snapshot == null || double.IsNaN(hold.Entry.FirstClaimUT))
                return double.NaN;
            double ut = hold.Entry.FirstClaimUT;
            while (FindNextPickup(hold.Snapshot, ledgerActions,
                       CollectRescuedByUT(ledgerActions, ut), ut) is GameAction next)
                ut = next.UT;
            return usedItselfNext(hold) ? double.NaN : ut;
        }

        /// <summary>
        /// A recording in name only for what the warp reads of one: the ship's name, its copy for its size, and its
        /// end, the moment of the release. It is in no list and never saved.
        /// </summary>
        internal static Recording BuildReleaseStandIn(string key, string vesselName, Hold hold, double releaseUT)
        {
            return new Recording
            {
                RecordingId = key,
                VesselName = vesselName,
                RecordedVesselName = vesselName,
                VesselPersistentId = hold.Entry.Pid,
                RecordedVesselGuid = hold.Entry.LaunchGuid,
                VesselSnapshot = hold.Snapshot,
                ExplicitStartUT = releaseUT,
                ExplicitEndUT = releaseUT,
            };
        }
    }
}
