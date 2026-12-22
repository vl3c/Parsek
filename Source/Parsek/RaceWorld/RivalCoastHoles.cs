using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// What a rival flight does over its unrecorded holes (the gaps between two track sections that
    /// <see cref="UnrecordedCoastBridge.Scan"/> lists). An own ghost gets a bridge conic there from
    /// <see cref="CoastBridgePlayback"/>, which serves a <c>Recording</c> only, and falls back to the
    /// straight line between the two samples around the hole when no conic fits. A rival flight gets
    /// the same conic as an ordinary orbit segment. Where no conic fits, the line is kept only when it
    /// is proven to stay out of the body; otherwise that stretch is not drawn, so a rival is never
    /// seen flying through a planet. Pure: bodies come through the delegate.
    /// </summary>
    internal static class RivalCoastHoles
    {
        /// <summary>
        /// How far below both the surface sphere and the lower of its two ends a straight line may
        /// dip and still be drawn. A craft resting on the ground, or one that drove some kilometres
        /// between two samples, dips by metres to tens of metres (distance squared over eight radii)
        /// and must stay visible; a line across an orbit dips by tens of kilometres or more.
        /// </summary>
        internal const double MaxLineDipMeters = 1000.0;

        // Both ends of a line are turned into places, each with four sines and cosines.
        private const int LineUnits = 10;

        internal struct Result
        {
            public int HoleCount;
            public List<OrbitSegment> Bridges;
            public List<RivalUtWindow> NotDrawn;
        }

        /// <param name="points">In order of time, as every loaded flat list is.</param>
        /// <param name="budget">Null where the content is this install's own.</param>
        internal static Result Resolve(
            List<TrackSection> sections, List<OrbitSegment> recordedSegments, List<TrajectoryPoint> points,
            Func<string, UnrecordedCoastBridge.BridgeBody?> bodies, RivalWorkBudget budget = null)
        {
            var spans = new List<RivalUtWindow>(sections.Count + (recordedSegments?.Count ?? 0));
            for (int i = 0; i < sections.Count; i++)
                spans.Add(new RivalUtWindow { StartUT = sections[i].startUT, EndUT = sections[i].endUT });
            for (int i = 0; recordedSegments != null && i < recordedSegments.Count; i++)
                spans.Add(new RivalUtWindow { StartUT = recordedSegments[i].startUT, EndUT = recordedSegments[i].endUT });
            var cover = new RivalSpanCover(spans);

            // The sections beside a hole end and start at its two ends, so neither reaches into it.
            List<UnrecordedCoastBridge.HoleResult> holes =
                UnrecordedCoastBridge.Scan(sections, recordedSegments, bodies, cover.Overlaps);
            var result = new Result
            {
                HoleCount = holes.Count,
                Bridges = new List<OrbitSegment>(),
                NotDrawn = new List<RivalUtWindow>()
            };
            var open = new List<RivalUtWindow>();
            for (int i = 0; i < holes.Count; i++)
            {
                if (holes[i].Built)
                    result.Bridges.Add(holes[i].Segment);
                else
                    open.Add(new RivalUtWindow { StartUT = holes[i].StartUT, EndUT = holes[i].EndUT });
            }
            // Sections out of order leave holes that repeat and overlap; joined, a stretch is looked at
            // once. Two that touch have a sample of the section between them where they meet.
            open = RivalSpanCover.SortAndMerge(open, joinTouching: false);
            for (int i = 0; i < open.Count; i++)
                AddUndrawable(open[i], cover, points, bodies, result.NotDrawn, budget);
            return result;
        }

        // Every straight line the flat points would draw inside the hole, less what a recorded
        // segment or another section places there.
        private static void AddUndrawable(
            RivalUtWindow hole, RivalSpanCover cover, List<TrajectoryPoint> points,
            Func<string, UnrecordedCoastBridge.BridgeBody?> bodies, List<RivalUtWindow> notDrawn, RivalWorkBudget budget)
        {
            for (int i = Math.Max(1, FirstAfter(points, hole.StartUT)); i < points.Count && points[i - 1].ut < hole.EndUT; i++)
            {
                budget?.Charge(LineUnits);
                TrajectoryPoint a = points[i - 1];
                TrajectoryPoint b = points[i];
                if (LineStaysOutOfBody(a, b, bodies))
                    continue;
                cover.AddOpenParts(
                    new RivalUtWindow
                    {
                        StartUT = Math.Max(a.ut, hole.StartUT),
                        EndUT = Math.Min(b.ut, hole.EndUT)
                    },
                    notDrawn, budget);
            }
        }

        private static int FirstAfter(List<TrajectoryPoint> points, double ut)
        {
            int low = 0;
            int high = points.Count;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (points[middle].ut > ut)
                    high = middle;
                else
                    low = middle + 1;
            }
            return low;
        }

        // The line is drawn between the two samples' body-fixed places, so its nearest approach to
        // the body's centre is that of a straight segment in body-fixed axes. False when it cannot
        // be measured: two bodies, or a body this install does not have.
        internal static bool LineStaysOutOfBody(
            TrajectoryPoint a, TrajectoryPoint b, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies)
        {
            if (string.IsNullOrEmpty(a.bodyName) || !string.Equals(a.bodyName, b.bodyName, StringComparison.Ordinal))
                return false;
            UnrecordedCoastBridge.BridgeBody? body = bodies != null ? bodies(a.bodyName) : null;
            if (!body.HasValue)
                return false;
            double radius = body.Value.Rotation.Radius;
            Vector3d from = UnrecordedCoastBridge.SurfaceYup(a.latitude, a.longitude, a.altitude, radius);
            Vector3d to = UnrecordedCoastBridge.SurfaceYup(b.latitude, b.longitude, b.altitude, radius);
            Vector3d along = to - from;
            double lengthSquared = Vector3d.Dot(along, along);
            double t = lengthSquared > 0.0
                ? Math.Max(0.0, Math.Min(1.0, -Vector3d.Dot(from, along) / lengthSquared))
                : 0.0;
            double nearest = (from + along * t).magnitude;
            double reference = Math.Min(radius, Math.Min(from.magnitude, to.magnitude));
            return nearest >= reference - MaxLineDipMeters;
        }
    }
}
