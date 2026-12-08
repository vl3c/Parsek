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
                allowPlacedSource: true);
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
                    // (its create path); hand it to the create loop of this same tick.
                    if (source == TrackingStationGhostSource.TerminalOrbit)
                        return PlacedToTerminalOrbitReason;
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
    }
}
