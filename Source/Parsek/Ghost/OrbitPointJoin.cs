using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>What an orbit is joined to: the recording it is drawn for, and for a ship past its end the
    /// recording that goes on from it.</summary>
    internal struct OrbitJoinRequest
    {
        public Recording Rec;
        /// <summary>The ghost is past the recording's end, on the orbit it ended on.</summary>
        public bool PastEnd;
        /// <summary>The recording that takes the ship over later, null when none is known.</summary>
        public Recording Next;
    }

    /// <summary>
    /// The place of a ship on its orbit, joined to the points recorded before and after it (todo
    /// PROBE-JUMPS-300M-FROM-ITS-STAGE). A recorded point and the stored orbit of the same ship can lie a few
    /// hundred metres apart round the Sun: 280 to 356 m in the mission that showed it, always across the radius
    /// and about the same angle (2.1e-8 to 2.5e-8 rad) for a whole game session. A ghost drawn from points until
    /// its recording ends and from the orbit after that jumps by it, while a probe that just left it is still
    /// drawn from its own points beside it. So the orbit is drawn moved by what it is off at the last point
    /// before it (<see cref="StartOffset"/>) and at the first one after it (<see cref="EndOffset"/>), and by a
    /// share of both between them.
    ///
    /// <para>The offsets are kept along the orbit's own axes (radial, forward, normal), so they turn with the
    /// ship and never add up to a drift, as a changed orbit would. Drawing only: a recorded orbit, an anchor pose, a
    /// spawn and the map's orbit line stay as they are. Pure over the recording.</para>
    /// </summary>
    internal struct OrbitPointJoin
    {
        /// <summary>How far a stored orbit may pass from a recorded point of the same coast, as a share of the
        /// distance to the body's centre: four times the largest angle measured.</summary>
        internal const double MaxAngleRad = 1e-7;

        /// <summary>A ship drawn past its end is joined within this, however near its body: the limit within which
        /// <see cref="RecordedEndOrbit"/> takes a stored orbit for the one the last points fly.</summary>
        internal const double PastEndMaxMeters = RecordedEndOrbit.SameOrbitMaxMeters;

        /// <summary>Below this limit there is nothing to see: close to a planet or a moon a recorded coast is drawn
        /// exactly as before.</summary>
        internal const double MinLimitMeters = 1.0;

        /// <summary>The nearest point may lie this long before or after the orbit.</summary>
        internal const double MaxSampleGapSeconds = 5.0;

        internal bool HasStart, HasEnd;
        internal double StartUT, EndUT;
        /// <summary>x radial, y forward, z normal, in metres.</summary>
        internal Vector3d StartOffset, EndOffset;
        /// <summary>What each side measured, or why it was left alone. For the log.</summary>
        internal string StartNote, EndNote;

        internal bool Active => HasStart || HasEnd;

        /// <summary>The offset along the orbit's axes at <paramref name="ut"/>.</summary>
        internal Vector3d OffsetAt(double ut)
        {
            if (!HasStart)
                return HasEnd ? EndOffset : Vector3d.zero;
            if (!HasEnd)
                return StartOffset;
            double span = EndUT - StartUT;
            double t = span > 0.0 ? (ut - StartUT) / span : 1.0;
            t = t < 0.0 ? 0.0 : t > 1.0 ? 1.0 : t;
            return StartOffset * (1.0 - t) + EndOffset * t;
        }

        /// <summary><paramref name="offset"/> turned from the orbit's axes at a place and velocity (both from the
        /// body, z along its pole) into their frame. Zero where the two span no plane.</summary>
        internal static Vector3d ToFrame(Vector3d offset, Vector3d position, Vector3d velocity)
            => TryAxes(position, velocity, out Vector3d radial, out Vector3d forward, out Vector3d normal)
                ? radial * offset.x + forward * offset.y + normal * offset.z
                : Vector3d.zero;

        private static bool TryAxes(Vector3d position, Vector3d velocity,
            out Vector3d radial, out Vector3d forward, out Vector3d normal)
        {
            radial = forward = normal = Vector3d.zero;
            double r = position.magnitude;
            Vector3d h = Vector3d.Cross(position, velocity);
            double hm = h.magnitude;
            if (!(r > 0.0) || !(hm > r * 1e-6) || double.IsInfinity(hm))
                return false;
            radial = position / r;
            normal = h / hm;
            forward = Vector3d.Cross(normal, radial);
            return true;
        }

        /// <summary>
        /// The join of <paramref name="segment"/>'s orbit for <paramref name="request"/>. A recorded segment looks
        /// for the last point before the coast it is part of and the first one after it, through the other
        /// segments of the same coast round the same body; a ship past its end takes its recording's last point
        /// and the first one of the recording that goes on from it. False when the body is not known yet.
        /// </summary>
        internal static bool TryBuild(OrbitSegment segment, OrbitJoinRequest request,
            Func<string, UnrecordedCoastBridge.BridgeBody?> bodies, out OrbitPointJoin join)
        {
            join = default(OrbitPointJoin);
            List<TrackSection> sections = request.Rec?.TrackSections;
            if (sections == null || sections.Count == 0)
            {
                join.StartNote = join.EndNote = "no-sections";
                return true;
            }
            UnrecordedCoastBridge.BridgeBody? maybe = bodies(segment.bodyName);
            if (!maybe.HasValue || !TrajectoryMath.BoundaryFrame.IsUsable(maybe.Value.Rotation))
                return false;
            TrajectoryMath.BoundaryFrame.BodyRotation body = maybe.Value.Rotation;

            // The orbits a loop draws behind its recording are past its end too (LoopTails).
            bool pastEnd = request.PastEnd
                || (request.Rec.Tail != null && segment.isPredicted && segment.startUT >= request.Rec.Tail.FromUT - 1e-6);
            if (pastEnd)
            {
                double endUT = request.Rec.Tail != null ? request.Rec.Tail.FromUT : request.Rec.EndUT;
                // A recording that ends on an orbit of its own goes on as that one was drawn.
                join.HasStart = TryFindPoint(sections, endUT, segment, before: true, out TrajectoryPoint last,
                        out OrbitSegment lastOrbit, out join.StartNote)
                    && TryMeasure(last, lastOrbit, body, endUT - last.ut <= MaxSampleGapSeconds,
                        out join.StartOffset, out join.StartNote);
                join.StartUT = endUT;
                join.EndNote = "no-next";
                // The point it goes on from is read against this same orbit: what lies between was not recorded.
                if (request.Next?.TrackSections != null && request.Next.TrackSections.Count > 0
                    && TryFindPoint(request.Next.TrackSections, request.Next.TrackSections[0].startUT, segment, before: false,
                        out TrajectoryPoint next, out _, out join.EndNote))
                {
                    join.HasEnd = TryMeasure(next, segment, body, false, out join.EndOffset, out join.EndNote);
                    join.EndUT = next.ut;
                }
                return true;
            }

            join.HasStart = TryFindPoint(sections, segment.startUT, segment, before: true, out TrajectoryPoint from,
                    out OrbitSegment fromOrbit, out join.StartNote)
                && TryMeasure(from, fromOrbit, body, false, out join.StartOffset, out join.StartNote);
            join.StartUT = from.ut;
            join.HasEnd = TryFindPoint(sections, segment.endUT, segment, before: false, out TrajectoryPoint to,
                    out OrbitSegment toOrbit, out join.EndNote)
                && TryMeasure(to, toOrbit, body, false, out join.EndOffset, out join.EndNote);
            join.EndUT = to.ut;
            return true;
        }

        /// <summary>
        /// The recorded point next to <paramref name="ut"/>, on the side <paramref name="before"/> says, past any
        /// orbits of the same coast round the same body, and the orbit that touches it.
        /// </summary>
        private static bool TryFindPoint(List<TrackSection> sections, double ut, OrbitSegment segment, bool before,
            out TrajectoryPoint point, out OrbitSegment orbit, out string why)
        {
            point = default(TrajectoryPoint);
            point.ut = double.NaN;
            orbit = segment;
            why = "no-point";
            double edge = ut;
            for (int k = 0; k < sections.Count; k++)
            {
                TrackSection s = sections[before ? sections.Count - 1 - k : k];
                // On the other side of the edge, or the orbit's own section.
                if (before ? s.startUT > edge + 1e-6 : s.endUT < edge - 1e-6)
                    continue;
                if (s.referenceFrame == ReferenceFrame.OrbitalCheckpoint)
                {
                    int count = s.checkpoints != null ? s.checkpoints.Count : 0;
                    for (int c = 0; c < count; c++)
                    {
                        OrbitSegment piece = s.checkpoints[before ? count - 1 - c : c];
                        if (before ? piece.startUT >= edge - 1e-6 : piece.endUT <= edge + 1e-6)
                            continue;
                        // The orbit the search starts from, seen again.
                        if (before ? piece.endUT > edge + 1e-6 : piece.startUT < edge - 1e-6)
                            continue;
                        if (!string.Equals(piece.bodyName, segment.bodyName, StringComparison.Ordinal))
                        {
                            why = "other-body";
                            return false;
                        }
                        if (Math.Abs(edge - (before ? piece.endUT : piece.startUT)) > MaxSampleGapSeconds)
                        {
                            why = "gap";
                            return false;
                        }
                        orbit = piece;
                        edge = before ? piece.startUT : piece.endUT;
                    }
                    continue;
                }
                List<TrajectoryPoint> frames = s.referenceFrame == ReferenceFrame.Relative ? s.bodyFixedFrames : s.frames;
                int n = frames != null ? frames.Count : 0;
                for (int f = 0; f < n; f++)
                {
                    TrajectoryPoint p = frames[before ? n - 1 - f : f];
                    if (before ? p.ut > edge + 1e-6 : p.ut < edge - 1e-6)
                        continue;
                    if (!string.Equals(p.bodyName, segment.bodyName, StringComparison.Ordinal))
                    {
                        why = "other-body";
                        return false;
                    }
                    if (Math.Abs(edge - p.ut) > MaxSampleGapSeconds)
                    {
                        why = "gap";
                        return false;
                    }
                    point = p;
                    return true;
                }
            }
            return false;
        }

        // How far the point lies from the orbit, along the orbit's axes there. False beyond the limit: then the two
        // are not one coast, and the jump is the recording's.
        private static bool TryMeasure(TrajectoryPoint point, OrbitSegment orbit,
            TrajectoryMath.BoundaryFrame.BodyRotation body, bool pastEnd, out Vector3d offset, out string note)
        {
            offset = Vector3d.zero;
            note = "unusable";
            if (!TrajectoryMath.HasUsableOrbitSegmentElements(orbit)
                || !BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                    orbit, body.GravParameter, out BallisticExtrapolator.TwoBodyOrbit conic)
                || !UnrecordedCoastBridge.TryLiftPosition(point, body,
                    (lat, lon, alt) => UnrecordedCoastBridge.SurfaceYup(lat, lon, alt, body.Radius), out Vector3d place))
                return false;
            conic.GetStateAtUT(point.ut, out Vector3d position, out Vector3d velocity);
            if (!TryAxes(position, velocity, out Vector3d radial, out Vector3d forward, out Vector3d normal))
                return false;
            Vector3d off = place - position;
            double meters = off.magnitude;
            double limit = position.magnitude * MaxAngleRad;
            if (limit < MinLimitMeters)
                limit = 0.0;
            if (pastEnd && limit < PastEndMaxMeters)
                limit = PastEndMaxMeters;
            bool within = meters <= limit;
            note = string.Format(CultureInfo.InvariantCulture, "{0}{1:F2}m@{2:F3}", within ? "" : "refused:", meters, point.ut);
            if (!within)
                return false;
            offset = new Vector3d(Vector3d.Dot(off, radial), Vector3d.Dot(off, forward), Vector3d.Dot(off, normal));
            return true;
        }
    }
}
