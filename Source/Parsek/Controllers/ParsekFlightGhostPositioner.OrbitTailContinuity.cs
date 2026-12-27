using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // The predicted orbit tail continuity offset.
    internal sealed partial class ParsekFlightGhostPositioner
    {
        private bool TryResolvePredictedOrbitTailContinuityOffset(
            IPlaybackTrajectory traj,
            OrbitSegment segment,
            Orbit orbit,
            double playbackUT,
            out Vector3d weightedOffset,
            out Vector3d rawOffset,
            out double weight,
            out double anchorUT,
            out double blendSeconds,
            out string anchorSource,
            bool useCache = true,
            GhostPlaybackLogic.TailPlanetTurn planetTurn = default(GhostPlaybackLogic.TailPlanetTurn),
            Vector3d orbitJoin = default(Vector3d),
            LoopTurnBack turnBack = default(LoopTurnBack))
        {
            weightedOffset = Vector3d.zero;
            rawOffset = Vector3d.zero;
            weight = 0.0;
            anchorUT = double.NaN;
            blendSeconds = double.NaN;
            anchorSource = null;

            if (!ShouldApplyPredictedOrbitTailContinuity(traj, segment, playbackUT))
                return false;

            anchorUT = traj.Points[traj.Points.Count - 1].ut;
            blendSeconds = GhostPlaybackEngine.ResolvePredictedOrbitTailContinuityBlendSeconds(
                anchorUT, segment.startUT);
            weight = GhostPlaybackEngine.ResolvePredictedOrbitTailContinuityWeight(
                anchorUT, playbackUT, blendSeconds);
            if (weight <= 1e-6)
                return false;

            // A loop turns the point by the offset of each launch, so what one launch measured is not the next one's.
            useCache &= !turnBack.IsActive;
            string cacheKey = BuildPredictedOrbitTailContinuityCacheKey(traj, segment, anchorUT);
            bool cacheHit = false;
            if (useCache
                && predictedOrbitTailContinuityCache.TryGetValue(
                    cacheKey, out ParsekFlight.PredictedOrbitTailContinuityCacheEntry cacheEntry)
                && ParsekFlight.IsFiniteVector3d(cacheEntry.rawOffset))
            {
                rawOffset = cacheEntry.rawOffset;
                anchorSource = cacheEntry.anchorSource;
                cacheHit = true;
            }
            else
            {
                if (!TryResolvePredictedOrbitTailContinuityAnchorWorldPosition(
                        traj, turnBack, playbackUT, out Vector3d anchorWorld, out double resolvedAnchorUT, out anchorSource))
                {
                    return false;
                }

                if (Math.Abs(resolvedAnchorUT - anchorUT) > 1e-6)
                {
                    anchorUT = resolvedAnchorUT;
                    blendSeconds = GhostPlaybackEngine.ResolvePredictedOrbitTailContinuityBlendSeconds(
                        anchorUT, segment.startUT);
                    weight = GhostPlaybackEngine.ResolvePredictedOrbitTailContinuityWeight(
                        anchorUT, playbackUT, blendSeconds);
                    if (weight <= 1e-6)
                        return false;
                    cacheKey = BuildPredictedOrbitTailContinuityCacheKey(traj, segment, anchorUT);
                }

                // A planet-turned tail measures the offset against the conic turned the same way.
                Vector3d orbitAtAnchor = planetTurn.Apply(
                    orbit.referenceBody != null ? orbit.referenceBody.position : Vector3d.zero,
                    orbit.getPositionAtUT(anchorUT));
                // What the tail is joined by already (OrbitPointJoin) is not left to fade.
                rawOffset = anchorWorld - orbitAtAnchor - orbitJoin;
                if (!ParsekFlight.IsFiniteVector3d(rawOffset))
                    return false;

                double candidateRawMeters = rawOffset.magnitude;
                if (candidateRawMeters <= 0.01)
                    return false;

                if (useCache)
                    predictedOrbitTailContinuityCache[cacheKey] =
                        new ParsekFlight.PredictedOrbitTailContinuityCacheEntry
                        {
                            rawOffset = rawOffset,
                            anchorSource = anchorSource
                        };
            }

            if (LoopTails.JumpsTo(traj, rawOffset.magnitude))
                return false;
            weightedOffset = rawOffset * weight;
            if (!ParsekFlight.IsFiniteVector3d(weightedOffset))
                return false;

            double rawMeters = rawOffset.magnitude;
            if (rawMeters <= 0.01)
                return false;

            ParsekLog.VerboseRateLimited(
                "Playback",
                $"orbit-tail-continuity|{traj.RecordingId ?? "<no-rec>"}",
                CultureInfo.InvariantCulture,
                $"Predicted orbit-tail continuity: rec={ShortRecordingId(traj.RecordingId)} vessel=\"{traj.VesselName ?? "?"}\" playbackUT={playbackUT:F3} anchorUT={anchorUT:F3} segmentUT=[{segment.startUT:F3},{segment.endUT:F3}] source={anchorSource ?? "<none>"} rawOffset={GhostRenderTrace.FormatVector3d(rawOffset)} rawMeters={rawMeters:F2} weight={weight:F3} blendSeconds={blendSeconds:F3} appliedOffset={GhostRenderTrace.FormatVector3d(weightedOffset)} cache={(!useCache ? "off" : cacheHit ? "hit" : "miss")}",
                5.0);
            return true;
        }

        internal static string BuildPredictedOrbitTailContinuityCacheKey(
            IPlaybackTrajectory traj,
            OrbitSegment segment,
            double anchorUT)
        {
            string recordingId = traj?.RecordingId;
            if (string.IsNullOrEmpty(recordingId))
                recordingId = traj?.VesselName ?? "<no-recording-id>";

            return string.Join("|",
                recordingId,
                segment.bodyName ?? "<no-body>",
                anchorUT.ToString("R", CultureInfo.InvariantCulture),
                segment.startUT.ToString("R", CultureInfo.InvariantCulture),
                segment.endUT.ToString("R", CultureInfo.InvariantCulture),
                segment.epoch.ToString("R", CultureInfo.InvariantCulture),
                segment.semiMajorAxis.ToString("R", CultureInfo.InvariantCulture),
                segment.eccentricity.ToString("R", CultureInfo.InvariantCulture),
                segment.inclination.ToString("R", CultureInfo.InvariantCulture));
        }

        internal static bool ShouldApplyPredictedOrbitTailContinuity(
            IPlaybackTrajectory traj, OrbitSegment segment, double playbackUT)
        {
            if (traj?.Points == null || traj.Points.Count == 0)
                return false;
            if (!segment.isPredicted)
                return false;

            double lastPointUT = traj.Points[traj.Points.Count - 1].ut;
            if (playbackUT <= lastPointUT + 1e-6)
                return false;

            double blendSeconds = GhostPlaybackEngine.ResolvePredictedOrbitTailContinuityBlendSeconds(
                lastPointUT, segment.startUT);
            return playbackUT <= lastPointUT + blendSeconds + 1e-6;
        }

        /// <summary>
        /// The place in space the last recorded point was at, at its own time: its samples give a place over
        /// the ground, which <see cref="ContinuityAnchorInSpace"/> takes back to that time.
        /// </summary>
        private bool TryResolvePredictedOrbitTailContinuityAnchorWorldPosition(
            IPlaybackTrajectory traj,
            LoopTurnBack turnBack,
            double playbackUT,
            out Vector3d anchorWorld,
            out double anchorUT,
            out string source)
        {
            anchorWorld = Vector3d.zero;
            anchorUT = double.NaN;
            source = null;
            if (traj?.Points == null || traj.Points.Count == 0)
                return false;

            TrajectoryPoint lastPoint = traj.Points[traj.Points.Count - 1];
            anchorUT = lastPoint.ut;

            if (traj.TrackSections != null && traj.TrackSections.Count > 0)
            {
                int sectionIdx = TrajectoryMath.FindTrackSectionForUT(traj.TrackSections, anchorUT);
                bool exactSection = sectionIdx >= 0;
                if (sectionIdx < 0)
                    sectionIdx = FindNearestTrackSectionIndexForContinuityAnchor(
                        traj.TrackSections, anchorUT);

                if (sectionIdx >= 0 && sectionIdx < traj.TrackSections.Count)
                {
                    TrackSection section = traj.TrackSections[sectionIdx];
                    if (section.referenceFrame == ReferenceFrame.Relative)
                    {
                        if (ParsekFlight.BodyFixedPrimaryCoversPlaybackUT(
                                section, anchorUT, out _, out _))
                        {
                            int absoluteCachedIndex = 0;
                            if (TryResolvePointWorldPosition(
                                    section.bodyFixedFrames,
                                    ref absoluteCachedIndex,
                                    anchorUT,
                                    out anchorWorld))
                            {
                                source = "relative-body-fixed-primary";
                                anchorWorld = ContinuityAnchorInSpace(lastPoint.bodyName, anchorWorld, playbackUT, anchorUT,
                                    turnBack.AnchoredBodyFixedShiftFor(GhostPlaybackLogic.TurnBackAnchorKey(section), lastPoint.bodyName, anchorUT));
                                return true;
                            }
                        }

                        if (!MayAnchorContinuityOnFlatPoint(traj, section, exactSection))
                            return false;
                    }

                    if (section.referenceFrame == ReferenceFrame.Absolute
                        && ParsekFlight.TryGetAbsoluteSectionPlaybackFramesForPlayback(
                            traj.TrackSections,
                            sectionIdx,
                            out List<TrajectoryPoint> bodyFixedFrames,
                            out _,
                            anchorUT))
                    {
                        int absoluteCachedIndex = 0;
                        if (TryResolvePointWorldPosition(
                                bodyFixedFrames,
                                ref absoluteCachedIndex,
                                anchorUT,
                                out anchorWorld))
                        {
                            source = "absolute-section";
                            anchorWorld = ContinuityAnchorInSpace(lastPoint.bodyName, anchorWorld, playbackUT, anchorUT,
                                turnBack.BodyFixedShiftFor(lastPoint.bodyName));
                            return true;
                        }
                    }

                    if (exactSection && section.referenceFrame == ReferenceFrame.OrbitalCheckpoint)
                        return false;
                }
            }

            if (TryResolveTrajectoryPointWorldPosition(lastPoint, out anchorWorld))
            {
                source = "flat-point";
                anchorWorld = ContinuityAnchorInSpace(lastPoint.bodyName, anchorWorld, playbackUT, anchorUT,
                    turnBack.BodyFixedShiftFor(lastPoint.bodyName));
                return true;
            }

            return false;
        }

        /// <summary>
        /// A place over the ground as it stands in this frame, drawn at <paramref name="playbackUT"/>, taken back to where
        /// it was in space at <paramref name="anchorUT"/>: the conic is read at the point's own time, and the ground has
        /// turned since (176 m each second at Kerbin's surface), by a different amount for every ghost that asks
        /// first at another delay. A loop adds <paramref name="drawnShift"/>, the turn the recorded stretch before the
        /// tail is drawn with, so the offset it measures against the conic is the original flight's;
        /// a tilt of it is about an axis in space and is read with the ground as it stood under the point.
        /// </summary>
        private static Vector3d ContinuityAnchorInSpace(
            string bodyName, Vector3d groundWorld, double playbackUT, double anchorUT, BodyFixedTurn drawnShift)
            => TurnWorldPositionAboutBody(bodyName, SinceTheSample(drawnShift, playbackUT, anchorUT), groundWorld);

        /// <summary>The turn of <see cref="ContinuityAnchorInSpace"/>. Pure.</summary>
        internal static BodyFixedTurn SinceTheSample(BodyFixedTurn drawnShift, double playbackUT, double anchorUT)
            => drawnShift.At(anchorUT).WithSeconds(drawnShift.Seconds + (playbackUT - anchorUT));

        /// <summary>
        /// Whether the continuity offset may read the last flat point as lat/lon/alt when the
        /// nearest section is Relative and its body-fixed frames do not reach it. Inside the
        /// section the point is an anchor-local offset; past it, a parent-anchored recording's
        /// flat tail has no known frame (read as degrees it gives a planet-scale offset), so the
        /// tail starts without a blend. Pure.
        /// </summary>
        internal static bool MayAnchorContinuityOnFlatPoint(
            IPlaybackTrajectory traj, TrackSection section, bool exactSection)
        {
            if (section.referenceFrame != ReferenceFrame.Relative)
                return true;
            return !exactSection
                && !GhostPlaybackEngine.IsParentAnchoredBodyFixedPrimaryCandidate(traj);
        }

        internal static int FindNearestTrackSectionIndexForContinuityAnchor(
            List<TrackSection> trackSections, double anchorUT)
        {
            if (trackSections == null || trackSections.Count == 0)
                return -1;

            if (anchorUT < trackSections[0].startUT)
                return 0;
            for (int i = trackSections.Count - 1; i >= 0; i--)
            {
                TrackSection section = trackSections[i];
                if (anchorUT >= section.startUT - 1e-6)
                    return i;
            }
            return trackSections.Count - 1;
        }
    }
}
