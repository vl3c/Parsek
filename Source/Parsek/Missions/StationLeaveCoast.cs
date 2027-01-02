using System;
using System.Collections.Generic;
using System.Globalization;
using Parsek.Reaim;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    /// <summary>
    /// The first coast after an undock, aimed for one launch so that it starts at the station where that one is now
    /// and joins the ship's own path at its end: <see cref="StationApproachCoast"/> run backwards. The station's orbit
    /// is a little stretched or tilted against the turned recording, so on its own path the ship would have to slide
    /// kilometres over in the few seconds it was recorded beside the station. Instead what was flown from the undock
    /// to that coast (the drift beside the station, a burn) moves along with the station. A flight that ends on that
    /// coast has no path left to join and flies on from the station as it is.
    ///
    /// Frame: the stored element frame about the UNTURNED planet, as the recording has it. A list of orbits that a
    /// launch already hands out turned is told by its first coast, and gets the aimed ones turned alike. Pure.
    /// </summary>
    internal sealed partial class StationLeaveCoast : LaunchPathChange
    {
        // An orbit that is the recorded one turned, up to rounding.
        private const double SameShapeMeters = 5.0;
        private const double SameShapeMetersPerSecond = 0.05;
        private const double SameShapeRadians = 1e-4;
        private const double SamePoleHeightMeters = 1.0;
        // From tens of km aside an orbit as long as the planned one is stretched: lower by this share of its lowest height at most, and
        // out of the air (StaysUp).
        private const double MostLowerShare = 0.25;
        // Pieces of one orbit differ by rounding alone, half a millimetre at most: then the first one counts.
        private const double AsGoodAMatch = 1e-4;
        // A launch that is aimed on this very coast already starts it where it was recorded.
        private const double SamePlaceMeters = 2000.0;

        // How close together the burns of the wider search are looked for: a twelfth of a lap, and at most 36 joins.
        private const double PlacesPerLap = 12.0, MostPlaces = 36.0;

        /// <summary>What a leave is solved from.</summary>
        internal struct LeaveAsk
        {
            internal Recording Ship;
            /// <summary>The orbits recorded of the ship over several recordings, and when the last of them ends; null for those of
            /// <see cref="Ship"/> alone.</summary>
            internal List<OrbitSegment> RecordedOrbits;
            internal double RecordedUntilUT;
            /// <summary>The turn the launch hands out the samples beside the station with. Those of the recordings the ship goes on in
            /// have it too; there it is not read off their samples, as one of them may lie on a turn of its own after a wait, or be
            /// moved onto the next station.</summary>
            internal TrajectoryMath.AxisTurn SampleTurn;

            internal List<OrbitSegment> Recorded => RecordedOrbits ?? Ship.OrbitSegments;
            internal double ShipEndUT => RecordedOrbits != null ? RecordedUntilUT : Ship.EndUT;
            /// <summary>The orbits the launch flies without this.</summary>
            internal List<OrbitSegment> Orbits;
            internal BodyRotation Body;
            internal double LowestRadius;
            /// <summary>The stretch recorded beside the station, from the undock on.</summary>
            internal double StartUT, EndUT;
            /// <summary>The last recorded time the path may be joined at.</summary>
            internal double UntilUT;
            /// <summary>The last recorded time it may slide to, in this recording or in those of the same ship that follow it. Zero for
            /// <see cref="UntilUT"/>.</summary>
            internal double SlidesUntilUT;
            /// <summary>Whether nothing is flown after the ship's recording.</summary>
            internal bool EndsThere;
            /// <summary>The station now and as the recording had it, at recorded times.</summary>
            internal TwoBodyOrbit Now, Then;
            internal double OffsetSeconds;
            internal SpeedLimits Limits;
            /// <summary>Whether a ship that no coast brings back to its own path slides over to it.</summary>
            internal bool MaySlide;
            /// <summary>Whether a burn right after the undock is enough to look at: what the reach of a ship is judged by, about once a
            /// second beside a station that moves (<see cref="StationReach"/>).</summary>
            internal bool PlainSearchOnly;
            /// <summary>For <see cref="TryWaitAside"/>: the recorded time stands here for so long, and the orbit it circles on. The
            /// orbit it goes on by from there, where that is another one
            /// (<see cref="IAimedLaunch.OrbitLeftOn"/>).</summary>
            internal double StandsAtUT, StandsSeconds;
            internal OrbitSegment CirclesOn;
            /// <summary><see cref="LoopInsert.BeginsAside"/> of that wait.</summary>
            internal Vector3d CirclesAside;
            internal OrbitSegment? LeftOn;
        }

        // One aimed coast, of the recorded path.
        private struct LeaveLeg
        {
            internal double StartUT, EndUT;
            internal TwoBodyOrbit Orbit;
        }

        private readonly LeaveAsk ask;
        private readonly List<LeaveLeg> legs;
        private readonly long pathKey;

        internal double StartUT => ask.StartUT;
        internal double EndUT => ask.EndUT;
        internal double OffsetSeconds => ask.OffsetSeconds;
        /// <summary>Recorded time from which on the ship is on its own path again.</summary>
        internal double JoinUT { get; }
        internal double CostMetersPerSecond { get; }
        internal double GapMeters { get; }
        /// <summary>Whether the last coast goes on to the end of the drawn path, which nothing follows.</summary>
        internal bool FliesFree { get; }
        // Until when the ship slides over to its own path; not a number when a coast brings it there.
        private readonly double slidesUntilUT;
        // How far it is from its own path up to where it circles, and from there on; it slides after the wait.
        private StationAside beforeWait, afterWait;
        // The way round it slides; null where a coast brings it there or it waits aside.
        private StationWayRound wayRound;

        /// <summary>Whether the ship slides over to its own path: no coast brings it there.</summary>
        internal bool Slides => !double.IsNaN(slidesUntilUT);

        /// <summary>The recorded dates between which it slides back; not a number when a coast brings it there.</summary>
        internal double SlidesFromUT => double.IsNaN(slidesUntilUT) ? double.NaN : ask.EndUT;
        internal double SlidesUntilUT => slidesUntilUT;

        private StationLeaveCoast(in LeaveAsk ask, List<LeaveLeg> legs, bool fliesFree, double cost, double slidesUntilUT = double.NaN)
        {
            this.ask = ask;
            this.legs = legs;
            this.slidesUntilUT = slidesUntilUT;
            FliesFree = fliesFree;
            JoinUT = double.IsNaN(slidesUntilUT) ? legs[legs.Count - 1].EndUT : slidesUntilUT;
            CostMetersPerSecond = cost;
            GapMeters = Shift(ask, ask.EndUT).magnitude;
            unchecked
            {
                long key = BitConverter.DoubleToInt64Bits(ask.OffsetSeconds);
                key = key * 1000003L ^ BitConverter.DoubleToInt64Bits(ask.Now.SemiMajorAxis);
                key = key * 1000003L ^ BitConverter.DoubleToInt64Bits(ask.Now.MeanAnomalyAtEpoch);
                pathKey = key * 1000003L ^ BitConverter.DoubleToInt64Bits(JoinUT);
            }
        }

        private StationLeaveCoast(StationLeaveCoast whole, Recording ship, double untilUT)
        {
            ask = whole.ask;
            ask.Ship = ship;
            ask.RecordedOrbits = null;
            legs = new List<LeaveLeg>();
            foreach (LeaveLeg of in whole.legs)
            {
                LeaveLeg leg = of;
                leg.StartUT = Math.Max(leg.StartUT, ship.StartUT);
                leg.EndUT = Math.Min(leg.EndUT, untilUT);
                if (leg.EndUT > leg.StartUT)
                    legs.Add(leg);
            }
            slidesUntilUT = whole.slidesUntilUT;
            beforeWait = whole.beforeWait;
            afterWait = whole.afterWait;
            wayRound = whole.wayRound;
            FliesFree = whole.FliesFree && legs.Count > 0 && legs[legs.Count - 1].EndUT == whole.legs[whole.legs.Count - 1].EndUT;
            JoinUT = whole.JoinUT;
            CostMetersPerSecond = whole.CostMetersPerSecond;
            GapMeters = whole.GapMeters;
            pathKey = whole.pathKey;
            movesSamplesAlone = OwnRecorded().Count == 0;
            List<ShipCoast> recorded = whole.OwnRecorded(), coasts =
                ShipCoast.ReadCoasts(whole.ask.Orbits, ask.Body.BodyName, ask.Body.GravParameter, ask.EndUT, ask.UntilUT);
            if (recorded.Count > 0 && coasts.Count > 0 && TryTurnBetween(whole.ask, recorded[0], coasts[0], out TrajectoryMath.AxisTurn turn, out _))
                turnOfAll = turn;
        }

        /// <summary>This leave as <paramref name="ship"/> flies it, one of the recordings it goes over, drawn until
        /// <paramref name="untilUT"/>.</summary>
        internal StationLeaveCoast In(Recording ship, double untilUT) => new StationLeaveCoast(this, ship, untilUT);

        // The turn the launch flies all the recordings of this leave with.
        private readonly TrajectoryMath.AxisTurn? turnOfAll;

        // A recording that ends beside the station has no orbit of its own.
        private readonly bool movesSamplesAlone;

        protected override bool MovesSamplesAlone => movesSamplesAlone;

        private List<ShipCoast> OwnRecorded()
            => ShipCoast.ReadCoasts(ask.Recorded, ask.Body.BodyName, ask.Body.GravParameter, ask.EndUT, ask.UntilUT);

        // How far the station stands from its recorded place when the ship is drawn at recorded time ut.
        private static Vector3d Shift(in LeaveAsk ask, double ut) => ask.Now.GetPositionAtUT(ut) - ask.Then.GetPositionAtUT(ut);

        private static Vector3d ShiftRate(in LeaveAsk ask, double ut) => Shift(ask, ut + 0.5) - Shift(ask, ut - 0.5);

        // A place of the ship's own path then, moved with the station or as far as the ship has not slid back yet.
        private static Vector3d Moved(
            in LeaveAsk ask, double slidesUntilUT, StationWayRound round, Vector3d place, double ut)
            => double.IsNaN(slidesUntilUT) ? place + Shift(ask, ut)
                : StationApproachCoast.SlidOver(place, ask.Then.GetPositionAtUT(ut), ask.Now.GetPositionAtUT(ut),
                    1.0 - StationApproachCoast.Eased((ut - ask.EndUT) / (slidesUntilUT - ask.EndUT)), round, ut);

        /// <summary>
        /// The leave of a ship that begins to circle too soon after the undock to slide back before: it stays as far round the body
        /// from its own path as the station was, circles there, on an orbit as long as the planned one, and slides back after it. Null with <paramref name="reason"/> where it cannot.
        /// </summary>
        internal static StationLeaveCoast TryWaitAside(in LeaveAsk ask, out string reason)
        {
            double mu = ask.Body.GravParameter, gap = Shift(ask, ask.EndUT).magnitude;
            double until = Math.Min(LastRoundTheBody(ask), ask.StandsAtUT + StationApproachCoast.SlideSecondsFor(gap));
            List<ShipCoast> recorded = ShipCoast.ReadCoasts(ask.Recorded, ask.Body.BodyName, mu, ask.EndUT, ask.UntilUT);
            List<ShipCoast> coasts = ShipCoast.ReadCoasts(ask.Orbits, ask.Body.BodyName, mu, ask.EndUT, ask.UntilUT);
            if (!(ask.StandsAtUT > ask.EndUT) || !(until - ask.StandsAtUT >= StationApproachCoast.ShortestCoastSeconds))
                return Refuse("too little time after its wait", out reason);
            if (recorded.Count == 0 || coasts.Count == 0 || !TryTurnBetween(ask, recorded[0], coasts[0], out TrajectoryMath.AxisTurn turn, out _))
                return Refuse("no coast after its wait, or not the recorded one", out reason);
            TrajectoryMath.AxisTurn back = turn.Inverse();
            LeaveAsk of = ask;
            var before = new StationAside(ask.Then.GetPositionAtUT(ask.EndUT), ask.Now.GetPositionAtUT(ask.EndUT));
            StationAside after = before;
            Vector3d MovedAside(Vector3d place, double ut) => Moved(of, until, before, after, back.Rotate(place), ut);

            var sorted = new List<OrbitSegment>(ask.Orbits);
            sorted.SortCounted((x, y) => x.startUT.CompareTo(y.startUT));
            if (!TwoBodyOrbit.TryCreateFromSegmentStoredFrame(ask.CirclesOn, mu, out TwoBodyOrbit planned)
                || !TryAside(ask, before, ask.CirclesOn, ask.CirclesAside, out TwoBodyOrbit circles)
                || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(ask.LeftOn ?? ask.CirclesOn, mu, out TwoBodyOrbit goesOn))
                return Refuse("it cannot circle beside its own path", out reason);
            // Too short a wait to come that low is none of its business.
            if (!StationApproachCoast.StaysUp(planned, circles, ask.StandsAtUT, ask.StandsAtUT + Math.Min(ask.StandsSeconds, circles.Period), ask.LowestRadius))
                return Refuse("it would circle too low beside its own path", out reason);
            after = AsideAfter(planned, circles, goesOn, ask.LeftOn.HasValue ? Vector3d.zero : ask.CirclesAside, ask.StandsAtUT, ask.StandsSeconds);
            if (!TryAside(ask, after, ask.LeftOn ?? ask.CirclesOn, ask.LeftOn.HasValue ? Vector3d.zero : ask.CirclesAside, out _))
                return Refuse("it cannot go on beside its own path", out reason);
            List<OrbitSegment> arcs = StationApproachCoast.SlideArcs(
                sorted, ask.EndUT, ask.StandsAtUT, ask.Body.BodyName, mu,
                (place, ut) => Moved(of, until, before, before, back.Rotate(place), ut), count: 1);
            List<OrbitSegment> slide = StationApproachCoast.SlideArcs(sorted, ask.StandsAtUT, until, ask.Body.BodyName, mu, MovedAside);
            if (arcs == null || slide == null)
                return Refuse("no arcs between its places", out reason);
            arcs.AddRange(slide);
            var legs = new List<LeaveLeg>();
            foreach (OrbitSegment arc in arcs)
            {
                if (!TwoBodyOrbit.TryCreateFromSegmentStoredFrame(arc, mu, out TwoBodyOrbit orbit))
                    return Refuse("no arcs between its places", out reason);
                legs.Add(new LeaveLeg { StartUT = arc.startUT, EndUT = arc.endUT, Orbit = orbit });
            }
            reason = null;
            return new StationLeaveCoast(ask, legs, false, StationApproachCoast.SlideSpeed(gap, until - ask.StandsAtUT), until)
            {
                beforeWait = before, afterWait = after,
            };
        }

        // Where the wait is no whole lap, what is flown after it is turned to begin where it ends, so how far aside the ship is then
        // is told by the two orbits it waited on, turned alike.
        private static StationAside AsideAfter(
            in TwoBodyOrbit planned, in TwoBodyOrbit flown, in TwoBodyOrbit goesOn, Vector3d goesOnAside, double atUT, double seconds)
        {
            planned.GetStateAtUT(atUT + seconds, out Vector3d ends, out Vector3d endSpeed);
            goesOn.GetStateAtUT(atUT, out Vector3d begins, out Vector3d beginSpeed);
            begins += OrbitPointJoin.ToFrame(goesOnAside, begins, beginSpeed);
            // Most waits end as far over the equator as they begin, for a turn about the pole, wherever the ship is headed by then.
            TrajectoryMath.AxisTurn turn = Math.Abs(ends.z - begins.z) < SamePoleHeightMeters && Math.Abs(ends.magnitude - begins.magnitude) < SamePoleHeightMeters
                ? TrajectoryMath.AxisTurn.About(new Vector3d(0.0, 0.0, 1.0), (Math.Atan2(begins.y, begins.x) - Math.Atan2(ends.y, ends.x)) * (180.0 / Math.PI))
                : TrajectoryMath.AxisTurn.Onto(ends, endSpeed, begins, beginSpeed);
            return new StationAside(begins, turn.Rotate(flown.GetPositionAtUT(atUT + seconds)));
        }

        // A place of the ship's own path, as far aside as it is then. Beside the station it is moved along with it, not turned.
        private static Vector3d Moved(in LeaveAsk ask, double slidesUntilUT, in StationAside before, in StationAside after, Vector3d place, double ut)
        {
            if (ut <= ask.EndUT)
                return place + Shift(ask, ut);
            if (ut >= ask.StandsAtUT - AtTheStandSeconds)
                return after.Moved(place, 1.0 - StationApproachCoast.Eased((ut - ask.StandsAtUT) / (slidesUntilUT - ask.StandsAtUT)));
            return before.MovedFromStation(place, ask.Then.GetPositionAtUT(ut), 1.0 - StationApproachCoast.Eased((ut - ask.EndUT) / (ask.StandsAtUT - ask.EndUT)));
        }

        /// <summary>The leave of <paramref name="ask"/>, or null with <paramref name="reason"/>.</summary>
        internal static StationLeaveCoast TrySolve(in LeaveAsk ask, out string reason)
        {
            reason = null;
            double gap = Shift(ask, ask.EndUT).magnitude;
            if (!(gap > StationApproachCoast.SmallestGapMeters))
                return Refuse("the station stands where it was recorded", out reason);
            double mu = ask.Body.GravParameter;
            List<ShipCoast> recorded =
                ShipCoast.ReadCoasts(ask.Recorded, ask.Body.BodyName, mu, ask.EndUT, ask.UntilUT);
            List<ShipCoast> coasts =
                ShipCoast.ReadCoasts(ask.Orbits, ask.Body.BodyName, mu, ask.EndUT, ask.UntilUT);
            if (recorded.Count == 0 || coasts.Count == 0)
                return Refuse("no coast after the undock", out reason);
            if (!TryTurnBetween(ask, recorded[0], coasts[0], out TrajectoryMath.AxisTurn turn, out bool ofLaterPiece))
                return Refuse("the first coast is not the recorded one", out reason);
            TrajectoryMath.AxisTurn back = turn.Inverse();
            // Drawn on a later piece of the coast: only the first one starts where the ship left the station.
            TwoBodyOrbit? leaves = ofLaterPiece ? recorded[0].First : (TwoBodyOrbit?)null;

            List<LeaveLeg> best = null;
            double cost = double.NaN;
            bool free = false;
            for (int last = 0; last < coasts.Count && last < StationApproachCoast.MostCoasts; last++)
            {
                bool ends = ask.EndsThere && last == coasts.Count - 1 && coasts[last].EndUT >= ask.ShipEndUT - 1.0;
                for (int k = StationApproachCoast.StartsPerCoast; k >= 1; k--)
                {
                    double end = coasts[last].StartUT
                        + (coasts[last].EndUT - coasts[last].StartUT) * k / StationApproachCoast.StartsPerCoast;
                    if (!ends && end - coasts[last].StartUT < StationApproachCoast.ShortestCoastSeconds)
                        break;
                    if (TrySolveTo(ask, coasts, back, leaves, last, end, ends, out List<LeaveLeg> legs, out double costs) && !(costs >= cost))
                    {
                        best = legs;
                        cost = costs;
                        free = ends;
                    }
                    if (ends)
                        break;
                }
                if (cost <= StationApproachCoast.CheapMetersPerSecond)
                    break;
            }
            if (best == null && !ask.PlainSearchOnly)
                best = SearchBurnTimes(ask, coasts, back, leaves, out cost);
            if (best != null)
                return new StationLeaveCoast(ask, best, free, cost);
            if (!ask.MaySlide)
                return Refuse("no coast joins the ship's own path", out reason);
            return TrySlide(ask, back, gap, out StationLeaveCoast slide, out string why) ? slide
                : Refuse("no coast joins the ship's own path, and it does not slide over to it: " + why, out reason);
        }

        // Keeps the ship on its own path, moved with the station it leaves, and moves it back within minutes.
        private static bool TrySlide(in LeaveAsk ask, in TrajectoryMath.AxisTurn back, double gap, out StationLeaveCoast slide, out string why)
        {
            slide = null;
            why = "something leaves it, or it waits, too soon";
            double last = LastRoundTheBody(ask);
            if (ask.SlidesUntilUT > 0.0)
                last = last < ask.UntilUT ? Math.Min(last, ask.SlidesUntilUT) : ask.SlidesUntilUT;
            double until = Math.Min(last, ask.EndUT + StationApproachCoast.SlideSecondsFor(gap));
            if (!(until - ask.EndUT >= StationApproachCoast.ShortestCoastSeconds))
                return false;
            LeaveAsk of = ask;
            TrajectoryMath.AxisTurn turn = back;
            var round = new StationWayRound(ask.Then, ask.Now, ask.EndUT);
            List<OrbitSegment> arcs = StationApproachCoast.SlideArcs(
                ask.Orbits, ask.EndUT, until, ask.Body.BodyName, ask.Body.GravParameter,
                (place, ut) => Moved(of, until, round, turn.Rotate(place), ut));
            why = "no arcs between its places";
            if (!TryLegs(ask, arcs, out List<LeaveLeg> legs))
                return false;
            slide = new StationLeaveCoast(ask, legs, false, StationApproachCoast.SlideSpeed(gap, until - ask.EndUT), until) { wayRound = round };
            return true;
        }

        private static bool TryLegs(in LeaveAsk ask, List<OrbitSegment> arcs, out List<LeaveLeg> legs)
        {
            legs = new List<LeaveLeg>();
            foreach (OrbitSegment arc in arcs ?? new List<OrbitSegment>())
            {
                if (!TwoBodyOrbit.TryCreateFromSegmentStoredFrame(arc, ask.Body.GravParameter, out TwoBodyOrbit orbit))
                    return false;
                legs.Add(new LeaveLeg { StartUT = arc.startUT, EndUT = arc.endUT, Orbit = orbit });
            }
            return arcs != null;
        }

        // The path is slid round the body the station goes round, so the ship is back on it before it leaves that body.
        private static double LastRoundTheBody(in LeaveAsk ask)
        {
            double leaves = ask.UntilUT;
            foreach (OrbitSegment s in ask.Orbits)
                if (s.startUT > ask.EndUT && !string.Equals(s.bodyName, ask.Body.BodyName, StringComparison.Ordinal))
                    leaves = Math.Min(leaves, s.startUT);
            return leaves;
        }

        // A station on a stretched orbit that the launch meets at another place of it leaves the ship an orbit stretched another
        // way. Turning it costs least where the two orbits come close, so the ship may stay on the station's orbit for a part
        // of a lap first, and the join is looked for at more places. Asked only when the plain search finds nothing, so a leave
        // that has a coast keeps it.
        private static List<LeaveLeg> SearchBurnTimes(
            in LeaveAsk ask, List<ShipCoast> coasts, in TrajectoryMath.AxisTurn back, TwoBodyOrbit? leaves, out double cost)
        {
            cost = double.NaN;
            List<LeaveLeg> best = null;
            for (int last = 0; last < coasts.Count && last < StationApproachCoast.MostCoasts && best == null; last++)
            {
                ShipCoast coast = coasts[last];
                double length = coast.EndUT - coast.StartUT, lap = coast.First.IsElliptic ? coast.First.Period : length;
                double step = Math.Max(lap / PlacesPerLap, length / MostPlaces);
                for (double burn = 0.0; burn < Math.Min(lap, length); burn += step)
                    for (double end = coast.EndUT; end - coast.StartUT - burn >= Math.Max(step, StationApproachCoast.ShortestCoastSeconds); end -= step)
                        if (TrySolveTo(ask, coasts, back, leaves, last, end, false, out List<LeaveLeg> legs, out double costs, burn) && !(costs >= cost))
                        {
                            best = legs;
                            cost = costs;
                        }
            }
            return best;
        }

        private static StationLeaveCoast Refuse(string why, out string reason)
        {
            reason = why;
            return null;
        }

        private static bool TrySolveTo(
            in LeaveAsk ask, List<ShipCoast> coasts, in TrajectoryMath.AxisTurn back, TwoBodyOrbit? leaves, int last,
            double endUT, bool free, out List<LeaveLeg> legs, out double costs, double burnAfterSeconds = 0.0)
        {
            legs = new List<LeaveLeg>();
            costs = 0.0;
            double mu = ask.Body.GravParameter;
            for (int i = 0; i <= last; i++)
            {
                ShipCoast coast = coasts[i];
                double start = coast.StartUT, end = i == last ? endUT : coast.EndUT;
                coast.First.GetStateAtUT(start, out Vector3d p0, out Vector3d v0);
                p0 = back.Rotate(p0);
                v0 = back.Rotate(v0);
                if (i == 0 && leaves.HasValue)
                    leaves.Value.GetStateAtUT(start, out p0, out v0);
                p0 += Shift(ask, start);
                v0 += ShiftRate(ask, start);
                TwoBodyOrbit orbit;
                if (i == last && burnAfterSeconds > 0.0)
                {
                    if (!TwoBodyOrbit.TryCreate(p0, v0, mu, start, out orbit)
                        || !StationApproachCoast.StaysUp(coast.First, orbit, start, start + burnAfterSeconds, ask.LowestRadius))
                        return false;
                    legs.Add(new LeaveLeg { StartUT = start, EndUT = start + burnAfterSeconds, Orbit = orbit });
                    start += burnAfterSeconds;
                    orbit.GetStateAtUT(start, out p0, out v0);
                }
                if (i == last && free)
                {
                    if (!TwoBodyOrbit.TryCreate(p0, v0, mu, start, out orbit))
                        return false;
                }
                else
                {
                    (i == last && end < coast.EndUT ? coast.First : coast.Last).GetStateAtUT(end, out Vector3d p1, out Vector3d v1);
                    p1 = back.Rotate(p1);
                    v1 = back.Rotate(v1);
                    if (i < last)
                    {
                        p1 += Shift(ask, end);
                        v1 += ShiftRate(ask, end);
                    }
                    if (!ShipCoast.TryAim(p0, v0, start, p1, end, mu, ask.Limits.Aiming, out orbit))
                        return false;
                    orbit.GetStateAtUT(start, out _, out Vector3d from);
                    orbit.GetStateAtUT(end, out _, out Vector3d to);
                    costs += (from - v0).magnitude + (to - v1).magnitude;
                }
                // One that flies on goes round as often as it likes.
                double seen = i == last && free && orbit.IsElliptic ? Math.Max(end, start + orbit.Period) : end;
                if (!(costs <= ask.Limits.Aiming)
                    || !StationApproachCoast.StaysUp(coast.First, orbit, start, seen, ask.LowestRadius))
                    return false;
                legs.Add(new LeaveLeg { StartUT = start, EndUT = end, Orbit = orbit });
            }
            return legs.Count > 0;
        }

        // The turn a list of orbits has against the recorded one, read off the coast both start with. A joined coast is
        // drawn on the piece flown longest (TrajectoryMath.CoalesceSameOrbitFragments), which need not be the first.
        private static bool TryTurnBetween(
            in LeaveAsk ask, in ShipCoast recorded, in ShipCoast drawn, out TrajectoryMath.AxisTurn turn, out bool ofLaterPiece)
        {
            turn = NoTurn;
            ofLaterPiece = false;
            double at = Math.Max(recorded.StartUT, drawn.StartUT);
            if (!(at < Math.Min(recorded.EndUT, drawn.EndUT)))
                return false;
            recorded.First.GetStateAtUT(at, out Vector3d p, out Vector3d v);
            drawn.First.GetStateAtUT(at, out Vector3d q, out Vector3d w);
            double best = Mismatch(p, v, q, w);
            Vector3d from = p, going = v;
            foreach (OrbitSegment piece in ask.Recorded)
                if (piece.startUT < recorded.EndUT && piece.endUT > recorded.StartUT
                    && string.Equals(piece.bodyName, ask.Body.BodyName, StringComparison.Ordinal)
                    && TwoBodyOrbit.TryCreateFromSegmentStoredFrame(piece, ask.Body.GravParameter, out TwoBodyOrbit orbit))
                {
                    orbit.GetStateAtUT(at, out Vector3d r, out Vector3d s);
                    double miss = Mismatch(r, s, q, w);
                    if (!(miss < best - AsGoodAMatch))
                        continue;
                    best = miss;
                    from = r;
                    going = s;
                    ofLaterPiece = true;
                }
            if (!(best < 1.0))
                return (p - q).magnitude < SamePlaceMeters;
            if (!IsSamePlace(from, going, q, w))
                turn = TrajectoryMath.AxisTurn.Onto(from, going, q, w);
            return true;
        }

        // How far q, w is from being p, v turned, as a part of what is allowed; 1 where it is not. A piece a metre higher
        // is within the limits too, but turned onto it the ship would start as far ahead or behind as its laps left it.
        internal static double Mismatch(Vector3d p, Vector3d v, Vector3d q, Vector3d w)
        {
            double miss = Math.Max(Math.Abs(p.magnitude - q.magnitude) / SameShapeMeters, Math.Abs(v.magnitude - w.magnitude) / SameShapeMetersPerSecond);
            if (!IsSamePlace(p, v, q, w))
                miss = Math.Max(miss, Math.Abs(Vector3d.Dot(p, v) - Vector3d.Dot(q, w)) / (SameShapeRadians * p.magnitude * v.magnitude));
            return miss < 1.0 ? miss : 1.0;
        }

        internal static bool IsSamePlace(Vector3d p, Vector3d v, Vector3d q, Vector3d w)
            => (p - q).magnitude < SameShapeMeters && (v - w).magnitude < SameShapeMetersPerSecond;

        // ------------------------------------------------------------------ what the launch draws

        protected override List<OrbitSegment> Changed(List<OrbitSegment> drawn)
            => TryTurnOf(drawn, out TrajectoryMath.AxisTurn turn)
                ? AimedCoast.Replace(drawn, AimedOrbits(turn, drawn), ask.EndUT, double.PositiveInfinity) : null;

        private bool TryTurnOf(List<OrbitSegment> drawn, out TrajectoryMath.AxisTurn turn)
        {
            turn = NoTurn;
            double mu = ask.Body.GravParameter;
            List<ShipCoast> theirs =
                ShipCoast.ReadCoasts(drawn, ask.Body.BodyName, mu, ask.EndUT, ask.UntilUT);
            List<ShipCoast> own = OwnRecorded();
            if (theirs.Count == 0 || own.Count == 0)
                return false;
            if (TryTurnBetween(ask, own[0], theirs[0], out turn, out _))
                return true;
            // After its burn the launch may fly an orbit of its own, as to a moon it is aimed at, from the recorded place.
            double at = Math.Max(own[0].StartUT, theirs[0].StartUT);
            if (!turnOfAll.HasValue || (turnOfAll.Value.Rotate(own[0].First.GetPositionAtUT(at)) - theirs[0].First.GetPositionAtUT(at)).magnitude > SamePlaceMeters)
                return false;
            turn = turnOfAll.Value;
            return true;
        }

        // The aimed coasts as segments of a path turned by turn; the last one to the end of the drawn list when it flies free.
        private List<OrbitSegment> AimedOrbits(in TrajectoryMath.AxisTurn turn, List<OrbitSegment> drawn)
        {
            var orbits = new List<OrbitSegment>(legs.Count);
            for (int i = 0; i < legs.Count; i++)
            {
                double end = legs[i].EndUT;
                if (FliesFree && i == legs.Count - 1 && drawn != null)
                    foreach (OrbitSegment s in drawn)
                    {
                        if (!(s.endUT > end))
                            continue;
                        if (s.startUT > end + 1.0 || !string.Equals(s.bodyName, ask.Body.BodyName, StringComparison.Ordinal))
                            break;
                        end = s.endUT;
                    }
                orbits.Add(turn.Turn(BallisticExtrapolator.CreateSegmentStoredFrame(
                    legs[i].Orbit, ask.Body.BodyName, legs[i].StartUT, end)));
            }
            return orbits;
        }

        protected override List<OrbitSegment> OwnCoasts(List<OrbitSegment> drawn)
        {
            TryTurnOf(drawn, out TrajectoryMath.AxisTurn turn);
            return AimedOrbits(turn, drawn);
        }

        protected override long PathKey => pathKey;

        internal override bool TryCircleAside(double atUT, ref OrbitSegment circles, ref OrbitSegment leftOn)
        {
            if (!(ask.StandsAtUT > 0.0) || !(Math.Abs(atUT - ask.StandsAtUT) <= TrajectoryMath.EdgeHoleSeconds)
                || !TryAside(ask, beforeWait, circles, ask.CirclesAside, out TwoBodyOrbit beside))
                return false;
            TwoBodyOrbit from = beside;
            if (!EndsAtTheStand && !TryAside(ask, afterWait, leftOn, ask.LeftOn.HasValue ? Vector3d.zero : ask.CirclesAside, out from))
                return false;
            circles = BallisticExtrapolator.CreateSegmentStoredFrame(beside, ask.Body.BodyName, circles.startUT, circles.endUT);
            leftOn = BallisticExtrapolator.CreateSegmentStoredFrame(from, ask.Body.BodyName, leftOn.startUT, leftOn.endUT);
            return true;
        }

        // An orbit as long as the other one, from as far aside of the ship's own place where the recorded time stands, which `begins` (along
        // the orbit's axes) from the orbit.
        private static bool TryAside(in LeaveAsk ask, in StationAside aside, in OrbitSegment orbit, Vector3d begins, out TwoBodyOrbit beside)
        {
            beside = default(TwoBodyOrbit);
            if (!TwoBodyOrbit.TryCreateFromSegmentStoredFrame(orbit, ask.Body.GravParameter, out TwoBodyOrbit planned))
                return false;
            planned.GetStateAtUT(ask.StandsAtUT, out Vector3d place, out Vector3d velocity);
            return PathCrossOver.TryOrbitAside(
                orbit, planned, ask.StandsAtUT, aside.Moved(place + OrbitPointJoin.ToFrame(begins, place, velocity), 1.0), ask.Body, MostLowerShare, out beside);
        }

        // The clock stands a rounding step before the instant of a wait.
        private const double AtTheStandSeconds = 2e-3;

        // The recording ends where the ship waits, so what is flown after the wait is in the next one: here it never has waited.
        private bool EndsAtTheStand => ask.Ship.EndUT <= ask.StandsAtUT + AtTheStandSeconds;

        // ------------------------------------------------------------------ the samples

        protected override void Place(
            List<TrackSection> flown, List<TrajectoryPoint> flat, List<OrbitSegment> orbits,
            out List<TrackSection> sections, out List<TrajectoryPoint> points)
        {
            TrajectoryMath.AxisTurn samples = SampleTurnOf(flown);
            TryTurnOf(orbits, out TrajectoryMath.AxisTurn turn);
            sections = null;
            for (int i = 0; flown != null && i < flown.Count; i++)
            {
                TrackSection s = flown[i];
                if (s.endUT < ask.StartUT || s.startUT > JoinUT)
                    continue;
                if (s.referenceFrame == ReferenceFrame.Relative)
                    s.bodyFixedFrames = Place(s.bodyFixedFrames, null, samples) ?? s.bodyFixedFrames;
                else
                {
                    s.frames = Place(s.frames, null, samples) ?? s.frames;
                    if (s.referenceFrame == ReferenceFrame.OrbitalCheckpoint && s.checkpoints != null)
                        s.checkpoints = AimedCoast.Replace(s.checkpoints, AimedOrbits(turn, null), s.startUT, s.endUT);
                }
                sections = sections ?? new List<TrackSection>(flown);
                sections[i] = s;
            }
            points = Place(flat, flown, samples);
        }

        private TrajectoryMath.AxisTurn SampleTurnOf(List<TrackSection> flown)
            => ask.Ship.StartUT > ask.EndUT - TrajectoryMath.EdgeHoleSeconds
                ? ask.SampleTurn
                : SampleTurnBetween(ask.Ship.TrackSections, flown, ask.StartUT, ask.EndUT, ask.Body);

        /// <summary>The turn a launch hands out the samples of a recording with, between the two times: read off two of them
        /// that the recording, <paramref name="own"/>, has too.</summary>
        internal static TrajectoryMath.AxisTurn SampleTurnBetween(
            List<TrackSection> own, List<TrackSection> flown, double startUT, double endUT, in BodyRotation body)
        {
            if (flown == null || own == null || ReferenceEquals(flown, own) || flown.Count != own.Count)
                return NoTurn;
            for (int k = 0; k < own.Count; k++)
            {
                List<TrajectoryPoint> was = SamplesOf(own[k]), now = SamplesOf(flown[k]);
                if (was == null || now == null || ReferenceEquals(was, now) || was.Count != now.Count || was.Count < 2
                    || own[k].endUT < startUT || own[k].startUT > endUT)
                    continue;
                Vector3d a = Lift(was[0], body), b = Lift(was[was.Count - 1], body);
                Vector3d c = Lift(now[0], body), d = Lift(now[now.Count - 1], body);
                if ((a - c).magnitude < SameShapeMeters && (b - d).magnitude < SameShapeMeters)
                    return NoTurn;
                return TrajectoryMath.AxisTurn.Onto(a, b - a, c, d - c);
            }
            return NoTurn;
        }

        private static List<TrajectoryPoint> SamplesOf(TrackSection s)
            => s.referenceFrame == ReferenceFrame.Relative ? s.bodyFixedFrames
                : s.referenceFrame == ReferenceFrame.Absolute ? s.frames : null;

        internal static Vector3d Lift(TrajectoryPoint p, in BodyRotation body) => TrajectoryMath.BoundaryFrame.BodyFixedCartesian(
            p.latitude, p.longitude + TrajectoryMath.BoundaryFrame.RotationAngleDegAt(body, p.ut), p.altitude, body.Radius);

        private List<TrajectoryPoint> Place(
            List<TrajectoryPoint> flown, List<TrackSection> flatSections, TrajectoryMath.AxisTurn turn)
            => Place(flown, flatSections, p => PlaceAt(p, turn));

        private List<TrajectoryPoint> Place(
            List<TrajectoryPoint> flown, List<TrackSection> flatSections, Func<TrajectoryPoint, Vector3d> placeAt)
            => Place(flown, flatSections, ask.Body, ask.StartUT, JoinUT, placeAt);

        /// <summary>The samples from <paramref name="fromUT"/> to <paramref name="untilUT"/> put where <paramref name="placeAt"/> has
        /// them, about the unturned planet; null where none is. Pure.</summary>
        internal static List<TrajectoryPoint> Place(
            List<TrajectoryPoint> flown, List<TrackSection> flatSections, in BodyRotation body, double fromUT, double untilUT,
            Func<TrajectoryPoint, Vector3d> placeAt)
        {
            List<TrajectoryPoint> result = null;
            for (int i = 0; flown != null && i < flown.Count; i++)
            {
                TrajectoryPoint p = flown[i];
                // A flat sample can hold metres beside the anchor, not a place.
                if (!(p.ut >= fromUT) || !(p.ut <= untilUT + TrajectoryMath.EdgeHoleSeconds)
                    || !string.Equals(p.bodyName, body.BodyName, StringComparison.Ordinal)
                    || FlatPointFrameDispatch.Classify(flatSections, p, out _) != FlatPointFrame.BodyFixed
                    || !TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(
                        placeAt(p), body, p.ut, out double lat, out double lon, out double alt))
                    continue;
                p.latitude = lat;
                p.longitude = lon;
                p.altitude = alt;
                result = result ?? new List<TrajectoryPoint>(flown);
                result[i] = p;
            }
            return result;
        }

        // On an aimed coast, else beside the station or on a burn that moves along with it.
        private Vector3d PlaceAt(TrajectoryPoint p, in TrajectoryMath.AxisTurn turn)
        {
            foreach (LeaveLeg leg in legs)
                if (IsOn(leg, p.ut))
                    return turn.Rotate(leg.Orbit.GetPositionAtUT(p.ut));
            Vector3d own = turn.Inverse().Rotate(Lift(p, ask.Body));
            return turn.Rotate(ask.StandsAtUT > 0.0 ? Moved(ask, slidesUntilUT, beforeWait, EndsAtTheStand ? beforeWait : afterWait, own, p.ut) : Moved(ask, slidesUntilUT, wayRound, own, p.ut));
        }

        private bool HasStood(double ut) => ask.StandsAtUT > 0.0 && ut >= ask.StandsAtUT - AtTheStandSeconds && !EndsAtTheStand;

        private bool IsOn(in LeaveLeg leg, double ut)
            => (ask.StandsAtUT == 0.0 || HasStood(ut) == leg.EndUT > ask.StandsAtUT + AtTheStandSeconds)
                && ut >= leg.StartUT - TrajectoryMath.EdgeHoleSeconds && ut <= leg.EndUT + TrajectoryMath.EdgeHoleSeconds;

        /// <summary>For a ship that circles before it is back on its own path: how far aside it is at recorded time
        /// <paramref name="ut"/>, all of it from the station (<paramref name="fromUT"/>) to where it circles (<paramref name="untilUT"/>), and less and less from there back to
        /// its own path (<paramref name="back"/>). False for any other. Pure.</summary>
        internal bool TryTellAside(double ut, out StationAside aside, out double fromUT, out double untilUT, out bool back)
        {
            back = HasStood(ut);
            aside = back ? afterWait : beforeWait;
            fromUT = back ? ask.StandsAtUT : ask.EndUT;
            untilUT = back ? slidesUntilUT : ask.StandsAtUT;
            return ask.StandsAtUT > 0.0;
        }

        /// <summary>How a sample of recorded time <paramref name="ut"/> is moved, before the turn of the launch: onto an aimed
        /// coast, or with the station from where it was recorded (<paramref name="stationThen"/>). False for one that stays. Pure.</summary>
        internal bool TryTellMove(double ut, out OrbitSegment? coast, out OrbitSegment stationThen, LaunchPathChange goesOn = null)
        {
            coast = null;
            List<LeaveLeg> legs = (goesOn as GoesOn)?.Legs ?? (goesOn as StationLeaveCoast)?.legs ?? this.legs;
            stationThen = BallisticExtrapolator.CreateSegmentStoredFrame(ask.Then, ask.Body.BodyName, ask.StartUT, JoinUT);
            // From the join on it is on its own path, which the launch may turn another way than the coast before.
            if (!(ut >= ask.StartUT) || !(ut <= JoinUT))
                return false;
            foreach (LeaveLeg leg in legs)
                if (!coast.HasValue && IsOn(leg, ut))
                    coast = BallisticExtrapolator.CreateSegmentStoredFrame(leg.Orbit, ask.Body.BodyName, leg.StartUT, leg.EndUT);
            return true;
        }

        /// <summary>The recorded dates at which the way it is moved changes.</summary>
        internal IEnumerable<double> Changes(LaunchPathChange goesOn = null)
        {
            List<LeaveLeg> legs = (goesOn as GoesOn)?.Legs ?? (goesOn as StationLeaveCoast)?.legs ?? this.legs;
            yield return ask.StartUT;
            yield return ask.EndUT;
            yield return JoinUT;
            if (ask.StandsAtUT > 0.0)
                yield return ask.StandsAtUT;
            foreach (LeaveLeg leg in legs)
            {
                yield return leg.StartUT;
                yield return leg.EndUT;
            }
        }

        internal string Describe()
        {
            var ic = CultureInfo.InvariantCulture;
            if (!double.IsNaN(slidesUntilUT))
                return "no coast joins its own path, " + (ask.StandsAtUT > 0.0 ? "circles aside at ut=" + ask.StandsAtUT.ToString("F1", ic) + ", " : "")
                    + "slides over to it until ut=" + slidesUntilUT.ToString("F1", ic)
                    + ", " + CostMetersPerSecond.ToString("F1", ic) + "m/s at most" + (slidesUntilUT > ask.Ship.EndUT ? ", on in its next recordings" : "");
            return (FliesFree ? "flies on beside it, nothing follows" : "joins its own path at ut=" + JoinUT.ToString("F1", ic))
                + " after " + legs.Count.ToString(ic) + " coast(s), " + CostMetersPerSecond.ToString("F1", ic) + "m/s";
        }
    }
}
