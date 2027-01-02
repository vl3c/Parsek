using System;
using System.Globalization;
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
    // The station is found through LiveStationIdentity (LiveStationVessels.Find): the recorded
    // guid on any pid, else a live guid linked to it (an undock returns the station under a
    // fresh pid and guid), else the recorded pid with a guid unknown on one side. The lookup
    // runs every carrier frame, so the identity is kept per (pid, guid): the recorded guid is
    // parsed once and each live guid's link verdict formatted once, never per frame.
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
            // The per-section decision (LoopStationAnchor.Decide): only a foreign-anchored section
            // whose station resolves live as the recorded launch is drawn against it; any other
            // answer leaves the section's body-fixed frames (NotForeignAnchored: the ordinary
            // chain draws it).
            LoopStationAnchorDecision decision = LoopStationAnchor.Decide(
                section, traj.LoopAnchorVesselId, StationIdentityFor(section.anchorVesselId, frame.StationGuid), this);
            if (decision != LoopStationAnchorDecision.LiveAnchored)
            {
                if (ParsekLog.IsVerboseEnabled)
                    ParsekLog.VerboseRateLimitedComposed(LoopStationAnchor.Tag, SectionDecisionLogKey(index),
                        new SectionDecisionLine
                        {
                            Index = index,
                            SectionIndex = sectionIndex,
                            AnchorPid = section.anchorVesselId,
                            Decision = decision,
                        },
                        SectionDecisionLine.Format, 5.0);
                if (decision == LoopStationAnchorDecision.NotForeignAnchored)
                    return false;
            }
            // The body-fixed sample reads across the approach run (a piece whose own shadow stops
            // short is carried by its neighbour); a final frame past the run's end (up to the dock)
            // samples the shadow at its last frame, and its weight-1 live pose replaces that sample
            // below. The body-fixed primary entry derotates the shadow by the frame shift stamped
            // on the state.
            int shadowIndex = sectionIndex;
            TrackSection shadowSection = section;
            double sampleUT;
            if (LoopStationAnchor.TryResolveRunBodyFixedSample(
                    traj.TrackSections, frame.SectionIndex, frame.RunLastSectionIndex, frame.PositionUT,
                    out int runShadowIndex, out double runSampleUT))
            {
                shadowIndex = runShadowIndex;
                shadowSection = traj.TrackSections[runShadowIndex];
                sampleUT = runSampleUT;
            }
            else
            {
                sampleUT = LoopStationAnchor.ResolveBodyFixedSampleUT(section, frame.PositionUT);
            }
            var target = new RelativeSectionPlaybackTarget(traj.RecordingId, shadowIndex, shadowSection);
            bool drawn = ((IGhostPositioner)this).TryPositionFromBodyFixedPrimary(
                index, traj, state, sampleUT, target, out _, out _);
            if (!drawn)
                return false;
            if (decision == LoopStationAnchorDecision.LiveAnchored)
                ApplyStationApproachBlend(index, traj, state, frame, section, ref measure);
            else
                measure.StationLive = false;
            return true;
        }

        bool IStationApproachPositioner.TryBlendReanchoredStationApproach(
            int index, IPlaybackTrajectory traj, GhostPlaybackState state,
            in LoopStationApproachFrame frame, out StationApproachMeasure measure)
        {
            measure = NewStationApproachMeasure();
            // A ship whose model is still being built (the first frames after a load) has no place to read yet.
            if (state == null || state.ghost == null || traj == null || !frame.IsReanchored)
                return false;
            // The run is recorded against another vessel, so the section decision does not apply:
            // the plan's station decides, through the same identity rule.
            LoopStationAnchorDecision decision = DecideStationIdentity(frame.StationPid, frame.StationGuid);
            if (decision != LoopStationAnchorDecision.LiveAnchored)
            {
                measure.StationLive = false;
                return true;
            }
            Vector3d offset;
            Quaternion relativeRot;
            bool haveOffset = frame.FramesAlongOrbit
                ? TryPlaceAlongStationOrbit(frame, state, out offset, out relativeRot)
                : LoopStationAnchor.TryInterpolateRelativeOffset(
                    frame.ReanchoredFrames, frame.BesideUT, out offset, out relativeRot);
            ApplyStationApproachBlendCore(index, traj, state, frame, haveOffset, offset, relativeRot, ref measure);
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
            => DecideStationIdentity(stationPid, stationGuid) == LoopStationAnchorDecision.LiveAnchored;

        private struct SectionDecisionLine
        {
            internal int Index;
            internal int SectionIndex;
            internal uint AnchorPid;
            internal LoopStationAnchorDecision Decision;

            internal static readonly Func<SectionDecisionLine, string> Format = s =>
                "section decision: member=#" + s.Index.ToString(CultureInfo.InvariantCulture)
                    + " section=" + s.SectionIndex.ToString(CultureInfo.InvariantCulture)
                    + " anchor pid=" + s.AnchorPid.ToString(CultureInfo.InvariantCulture)
                    + " decision=" + s.Decision.ToString() + " (body-fixed frames)";
        }

        private string SectionDecisionLogKey(int index)
        {
            if (!stationSectionDecisionLogKeys.TryGetValue(index, out string key))
            {
                key = ParsekLog.ComposeKey(LoopStationAnchor.Tag,
                    "section-decision-" + index.ToString(CultureInfo.InvariantCulture));
                stationSectionDecisionLogKeys[index] = key;
            }
            return key;
        }

        /// <summary>The recorded station identity, built once per distinct (pid, guid).</summary>
        private LiveStationIdentity StationIdentityFor(uint stationPid, string stationGuid)
            => stationIdentities.For(stationPid, stationGuid);

        /// <summary><see cref="LoopStationAnchor.DecideIdentity"/> against the live vessels.</summary>
        private LoopStationAnchorDecision DecideStationIdentity(uint stationPid, string stationGuid)
            => LoopStationAnchor.DecideIdentity(StationIdentityFor(stationPid, stationGuid), this);

        LiveStationMatch ILoopStationLiveLookup.ResolveLiveStation(
            LiveStationIdentity station, out bool pidHeldByOtherLaunch)
        {
            LiveStationVessels.Find(station, out LiveStationMatch match, out pidHeldByOtherLaunch);
            return match;
        }

        private static StationApproachMeasure NewStationApproachMeasure()
            => new StationApproachMeasure
            {
                DistanceMeters = double.NaN,
                RecordedOffsetMeters = double.NaN,
                HandOverGapMeters = double.NaN,
            };

        /// <summary>
        /// The live station's world pose when its identity resolves (<see cref="LiveStationIdentity"/>:
        /// the recorded guid, a guid linked to it, or the pid with an unknown guid): position in doubles from its orbit
        /// while packed, its transform while loaded; rotation from its transform (see the R2 note
        /// above). Of a station docked into a bigger ship, the pose of its own root part there. Also read by the LateUpdate reapply of a station approach entry.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal bool TryResolveStationApproachPose(
            uint stationPid, string stationGuid, out Vector3d position, out Quaternion rotation)
        {
            position = Vector3d.zero;
            rotation = Quaternion.identity;
            if (stationPid == 0u)
                return false;
            LiveStationIdentity station = StationIdentityFor(stationPid, stationGuid);
            Vessel v = LiveStationVessels.Find(station, out LiveStationMatch match, out _);
            if (v == null)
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
            // Docked into a bigger ship: the recorded offset is held against the station's own root part.
            if (match == LiveStationMatch.Part)
            {
                if (!LiveStationVessels.TryReadPartPose(v, station.DockedRootPartUId, out Vector3 at, out Quaternion turn))
                    return false;
                LiveStationVessels.MoveToPart(at, turn, ref position, ref rotation);
            }
            return ParsekFlight.IsFiniteVector3d(position);
        }

        // A place along the live station's orbit as an offset from its hull. The frames say nothing of the ship's
        // attitude, which stays as it is drawn.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool TryPlaceAlongStationOrbit(
            in LoopStationApproachFrame frame, GhostPlaybackState state, out Vector3d offset, out Quaternion relativeRot)
        {
            offset = Vector3d.zero;
            relativeRot = Quaternion.identity;
            Vessel v = LiveStationVessels.Find(StationIdentityFor(frame.StationPid, frame.StationGuid), out _, out _);
            Orbit orbit = v != null ? v.orbit : null;
            if (orbit == null || state.ghost == null
                || !TryResolveStationApproachPose(frame.StationPid, frame.StationGuid, out _, out Quaternion stationRot))
                return false;
            double now = Planetarium.GetUniversalTime();
            return LoopStationAnchor.TryResolveAlongOrbit(
                frame, orbit.getRelativePositionAtUT(now), orbit.getOrbitalVelocityAtUT(now),
                stationRot, state.ghost.transform.rotation, out offset, out relativeRot);
        }

        /// <summary>Where a held ship stands: the live station's pose applied to its recorded offset at
        /// <paramref name="heldUT"/>, at the latest the last one before its dock.</summary>
        private bool TryResolveDockedHoldPosition(
            LoopStationApproachPlan plan, IPlaybackTrajectory carrier, double heldUT, out Vector3d position)
        {
            position = Vector3d.zero;
            if (!GhostPlaybackLogic.TryGetDockOffset(plan, carrier, out Vector3d offset, out Quaternion offsetRot, heldUT)
                || !TryResolveStationApproachPose(
                    plan.StationPid, plan.StationGuid, out Vector3d stationPos, out Quaternion stationRot))
                return false;
            TurnWithPort(plan.StationPid, plan.StationGuid, plan.Port, offset, 1.0, ref stationPos, ref stationRot);
            LoopStationAnchor.ResolveLiveAnchoredPose(stationPos, stationRot, offset, offsetRot, out position, out _);
            return true;
        }

        /// <summary>
        /// Where a ship that flies up to a live station is drawn at this moment: its place beside the station in the last
        /// frame, carried on, on the station as it stands now. The far watch follows it there, since the recorded place is
        /// off by whatever the station is off (5.7 to 9.7 km in lane LP-17), so far that stock leaves the station unloaded.
        /// False when the last frame did not draw it so.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal bool TryResolveStationSpot(GhostPlaybackState state, out Vector3d position)
        {
            position = Vector3d.zero;
            LoopStationSpot spot = state?.stationSpot;
            if (spot == null || !spot.TryRead(Planetarium.GetUniversalTime(), Time.frameCount, out Vector3d offset)
                || !TryResolveStationApproachPose(spot.StationPid, spot.StationGuid, out Vector3d stationPos, out Quaternion stationRot))
                return false;
            LoopStationAnchor.ResolveLiveAnchoredPose(
                stationPos, stationRot, offset, Quaternion.identity, out position, out _);
            return true;
        }

        /// <summary>
        /// The place of a ship that just docked with a live station, in the station's axes: where the last frame drew it
        /// (<see cref="LoopStationSpot"/>), or else its place on the port. Its drawn transform is not read: at a high warp
        /// the station has moved kilometres since that frame.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal bool TryReadStationHoldOffset(
            LoopStationApproachPlan plan, IPlaybackTrajectory carrier, GhostPlaybackState state, out Vector3d offset,
            out bool asDrawn)
        {
            offset = Vector3d.zero;
            asDrawn = false;
            if (plan == null)
                return false;
            LoopStationSpot spot = state?.stationSpot;
            if (spot != null && spot.StationPid == plan.StationPid
                && spot.TryRead(Planetarium.GetUniversalTime(), Time.frameCount, out offset))
            {
                asDrawn = true;
                return true;
            }
            if (!TryResolveDockedHoldPosition(plan, carrier, plan.DockUT, out Vector3d docked)
                || !TryResolveStationApproachPose(plan.StationPid, plan.StationGuid, out Vector3d stationPos, out Quaternion stationRot))
                return false;
            offset = TrajectoryMath.ComputeRelativeLocalOffset(docked, stationPos, stationRot);
            return true;
        }

        /// <summary>The world place now of a point fixed to the live station.</summary>
        internal bool TryResolveBesideStation(uint stationPid, string stationGuid, Vector3d offset, out Vector3d position)
        {
            position = Vector3d.zero;
            if (!TryResolveStationApproachPose(stationPid, stationGuid, out Vector3d stationPos, out Quaternion stationRot))
                return false;
            LoopStationAnchor.ResolveLiveAnchoredPose(stationPos, stationRot, offset, Quaternion.identity, out position, out _);
            return true;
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
            if (state.ghost == null)
                return;
            // The recorded offset reads across the approach run, so a hand-over or final stretch
            // that spans the pieces of one split approach follows it without a step at a seam.
            bool haveOffset = LoopStationAnchor.TryInterpolateRunOffset(
                    traj.TrackSections, frame.SectionIndex, frame.RunLastSectionIndex, frame.BesideUT,
                    out Vector3d offset, out Quaternion relativeRot)
                || LoopStationAnchor.TryInterpolateRelativeOffset(
                    section.frames, frame.BesideUT, out offset, out relativeRot);
            ApplyStationApproachBlendCore(index, traj, state, frame, haveOffset, offset, relativeRot, ref measure);
        }

        /// <summary>
        /// Blends the ghost as already drawn (the body-fixed sample, or for a re-anchored plan the
        /// ordinary draw against the vessel the run was recorded on) toward the live-anchored pose
        /// of <paramref name="offset"/> / <paramref name="relativeRot"/> by the frame's weight, and
        /// measures it against the live station.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void ApplyStationApproachBlendCore(
            int index, IPlaybackTrajectory traj, GhostPlaybackState state,
            in LoopStationApproachFrame frame, bool haveOffset, Vector3d offset, Quaternion relativeRot,
            ref StationApproachMeasure measure)
        {
            GameObject ghost = state.ghost;
            if (ghost == null)
                return;
            Vector3d bodyFixedPos = ghost.transform.position;
            Quaternion bodyFixedRot = ghost.transform.rotation;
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
                Vector3d portPos = stationPos;
                Quaternion portRot = stationRot;
                TurnWithPort(frame.StationPid, frame.StationGuid, frame.Port, offset, 1.0, ref portPos, ref portRot);
                LoopStationAnchor.ResolveLiveAnchoredPose(
                    portPos, portRot, offset, relativeRot, out Vector3d livePos, out Quaternion liveRot);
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
                    ghost.transform.rotation = ResolveFinalAttitude(entry, drawnPos, drawnRot, out Vector3 massShift);
                    ghost.transform.position = drawnPos + massShift;
                    StampPositionedThisFrame(state);
                    (state.stationSpot = state.stationSpot ?? new LoopStationSpot()).Note(
                        frame.StationPid, frame.StationGuid, localOffset, Planetarium.GetUniversalTime(), state.positionedFrame);
                }
            }
            measure.DistanceMeters = (drawnPos - stationPos).magnitude;
            measure.RelativeToStation = TrajectoryMath.ComputeRelativeLocalOffset(drawnPos, stationPos, stationRot);
        }
    }
}
