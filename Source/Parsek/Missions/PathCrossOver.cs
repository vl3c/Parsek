using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    /// <summary>
    /// The way of one ship from the path it was drawn on to the one it is drawn on since its station was moved: from where it
    /// was at that moment it goes over bit by bit, round the body and at the height between the two, and is on the new path
    /// before anything else happens to it. No launch, dock or payment changes.
    ///
    /// Frame: that of the list of orbits the launch flies on the map without this. Another list of the same launch may be
    /// turned against it, and is told by its own orbit at the moment the ship begins to go over. Pure.
    /// </summary>
    internal sealed class PathCrossOver : LaunchPathChange
    {
        /// <summary>A step no camera sees on a map or beside the ship.</summary>
        internal const double SmallestMeters = 5.0;
        /// <summary>With less time than this left on the same orbit the ship is on its new path at once.</summary>
        internal const double ShortestSeconds = 10.0;
        // The flight scene, the map and a read between two frames have the ship a moment apart: up to here before the moment it
        // begins at it is as far over as then.
        private const double ReadApartSeconds = 5.0;

        internal struct Ask
        {
            /// <summary>The orbits the launch flies without this, and the body the ship goes round.</summary>
            internal List<OrbitSegment> Orbits;
            internal BodyRotation Body;
            /// <summary>The recorded times between which the ship goes over.</summary>
            internal double FromUT, UntilUT;
            /// <summary>Where the new path has the ship, and where it was drawn, at <see cref="FromUT"/> in the frame of
            /// <see cref="Orbits"/>.</summary>
            internal Vector3d Now, Drawn;
        }

        private readonly Ask ask;
        private readonly Vector3d axis;
        private readonly double degrees, stretch;
        // An orbit of the list around FromUT, by which other lists are told, and its state at ToldUT.
        private readonly double startUT, toldUT;
        private readonly Vector3d toldPlace, toldSpeed;
        private List<OrbitSegment> arcs;

        /// <summary>The recorded times its path is another one between.</summary>
        internal double StartUT => startUT;
        internal double UntilUT => ask.UntilUT;
        internal double GapMeters => (ask.Drawn - ask.Now).magnitude;

        private PathCrossOver(in Ask ask, double startUT, double toldUT, Vector3d toldPlace, Vector3d toldSpeed)
        {
            this.ask = ask;
            this.startUT = startUT;
            this.toldUT = toldUT;
            this.toldPlace = toldPlace;
            this.toldSpeed = toldSpeed;
            Vector3d a = Vector3d.Cross(ask.Now, ask.Drawn);
            degrees = Math.Atan2(a.magnitude, Vector3d.Dot(ask.Now, ask.Drawn)) * (180.0 / Math.PI);
            axis = a.magnitude > 0.0 ? a.normalized : new Vector3d(0.0, 0.0, 1.0);
            stretch = ask.Drawn.magnitude / ask.Now.magnitude - 1.0;
        }

        /// <summary>The way over, or null with <paramref name="reason"/>.</summary>
        internal static PathCrossOver TryMake(in Ask ask, out string reason)
        {
            reason = "too little time is left on this orbit";
            if (!(ask.UntilUT - ask.FromUT >= ShortestSeconds))
                return null;
            reason = "it flies no orbit";
            if (!TryNearestOrbit(ask.Orbits, ask.Body.BodyName, ask.FromUT, out OrbitSegment segment, out double at)
                || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(segment, ask.Body.GravParameter, out TwoBodyOrbit orbit))
                return null;
            orbit.GetStateAtUT(at, out Vector3d place, out Vector3d speed);
            // Never into what it flew before this orbit.
            double startUT = Math.Max(ask.FromUT - ReadApartSeconds, Math.Min(ask.FromUT, segment.startUT));
            var over = new PathCrossOver(ask, startUT, at, place, speed);
            var sorted = new List<OrbitSegment>(ask.Orbits);
            sorted.SortCounted((x, y) => x.startUT.CompareTo(y.startUT));
            over.arcs = StationApproachCoast.SlideArcs(
                sorted, ask.FromUT, ask.UntilUT, ask.Body.BodyName, ask.Body.GravParameter, over.Moved);
            // An arc is on the path at its ends alone, so the moment the ship begins is one.
            if (over.arcs != null && startUT < ask.FromUT)
            {
                List<OrbitSegment> before = StationApproachCoast.SlideArcs(
                    sorted, startUT, ask.FromUT, ask.Body.BodyName, ask.Body.GravParameter, over.Moved, count: 1);
                over.arcs = before == null ? null : before.Concat(over.arcs).ToList();
            }
            reason = over.arcs == null ? "no arcs between its places" : null;
            return over.arcs == null ? null : over;
        }

        internal void SaveInto(ConfigNode node)
        {
            var ic = CultureInfo.InvariantCulture;
            void Vector(string key, Vector3d v) => node.AddValue(key, string.Join(",", v.x.ToString("R", ic), v.y.ToString("R", ic), v.z.ToString("R", ic)));
            node.AddValue("body", ask.Body.BodyName);
            node.AddValue("fromUT", ask.FromUT.ToString("R", ic));
            node.AddValue("untilUT", ask.UntilUT.ToString("R", ic));
            Vector("now", ask.Now);
            Vector("drawn", ask.Drawn);
            node.AddValue("toldUT", toldUT.ToString("R", ic));
            Vector("toldPlace", toldPlace);
            Vector("toldSpeed", toldSpeed);
        }

        /// <summary>The way over that <see cref="SaveInto"/> wrote, on <paramref name="orbits"/>, those the launch flies by now; null
        /// with <paramref name="reason"/> where they are other ones.</summary>
        internal static PathCrossOver TryLoad(ConfigNode node, List<OrbitSegment> orbits, in BodyRotation body, out string reason)
        {
            var ic = CultureInfo.InvariantCulture;
            bool Number(string text, out double value) => double.TryParse(text, NumberStyles.Float, ic, out value);
            bool Vector(string key, out Vector3d v)
            {
                v = default;
                string[] at = (node.GetValue(key) ?? "").Split(',');
                return at.Length == 3 && Number(at[0], out v.x) && Number(at[1], out v.y) && Number(at[2], out v.z);
            }
            reason = "it cannot be read";
            if (!Number(node.GetValue("fromUT"), out double fromUT) || !Number(node.GetValue("untilUT"), out double untilUT)
                || !Number(node.GetValue("toldUT"), out double toldUT) || !Vector("now", out Vector3d now) || !Vector("drawn", out Vector3d drawn)
                || !Vector("toldPlace", out Vector3d toldPlace) || !Vector("toldSpeed", out Vector3d toldSpeed))
                return null;
            reason = "it flies another orbit";
            if (!TryTurnOf(orbits, body, toldUT, toldPlace, toldSpeed, out TrajectoryMath.AxisTurn turn))
                return null;
            return TryMake(new Ask
            {
                Orbits = orbits, Body = body, FromUT = fromUT, UntilUT = untilUT, Now = turn.Rotate(now), Drawn = turn.Rotate(drawn),
            }, out reason);
        }

        /// <summary>The orbit round <paramref name="bodyName"/> at <paramref name="ut"/>, or the one that ended or begins nearest
        /// to it, and the time on it. Pure.</summary>
        internal static bool TryNearestOrbit(List<OrbitSegment> orbits, string bodyName, double ut, out OrbitSegment nearest, out double at)
        {
            nearest = default(OrbitSegment);
            at = double.NaN;
            for (int i = 0; orbits != null && i < orbits.Count; i++)
            {
                if (bodyName != null && !string.Equals(orbits[i].bodyName, bodyName, StringComparison.Ordinal))
                    continue;
                double on = Math.Max(orbits[i].startUT, Math.Min(orbits[i].endUT, ut));
                if (Math.Abs(on - ut) >= Math.Abs(at - ut))
                    continue;
                nearest = orbits[i];
                at = on;
            }
            return !double.IsNaN(at);
        }

        // A place of the new path at recorded time ut, as far over from the old one as the ship is then.
        private Vector3d Moved(Vector3d place, double ut)
        {
            double left = 1.0 - StationApproachCoast.Eased((ut - ask.FromUT) / (ask.UntilUT - ask.FromUT));
            return TrajectoryMath.AxisTurn.About(axis, degrees * left).Rotate(place) * (1.0 + stretch * left);
        }

        private bool TryTurnOf(List<OrbitSegment> drawn, out TrajectoryMath.AxisTurn turn)
        {
            turn = NoTurn;
            return ReferenceEquals(drawn, ask.Orbits) || TryTurnOf(drawn, ask.Body, toldUT, toldPlace, toldSpeed, out turn);
        }

        // The turn that takes the orbit told by its state at toldUT onto the one `drawn` has then; false where that is another orbit.
        private static bool TryTurnOf(
            List<OrbitSegment> drawn, in BodyRotation body, double toldUT, Vector3d toldPlace, Vector3d toldSpeed, out TrajectoryMath.AxisTurn turn)
        {
            turn = NoTurn;
            if (!TryNearestOrbit(drawn, body.BodyName, toldUT, out OrbitSegment segment, out double at) || Math.Abs(at - toldUT) > 1.0
                || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(segment, body.GravParameter, out TwoBodyOrbit orbit))
                return false;
            orbit.GetStateAtUT(toldUT, out Vector3d place, out Vector3d speed);
            if (StationLeaveCoast.Mismatch(toldPlace, toldSpeed, place, speed) >= 1.0)
                return false;
            if (!StationLeaveCoast.IsSamePlace(toldPlace, toldSpeed, place, speed))
                turn = TrajectoryMath.AxisTurn.Onto(toldPlace, toldSpeed, place, speed);
            return true;
        }

        private List<OrbitSegment> Turned(TrajectoryMath.AxisTurn turn) => arcs.ConvertAll(arc => turn.Turn(arc));

        protected override List<OrbitSegment> Changed(List<OrbitSegment> drawn)
            => arcs.Count > 0 && TryTurnOf(drawn, out TrajectoryMath.AxisTurn turn)
                ? AimedCoast.Replace(drawn, Turned(turn), startUT, ask.UntilUT) : null;

        protected override List<OrbitSegment> OwnCoasts(List<OrbitSegment> drawn) => arcs;

        protected override long PathKey
        {
            get
            {
                unchecked
                {
                    long key = BitConverter.DoubleToInt64Bits(ask.FromUT) * 1000003L ^ BitConverter.DoubleToInt64Bits(degrees);
                    return key * 1000003L ^ BitConverter.DoubleToInt64Bits(ask.UntilUT + stretch);
                }
            }
        }

        protected override void Place(
            List<TrackSection> flown, List<TrajectoryPoint> flat, List<OrbitSegment> orbits,
            out List<TrackSection> sections, out List<TrajectoryPoint> points)
        {
            sections = null;
            points = null;
            if (!TryTurnOf(orbits, out TrajectoryMath.AxisTurn turn))
                return;
            List<OrbitSegment> own = Turned(turn);
            for (int i = 0; flown != null && i < flown.Count; i++)
            {
                TrackSection s = flown[i];
                if (s.endUT < startUT || s.startUT > ask.UntilUT)
                    continue;
                if (s.referenceFrame == ReferenceFrame.Relative)
                    s.bodyFixedFrames = Place(s.bodyFixedFrames, null, turn) ?? s.bodyFixedFrames;
                else
                {
                    s.frames = Place(s.frames, null, turn) ?? s.frames;
                    if (s.referenceFrame == ReferenceFrame.OrbitalCheckpoint && s.checkpoints != null)
                        s.checkpoints = AimedCoast.Replace(s.checkpoints, own, s.startUT, s.endUT);
                }
                sections = sections ?? new List<TrackSection>(flown);
                sections[i] = s;
            }
            points = Place(flat, flown, turn);
        }

        private List<TrajectoryPoint> Place(
            List<TrajectoryPoint> flown, List<TrackSection> flatSections, in TrajectoryMath.AxisTurn turn)
        {
            List<TrajectoryPoint> result = null;
            TrajectoryMath.AxisTurn back = turn.Inverse();
            for (int i = 0; flown != null && i < flown.Count; i++)
            {
                TrajectoryPoint p = flown[i];
                // The ship is drawn between two samples: the last one before it begins to go over is moved with it.
                bool isLastBefore = p.ut < startUT && i + 1 < flown.Count && flown[i + 1].ut > startUT;
                // A flat sample can hold metres beside the anchor, not a place.
                if (!(p.ut >= startUT || isLastBefore) || !(p.ut <= ask.UntilUT)
                    || !string.Equals(p.bodyName, ask.Body.BodyName, StringComparison.Ordinal)
                    || FlatPointFrameDispatch.Classify(flatSections, p, out _) != FlatPointFrame.BodyFixed
                    || !TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(
                        turn.Rotate(Moved(back.Rotate(StationLeaveCoast.Lift(p, ask.Body)), p.ut)), ask.Body, p.ut,
                        out double lat, out double lon, out double alt))
                    continue;
                p.latitude = lat;
                p.longitude = lon;
                p.altitude = alt;
                result = result ?? new List<TrajectoryPoint>(flown);
                result[i] = p;
            }
            return result;
        }

        internal string Describe()
        {
            var ic = CultureInfo.InvariantCulture;
            return $"gap={GapMeters.ToString("F0", ic)}m, goes over in {(ask.UntilUT - ask.FromUT).ToString("F0", ic)}s round {ask.Body.BodyName}, "
                + $"{StationApproachCoast.SlideSpeed(GapMeters, ask.UntilUT - ask.FromUT).ToString("F1", ic)}m/s at most";
        }
    }
}
