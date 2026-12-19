using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    // OrbitalCheckpoint section placement.
    internal sealed partial class ParsekFlightGhostPositioner
    {
        /// <summary>
        /// Which recorded surface places a ghost inside an OrbitalCheckpoint section.
        /// </summary>
        internal enum CheckpointPlacementSurface
        {
            /// <summary>The section's recorded orbit segment (the conic) at the playback UT.</summary>
            Orbit,
            /// <summary>The section's frames, only when no orbit segment covers the playback UT.</summary>
            Frames,
        }

        /// <summary>
        /// A playback UT this close outside the first or last checkpoint frame still counts as
        /// covered by the frames (log classification only).
        /// </summary>
        internal const double CheckpointFrameCoverageEpsilonSeconds = 1e-6;

        /// <summary>
        /// How the section's frames relate to <paramref name="playbackUT"/>: <c>none</c> (no
        /// frames), <c>single</c> (one frame: nothing to interpolate), <c>before-first</c>,
        /// <c>after-last</c>, or <c>cover</c> (two or more frames bracket the UT). Pure.
        /// </summary>
        internal static string ClassifyCheckpointFrameCoverage(List<TrajectoryPoint> frames, double playbackUT)
        {
            if (frames == null || frames.Count == 0)
                return "none";
            if (frames.Count == 1)
                return "single";
            if (playbackUT < frames[0].ut - CheckpointFrameCoverageEpsilonSeconds)
                return "before-first";
            if (playbackUT > frames[frames.Count - 1].ut + CheckpointFrameCoverageEpsilonSeconds)
                return "after-last";
            return "cover";
        }

        /// <summary>
        /// The placement surface of an OrbitalCheckpoint section at <paramref name="playbackUT"/>:
        /// the recorded orbit segment whenever one covers the UT, the frames otherwise. The frames
        /// are never the placement surface while a segment covers the UT: a section often holds
        /// only its closing sample (one frame at the section's END), and the densified frames of
        /// recordings made so far carry a longitude lowered with the body's rotation at the
        /// recorder's stop, not at the sample's UT (todo COAST-CHECKPOINT-FRAME-ROTATION), so
        /// either would put the ghost off its coast. <paramref name="reason"/> names the choice
        /// and the frames' coverage for the log. Pure.
        /// </summary>
        internal static CheckpointPlacementSurface DecideCheckpointPlacementSurface(
            bool hasCoveringSegment,
            List<TrajectoryPoint> frames,
            double playbackUT,
            out string reason)
        {
            string coverage = ClassifyCheckpointFrameCoverage(frames, playbackUT);
            if (hasCoveringSegment)
            {
                reason = "segment-covers frames=" + coverage;
                return CheckpointPlacementSurface.Orbit;
            }

            reason = "no-covering-segment frames=" + coverage;
            return CheckpointPlacementSurface.Frames;
        }

        /// <summary>
        /// The planet turn (seconds of spin, the
        /// <see cref="TrajectoryMath.FrameTransform.ShiftLongitudeDegrees"/> argument) a checkpoint
        /// section drawn from its orbit takes, so it sits where its correct body-fixed frames would:
        /// in a loop a frame is drawn turned with the planet by the replay offset, less the
        /// turn-back an orbit-only body takes (<see cref="LoopTurnBack.TurnBackOnlyFor"/>). 0 outside
        /// a loop and on an orbit-only body; minus the replay offset on a surface-coupled body. Pure.
        /// </summary>
        internal static double ResolveCheckpointOrbitTurnSeconds(LoopTurnBack turnBack, string bodyName)
        {
            if (!turnBack.IsActive)
                return 0.0;
            return turnBack.TurnBackOnlyFor(bodyName) - turnBack.ReplayOffsetSeconds;
        }

        bool TryInterpolateAndPositionCheckpointSection(
            int recordingIndex,
            IPlaybackTrajectory traj,
            GameObject ghost,
            ref int playbackIdx,
            double playbackUT,
            bool allowActivation,
            out InterpolationResult interpResult)
        {
            interpResult = InterpolationResult.Zero;
            if (!TryGetCheckpointTrackSection(traj, playbackUT, out int sectionIdx, out TrackSection section))
                return false;

            bool hasCoveringSegment = TryFindCheckpointOrbitSegment(section, playbackUT, out _, out _);
            CheckpointPlacementSurface surface = DecideCheckpointPlacementSurface(
                hasCoveringSegment, section.frames, playbackUT, out string reason);
            bool placedFromOrbit = surface == CheckpointPlacementSurface.Orbit
                && TryPositionCheckpointSectionFromOrbit(
                    recordingIndex,
                    sectionIdx,
                    section,
                    ghost,
                    playbackUT,
                    allowActivation,
                    recordingId: traj?.RecordingId,
                    out interpResult,
                    traj: traj);

            string recId = string.IsNullOrEmpty(traj?.RecordingId) ? "(null)" : traj.RecordingId;
            string placedWith = placedFromOrbit ? "Orbit" : "Frames";
            string orbitMiss = surface == CheckpointPlacementSurface.Orbit && !placedFromOrbit
                ? " orbit-unplaceable"
                : "";
            ParsekLog.VerboseRateLimited(
                "Playback",
                $"checkpoint-placement-{recId}-{sectionIdx}-{placedWith}",
                CultureInfo.InvariantCulture,
                $"OrbitalCheckpoint placement: rec={recId} section[{sectionIdx}] sectionUT={section.startUT:F1}-{section.endUT:F1} currentUT={playbackUT:F1} surface={placedWith} decided={surface} reason={reason}{orbitMiss} frames={section.frames?.Count ?? 0}",
                5.0);

            if (placedFromOrbit)
                return true;

            // Phase 1: pass section context. Checkpoint sections are
            // OrbitalCheckpoint reference frame, which ShouldFitSection
            // filters out - the spline gate will naturally fall through
            // to legacy lerp here. Threaded so a future spline-on-
            // checkpoint extension wouldn't need to revisit the call site.
            InterpolateAndPosition(
                ghost,
                section.frames,
                ref playbackIdx,
                playbackUT,
                allowActivation,
                out interpResult,
                recordingId: traj?.RecordingId,
                sectionIndex: sectionIdx);

            int logIndex = playbackIdx;
            if (TryResolvePointWorldPosition(section.frames, ref logIndex, playbackUT, out Vector3d worldPos))
                LogCheckpointPointPlayback(traj, sectionIdx, section, playbackUT, worldPos);

            return true;
        }

        bool TryPositionCheckpointSectionFromOrbit(
            int recordingIndex,
            int sectionIdx,
            TrackSection section,
            GameObject ghost,
            double playbackUT,
            bool allowActivation,
            string recordingId,
            out InterpolationResult interpResult,
            IPlaybackTrajectory traj = null)
        {
            interpResult = InterpolationResult.Zero;
            if (!TryFindCheckpointOrbitSegment(section, playbackUT, out OrbitSegment segment, out int checkpointIdx))
                return false;

            long cacheKey = BuildCheckpointOrbitCacheKey(recordingIndex, sectionIdx, checkpointIdx);
            if (!TryGetOrbitForSegment(segment, cacheKey, out Orbit orbit, out CelestialBody orbitBody))
                return false;

            bool hasCheckpointFrames = section.frames != null && section.frames.Count > 0;
            if (!hasCheckpointFrames)
            {
                if (allowActivation && !ghost.activeSelf)
                    ghost.SetActive(true);

                PositionGhostFromOrbit(ghost, segment, playbackUT, cacheKey, recordingId,
                    attitudeTraj: traj);

                Vector3d orbitWorldPos = orbit.getPositionAtUT(playbackUT);
                Vector3d orbitVelocity = orbit.getOrbitalVelocityAtUT(playbackUT);
                double orbitAltitude = orbitBody.GetAltitude(orbitWorldPos);
                interpResult = new InterpolationResult(
                    (Vector3)orbitVelocity,
                    segment.bodyName,
                    orbitAltitude).WithSurfaceVelocity(
                        GhostSurfaceVelocity.FromOrbitVelocity(
                            orbitVelocity, orbitBody.getRFrmVel(orbitWorldPos)),
                        GhostSurfaceVelocitySource.Orbit);

                string recId = string.IsNullOrEmpty(recordingId) ? "(null)" : recordingId;
                ParsekLog.VerboseRateLimited(
                    "Playback",
                    $"orbital-checkpoint-orbit-only-{recId}-{sectionIdx}-{checkpointIdx}",
                    CultureInfo.InvariantCulture,
                    $"OrbitalCheckpoint orbit-only playback: rec={recId} currentUT={playbackUT:F1} " +
                    $"section[{sectionIdx}] sectionUT={section.startUT:F1}-{section.endUT:F1} " +
                    $"checkpointIdx={checkpointIdx} segmentUT={segment.startUT:F1}-{segment.endUT:F1} " +
                    $"world={GhostRenderTrace.FormatVector3d(orbitWorldPos)} alt={orbitAltitude:F1}",
                    5.0);
                return true;
            }

            // A section with frames is placed from the same conic, at the place its frames
            // would draw if they were right (DecideCheckpointPlacementSurface): the conic at the
            // playback UT, turned in a loop as a body-fixed frame is
            // (ResolveCheckpointOrbitTurnSeconds), clamped to the surface like the orbit-only
            // placement, held as a body-fixed point for the re-apply, with the section 7.7
            // anchor epsilon (measured against this conic) on top.
            Vector3d rawOrbitPos;
            Vector3d velocity;
            try
            {
                rawOrbitPos = orbit.getPositionAtUT(playbackUT);
                velocity = orbit.getOrbitalVelocityAtUT(playbackUT);
            }
            catch (Exception ex)
            {
                host.Log($"Checkpoint orbit propagation failed: body={segment.bodyName}, " +
                    $"sma={segment.semiMajorAxis:F0}, error={ex.GetType().Name}");
                return false;
            }
            if (!ParsekFlight.IsFiniteVector3d(rawOrbitPos))
                return false;
            if (!ParsekFlight.IsFiniteVector3d(velocity))
                velocity = Vector3d.zero;

            double turnSeconds = ResolveCheckpointOrbitTurnSeconds(activeLoopTurnBack, orbitBody.bodyName);
            GhostPlaybackLogic.TailPlanetTurn planetTurn = default(GhostPlaybackLogic.TailPlanetTurn);
            if (turnSeconds != 0.0
                && GhostPlaybackLogic.TryResolveTailPlanetTurn(orbitBody, turnSeconds, out planetTurn))
                LogLoopTurnBack(orbitBody, turnSeconds);
            Vector3d orbitPos = planetTurn.Apply(orbitBody.position, rawOrbitPos);

            double pointLat = orbitBody.GetLatitude(orbitPos);
            double pointLon = orbitBody.GetLongitude(orbitPos);
            double pointAlt = orbitBody.GetAltitude(orbitPos);
            if (!ParsekFlight.IsFinite(pointLat) || !ParsekFlight.IsFinite(pointLon) || !ParsekFlight.IsFinite(pointAlt))
                return false;
            bool terrainClamped = pointAlt < 0.0;
            if (terrainClamped)
                pointAlt = 0.0;
            Vector3d pointPos = orbitBody.GetWorldSurfacePosition(pointLat, pointLon, pointAlt);
            if (!ParsekFlight.IsFiniteVector3d(pointPos))
                return false;

            if (allowActivation && !ghost.activeSelf)
                ghost.SetActive(true);

            Vector3d placedPos = pointPos;
            // Section 7.7 BubbleEntry/Exit (and any other section 7.x
            // candidate landing on a Checkpoint section): add the rigid
            // translation epsilon on top of the conic position. The epsilon
            // is measured against this section's Kepler point
            // (AnchorPropagator.TryResolveBoundaryInstantEpsilon), so it adds
            // to the orbit placement exactly. Same lookup as the PointInterp
            // path (Phase 2/3 epsilon, additive in world space, HR-15
            // frozen-once).
            bool hasAnchorEps = ParsekFlight.allowRenderAnchorCorrectionInterval(
                recordingId, sectionIdx, playbackUT, false,
                out Vector3d anchorEps, out string anchorCorrectionReason);
            if (hasAnchorEps)
                placedPos += anchorEps;

            bool hasOfr = TrajectoryMath.HasOrbitalFrameRotation(segment);
            bool spinning = TrajectoryMath.IsSpinning(segment);
            // A controllable ghost shows the aligned attitude (display copy, no spin).
            bool attitudeAligned = TryApplyAlignedAttitude(
                ghost, segment, traj, playbackUT, ref hasOfr, ref spinning,
                out OrbitSegment attitudeSegment, out GhostCoastPlacement coast);
            var (ghostRot, _) = ParsekFlight.ComputeOrbitalRotation(
                attitudeSegment,
                orbit,
                playbackUT,
                velocity,
                placedPos,
                orbitBody.position,
                ghost.transform.rotation,
                cacheKey,
                hasOfr,
                spinning);

            ghost.transform.position = placedPos;
            ghost.transform.rotation = ghostRot;
            double traceCurrentUT = Planetarium.fetch != null ? Planetarium.GetUniversalTime() : playbackUT;
            if (GhostRenderTrace.ShouldEmitPhase(recordingId, traceCurrentUT))
            {
                GhostRenderTrace.EmitPhase(
                    recordingId,
                    recordingIndex,
                    traceCurrentUT,
                    playbackUT,
                    "UpdatePath",
                    "mode=CheckpointPoint source=Orbit sectionIndex=" + sectionIdx.ToString(CultureInfo.InvariantCulture)
                    + " cacheKey=" + cacheKey.ToString(CultureInfo.InvariantCulture)
                    + " checkpointIdx=" + checkpointIdx.ToString(CultureInfo.InvariantCulture)
                    + " segmentUT=[" + segment.startUT.ToString("F3", CultureInfo.InvariantCulture)
                    + "," + segment.endUT.ToString("F3", CultureInfo.InvariantCulture) + "]"
                    + " rawWorld=" + GhostRenderTrace.FormatVector3d(rawOrbitPos)
                    + " turnSeconds=" + turnSeconds.ToString("F3", CultureInfo.InvariantCulture)
                    + " terrainClamp=" + (terrainClamped ? "true" : "false")
                    + " anchorCorrectionHit=" + (hasAnchorEps ? "true" : "false")
                    + " anchorCorrectionReason=" + anchorCorrectionReason
                    + " anchorEps=" + GhostRenderTrace.FormatVector3d(hasAnchorEps ? anchorEps : Vector3d.zero)
                    + " final=" + GhostRenderTrace.FormatVector3d(ghost.transform.position)
                    + " rot=" + GhostRenderTrace.FormatQuaternion(ghost.transform.rotation));
            }

            // The surface-relative attitude only serves the re-apply's fallback (no cached orbit).
            Quaternion pointRot = orbitBody.bodyTransform != null
                ? Quaternion.Inverse(orbitBody.bodyTransform.rotation) * ghostRot
                : ghostRot;
            host.AddOrReplaceGhostPosEntry(new ParsekFlight.GhostPosEntry
            {
                ghost = ghost,
                mode = ParsekFlight.GhostPosMode.CheckpointPoint,
                recordingId = recordingId,
                recordingIndex = recordingIndex,
                hasRecordingIndex = true,
                bodyBefore = orbitBody,
                bodyAfter = orbitBody,
                latBefore = pointLat,
                lonBefore = pointLon,
                altBefore = pointAlt,
                latAfter = pointLat,
                lonAfter = pointLon,
                altAfter = pointAlt,
                t = 0f,
                pointUT = playbackUT,
                interpolatedRot = pointRot,
                orbitCacheKey = cacheKey,
                orbitUT = playbackUT,
                orbitFrameRot = attitudeSegment.orbitalFrameRotation,
                hasOrbitFrameRot = hasOfr,
                orbitBody = orbitBody,
                orbitAngularVelocity = attitudeSegment.angularVelocity,
                isSpinning = spinning,
                orbitSegmentStartUT = segment.startUT,
                attitudeAligned = attitudeAligned,
                coast = coast,
                // Section 7.7 anchor lookup keys for the LateUpdate re-apply,
                // so a FloatingOrigin shift keeps the anchor correction.
                anchorRecordingId = recordingId,
                anchorSectionIndex = sectionIdx,
            });

            interpResult = new InterpolationResult(
                (Vector3)velocity,
                segment.bodyName,
                pointAlt).WithSurfaceVelocity(
                    GhostSurfaceVelocity.FromOrbitVelocity(
                        velocity, orbitBody.getRFrmVel(pointPos)),
                    GhostSurfaceVelocitySource.Orbit);
            return true;
        }

        internal static bool TryFindCheckpointOrbitSegment(
            TrackSection section,
            double playbackUT,
            out OrbitSegment segment,
            out int checkpointIdx)
        {
            segment = default(OrbitSegment);
            checkpointIdx = -1;
            if (section.checkpoints == null || section.checkpoints.Count == 0)
                return false;

            for (int i = 0; i < section.checkpoints.Count; i++)
            {
                OrbitSegment candidate = section.checkpoints[i];
                if (playbackUT >= candidate.startUT && playbackUT <= candidate.endUT)
                {
                    segment = candidate;
                    checkpointIdx = i;
                    return true;
                }
            }

            return false;
        }

        internal static long BuildCheckpointOrbitCacheKey(
            int recordingIndex,
            int sectionIdx,
            int checkpointIdx)
        {
            // Regular orbit playback cache keys are non-negative int-derived values.
            // Checkpoint keys live in a negative long namespace with explicit strides
            // so section/checkpoint growth cannot alias the ordinary segment cache.
            long rec = Math.Min(CheckpointOrbitCacheMaxRecordingIndex, Math.Max(0, (long)recordingIndex));
            long section = Math.Min(CheckpointOrbitCacheSectionStride - 1, Math.Max(0, (long)sectionIdx));
            long checkpoint = Math.Min(CheckpointOrbitCacheSectionStride - 1, Math.Max(0, (long)checkpointIdx));
            return unchecked(
                CheckpointOrbitCacheBase
                + rec * CheckpointOrbitCacheRecordingStride
                + section * CheckpointOrbitCacheSectionStride
                + checkpoint);
        }

        bool TryGetCheckpointTrackSection(
            IPlaybackTrajectory traj,
            double playbackUT,
            out int sectionIdx,
            out TrackSection section)
        {
            sectionIdx = -1;
            section = default(TrackSection);
            if (traj?.TrackSections == null || traj.TrackSections.Count == 0)
                return false;

            sectionIdx = TrajectoryMath.FindTrackSectionForUT(traj.TrackSections, playbackUT);
            if (sectionIdx < 0)
                return false;

            section = traj.TrackSections[sectionIdx];
            return ParsekFlight.HasRenderableCheckpointTrackSection(section);
        }

        void LogCheckpointPointPlayback(
            IPlaybackTrajectory traj,
            int sectionIdx,
            TrackSection section,
            double playbackUT,
            Vector3d worldPos)
        {
            int pointIdx = 0;
            TrajectoryPoint? point = TrajectoryMath.BracketPointAtUT(
                section.frames,
                playbackUT,
                ref pointIdx);
            if (!point.HasValue && section.frames != null && section.frames.Count > 0)
                point = section.frames[0];

            string recId = string.IsNullOrEmpty(traj?.RecordingId) ? "(null)" : traj.RecordingId;
            string pointDetail = point.HasValue
                ? string.Format(
                    CultureInfo.InvariantCulture,
                    "pointUT={0:F1} body={1} alt={2:F0} speed={3:F1}",
                    point.Value.ut,
                    point.Value.bodyName ?? "(null)",
                    point.Value.altitude,
                    point.Value.velocity.magnitude)
                : "pointUT=(none) body=(none) alt=0 speed=0";

            // Bug #595: the previous 1.0s rate-limit window was tight enough that
            // a long-playing OrbitalCheckpoint section still emitted ~14
            // lines/min per (rec, section) pair (413 lines in a single 30-min
            // session). Use the default 5s window to keep one line per section
            // per (typical) rate-limit window without losing the section-change
            // signal — the key is per-(recId, sectionIdx) so a new section
            // still logs immediately on first frame.
            ParsekLog.VerboseRateLimited(
                "Playback",
                string.Format(
                    CultureInfo.InvariantCulture,
                    "orbital-checkpoint-point-{0}-{1}",
                    recId,
                    sectionIdx),
                string.Format(
                    CultureInfo.InvariantCulture,
                    "OrbitalCheckpoint point playback: rec={0} currentUT={1:F1} section[{2}] sectionUT={3:F1}-{4:F1} {5} world={6} frames={7}",
                    recId,
                    playbackUT,
                    sectionIdx,
                    section.startUT,
                    section.endUT,
                    pointDetail,
                    ParsekFlight.FormatVector3d(worldPos),
                    section.frames?.Count ?? 0));
        }
    }
}
