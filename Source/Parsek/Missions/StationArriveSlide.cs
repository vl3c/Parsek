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
            double lastFrom = Math.Min(untilUT, Math.Max(fromUT, ask.MeetingUT - StationWayIn.TakesUpSpeedSeconds));
            List<OrbitSegment> arcs = StationApproachCoast.SlideArcs(sorted, fromUT, lastFrom, ask.Body.BodyName, ask.Body.GravParameter, moved);
            List<OrbitSegment> last = arcs == null ? null : StationApproachCoast.SlideArcs(sorted, lastFrom, untilUT, ask.Body.BodyName, ask.Body.GravParameter, moved,
                Math.Max(1, (int)Math.Ceiling((untilUT - lastFrom) / LastArcSeconds)));
            if (last == null)
                return null;
            arcs.AddRange(last);
            return arcs;
        }

        private static Vector3d Moved(in Ask ask, double fromUT, Vector3d place, double ut)
            => StationWayIn.Moved(place, ask.Then.GetPositionAtUT(ut), ask.Now.GetPositionAtUT(ut), ask.Then.GetPositionAtUT(ask.MeetingUT), ask.Now.GetPositionAtUT(ask.MeetingUT),
                ut, fromUT, ask.ArrivesUT, new StationWayIn { MeetingUT = ask.MeetingUT, LowestRadius = ask.LowestRadius });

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

        /// <summary>How a sample of recorded time <paramref name="ut"/> is moved, before the turn of the launch's samples: onto an arc, or
        /// by <paramref name="wayIn"/> between the stations <paramref name="then"/> and <paramref name="now"/>. False for one that stays. Pure.</summary>
        internal bool TryTellMove(double ut, out OrbitSegment? arc, out OrbitSegment then, out OrbitSegment now, out StationWayIn wayIn)
        {
            Ask told = recorded?.ask ?? ask;
            arc = null;
            then = BallisticExtrapolator.CreateSegmentStoredFrame(told.Then, ask.Body.BodyName, FromUT, untilUT);
            now = BallisticExtrapolator.CreateSegmentStoredFrame(told.Now, ask.Body.BodyName, FromUT, untilUT);
            wayIn = new StationWayIn { MeetingUT = ask.MeetingUT, LowestRadius = ask.LowestRadius };
            if (!(ut >= FromUT) || !(ut <= untilUT))
                return false;
            foreach (OrbitSegment a in arcs)
                if (!arc.HasValue && ut >= a.startUT - TrajectoryMath.EdgeHoleSeconds && ut <= a.endUT + TrajectoryMath.EdgeHoleSeconds)
                    arc = toRecorded.Turn(a);
            return true;
        }

        internal double ArrivesUT => ask.ArrivesUT;

        /// <summary>The recorded dates at which the way it is moved changes.</summary>
        internal IEnumerable<double> Changes()
        {
            yield return FromUT;
            yield return untilUT;
            foreach (OrbitSegment arc in arcs)
            {
                yield return arc.startUT;
                yield return arc.endUT;
            }
        }

        internal string Describe()
        {
            var ic = CultureInfo.InvariantCulture;
            return "slides over from ut=" + FromUT.ToString("F1", ic) + " to " + ask.ArrivesUT.ToString("F1", ic)
                + ", " + MetersPerSecond.ToString("F1", ic) + "m/s at most";
        }
    }
}
