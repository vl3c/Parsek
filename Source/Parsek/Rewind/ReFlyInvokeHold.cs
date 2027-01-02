using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Design section 2.12 Rule 3, "A vessel the committed future uses is held back at
    /// invoke". A Re-Fly loads its rewind point's quicksave, which brings back every vessel
    /// that was live at the rewind UT. The post-load strip removes the slot's siblings; an
    /// unrelated survivor stays. When a committed recording flies that survivor or recovers
    /// it after the rewind UT, the survivor is handed to the existing claimed-vessel hold
    /// (<c>VesselGhoster</c> plus <c>ParsekFlight.UpdateClaimedVesselHoldGhosts</c>): it is
    /// despawned, drawn as a hold ghost in its rewind-save shape until its first claim, and
    /// from then on the committed recording plays it. Its committed rows stay; nothing is
    /// tombstoned at invoke. This replaces the invoke-time retirement of such a vessel's
    /// recovery rows (the old Step 3b of <c>RewindInvoker.ConsumePostLoad</c>).
    ///
    /// <para>
    /// A vessel a committed recording CHANGES after the rewind UT (a dock onto it, a board)
    /// is held here too (<see cref="EvidenceChanges"/>, from <see cref="CollectChangeClaims"/>).
    /// The ghost-chain feed (<c>ParsekFlight.EvaluateAndApplyGhostChains</c>) also holds most
    /// such vessels, but it drops every claim of a tree whose leaves have all ended and of a
    /// chain that ends destroyed or recovered, so on its own a vessel a committed flight docks
    /// with before that flight is lost stayed live and the attempt could change it. A vessel
    /// the chain feed already holds is left to it.
    /// </para>
    ///
    /// <para>
    /// The held entries are saved with the session marker
    /// (<see cref="ReFlySessionMarker.InvokeHolds"/>), so a reload during the session redraws
    /// the hold from the rewind point's own save even though the vessel is no longer in the
    /// world.
    /// </para>
    ///
    /// <para>
    /// Identity is POSITIVE launch identity
    /// (<see cref="VesselLaunchIdentity.LiveVesselIsPositivelyRecordedLaunch"/>): pid equal
    /// and both launch guids known and equal. Holding a vessel removes it from the world, so
    /// a relaunch of the same craft (a craft-baked pid) must never match on pid alone.
    /// </para>
    /// </summary>
    internal static class ReFlyInvokeHold
    {
        internal const string EvidenceRecovery = "recovery";
        internal const string EvidenceFlies = "flies";
        internal const string EvidenceChanges = "changes";
        /// <summary>
        /// The player terminated the vessel in the Tracking Station after the rewind UT (a
        /// <see cref="GameActionType.VesselTerminated"/> row): held until that UT and never
        /// back, exactly like a vessel recovered later (owner ruling Q2, 2026-12-11). Also the
        /// evidence of a ship another flight destroyed after it (<see cref="CollectLossClaims"/>).
        /// </summary>
        internal const string EvidenceTerminated = "terminated";
        /// <summary>
        /// A committed flight takes a kerbal out of the vessel after the rewind UT (a rescue:
        /// <see cref="CollectRescuePickupClaims"/>). Held until that pickup, then released as
        /// the empty derelict the committed timeline left behind (<see cref="RewindVesselHold.ReleaseDueRescuePods"/>).
        /// </summary>
        internal const string EvidenceRescue = "rescue";

        /// <summary><see cref="ChangeClaim.Kind"/> of a rescue pickup claim.</summary>
        internal const string ClaimKindRescue = "rescue";

        /// <summary><see cref="ChangeClaim.Kind"/> of a loss claim (<see cref="CollectLossClaims"/>).</summary>
        internal const string ClaimKindLoss = "loss";

        /// <summary>
        /// <see cref="ChangeClaim.Kind"/> of a damage claim (<see cref="CollectDamageClaims"/>). The
        /// hold it makes carries <see cref="EvidenceRescue"/>, since it ends the same way: the held copy
        /// is put back at a date with its own identity, here without the lost parts. What tells the two
        /// apart is the entry's recording: the ship's own here, the rescuer's flight there
        /// (<see cref="RewindVesselHold.IsDamageHoldOf"/>).
        /// </summary>
        internal const string ClaimKindDamage = "damage";

        /// <summary>Child node of the session marker holding one <see cref="ReFlyHoldEntry"/>.</summary>
        internal const string EntryNodeName = "INVOKE_HOLD";

        /// <summary>
        /// One dock or board onto a vessel by a committed recording: the vessel's pid and the
        /// launch the claim pertains to, the claim UT and the claiming recording.
        /// </summary>
        internal sealed class ChangeClaim
        {
            public uint Pid;
            public string LaunchGuid;
            public double UT;
            public string RecordingId;
            public string Kind;
            /// <summary>
            /// Only on a dock or board claim the joined flight makes because the arriving one does not
            /// play: the arriving flight. A launch the player took back is known by that one.
            /// </summary>
            public string ArrivingRecordingId;
            /// <summary>
            /// Only on a dock or board claim whose launch resolved to nothing: the snapshots the
            /// claiming tree recorded of the vessel the dock or board made (the branch point's
            /// child recordings' ghost and vessel snapshots), the evidence
            /// <see cref="AdoptPartWitnessedClaimLaunches"/> reads. Null otherwise.
            /// </summary>
            public List<ConfigNode> MergedSnapshots;
            /// <summary>
            /// Only on a loss or damage claim: the hit ship's own recording. A save can hold the ship under
            /// another pid and launch than the one that was hit (the first ship and the copies
            /// Parsek put back), and it is lost or damaged in every one of them.
            /// </summary>
            public Recording LostShip;

            /// <summary>
            /// Pure: does this claim name the vessel (<paramref name="pid"/>, <paramref name="guid"/>)?
            /// Its pid with a known equal launch guid, or for a loss or damage the hit recording's ship.
            /// </summary>
            internal bool Names(uint pid, string guid)
            {
                if (Pid == pid && GuidsPositivelyEqual(LaunchGuid, guid))
                    return true;
                if (LostShip == null || !VesselLaunchIdentity.LiveVesselIsShipOfRecording(LostShip, pid, guid))
                    return false;
                ParsekLog.VerboseRateLimited(RewindVesselHold.Tag,
                    Kind + "-claim-other-copy-" + pid.ToString(CultureInfo.InvariantCulture),
                    string.Format(CultureInfo.InvariantCulture,
                        "{4} ship found by its recording: rec={0} lostPid={1} heldPid={2} lossUT={3:F1}",
                        LostShip.RecordingId, Pid, pid, UT, Kind == ClaimKindDamage ? "Damaged" : "Destroyed"));
                return true;
            }
        }

        /// <summary>
        /// One vessel of a world for <see cref="AdoptPartWitnessedClaimLaunches"/>: its launch
        /// guid and the flightID (<c>uid</c>) of its root part.
        /// </summary>
        internal struct RootPartWitness
        {
            public string LaunchGuid;
            public uint RootPartUid;
            /// <summary>The ship it is the rest of (<see cref="DamagedShips.ShipOfPiece"/>), or null.</summary>
            public DamagedShip PieceOf;

            public RootPartWitness(string launchGuid, uint rootPartUid)
            {
                LaunchGuid = launchGuid;
                RootPartUid = rootPartUid;
                PieceOf = null;
            }
        }

        /// <summary>
        /// Pure: for each of <paramref name="lossClaims"/> the same claim on every vessel of the world that
        /// is a piece of the lost ship. The ship itself left the world before the save was made, no recording
        /// is of its piece, and the loss is the moment the last piece went (flight recorder design 12.9.6). A piece
        /// that left the world before that is none of them: it has its own date (<see cref="UnrecordedDepartures"/>).
        /// </summary>
        internal static List<ChangeClaim> CollectPieceLossClaims(
            IReadOnlyList<ChangeClaim> lossClaims, IReadOnlyDictionary<uint, RootPartWitness> worldRootParts)
        {
            var result = new List<ChangeClaim>();
            if (worldRootParts == null || lossClaims.Count == 0)
                return result;
            foreach (KeyValuePair<uint, RootPartWitness> vessel in worldRootParts)
            {
                DamagedShip ship = vessel.Value.PieceOf;
                for (int i = 0; ship != null && i < lossClaims.Count; i++)
                {
                    ChangeClaim loss = lossClaims[i];
                    if (!loss.Names(ship.Pid, ship.Guid)
                        || UnrecordedDepartures.FindPositive(
                            UnrecordedDepartures.Entries, vessel.Key, vessel.Value.LaunchGuid)?.UT < loss.UT)
                        continue;
                    result.Add(new ChangeClaim
                    {
                        Pid = vessel.Key, LaunchGuid = vessel.Value.LaunchGuid, UT = loss.UT,
                        RecordingId = loss.RecordingId, Kind = ClaimKindLoss,
                    });
                    ParsekLog.VerboseRateLimited(RewindVesselHold.Tag,
                        "piece-loss-claim-" + vessel.Key.ToString(CultureInfo.InvariantCulture),
                        string.Format(CultureInfo.InvariantCulture,
                            "Piece of a ship that is lost later: piece pid={0} ship pid={1} rec={2} lossUT={3:F1}",
                            vessel.Key, ship.Pid, loss.RecordingId, loss.UT));
                }
            }
            return result;
        }

        /// <summary>
        /// Pure: the survivors the committed future uses after <paramref name="rewindUT"/>.
        /// <paramref name="excludedPids"/> are never held (the re-flown vessel, the stripped
        /// vessels). A recording of the survivor's launch counts when it ends after the rewind
        /// UT (it flies the vessel then; first claim = its start, or the rewind UT when it is
        /// already playing) or carries recovery evidence after it (a <c>Recovered</c> terminal
        /// ending after the rewind UT, or a post-rewind recovery row; first claim = the
        /// earliest recovery UT). <paramref name="matchedWithoutFuture"/> counts survivors that
        /// matched a recording with neither.
        /// </summary>
        internal static List<ReFlyHoldEntry> Classify(
            IReadOnlyList<(uint pid, string guid)> survivors,
            ICollection<uint> excludedPids,
            IReadOnlyList<Recording> committedRecordings,
            IReadOnlyList<GameAction> ledgerActions,
            double rewindUT,
            out int matchedWithoutFuture)
        {
            return Classify(survivors, excludedPids, committedRecordings, ledgerActions,
                null, rewindUT, out matchedWithoutFuture);
        }

        /// <summary>
        /// <see cref="Classify(IReadOnlyList{ValueTuple{uint, string}}, ICollection{uint}, IReadOnlyList{Recording}, IReadOnlyList{GameAction}, double, out int)"/>
        /// plus the docks and boards of <paramref name="changeClaims"/>: a survivor a claim
        /// after the rewind UT names (pid equal, launch guids known and equal) is held with
        /// <see cref="EvidenceChanges"/> until the claim's UT, unless an earlier use decides it.
        /// A rescue claim never takes over a survivor a committed recording flies after the
        /// rewind: that recording's ghost and tip spawn carry the vessel. A damage claim counts only
        /// for a survivor with no other use than a rescue: a later flight, recovery, loss or dock
        /// decides the ship, also when the hit comes first. It holds the ship until its last hit.
        /// </summary>
        internal static List<ReFlyHoldEntry> Classify(
            IReadOnlyList<(uint pid, string guid)> survivors,
            ICollection<uint> excludedPids,
            IReadOnlyList<Recording> committedRecordings,
            IReadOnlyList<GameAction> ledgerActions,
            IReadOnlyList<ChangeClaim> changeClaims,
            double rewindUT,
            out int matchedWithoutFuture)
        {
            int fliesNotReplayed;
            return Classify(survivors, excludedPids, committedRecordings, ledgerActions,
                changeClaims, rewindUT, null, out matchedWithoutFuture, out fliesNotReplayed);
        }

        /// <summary>
        /// The classifier with a replay filter: a <see cref="EvidenceFlies"/> use whose recording
        /// <paramref name="fliesReplays"/> rejects (it will not play after the rewind, so it would
        /// neither ghost nor spawn the vessel back) decides nothing and is counted in
        /// <paramref name="fliesNotReplayed"/>. A null filter keeps every use.
        /// </summary>
        internal static List<ReFlyHoldEntry> Classify(
            IReadOnlyList<(uint pid, string guid)> survivors,
            ICollection<uint> excludedPids,
            IReadOnlyList<Recording> committedRecordings,
            IReadOnlyList<GameAction> ledgerActions,
            IReadOnlyList<ChangeClaim> changeClaims,
            double rewindUT,
            Func<Recording, bool> fliesReplays,
            out int matchedWithoutFuture,
            out int fliesNotReplayed)
        {
            int claimsExempted;
            return Classify(survivors, excludedPids, committedRecordings, ledgerActions, changeClaims,
                rewindUT, fliesReplays, null, out matchedWithoutFuture, out fliesNotReplayed,
                out claimsExempted);
        }

        /// <summary>
        /// The classifier with a per-claim exemption: a use of survivor (pid, guid) whose claiming
        /// recording <paramref name="claimExempt"/> names (pid, guid, claiming recording id) is
        /// dropped BEFORE the survivor's uses are merged into its one entry, so an exempt earlier
        /// use never hides a later one, and counted in <paramref name="claimsExempted"/> (a stock
        /// revert's launch vessel, exempt only from the reverted flight's own claims). A null
        /// exemption keeps every use.
        /// </summary>
        internal static List<ReFlyHoldEntry> Classify(
            IReadOnlyList<(uint pid, string guid)> survivors,
            ICollection<uint> excludedPids,
            IReadOnlyList<Recording> committedRecordings,
            IReadOnlyList<GameAction> ledgerActions,
            IReadOnlyList<ChangeClaim> changeClaims,
            double rewindUT,
            Func<Recording, bool> fliesReplays,
            Func<uint, string, string, bool> claimExempt,
            out int matchedWithoutFuture,
            out int fliesNotReplayed,
            out int claimsExempted)
        {
            matchedWithoutFuture = 0;
            fliesNotReplayed = 0;
            claimsExempted = 0;
            var result = new List<ReFlyHoldEntry>();
            if (survivors == null || survivors.Count == 0) return result;
            bool hasRecordings = committedRecordings != null && committedRecordings.Count > 0;
            bool hasClaims = changeClaims != null && changeClaims.Count > 0;
            if (!hasRecordings && !hasClaims) return result;
            if (double.IsNaN(rewindUT) || double.IsInfinity(rewindUT)) return result;

            var seen = new HashSet<uint>();
            for (int s = 0; s < survivors.Count; s++)
            {
                uint pid = survivors[s].pid;
                string guid = survivors[s].guid;
                if (pid == 0u || !seen.Add(pid)) continue;
                if (excludedPids != null && excludedPids.Contains(pid)) continue;

                ReFlyHoldEntry entry = null;
                bool matched = false;
                string putBackFrom = VesselLaunchIdentity.PutBackFromGuid(guid);
                for (int r = 0; hasRecordings && r < committedRecordings.Count; r++)
                {
                    Recording rec = committedRecordings[r];
                    if (rec == null || string.IsNullOrEmpty(rec.RecordingId)) continue;
                    double claimUT;
                    string evidence;
                    if (!VesselLaunchIdentity.LiveVesselIsPositivelyRecordedLaunch(rec, pid, guid))
                    {
                        if (!IsPutBackShipGoneLater(rec, pid, putBackFrom, ledgerActions, rewindUT,
                                out claimUT, out evidence))
                            continue;
                    }
                    else if (!TryFirstFutureUse(rec, ledgerActions, rewindUT, out claimUT, out evidence))
                    {
                        matched = true;
                        continue;
                    }
                    matched = true;
                    if (evidence == EvidenceFlies && fliesReplays != null && !fliesReplays(rec))
                    {
                        fliesNotReplayed++;
                        continue;
                    }
                    if (claimExempt != null && claimExempt(pid, guid, rec.RecordingId))
                    {
                        claimsExempted++;
                        continue;
                    }

                    if (entry == null)
                        entry = new ReFlyHoldEntry { Pid = pid, LaunchGuid = guid, FirstClaimUT = double.PositiveInfinity };
                    if (evidence == EvidenceFlies)
                        entry.FlyingRecordingIds.Add(rec.RecordingId);
                    if (claimUT < entry.FirstClaimUT)
                    {
                        entry.FirstClaimUT = claimUT;
                        entry.RecordingId = rec.RecordingId;
                        entry.Evidence = evidence;
                    }
                }

                ChangeClaim lastDamage = null;
                for (int c = 0; hasClaims && c < changeClaims.Count; c++)
                {
                    ChangeClaim claim = changeClaims[c];
                    if (claim == null || !claim.Names(pid, guid)) continue;
                    matched = true;
                    if (double.IsNaN(claim.UT) || claim.UT <= rewindUT) continue;
                    if (claimExempt != null
                        && (claimExempt(pid, guid, claim.RecordingId)
                            || (claim.ArrivingRecordingId != null && claimExempt(pid, guid, claim.ArrivingRecordingId))))
                    {
                        claimsExempted++;
                        continue;
                    }
                    // A rescue out of a vessel a committed recording flies after the rewind (the
                    // player switched to the stranded pod and flew it): that recording's ghost and
                    // tip spawn carry the pod, so the rescue release would spawn a second one.
                    if (claim.Kind == ClaimKindRescue && entry != null && entry.FlyingRecordingIds.Count > 0)
                        continue;
                    if (claim.Kind == ClaimKindDamage)
                    {
                        // Judged after every other use of the ship is known. A hit has a row for each
                        // tree that flew the ship: the flight that ends last brings the ship back at
                        // its end, so the hold must name that one or both would.
                        if (lastDamage == null || claim.UT > lastDamage.UT
                            || (claim.UT == lastDamage.UT
                                && claim.LostShip?.EndUT > lastDamage.LostShip?.EndUT))
                            lastDamage = claim;
                        continue;
                    }
                    if (entry == null)
                        entry = new ReFlyHoldEntry { Pid = pid, LaunchGuid = guid, FirstClaimUT = double.PositiveInfinity };
                    if (claim.UT < entry.FirstClaimUT)
                    {
                        entry.FirstClaimUT = claim.UT;
                        entry.RecordingId = claim.RecordingId;
                        entry.Evidence = claim.Kind == ClaimKindRescue ? EvidenceRescue
                            : claim.Kind == ClaimKindLoss ? EvidenceTerminated : EvidenceChanges;
                    }
                }

                if (lastDamage != null)
                    entry = ApplyDamageClaim(entry, lastDamage, pid, guid);

                if (entry != null)
                    result.Add(entry);
                else if (matched)
                    matchedWithoutFuture++;
            }
            return result;
        }

        /// <summary>
        /// Pure: the hold of a survivor whose last hit is <paramref name="damage"/>, given the entry
        /// its other uses made (null: none). Any use but a rescue keeps the ship to itself. With a
        /// rescue the ship comes back once, after both.
        /// </summary>
        private static ReFlyHoldEntry ApplyDamageClaim(
            ReFlyHoldEntry entry, ChangeClaim damage, uint pid, string guid)
        {
            if (entry != null
                && !string.Equals(entry.Evidence, EvidenceRescue, StringComparison.Ordinal))
            {
                ParsekLog.VerboseRateLimited(RewindVesselHold.Tag,
                    "damage-claim-ignored-" + pid.ToString(CultureInfo.InvariantCulture),
                    string.Format(CultureInfo.InvariantCulture,
                        "Damage claim ignored: pid={0} rec={1} hitUT={2:F1}, the ship's other use decides it: " +
                        "evidence={3} rec={4} firstClaimUT={5:F1}",
                        pid, damage.RecordingId, damage.UT, entry.Evidence, entry.RecordingId, entry.FirstClaimUT));
                return entry;
            }
            if (entry == null)
                entry = new ReFlyHoldEntry { Pid = pid, LaunchGuid = guid, FirstClaimUT = damage.UT };
            entry.FirstClaimUT = Math.Max(entry.FirstClaimUT, damage.UT);
            entry.RecordingId = damage.RecordingId;
            entry.Evidence = EvidenceRescue;
            entry.LaterDamage = true;
            return entry;
        }

        /// <summary>
        /// Pure: the recording ids of every use the classifier counts for survivor
        /// (<paramref name="pid"/>, <paramref name="guid"/>) after <paramref name="rewindUT"/>,
        /// by the same tests as <see cref="Classify(IReadOnlyList{ValueTuple{uint, string}}, ICollection{uint}, IReadOnlyList{Recording}, IReadOnlyList{GameAction}, IReadOnlyList{ChangeClaim}, double, Func{Recording, bool}, out int, out int)"/>
        /// before its merge: each recording of the launch with a future use that replays, and
        /// the claiming recording of each change or rescue claim on it.
        /// </summary>
        internal static List<string> CollectFutureClaimantRecordingIds(
            uint pid, string guid,
            IReadOnlyList<Recording> committedRecordings,
            IReadOnlyList<GameAction> ledgerActions,
            IReadOnlyList<ChangeClaim> changeClaims,
            double rewindUT,
            Func<Recording, bool> fliesReplays)
        {
            var result = new List<string>();
            if (pid == 0u || double.IsNaN(rewindUT) || double.IsInfinity(rewindUT)) return result;
            string putBackFrom = VesselLaunchIdentity.PutBackFromGuid(guid);
            if (committedRecordings != null)
            {
                for (int r = 0; r < committedRecordings.Count; r++)
                {
                    Recording rec = committedRecordings[r];
                    if (rec == null || string.IsNullOrEmpty(rec.RecordingId)) continue;
                    double claimUT;
                    string evidence;
                    bool used = VesselLaunchIdentity.LiveVesselIsPositivelyRecordedLaunch(rec, pid, guid)
                        ? TryFirstFutureUse(rec, ledgerActions, rewindUT, out claimUT, out evidence)
                        : IsPutBackShipGoneLater(rec, pid, putBackFrom, ledgerActions, rewindUT,
                            out claimUT, out evidence);
                    if (!used) continue;
                    if (evidence == EvidenceFlies && fliesReplays != null && !fliesReplays(rec)) continue;
                    if (!result.Contains(rec.RecordingId)) result.Add(rec.RecordingId);
                }
            }
            if (changeClaims != null)
            {
                for (int c = 0; c < changeClaims.Count; c++)
                {
                    ChangeClaim claim = changeClaims[c];
                    if (claim == null || !claim.Names(pid, guid)) continue;
                    if (double.IsNaN(claim.UT) || claim.UT <= rewindUT) continue;
                    if (string.IsNullOrEmpty(claim.RecordingId) || result.Contains(claim.RecordingId)) continue;
                    result.Add(claim.RecordingId);
                }
            }
            return result;
        }

        /// <summary>
        /// Pure: every Dock and Board branch point of <paramref name="committedTrees"/> after
        /// <paramref name="rewindUT"/> that names a target vessel, as a <see cref="ChangeClaim"/>.
        /// The claiming recording is the branch point's first parent (the vessel that docked or
        /// the kerbal that boarded), as in <c>GhostChainWalker</c>; the claim's launch is the
        /// stamped target guid, else the target pid's guid in the claiming tree. A claim whose
        /// claiming recording <paramref name="claimantSkipped"/> names (it no longer plays: a
        /// Re-Fly superseded it, or it is the session's own replaced flight) is dropped and
        /// counted in <paramref name="skipped"/>. Unlike the chain walker it keeps the claims of
        /// trees whose leaves have all ended. A claim whose launch resolves to nothing carries the
        /// claiming tree's snapshots of the merged vessel (<see cref="ChangeClaim.MergedSnapshots"/>)
        /// for <see cref="AdoptPartWitnessedClaimLaunches"/>.
        /// </summary>
        internal static List<ChangeClaim> CollectChangeClaims(
            IReadOnlyList<RecordingTree> committedTrees,
            double rewindUT,
            Func<string, bool> claimantSkipped,
            out int skipped,
            Func<string, string, bool> joinedFlightClaims = null)
        {
            if (committedTrees == null || double.IsNaN(rewindUT) || double.IsInfinity(rewindUT))
            {
                skipped = 0;
                return new List<ChangeClaim>();
            }
            return CollectChangeClaimsInWindow(
                committedTrees, rewindUT, double.PositiveInfinity, claimantSkipped, out skipped, joinedFlightClaims);
        }

        /// <summary>
        /// Pure: one claim per <see cref="GameActionType.VesselDestroyed"/> row of
        /// <paramref name="ledgerActions"/> after <paramref name="rewindUT"/>: the ship is there
        /// until that UT and never back. The claim's recording is the lost ship's; with
        /// <paramref name="recordingOf"/> the claim names every copy of that ship
        /// (<see cref="ChangeClaim.LostShip"/>), without it only the vessel the row carries. A
        /// row whose flight or lost ship <paramref name="retired"/> names (superseded, or the running session's own replaced
        /// flight: that crash has not happened, that ship is flown again) claims nothing and is
        /// counted in <paramref name="skipped"/>.
        /// </summary>
        internal static List<ChangeClaim> CollectLossClaims(
            IReadOnlyList<GameAction> ledgerActions,
            double rewindUT,
            Func<string, bool> retired,
            out int skipped,
            Func<string, Recording> recordingOf = null)
        {
            return CollectHitClaims(ledgerActions, rewindUT, GameActionType.VesselDestroyed, ClaimKindLoss,
                retired, out skipped, recordingOf);
        }

        /// <summary>
        /// Pure: <see cref="CollectLossClaims"/> over the <see cref="GameActionType.VesselDamaged"/>
        /// rows: the ship is there until the hit and stands on after it without the lost parts
        /// (flight recorder design 12.9.6). One claim per hit; the classifier reads the last.
        /// </summary>
        internal static List<ChangeClaim> CollectDamageClaims(
            IReadOnlyList<GameAction> ledgerActions,
            double rewindUT,
            Func<string, bool> retired,
            out int skipped,
            Func<string, Recording> recordingOf = null)
        {
            return CollectHitClaims(ledgerActions, rewindUT, GameActionType.VesselDamaged, ClaimKindDamage,
                retired, out skipped, recordingOf);
        }

        private static List<ChangeClaim> CollectHitClaims(
            IReadOnlyList<GameAction> ledgerActions,
            double rewindUT,
            GameActionType rowType,
            string kind,
            Func<string, bool> retired,
            out int skipped,
            Func<string, Recording> recordingOf)
        {
            skipped = 0;
            var result = new List<ChangeClaim>();
            for (int i = 0; ledgerActions != null && i < ledgerActions.Count; i++)
            {
                GameAction row = ledgerActions[i];
                if (row == null || row.Type != rowType || !(row.UT > rewindUT)
                    || string.IsNullOrEmpty(row.LostRecordingId))
                    continue;
                if (retired != null
                    && (retired(row.LostRecordingId)
                        || (!string.IsNullOrEmpty(row.RecordingId) && retired(row.RecordingId))))
                {
                    skipped++;
                    continue;
                }
                result.Add(new ChangeClaim
                {
                    Pid = row.RecoveredVesselPid,
                    LaunchGuid = row.LostVesselGuid,
                    UT = row.UT,
                    RecordingId = row.LostRecordingId,
                    Kind = kind,
                    LostShip = recordingOf?.Invoke(row.LostRecordingId),
                });
            }
            return result;
        }

        /// <summary>
        /// Pure: <see cref="CollectChangeClaims"/> over the window (<paramref name="afterUT"/>,
        /// <paramref name="throughUT"/>]: the claims after the rewind UT for the holds, and the
        /// claims at or before the landing UT for the restored-world stale-vessel pass (a
        /// committed dock into a vessel the restored save still holds, todo
        /// REWIND-MIRROR-VESSELS-NOT-REMOVED gap a). A NaN bound collects nothing.
        /// <paramref name="joinedFlightClaims"/> (claimant id, joined flight id) is asked about a
        /// skipped claimant: when it answers true for the flight after the dock or board, that flight
        /// makes the claim (the arriving ship was already under way at the landing and does not play,
        /// the joined one does and carries the ship).
        /// </summary>
        internal static List<ChangeClaim> CollectChangeClaimsInWindow(
            IReadOnlyList<RecordingTree> committedTrees,
            double afterUT,
            double throughUT,
            Func<string, bool> claimantSkipped,
            out int skipped,
            Func<string, string, bool> joinedFlightClaims = null)
        {
            skipped = 0;
            var result = new List<ChangeClaim>();
            if (committedTrees == null || double.IsNaN(afterUT) || double.IsNaN(throughUT))
                return result;
            for (int t = 0; t < committedTrees.Count; t++)
            {
                RecordingTree tree = committedTrees[t];
                if (tree?.BranchPoints == null) continue;
                for (int b = 0; b < tree.BranchPoints.Count; b++)
                {
                    BranchPoint bp = tree.BranchPoints[b];
                    if (bp == null || bp.TargetVesselPersistentId == 0u) continue;
                    if (bp.Type != BranchPointType.Dock && bp.Type != BranchPointType.Board) continue;
                    if (!(bp.UT > afterUT) || !(bp.UT <= throughUT)) continue;
                    string arriving = null;
                    string claimant = bp.ParentRecordingIds != null && bp.ParentRecordingIds.Count > 0
                        ? bp.ParentRecordingIds[0] : null;
                    if (string.IsNullOrEmpty(claimant)) continue;
                    if (claimantSkipped != null && claimantSkipped(claimant))
                    {
                        string joined = joinedFlightClaims == null
                            ? null
                            : bp.ChildRecordingIds?.Find(id => !string.IsNullOrEmpty(id) && joinedFlightClaims(claimant, id));
                        if (joined == null)
                        {
                            skipped++;
                            continue;
                        }
                        arriving = claimant;
                        claimant = joined;
                    }
                    string launchGuid = MissionCrossTreeDock.ResolveClaimLaunchGuid(
                        tree, bp.TargetVesselPersistentId, bp.TargetVesselGuid);
                    result.Add(new ChangeClaim
                    {
                        Pid = bp.TargetVesselPersistentId,
                        LaunchGuid = launchGuid,
                        UT = bp.UT,
                        RecordingId = claimant,
                        ArrivingRecordingId = arriving,
                        Kind = bp.Type == BranchPointType.Dock ? "dock" : "board",
                        MergedSnapshots = VesselLaunchIdentity.NormalizeGuid(launchGuid) == null
                            ? CollectMergedSnapshots(tree, bp) : null,
                    });
                }
            }
            return result;
        }

        /// <summary>
        /// Pure: gives every claim that has no launch guid and names a space object of the
        /// rewind's world (an asteroid or comet) that object's own launch guid, so the classifier
        /// matches it by pid. A klaw grab is a Dock onto the rock; its branch point carries the
        /// rock's guid only when the build that recorded it stamped one (from PR #2902, after
        /// 1.0.3), and no recording of the claiming tree flies the rock, so the claim's launch
        /// resolved to nothing and the grabbed rock stayed real after a rewind whenever the chain
        /// feed dropped it (a grabbing flight that ends recovered or destroyed). A space object's
        /// pid is not craft-baked (stock generates it when it spawns the object, unique among live
        /// vessels), so a pid match on one is the same object; every other vessel still needs a
        /// positive launch match. <paramref name="spaceObjectGuidByPid"/> maps each space object's
        /// pid to its launch guid. Returns how many claims took a guid (the callers' summary
        /// lines carry it as <c>spaceObjectClaims=</c>).
        /// </summary>
        internal static int AdoptSpaceObjectClaimLaunches(
            IList<ChangeClaim> claims, IReadOnlyDictionary<uint, string> spaceObjectGuidByPid)
        {
            if (claims == null || spaceObjectGuidByPid == null || spaceObjectGuidByPid.Count == 0)
                return 0;
            int adopted = 0;
            for (int i = 0; i < claims.Count; i++)
            {
                ChangeClaim claim = claims[i];
                if (claim == null || claim.Pid == 0u) continue;
                if (VesselLaunchIdentity.NormalizeGuid(claim.LaunchGuid) != null) continue;
                string guid;
                if (!spaceObjectGuidByPid.TryGetValue(claim.Pid, out guid)
                    || VesselLaunchIdentity.NormalizeGuid(guid) == null)
                    continue;
                claim.LaunchGuid = guid;
                adopted++;
            }
            return adopted;
        }

        /// <summary>
        /// Pure: the snapshots <paramref name="tree"/> recorded of the vessel the merge branch
        /// point <paramref name="bp"/> made: each child recording's ghost snapshot (its start
        /// shape, taken right after the dock or board) and vessel snapshot. Empty when the tree
        /// holds none.
        /// </summary>
        internal static List<ConfigNode> CollectMergedSnapshots(RecordingTree tree, BranchPoint bp)
        {
            var result = new List<ConfigNode>();
            if (tree?.Recordings == null || bp?.ChildRecordingIds == null) return result;
            for (int c = 0; c < bp.ChildRecordingIds.Count; c++)
            {
                string id = bp.ChildRecordingIds[c];
                Recording child;
                if (string.IsNullOrEmpty(id) || !tree.Recordings.TryGetValue(id, out child) || child == null)
                    continue;
                if (child.GhostVisualSnapshot != null) result.Add(child.GhostVisualSnapshot);
                if (child.VesselSnapshot != null) result.Add(child.VesselSnapshot);
            }
            return result;
        }

        /// <summary>
        /// Pure: owner rule "a vessel a committed mission interacts with is sealed" (rewind design
        /// 1.8) for a dock or board claim whose launch resolved to nothing (no stamped partner
        /// guid and no recording of the claiming tree on the partner's pid). Such a claim matched
        /// no vessel, because a pid alone is craft-baked: a later launch of the same craft carries
        /// it. A part's flightID (<c>uid</c>) is not: stock assigns every part a fresh random one
        /// at launch (<c>ShipConstruction.AssembleForLaunch</c> calls
        /// <c>GetUniqueFlightID(flightState)</c> per part, KSP 1.12.5) and a part keeps it through a
        /// dock. So the vessel of <paramref name="worldRootParts"/> with the claim's pid is the
        /// partner when its ROOT part is a part of the vessel the claiming tree recorded right
        /// after the dock or board (<see cref="ChangeClaim.MergedSnapshots"/>); the claim then
        /// takes that vessel's launch guid and the classifier matches it as usual. The root part,
        /// not any part: the merged vessel also holds the claimer's own parts, and a vessel the
        /// claimer undocked from earlier could carry the partner's pid while holding some of them,
        /// but never its own root. A claim with a guid is never touched, and one with no snapshot,
        /// no root uid or no root match stays unmatched (counted in <paramref name="refused"/>),
        /// never held on its pid alone. Returns how many claims took a guid (the callers' summary
        /// lines carry it as <c>partWitnessClaims=</c>).
        /// </summary>
        internal static int AdoptPartWitnessedClaimLaunches(
            IList<ChangeClaim> claims,
            IReadOnlyDictionary<uint, RootPartWitness> worldRootParts,
            out int refused)
        {
            refused = 0;
            if (claims == null || worldRootParts == null || worldRootParts.Count == 0)
                return 0;
            var ic = CultureInfo.InvariantCulture;
            int adopted = 0;
            for (int i = 0; i < claims.Count; i++)
            {
                ChangeClaim claim = claims[i];
                if (claim == null || claim.Pid == 0u) continue;
                if (VesselLaunchIdentity.NormalizeGuid(claim.LaunchGuid) != null) continue;
                RootPartWitness world;
                if (!worldRootParts.TryGetValue(claim.Pid, out world)) continue;
                string reason = null;
                if (VesselLaunchIdentity.NormalizeGuid(world.LaunchGuid) == null)
                    reason = "world-vessel-no-guid";
                else if (world.RootPartUid == 0u)
                    reason = "world-vessel-no-root-uid";
                else if (claim.MergedSnapshots == null || claim.MergedSnapshots.Count == 0)
                    reason = "no-merged-snapshot";
                else if (!AnySnapshotHoldsPart(claim.MergedSnapshots, world.RootPartUid))
                    reason = "root-part-not-in-merged-vessel";
                string pidText = claim.Pid.ToString(ic);
                string recText = claim.RecordingId ?? "<none>";
                if (reason != null)
                {
                    refused++;
                    ParsekLog.VerboseRateLimited(RewindVesselHold.Tag,
                        "part-witness-refused-" + pidText + "-" + recText + "-" + reason,
                        "Unstamped " + (claim.Kind ?? "?") + " claim not matched: pid=" + pidText
                        + " rec=" + recText + " ut=" + claim.UT.ToString("F1", ic)
                        + " reason=" + reason + " - a pid alone is no launch identity, the vessel stays");
                    continue;
                }
                claim.LaunchGuid = world.LaunchGuid;
                adopted++;
                ParsekLog.VerboseRateLimited(RewindVesselHold.Tag,
                    "part-witness-adopted-" + pidText + "-" + recText,
                    "Unstamped " + (claim.Kind ?? "?") + " claim matched by part identity: pid=" + pidText
                    + " rec=" + recText + " ut=" + claim.UT.ToString("F1", ic)
                    + " rootPartUid=" + world.RootPartUid.ToString(ic)
                    + " launchGuid=" + world.LaunchGuid
                    + " - the vessel's root part is in the claiming flight's merged vessel");
            }
            return adopted;
        }

        private static bool AnySnapshotHoldsPart(List<ConfigNode> snapshots, uint flightId)
        {
            for (int i = 0; i < snapshots.Count; i++)
                if (VesselSnapshotOps.ContainsPartFlightId(snapshots[i], flightId))
                    return true;
            return false;
        }

        /// <summary>One vessel of the rewind's world and the kerbals aboard it.</summary>
        internal struct CrewedSurvivor
        {
            public uint Pid;
            public string Guid;
            public IList<string> Crew;

            public CrewedSurvivor(uint pid, string guid, IList<string> crew)
            {
                Pid = pid;
                Guid = guid;
                Crew = crew;
            }
        }

        /// <summary>
        /// Pure: owner ruling 2026-11-30 ("if I interact with a mission vessel or kerbal, then
        /// mission gets committed, then I rewind - the mission vessel and kerbal are ghosts").
        /// A committed rescue takes its kerbal out of the vessel he was stranded in, which no
        /// branch point records (only a dock or a board names a target vessel), so the claim is
        /// read off the committed <see cref="GameActionType.KerbalRescue"/> rows instead: every
        /// survivor that carries a kerbal a committed rescue after <paramref name="rewindUT"/>
        /// picks up is claimed at that rescue's UT (stock's flip, when the kerbal is taken
        /// aboard), with the survivor's own launch as the claim's launch. An ownerless rescue row
        /// (no recording: a recovery from the Tracking Station, which recovers the whole vessel)
        /// claims nothing, nor does one whose recording <paramref name="rowReplays"/> rejects (it
        /// will not play after the rewind); both are counted in <paramref name="skipped"/>.
        /// </summary>
        internal static List<ChangeClaim> CollectRescuePickupClaims(
            IReadOnlyList<CrewedSurvivor> survivors,
            IReadOnlyList<GameAction> ledgerActions,
            double rewindUT,
            Func<string, bool> rowReplays,
            out int skipped)
        {
            skipped = 0;
            var result = new List<ChangeClaim>();
            if (survivors == null || survivors.Count == 0 || ledgerActions == null
                || double.IsNaN(rewindUT) || double.IsInfinity(rewindUT))
                return result;
            for (int i = 0; i < ledgerActions.Count; i++)
            {
                GameAction a = ledgerActions[i];
                if (a == null || a.Type != GameActionType.KerbalRescue
                    || string.IsNullOrEmpty(a.KerbalName) || !(a.UT > rewindUT))
                    continue;
                if (string.IsNullOrEmpty(a.RecordingId)
                    || (rowReplays != null && !rowReplays(a.RecordingId)))
                {
                    skipped++;
                    continue;
                }
                for (int s = 0; s < survivors.Count; s++)
                {
                    CrewedSurvivor survivor = survivors[s];
                    if (survivor.Pid == 0u || survivor.Crew == null) continue;
                    bool carries = false;
                    for (int c = 0; c < survivor.Crew.Count; c++)
                    {
                        if (string.Equals(survivor.Crew[c], a.KerbalName, StringComparison.Ordinal))
                        {
                            carries = true;
                            break;
                        }
                    }
                    if (!carries) continue;
                    result.Add(new ChangeClaim
                    {
                        Pid = survivor.Pid,
                        LaunchGuid = survivor.Guid,
                        UT = a.UT,
                        RecordingId = a.RecordingId,
                        Kind = ClaimKindRescue,
                    });
                }
            }
            return result;
        }

        private static bool GuidsPositivelyEqual(string a, string b)
        {
            string na = VesselLaunchIdentity.NormalizeGuid(a);
            string nb = VesselLaunchIdentity.NormalizeGuid(b);
            return na != null && nb != null && string.Equals(na, nb, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Writes <paramref name="entry"/> as an <see cref="EntryNodeName"/> child of <paramref name="parent"/>.</summary>
        internal static void SaveEntry(ConfigNode parent, ReFlyHoldEntry entry)
        {
            if (parent == null || entry == null || entry.Pid == 0u) return;
            var ic = CultureInfo.InvariantCulture;
            ConfigNode node = parent.AddNode(EntryNodeName);
            node.AddValue("pid", entry.Pid.ToString(ic));
            if (!string.IsNullOrEmpty(entry.LaunchGuid))
                node.AddValue("launchGuid", entry.LaunchGuid);
            if (!string.IsNullOrEmpty(entry.RecordingId))
                node.AddValue("recordingId", entry.RecordingId);
            node.AddValue("firstClaimUT", entry.FirstClaimUT.ToString("R", ic));
            if (!string.IsNullOrEmpty(entry.Evidence))
                node.AddValue("evidence", entry.Evidence);
            if (entry.FlyingRecordingIds != null)
            {
                for (int i = 0; i < entry.FlyingRecordingIds.Count; i++)
                {
                    if (!string.IsNullOrEmpty(entry.FlyingRecordingIds[i]))
                        node.AddValue("flyingRecordingId", entry.FlyingRecordingIds[i]);
                }
            }
        }

        /// <summary>Reads one <see cref="EntryNodeName"/> node; null when it names no vessel or no claim UT.</summary>
        internal static ReFlyHoldEntry LoadEntry(ConfigNode node)
        {
            if (node == null) return null;
            var ic = CultureInfo.InvariantCulture;
            uint pid;
            double firstClaimUT;
            if (!uint.TryParse(node.GetValue("pid"), NumberStyles.Integer, ic, out pid) || pid == 0u)
                return null;
            if (!double.TryParse(node.GetValue("firstClaimUT"), NumberStyles.Float, ic, out firstClaimUT)
                || double.IsNaN(firstClaimUT))
                return null;
            var entry = new ReFlyHoldEntry
            {
                Pid = pid,
                LaunchGuid = NullIfEmpty(node.GetValue("launchGuid")),
                RecordingId = NullIfEmpty(node.GetValue("recordingId")),
                FirstClaimUT = firstClaimUT,
                Evidence = NullIfEmpty(node.GetValue("evidence")),
            };
            string[] flying = node.GetValues("flyingRecordingId");
            if (flying != null)
            {
                for (int i = 0; i < flying.Length; i++)
                {
                    if (!string.IsNullOrEmpty(flying[i]))
                        entry.FlyingRecordingIds.Add(flying[i]);
                }
            }
            return entry;
        }

        private static string NullIfEmpty(string s)
        {
            return string.IsNullOrEmpty(s) ? null : s;
        }

        /// <summary>
        /// Pure: the VESSEL node of <paramref name="flightState"/> for a held entry's vessel
        /// (persistentId equal, launch guid not conclusively another launch), or null.
        /// </summary>
        internal static ConfigNode FindHeldVesselNode(ConfigNode flightState, uint pid, string launchGuid)
        {
            if (flightState == null || pid == 0u) return null;
            ConfigNode[] vessels = flightState.GetNodes("VESSEL");
            for (int i = 0; i < vessels.Length; i++)
            {
                uint nodePid;
                if (!uint.TryParse(vessels[i].GetValue("persistentId"), NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out nodePid) || nodePid != pid)
                    continue;
                if (VesselLaunchIdentity.GuidsConclusivelyDiffer(
                        VesselLaunchIdentity.TryReadVesselGuid(vessels[i]), launchGuid))
                    continue;
                return vessels[i];
            }
            return null;
        }

        /// <summary>
        /// Pure: what a reload does with one saved hold entry. <c>claim-passed</c> when the
        /// clock is at or past its first claim (the committed recording plays the vessel now),
        /// <c>already-held</c> when the chain feed holds it, <c>other-launch</c> when a live
        /// vessel with that pid is conclusively another launch or is the vessel that rolled out
        /// fresh from the editor in this scene (<paramref name="liveIsFreshRollout"/>: a new
        /// launch of the craft keeps its craft-baked pid when the held vessel is not live, todo
        /// CHAIN-GHOSTS-ACTIVE-VESSEL-OUTSIDE-REFLY), <c>hold-live</c> when the
        /// vessel is live (despawn it as the invoke did), <c>no-snapshot</c> when it is gone and
        /// the rewind point's save has no copy, else <c>restore</c>.
        /// </summary>
        internal static string DecideReloadAction(
            ReFlyHoldEntry entry, double currentUT, bool alreadyGhosted, bool live, string liveGuid,
            bool hasRewindSaveCopy, bool liveIsFreshRollout = false)
        {
            if (entry == null || entry.Pid == 0u) return "invalid";
            if (!double.IsNaN(currentUT) && currentUT >= entry.FirstClaimUT) return "claim-passed";
            if (alreadyGhosted) return "already-held";
            if (live)
            {
                if (liveIsFreshRollout
                    || VesselLaunchIdentity.GuidsConclusivelyDiffer(liveGuid, entry.LaunchGuid))
                    return "other-launch";
                return "hold-live";
            }
            return hasRewindSaveCopy ? "restore" : "no-snapshot";
        }

        /// <summary>
        /// Pure: is the survivor the ship Parsek put back after <paramref name="rec"/>'s flight
        /// (<see cref="VesselLaunchIdentity.LiveVesselIsPutBackShipOf"/>), recovered or terminated
        /// after <paramref name="rewindUT"/>? The row names that flight, so without this the ship
        /// would stand real before its own recovery and could be recovered, and paid, again. A
        /// flight still ahead is not its use: the strip and the replay see to that copy.
        /// </summary>
        private static bool IsPutBackShipGoneLater(
            Recording rec, uint pid, string putBackFrom, IReadOnlyList<GameAction> ledgerActions,
            double rewindUT, out double claimUT, out string evidence)
        {
            claimUT = double.NaN;
            evidence = null;
            return VesselLaunchIdentity.LiveVesselIsPutBackShipOf(rec, pid, putBackFrom)
                && !(rec.EndUT > rewindUT)
                && TryFirstFutureUse(rec, ledgerActions, rewindUT, out claimUT, out evidence);
        }

        /// <summary>
        /// Pure: the first UT after <paramref name="rewindUT"/> at which <paramref name="rec"/>
        /// uses its vessel, and why. False when it uses it no more after the rewind UT. A
        /// recovery (terminal or row) and a Tracking Station termination row after the rewind
        /// UT count alike (owner ruling Q2, 2026-12-11): the vessel exists until that UT and
        /// then leaves, and its end spawn stays refused by the row. A ship another flight
        /// destroyed is that flight's claim (<see cref="CollectLossClaims"/>), not read here.
        /// </summary>
        internal static bool TryFirstFutureUse(
            Recording rec, IReadOnlyList<GameAction> ledgerActions, double rewindUT,
            out double claimUT, out string evidence)
        {
            claimUT = double.NaN;
            evidence = null;
            if (rec == null) return false;

            bool terminalRecovered = rec.TerminalStateValue == TerminalState.Recovered;
            if (rec.EndUT > rewindUT && !terminalRecovered)
            {
                claimUT = Math.Max(rec.StartUT, rewindUT);
                evidence = EvidenceFlies;
                return true;
            }

            double earliestRecovery = double.PositiveInfinity;
            bool earliestIsTermination = false;
            if (terminalRecovered && rec.EndUT > rewindUT)
                earliestRecovery = Math.Max(rec.StartUT, rewindUT);
            if (ledgerActions != null
                && (terminalRecovered
                    || ResurrectionRetirementEligibility.VesselOutlivedTerminal(rec.TerminalStateValue)))
            {
                for (int a = 0; a < ledgerActions.Count; a++)
                {
                    GameAction action = ledgerActions[a];
                    bool recoveryRow = RecoveredRecordingEvidence.IsRecoveryRow(action, rec.RecordingId, rewindUT);
                    bool terminationRow = !recoveryRow
                        && RecoveredRecordingEvidence.IsVesselTerminatedRow(action, rec.RecordingId, rewindUT);
                    if (!recoveryRow && !terminationRow)
                        continue;
                    if (action.UT < earliestRecovery)
                    {
                        earliestRecovery = action.UT;
                        earliestIsTermination = terminationRow;
                    }
                }
            }
            if (double.IsPositiveInfinity(earliestRecovery))
                return false;
            claimUT = earliestRecovery;
            evidence = earliestIsTermination ? EvidenceTerminated : EvidenceRecovery;
            return true;
        }
    }

    /// <summary>
    /// One survivor the committed future uses: the hold decision of a Re-Fly invoke
    /// (<see cref="ReFlyInvokeHold"/>) and of a plain rewind (<see cref="RewindVesselHold"/>).
    /// Plain data, so a hold that carries one does not reference the classifier.
    /// </summary>
    internal sealed class ReFlyHoldEntry
    {
        public uint Pid;
        public string LaunchGuid;

        /// <summary>
        /// The committed recording whose future use decided the hold (the earliest claim); on a hold for
        /// later damage the ship's own.
        /// </summary>
        public string RecordingId;

        /// <summary>UT of the first committed use after the rewind UT: the hold ghost shows until then.</summary>
        public double FirstClaimUT;

        /// <summary><see cref="ReFlyInvokeHold.EvidenceRecovery"/>, <see cref="ReFlyInvokeHold.EvidenceFlies"/>, <see cref="ReFlyInvokeHold.EvidenceChanges"/> or <see cref="ReFlyInvokeHold.EvidenceRescue"/>.</summary>
        public string Evidence;

        /// <summary>
        /// Recordings of this launch with trajectory after the rewind UT: their end spawn
        /// claim on the held pid is released, so the vessel comes back at their end.
        /// </summary>
        public List<string> FlyingRecordingIds = new List<string>();

        /// <summary>
        /// Made by a damage claim. Only for the merge with the chain holds, so not saved: after it the
        /// hold is told by its recording (<see cref="RewindVesselHold.IsDamageHoldOf"/>).
        /// </summary>
        public bool LaterDamage;

        internal ChainClaimedVessel ToClaim() =>
            new ChainClaimedVessel { Pid = Pid, LaunchGuid = LaunchGuid, FirstClaimUT = FirstClaimUT, RecordingId = RecordingId };
    }
}
