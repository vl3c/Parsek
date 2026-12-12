using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    internal static partial class SessionMerger
    {
        // A body-fixed step between two head samples (or from the last head sample to the
        // first section frame) may move at most this factor times the faster endpoint's
        // speed times the elapsed time, plus HeadStepSlackMeters.
        private const double HeadStepSpeedFactor = 1.5;
        private const double HeadStepSlackMeters = 100.0;
        // A step whose allowance exceeds this proves nothing about the frame (a long gap at
        // speed), so the head is refused rather than trusted.
        private const double HeadStepMaxAllowanceMeters = 20000.0;
        private const double HeadUtTolerance = 1e-6;
        // The head takes the first section's environment label. A surface label is only
        // trusted for a head that stayed on the surface: a stationary label refuses a head
        // that moved faster than a placement settle, and any surface label refuses a head
        // whose altitude strays far from the first frame's (a flight that landed later).
        private const double HeadStationaryMaxSpeed = 5.0;
        private const double HeadSurfaceMaxAltitudeSpreadMeters = 200.0;

        /// <summary>
        /// Flat points that lie strictly before the first resolved TrackSection and that no
        /// section carries: the head a background recording loses when a save writes its
        /// flat samples while the background recorder still holds their sections in its own
        /// state, and a load then restores the sectionless flat list (todo
        /// MERGE-DROPS-FLAT-HEAD-BEFORE-FIRST-SECTION). The merge rebuilds the flat list from
        /// the sections, so without this the head is gone.
        ///
        /// <para>Recovers the head as its own Absolute section (so every section reader,
        /// the optimizer's flat rebuilds included, keeps it) only when its frame is
        /// unambiguous: a flat sample written during a Relative section is an anchor-local
        /// metre offset, and with its section lost nothing tells it from lat/lon/alt. So the
        /// recording must not be parent-anchored and must have no Relative section, the
        /// first section must be an Absolute section with frames, and the head plus that
        /// section's first frame must form one body-fixed continuous chain (each step within
        /// what the samples' own speeds allow). Any doubt refuses, which keeps today's
        /// behavior (the head is dropped). The section takes the first section's environment
        /// and source, so it adds no environment boundary the optimizer could cut at, and it
        /// ends where the first section starts. Pure.</para>
        /// </summary>
        internal static bool TryBuildFlatHeadSection(
            Recording source,
            List<TrackSection> sourceSections,
            List<TrackSection> resolvedSections,
            out TrackSection headSection,
            out double junctionMeters,
            out string reason)
        {
            headSection = default(TrackSection);
            junctionMeters = double.NaN;
            reason = null;

            if (source?.Points == null || source.Points.Count == 0)
            {
                reason = "no-flat-points";
                return false;
            }
            if (resolvedSections == null || resolvedSections.Count == 0)
            {
                reason = "no-sections";
                return false;
            }

            TrackSection first = resolvedSections[0];
            if (first.referenceFrame != ReferenceFrame.Absolute
                || first.frames == null
                || first.frames.Count == 0
                || first.source == TrackSectionSource.Predicted)
            {
                reason = "first-section-not-absolute-frames";
                return false;
            }

            double cutoffUT = Math.Min(first.startUT, first.frames[0].ut);
            int headCount = 0;
            while (headCount < source.Points.Count
                && source.Points[headCount].ut < cutoffUT - HeadUtTolerance)
            {
                headCount++;
            }
            if (headCount == 0)
            {
                reason = "no-head";
                return false;
            }

            if (!string.IsNullOrEmpty(source.ParentAnchorRecordingId))
            {
                reason = "parent-anchored";
                return false;
            }
            if (HasRelativeSection(sourceSections) || HasRelativeSection(resolvedSections))
            {
                reason = "relative-section-present";
                return false;
            }

            for (int i = 0; i < headCount; i++)
            {
                TrajectoryPoint p = source.Points[i];
                if (!IsFinite(p.ut) || !IsFinite(p.latitude) || !IsFinite(p.longitude)
                    || !IsFinite(p.altitude) || Math.Abs(p.latitude) > 90.0
                    || string.IsNullOrEmpty(p.bodyName))
                {
                    reason = "head-point-invalid";
                    return false;
                }
                if (i > 0 && p.ut < source.Points[i - 1].ut)
                {
                    reason = "head-not-monotonic";
                    return false;
                }
                if (i > 0 && !HeadStepIsContinuous(source.Points[i - 1], p, out _, out string stepReason))
                {
                    reason = stepReason;
                    return false;
                }
            }

            if (!HeadFitsSurfaceLabel(source.Points, headCount, first, out string labelReason))
            {
                reason = labelReason;
                return false;
            }

            TrajectoryPoint lastHead = source.Points[headCount - 1];
            if (!HeadStepIsContinuous(lastHead, first.frames[0], out junctionMeters, out string junctionReason))
            {
                reason = "junction-" + junctionReason;
                return false;
            }

            var frames = new List<TrajectoryPoint>(headCount);
            float minAlt = float.NaN;
            float maxAlt = float.NaN;
            for (int i = 0; i < headCount; i++)
            {
                TrajectoryPoint p = source.Points[i];
                frames.Add(p);
                float alt = (float)p.altitude;
                if (float.IsNaN(minAlt) || alt < minAlt) minAlt = alt;
                if (float.IsNaN(maxAlt) || alt > maxAlt) maxAlt = alt;
            }

            double startUT = frames[0].ut;
            double sampleSpan = frames[frames.Count - 1].ut - startUT;
            headSection = new TrackSection
            {
                environment = first.environment,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = startUT,
                endUT = cutoffUT,
                source = first.source,
                anchorVesselId = 0u,
                anchorRecordingId = null,
                frames = frames,
                bodyFixedFrames = null,
                checkpoints = new List<OrbitSegment>(),
                sampleRateHz = frames.Count > 1 && sampleSpan > 0.0
                    ? (float)((frames.Count - 1) / sampleSpan)
                    : 0f,
                boundaryDiscontinuityMeters = 0f,
                minAltitude = minAlt,
                maxAltitude = maxAlt,
                isBoundarySeam = false,
            };
            reason = "recovered";
            return true;
        }

        /// <summary>
        /// Inserts the recovered head section (see <see cref="TryBuildFlatHeadSection"/>) at
        /// the front of the merged sections, and of the pre-heal copy when one exists, and
        /// logs the outcome. Returns true when a head was recovered.
        /// </summary>
        private static bool TryRecoverFlatHeadSection(
            string recId,
            Recording source,
            List<TrackSection> mergedSections,
            List<TrackSection> preHealMergedSections)
        {
            var ic = CultureInfo.InvariantCulture;
            if (!TryBuildFlatHeadSection(
                    source,
                    source?.TrackSections,
                    mergedSections,
                    out TrackSection head,
                    out double junctionMeters,
                    out string reason))
            {
                if (reason != "no-head" && reason != "no-sections" && reason != "no-flat-points")
                {
                    ParsekLog.Verbose(Tag,
                        $"MergeTree: flat head kept out recording='{recId}' " +
                        $"vessel='{source?.VesselName}' reason={reason}");
                }
                return false;
            }

            mergedSections.Insert(0, head);
            if (preHealMergedSections != null)
            {
                TrackSection clone = head;
                clone.frames = new List<TrajectoryPoint>(head.frames);
                clone.checkpoints = new List<OrbitSegment>();
                preHealMergedSections.Insert(0, clone);
            }

            ParsekLog.Info(Tag,
                $"MergeTree: recovered flat head as section recording='{recId}' " +
                $"vessel='{source.VesselName}' points={head.frames.Count} " +
                $"headStartUT={head.startUT.ToString("F2", ic)} " +
                $"firstSectionStartUT={head.endUT.ToString("F2", ic)} " +
                $"junction={junctionMeters.ToString("F2", ic)}m " +
                $"env={head.environment} source={head.source}");
            return true;
        }

        private static bool HasRelativeSection(List<TrackSection> sections)
        {
            if (sections == null)
                return false;
            for (int i = 0; i < sections.Count; i++)
            {
                if (sections[i].referenceFrame == ReferenceFrame.Relative)
                    return true;
            }
            return false;
        }

        // One body-fixed step of the head chain: same body, and no farther than the
        // samples' own speeds allow over the elapsed time.
        private static bool HeadStepIsContinuous(
            TrajectoryPoint a, TrajectoryPoint b, out double meters, out string reason)
        {
            meters = BodyFixedDistanceMeters(a, b);
            reason = null;
            if (!string.Equals(a.bodyName, b.bodyName, StringComparison.Ordinal))
            {
                reason = "body-change";
                return false;
            }
            if (!IsFinite(meters))
            {
                reason = "unmeasurable";
                return false;
            }

            double dt = Math.Max(0.0, b.ut - a.ut);
            double speed = Math.Max(SpeedOf(a), SpeedOf(b));
            if (!IsFinite(speed))
            {
                reason = "unmeasurable";
                return false;
            }
            double allowance = HeadStepSpeedFactor * speed * dt + HeadStepSlackMeters;
            if (allowance > HeadStepMaxAllowanceMeters)
            {
                reason = "step-unmeasurable";
                return false;
            }
            if (meters > allowance)
            {
                reason = "discontinuous";
                return false;
            }
            return true;
        }

        internal static bool HeadFitsSurfaceLabel(
            List<TrajectoryPoint> points, int headCount, TrackSection first, out string reason)
        {
            reason = null;
            bool stationary = first.environment == SegmentEnvironment.SurfaceStationary;
            if (!stationary && first.environment != SegmentEnvironment.SurfaceMobile)
                return true;
            double firstAlt = first.frames[0].altitude;
            for (int i = 0; i < headCount; i++)
            {
                TrajectoryPoint p = points[i];
                if (stationary && SpeedOf(p) > HeadStationaryMaxSpeed)
                {
                    reason = "surface-label-head-moving";
                    return false;
                }
                if (Math.Abs(p.altitude - firstAlt) > HeadSurfaceMaxAltitudeSpreadMeters)
                {
                    reason = "surface-label-head-altitude";
                    return false;
                }
            }
            return true;
        }

        private static double SpeedOf(TrajectoryPoint p)
        {
            double x = p.velocity.x, y = p.velocity.y, z = p.velocity.z;
            return Math.Sqrt(x * x + y * y + z * z);
        }
    }
}
