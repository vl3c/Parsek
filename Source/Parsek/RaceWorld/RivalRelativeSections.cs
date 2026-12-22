using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Turns the relative stretches of a recording into body-fixed ones, so a rival flight needs no
    /// anchor (multiplayer design 7.7 and 15.5). A Relative section stores its samples as metres
    /// beside another vessel, plus a body-fixed copy of the same samples; the copy becomes the
    /// section. Pure, over the trajectory types alone.
    /// </summary>
    internal static class RivalRelativeSections
    {
        /// <summary>
        /// Longest stretch at a flattened section's end that is filled with a computed sample. An own
        /// ghost keeps its distance to the moving anchor to the end of a relative section, but its last
        /// sample comes up to a sample interval earlier. A body-fixed ghost holding that sample would
        /// stand still in a rotating frame, 130 m behind its station after 0.06 s in low orbit.
        /// </summary>
        internal const double MaxComputedEndSeconds = 0.5;
        /// <summary>Longest gap bridged with a neighbouring section's sample, the size of gap the
        /// coast bridges start above.</summary>
        internal const double MaxNeighbourSampleSeconds = UnrecordedCoastBridge.MinHoleSeconds;

        private const double UtEpsilon = 1e-6;
        // One physics frame of stock KSP (Unity's fixed time step at 1x).
        private const double PhysicsFrameSeconds = 0.02;
        // Three samples further apart than this say nothing about the curve at the end.
        private const double MaxCurveSpanSeconds = 10.0;
        // Longitude changes too fast near a pole to be carried on by differences.
        private const double MaxComputedLatitude = 85.0;

        internal struct Result
        {
            /// <summary>The input list with no Relative section left; the other sections as they
            /// were.</summary>
            public List<TrackSection> Sections;
            /// <summary>Samples <see cref="RepairStaleEnds"/> moved.</summary>
            public int RepairedCount;
            /// <summary>Per section, whether it was flattened from a usable copy.</summary>
            public bool[] Flattened;
            /// <summary>Per section, whether an own ghost is drawn beside a recorded anchor there. It is
            /// drawn from the body-fixed copy in a section that names its anchor by vessel id alone.</summary>
            public bool[] BesideRecordedAnchor;
            public int FlattenedCount;
            public int UnplacedCount;
            public List<RivalUtWindow> NotDrawn;
        }

        /// <summary>
        /// Every Relative section as an Absolute one over its body-fixed copy. A copy of fewer than two
        /// samples cannot place the stretch: the section stays in the list, so that nothing is laid over
        /// it as over an unrecorded coast, and its whole span is not drawn.
        /// </summary>
        internal static Result Flatten(List<TrackSection> sections)
        {
            var result = new Result
            {
                Sections = new List<TrackSection>(sections),
                Flattened = new bool[sections.Count],
                BesideRecordedAnchor = new bool[sections.Count],
                NotDrawn = new List<RivalUtWindow>()
            };
            for (int i = 0; i < sections.Count; i++)
            {
                TrackSection section = sections[i];
                if (section.referenceFrame != ReferenceFrame.Relative)
                    continue;
                result.BesideRecordedAnchor[i] = !string.IsNullOrEmpty(section.anchorRecordingId);
                section.referenceFrame = ReferenceFrame.Absolute;
                section.frames = section.bodyFixedFrames ?? new List<TrajectoryPoint>();
                section.bodyFixedFrames = null;
                section.anchorRecordingId = null;
                section.anchorVesselId = 0u;
                result.Sections[i] = section;
                if (section.frames.Count >= 2)
                {
                    result.Flattened[i] = true;
                    result.FlattenedCount++;
                }
                else
                {
                    result.UnplacedCount++;
                    AddWindow(result.NotDrawn, section.startUT, section.endUT);
                }
            }
            return result;
        }

        /// <summary>
        /// Puts the first and last sample of a section flattened from beside a recorded anchor back where
        /// the craft was. The sample taken as a dock, an undock or a load starts or ends a section can hold
        /// the place of the physics frame before its own time, about 40 m behind along a low orbit. An own
        /// ghost never shows it: it is drawn beside its anchor, and the offset in the same sample is right.
        /// A flattened ghost would slide those 40 m against its partner in the last fraction of a second
        /// before the ports meet. Only a sample exactly one frame of the craft's own motion behind is moved;
        /// any other miss is flown.
        /// </summary>
        internal static void RepairStaleEnds(ref Result flat, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies)
        {
            for (int i = 0; i < flat.Sections.Count; i++)
            {
                if (!flat.Flattened[i] || !flat.BesideRecordedAnchor[i])
                    continue;
                List<TrajectoryPoint> frames = flat.Sections[i].frames;
                UnrecordedCoastBridge.BridgeBody? body = bodies(frames[0].bodyName);
                if (!body.HasValue || !(body.Value.Rotation.Radius > 0.0))
                    continue;
                flat.RepairedCount += RepairEnd(frames, 0, 1, body.Value.Rotation);
                flat.RepairedCount += RepairEnd(frames, frames.Count - 1, -1, body.Value.Rotation);
            }
        }

        // The samples at one end that share its time, judged against the straight run of the next two.
        private static int RepairEnd(
            List<TrajectoryPoint> frames, int end, int inward, TrajectoryMath.BoundaryFrame.BodyRotation body)
        {
            double endUT = frames[end].ut;
            int near = end;
            while (near >= 0 && near < frames.Count && Math.Abs(frames[near].ut - endUT) <= UtEpsilon)
                near += inward;
            int far = near + inward;
            if (near < 0 || near >= frames.Count || far < 0 || far >= frames.Count)
                return 0;
            double gap = frames[near].ut - endUT;
            double span = frames[far].ut - frames[near].ut;
            // Over a longer run the curve of the path hides one frame's motion.
            if (!(Math.Abs(gap) <= MaxComputedEndSeconds) || !(Math.Abs(span) <= MaxComputedEndSeconds)
                || !(Math.Abs(span) > UtEpsilon)
                || !string.Equals(frames[far].bodyName, frames[end].bodyName, StringComparison.Ordinal)
                || !string.Equals(frames[near].bodyName, frames[end].bodyName, StringComparison.Ordinal))
                return 0;
            Vector3d nearAt = At(frames[near], body.Radius);
            Vector3d overGround = (At(frames[far], body.Radius) - nearAt) / span;
            // One frame carries the craft along its path in space, not over the turning ground.
            double turn = body.Rotates ? 2.0 * Math.PI / body.RotationPeriod : 0.0;
            Vector3d frameMove = (overGround + new Vector3d(-nearAt.z * turn, 0.0, nearAt.x * turn)) * PhysicsFrameSeconds;
            double frameLength = frameMove.magnitude;
            // Slower than 50 m/s one frame is below a metre, within the noise of a normal sample.
            if (!(frameLength >= 1.0))
                return 0;
            Vector3d expected = nearAt - overGround * gap;
            int repaired = 0;
            for (int i = end; i != near; i += inward)
            {
                Vector3d at = At(frames[i], body.Radius);
                if (!((at + frameMove - expected).magnitude <= frameLength * 0.1)
                    || !((at + frameMove).magnitude <= StockOrbitLimits.MaxReachMeters))
                    continue;
                frames[i] = Moved(frames[i], at + frameMove, body.Radius);
                repaired++;
            }
            return repaired;
        }

        private static Vector3d At(TrajectoryPoint p, double radius)
            => UnrecordedCoastBridge.SurfaceYup(p.latitude, p.longitude, p.altitude, radius);

        private static TrajectoryPoint Moved(TrajectoryPoint point, Vector3d to, double radius)
        {
            const double RadToDeg = 180.0 / Math.PI;
            double distance = to.magnitude;
            point.latitude = Math.Asin(Math.Max(-1.0, Math.Min(1.0, to.y / distance))) * RadToDeg;
            point.longitude += TurnDegrees(point.longitude, Math.Atan2(to.z, to.x) * RadToDeg);
            point.altitude = distance - radius;
            return point;
        }

        /// <summary>
        /// Gives every flattened section samples up to both its ends: a short end is computed from the
        /// path before it, a longer one takes the nearest sample of the section it joins as its own, so
        /// that the pair across the seam is judged and drawn like any pair inside a section (on the coast
        /// arc, not on a straight line below it), and what is left is not drawn. The flat point list is
        /// built before this: it holds recorded samples only.
        /// </summary>
        internal static void CloseEnds(Result flat)
        {
            List<TrackSection> sections = flat.Sections;
            // Read before any list below grows: a neighbour's sample must be a recorded one.
            var tail = new TrajectoryPoint?[sections.Count];
            var head = new TrajectoryPoint?[sections.Count];
            for (int i = 0; i < sections.Count; i++)
            {
                if (!flat.Flattened[i])
                    continue;
                List<TrajectoryPoint> frames = sections[i].frames;
                head[i] = NeighbourSample(sections, i, -1, frames[0]);
                tail[i] = NeighbourSample(sections, i, 1, frames[frames.Count - 1]);
            }
            for (int i = 0; i < sections.Count; i++)
            {
                if (!flat.Flattened[i])
                    continue;
                TrackSection section = sections[i];
                TrajectoryPoint first = section.frames[0];
                TrajectoryPoint last = section.frames[section.frames.Count - 1];
                if (last.ut < section.endUT - UtEpsilon)
                {
                    if (TryComputeEnd(section.frames, section.endUT, out TrajectoryPoint end))
                        section.frames.Add(end);
                    else if (tail[i].HasValue)
                        section.frames.Add(tail[i].Value);
                    else
                        AddWindow(flat.NotDrawn, last.ut, section.endUT);
                }
                if (first.ut > section.startUT + UtEpsilon)
                {
                    if (head[i].HasValue)
                        section.frames.Insert(0, head[i].Value);
                    else
                        AddWindow(flat.NotDrawn, section.startUT, first.ut);
                }
            }
        }

        // The nearest body-fixed sample beyond this section's own, in the section that joins it there.
        private static TrajectoryPoint? NeighbourSample(
            List<TrackSection> sections, int index, int step, TrajectoryPoint own)
        {
            int next = index + step;
            if (next < 0 || next >= sections.Count)
                return null;
            TrackSection here = sections[index];
            TrackSection there = sections[next];
            double gap = step > 0 ? there.startUT - here.endUT : here.startUT - there.endUT;
            if (there.referenceFrame != ReferenceFrame.Absolute || there.frames == null || !(Math.Abs(gap) <= UtEpsilon))
                return null;
            int count = there.frames.Count;
            for (int i = 0; i < count; i++)
            {
                TrajectoryPoint candidate = there.frames[step > 0 ? i : count - 1 - i];
                double away = (candidate.ut - own.ut) * step;
                if (!(away > UtEpsilon))
                    continue;
                return away <= MaxNeighbourSampleSeconds
                    && string.Equals(candidate.bodyName, own.bodyName, StringComparison.Ordinal)
                    ? candidate
                    : (TrajectoryPoint?)null;
            }
            return null;
        }

        // The path carried on past its last sample: through the last three when they lie close
        // together, along the last two otherwise.
        private static bool TryComputeEnd(List<TrajectoryPoint> frames, double ut, out TrajectoryPoint end)
        {
            TrajectoryPoint c = frames[frames.Count - 1];
            end = c;
            // Two samples can share one time (an event recorded on top of a regular sample).
            int before = EarlierSample(frames, frames.Count - 1);
            if (before < 0)
                return false;
            TrajectoryPoint b = frames[before];
            double ahead = ut - c.ut;
            double bc = c.ut - b.ut;
            if (!(ahead <= MaxComputedEndSeconds) || !(bc > UtEpsilon) || bc > MaxNeighbourSampleSeconds
                || !(Math.Abs(c.latitude) <= MaxComputedLatitude)
                || !string.Equals(b.bodyName, c.bodyName, StringComparison.Ordinal))
                return false;
            double latRate = (c.latitude - b.latitude) / bc;
            double lonRate = TurnDegrees(b.longitude, c.longitude) / bc;
            double altRate = (c.altitude - b.altitude) / bc;
            int first = EarlierSample(frames, before);
            if (first >= 0)
            {
                TrajectoryPoint a = frames[first];
                double ab = b.ut - a.ut;
                if (ab > CoastArc.MinNeighbourGapSeconds && bc > CoastArc.MinNeighbourGapSeconds
                    && ab + bc <= MaxCurveSpanSeconds
                    && string.Equals(a.bodyName, c.bodyName, StringComparison.Ordinal))
                {
                    // Newton's form of the parabola through the three samples.
                    double weight = (ahead + bc) / (ab + bc);
                    latRate += (latRate - (b.latitude - a.latitude) / ab) * weight;
                    lonRate += (lonRate - TurnDegrees(a.longitude, b.longitude) / ab) * weight;
                    altRate += (altRate - (b.altitude - a.altitude) / ab) * weight;
                }
            }
            end.ut = ut;
            end.latitude = c.latitude + latRate * ahead;
            end.longitude = c.longitude + lonRate * ahead;
            end.altitude = c.altitude + altRate * ahead;
            end.flags = 0;
            // Two samples a microsecond apart can give any rate.
            return Math.Abs(end.latitude) <= StockOrbitLimits.MaxReachMeters
                && Math.Abs(end.longitude) <= StockOrbitLimits.MaxReachMeters
                && Math.Abs(end.altitude) <= StockOrbitLimits.MaxReachMeters;
        }

        private static int EarlierSample(List<TrajectoryPoint> frames, int index)
        {
            int i = index - 1;
            while (i >= 0 && !(frames[i].ut < frames[index].ut - UtEpsilon))
                i--;
            return i;
        }

        private static double TurnDegrees(double from, double to)
        {
            double turn = (to - from) % 360.0;
            return turn > 180.0 ? turn - 360.0 : turn < -180.0 ? turn + 360.0 : turn;
        }

        internal static void AddWindow(List<RivalUtWindow> windows, double startUT, double endUT)
        {
            if (endUT > startUT)
                windows.Add(new RivalUtWindow { StartUT = startUT, EndUT = endUT });
        }
    }
}
