using System.Collections.Generic;

namespace Parsek
{
    // The map half of a direct hop's coast lead (GhostPlaybackLogic.CoastLead.cs). A map vessel's
    // icon runs by itself at live time less its stored epoch shift, so a shift that leaves the
    // lead out would stand still while the clock is held: with the lead in it the shift is one
    // value from before the hold to its end, and one hold (whole laps) longer after it.
    internal static partial class GhostMapPresence
    {
        /// <summary>
        /// The epoch shift a map vessel of <paramref name="source"/> is seeded with for a sample at
        /// <paramref name="effUT"/> while the live clock reads <paramref name="currentUT"/>: the
        /// replay offset, less the member's coast lead when the vessel runs on a recorded orbit
        /// segment, or its lead on the circling orbit. A state vector, a placed point and a terminal orbit are the pose of one sample
        /// and take the plain offset. The one place an orbit's epoch shift is computed for a
        /// Mission loop member. Pure.
        /// </summary>
        internal static double ResolveMapLoopEpochShift(
            int index, IPlaybackTrajectory traj, TrackingStationGhostSource source,
            double currentUT, double effUT, GhostPlaybackLogic.LoopUnitSet loopUnits)
        {
            double offset = currentUT - effUT;
            if (!IsLoopSampleSegmentSource(source))
                return offset;
            return offset - GhostPlaybackLogic.ComputeUnitMemberCoastLeadSeconds(
                index, currentUT, effUT, loopUnits, traj)
                - CirclingMapLeadSeconds(index, traj, currentUT, effUT, loopUnits);
        }

        /// <summary>True for the two sources that put a vessel on a recorded orbit segment. Pure.</summary>
        internal static bool IsLoopSampleSegmentSource(TrackingStationGhostSource source)
            => source == TrackingStationGhostSource.Segment
                || source == TrackingStationGhostSource.EndpointTail;

        /// <summary>The source a mode switch onto a conic drives with: an endpoint tail stays one,
        /// every other conic is a segment. Pure.</summary>
        internal static TrackingStationGhostSource SegmentDriveSource(TrackingStationGhostSource source)
            => source == TrackingStationGhostSource.EndpointTail
                ? TrackingStationGhostSource.EndpointTail
                : TrackingStationGhostSource.Segment;

        /// <summary>
        /// Drives an existing map vessel onto the recorded segment that covers a loop sample
        /// (<see cref="UpdateGhostOrbitForRecording"/> with
        /// <see cref="ResolveMapLoopEpochShift"/>), and keeps its line and icon up through a
        /// direct hop's hold (<see cref="WidenCoastHoldBounds"/>). Every Mission loop refresh of a
        /// segment goes through here.
        /// </summary>
        internal static void DriveGhostOrbitForLoopSample(
            int index, IPlaybackTrajectory traj, OrbitSegment segment, TrackingStationGhostSource source,
            double currentUT, double effUT, GhostPlaybackLogic.LoopUnitSet loopUnits,
            List<OrbitSegment> effectiveOrbitSegments = null)
        {
            UpdateGhostOrbitForRecording(
                index, segment, source,
                loopEpochShiftSeconds: ResolveMapLoopEpochShift(
                    index, traj, source, currentUT, effUT, loopUnits),
                effectiveOrbitSegments: effectiveOrbitSegments);
            if (WidenCoastHoldBounds(index, segment, currentUT, effUT, loopUnits))
                LogMapCoastExtraLap(index, traj, segment, currentUT, effUT, loopUnits);
        }

        /// <summary>
        /// The world position of a recording's map icon at <paramref name="liveUT"/>
        /// (<see cref="MapIconReadUT"/> on its orbit). <paramref name="recordedEpoch"/> is the
        /// epoch of the recorded segment it runs on. False when the recording has no map vessel.
        /// </summary>
        internal static bool TryGetMapIconWorldPos(
            string recordingId, double recordedEpoch, double liveUT, out Vector3d worldPos)
        {
            worldPos = default(Vector3d);
            foreach (Vessel vessel in vesselsByRecordingIndex.Values)
            {
                if (vessel == null || vessel.orbit == null || vessel.orbit.referenceBody == null
                    || !vesselPidToRecordingId.TryGetValue(vessel.persistentId, out string id)
                    || !string.Equals(id, recordingId, System.StringComparison.Ordinal))
                    continue;
                worldPos = vessel.orbit.getPositionAtUT(MapIconReadUT(
                    vessel.orbit.epoch, recordedEpoch,
                    GetGhostOrbitEpochShift(vessel.persistentId), liveUT));
                return true;
            }
            return false;
        }

        /// <summary>
        /// The UT a map vessel's orbit gives its icon at. A refresh stores the recorded epoch (the
        /// icon is then read at live time less the epoch shift), the per-tick drive stores the
        /// epoch with the shift in it (read at live time); the orbit's own epoch tells which one
        /// it holds at this moment. Pure.
        /// </summary>
        internal static double MapIconReadUT(
            double orbitEpoch, double recordedEpoch, double epochShift, double liveUT)
        {
            double moved = orbitEpoch - recordedEpoch;
            return System.Math.Abs(moved - epochShift) < System.Math.Abs(moved) ? liveUT : liveUT - epochShift;
        }

        // The map's own form of the flight ghost's extra-lap line (the Tracking Station has no
        // flight ghost): the icon against the recorded orbit at loop time plus lead.
        private static void LogMapCoastExtraLap(
            int index, IPlaybackTrajectory traj, OrbitSegment segment,
            double currentUT, double effUT, GhostPlaybackLogic.LoopUnitSet loopUnits)
        {
            double leadSeconds = GhostPlaybackLogic.ComputeUnitMemberCoastLeadSeconds(
                index, currentUT, effUT, loopUnits, traj);
            CelestialBody body = leadSeconds != 0.0 && ParsekLog.WritesVerbose
                ? FindBodyByName(segment.bodyName) : null;
            if (body == null)
                return;
            ParsekLog.VerboseRateLimited(Tag, "map-coast-extra-lap|" + traj.RecordingId, () =>
            {
                var recorded = new Orbit(
                    segment.inclination, segment.eccentricity, segment.semiMajorAxis,
                    segment.longitudeOfAscendingNode, segment.argumentOfPeriapsis,
                    segment.meanAnomalyAtEpoch, segment.epoch, body);
                Vector3d place = recorded.getPositionAtUT(effUT + leadSeconds);
                return "map " + GhostPlaybackLogic.FormatCoastExtraLap(
                    traj.RecordingId, effUT, leadSeconds, recorded.period, body.GetAltitude(place),
                    TryGetMapIconWorldPos(
                        traj.RecordingId, segment.epoch, currentUT, out Vector3d iconPos)
                        ? (iconPos - place).magnitude : double.NaN);
            }, 5.0);
        }

        /// <summary>
        /// Puts the whole hold into the stored bounds of the coast a direct hop holds in
        /// (<see cref="GhostPlaybackLogic.TryWidenCoastHoldBounds"/>). The segment's own window is
        /// shorter than the time the ship flies it, so without this the line and the icon would
        /// leave the map part way through the extra laps. Returns true when it changed the bounds.
        /// </summary>
        internal static bool WidenCoastHoldBounds(
            int index, OrbitSegment segment, double currentUT, double effUT,
            GhostPlaybackLogic.LoopUnitSet loopUnits)
        {
            if (!vesselsByRecordingIndex.TryGetValue(index, out Vessel vessel) || vessel == null
                || !ghostOrbitBounds.TryGetValue(vessel.persistentId, out var bounds))
                return false;
            double startUT = bounds.startUT;
            double endUT = bounds.endUT;
            uint pid = vessel.persistentId;
            vesselPidToRecordingId.TryGetValue(pid, out string recordingId);
            if (!GhostPlaybackLogic.TryWidenCoastHoldBounds(
                    index, segment, currentUT, effUT, loopUnits, ref startUT, ref endUT, recordingId))
                return false;
            ghostOrbitBounds[pid] = (startUT, endUT);
            if (ghostBodyFrameOrbitBounds.TryGetValue(pid, out var frame))
                ghostBodyFrameOrbitBounds[pid] =
                    (System.Math.Min(frame.startUT, startUT), System.Math.Max(frame.endUT, endUT));
            ParsekLog.VerboseOnChange(Tag,
                "coast-hold-bounds|" + pid.ToString(ic),
                MillisecondsForStateKey(startUT).ToString(ic) + "-" + MillisecondsForStateKey(endUT).ToString(ic),
                string.Format(ic,
                    "Map orbit kept through a direct hop's extra laps: pid={0} rec=#{1} body={2} " +
                    "segmentUT={3:F2}-{4:F2} liveWindowUT={5:F2}-{6:F2}",
                    pid, index, segment.bodyName ?? "(null)", segment.startUT, segment.endUT, startUT, endUT));
            return true;
        }
    }
}
