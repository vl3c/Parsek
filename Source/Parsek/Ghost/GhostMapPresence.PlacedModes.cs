using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // Map icons step 8: the lifecycle's mode switches. Where the flight and Tracking Station
    // lifecycles used to remove a live ghost's map vessel only because no conic was its path
    // (audit A F4 R1, R2, R4 to R7), they switch it to Placed and keep it; a Placed vessel is
    // re-resolved every pass and switched back to a conic in place when one covers the head, or
    // removed when its life ends. The vessel, its pid, name and type never change across a switch.
    internal static partial class GhostMapPresence
    {
        /// <summary>The Tracking Station removal reason of a Placed vessel whose head reached its
        /// terminal orbit: the create loop rebuilds it on that orbit in the same tick.</summary>
        internal const string PlacedToTerminalOrbitReason = "placed-to-terminal-orbit";

        /// <summary>What one re-resolve of a Placed map vessel did.</summary>
        internal enum PlacedModeOutcome
        {
            /// <summary>Still Placed: the placement pass keeps writing the pose.</summary>
            KeptPlaced = 0,

            /// <summary>A segment-bearing source covers the head: the conic was applied in place.</summary>
            ToConic = 1,

            /// <summary>A state-vector source covers the head: the state-vector orbit was applied
            /// in place.</summary>
            ToStateVector = 2,

            /// <summary>The life ended or a presence refusal holds: the vessel goes.</summary>
            Remove = 3,
        }

        /// <summary>
        /// PURE: the mode a re-resolved Placed map vessel switches to, from the source the resolver
        /// returned with the Placed source allowed.
        /// </summary>
        internal static PlacedModeOutcome DecidePlacedModeOutcome(TrackingStationGhostSource source)
        {
            switch (source)
            {
                case TrackingStationGhostSource.Placed:
                    return PlacedModeOutcome.KeptPlaced;
                case TrackingStationGhostSource.Segment:
                case TrackingStationGhostSource.TerminalOrbit:
                case TrackingStationGhostSource.EndpointTail:
                    return PlacedModeOutcome.ToConic;
                case TrackingStationGhostSource.StateVector:
                case TrackingStationGhostSource.StateVectorSoiGap:
                    return PlacedModeOutcome.ToStateVector;
                default:
                    return PlacedModeOutcome.Remove;
            }
        }

        /// <summary>
        /// PURE: does a Placed vessel removed for <paramref name="skipReason"/> go back to the
        /// pending queue? Only for an active Re-Fly hold, which ends while the ghost still lives;
        /// a life that ended is not re-queued (a rewind recreates the ghost through its own event).
        /// </summary>
        internal static bool ShouldRequeuePlacedRemoval(string skipReason)
        {
            return skipReason == TrackingStationGhostSkipActiveReFlyRelativeLookahead
                || skipReason == TrackingStationGhostSkipActiveReFlyRelativeUpdate;
        }

        // ---------------------------------------------------------------- flight

        /// <summary>
        /// Flight: resolve one pending or Placed entry at its sample UT with the Placed source
        /// allowed (the pending-create resolve, plus the skip reason).
        /// </summary>
        internal static TrackingStationGhostSource ResolveFlightPlacedSource(
            int idx, PendingMapVessel pending, IPlaybackTrajectory traj, double effUT,
            IReadOnlyList<Recording> committed, double loopEpochShiftSeconds,
            out OrbitSegment segment, out TrajectoryPoint point, out string skipReason,
            GhostPlaybackLogic.LoopUnitSet loopUnits = null)
        {
            bool isLoopMemberInWindow = loopEpochShiftSeconds != 0.0;
            return ResolvePendingMapCreateSource(
                idx, pending, traj, effUT, committed,
                acceptTerminalOrbitForLoopSynthesis: isLoopMemberInWindow
                    && IsTerminalOrbitSynthesisSafeForLoopMember(idx, traj, loopUnits),
                isLoopMemberInWindow: isLoopMemberInWindow,
                allowPlacedSource: true,
                operationName: "map-presence-placed-mode",
                out segment, out point, out skipReason);
        }

        /// <summary>
        /// Flight: switch a live map vessel the lifecycle was about to remove for
        /// <paramref name="fromReason"/> to Placed, when the resolver keeps the ghost Placed at its
        /// sample UT. Touches only the Placed store and the carrier set; the caller drops the entry
        /// from the store it was iterating (the conic key list or the state-vector list).
        /// </summary>
        internal static bool TrySwitchFlightGhostToPlaced(
            int idx, IPlaybackTrajectory traj, double effUT, double loopEpochShiftSeconds,
            string fromReason, bool allowSoiGapStateVectorFallback, string expectedSoiGapBody,
            GhostPlaybackLogic.LoopUnitSet loopUnits = null)
        {
            if (traj == null || !IsWithinLifeChurnRemovalReason(fromReason))
                return false;
            if (!vesselsByRecordingIndex.TryGetValue(idx, out Vessel vessel) || vessel == null)
                return false;
            var pending = new PendingMapVessel(traj, allowSoiGapStateVectorFallback, expectedSoiGapBody);
            TrackingStationGhostSource source = ResolveFlightPlacedSource(
                idx, pending, traj, effUT, PlaybackRows.All, loopEpochShiftSeconds,
                out _, out _, out string skipReason, loopUnits);
            if (source != TrackingStationGhostSource.Placed)
            {
                ParsekLog.VerboseRateLimited("Policy", "placed-switch-declined-" + idx.ToString(CultureInfo.InvariantCulture),
                    string.Format(CultureInfo.InvariantCulture,
                        "Map ghost mode switch declined: idx={0} \"{1}\" from={2} source={3} reason={4} effUT={5:F1}",
                        idx, traj.VesselName ?? "(null)", fromReason, source, skipReason ?? "(none)", effUT),
                    5.0);
                return false;
            }
            flightPlacedMapVessels[idx] = pending;
            MarkGhostVesselPlaced(idx, fromReason, effUT);
            return true;
        }

        /// <summary>
        /// Flight: every frame, re-resolve each Placed map vessel and switch it to the conic or
        /// state-vector orbit that now covers its head, keep it Placed, or remove it when its life
        /// ended. Runs in the always-run section (a carrier vessel needs no reseed cadence: the
        /// placement pass writes its pose every frame, and the hand-off to a conic must land on the
        /// frame the conic starts).
        /// </summary>
        internal static void RunFlightMapPlacedModePass(
            double currentUT, GhostPlaybackLogic.LoopUnitSet loopUnits)
        {
            if (flightPlacedMapVessels.Count == 0)
                return;
            var committed = PlaybackRows.All;
            // A per-frame pass: reuse one key list instead of copying the keys into a new one every
            // frame. Taken out of the field while in use, so a re-entrant pass builds its own.
            List<int> keys = placedModePassKeys ?? new List<int>();
            placedModePassKeys = null;
            try
            {
                keys.Clear();
                keys.AddRange(flightPlacedMapVessels.Keys);
                RunFlightMapPlacedModePassOver(keys, currentUT, loopUnits, committed);
            }
            finally
            {
                keys.Clear();
                placedModePassKeys = keys;
            }
        }

        // The key list RunFlightMapPlacedModePass reuses; empty between passes.
        private static List<int> placedModePassKeys;

        private static void RunFlightMapPlacedModePassOver(
            List<int> keys, double currentUT, GhostPlaybackLogic.LoopUnitSet loopUnits,
            IReadOnlyList<Recording> committed)
        {
            int kept = 0, toConic = 0, toStateVector = 0, removed = 0, dropped = 0, loopHidden = 0;
            for (int k = 0; k < keys.Count; k++)
            {
                int idx = keys[k];
                if (!flightPlacedMapVessels.TryGetValue(idx, out PendingMapVessel pending))
                    continue;
                IPlaybackTrajectory traj = pending.Trajectory;
                if (traj == null || !vesselsByRecordingIndex.ContainsKey(idx))
                {
                    flightPlacedMapVessels.Remove(idx);
                    dropped++;
                    continue;
                }
                if (committed != null && idx >= 0 && idx < committed.Count
                    && ShouldDriveOverlapPerInstance(committed[idx], idx, committed, loopUnits))
                    continue;

                double effUT = ResolveMapPresenceSampleUT(
                    idx, traj.StartUT, traj.EndUT, currentUT, loopUnits,
                    out bool renderHidden, out double loopEpochShiftSeconds);
                if (renderHidden)
                {
                    // Map icons step 10: kept, hidden by the placement pass, re-driven in window.
                    KeepMapGhostHiddenOutOfLoopWindow(idx, loopUnits, "flight-placed");
                    loopHidden++;
                    continue;
                }

                TrackingStationGhostSource source = ResolveFlightPlacedSource(
                    idx, pending, traj, effUT, committed, loopEpochShiftSeconds,
                    out OrbitSegment segment, out TrajectoryPoint point, out string skipReason, loopUnits);
                if (source == TrackingStationGhostSource.Segment
                    && !TryResolveReaimedCoveringSegment(
                        idx, traj.RecordingId, Parsek.Reaim.ReaimedTrajectory.UnwrapRecorded(traj).OrbitSegments, currentUT, effUT, loopUnits,
                        segment, out segment))
                {
                    kept++;
                    continue;
                }

                switch (ApplyFlightPlacedModeOutcome(
                    idx, pending, traj, source, segment, point, effUT, loopEpochShiftSeconds, currentUT,
                    loopUnits, skipReason))
                {
                    case PlacedModeOutcome.KeptPlaced: kept++; break;
                    case PlacedModeOutcome.ToConic: toConic++; break;
                    case PlacedModeOutcome.ToStateVector: toStateVector++; break;
                    default: removed++; break;
                }
            }

            if (ParsekLog.IsVerboseEnabled)
                ParsekLog.VerboseRateLimitedComposed("Policy", PlacedModePassSummaryKey,
                    new PlacedModePassSummary
                    {
                        Placed = keys.Count,
                        Kept = kept,
                        ToConic = toConic,
                        ToStateVector = toStateVector,
                        Removed = removed,
                        Dropped = dropped,
                        LoopHidden = loopHidden,
                        UT = currentUT,
                    },
                    PlacedModePassSummaryFormatter,
                    5.0);
        }

        private static readonly string PlacedModePassSummaryKey =
            ParsekLog.ComposeKey("Policy", "flight-placed-mode-pass");

        private struct PlacedModePassSummary
        {
            public int Placed, Kept, ToConic, ToStateVector, Removed, Dropped, LoopHidden;
            public double UT;
        }

        private static readonly Func<PlacedModePassSummary, string> PlacedModePassSummaryFormatter =
            l => string.Format(CultureInfo.InvariantCulture,
                "Flight placed-mode pass: placed={0} kept={1} toConic={2} toStateVector={3} removed={4} dropped={5} loopHidden={6} ut={7:F1}",
                l.Placed, l.Kept, l.ToConic, l.ToStateVector, l.Removed, l.Dropped, l.LoopHidden, l.UT);

        // Flight: apply one re-resolve of a Placed vessel. Bookkeeping per outcome mirrors the
        // create pass's (the conic key for Pass 2, the state-vector list for Pass 3).
        private static PlacedModeOutcome ApplyFlightPlacedModeOutcome(
            int idx, PendingMapVessel pending, IPlaybackTrajectory traj,
            TrackingStationGhostSource source, OrbitSegment segment, TrajectoryPoint point,
            double effUT, double loopEpochShiftSeconds, double currentUT,
            GhostPlaybackLogic.LoopUnitSet loopUnits, string skipReason)
        {
            PlacedModeOutcome outcome = DecidePlacedModeOutcome(source);
            if (outcome != PlacedModeOutcome.Remove)
                ReleasePlacedFinalPoseHold(idx, "life-resumed");
            switch (outcome)
            {
                case PlacedModeOutcome.KeptPlaced:
                    return outcome;

                case PlacedModeOutcome.ToConic:
                    DriveGhostOrbitForLoopSample(
                        idx, traj, segment, SegmentDriveSource(source), currentUT, effUT, loopUnits);
                    if (TryGetMapOrbitKey(source, segment, out var orbitKey))
                        flightLastMapOrbitByIndex[idx] = orbitKey;
                    flightSoiGapStateVectorExpectedBodies.Remove(idx);
                    flightPlacedMapVessels.Remove(idx);
                    ClearGhostVesselPlaced(idx, source, effUT);
                    return outcome;

                case PlacedModeOutcome.ToStateVector:
                    bool soiGap = source == TrackingStationGhostSource.StateVectorSoiGap;
                    IPlaybackTrajectory drawn = DrawnStateVectorPath(
                        loopUnits, idx, traj, source, currentUT, effUT, ref point);
                    if (UpdateGhostOrbitFromStateVectors(
                            idx, drawn, point, effUT,
                            allowOrbitalCheckpointStateVector: soiGap,
                            stateVectorUpdateReason: soiGap
                                ? SoiGapStateVectorFallbackReason
                                : "placed-to-state-vector",
                            loopEpochShiftSeconds: loopEpochShiftSeconds))
                    {
                        RemoveGhostVesselForRecording(idx, TrackingStationGhostSkipActiveReFlyRelativeUpdate);
                        flightPendingMapVessels[idx] = pending;
                        return PlacedModeOutcome.Remove;
                    }
                    flightStateVectorOrbitTrajectories[idx] = traj;
                    if (soiGap)
                        flightSoiGapStateVectorExpectedBodies[idx] = pending.ExpectedSoiGapBody;
                    else
                        flightSoiGapStateVectorExpectedBodies.Remove(idx);
                    flightPlacedMapVessels.Remove(idx);
                    ClearGhostVesselPlaced(idx, source, effUT);
                    return outcome;

                default:
                    // Map icons step 9: a landed or splashed ghost whose real vessel is still to
                    // spawn keeps its icon at the touchdown pose until the spawn takes over.
                    if (TryHoldPlacedForTerminalRealSpawn(idx, traj, effUT, loopEpochShiftSeconds))
                        return PlacedModeOutcome.KeptPlaced;
                    string reason = string.IsNullOrEmpty(skipReason) ? "placed-life-ended" : skipReason;
                    RemoveGhostVesselForRecording(idx, reason);
                    if (ShouldRequeuePlacedRemoval(skipReason))
                        flightPendingMapVessels[idx] = pending;
                    ParsekLog.Info("Policy", string.Format(CultureInfo.InvariantCulture,
                        "Removed placed ghost map vessel for #{0} \"{1}\" reason={2} effUT={3:F1} requeued={4}",
                        idx, traj.VesselName ?? "(null)", reason, effUT, ShouldRequeuePlacedRemoval(skipReason)));
                    return outcome;
            }
        }

        /// <summary>
        /// Flight: keep a Placed vessel whose life ended, held at its final recorded pose, while
        /// its landed or splashed real vessel is still to spawn
        /// (<see cref="ParsekPlaybackPolicy.ShouldHoldPlacedForTerminalRealSpawn"/>). True when held.
        /// </summary>
        internal static bool TryHoldPlacedForTerminalRealSpawn(
            int idx, IPlaybackTrajectory traj, double effUT, double loopEpochShiftSeconds)
        {
            if (!ParsekPlaybackPolicy.ShouldHoldPlacedForTerminalRealSpawn(
                    traj as Recording, loopEpochShiftSeconds != 0.0, effUT))
            {
                ReleasePlacedFinalPoseHold(idx, "no-pending-spawn");
                return false;
            }
            if (!vesselsByRecordingIndex.TryGetValue(idx, out Vessel vessel) || vessel == null)
                return false;
            if (placedFinalPoseHoldPids.Add(vessel.persistentId))
            {
                ParsekLog.Info("Policy", string.Format(CultureInfo.InvariantCulture,
                    "Placed ghost held at its final pose for a pending real spawn: #{0} \"{1}\" pid={2} " +
                    "terminal={3} effUT={4:F1} endUT={5:F1}",
                    idx, traj.VesselName ?? "(null)", vessel.persistentId,
                    traj.TerminalStateValue?.ToString() ?? "(none)", effUT, traj.EndUT));
            }
            return true;
        }

        /// <summary>Drops a final-pose hold (the spawn ran, or the clock went back inside the life).</summary>
        internal static void ReleasePlacedFinalPoseHold(int idx, string reason)
        {
            if (placedFinalPoseHoldPids.Count == 0)
                return;
            if (!vesselsByRecordingIndex.TryGetValue(idx, out Vessel vessel) || vessel == null)
                return;
            if (placedFinalPoseHoldPids.Remove(vessel.persistentId))
            {
                ParsekLog.Verbose("Policy", string.Format(CultureInfo.InvariantCulture,
                    "Placed ghost final-pose hold released: #{0} pid={1} reason={2}",
                    idx, vessel.persistentId, reason ?? "(none)"));
            }
        }

        // ---------------------------------------------------------------- chain re-point

        /// <summary>What happens to a chain's map vessel when another member of the chain is to
        /// get one (map icons step 9; loop replays since step 10).</summary>
        internal enum ChainRepointDecision
        {
            /// <summary>No other member owns a vessel: the new member gets its own.</summary>
            Create = 0,

            /// <summary>The owner's vessel moves to the new member in place: the same vessel, pid,
            /// target and focus, with the new member's name, type and mode.</summary>
            Repoint = 1,

            /// <summary>The owner's vessel is removed and the new member gets its own (a create
            /// the new member's source does not accept).</summary>
            RemoveAndCreate = 2,

            /// <summary>The new member already has its vessel: nothing moves.</summary>
            None = 3,

            /// <summary>A loop replay whose vessel is on a later member of the chain still in its
            /// loop window: nothing moves and nothing is built; the new member asks again on a later
            /// tick, once that window ended (the icon stays on the later member, the carrier rule's
            /// highest in-window index).</summary>
            Wait = 4,
        }

        /// <summary>
        /// PURE: the chain handoff of one map vessel (map icons step 9, audit A F11; step 10 for a
        /// loop replay). A flight stored in pieces is one vessel to the player, so where another
        /// member owns a live map vessel and the new member's source is one a create would accept,
        /// the vessel is re-pointed (no remove and re-create, so the icon, target and camera focus
        /// survive). In a loop replay the owner may still be in its window: a later new member
        /// takes the vessel over, an earlier one waits until the owner's window ends (a cycle that
        /// starts before the last one's tail ended).
        /// </summary>
        internal static ChainRepointDecision DecideChainRepoint(
            bool hasPreviousOwner, bool previousOwnerIsNewIndex, bool previousOwnerHasVessel,
            bool newIndexHasVessel, bool sourceAccepted,
            bool loopReplay, bool previousOwnerInLoopWindow, bool newIndexIsLaterInChain)
        {
            if (newIndexHasVessel)
                return ChainRepointDecision.None;
            if (!hasPreviousOwner || previousOwnerIsNewIndex || !previousOwnerHasVessel)
                return ChainRepointDecision.Create;
            if (!sourceAccepted)
                return ChainRepointDecision.RemoveAndCreate;
            if (loopReplay && previousOwnerInLoopWindow && !newIndexIsLaterInChain)
                return ChainRepointDecision.Wait;
            return ChainRepointDecision.Repoint;
        }

        /// <summary>
        /// A committed index that replays on a loop clock: a mission loop unit member, or a
        /// recording with its own loop toggle.
        /// </summary>
        internal static bool IsLoopReplayIndex(int idx, Recording rec, GhostPlaybackLogic.LoopUnitSet loopUnits)
        {
            return (loopUnits != null && loopUnits.TryGetUnitForMember(idx, out _))
                || (rec != null && rec.LoopPlayback);
        }

        /// <summary>
        /// The loop inputs of <see cref="DecideChainRepoint"/> for the chain owner
        /// <paramref name="ownerIndex"/> and the new member <paramref name="newIndex"/>: whether
        /// either replays on a loop clock, whether the owner is inside its loop window at
        /// <paramref name="currentUT"/> (the placement pass's own clock), and whether the new member
        /// comes later in the chain.
        /// </summary>
        internal static void ResolveChainRepointLoopInputs(
            int newIndex, Recording newRec, int ownerIndex, Recording ownerRec, double currentUT,
            GhostPlaybackLogic.LoopUnitSet loopUnits,
            out bool loopReplay, out bool ownerInLoopWindow, out bool newIsLater)
        {
            bool ownerLoop = ownerRec != null && IsLoopReplayIndex(ownerIndex, ownerRec, loopUnits);
            loopReplay = ownerLoop || IsLoopReplayIndex(newIndex, newRec, loopUnits);
            ownerInLoopWindow = false;
            if (ownerLoop)
            {
                GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                    ownerIndex, ownerRec.StartUT, ownerRec.EndUT, currentUT, loopUnits, out bool ownerHidden);
                ownerInLoopWindow = !ownerHidden;
            }
            newIsLater = ownerRec != null && newRec != null && newRec.ChainIndex > ownerRec.ChainIndex;
        }

        // The Wait line's composed rate key: one shared key, a per-frame aggregate line.
        private static readonly string ChainRepointWaitRateKey =
            ParsekLog.ComposeKey("Policy", "chain-repoint-wait");

        private static readonly Func<(int newIndex, int owner, string chainId), string> ChainRepointWaitFormatter =
            w => string.Format(CultureInfo.InvariantCulture,
                "Chain map vessel re-point waits: #{0} for #{1} still in its loop window chain={2}",
                w.newIndex, w.owner, w.chainId ?? "(null)");

        /// <summary>
        /// Flight: hand the chain's live map vessel from its owner to <paramref name="newIndex"/>
        /// in place, in the mode the new member's <paramref name="source"/> asks for (map icons
        /// step 9; replaces the remove and re-create of <c>chain-segment-replaced</c>; a loop
        /// replay too since step 10, its vessel then seeded on the new member's loop epoch shift
        /// <paramref name="loopEpochShiftSeconds"/>, which only the loop-aware per-frame create
        /// resolves). The vessel's ids and index keys move to the new member, its orbit or Placed
        /// mode is switched the way the Placed mode pass switches it, and the ghost protos' names
        /// and types are re-read once, since the recording behind the vessel changed. Returns
        /// <see cref="ChainRepointDecision.Repoint"/> when the vessel moved and
        /// <see cref="ChainRepointDecision.Wait"/> when the new member must stay pending (the
        /// caller creates nothing for either).
        /// </summary>
        internal static ChainRepointDecision TryRepointChainMapVessel(
            int newIndex, PendingMapVessel pending, IPlaybackTrajectory traj,
            TrackingStationGhostSource source, OrbitSegment segment, TrajectoryPoint point,
            double effUT, double loopEpochShiftSeconds, double currentUT,
            GhostPlaybackLogic.LoopUnitSet loopUnits)
        {
            var committed = PlaybackRows.All;
            if (traj == null || committed == null || newIndex < 0 || newIndex >= committed.Count)
                return ChainRepointDecision.Create;
            Recording newRec = committed[newIndex];
            string chainId = newRec?.ChainId;
            if (string.IsNullOrEmpty(chainId))
                return ChainRepointDecision.Create;
            bool hasOwner = flightChainMapOwner.TryGetValue(chainId, out int oldIndex);
            Vessel vessel = null;
            bool oldHasVessel = hasOwner && oldIndex != newIndex
                && vesselsByRecordingIndex.TryGetValue(oldIndex, out vessel) && vessel != null;
            Recording ownerRec = oldHasVessel && oldIndex >= 0 && oldIndex < committed.Count
                ? committed[oldIndex]
                : null;
            ResolveChainRepointLoopInputs(
                newIndex, newRec, oldIndex, ownerRec, currentUT, loopUnits,
                out bool loopReplay, out bool ownerInLoopWindow, out bool newIsLater);
            ChainRepointDecision decision = DecideChainRepoint(
                hasOwner, hasOwner && oldIndex == newIndex, oldHasVessel,
                vesselsByRecordingIndex.ContainsKey(newIndex), IsMapCreateAcceptedSource(source),
                loopReplay, ownerInLoopWindow, newIsLater);
            if (decision == ChainRepointDecision.Wait)
            {
                if (ParsekLog.IsVerboseEnabled)
                    ParsekLog.VerboseRateLimitedComposed("Policy", ChainRepointWaitRateKey,
                        (newIndex, oldIndex, chainId), ChainRepointWaitFormatter, 5.0);
                return decision;
            }
            if (decision != ChainRepointDecision.Repoint)
                return decision;

            uint pid = vessel.persistentId;
            string fromId = committed[oldIndex]?.RecordingId;
            vesselsByRecordingIndex.Remove(oldIndex);
            flightPlacedMapVessels.Remove(oldIndex);
            flightLoopKeptMapVessels.Remove(oldIndex);
            flightStateVectorOrbitTrajectories.Remove(oldIndex);
            flightLastMapOrbitByIndex.Remove(oldIndex);
            flightSoiGapStateVectorExpectedBodies.Remove(oldIndex);
            placedFinalPoseHoldPids.Remove(pid);
            TrackRecordingGhostVessel(newIndex, traj, vessel);
            flightChainMapOwner[chainId] = newIndex;
            flightPendingMapVessels.Remove(newIndex);

            string mode;
            switch (DecidePlacedModeOutcome(source))
            {
                case PlacedModeOutcome.KeptPlaced:
                    flightPlacedMapVessels[newIndex] = pending;
                    MarkGhostVesselPlaced(newIndex, "chain-repoint", effUT);
                    mode = "placed";
                    break;
                case PlacedModeOutcome.ToConic:
                    DriveGhostOrbitForLoopSample(
                        newIndex, traj, segment, SegmentDriveSource(source), currentUT, effUT, loopUnits);
                    if (TryGetMapOrbitKey(source, segment, out var orbitKey))
                        flightLastMapOrbitByIndex[newIndex] = orbitKey;
                    ClearGhostVesselPlaced(newIndex, source, effUT);
                    mode = "conic";
                    break;
                default:
                    bool soiGap = source == TrackingStationGhostSource.StateVectorSoiGap;
                    IPlaybackTrajectory drawn = DrawnStateVectorPath(
                        loopUnits, newIndex, traj, source, currentUT, effUT, ref point);
                    if (UpdateGhostOrbitFromStateVectors(
                            newIndex, drawn, point, effUT,
                            allowOrbitalCheckpointStateVector: soiGap,
                            stateVectorUpdateReason: "chain-repoint",
                            loopEpochShiftSeconds: loopEpochShiftSeconds))
                    {
                        // An active Re-Fly holds the new member: the vessel goes, the member waits.
                        RemoveGhostVesselForRecording(newIndex, TrackingStationGhostSkipActiveReFlyRelativeUpdate);
                        flightPendingMapVessels[newIndex] = pending;
                        mode = "refly-held";
                        break;
                    }
                    flightStateVectorOrbitTrajectories[newIndex] = traj;
                    if (soiGap)
                        flightSoiGapStateVectorExpectedBodies[newIndex] = pending.ExpectedSoiGapBody;
                    ClearGhostVesselPlaced(newIndex, source, effUT);
                    mode = "state-vector";
                    break;
            }

            RefreshGhostProtoNamesAndTypes("chain-repoint");
            ParsekLog.Info("Policy", string.Format(CultureInfo.InvariantCulture,
                "Chain map vessel re-pointed: pid={0} #{1} {2} -> #{3} {4} chain={5} source={6} mode={7} effUT={8:F1} " +
                "loop={9} ownerInWindow={10} loopShift={11:F1}",
                pid, oldIndex, fromId ?? "(null)", newIndex, traj.RecordingId ?? "(null)", chainId,
                source, mode, effUT, loopReplay, ownerInLoopWindow, loopEpochShiftSeconds));
            return ChainRepointDecision.Repoint;
        }

        // ---------------------------------------------------------------- tracking station

        /// <summary>
        /// Tracking Station: resolve one committed index at its sample UT with the Placed source
        /// allowed, with the same inputs the create loop passes.
        /// </summary>
        internal static TrackingStationGhostSource ResolveTrackingStationPlacedSource(
            int idx, Recording rec, HashSet<string> suppressed, double currentUT, double effUT,
            GhostPlaybackLogic.LoopUnitSet loopUnits, string context,
            out OrbitSegment segment, out TrajectoryPoint point, out string skipReason)
        {
            bool isSuppressed = rec != null && !string.IsNullOrEmpty(rec.RecordingId)
                && suppressed != null && suppressed.Contains(ShipRowId.Recorded(rec.RecordingId));
            bool realVesselExists = rec != null && rec.VesselPersistentId != 0
                && GhostPlaybackLogic.RealVesselExistsForRecording(rec);
            bool liveLaunchMatchedAnchorOfActiveMember = realVesselExists
                && RelativeAnchorResolver.WasLiveBoundThisOrLastFrame(rec.RecordingId);
            int cachedStateVectorIndex = trackingStationStateVectorCachedIndices.TryGetValue(idx, out int cached)
                ? cached
                : -1;
            TrackingStationGhostSource source = ResolveTrackingStationGhostSourceCore(
                rec,
                isSuppressed,
                realVesselExists,
                effUT,
                ref cachedStateVectorIndex,
                out segment,
                out point,
                out skipReason,
                batch: null,
                recordingIndex: idx,
                context: context,
                loopMemberInWindow: (currentUT - effUT) != 0.0,
                liveLaunchMatchedAnchorOfActiveMember: liveLaunchMatchedAnchorOfActiveMember,
                transferMemberDescentContinuation:
                    GhostPlaybackLogic.IsTransferMemberDescentContinuation(
                        loopUnits, idx, currentUT, rec.StartUT, rec.EndUT),
                allowPlacedSource: true,
                oneOwnerPerChain: true);
            trackingStationStateVectorCachedIndices[idx] = cachedStateVectorIndex;
            return source;
        }

        /// <summary>
        /// Tracking Station: switch a live map vessel the refresh was about to remove for
        /// <paramref name="fromReason"/> to Placed, when the resolver keeps the ghost Placed, or onto
        /// its end orbit when the flight ended there (<see cref="ShouldStayOnEndOrbitInPlace"/>).
        /// </summary>
        internal static bool TrySwitchTrackingStationGhostToPlaced(
            int idx, IReadOnlyList<Recording> committed, HashSet<string> suppressed,
            double currentUT, GhostPlaybackLogic.LoopUnitSet loopUnits, string fromReason)
        {
            if (!IsWithinLifeChurnRemovalReason(fromReason))
                return false;
            if (committed == null || idx < 0 || idx >= committed.Count)
                return false;
            if (!vesselsByRecordingIndex.TryGetValue(idx, out Vessel vessel) || vessel == null)
                return false;
            Recording rec = committed[idx];
            if (rec == null)
                return false;
            double effUT = GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                idx, rec.StartUT, rec.EndUT, currentUT, loopUnits, out bool renderHidden);
            if (renderHidden)
                return false;
            TrackingStationGhostSource source = ResolveTrackingStationPlacedSource(
                idx, rec, suppressed, currentUT, effUT, loopUnits, "tracking-station-placed-switch",
                out OrbitSegment segment, out _, out string skipReason);
            if (source != TrackingStationGhostSource.Placed)
            {
                if (TryStayOnEndOrbitInPlace(
                        idx, rec, source, segment, currentUT, effUT, loopUnits, fromReason))
                    return true;
                ParsekLog.VerboseRateLimited(Tag, "ts-placed-switch-declined-" + idx.ToString(ic),
                    string.Format(ic,
                        "Map ghost mode switch declined: idx={0} \"{1}\" from={2} source={3} reason={4} effUT={5:F1}",
                        idx, rec.VesselName ?? "(null)", fromReason, source, skipReason ?? "(none)", effUT),
                    5.0);
                return false;
            }
            trackingStationPlacedTrajectories[idx] = rec;
            trackingStationStateVectorOrbitTrajectories.Remove(idx);
            MarkGhostVesselPlaced(idx, fromReason, effUT);
            return true;
        }

        /// <summary>
        /// PURE: does a ghost whose flight ended in orbit keep its map vessel and go onto the end
        /// orbit, instead of being removed for the create loop of the same tick to build another
        /// there? The row selection and the map camera stay only with the same vessel. Only outside
        /// a loop replay, past the end, and where the create loop would draw the ghost
        /// (<paramref name="hiddenAsNeverReplayed"/>: its own last refusals).
        /// </summary>
        internal static bool ShouldStayOnEndOrbitInPlace(
            TrackingStationGhostSource source, string fromReason, double effUT, double endUT,
            bool loopReplay, bool hiddenAsNeverReplayed)
        {
            return (source == TrackingStationGhostSource.TerminalOrbit
                    || source == TrackingStationGhostSource.EndpointTail)
                && (fromReason == "tracking-station-state-vector-expired"
                    || fromReason == "tracking-station-expired")
                && !loopReplay
                && effUT >= endUT
                && !hiddenAsNeverReplayed;
        }

        private static bool TryStayOnEndOrbitInPlace(
            int idx, Recording rec, TrackingStationGhostSource source, OrbitSegment segment,
            double currentUT, double effUT, GhostPlaybackLogic.LoopUnitSet loopUnits, string fromReason)
        {
            bool loopReplay = effUT != currentUT || rec.LoopPlayback;
            bool neverReplayed = !loopReplay && (IsSuppressedByActiveSession(idx)
                || GhostPlaybackLogic.ResolveReplayScope(
                    rec, onLoopClock: false, currentUT,
                    SessionSuppressionState.ActiveMarker, notePlayhead: false).HidesGhost);
            if (!ShouldStayOnEndOrbitInPlace(
                    source, fromReason, effUT, rec.EndUT, loopReplay, neverReplayed))
                return false;
            if (source == TrackingStationGhostSource.TerminalOrbit)
            {
                if (!TryApplyTerminalOrbitInPlace(idx, rec, effUT))
                    return false;
            }
            else
            {
                DriveGhostOrbitForLoopSample(
                    idx, rec, segment, SegmentDriveSource(source), currentUT, effUT, loopUnits);
            }
            trackingStationStateVectorOrbitTrajectories.Remove(idx);
            trackingStationStateVectorCachedIndices.Remove(idx);
            ParsekLog.Info(Tag, string.Format(ic,
                "Map ghost stays on its end orbit: idx={0} \"{1}\" pid={2} from={3} source={4} ut={5:F1}",
                idx, rec.VesselName ?? "(null)", vesselsByRecordingIndex[idx].persistentId,
                fromReason, source, effUT));
            return true;
        }

        /// <summary>
        /// Tracking Station: one Placed ghost's refresh. Returns the removal reason, or null to keep
        /// the vessel (still Placed, or switched to a conic or state-vector orbit in place).
        /// </summary>
        internal static string RefreshTrackingStationPlacedGhost(
            int idx, Recording rec, HashSet<string> suppressed, double currentUT, double effUT,
            GhostPlaybackLogic.LoopUnitSet loopUnits)
        {
            double tsLoopEpochShift = currentUT - effUT;
            TrackingStationGhostSource source = ResolveTrackingStationPlacedSource(
                idx, rec, suppressed, currentUT, effUT, loopUnits, "tracking-station-placed-mode",
                out OrbitSegment segment, out TrajectoryPoint point, out string skipReason);
            PlacedModeOutcome outcome = DecidePlacedModeOutcome(source);
            switch (outcome)
            {
                case PlacedModeOutcome.KeptPlaced:
                    HoldPlacedWhereItLanded(idx, rec, effUT);
                    return null;

                case PlacedModeOutcome.ToConic:
                    // The Tracking Station drives a terminal-orbit vessel with no stored bounds
                    // (its create path). Map icons step 9: the terminal orbit goes onto the same
                    // vessel in place, so its pid, row selection and target survive; only when
                    // no seed resolves is it handed to the create loop of this same tick.
                    if (source == TrackingStationGhostSource.TerminalOrbit)
                    {
                        if (!TryApplyTerminalOrbitInPlace(idx, rec, effUT))
                            return PlacedToTerminalOrbitReason;
                        trackingStationPlacedTrajectories.Remove(idx);
                        ClearGhostVesselPlaced(idx, source, effUT);
                        return null;
                    }
                    DriveGhostOrbitForLoopSample(
                        idx, rec, segment, SegmentDriveSource(source), currentUT, effUT, loopUnits,
                        effectiveOrbitSegments: source == TrackingStationGhostSource.Segment
                            ? ResolveEffectiveMapOrbitSegments(idx, rec, currentUT, loopUnits)
                            : null);
                    trackingStationPlacedTrajectories.Remove(idx);
                    ClearGhostVesselPlaced(idx, source, effUT);
                    return null;

                case PlacedModeOutcome.ToStateVector:
                    IPlaybackTrajectory drawn = DrawnStateVectorPath(
                        loopUnits, idx, rec, source, currentUT, effUT, ref point);
                    if (UpdateGhostOrbitFromStateVectors(
                            idx, drawn, point, effUT,
                            allowOrbitalCheckpointStateVector:
                                source == TrackingStationGhostSource.StateVectorSoiGap,
                            stateVectorUpdateReason: "placed-to-state-vector",
                            loopEpochShiftSeconds: tsLoopEpochShift))
                        return TrackingStationGhostSkipActiveReFlyRelativeUpdate;
                    trackingStationStateVectorOrbitTrajectories[idx] = rec;
                    trackingStationPlacedTrajectories.Remove(idx);
                    ClearGhostVesselPlaced(idx, source, effUT);
                    return null;

                default:
                    return string.IsNullOrEmpty(skipReason) ? "placed-life-ended" : skipReason;
            }
        }

        /// <summary>
        /// PURE (map icons step 9): does the Tracking Station hold a chain member's removal until
        /// the create loop of the same tick ran, so a later member of its chain can take the
        /// vessel in place? Only for a branch-0 chain member past its own end, outside a loop
        /// replay, with a later member of the chain that has no vessel yet. A member whose life
        /// goes on (a mode rebuild of its own) is removed at once, as before.
        /// </summary>
        internal static bool ShouldDeferTrackingStationChainRemoval(
            Recording rec, double effUT, bool loopReplay, bool laterUntrackedMemberExists)
        {
            return rec != null
                && !string.IsNullOrEmpty(rec.ChainId)
                && rec.ChainBranch == 0
                && !loopReplay
                && !double.IsNaN(effUT)
                && effUT >= rec.EndUT
                && laterUntrackedMemberExists;
        }

        /// <summary>
        /// Tracking Station: the removals of this tick's refresh that wait for the create loop
        /// (<see cref="ShouldDeferTrackingStationChainRemoval"/>), taken out of
        /// <paramref name="toRemove"/>. Null when none waits.
        /// </summary>
        internal static List<(int idx, string reason)> TakeDeferredTrackingStationChainRemovals(
            List<(int idx, string reason)> toRemove, IReadOnlyList<Recording> committed,
            double currentUT, GhostPlaybackLogic.LoopUnitSet loopUnits)
        {
            if (toRemove == null || committed == null)
                return null;
            List<(int idx, string reason)> deferred = null;
            for (int i = toRemove.Count - 1; i >= 0; i--)
            {
                int idx = toRemove[i].idx;
                if (idx < 0 || idx >= committed.Count || toRemove[i].reason == PlacedToTerminalOrbitReason)
                    continue;
                Recording rec = committed[idx];
                if (rec == null || string.IsNullOrEmpty(rec.ChainId))
                    continue;
                try
                {
                    double effUT = GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                        idx, rec.StartUT, rec.EndUT, currentUT, loopUnits, out bool renderHidden);
                    bool loopReplay = renderHidden || effUT != currentUT || rec.LoopPlayback;
                    if (!ShouldDeferTrackingStationChainRemoval(
                            rec, effUT, loopReplay, HasLaterUntrackedChainMember(rec, committed)))
                        continue;
                }
                catch (System.Exception ex)
                {
                    // Not deferred: its removal goes on now (todo PAT-3).
                    ContainTrackingStationRecordingFailure("tracking-station-chain-removal", idx, rec, ex);
                    continue;
                }
                if (deferred == null) deferred = new List<(int idx, string reason)>();
                deferred.Add(toRemove[i]);
                toRemove.RemoveAt(i);
            }
            return deferred;
        }

        private static bool HasLaterUntrackedChainMember(Recording rec, IReadOnlyList<Recording> committed)
        {
            for (int j = 0; j < committed.Count; j++)
            {
                Recording other = committed[j];
                if (other != null && other.ChainBranch == 0 && other.ChainIndex > rec.ChainIndex
                    && string.Equals(other.ChainId, rec.ChainId, System.StringComparison.Ordinal)
                    && !vesselsByRecordingIndex.ContainsKey(j))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Tracking Station (map icons step 9): hand the live map vessel of an earlier member of
        /// <paramref name="rec"/>'s chain, held in <paramref name="deferred"/>, to
        /// <paramref name="newIndex"/> in place, in the mode the create loop's
        /// <paramref name="source"/> asks for, instead of removing it and building another. In a
        /// loop replay (map icons step 10) the vessel is the one another member of the chain keeps
        /// (<see cref="FindTrackingStationLoopChainOwner"/>): kept Hidden outside its window, or a
        /// member still in its window, which a later member takes over and an earlier one waits
        /// for. The vessel object, its pid, the Tracking Station row selection, the map focus and
        /// the target survive; its name and type are re-read once. Returns
        /// <see cref="ChainRepointDecision.Repoint"/> when the vessel moved and
        /// <see cref="ChainRepointDecision.Wait"/> when the new member waits; the create loop builds
        /// nothing for <paramref name="newIndex"/> on either.
        /// </summary>
        internal static ChainRepointDecision TryRepointTrackingStationChainGhost(
            int newIndex, Recording rec, TrackingStationGhostSource source, OrbitSegment segment,
            TrajectoryPoint point, double effUT, double currentUT,
            GhostPlaybackLogic.LoopUnitSet loopUnits, List<(int idx, string reason)> deferred)
        {
            if (rec == null || string.IsNullOrEmpty(rec.ChainId) || rec.ChainBranch != 0)
                return ChainRepointDecision.Create;
            var committed = PlaybackRows.All;
            if (committed == null)
                return ChainRepointDecision.Create;
            int slot = -1;
            if (deferred != null)
            {
                for (int k = 0; k < deferred.Count; k++)
                {
                    int candidate = deferred[k].idx;
                    if (candidate == newIndex || candidate < 0 || candidate >= committed.Count)
                        continue;
                    Recording earlier = committed[candidate];
                    if (earlier != null && earlier.ChainIndex < rec.ChainIndex
                        && string.Equals(earlier.ChainId, rec.ChainId, System.StringComparison.Ordinal))
                    {
                        slot = k;
                        break;
                    }
                }
            }
            int oldIndex = slot >= 0 ? deferred[slot].idx : -1;
            if (oldIndex < 0 && IsLoopReplayIndex(newIndex, rec, loopUnits))
                oldIndex = FindTrackingStationLoopChainOwner(newIndex, rec, committed, currentUT, loopUnits);
            Vessel vessel = null;
            bool oldHasVessel = oldIndex >= 0
                && vesselsByRecordingIndex.TryGetValue(oldIndex, out vessel) && vessel != null;
            Recording ownerRec = oldHasVessel ? committed[oldIndex] : null;
            ResolveChainRepointLoopInputs(
                newIndex, rec, oldIndex, ownerRec, currentUT, loopUnits,
                out bool loopReplay, out bool ownerInLoopWindow, out bool newIsLater);
            ChainRepointDecision decision = DecideChainRepoint(
                oldIndex >= 0, false, oldHasVessel, vesselsByRecordingIndex.ContainsKey(newIndex),
                IsMapCreateAcceptedSource(source), loopReplay, ownerInLoopWindow, newIsLater);
            if (decision == ChainRepointDecision.Wait)
            {
                if (ParsekLog.IsVerboseEnabled)
                    ParsekLog.VerboseRateLimitedComposed("Policy", ChainRepointWaitRateKey,
                        (newIndex, oldIndex, rec.ChainId), ChainRepointWaitFormatter, 5.0);
                return decision;
            }
            if (decision != ChainRepointDecision.Repoint)
                return decision;

            string fromReason;
            if (slot >= 0)
            {
                fromReason = deferred[slot].reason;
                deferred.RemoveAt(slot);
            }
            else
            {
                fromReason = ownerInLoopWindow ? "loop-in-window" : "loop-out-of-window";
            }
            uint pid = vessel.persistentId;
            string fromId = committed[oldIndex]?.RecordingId;
            vesselsByRecordingIndex.Remove(oldIndex);
            trackingStationPlacedTrajectories.Remove(oldIndex);
            trackingStationStateVectorOrbitTrajectories.Remove(oldIndex);
            trackingStationStateVectorCachedIndices.Remove(oldIndex);
            lastKnownByRecordingIndex.Remove(oldIndex);
            placedFinalPoseHoldPids.Remove(pid);
            TrackRecordingGhostVessel(newIndex, rec, vessel);

            string mode;
            switch (DecidePlacedModeOutcome(source))
            {
                case PlacedModeOutcome.KeptPlaced:
                    trackingStationPlacedTrajectories[newIndex] = rec;
                    MarkGhostVesselPlaced(newIndex, "chain-repoint", effUT);
                    mode = "placed";
                    break;
                case PlacedModeOutcome.ToConic:
                    if (source == TrackingStationGhostSource.TerminalOrbit)
                    {
                        if (!TryApplyTerminalOrbitInPlace(newIndex, rec, effUT))
                        {
                            // No seed for the terminal orbit: the vessel goes and the create
                            // loop builds the new member's own.
                            RemoveGhostVesselForRecording(newIndex, "chain-repoint-seed-failed");
                            return ChainRepointDecision.RemoveAndCreate;
                        }
                    }
                    else
                    {
                        DriveGhostOrbitForLoopSample(
                            newIndex, rec, segment, SegmentDriveSource(source), currentUT, effUT, loopUnits,
                            effectiveOrbitSegments: source == TrackingStationGhostSource.Segment
                                ? ResolveEffectiveMapOrbitSegments(newIndex, rec, currentUT, loopUnits)
                                : null);
                    }
                    ClearGhostVesselPlaced(newIndex, source, effUT);
                    mode = "conic";
                    break;
                default:
                    IPlaybackTrajectory drawn = DrawnStateVectorPath(
                        loopUnits, newIndex, rec, source, currentUT, effUT, ref point);
                    if (UpdateGhostOrbitFromStateVectors(
                            newIndex, drawn, point, effUT,
                            allowOrbitalCheckpointStateVector:
                                source == TrackingStationGhostSource.StateVectorSoiGap,
                            stateVectorUpdateReason: "chain-repoint",
                            loopEpochShiftSeconds: currentUT - effUT))
                    {
                        // An active Re-Fly holds the new member: the vessel goes, the member waits.
                        RemoveGhostVesselForRecording(newIndex, TrackingStationGhostSkipActiveReFlyRelativeUpdate);
                        mode = "refly-held";
                        break;
                    }
                    trackingStationStateVectorOrbitTrajectories[newIndex] = rec;
                    ClearGhostVesselPlaced(newIndex, source, effUT);
                    mode = "state-vector";
                    break;
            }

            lifecycleUpdatedThisTick++;
            RefreshGhostProtoNamesAndTypes("chain-repoint");
            ParsekLog.Info(Tag, string.Format(ic,
                "Chain map vessel re-pointed (tracking station): pid={0} #{1} {2} -> #{3} {4} chain={5} source={6} mode={7} from={8} effUT={9:F1} " +
                "loop={10} loopShift={11:F1}",
                pid, oldIndex, fromId ?? "(null)", newIndex, rec.RecordingId ?? "(null)", rec.ChainId,
                source, mode, fromReason ?? "(none)", effUT, loopReplay, currentUT - effUT));
            return ChainRepointDecision.Repoint;
        }

        /// <summary>
        /// Tracking Station, map icons step 10: the committed index of another member of
        /// <paramref name="rec"/>'s chain (branch 0) that holds a map vessel in a loop replay, or -1.
        /// A member outside its loop window (kept Hidden) is preferred over one still in it. Walks
        /// the live map vessels only (a handful), without allocating.
        /// </summary>
        internal static int FindTrackingStationLoopChainOwner(
            int newIndex, Recording rec, IReadOnlyList<Recording> committed, double currentUT,
            GhostPlaybackLogic.LoopUnitSet loopUnits)
        {
            if (rec == null || string.IsNullOrEmpty(rec.ChainId) || committed == null)
                return -1;
            int inWindowOwner = -1;
            foreach (var kv in vesselsByRecordingIndex)
            {
                int j = kv.Key;
                if (j == newIndex || kv.Value == null || j < 0 || j >= committed.Count)
                    continue;
                Recording other = committed[j];
                if (other == null || other.ChainBranch != 0
                    || !string.Equals(other.ChainId, rec.ChainId, System.StringComparison.Ordinal))
                    continue;
                GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                    j, other.StartUT, other.EndUT, currentUT, loopUnits, out bool hidden);
                if (hidden)
                    return j;
                if (inWindowOwner < 0)
                    inWindowOwner = j;
            }
            return inWindowOwner;
        }

        /// <summary>
        /// Puts a live map vessel on its recording's terminal orbit in place (map icons step 9), the
        /// orbit and the no-bounds state the terminal-orbit create path builds
        /// (<see cref="TryResolveGhostProtoOrbitSeed(IPlaybackTrajectory, out double, out double, out double, out double, out double, out double, out double, out string)"/>,
        /// no stored arc bounds, so the line branch is the terminal one). False when no seed
        /// resolves or the vessel is missing; the caller then rebuilds it.
        /// </summary>
        internal static bool TryApplyTerminalOrbitInPlace(int idx, IPlaybackTrajectory traj, double ut)
        {
            if (traj == null || !vesselsByRecordingIndex.TryGetValue(idx, out Vessel vessel) || vessel == null)
                return false;
            if (!TryResolveGhostProtoOrbitSeed(
                    traj, out double inc, out double ecc, out double sma, out double lan,
                    out double argPe, out double mEp, out double epoch, out string bodyName)
                || FindBodyByName(bodyName) == null)
                return false;
            var seed = new OrbitSegment
            {
                startUT = ut,
                endUT = ut,
                inclination = inc,
                eccentricity = ecc,
                semiMajorAxis = sma,
                longitudeOfAscendingNode = lan,
                argumentOfPeriapsis = argPe,
                meanAnomalyAtEpoch = mEp,
                epoch = epoch,
                bodyName = bodyName,
            };
            ApplyOrbitToVessel(vessel, seed, string.Format(ic, "recording #{0} (terminal orbit in place)", idx));
            uint pid = vessel.persistentId;
            ghostOrbitBounds.Remove(pid);
            ghostBodyFrameOrbitBounds.Remove(pid);
            ghostOrbitLoopShiftedPids.Remove(pid);
            lifecycleUpdatedThisTick++;
            ParsekLog.Info(Tag, string.Format(ic,
                "Map ghost mode switch: idx={0} pid={1} -> terminal orbit in place body={2} sma={3:F0} ut={4:F1}",
                idx, pid, bodyName, sma, ut));
            return true;
        }
    }
}
