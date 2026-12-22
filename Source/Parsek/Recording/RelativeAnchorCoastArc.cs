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
        // An anchor that does not resolve gives no answer to keep. The section is asked again after
        // this many calls, then after twice as many each time up to the maximum, and at once when a
        // caller's own resolve gets through (AnswerChanged).
        internal const int FirstRetryCalls = 64;
        internal const int MaxRetryCalls = 4096;

        private sealed class Verdict
        {
            internal int FrameCount;
            internal bool StraightLine;
            // False while no sample gave evidence and some did not resolve.
            internal bool Settled;
            internal int RetryCalls;
            internal int CallsToRetry;
            // The last caller's own resolve failed while the question was open.
            internal bool CallerMissed;
        }

        private static readonly ConditionalWeakTable<List<TrajectoryPoint>, Verdict> verdicts =
            new ConditionalWeakTable<List<TrajectoryPoint>, Verdict>();

        /// <summary>
        /// The context to resolve <paramref name="section"/>'s anchor with:
        /// <paramref name="context"/> itself, or the same without the arc when the section's
        /// offsets were measured from the straight line. Measured once per section, or again later
        /// (<see cref="FirstRetryCalls"/>) while the anchor cannot be resolved.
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

            if (!verdicts.TryGetValue(section.frames, out Verdict verdict))
            {
                verdict = new Verdict();
                verdicts.Add(section.frames, verdict);
            }
            // A section still being recorded grows; a verdict holds until it has doubled.
            if (section.frames.Count >= verdict.FrameCount * 2 || section.frames.Count < verdict.FrameCount)
            {
                verdict.FrameCount = section.frames.Count;
                verdict.RetryCalls = FirstRetryCalls;
                Measure(context, section, verdict);
            }
            else if (!verdict.Settled && --verdict.CallsToRetry <= 0)
            {
                verdict.RetryCalls = Math.Min(verdict.RetryCalls * 2, MaxRetryCalls);
                Measure(context, section, verdict);
            }
            return verdict.StraightLine ? context.WithoutCoastArc() : context;
        }

        /// <summary>
        /// Reports the caller's own resolve of <paramref name="section"/>'s anchor, made with
        /// <see cref="ContextForSection"/>'s answer to <paramref name="context"/>. The first one to
        /// get through after a miss measures an open question at once. True when that says the
        /// straight line: the caller has to resolve again with <paramref name="settled"/>, or it
        /// would draw one frame on the other line than everyone after it.
        /// </summary>
        internal static bool AnswerChanged(RelativeAnchorResolverContext context, TrackSection section,
            bool resolved, out RelativeAnchorResolverContext settled)
        {
            settled = context;
            if (context.CoastArcBodies == null || context.IsCoastArcProbe || section.frames == null
                || !verdicts.TryGetValue(section.frames, out Verdict verdict) || verdict.Settled)
                return false;
            bool missed = verdict.CallerMissed;
            verdict.CallerMissed = !resolved;
            if (!resolved || !missed)
                return false;
            Measure(context, section, verdict);
            if (!verdict.StraightLine)
                return false;
            settled = context.WithoutCoastArc();
            return true;
        }

        private static void Measure(RelativeAnchorResolverContext context, TrackSection section, Verdict verdict)
        {
            RelativeAnchorResolverContext arcContext = context.ForCoastArcProbe(withArc: true);
            RelativeAnchorResolverContext lineContext = context.ForCoastArcProbe(withArc: false);
            string anchorRecordingId = section.anchorRecordingId.Trim();
            int count = Math.Min(section.frames.Count, section.bodyFixedFrames.Count);
            int stride = Math.Max(1, (count + MaxProbedSamples - 1) / MaxProbedSamples);
            var visited = new HashSet<string>(StringComparer.Ordinal);
            int evidence = 0;
            int unresolved = 0;
            double arcMiss = 0.0;
            double lineMiss = 0.0;
            for (int i = 0; i < count; i += stride)
            {
                TrajectoryPoint offset = section.frames[i];
                TrajectoryPoint shadow = section.bodyFixedFrames[i];
                if (Math.Abs(offset.ut - shadow.ut) > 1e-6)
                    continue;
                if (!TryResolve(arcContext, anchorRecordingId, offset.ut, visited, out AnchorPose arc)
                    || !TryResolve(lineContext, anchorRecordingId, offset.ut, visited, out AnchorPose line))
                {
                    unresolved++;
                    continue;
                }
                if (!((arc.WorldPos - line.WorldPos).magnitude > MinEvidenceMeters))
                    continue;
                Vector3d drawn = context.AbsoluteWorldPositionResolver(shadow);
                double arcError = (Compose(arc, offset) - drawn).magnitude;
                double lineError = (Compose(line, offset) - drawn).magnitude;
                if (double.IsNaN(arcError) || double.IsNaN(lineError))
                {
                    unresolved++;
                    continue;
                }
                evidence++;
                arcMiss += arcError;
                lineMiss += lineError;
            }

            bool straightLine = evidence > 0 && lineMiss < arcMiss;
            verdict.StraightLine = straightLine;
            verdict.Settled = evidence > 0 || unresolved == 0;
            verdict.CallsToRetry = verdict.RetryCalls;
            if (!verdict.Settled)
                ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                    "coast arc anchor line not known yet: focusRecordingId={0} anchorRecordingId={1} " +
                    "sectionStartUT={2:F2} unresolved={3} retryAfterCalls={4}",
                    context.FocusRecordingId ?? "(none)", anchorRecordingId, section.startUT,
                    unresolved, verdict.RetryCalls));
            else if (evidence > 0)
                ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                    "coast arc anchor line: focusRecordingId={0} anchorRecordingId={1} sectionStartUT={2:F2} " +
                    "measuredFrom={3} samples={4} meanMissArcM={5:F3} meanMissLineM={6:F3}",
                    context.FocusRecordingId ?? "(none)", anchorRecordingId, section.startUT,
                    straightLine ? "line" : "arc", evidence, arcMiss / evidence, lineMiss / evidence));
        }

        private static bool TryResolve(RelativeAnchorResolverContext context, string anchorRecordingId, double ut,
            HashSet<string> visited, out AnchorPose pose)
        {
            visited.Clear();
            return RelativeAnchorResolver.TryResolveAnchorPose(context, anchorRecordingId, ut,
                visited, out pose, out _);
        }

        private static Vector3d Compose(AnchorPose anchor, TrajectoryPoint offset)
        {
            return TrajectoryMath.ResolveRelativePlaybackPosition(
                anchor.WorldPos, anchor.WorldRotation, offset.latitude, offset.longitude, offset.altitude);
        }
    }
}
