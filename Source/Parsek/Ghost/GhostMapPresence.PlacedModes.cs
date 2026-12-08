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
            out OrbitSegment segment, out TrajectoryPoint point, out string skipReason)
        {
            bool isLoopMemberInWindow = loopEpochShiftSeconds != 0.0;
            return ResolvePendingMapCreateSource(
                idx, pending, traj, effUT, committed,
                acceptTerminalOrbitForLoopSynthesis: isLoopMemberInWindow
                    && IsTerminalOrbitSynthesisSafeForLoopMember(traj),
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
            string fromReason, bool allowSoiGapStateVectorFallback, string expectedSoiGapBody)
        {
            if (traj == null || !IsWithinLifeChurnRemovalReason(fromReason))
                return false;
            if (!vesselsByRecordingIndex.TryGetValue(idx, out Vessel vessel) || vessel == null)
                return false;
            var pending = new PendingMapVessel(traj, allowSoiGapStateVectorFallback, expectedSoiGapBody);
            TrackingStationGhostSource source = ResolveFlightPlacedSource(
                idx, pending, traj, effUT, RecordingStore.CommittedRecordings, loopEpochShiftSeconds,
                out _, out _, out string skipReason);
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
            var committed = RecordingStore.CommittedRecordings;
            var keys = new List<int>(flightPlacedMapVessels.Keys);
            int kept = 0, toConic = 0, toStateVector = 0, removed = 0, dropped = 0;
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
                    RemoveGhostVesselForRecording(idx,
                        "mission-loop-out-of-window"
                        + GhostPlaybackLogic.DescribeLoopMemberRoleForTeardown(idx, loopUnits));
                    flightPendingMapVessels[idx] = new PendingMapVessel(traj, false, null);
                    removed++;
                    continue;
                }

                TrackingStationGhostSource source = ResolveFlightPlacedSource(
                    idx, pending, traj, effUT, committed, loopEpochShiftSeconds,
                    out OrbitSegment segment, out TrajectoryPoint point, out string skipReason);
                if (source == TrackingStationGhostSource.Segment
                    && !TryResolveReaimedCoveringSegment(
                        idx, traj.RecordingId, traj.OrbitSegments, currentUT, effUT, loopUnits,
                        segment, out segment))
                {
                    kept++;
                    continue;
                }

                switch (ApplyFlightPlacedModeOutcome(
                    idx, pending, traj, source, segment, point, effUT, loopEpochShiftSeconds, skipReason))
                {
                    case PlacedModeOutcome.KeptPlaced: kept++; break;
                    case PlacedModeOutcome.ToConic: toConic++; break;
                    case PlacedModeOutcome.ToStateVector: toStateVector++; break;
                    default: removed++; break;
                }
            }

            ParsekLog.VerboseRateLimited("Policy", "flight-placed-mode-pass",
                string.Format(CultureInfo.InvariantCulture,
                    "Flight placed-mode pass: placed={0} kept={1} toConic={2} toStateVector={3} removed={4} dropped={5} ut={6:F1}",
                    keys.Count, kept, toConic, toStateVector, removed, dropped, currentUT),
                5.0);
        }

        // Flight: apply one re-resolve of a Placed vessel. Bookkeeping per outcome mirrors the
        // create pass's (the conic key for Pass 2, the state-vector list for Pass 3).
        private static PlacedModeOutcome ApplyFlightPlacedModeOutcome(
            int idx, PendingMapVessel pending, IPlaybackTrajectory traj,
            TrackingStationGhostSource source, OrbitSegment segment, TrajectoryPoint point,
            double effUT, double loopEpochShiftSeconds, string skipReason)
        {
            PlacedModeOutcome outcome = DecidePlacedModeOutcome(source);
            if (outcome != PlacedModeOutcome.Remove)
                ReleasePlacedFinalPoseHold(idx, "life-resumed");
            switch (outcome)
            {
                case PlacedModeOutcome.KeptPlaced:
                    return outcome;

                case PlacedModeOutcome.ToConic:
                    UpdateGhostOrbitForRecording(
                        idx, segment,
                        source == TrackingStationGhostSource.EndpointTail
                            ? TrackingStationGhostSource.EndpointTail
                            : TrackingStationGhostSource.Segment,
                        loopEpochShiftSeconds: loopEpochShiftSeconds);
                    if (TryGetMapOrbitKey(source, segment, out var orbitKey))
                        flightLastMapOrbitByIndex[idx] = orbitKey;
                    flightSoiGapStateVectorExpectedBodies.Remove(idx);
                    flightPlacedMapVessels.Remove(idx);
                    ClearGhostVesselPlaced(idx, source, effUT);
                    return outcome;

                case PlacedModeOutcome.ToStateVector:
                    bool soiGap = source == TrackingStationGhostSource.StateVectorSoiGap;
                    if (UpdateGhostOrbitFromStateVectors(
                            idx, traj, point, effUT,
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

        /// <summary>What happens to a chain's map vessel when a later member of the chain is to
        /// get one (map icons step 9).</summary>
        internal enum ChainRepointDecision
        {
            /// <summary>No earlier member owns a vessel: the new member gets its own.</summary>
            Create = 0,

            /// <summary>The earlier member's vessel moves to the new member in place: the same
            /// vessel, pid, target and focus, with the new member's name, type and mode.</summary>
            Repoint = 1,

            /// <summary>The earlier member's vessel is removed and the new member gets its own (a
            /// loop replay, whose members rebuild at every window, or a create the new member's
            /// source does not accept).</summary>
            RemoveAndCreate = 2,

            /// <summary>The new member already has its vessel: nothing moves.</summary>
            None = 3,
        }

        /// <summary>
        /// PURE: the chain handoff of one map vessel (map icons step 9, audit A F11). A flight
        /// stored in pieces is one vessel to the player, so where the earlier member owns a live
        /// map vessel and the later member's source is one a create would accept, the vessel is
        /// re-pointed (no remove and re-create, so the icon, target and camera focus survive). A
        /// loop replay keeps the remove and re-create.
        /// </summary>
        internal static ChainRepointDecision DecideChainRepoint(
            bool hasPreviousOwner, bool previousOwnerIsNewIndex, bool previousOwnerHasVessel,
            bool newIndexHasVessel, bool loopReplay, bool sourceAccepted)
        {
            if (newIndexHasVessel)
                return ChainRepointDecision.None;
            if (!hasPreviousOwner || previousOwnerIsNewIndex || !previousOwnerHasVessel)
                return ChainRepointDecision.Create;
            if (loopReplay || !sourceAccepted)
                return ChainRepointDecision.RemoveAndCreate;
            return ChainRepointDecision.Repoint;
        }

        /// <summary>
        /// Flight: hand the chain's live map vessel from its earlier member to
        /// <paramref name="newIndex"/> in place, in the mode the new member's
        /// <paramref name="source"/> asks for (map icons step 9; replaces the remove and re-create of
        /// <c>chain-segment-replaced</c>). The vessel's ids and index keys move to the new member,
        /// its orbit or Placed mode is switched the way the Placed mode pass switches it, and the
        /// ghost protos' names and types are re-read once, since the recording behind the vessel
        /// changed. True when the vessel moved (the caller creates nothing).
        /// </summary>
        internal static bool TryRepointChainMapVessel(
            int newIndex, PendingMapVessel pending, IPlaybackTrajectory traj,
            TrackingStationGhostSource source, OrbitSegment segment, TrajectoryPoint point,
            double effUT, double loopEpochShiftSeconds)
        {
            var committed = RecordingStore.CommittedRecordings;
            if (traj == null || committed == null || newIndex < 0 || newIndex >= committed.Count)
                return false;
            string chainId = committed[newIndex]?.ChainId;
            if (string.IsNullOrEmpty(chainId))
                return false;
            bool hasOwner = flightChainMapOwner.TryGetValue(chainId, out int oldIndex);
            Vessel vessel = null;
            bool oldHasVessel = hasOwner && oldIndex != newIndex
                && vesselsByRecordingIndex.TryGetValue(oldIndex, out vessel) && vessel != null;
            ChainRepointDecision decision = DecideChainRepoint(
                hasOwner, hasOwner && oldIndex == newIndex, oldHasVessel,
                vesselsByRecordingIndex.ContainsKey(newIndex), loopEpochShiftSeconds != 0.0,
                IsMapCreateAcceptedSource(source));
            if (decision != ChainRepointDecision.Repoint)
                return false;

            uint pid = vessel.persistentId;
            string fromId = committed[oldIndex]?.RecordingId;
            vesselsByRecordingIndex.Remove(oldIndex);
            flightPlacedMapVessels.Remove(oldIndex);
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
                    UpdateGhostOrbitForRecording(
                        newIndex, segment,
                        source == TrackingStationGhostSource.EndpointTail
                            ? TrackingStationGhostSource.EndpointTail
                            : TrackingStationGhostSource.Segment,
                        loopEpochShiftSeconds: loopEpochShiftSeconds);
                    if (TryGetMapOrbitKey(source, segment, out var orbitKey))
                        flightLastMapOrbitByIndex[newIndex] = orbitKey;
                    ClearGhostVesselPlaced(newIndex, source, effUT);
                    mode = "conic";
                    break;
                default:
                    bool soiGap = source == TrackingStationGhostSource.StateVectorSoiGap;
                    if (UpdateGhostOrbitFromStateVectors(
                            newIndex, traj, point, effUT,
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
                "Chain map vessel re-pointed: pid={0} #{1} {2} -> #{3} {4} chain={5} source={6} mode={7} effUT={8:F1}",
                pid, oldIndex, fromId ?? "(null)", newIndex, traj.RecordingId ?? "(null)", chainId,
                source, mode, effUT));
            return true;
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
                && suppressed != null && suppressed.Contains(rec.RecordingId);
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
        /// <paramref name="fromReason"/> to Placed, when the resolver keeps the ghost Placed.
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
                out _, out _, out string skipReason);
            if (source != TrackingStationGhostSource.Placed)
            {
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
                    UpdateGhostOrbitForRecording(
                        idx, segment,
                        source == TrackingStationGhostSource.EndpointTail
                            ? TrackingStationGhostSource.EndpointTail
                            : TrackingStationGhostSource.Segment,
                        loopEpochShiftSeconds: tsLoopEpochShift,
                        effectiveOrbitSegments: source == TrackingStationGhostSource.Segment
                            ? ResolveEffectiveMapOrbitSegments(idx, rec, currentUT, loopUnits)
                            : null);
                    trackingStationPlacedTrajectories.Remove(idx);
                    ClearGhostVesselPlaced(idx, source, effUT);
                    return null;

                case PlacedModeOutcome.ToStateVector:
                    if (UpdateGhostOrbitFromStateVectors(
                            idx, rec, point, effUT,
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
                double effUT = GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                    idx, rec.StartUT, rec.EndUT, currentUT, loopUnits, out bool renderHidden);
                bool loopReplay = renderHidden || effUT != currentUT || rec.LoopPlayback;
                if (!ShouldDeferTrackingStationChainRemoval(
                        rec, effUT, loopReplay, HasLaterUntrackedChainMember(rec, committed)))
                    continue;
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
        /// <paramref name="source"/> asks for, instead of removing it and building another. The
        /// vessel object, its pid, the Tracking Station row selection, the map focus and the
        /// target survive; its name and type are re-read once. True when the create loop builds
        /// nothing for <paramref name="newIndex"/>.
        /// </summary>
        internal static bool TryRepointTrackingStationChainGhost(
            int newIndex, Recording rec, TrackingStationGhostSource source, OrbitSegment segment,
            TrajectoryPoint point, double effUT, double currentUT,
            GhostPlaybackLogic.LoopUnitSet loopUnits, List<(int idx, string reason)> deferred)
        {
            if (deferred == null || deferred.Count == 0 || rec == null
                || string.IsNullOrEmpty(rec.ChainId) || rec.ChainBranch != 0)
                return false;
            var committed = RecordingStore.CommittedRecordings;
            if (committed == null)
                return false;
            int slot = -1;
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
            int oldIndex = slot >= 0 ? deferred[slot].idx : -1;
            Vessel vessel = null;
            bool oldHasVessel = slot >= 0
                && vesselsByRecordingIndex.TryGetValue(oldIndex, out vessel) && vessel != null;
            ChainRepointDecision decision = DecideChainRepoint(
                slot >= 0, false, oldHasVessel, vesselsByRecordingIndex.ContainsKey(newIndex),
                effUT != currentUT, IsMapCreateAcceptedSource(source));
            if (decision != ChainRepointDecision.Repoint)
                return false;

            string fromReason = deferred[slot].reason;
            deferred.RemoveAt(slot);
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
                            return false;
                        }
                    }
                    else
                    {
                        UpdateGhostOrbitForRecording(
                            newIndex, segment,
                            source == TrackingStationGhostSource.EndpointTail
                                ? TrackingStationGhostSource.EndpointTail
                                : TrackingStationGhostSource.Segment,
                            loopEpochShiftSeconds: 0.0,
                            effectiveOrbitSegments: source == TrackingStationGhostSource.Segment
                                ? ResolveEffectiveMapOrbitSegments(newIndex, rec, currentUT, loopUnits)
                                : null);
                    }
                    ClearGhostVesselPlaced(newIndex, source, effUT);
                    mode = "conic";
                    break;
                default:
                    if (UpdateGhostOrbitFromStateVectors(
                            newIndex, rec, point, effUT,
                            allowOrbitalCheckpointStateVector:
                                source == TrackingStationGhostSource.StateVectorSoiGap,
                            stateVectorUpdateReason: "chain-repoint",
                            loopEpochShiftSeconds: 0.0))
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
                "Chain map vessel re-pointed (tracking station): pid={0} #{1} {2} -> #{3} {4} chain={5} source={6} mode={7} from={8} effUT={9:F1}",
                pid, oldIndex, fromId ?? "(null)", newIndex, rec.RecordingId ?? "(null)", rec.ChainId,
                source, mode, fromReason ?? "(none)", effUT));
            return true;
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
                "Map ghost mode switch: idx={0} pid={1} placed -> terminal orbit in place body={2} sma={3:F0} ut={4:F1}",
                idx, pid, bodyName, sma, ut));
            return true;
        }
    }
}
