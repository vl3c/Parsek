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
        /// in a loop a frame is drawn turned with the planet by the replay offset, less the shift
        /// it is drawn with (<see cref="LoopTurnBack.BodyFixedShiftFor"/>). 0 outside a loop and on
        /// an orbit-only body; the phasing knob's shift less the replay offset on a surface-coupled
        /// body, one value for a whole launch before, in and after its added laps. Also 0
        /// on a body whose conics the trajectory already hands out turned with the arrival (a
        /// turned later piece, <see cref="LoopTurnBack.TurnedConicBodies"/>): that turn IS the planet's
        /// over the held clock, so the loop turn on top would place the ghost at twice it; and on the
        /// moon a ground launch waits round, whose launches are whole days of it apart. Pure.
        /// </summary>
        internal static BodyFixedTurn ResolveCheckpointOrbitTurnSeconds(LoopTurnBack turnBack, string bodyName)
        {
            if (!turnBack.IsActive)
                return 0.0;
            if (turnBack.HandsOutTurned(bodyName))
                return 0.0;
            // The conic stands in space as it was recorded, so a launch turn that tilts is read with the
            // ground as it is now.
            BodyFixedTurn frame = turnBack.BodyFixedShiftFor(bodyName);
            return frame.WithSeconds(frame.Seconds - turnBack.ReplayOffsetSeconds).At(turnBack.LiveUT);
        }

        /// <summary>
        /// One OrbitalCheckpoint conic point at a playback UT, as both the ghost draw
        /// (<see cref="TryInterpolateAndPositionCheckpointSection"/>) and the world-position
        /// read (<see cref="TryResolvePlaybackWorldPosition"/>) place it: the conic at the UT,
        /// turned with the planet in a loop, clamped to the surface, with the anchor epsilon.
        /// </summary>
        internal struct CheckpointOrbitPoint
        {
            public OrbitSegment Segment;
            public int CheckpointIdx;
            public long CacheKey;
            public Orbit Orbit;
            public CelestialBody Body;
            public Vector3d RawOrbitPos;
            /// <summary>The conic's own (unturned) Zup orbital velocity.</summary>
            public Vector3d Velocity;
            /// <summary>The loop planet turn applied (0: none); re-resolved by the draw.</summary>
            public BodyFixedTurn Turn;
            public double Lat;
            public double Lon;
            public double Alt;
            public bool TerrainClamped;
            /// <summary>The turned, clamped point without the anchor epsilon.</summary>
            public Vector3d PointPos;
            /// <summary><see cref="PointPos"/> plus the anchor epsilon: where the ghost goes.</summary>
            public Vector3d PlacedPos;
            public bool HasAnchorEps;
            public Vector3d AnchorEps;
            public string AnchorCorrectionReason;
        }

        /// <summary>
        /// The one placement decision for an OrbitalCheckpoint section that holds frames, shared
        /// by the ghost draw and the world-position read so the two cannot drift: when
        /// <see cref="DecideCheckpointPlacementSurface"/> picks the orbit, the conic point
        /// (<see cref="TryComputeCheckpointOrbitPoint"/>); false otherwise, and the caller falls
        /// back to the section's frames.
        /// </summary>
        bool TryResolveCheckpointSectionOrbitPoint(
            int recordingIndex,
            int sectionIdx,
            TrackSection section,
            double playbackUT,
            LoopTurnBack turnBack,
            IPlaybackTrajectory traj,
            out CheckpointPlacementSurface surface,
            out string reason,
            out CheckpointOrbitPoint point,
            GhostPlaybackState queryRiderState = null)
        {
            point = default(CheckpointOrbitPoint);
            bool hasCoveringSegment = TryFindCheckpointOrbitSegment(section, playbackUT, out _, out _);
            surface = DecideCheckpointPlacementSurface(hasCoveringSegment, section.frames, playbackUT, out reason);
            if (surface != CheckpointPlacementSurface.Orbit)
                return false;
            return TryComputeCheckpointOrbitPoint(
                recordingIndex, sectionIdx, section, playbackUT, turnBack, traj, out point,
                queryRiderState);
        }

        bool TryComputeCheckpointOrbitPoint(
            int recordingIndex,
            int sectionIdx,
            TrackSection section,
            double playbackUT,
            LoopTurnBack turnBack,
            IPlaybackTrajectory traj,
            out CheckpointOrbitPoint point,
            GhostPlaybackState queryRiderState = null)
        {
            point = default(CheckpointOrbitPoint);
            string recordingId = traj?.RecordingId;
            if (!TryFindCheckpointOrbitSegment(section, playbackUT, out OrbitSegment segment, out int checkpointIdx))
                return false;

            long cacheKey = BuildCheckpointOrbitCacheKey(recordingIndex, sectionIdx, checkpointIdx);
            if (!TryGetOrbitForSegment(segment, cacheKey, out Orbit orbit, out CelestialBody orbitBody))
                return false;

            Vector3d rawOrbitPos;
            Vector3d velocity;
            try
            {
                // A direct hop's held coast is flown on round this orbit. The conic turn below takes
                // no share of the lead: it is 0 on an orbit-only body, and on a surface-coupled one
                // the replay offset and the phasing knob's shift grow together through the hold, so
                // the turn is one value for the whole launch.
                rawOrbitPos = orbit.getPositionAtUT(turnBack.OrbitUT(playbackUT));
                velocity = orbit.getOrbitalVelocityAtUT(turnBack.OrbitUT(playbackUT));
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

            // Section 7.7 BubbleEntry/Exit (and any other section 7.x candidate landing on a
            // Checkpoint section): the rigid translation epsilon goes on top of the conic
            // position. It is measured against this section's Kepler point
            // (AnchorPropagator.TryResolveBoundaryInstantEpsilon), so it adds to the orbit
            // placement exactly (additive in world space, HR-15 frozen-once).
            bool hasAnchorEps = ParsekFlight.allowRenderAnchorCorrectionInterval(
                recordingId, sectionIdx, playbackUT, false,
                out Vector3d anchorEps, out string anchorCorrectionReason);

            // Without one the conic is joined to the points around it, as every other orbit placement is.
            if (!hasAnchorEps)
                rawOrbitPos += OrbitJoinOffset(OrbitJoinOf(traj), segment, cacheKey, orbit, orbitBody, rawOrbitPos,
                    playbackUT, turnBack.OrbitUT(playbackUT));

            // A loop draws a body-fixed frame turned with the planet by the replay offset (less
            // the shift the frame is drawn with); the conic takes the same turn so a looped
            // coast keeps its place over the ground.
            BodyFixedTurn conicTurn = ResolveCheckpointOrbitTurnSeconds(turnBack, orbitBody.bodyName);
            // A turned landing rider (todo REAIM-LANDING-DROPPED-STAGE-TURN) takes the rider turn
            // instead, the same value every other orbit placement of the rider takes
            // (PositionGhostFromOrbit), never added to the loop turn: its conic is placed where
            // its body-fixed frames would put it with the ship's landing turn. The draw reads the
            // positioning call's ambient, the world-position query the ghost's own stamp.
            double riderTurnSeconds = queryRiderState != null
                ? ResolveQueryLandingRiderTurnSeconds(queryRiderState, orbitBody.bodyName, playbackUT)
                : ActiveLandingRiderTurnSeconds(orbitBody.bodyName);
            bool riderTurned = riderTurnSeconds != 0.0;
            if (riderTurned)
                conicTurn = riderTurnSeconds;
            GhostPlaybackLogic.TailPlanetTurn planetTurn = default(GhostPlaybackLogic.TailPlanetTurn);
            if (!conicTurn.IsNone
                && GhostPlaybackLogic.TryResolveTailPlanetTurn(orbitBody, conicTurn, out planetTurn))
            {
                if (riderTurned)
                    ParsekLog.VerboseRateLimited("Playback",
                        "checkpoint-rider-planet-turn|" + (recordingId ?? "<no-rec>"),
                        string.Format(CultureInfo.InvariantCulture,
                            "Checkpoint conic turned with the planet: rec={0} ut={1:F2} section={2} shiftSeconds={3:F2} turnDeg={4:F4} body={5} rider=landing-turn (replaces the loop turn)",
                            ShortRecordingId(recordingId), playbackUT, sectionIdx, conicTurn.Seconds,
                            planetTurn.AngleRad * (180.0 / Math.PI), orbitBody.bodyName ?? "<none>"),
                        5.0);
                else
                    LogLoopTurnBack(orbitBody, conicTurn);
            }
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

            point = new CheckpointOrbitPoint
            {
                Segment = segment,
                CheckpointIdx = checkpointIdx,
                CacheKey = cacheKey,
                Orbit = orbit,
                Body = orbitBody,
                RawOrbitPos = rawOrbitPos,
                Velocity = velocity,
                Turn = planetTurn.Active ? conicTurn : default(BodyFixedTurn),
                Lat = pointLat,
                Lon = pointLon,
                Alt = pointAlt,
                TerrainClamped = terrainClamped,
                PointPos = pointPos,
                PlacedPos = hasAnchorEps ? pointPos + anchorEps : pointPos,
                HasAnchorEps = hasAnchorEps,
                AnchorEps = hasAnchorEps ? anchorEps : Vector3d.zero,
                AnchorCorrectionReason = anchorCorrectionReason,
            };
            return true;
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

            bool hasCheckpointFrames = section.frames != null && section.frames.Count > 0;
            CheckpointPlacementSurface surface;
            string reason;
            bool placedFromOrbit;
            if (!hasCheckpointFrames)
            {
                bool hasCoveringSegment = TryFindCheckpointOrbitSegment(section, playbackUT, out _, out _);
                surface = DecideCheckpointPlacementSurface(
                    hasCoveringSegment, section.frames, playbackUT, out reason);
                placedFromOrbit = surface == CheckpointPlacementSurface.Orbit
                    && TryPositionFramelessCheckpointSectionFromOrbit(
                        recordingIndex, sectionIdx, section, ghost, playbackUT, allowActivation,
                        traj?.RecordingId, out interpResult, traj);
            }
            else
            {
                placedFromOrbit = TryResolveCheckpointSectionOrbitPoint(
                        recordingIndex, sectionIdx, section, playbackUT, activeLoopTurnBack,
                        traj, out surface, out reason, out CheckpointOrbitPoint orbitPoint)
                    && PlaceGhostAtCheckpointOrbitPoint(
                        recordingIndex, sectionIdx, ghost, playbackUT, allowActivation,
                        traj?.RecordingId, traj, orbitPoint, out interpResult);
            }

            if (ParsekLog.WritesVerbose)
            {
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
            }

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

        bool TryPositionFramelessCheckpointSectionFromOrbit(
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

            if (allowActivation && !ghost.activeSelf)
                ghost.SetActive(true);

            PositionGhostFromOrbit(ghost, segment, playbackUT, cacheKey, recordingId,
                attitudeTraj: traj);

            // A frameless checkpoint of a turned landing rider is placed turned with the planet
            // (the full turn, review C1); the reported place and surface velocity are the drawn
            // ones (the unturned surface velocity turned with it). Identity when nothing turned.
            GhostPlaybackLogic.TailPlanetTurn checkpointTurn = lastOrbitPlacementTurn;
            double drawUT = activeLoopTurnBack.OrbitUT(playbackUT);
            Vector3d rawOrbitWorldPos = orbit.getPositionAtUT(drawUT);
            Vector3d orbitWorldPos = checkpointTurn.Apply(orbitBody.position, rawOrbitWorldPos);
            Vector3d orbitVelocity = orbit.getOrbitalVelocityAtUT(drawUT);
            double orbitAltitude = orbitBody.GetAltitude(orbitWorldPos);
            interpResult = new InterpolationResult(
                (Vector3)orbitVelocity,
                segment.bodyName,
                orbitAltitude).WithSurfaceVelocity(
                    checkpointTurn.ApplyVector(GhostSurfaceVelocity.FromOrbitVelocity(
                        orbitVelocity, orbitBody.getRFrmVel(rawOrbitWorldPos))),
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

        /// <summary>
        /// Draws the ghost at a resolved checkpoint conic point. The attitude is decoded in the
        /// conic's own (unturned) frame and turned with it, as <see cref="PositionGhostFromOrbit"/>
        /// does; a turned pose is held in the body-fixed frame for the re-apply (the
        /// CheckpointPoint re-apply re-decodes the unturned conic), an unturned one as a
        /// CheckpointPoint entry that re-adds the anchor epsilon.
        /// </summary>
        bool PlaceGhostAtCheckpointOrbitPoint(
            int recordingIndex,
            int sectionIdx,
            GameObject ghost,
            double playbackUT,
            bool allowActivation,
            string recordingId,
            IPlaybackTrajectory traj,
            CheckpointOrbitPoint cp,
            out InterpolationResult interpResult)
        {
            if (allowActivation && !ghost.activeSelf)
                ghost.SetActive(true);

            CelestialBody orbitBody = cp.Body;
            OrbitSegment segment = cp.Segment;
            // The same turn the point took (same body, same seconds, same frame).
            GhostPlaybackLogic.TailPlanetTurn planetTurn = default(GhostPlaybackLogic.TailPlanetTurn);
            if (!cp.Turn.IsNone)
                GhostPlaybackLogic.TryResolveTailPlanetTurn(orbitBody, cp.Turn, out planetTurn);

            bool hasOfr = TrajectoryMath.HasOrbitalFrameRotation(segment);
            bool spinning = TrajectoryMath.IsSpinning(segment);
            // A controllable ghost shows the aligned attitude (display copy, no spin).
            bool attitudeAligned = TryApplyAlignedAttitude(
                ghost, segment, traj, playbackUT, ref hasOfr, ref spinning,
                out OrbitSegment attitudeSegment, out GhostCoastPlacement coast);
            var (unturnedRot, _) = ParsekFlight.ComputeOrbitalRotation(
                attitudeSegment,
                cp.Orbit,
                activeLoopTurnBack.OrbitUT(playbackUT),
                cp.Velocity,
                planetTurn.Unapply(orbitBody.position, cp.PlacedPos),
                orbitBody.position,
                planetTurn.Active
                    ? TrajectoryMath.PureMultiply(TrajectoryMath.PureInverse(planetTurn.Rotation), ghost.transform.rotation)
                    : ghost.transform.rotation,
                cp.CacheKey,
                hasOfr,
                spinning);
            Quaternion ghostRot = planetTurn.ApplyRotation(unturnedRot);

            // As PositionGhostFromOrbit: the centre of mass stays on the orbit whichever way the ship is turned.
            Vector3 massCentre = Vector3.zero, massArm = Vector3.zero, massShift = Vector3.zero;
            bool hasMassCentre = !cp.TerrainClamped && TryOrbitMassCentre(OrbitJoinOf(traj), segment, cp.CacheKey, cp.Orbit,
                orbitBody, cp.RawOrbitPos, playbackUT, activeLoopTurnBack.OrbitUT(playbackUT), out massCentre, out massArm);
            if (hasMassCentre)
            {
                massArm = planetTurn.ApplyVector(massArm);
                massShift = GhostMassCentre.Shift(massCentre, massArm, ghostRot, ghostRot);
            }
            Vector3d drawnPos = cp.PlacedPos + massShift;
            ghost.transform.position = drawnPos;
            NoteGhostPositioned(ghost);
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
                    + " cacheKey=" + cp.CacheKey.ToString(CultureInfo.InvariantCulture)
                    + " checkpointIdx=" + cp.CheckpointIdx.ToString(CultureInfo.InvariantCulture)
                    + " segmentUT=[" + segment.startUT.ToString("F3", CultureInfo.InvariantCulture)
                    + "," + segment.endUT.ToString("F3", CultureInfo.InvariantCulture) + "]"
                    + " rawWorld=" + GhostRenderTrace.FormatVector3d(cp.RawOrbitPos)
                    + " turnSeconds=" + cp.Turn.Seconds.ToString("F3", CultureInfo.InvariantCulture)
                    + " terrainClamp=" + (cp.TerrainClamped ? "true" : "false")
                    + " anchorCorrectionHit=" + (cp.HasAnchorEps ? "true" : "false")
                    + " anchorCorrectionReason=" + cp.AnchorCorrectionReason
                    + " anchorEps=" + GhostRenderTrace.FormatVector3d(cp.AnchorEps)
                    + " final=" + GhostRenderTrace.FormatVector3d(ghost.transform.position)
                    + " rot=" + GhostRenderTrace.FormatQuaternion(ghost.transform.rotation));
            }

            LogCoastExtraLap(recordingId, playbackUT, cp.Orbit, cp.Alt, cp.PlacedPos);
            if (planetTurn.Active)
            {
                RegisterBodyFixedPoseEntry(ghost, orbitBody, drawnPos, recordingId, playbackUT,
                    attitudeAligned, coast, hasMassCentre, massCentre, massShift);
            }
            else
            {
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
                    latBefore = cp.Lat,
                    lonBefore = cp.Lon,
                    altBefore = cp.Alt,
                    latAfter = cp.Lat,
                    lonAfter = cp.Lon,
                    altAfter = cp.Alt,
                    t = 0f,
                    pointUT = playbackUT,
                    interpolatedRot = pointRot,
                    orbitCacheKey = cp.CacheKey,
                    orbit = cp.Orbit,
                    orbitUT = playbackUT,
                    orbitLeadSeconds = activeLoopTurnBack.CoastLeadSeconds,
                    orbitFrameRot = attitudeSegment.orbitalFrameRotation,
                    hasOrbitFrameRot = hasOfr,
                    orbitBody = orbitBody,
                    orbitAngularVelocity = attitudeSegment.angularVelocity,
                    isSpinning = spinning,
                    orbitSegmentStartUT = segment.startUT,
                    attitudeAligned = attitudeAligned,
                    coast = coast,
                    hasMassCentre = hasMassCentre,
                    massCentre = massCentre,
                    massArm = massArm,
                    placedMassShift = massShift,
                    // Section 7.7 anchor lookup keys for the LateUpdate re-apply,
                    // so a FloatingOrigin shift keeps the anchor correction.
                    anchorRecordingId = recordingId,
                    anchorSectionIndex = sectionIdx,
                });
            }

            // The surface velocity of a turned placement is the unturned one turned with it (a
            // rigid turn about the spin axis commutes with the rotating-frame term), as
            // SetOrbitTailInterpolated reads a turned orbit tail.
            interpResult = new InterpolationResult(
                (Vector3)cp.Velocity,
                segment.bodyName,
                cp.Alt).WithSurfaceVelocity(
                    planetTurn.ApplyVector(GhostSurfaceVelocity.FromOrbitVelocity(
                        cp.Velocity, orbitBody.getRFrmVel(planetTurn.Unapply(orbitBody.position, cp.PointPos)))),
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
