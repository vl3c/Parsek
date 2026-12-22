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

        internal struct Result
        {
            public int HoleCount;
            public List<OrbitSegment> Bridges;
            public List<RivalUtWindow> NotDrawn;
        }

        internal static Result Resolve(
            List<TrackSection> sections, List<OrbitSegment> recordedSegments, List<TrajectoryPoint> points,
            Func<string, UnrecordedCoastBridge.BridgeBody?> bodies)
        {
            List<UnrecordedCoastBridge.HoleResult> holes =
                UnrecordedCoastBridge.Scan(sections, recordedSegments, bodies);
            var result = new Result
            {
                HoleCount = holes.Count,
                Bridges = new List<OrbitSegment>(),
                NotDrawn = new List<RivalUtWindow>()
            };
            for (int i = 0; i < holes.Count; i++)
            {
                if (holes[i].Built)
                    result.Bridges.Add(holes[i].Segment);
                else
                    AddUndrawable(holes[i], sections, recordedSegments, points, bodies, result.NotDrawn);
            }
            return result;
        }

        // Every straight line the flat points would draw inside the hole, less what a recorded
        // segment or another section places there.
        private static void AddUndrawable(
            UnrecordedCoastBridge.HoleResult hole, List<TrackSection> sections, List<OrbitSegment> recordedSegments,
            List<TrajectoryPoint> points, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies,
            List<RivalUtWindow> notDrawn)
        {
            for (int i = 0; i + 1 < points.Count; i++)
            {
                TrajectoryPoint a = points[i];
                TrajectoryPoint b = points[i + 1];
                if (!(b.ut > hole.StartUT) || !(a.ut < hole.EndUT) || LineStaysOutOfBody(a, b, bodies))
                    continue;
                var open = new List<RivalUtWindow>
                {
                    new RivalUtWindow
                    {
                        StartUT = Math.Max(a.ut, hole.StartUT),
                        EndUT = Math.Min(b.ut, hole.EndUT)
                    }
                };
                for (int k = 0; recordedSegments != null && k < recordedSegments.Count; k++)
                    open = Subtract(open, recordedSegments[k].startUT, recordedSegments[k].endUT);
                for (int k = 0; k < sections.Count; k++)
                    open = Subtract(open, sections[k].startUT, sections[k].endUT);
                notDrawn.AddRange(open);
            }
        }

        /// <summary>What is left of <paramref name="windows"/> outside the given span (a new list).</summary>
        internal static List<RivalUtWindow> Subtract(List<RivalUtWindow> windows, double startUT, double endUT)
        {
            var left = new List<RivalUtWindow>(windows.Count);
            for (int i = 0; i < windows.Count; i++)
            {
                RivalUtWindow w = windows[i];
                if (!(startUT < w.EndUT) || !(endUT > w.StartUT))
                {
                    left.Add(w);
                    continue;
                }
                if (startUT > w.StartUT)
                    left.Add(new RivalUtWindow { StartUT = w.StartUT, EndUT = startUT });
                if (endUT < w.EndUT)
                    left.Add(new RivalUtWindow { StartUT = endUT, EndUT = w.EndUT });
            }
            return left;
        }

        // The line is drawn between the two samples' body-fixed places, so its nearest approach to
        // the body's centre is that of a straight segment in body-fixed axes. False when it cannot
        // be measured: two bodies, or a body this install does not have.
        private static bool LineStaysOutOfBody(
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
