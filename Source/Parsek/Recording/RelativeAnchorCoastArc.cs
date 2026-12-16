using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// Which line a RELATIVE section's offsets were measured from. A live anchor was on its orbit
    /// when the offsets were taken, so playback has to put the anchor on its coast arc. A ghost
    /// anchor (a Re-Fly beside a replayed vessel) was resolved by the recorder on the straight
    /// line between its samples, so the dip of that line is already inside the stored offsets and
    /// the arc would add it a second time. The section's own body-fixed shadow says which one it
    /// was: anchor plus offset lands on the shadow for the right line only.
    /// </summary>
    internal static class RelativeAnchorCoastArc
    {
        private const string Tag = "RelativeAnchorResolver";
        // Samples where the two lines are closer than this say nothing.
        internal const double MinEvidenceMeters = 0.1;
        private const int MaxProbedSamples = 64;

        private sealed class Verdict
        {
            internal int FrameCount;
            internal bool StraightLine;
        }

        private static readonly ConditionalWeakTable<List<TrajectoryPoint>, Verdict> verdicts =
            new ConditionalWeakTable<List<TrajectoryPoint>, Verdict>();

        /// <summary>
        /// The context to resolve <paramref name="section"/>'s anchor with:
        /// <paramref name="context"/> itself, or the same without the arc when the section's
        /// offsets were measured from the straight line. Measured once per section.
        /// </summary>
        internal static RelativeAnchorResolverContext ContextForSection(
            RelativeAnchorResolverContext context, TrackSection section)
        {
            if (context.CoastArcBodies == null || context.IsCoastArcProbe
                || section.referenceFrame != ReferenceFrame.Relative
                || string.IsNullOrWhiteSpace(section.anchorRecordingId)
                || section.frames == null || section.frames.Count == 0
                || section.bodyFixedFrames == null || section.bodyFixedFrames.Count == 0
                // An anchor within recording range of a vessel inside an atmosphere or on the
                // ground is no coasting one.
                || (section.environment != SegmentEnvironment.ExoBallistic
                    && section.environment != SegmentEnvironment.ExoPropulsive
                    && section.environment != SegmentEnvironment.Approach))
                return context;

            // A section still being recorded grows; a verdict holds until it has doubled.
            if (!verdicts.TryGetValue(section.frames, out Verdict verdict)
                || section.frames.Count >= verdict.FrameCount * 2
                || section.frames.Count < verdict.FrameCount)
            {
                verdict = new Verdict
                {
                    FrameCount = section.frames.Count,
                    StraightLine = WasMeasuredFromStraightLine(context, section),
                };
                verdicts.Remove(section.frames);
                verdicts.Add(section.frames, verdict);
            }
            return verdict.StraightLine ? context.WithoutCoastArc() : context;
        }

        private static bool WasMeasuredFromStraightLine(RelativeAnchorResolverContext context, TrackSection section)
        {
            RelativeAnchorResolverContext arcContext = context.ForCoastArcProbe(withArc: true);
            RelativeAnchorResolverContext lineContext = context.ForCoastArcProbe(withArc: false);
            string anchorRecordingId = section.anchorRecordingId.Trim();
            int count = Math.Min(section.frames.Count, section.bodyFixedFrames.Count);
            int stride = Math.Max(1, (count + MaxProbedSamples - 1) / MaxProbedSamples);
            int evidence = 0;
            double arcMiss = 0.0;
            double lineMiss = 0.0;
            for (int i = 0; i < count; i += stride)
            {
                TrajectoryPoint offset = section.frames[i];
                TrajectoryPoint shadow = section.bodyFixedFrames[i];
                if (Math.Abs(offset.ut - shadow.ut) > 1e-6
                    || !TryResolve(arcContext, anchorRecordingId, offset.ut, out AnchorPose arc)
                    || !TryResolve(lineContext, anchorRecordingId, offset.ut, out AnchorPose line)
                    || !((arc.WorldPos - line.WorldPos).magnitude > MinEvidenceMeters))
                    continue;
                Vector3d drawn = context.AbsoluteWorldPositionResolver(shadow);
                double arcError = (Compose(arc, offset) - drawn).magnitude;
                double lineError = (Compose(line, offset) - drawn).magnitude;
                if (double.IsNaN(arcError) || double.IsNaN(lineError))
                    continue;
                evidence++;
                arcMiss += arcError;
                lineMiss += lineError;
            }

            bool straightLine = evidence > 0 && lineMiss < arcMiss;
            if (evidence > 0)
                ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                    "coast arc anchor line: focusRecordingId={0} anchorRecordingId={1} sectionStartUT={2:F2} " +
                    "measuredFrom={3} samples={4} meanMissArcM={5:F3} meanMissLineM={6:F3}",
                    context.FocusRecordingId ?? "(none)", anchorRecordingId, section.startUT,
                    straightLine ? "line" : "arc", evidence, arcMiss / evidence, lineMiss / evidence));
            return straightLine;
        }

        private static bool TryResolve(RelativeAnchorResolverContext context, string anchorRecordingId, double ut,
            out AnchorPose pose)
        {
            return RelativeAnchorResolver.TryResolveAnchorPose(context, anchorRecordingId, ut,
                new HashSet<string>(StringComparer.Ordinal), out pose, out _);
        }

        private static Vector3d Compose(AnchorPose anchor, TrajectoryPoint offset)
        {
            return TrajectoryMath.ResolveRelativePlaybackPosition(
                anchor.WorldPos, anchor.WorldRotation, offset.latitude, offset.longitude, offset.altitude);
        }
    }
}
