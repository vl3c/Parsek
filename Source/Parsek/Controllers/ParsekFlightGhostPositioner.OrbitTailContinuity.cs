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
            GhostPlaybackLogic.TailPlanetTurn planetTurn = default(GhostPlaybackLogic.TailPlanetTurn))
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
                        traj, out Vector3d anchorWorld, out double resolvedAnchorUT, out anchorSource))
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
                rawOffset = anchorWorld - orbitAtAnchor;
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

            weightedOffset = rawOffset * weight;
            if (!ParsekFlight.IsFiniteVector3d(weightedOffset))
                return false;

            double rawMeters = rawOffset.magnitude;
            if (rawMeters <= 0.01)
                return false;

            ParsekLog.VerboseRateLimited(
                "Playback",
                "orbit-tail-continuity|" + (traj.RecordingId ?? "<no-rec>"),
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Predicted orbit-tail continuity: rec={0} vessel=\"{1}\" playbackUT={2:F3} anchorUT={3:F3} segmentUT=[{4:F3},{5:F3}] source={6} rawOffset={7} rawMeters={8:F2} weight={9:F3} blendSeconds={10:F3} appliedOffset={11}",
                    ParsekFlightPlaybackLane.ShortRecordingId(traj.RecordingId),
                    traj.VesselName ?? "?",
                    playbackUT,
                    anchorUT,
                    segment.startUT,
                    segment.endUT,
                    anchorSource ?? "<none>",
                    GhostRenderTrace.FormatVector3d(rawOffset),
                    rawMeters,
                    weight,
                    blendSeconds,
                    GhostRenderTrace.FormatVector3d(weightedOffset)
                    + " cache=" + (!useCache ? "off" : cacheHit ? "hit" : "miss")),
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

        private bool TryResolvePredictedOrbitTailContinuityAnchorWorldPosition(
            IPlaybackTrajectory traj,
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
                            out _))
                    {
                        int absoluteCachedIndex = 0;
                        if (TryResolvePointWorldPosition(
                                bodyFixedFrames,
                                ref absoluteCachedIndex,
                                anchorUT,
                                out anchorWorld))
                        {
                            source = "absolute-section";
                            anchorWorld = TurnContinuityAnchorBack(lastPoint.bodyName, anchorWorld);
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
                anchorWorld = TurnContinuityAnchorBack(lastPoint.bodyName, anchorWorld);
                return true;
            }

            return false;
        }

        /// <summary>
        /// A loop's body-fixed continuity anchor, turned like the recorded stretch it ends
        /// (ResolveBodyFixedShiftSeconds: the replay offset on an orbit-only body, else the phasing
        /// knob's shift, which the ground-ending tail turn carries too), so the offset it measures
        /// against the conic is the original flight's. Identity outside a loop and, without a
        /// retimed coast, on every other body.
        /// </summary>
        private Vector3d TurnContinuityAnchorBack(string bodyName, Vector3d anchorWorld)
        {
            if (!activeLoopTurnBack.IsActive)
                return anchorWorld;
            CelestialBody body = FindBodyByNameOrNull(FlightGlobals.Bodies, bodyName);
            double shift = ResolveBodyFixedShiftSeconds(body);
            if (shift == 0.0
                || !GhostPlaybackLogic.TryResolveTailPlanetTurn(body, shift, out GhostPlaybackLogic.TailPlanetTurn turn))
                return anchorWorld;
            return turn.Apply(body.position, anchorWorld);
        }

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
