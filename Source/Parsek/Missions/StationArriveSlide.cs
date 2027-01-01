using System;
using System.Collections.Generic;
using System.Globalization;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    /// <summary>
    /// The way in to a real station of a launch to another planet, or of one whose times are searched for: no coast is aimed at the
    /// station there (<see cref="StationApproachCoast"/>), and the ship would close what is left in the last minute. It keeps its own
    /// path and that is moved over to the station before the dock, as near home where no coast reaches the station
    /// (docs/dev/route-and-loop-rules.md, "the ship goes over to it in the last 5 minutes"). The mirror of the slide after an undock
    /// (<see cref="StationLeaveCoast"/>).
    /// </summary>
    internal sealed class StationArriveSlide : LaunchPathChange
    {
        /// <summary>What a way in is made from. Times are recorded ones and places those of the recording, about the unturned planet.</summary>
        internal struct Ask
        {
            internal Recording Ship;
            /// <summary>The orbits it slides over from: the recorded ones, or those of a launch that flies other orbits.</summary>
            internal List<OrbitSegment> Orbits;
            internal BodyRotation Body;
            /// <summary>The station as the recording had it, and as it is when the ship is drawn at that time.</summary>
            internal TwoBodyOrbit Then, Now;
            /// <summary>From when on the ship is on a path of its own, without a wait.</summary>
            internal double NotBeforeUT;
            internal double MeetingUT, ArrivesUT, DockUT;
            /// <summary>Above the planet's air: no slide takes the ship below it.</summary>
            internal double LowestRadius;
        }

        private readonly Ask ask;
        private readonly List<OrbitSegment> arcs;
        // Until when it is this recording's: the dock, or where an earlier one of the ship ends.
        private readonly double untilUT, toldUT;
        private readonly Vector3d toldPlace, toldSpeed;
        // On orbits of a launch's own: the slide as recorded, which its samples are moved by, and the turn back to it.
        private StationArriveSlide recorded;
        private TrajectoryMath.AxisTurn toRecorded = NoTurn;

        internal double FromUT { get; }
        internal double GapMeters { get; }
        internal double MetersPerSecond => StationApproachCoast.SlideSpeed(GapMeters, ask.ArrivesUT - FromUT);

        private StationArriveSlide(in Ask ask, double fromUT, double gap, double untilUT, List<OrbitSegment> arcs, double toldUT, Vector3d toldPlace, Vector3d toldSpeed)
        {
            this.ask = ask;
            this.arcs = arcs;
            this.untilUT = untilUT;
            this.toldUT = toldUT;
            this.toldPlace = toldPlace;
            this.toldSpeed = toldSpeed;
            FromUT = fromUT;
            GapMeters = gap;
        }

        private static double GapOf(in Ask ask) => (ask.Now.GetPositionAtUT(ask.MeetingUT) - ask.Then.GetPositionAtUT(ask.MeetingUT)).magnitude;

        /// <summary>When it begins where nothing keeps it from doing so. Pure.</summary>
        internal static double WantedFromUT(in Ask ask) => StationApproachCoast.SlideStartUT(GapOf(ask), ask.DockUT, ask.ArrivesUT, double.NegativeInfinity);

        /// <summary>The way in, or null with <paramref name="reason"/>. Pure.</summary>
        internal static StationArriveSlide TryMake(in Ask ask, out string reason)
        {
            double gap = GapOf(ask);
            reason = "the station is where it was recorded";
            if (!(gap > StationApproachCoast.SmallestGapMeters))
                return null;
            reason = "too little time is left on its own path";
            double from = StationApproachCoast.SlideStartUT(gap, ask.DockUT, ask.ArrivesUT, ask.NotBeforeUT);
            if (!(ask.MeetingUT - from >= StationApproachCoast.ShortestCoastSeconds))
                return null;
            return TryMake(ask, from, gap, ask.DockUT, out reason);
        }

        /// <summary>The slide in <paramref name="earlier"/>, a recording of the same ship before the one it docks in, which ends where the
        /// next begins: a flight is cut at its burns, and the last may come within a minute of the station. Null where that one cannot be
        /// moved. Pure.</summary>
        internal StationArriveSlide In(Recording earlier)
        {
            Ask of = ask;
            of.Ship = earlier;
            of.Orbits = earlier.OrbitSegments;
            return TryMake(of, FromUT, GapMeters, Math.Min(earlier.EndUT, ask.DockUT), out _);
        }

        /// <summary>The same where the launch draws the recording on <paramref name="orbits"/>: this one where those are the recorded ones,
        /// turned or not, else one over from them, by the stations turned as the launch's orbits are at the dock
        /// (<paramref name="turn"/>, <see cref="TurnAtItsEnd"/>). Null where neither leads over. Pure.</summary>
        internal StationArriveSlide On(List<OrbitSegment> orbits, TrajectoryMath.AxisTurn? turn)
        {
            if (arcs.Count == 0 || ArcsOn(orbits).Count > 0)
                return this;
            if (!(turn is TrajectoryMath.AxisTurn turned))
                return null;
            Ask of = ask;
            of.Orbits = orbits;
            StationArriveSlide own = TryTurn(ask.Then, ask, turned, out of.Then) && TryTurn(ask.Now, ask, turned, out of.Now)
                ? TryMake(of, FromUT, GapMeters, untilUT, out _) : null;
            if (own == null)
                return null;
            own.recorded = this;
            own.toRecorded = turned.Inverse();
            return own;
        }

        /// <summary>How the orbits <paramref name="drawn"/> of this recording on a launch stand to the recorded ones, by the last place they
        /// share; null where it has none. Pure.</summary>
        internal TrajectoryMath.AxisTurn? TurnAtItsEnd(List<OrbitSegment> drawn)
        {
            if (arcs.Count == 0)
                return null;
            if (TryTurnOf(drawn, out TrajectoryMath.AxisTurn turn))
                return turn;
            if (!PathCrossOver.TryNearestOrbit(drawn, ask.Body.BodyName, toldUT, out OrbitSegment segment, out double at)
                || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(segment, ask.Body.GravParameter, out TwoBodyOrbit orbit))
                return null;
            orbit.GetStateAtUT(at, out Vector3d place, out Vector3d speed);
            return TrajectoryMath.AxisTurn.Onto(toldPlace, toldSpeed, place, speed);
        }

        private static bool TryTurn(TwoBodyOrbit orbit, in Ask ask, in TrajectoryMath.AxisTurn turned, out TwoBodyOrbit result)
        {
            orbit.GetStateAtUT(ask.MeetingUT, out Vector3d place, out Vector3d speed);
            return TwoBodyOrbit.TryCreate(turned.Rotate(place), turned.Rotate(speed), ask.Body.GravParameter, ask.MeetingUT, out result);
        }

        private static StationArriveSlide TryMake(in Ask ask, double from, double gap, double untilUT, out string reason)
        {
            double toldUT = double.NaN;
            Vector3d place = default(Vector3d), speed = default(Vector3d);
            if (PathCrossOver.TryNearestOrbit(ask.Orbits, ask.Body.BodyName, Math.Min(ask.MeetingUT, untilUT), out OrbitSegment segment, out double at)
                && at >= from && TwoBodyOrbit.TryCreateFromSegmentStoredFrame(segment, ask.Body.GravParameter, out TwoBodyOrbit orbit))
            {
                toldUT = at;
                orbit.GetStateAtUT(at, out place, out speed);
            }
            var sorted = new List<OrbitSegment>(ask.Orbits ?? new List<OrbitSegment>());
            sorted.SortCounted((x, y) => x.startUT.CompareTo(y.startUT));
            Ask of = ask;
            List<OrbitSegment> arcs = ArcsOf(ask, sorted, from, untilUT, (p, ut) => Moved(of, from, p, ut));
            reason = arcs == null || (arcs.Count > 0 && double.IsNaN(toldUT)) ? "no arcs between its places" : null;
            return reason == null ? new StationArriveSlide(ask, from, gap, untilUT, arcs, toldUT, place, speed) : null;
        }

        // In the minutes in which the ship takes up the station's speed an arc as long as on a slide of hours would fly by it.
        private const double LastArcSeconds = 20.0;

        private static List<OrbitSegment> ArcsOf(in Ask ask, List<OrbitSegment> sorted, double fromUT, double untilUT, Func<Vector3d, double, Vector3d> moved)
        {
            double lastFrom = Math.Min(untilUT, Math.Max(fromUT, ask.MeetingUT - TakesUpSpeedSeconds));
            List<OrbitSegment> arcs = StationApproachCoast.SlideArcs(sorted, fromUT, lastFrom, ask.Body.BodyName, ask.Body.GravParameter, moved);
            List<OrbitSegment> last = arcs == null ? null : StationApproachCoast.SlideArcs(sorted, lastFrom, untilUT, ask.Body.BodyName, ask.Body.GravParameter, moved,
                Math.Max(1, (int)Math.Ceiling((untilUT - lastFrom) / LastArcSeconds)));
            if (last == null)
                return null;
            arcs.AddRange(last);
            return arcs;
        }

        // A station on an oval orbit goes at another speed than it was recorded with, so the farther from the meeting, the farther apart
        // are its old place and the new one. The ship takes up that speed in its last minutes, as with a burn, and goes until then
        // by where the station is at the meeting.
        private const double TakesUpSpeedSeconds = 600.0;

        private static Vector3d Moved(in Ask ask, double fromUT, Vector3d place, double ut)
        {
            double share = StationApproachCoast.Eased((ut - fromUT) / (ask.ArrivesUT - fromUT));
            double left = Math.Max(0.0, Math.Min(1.0, (ask.MeetingUT - ut) / Math.Min(TakesUpSpeedSeconds, ask.MeetingUT - fromUT)));
            // Evenly harder towards the meeting: the least way aside.
            double near = (1.0 - left) * (1.0 - left);
            Vector3d beside = near > 0.0
                ? Over(place, ask.Then.GetPositionAtUT(ut), ask.Now.GetPositionAtUT(ut), share) : default(Vector3d);
            if (!(near < 1.0))
                return beside;
            // Farther from the planet than the station the same turn would take it many times as far.
            Vector3d then = ask.Then.GetPositionAtUT(ask.MeetingUT);
            double farther = Math.Max(0.0, place.magnitude / then.magnitude - 1.0);
            Vector3d steady = place + (Over(place, then, ask.Now.GetPositionAtUT(ask.MeetingUT), share) - place)
                * (1.0 / Math.Sqrt(1.0 + farther * farther));
            Vector3d over = beside * near + steady * (1.0 - near);
            double own = place.magnitude, radius = over.magnitude;
            return over * (1.0 + (KeptUp(own, radius, ask.LowestRadius) / radius - 1.0) * (1.0 - near * near));
        }

        // StationApproachCoast.SlidOver for a station that may be much lower or higher than it was: all round the body the ship is as much
        // lower, where a step straight across would have it dip once a lap. Farther out than the station it is by no more than that one is.
        private static Vector3d Over(Vector3d place, Vector3d then, Vector3d now, double share)
        {
            Vector3d axis = Vector3d.Cross(then, now);
            double degrees = Math.Atan2(axis.magnitude, Vector3d.Dot(then, now)) * (180.0 / Math.PI);
            double higher = (now.magnitude / then.magnitude - 1.0) * Math.Min(1.0, then.magnitude / place.magnitude);
            axis = axis.magnitude > 0.0 ? axis.normalized : new Vector3d(0.0, 0.0, 1.0);
            Vector3d Turned(double part) => TrajectoryMath.AxisTurn.About(axis, part * degrees).Rotate(place) * (1.0 + higher * part);
            return Turned(share) + (now + place - then - Turned(1.0)) * (share * StationApproachCoast.NearShare(then - place, then));
        }

        // A ship that waited in a low orbit for a station that is lower now would be taken into the ground with it: it goes down by what
        // room there is, and the last of it beside the station.
        private static double KeptUp(double own, double radius, double lowest)
        {
            // The arcs between two places of the ship may sag by some of what is spared.
            const double free = 0.5, spared = 0.25;
            double room = (1.0 - spared) * (own - Math.Min(own, lowest)), down = own - radius;
            if (!(down > free * room))
                return radius;
            return room > 0.0 ? own - room * (1.0 - (1.0 - free) * Math.Exp((free - down / room) / (1.0 - free))) : own;
        }

        protected override bool MovesSamplesAlone => arcs.Count == 0;

        private bool TryTurnOf(List<OrbitSegment> drawn, out TrajectoryMath.AxisTurn turn)
        {
            turn = NoTurn;
            return ReferenceEquals(drawn, ask.Orbits)
                || PathCrossOver.TryTurnOf(drawn, ask.Body, toldUT, toldPlace, toldSpeed, out turn);
        }

        private List<OrbitSegment> ArcsOn(List<OrbitSegment> drawn)
            => arcs.Count > 0 && TryTurnOf(drawn, out TrajectoryMath.AxisTurn turn) ? arcs.ConvertAll(arc => turn.Turn(arc)) : new List<OrbitSegment>();

        protected override List<OrbitSegment> Changed(List<OrbitSegment> drawn)
        {
            List<OrbitSegment> own = ArcsOn(drawn);
            if (own.Count == 0 || !TryTurnOf(drawn, out TrajectoryMath.AxisTurn turn))
                return null;
            List<OrbitSegment> changed = AimedCoast.Replace(drawn, own, FromUT, untilUT);
            // A launch to another planet flies an orbit over a burn too, where the recording has only samples.
            List<OrbitSegment> between = changed.FindAll(s => s.startUT >= FromUT && s.endUT <= untilUT
                && s.bodyName == ask.Body.BodyName && !own.Exists(arc => arc.startUT < s.endUT && arc.endUT > s.startUT));
            List<OrbitSegment> moved = between.Count == 0 ? null : ArcsOf(ask, between, FromUT, untilUT, (p, ut) => turn.Rotate(Moved(ask, FromUT, turn.Inverse().Rotate(p), ut)));
            return moved == null ? changed : AimedCoast.Replace(changed, moved, FromUT, untilUT);
        }

        protected override List<OrbitSegment> OwnCoasts(List<OrbitSegment> drawn) => ArcsOn(drawn);

        protected override long PathKey
        {
            get
            {
                Vector3d now = ask.Now.GetPositionAtUT(ask.MeetingUT);
                unchecked
                {
                    long key = BitConverter.DoubleToInt64Bits(FromUT) * 1000003L ^ BitConverter.DoubleToInt64Bits(now.x);
                    return (key * 1000003L ^ BitConverter.DoubleToInt64Bits(now.y)) * 1000003L ^ BitConverter.DoubleToInt64Bits(now.z);
                }
            }
        }

        protected override void Place(
            List<TrackSection> flown, List<TrajectoryPoint> flat, List<OrbitSegment> orbits,
            out List<TrackSection> sections, out List<TrajectoryPoint> points)
        {
            // The samples can be handed out turned otherwise than the orbits.
            TrajectoryMath.AxisTurn samples = StationLeaveCoast.SampleTurnBetween(ask.Ship.TrackSections, flown, FromUT, untilUT, ask.Body);
            List<OrbitSegment> own = ArcsOn(orbits);
            List<TrajectoryPoint> Moves(List<TrajectoryPoint> list, List<TrackSection> flatSections)
                => StationLeaveCoast.Place(list, flatSections, ask.Body, FromUT, untilUT, p => PlaceAt(p, samples));
            sections = null;
            for (int i = 0; flown != null && i < flown.Count; i++)
            {
                TrackSection s = flown[i];
                if (s.endUT < FromUT || s.startUT > untilUT)
                    continue;
                if (s.referenceFrame == ReferenceFrame.Relative)
                    s.bodyFixedFrames = Moves(s.bodyFixedFrames, null) ?? s.bodyFixedFrames;
                else
                {
                    s.frames = Moves(s.frames, null) ?? s.frames;
                    if (s.referenceFrame == ReferenceFrame.OrbitalCheckpoint && s.checkpoints != null)
                        s.checkpoints = AimedCoast.Replace(s.checkpoints, own, s.startUT, s.endUT);
                }
                sections = sections ?? new List<TrackSection>(flown);
                sections[i] = s;
            }
            points = Moves(flat, flown);
        }

        private Vector3d PlaceAt(TrajectoryPoint p, in TrajectoryMath.AxisTurn turn)
        {
            foreach (OrbitSegment arc in arcs)
                if (p.ut >= arc.startUT - TrajectoryMath.EdgeHoleSeconds && p.ut <= arc.endUT + TrajectoryMath.EdgeHoleSeconds
                    && TwoBodyOrbit.TryCreateFromSegmentStoredFrame(arc, ask.Body.GravParameter, out TwoBodyOrbit orbit))
                    return turn.Rotate(toRecorded.Rotate(orbit.GetPositionAtUT(p.ut)));
            return turn.Rotate(Moved(recorded?.ask ?? ask, FromUT, turn.Inverse().Rotate(StationLeaveCoast.Lift(p, ask.Body)), p.ut));
        }

        internal string Describe()
        {
            var ic = CultureInfo.InvariantCulture;
            return "slides over from ut=" + FromUT.ToString("F1", ic) + " to " + ask.ArrivesUT.ToString("F1", ic)
                + ", " + MetersPerSecond.ToString("F1", ic) + "m/s at most";
        }
    }
}
