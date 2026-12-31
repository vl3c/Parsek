using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>What an orbit is joined to: the recording it is drawn for, and for a ship past its end the
    /// recording that goes on from it.</summary>
    internal struct OrbitJoinRequest
    {
        public IOrbitsJoinPoints Rec;
        /// <summary>The ghost is past the recording's end, on the orbit it ended on.</summary>
        public bool PastEnd;
        /// <summary>The recording that takes the ship over later, null when none is known.</summary>
        public Recording Next;
        /// <summary>The recorded points are drawn moved onto the stored orbit (a Re-Fly's render anchors), so near
        /// a planet the orbit stays where it is stored: moved to the points as recorded it would miss them.</summary>
        public bool PointsMoved;
    }

    /// <summary>
    /// What a recorded point tells about the ship when its orbit passes near: how its root part was turned, and where
    /// its centre of mass is. The orbit is the path of the centre of mass and the point the place of the root part, so
    /// the way from the one to the other, in the root part's axes, is the ship's own shape. The two ends of a coast
    /// give the same one: to a centimetre in the middle of the 326 coasts of the committed flights that have both. A
    /// snapshot has it too, but as it was when that was taken, 19 m off after the fuel of a lift-off.
    /// </summary>
    internal struct RootTurn
    {
        internal bool Known;
        /// <summary>Where the root part's three axes pointed, along the orbit's (radial, forward, normal). Vectors, not
        /// a rotation: the orbit's frame has the other handedness.</summary>
        internal Vector3d X, Y, Z;
        /// <summary>The centre of mass in the root part's axes, in metres.</summary>
        internal Vector3d Centre;

        /// <summary><paramref name="local"/>, a place in the root part's axes, along the orbit's.</summary>
        internal Vector3d Of(Vector3d local) => X * local.x + Y * local.y + Z * local.z;
    }

    /// <summary>
    /// The place of a ship on its orbit, joined to the points recorded before and after it (todo
    /// PROBE-JUMPS-300M-FROM-ITS-STAGE). A recorded point and the stored orbit of the same ship can lie a few
    /// hundred metres apart round the Sun: 280 to 356 m in the mission that showed it, always across the radius
    /// and about the same angle (2.1e-8 to 2.5e-8 rad) for a whole game session. The points of recordings made before
    /// 1.0.7 are what is off: stock <c>GetLongitude</c>, which the recorder read them with, makes an angle 1.17e-8 of
    /// itself too large (todo SUN-LEG-DRAWN-757M-ASIDE), 3.7e-8 rad at most. A ghost drawn from points until
    /// its recording ends and from the orbit after that jumps by it, while a probe that just left it is still
    /// drawn from its own points beside it. So the orbit is drawn moved by what it is off at the last point
    /// before it (<see cref="StartOffset"/>) and at the first one after it (<see cref="EndOffset"/>), and by a
    /// share of both between them.
    ///
    /// <para>Near a planet the two lie a few metres apart for another reason (todo
    /// REPLAY-STEPS-BETWEEN-POINTS-AND-ORBIT): a point is the place of the ship's root part, a stored orbit the path of
    /// its centre of mass (stock <c>OrbitDriver</c> reads <c>Vessel.CoMD</c>, and puts a ship on rails with its root
    /// <c>rotation * localCoM</c> away from the orbit). The same join takes that distance. It is right at both ends
    /// of the coast. Between them a ghost is drawn turned another way than the ship was at its ends, and the root part's
    /// place alone would draw the hull beside the orbit, by up to twice that distance (todo HULL-ASIDE-IN-MID-COAST).
    /// So the join also tells where the centre of mass goes (<see cref="TryMassCentre"/>), and the ghost is drawn
    /// turned about that (<see cref="GhostMassCentre"/>).</para>
    ///
    /// <para>The offsets are kept along the orbit's own axes (radial, forward, normal), so they turn with the
    /// ship and never add up to a drift, as a changed orbit would. A recorded orbit, a spawn and the map's orbit line
    /// stay as they are; the pose of an anchor on its orbit is moved with its ghost (<see cref="AnchorOrbitJoins"/>). Pure over the recording.</para>
    /// </summary>
    internal struct OrbitPointJoin
    {
        /// <summary>How far a stored orbit may pass from a recorded point of the same coast, as a share of the
        /// distance to the body's centre: four times the largest angle measured, and over twice the largest there can be.</summary>
        internal const double MaxAngleRad = 1e-7;

        /// <summary>A ship drawn past its end is joined within this, however near its body: the limit within which
        /// <see cref="RecordedEndOrbit"/> takes a stored orbit for the one the last points fly.</summary>
        internal const double PastEndMaxMeters = RecordedEndOrbit.SameOrbitMaxMeters;

        /// <summary>How far a ship's root part may lie from its centre of mass: added to the angle's share. The
        /// largest gap near a planet or a moon in the career this was measured on is 28 m (942 joins).</summary>
        internal const double ShipReachMeters = 50.0;

        /// <summary>Below this limit there is nothing to see. Only reached without the ship's reach
        /// (<see cref="OrbitJoinRequest.PointsMoved"/>): close to a planet or a moon nothing is joined then.</summary>
        internal const double MinLimitMeters = 1.0;

        /// <summary>A point tells the ship's shape only while the angle between the points and the orbit cannot come to
        /// more than this (its limit; the angle itself is a quarter of it): out to 100,000 km from the body.</summary>
        internal const double MassCentreMaxAngleMeters = 10.0;

        /// <summary>The two ends of a coast that tell the centre of mass farther apart than this do not both tell the
        /// ship's shape: one point is not where this orbit passes.</summary>
        internal const double MassCentreAgreesMeters = 5.0;

        /// <summary>The nearest point may lie this long before or after the orbit.</summary>
        internal const double MaxSampleGapSeconds = 5.0;

        /// <summary>Unit tests only: the bodies the drawing joins an orbit with, where the game has its own.</summary>
        internal static Func<string, UnrecordedCoastBridge.BridgeBody?> BodiesForTesting;

        /// <summary>The bodies an orbit that is drawn is joined with.</summary>
        internal static Func<string, UnrecordedCoastBridge.BridgeBody?> DrawingBodies => BodiesForTesting ?? CoastBridgePlayback.LiveBodies;

        internal bool HasStart, HasEnd;
        internal double StartUT, EndUT;
        /// <summary>x radial, y forward, z normal, in metres.</summary>
        internal Vector3d StartOffset, EndOffset;
        /// <summary>The ship at the two points. Known as well where the points are drawn moved onto the orbit
        /// (<see cref="OrbitJoinRequest.PointsMoved"/>), and nothing is joined there.</summary>
        internal RootTurn StartTurn, EndTurn;
        /// <summary>The ship is drawn past its end: the point after it may be of a ship with another root part.</summary>
        internal bool PastEnd;
        /// <summary>What each side measured, or why it was left alone. For the log.</summary>
        internal string StartNote, EndNote;

        /// <summary>It goes over to the end slowly at first and at the end, not evenly.</summary>
        internal bool Eases;

        internal bool Active => HasStart || HasEnd;

        /// <summary>The larger of the two offsets, in metres; 0 when nothing is joined.</summary>
        internal double LargestMeters => Math.Max(HasStart ? StartOffset.magnitude : 0.0, HasEnd ? EndOffset.magnitude : 0.0);

        /// <summary>The offset along the orbit's axes at <paramref name="ut"/>.</summary>
        internal Vector3d OffsetAt(double ut)
        {
            if (!HasStart)
                return HasEnd ? EndOffset : Vector3d.zero;
            if (!HasEnd)
                return StartOffset;
            double t = Share(ut);
            return StartOffset * (1.0 - t) + EndOffset * t;
        }

        private double Share(double ut)
        {
            double span = EndUT - StartUT;
            double t = span > 0.0 ? (ut - StartUT) / span : 1.0;
            return Eases ? LoopStationAnchor.Smoothstep(t) : t < 0.0 ? 0.0 : t > 1.0 ? 1.0 : t;
        }

        /// <summary>
        /// The ship's centre of mass at <paramref name="ut"/>: <paramref name="centre"/> in the root part's axes, and
        /// <paramref name="arm"/>, along the orbit's axes, from the joined place to where the centre of mass goes. The
        /// arm is blended as <see cref="OffsetAt"/> is, so the two together stay on the orbit, and a ship drawn turned as
        /// a point has it stands where that point is. False when the points do not tell.
        /// </summary>
        internal bool TryMassCentre(double ut, out Vector3d centre, out Vector3d arm)
        {
            centre = arm = Vector3d.zero;
            if ((HasStart && !StartTurn.Known) || (HasEnd && !EndTurn.Known) || (!StartTurn.Known && !EndTurn.Known))
                return false;
            if (!StartTurn.Known || !EndTurn.Known)
            {
                RootTurn only = StartTurn.Known ? StartTurn : EndTurn;
                centre = only.Centre;
                arm = only.Of(centre);
                return true;
            }
            double t = Share(ut);
            Vector3d first = StartTurn.Centre, last = EndTurn.Centre;
            if ((first - last).magnitude > MassCentreAgreesMeters)
                first = last = PastEnd || first.magnitude <= last.magnitude ? first : last;
            centre = first * (1.0 - t) + last * t;
            arm = StartTurn.Of(first) * (1.0 - t) + EndTurn.Of(last) * t;
            return true;
        }

        /// <summary><paramref name="offset"/> turned from the orbit's axes at a place and velocity (both from the
        /// body, z along its pole) into their frame. Zero where the two span no plane.</summary>
        internal static Vector3d ToFrame(Vector3d offset, Vector3d position, Vector3d velocity)
            => TryAxes(position, velocity, out Vector3d radial, out Vector3d forward, out Vector3d normal)
                ? radial * offset.x + forward * offset.y + normal * offset.z
                : Vector3d.zero;

        /// <summary>The other way round: <paramref name="offset"/> of that frame along the orbit's axes. Zero where the two span
        /// no plane.</summary>
        internal static Vector3d ToAxes(Vector3d offset, Vector3d position, Vector3d velocity)
            => TryAxes(position, velocity, out Vector3d radial, out Vector3d forward, out Vector3d normal)
                ? new Vector3d(Vector3d.Dot(offset, radial), Vector3d.Dot(offset, forward), Vector3d.Dot(offset, normal))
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
            if (TryBuildAside(segment, request.Rec?.BeginsAside, out join))
                return true;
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
            double reach = request.PointsMoved ? 0.0 : ShipReachMeters;

            // The orbits a loop draws behind its recording are past its end too (LoopTails).
            bool pastEnd = request.PastEnd
                || request.Rec.IsPastItsEnd(segment);
            join.PastEnd = pastEnd;
            if (pastEnd)
            {
                double endUT = request.Rec.LastFlownUT;
                // A recording that ends on an orbit of its own goes on as that one was drawn.
                OrbitSegment ended = FirstOfThePredicted(request.Rec.OrbitSegments, segment, endUT, out double endedUT);
                join.HasStart = TryFindPoint(sections, endedUT, ended, before: true, out TrajectoryPoint last,
                        out OrbitSegment lastOrbit, out join.StartNote)
                    && TryMeasure(last, lastOrbit, body, reach, endUT - last.ut <= MaxSampleGapSeconds,
                        out join.StartOffset, out join.StartTurn, out join.StartNote);
                join.StartUT = endUT;
                join.EndNote = "no-next";
                // The point it goes on from is read against this same orbit: what lies between was not recorded.
                if (request.Next?.TrackSections != null && request.Next.TrackSections.Count > 0
                    && TryFindPoint(request.Next.TrackSections, request.Next.TrackSections[0].startUT, segment, before: false,
                        out TrajectoryPoint next, out _, out join.EndNote))
                {
                    join.HasEnd = TryMeasure(next, segment, body, reach, false, out join.EndOffset, out join.EndTurn, out join.EndNote);
                    join.EndUT = next.ut;
                }
                return true;
            }

            OrbitSegment first = FirstOfThePredicted(request.Rec.OrbitSegments, segment, segment.startUT, out double firstUT);
            join.HasStart = TryFindPoint(sections, firstUT, first, before: true, out TrajectoryPoint from,
                    out OrbitSegment fromOrbit, out join.StartNote)
                && TryMeasure(from, fromOrbit, body, reach, false, out join.StartOffset, out join.StartTurn, out join.StartNote);
            join.StartUT = from.ut;
            join.HasEnd = TryFindPoint(sections, segment.endUT, segment, before: false, out TrajectoryPoint to,
                    out OrbitSegment toOrbit, out join.EndNote)
                && TryMeasure(to, toOrbit, body, reach, false, out join.EndOffset, out join.EndTurn, out join.EndNote);
            join.EndUT = to.ut;
            return true;
        }

        // From beside a station onto the orbit, to its very place on it.
        private static bool TryBuildAside(in OrbitSegment segment, ShipAside? aside, out OrbitPointJoin join)
        {
            join = default(OrbitPointJoin);
            if (!aside.HasValue || !(segment.startUT >= aside.Value.FromUT - TouchSeconds && segment.startUT < aside.Value.UntilUT - TouchSeconds))
                return false;
            join.HasStart = join.HasEnd = join.Eases = true;
            join.StartUT = aside.Value.FromUT;
            join.EndUT = aside.Value.UntilUT;
            join.StartOffset = aside.Value.Offset;
            join.StartNote = string.Format(CultureInfo.InvariantCulture, "aside:{0:F2}m@{1:F3}", join.StartOffset.magnitude, join.StartUT);
            join.EndNote = string.Format(CultureInfo.InvariantCulture, "on-it@{0:F3}", join.EndUT);
            return true;
        }

        /// <summary>
        /// The orbit a predicted way that reaches <paramref name="edgeUT"/> began on, and when. Its orbits follow each other
        /// round one body and are in no section, so the last point lies before the first of them.
        /// <paramref name="segment"/> and <paramref name="edgeUT"/> themselves where no predicted orbit ends there. Pure.
        /// </summary>
        internal static OrbitSegment FirstOfThePredicted(List<OrbitSegment> orbits, OrbitSegment segment, double edgeUT, out double startUT)
        {
            startUT = edgeUT;
            for (int i = (orbits?.Count ?? 0) - 1; i >= 0; i--)
            {
                OrbitSegment piece = orbits[i];
                if (!piece.isPredicted || piece.startUT >= startUT || Math.Abs(piece.endUT - startUT) > TouchSeconds
                    || !string.Equals(piece.bodyName, segment.bodyName, StringComparison.Ordinal))
                    continue;
                segment = piece;
                startUT = piece.startUT;
            }
            return segment;
        }

        // Two predicted orbits of one way share their end: the extrapolation starts each from the state the last one ended in.
        private const double TouchSeconds = 1e-3;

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
            TrajectoryMath.BoundaryFrame.BodyRotation body, double reach, bool pastEnd,
            out Vector3d offset, out RootTurn turn, out string note)
        {
            offset = Vector3d.zero;
            turn = default(RootTurn);
            note = "unusable";
            if (!TrajectoryMath.HasUsableOrbitSegmentElements(orbit)
                || !BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                    orbit, body.GravParameter, out BallisticExtrapolator.TwoBodyOrbit conic)
                || !UnrecordedCoastBridge.TryLiftPosition(point, body,
                    (lat, lon, alt) => UnrecordedCoastBridge.SurfaceYup(lat, lon, alt, body.Radius), out Vector3d place))
                return false;
            conic.GetStateAtUT(point.ut, out Vector3d position, out Vector3d velocity);
            if (!TryAxes(position, velocity, out _, out _, out _))
                return false;
            Vector3d off = place - position;
            double meters = off.magnitude;
            double limit = position.magnitude * MaxAngleRad + reach;
            if (limit < MinLimitMeters)
                limit = 0.0;
            if (pastEnd && limit < PastEndMaxMeters)
                limit = PastEndMaxMeters;
            bool within = meters <= limit;
            note = string.Format(CultureInfo.InvariantCulture, "{0}{1:F2}m@{2:F3}", within ? "" : "refused:", meters, point.ut);
            offset = ToAxes(off, position, velocity);
            if (meters <= ShipReachMeters && position.magnitude * MaxAngleRad <= MassCentreMaxAngleMeters)
                turn = TurnAt(point, offset, body, position, velocity);
            if (!within)
                offset = Vector3d.zero;
            return within;
        }

        // The recorded attitude turns the root part's axes into the ground's (y along the pole); the ground is where its
        // turning had brought it by then, as the point's place is lifted.
        private static RootTurn TurnAt(TrajectoryPoint point, Vector3d offset,
            TrajectoryMath.BoundaryFrame.BodyRotation body, Vector3d position, Vector3d velocity)
        {
            Quaternion q = point.rotation;
            float norm = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
            if (!(norm > 0.9f && norm < 1.1f))
                return default(RootTurn);
            double ground = TrajectoryMath.BoundaryFrame.RotationAngleDegAt(body, point.ut) * (Math.PI / 180.0);
            double cos = Math.Cos(ground), sin = Math.Sin(ground), scale = 1.0 / Math.Sqrt(norm);
            Vector3d Axis(float x, float y, float z)
            {
                Vector3 v = TrajectoryMath.PureRotateVector(
                    new Quaternion((float)(q.x * scale), (float)(q.y * scale), (float)(q.z * scale), (float)(q.w * scale)),
                    new Vector3(x, y, z));
                return ToAxes(new Vector3d(v.x * cos - v.z * sin, v.x * sin + v.z * cos, v.y), position, velocity);
            }
            var turn = new RootTurn { Known = true, X = Axis(1f, 0f, 0f), Y = Axis(0f, 1f, 0f), Z = Axis(0f, 0f, 1f) };
            turn.Centre = new Vector3d(-Vector3d.Dot(turn.X, offset), -Vector3d.Dot(turn.Y, offset), -Vector3d.Dot(turn.Z, offset));
            return turn;
        }
    }

    /// <summary>The joins of the orbits that ships recorded beside them are placed from (an anchor on rails). Such a pose
    /// is asked for several times a frame, so the last join of each recording is kept with its sections.</summary>
    internal static class AnchorOrbitJoins
    {
        private sealed class Entry
        {
            internal int Sections = -1;
            internal double LastUT;
            internal OrbitSegment Segment;
            internal bool PointsMoved;
            internal OrbitPointJoin Join;
        }

        private static readonly ConditionalWeakTable<List<TrackSection>, Entry> entries =
            new ConditionalWeakTable<List<TrackSection>, Entry>();

        /// <summary>The join of <paramref name="segment"/>; an inactive one when the body is not known yet.</summary>
        internal static OrbitPointJoin Of(Recording rec, OrbitSegment segment, bool pointsMoved,
            Func<string, UnrecordedCoastBridge.BridgeBody?> bodies)
        {
            List<TrackSection> sections = rec?.TrackSections;
            if (sections == null || sections.Count == 0)
                return default(OrbitPointJoin);
            Entry e = entries.GetOrCreateValue(sections);
            // A recording that is still being flown grows.
            double lastUT = sections[sections.Count - 1].endUT;
            if (e.Sections == sections.Count && e.LastUT == lastUT && e.PointsMoved == pointsMoved
                && e.Segment.startUT == segment.startUT && e.Segment.endUT == segment.endUT && e.Segment.epoch == segment.epoch
                && e.Segment.semiMajorAxis == segment.semiMajorAxis)
                return e.Join;
            if (!OrbitPointJoin.TryBuild(segment, new OrbitJoinRequest { Rec = rec, PointsMoved = pointsMoved }, bodies,
                    out OrbitPointJoin join))
                return default(OrbitPointJoin);
            e.Sections = sections.Count;
            e.LastUT = lastUT;
            e.Segment = segment;
            e.PointsMoved = pointsMoved;
            e.Join = join;
            return join;
        }
    }
}
