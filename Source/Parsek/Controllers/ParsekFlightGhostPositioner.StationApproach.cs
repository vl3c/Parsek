using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    // Looped station dock step 5: the flight placement of a station-locked loop's docking ship
    // against the LIVE station (LoopStationAnchor). The hand-over draws the section's body-fixed
    // sample (derotated by the frame's shift), then blends it toward the live-anchored pose (the
    // live station pose applied to the recorded anchor-local offset, the recorder's frame); the
    // final stretch is the live-anchored pose itself.
    //
    // The station pose (decompile of KSP 1.12.5, risk R2): an unloaded or packed vessel is moved
    // by OrbitDriver.updateFromParameters, which sets ONLY its position
    // (referenceBody.position + orbit.pos - rotation * localCoM) and never its rotation; the
    // rotation is written only by ProtoVessel.Load (once, at creation) and by the landed / terrain
    // paths. So a packed orbiting station keeps the attitude it had when it was last loaded (or
    // the saved one), and nothing snaps it when it loads: transform.rotation is read as is. Its
    // position is read in doubles from the orbit the same way stock computes it, once per call,
    // so a station far from the floating origin is not read through a coarse float transform.
    internal sealed partial class ParsekFlightGhostPositioner : IStationApproachPositioner, ILoopStationLiveLookup
    {
        bool IStationApproachPositioner.TryPositionStationApproach(
            int index, IPlaybackTrajectory traj, GhostPlaybackState state,
            in LoopStationApproachFrame frame, int sectionIndex, TrackSection section,
            out StationApproachMeasure measure)
        {
            measure = NewStationApproachMeasure();
            if (state == null || traj == null || section.frames == null)
                return false;
            // The per-section decision: only a foreign-anchored section whose station resolves
            // live as the recorded launch is drawn against it; any other answer leaves the
            // section's body-fixed frames (NotForeignAnchored: the ordinary chain draws it).
            LoopStationAnchorDecision decision = LoopStationAnchor.Decide(
                section, traj.LoopAnchorVesselId, frame.StationGuid, this);
            if (decision != LoopStationAnchorDecision.LiveAnchored)
            {
                ParsekLog.VerboseRateLimited(LoopStationAnchor.Tag,
                    "section-decision-" + index.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    "section decision: member=#" + index.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + " section=" + sectionIndex.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + " anchor pid=" + section.anchorVesselId.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + " decision=" + decision.ToString() + " (body-fixed frames)",
                    5.0);
                if (decision == LoopStationAnchorDecision.NotForeignAnchored)
                    return false;
            }
            var target = new RelativeSectionPlaybackTarget(traj.RecordingId, sectionIndex, section);
            bool drawn;
            activeBodyFixedShiftSeconds = state.bodyFixedShiftSeconds;
            try
            {
                drawn = ((IGhostPositioner)this).TryPositionFromBodyFixedPrimary(
                    index, traj, state, frame.PositionUT, target, out _, out _);
            }
            finally
            {
                activeBodyFixedShiftSeconds = 0.0;
            }
            if (!drawn)
                return false;
            if (decision == LoopStationAnchorDecision.LiveAnchored)
                ApplyStationApproachBlend(index, traj, state, frame, section, ref measure);
            else
                measure.StationLive = false;
            return true;
        }

        bool IStationApproachPositioner.TryMeasureStation(
            uint stationPid, string stationGuid, GhostPlaybackState state, out StationApproachMeasure measure)
        {
            measure = NewStationApproachMeasure();
            if (state == null)
                return false;
            return MeasureStationCore(stationPid, stationGuid, state, ref measure);
        }

        bool IStationApproachPositioner.IsStationLive(uint stationPid, string stationGuid)
            => LoopStationAnchor.DecideIdentity(stationPid, stationGuid, this)
                == LoopStationAnchorDecision.LiveAnchored;

        bool ILoopStationLiveLookup.TryFindLiveVesselGuid(uint pid, out string liveGuid)
            => TryFindLiveVesselGuidCore(pid, out liveGuid);

        private static StationApproachMeasure NewStationApproachMeasure()
            => new StationApproachMeasure
            {
                DistanceMeters = double.NaN,
                RecordedOffsetMeters = double.NaN,
                HandOverGapMeters = double.NaN,
            };

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TryFindLiveVesselGuidCore(uint pid, out string liveGuid)
        {
            liveGuid = null;
            Vessel v = FlightRecorder.FindVesselByPid(pid);
            if (v == null)
                return false;
            liveGuid = v.id.ToString();
            return true;
        }

        /// <summary>
        /// The live station's world pose when its identity resolves (pid plus the recorded guid,
        /// <see cref="LoopStationAnchor.LiveIdentityMatches"/>): position in doubles from its orbit
        /// while packed, its transform while loaded; rotation from its transform (see the R2 note
        /// above). Also read by the LateUpdate reapply of a station approach entry.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal bool TryResolveStationApproachPose(
            uint stationPid, string stationGuid, out Vector3d position, out Quaternion rotation)
        {
            position = Vector3d.zero;
            rotation = Quaternion.identity;
            if (stationPid == 0u)
                return false;
            Vessel v = FlightRecorder.FindVesselByPid(stationPid);
            if (v == null || !LoopStationAnchor.LiveIdentityMatches(stationGuid, v.id.ToString()))
                return false;
            Transform t = v.transform;
            if (t == null)
                return false;
            rotation = t.rotation;
            Orbit orbit = v.orbit;
            if (v.packed && orbit != null && orbit.referenceBody != null)
            {
                double ut = Planetarium.GetUniversalTime();
                Vector3d relative = orbit.getRelativePositionAtUT(ut).xzy;
                Vector3d comOffset = (QuaternionD)rotation * (Vector3d)v.localCoM;
                position = orbit.referenceBody.position + relative - comOffset;
            }
            else
            {
                position = t.position;
            }
            return ParsekFlight.IsFiniteVector3d(position);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool MeasureStationCore(
            uint stationPid, string stationGuid, GhostPlaybackState state, ref StationApproachMeasure measure)
        {
            if (state.ghost == null)
                return false;
            if (!TryResolveStationApproachPose(stationPid, stationGuid, out Vector3d stationPos, out Quaternion stationRot))
                return false;
            Vector3d ghostPos = state.ghost.transform.position;
            measure.StationLive = true;
            measure.DistanceMeters = (ghostPos - stationPos).magnitude;
            measure.RelativeToStation = TrajectoryMath.ComputeRelativeLocalOffset(ghostPos, stationPos, stationRot);
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void ApplyStationApproachBlend(
            int index, IPlaybackTrajectory traj, GhostPlaybackState state,
            in LoopStationApproachFrame frame, TrackSection section, ref StationApproachMeasure measure)
        {
            GameObject ghost = state.ghost;
            if (ghost == null)
                return;
            Vector3d bodyFixedPos = ghost.transform.position;
            Quaternion bodyFixedRot = ghost.transform.rotation;

            bool haveOffset = LoopStationAnchor.TryInterpolateRelativeOffset(
                section.frames, frame.PositionUT, out Vector3d offset, out Quaternion relativeRot);
            if (haveOffset)
            {
                measure.HasRecordedOffset = true;
                measure.RecordedOffset = offset;
                measure.RecordedOffsetMeters = offset.magnitude;
            }

            if (!TryResolveStationApproachPose(
                    frame.StationPid, frame.StationGuid, out Vector3d stationPos, out Quaternion stationRot))
            {
                // The station is gone: the body-fixed sample stays drawn and the engine marks the
                // cycle lost (body-fixed frames for the rest of it).
                measure.StationLive = false;
                return;
            }
            measure.StationLive = true;

            Vector3d drawnPos = bodyFixedPos;
            if (haveOffset)
            {
                LoopStationAnchor.ResolveLiveAnchoredPose(
                    stationPos, stationRot, offset, relativeRot, out Vector3d livePos, out Quaternion liveRot);
                measure.HandOverGapMeters = (livePos - bodyFixedPos).magnitude;
                if (frame.Weight > 0.0)
                {
                    drawnPos = LoopStationAnchor.BlendPosition(bodyFixedPos, livePos, frame.Weight);
                    Quaternion drawnRot = LoopStationAnchor.BlendRotation(bodyFixedRot, liveRot, frame.Weight);
                    Vector3d localOffset = TrajectoryMath.ComputeRelativeLocalOffset(drawnPos, stationPos, stationRot);
                    Quaternion localRot = TrajectoryMath.ComputeRelativeLocalRotation(drawnRot, stationRot);
                    string bodyName = state.lastInterpolatedBodyName;
                    CelestialBody body = FindBodyByNameOrNull(FlightGlobals.Bodies, bodyName);
                    var entry = new ParsekFlight.GhostPosEntry
                    {
                        ghost = ghost,
                        mode = ParsekFlight.GhostPosMode.Relative,
                        recordingId = traj.RecordingId,
                        recordingIndex = index,
                        hasRecordingIndex = true,
                        anchorVesselId = frame.StationPid,
                        relDx = localOffset.x,
                        relDy = localOffset.y,
                        relDz = localOffset.z,
                        relativeRot = localRot,
                        relativeBodyName = bodyName,
                        bodyBefore = body,
                        pointUT = frame.PositionUT,
                        relativeStationApproach = true,
                        relativeStationApproachGuid = frame.StationGuid,
                    };
                    host.AddOrReplaceGhostPosEntry(entry);
                    ghost.transform.position = drawnPos;
                    ghost.transform.rotation = ResolveFinalAttitude(entry, drawnPos, drawnRot);
                }
            }
            measure.DistanceMeters = (drawnPos - stationPos).magnitude;
            measure.RelativeToStation = TrajectoryMath.ComputeRelativeLocalOffset(drawnPos, stationPos, stationRot);
        }
    }
}
