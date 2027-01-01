using System;
using System.Collections.Generic;
using System.Linq;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Reaim
{
    /// <summary>
    /// The way from home to a stop at one of its moons, of a flight that goes on from there to another planet
    /// (route-and-loop-rules.md, "Where a wait goes"): the ship stands on that moon, or stays docked at a station round it, for as
    /// long as the way on needs. So what was flown before the stop is turned and timed for itself: it comes to the moon where
    /// that is then, and leaves home at the last such time before the way on begins.
    /// </summary>
    internal sealed class TourWayThere
    {
        /// <summary>The way as a plan of one piece, which is counted from the stop.</summary>
        internal TourPlan Plan => side.Plan;
        internal TourPiece Piece => side.Piece;
        /// <summary>The way to the stop this one begins at; null when it begins with the flight.</summary>
        internal TourWayThere Before => side.Plan.WayThere;
        /// <summary>True when it waits at more than this stop, or has two things to find in place at its stops.</summary>
        internal bool WaitsAtEachStop => Before != null || side.FitsTwoStops;
        internal TourSide Side => side;
        internal bool AnyTimeWillDo => side.AnyTimeWillDo;
        /// <summary>How long a ship may have to wait until it can be flown.</summary>
        internal double WaitsForSeconds(ITourBodies bodies) => side.AnyTimeWillDo ? 0.0 : side.StepSeconds(bodies);
        internal TourStay Stay { get; private set; }
        /// <summary>The moon it stops at; null for a stop at the planet itself (<see cref="TourPlan.WayOn"/>).</summary>
        internal string Moon { get; private set; }
        /// <summary>The moon it leads to, or from: the one the stop before it is at, for a stop at the planet.</summary>
        internal string MoonOnTheWay => Moon ?? Before?.Moon;
        /// <summary>The orbit of the station the ship is docked with in the stop, through its place at the middle of it.</summary>
        internal OrbitSegment? Docked { get; private set; }

        private TourSide side;

        private const double LeastStaySeconds = TourStay.KeptOnTheGroundSeconds, ClearOfADockSeconds = 1.0;
        // A moon this near to keeping its side to its planet has its ground in place whenever it is in place itself.
        private const double LockedShare = 1e-3;

        /// <summary>One way there of a launch.</summary>
        internal sealed class FlownWay
        {
            /// <summary>The live time of the middle of the stop, how the way there is turned, and its wait in a low orbit.</summary>
            internal TourAim Aim;
            internal double StopUT;
        }

        /// <summary>
        /// Splits the first piece of a flight, <paramref name="whole"/>, at the last stop at a moon that a launch may make
        /// longer: null when it has none, or when the way there needs two things in place that each want their own time. Then
        /// <paramref name="onward"/> is what is flown after it. Pure.
        /// </summary>
        /// <param name="placeAt">Where the ship was at a recorded time, from the centre of the body it was at; null when not known.</param>
        /// <param name="atHome">The stop is one docked round the planet itself, after a launch from its ground.</param>
        /// <param name="atEachStop">The ship may wait at the stops before that one too, where the way there needs more in place.</param>
        internal static TourWayThere Split(TourPlan plan, TourPiece whole, List<OrbitSegment> run, bool atHome, bool atEachStop, IReadOnlyList<KeyValuePair<string, double>> groundTouches,
            IReadOnlyList<KeyValuePair<string, double>> moonsMetByOthers, IReadOnlyList<TourTie> stations,
            IReadOnlyList<GhostPlaybackLogic.LoopUnit.MemberWindow> stands, Func<double, double, bool, bool> alone, ITourBodies bodies,
            Func<string, double, Vector3d?> placeAt, out TourPiece onward)
        {
            onward = null;
            int first = run.FindIndex(s => s.bodyName != whole.Planet);
            if (first < (atEachStop ? 0 : 1) && !atHome || alone == null)
                return null;
            var flight = new Flight(plan, whole, run, atEachStop, groundTouches, moonsMetByOthers, stations, alone, bodies);
            foreach (TourWayThere way in StopsIn(whole, run, atHome ? plan.StartUT : run[first].startUT, whole.ExitUT, atHome, groundTouches, stations, stands, alone, bodies, placeAt))
            {
                if (atHome && (way.Moon != null || way.Stay.OnTheGround) || !(atEachStop
                    ? flight.ComesTo(way, StopsIn(whole, run, plan.StartUT, way.Stay.FromUT, true, groundTouches, stations, stands, alone, bodies, placeAt))
                    : flight.Reads(way, null)))
                    continue;
                onward = new TourPiece { Planet = whole.Planet, FromUT = way.Stay.AtUT, UntilUT = whole.UntilUT, ExitUT = whole.ExitUT,
                    ExitPos = whole.ExitPos, ExitVel = whole.ExitVel, LeadOut = whole.LeadOut };
                return way;
            }
            return null;
        }

        /// <summary>
        /// Splits a flight that never leaves its planet at each of <paramref name="stops"/> (<see cref="StopsAtHome"/>) it needs to wait at: the last one
        /// from which the rest is flown by one turn at one time, and before it as in <see cref="Split"/>. <paramref name="onward"/> is that rest. Null when the
        /// flight has no such stops, or can do with one. Pure.
        /// </summary>
        internal static TourWayThere SplitAtHome(TourPlan plan, TourPiece whole, List<OrbitSegment> run, List<TourWayThere> stops, IReadOnlyList<KeyValuePair<string, double>> groundTouches,
            IReadOnlyList<KeyValuePair<string, double>> moonsMetByOthers, IReadOnlyList<TourTie> stations, Func<double, double, bool, bool> alone, ITourBodies bodies, out TourPlan onward)
        {
            var flight = new Flight(plan, whole, run, true, groundTouches, moonsMetByOthers, stations, alone, bodies);
            foreach (TourWayThere way in stops)
                if ((onward = flight.WayFrom(way)) != null && flight.ComesTo(way, stops))
                    return way;
            onward = null;
            return null;
        }

        // What a flight is split by.
        private sealed class Flight
        {
            private readonly TourPlan plan;
            private readonly TourPiece whole;
            private readonly List<OrbitSegment> run;
            private readonly bool atEachStop;
            private readonly IReadOnlyList<KeyValuePair<string, double>> groundTouches, moonsMetByOthers;
            private readonly IReadOnlyList<TourTie> stations;
            private readonly Func<double, double, bool, bool> alone;
            private readonly ITourBodies bodies;

            internal Flight(TourPlan plan, TourPiece whole, List<OrbitSegment> run, bool atEachStop, IReadOnlyList<KeyValuePair<string, double>> groundTouches,
                IReadOnlyList<KeyValuePair<string, double>> moonsMetByOthers, IReadOnlyList<TourTie> stations, Func<double, double, bool, bool> alone, ITourBodies bodies)
            {
                this.plan = plan;
                this.whole = whole;
                this.run = run;
                this.atEachStop = atEachStop;
                this.groundTouches = groundTouches;
                this.moonsMetByOthers = moonsMetByOthers;
                this.stations = stations;
                this.alone = alone;
                this.bodies = bodies;
            }

            // From the start, or else from the last stop before it from which it does.
            internal bool ComesTo(TourWayThere way, List<TourWayThere> stops)
            {
                if (Reads(way, null))
                    return true;
                foreach (TourWayThere before in stops)
                    if (before.Stay.UntilUT < way.Stay.FromUT && !(before.Moon == null && before.Stay.OnTheGround) && Reads(way, before) && ComesTo(before, stops))
                        return true;
                return false;
            }

            internal bool Reads(TourWayThere way, TourWayThere before)
            {
                way.side = null;
                List<OrbitSegment> flown = run.FindAll(s => s.startUT < way.Stay.AtUT && !(before != null && s.endUT <= before.Stay.AtUT));
                // Past another moon first, or back at one: only one of them would be in place.
                int comes = flown.FindIndex(s => s.bodyName != whole.Planet);
                string moon = way.Moon ?? before?.Moon;
                bool goesToAnother = before?.Moon != null && way.Moon != null && way.Moon != before.Moon;
                if (!goesToAnother && (flown.Exists(s => s.bodyName != whole.Planet && s.bodyName != moon)
                    || way.Moon == null && moon != null && (comes != 0 || flown.FindLastIndex(s => s.bodyName == moon) > flown.FindIndex(s => s.bodyName == whole.Planet))
                    || way.Moon != null && (flown.Count == 0 || flown[flown.Count - 1].bodyName != way.Moon || flown.FindLastIndex(s => s.bodyName == whole.Planet) > comes)))
                    return false;
                TourPlan there = goesToAnother ? BetweenMoons(flown, before, way.Stay.AtUT, way.Moon) : Between(flown, before, way.Stay.AtUT, moon);
                way.side = there != null ? TourSide.Read(there, way.Stay.AtUT, bodies) : null;
                // The stop is made shorter as a whole: laps left out of the first half of it would go twice.
                way.side?.Piece.Cuts.RemoveAll(cut => cut.StartUT + cut.LengthSeconds > way.Stay.FromUT);
                // With nothing to be in place between two waits in laps it is one wait: the part of a lap of each would stay what it is however long the ship waits.
                if (before?.Stay.IsLaps == true && way.Stay.IsLaps && way.side?.TurnsWithNothing == true)
                    return false;
                return way.side != null && (before == null || before.GoesOnAsRoundAs(way.side, bodies)) && !(way.Stay.IsLaps && way.Piece.Axis.HasValue);
            }

            // What is flown after the last stop to wait at; null when one turn at one time cannot do.
            internal TourPlan WayFrom(TourWayThere last)
            {
                List<OrbitSegment> flown = run.FindAll(s => s.endUT > last.Stay.AtUT);
                string moon = flown.Find(s => s.bodyName != whole.Planet).bodyName, other = last.Moon == null ? null : flown.Find(s => s.bodyName != whole.Planet && s.bodyName != last.Moon).bodyName;
                if (other != null)
                    return BetweenMoons(flown, last, plan.EndUT, other) is TourPlan there && there.GoesOnFrom(last, plan, bodies) ? there : null;
                if (flown.Exists(s => s.bodyName != whole.Planet && s.bodyName != moon) || last.Moon != null && moon != last.Moon
                    // Back at the moon it left: only one of the two times it would be in place.
                    || moon != null && flown.FindLastIndex(s => s.bodyName == moon) - flown.FindIndex(s => s.bodyName == moon) + 1 != flown.Count(s => s.bodyName == moon))
                    return null;
                TourPlan on = Between(flown, last, plan.EndUT, moon);
                return on != null && on.GoesOnFrom(last, plan, bodies) ? on : null;
            }

            private TourPlan BetweenMoons(List<OrbitSegment> flown, TourWayThere before, double untilUT, string to)
                => TourPlan.BetweenTwoMoons(plan, whole, flown, untilUT, before, to, groundTouches, moonsMetByOthers, stations, bodies);

            private TourPlan Between(List<OrbitSegment> flown, TourWayThere before, double untilUT, string moon)
                => TourPlan.OfAWayThere(plan, whole, flown, untilUT, moon, moon != null && KeepsItsSide(bodies.Find(moon)), groundTouches,
                    moonsMetByOthers, stations, alone, bodies, before, atEachStop);
        }

        internal static bool KeepsItsSide(TourBody moon) => Math.Abs(moon.DaySeconds - moon.LapSeconds) < LockedShare * moon.LapSeconds;

        /// <summary>A wait in laps round an orbit, of a flight that never leaves its planet.</summary>
        internal static TourWayThere In(TourStay laps) => new TourWayThere { Stay = laps };

        /// <summary>False where the wait here is laps and they could not end where <paramref name="wayOn"/> begins: that has to come at any time, turned
        /// about the pole, as a level orbit looks the same after such a turn alone. In an orbit that all but keeps step with what comes next (the last
        /// laps before a dock) the ship would go round for weeks.</summary>
        internal bool GoesOnAsRoundAs(TourSide wayOn, ITourBodies bodies)
            => !Stay.IsLaps || wayOn.AnyTimeWillDo && !wayOn.Piece.Axis.HasValue && wayOn.MeetsLapsWithinSeconds(Stay.LapSeconds, bodies, asRecorded: true) * LeastShareOfALap < Stay.LapSeconds;

        internal bool TryTakeSide(TourPlan before, ITourBodies bodies) => (side = TourSide.Read(before, Stay.AtUT, bodies)) != null;

        /// <summary>The stops of a flight that never leaves the planet <paramref name="whole"/> is at: on its ground or a moon's, or docked
        /// round either. Where it began, and where it stays at the end, it waits for nothing. Pure.</summary>
        internal static List<TourWayThere> StopsAtHome(TourPiece whole, List<OrbitSegment> run, double spanStartUT, double spanEndUT,
            IReadOnlyList<KeyValuePair<string, double>> groundTouches, IReadOnlyList<TourTie> stations, IReadOnlyList<GhostPlaybackLogic.LoopUnit.MemberWindow> stands,
            Func<double, double, bool, bool> alone, ITourBodies bodies, Func<string, double, Vector3d?> placeAt)
            => StopsIn(whole, run, spanStartUT + ClearOfADockSeconds, spanEndUT - ClearOfADockSeconds, true, groundTouches, stations, stands, alone, bodies, placeAt);

        // The stops at a moon of the planet, or with atHome also at the planet, the last first: the times it stood on the ground, and those it was docked round the body.
        private static List<TourWayThere> StopsIn(TourPiece whole, List<OrbitSegment> run, double fromUT, double untilUT, bool atHome, IReadOnlyList<KeyValuePair<string, double>> groundTouches,
            IReadOnlyList<TourTie> stations, IReadOnlyList<GhostPlaybackLogic.LoopUnit.MemberWindow> stands, Func<double, double, bool, bool> alone,
            ITourBodies bodies, Func<string, double, Vector3d?> placeAt)
        {
            var stops = new List<TourWayThere>();
            for (int i = 0; stands != null && i < stands.Count; i++)
            {
                double from = stands[i].StartUT, until = stands[i].EndUT;
                if (!(from > fromUT && until < untilUT && until - from > LeastStaySeconds))
                    continue;
                string ground = null;
                for (int k = 0; groundTouches != null && k < groundTouches.Count; k++)
                    if (groundTouches[k].Value > fromUT && groundTouches[k].Value <= from + ClearOfADockSeconds)
                        ground = groundTouches[k].Key;
                if (MayStopAt(ground))
                    stops.Add(new TourWayThere { Moon = MoonNamed(ground), Stay = TourStay.Standing(from, until) });
            }
            for (int i = 1; stations != null && i < stations.Count; i++)
            {
                TourTie dock = stations[i - 1], undock = stations[i];
                double from = dock.RecordedUT + ClearOfADockSeconds, until = undock.RecordedUT - ClearOfADockSeconds;
                if (dock.Undocks || !undock.Undocks || dock.Station.Pid != undock.Station.Pid || !MayStopAt(dock.Body)
                    || !(from > fromUT && until < untilUT && until - from > LeastStaySeconds) || !alone(from, until, true))
                    continue;
                TourStay stay = TourStay.Standing(from, until);
                stay.OnTheGround = false;
                stay.IsBesideAStation = stay.IsDocked = true;
                // The middle of a stay between two flights was not recorded, the start of it was.
                double mu = bodies.Find(dock.Body).Mu;
                if (TryDockedOrbit(run, dock, stay.AtUT, mu, placeAt, out OrbitSegment docked) || TryDockedOrbit(run, dock, stay.FromUT, mu, placeAt, out docked))
                    stops.Add(new TourWayThere { Moon = MoonNamed(dock.Body), Stay = stay, Docked = docked });
            }
            stops.Sort((a, b) => b.Stay.AtUT.CompareTo(a.Stay.AtUT));
            return stops;

            string MoonNamed(string body) => body != whole.Planet ? body : null;
            bool MayStopAt(string body) => body != null && (atHome && body == whole.Planet || body != whole.Planet && bodies.Find(body)?.Parent == whole.Planet);
        }

        // The orbit the docked pair is on, a lap as long as the station's is now: it goes round for days, and has to be where the
        // station is at the end.
        private static bool TryDockedOrbit(List<OrbitSegment> run, in TourTie dock, double ut, double mu, Func<string, double, Vector3d?> placeAt, out OrbitSegment docked)
        {
            docked = default;
            string body = dock.Body;
            Vector3d? place = null;
            Vector3d velocity = Vector3d.zero;
            int on = run.FindIndex(s => s.bodyName == body && ut >= s.startUT && ut < s.endUT);
            if (on >= 0 && TwoBodyOrbit.TryCreateFromSegmentStoredFrame(run[on], mu, out TwoBodyOrbit flown))
            {
                flown.GetStateAtUT(ut, out Vector3d position, out velocity);
                place = position;
            }
            else if (dock.Station.TryVelocityAt(dock.RecordedUT, ut, mu, out velocity))
                place = placeAt?.Invoke(body, ut);
            double a = Math.Pow(mu * dock.Station.LapSeconds * dock.Station.LapSeconds / (4.0 * Math.PI * Math.PI), 1.0 / 3.0);
            double square = place.HasValue ? mu * (2.0 / place.Value.magnitude - 1.0 / a) : 0.0;
            if (!(square > 0.0) || !TwoBodyOrbit.TryCreate(place.Value, velocity.normalized * Math.Sqrt(square), mu, ut, out TwoBodyOrbit round))
                return false;
            docked = BallisticExtrapolator.CreateSegmentStoredFrame(round, body, ut, ut + round.Period);
            return true;
        }

        // ------------------------------------------------------------------ one launch

        /// <summary>How much sooner than the stop ends a ship has to be able to launch, at the most.</summary>
        internal double MostLeadSeconds(TourAimer aimer)
            => -Piece.PlayedSinceAnchor(Plan.StartUT) + aimer.MostInLowOrbitSeconds + side.StepSeconds(aimer.Bodies)
                + (Before != null ? Before.MostLeadSeconds(new TourAimer(Before.Plan, aimer.Bodies)) - Before.Stay.MostCutSeconds : 0.0);

        /// <summary>The last way there that comes to the stop no later than <paramref name="latestUT"/> and launches no sooner than
        /// <paramref name="notBeforeUT"/>; null when there is none (<see cref="TourSide.Last"/>). A flight that stays near home falls back on its own
        /// search instead of <paramref name="orNearest"/>. Pure.</summary>
        internal FlownWay Find(TourAimer aimer, double latestUT, double notBeforeUT, bool orNearest = true)
        {
            TourAim aim = side.Last(aimer, latestUT, notBeforeUT, orNearest);
            if (aim == null)
                return null;
            if (Before?.Stay.IsLaps == true)
                return FindOverLaps(aimer, aim, latestUT, notBeforeUT, orNearest);
            if (Before != null)
            {
                FlownWay BeforeIt() => Before.Find(new TourAimer(Before.Plan, aimer.Bodies), side.LaunchUT(aim) + Before.Stay.MostCutSeconds, notBeforeUT, orNearest);
                aim.WayThere = BeforeIt();
                // With both stations in place it may be too early to have come to the first one.
                if (aim.WayThere == null && side.WaitsForAPartner)
                {
                    aim = side.Last(aimer, latestUT, notBeforeUT, orNearest, waitsForThePartner: false);
                    aim.WayThere = BeforeIt();
                }
                if (aim.WayThere == null)
                    return null;
                aim.CornerDeg = Math.Max(aim.CornerDeg, aim.WayThere.Aim.CornerDeg);
                aim.Lacks = Math.Max(aim.Lacks, aim.WayThere.Aim.Lacks);
            }
            return new FlownWay { Aim = aim, StopUT = side.StopUT(aim) };
        }

        // The same from laps in an orbit, which end where they end: the way here moves to where they do.
        private FlownWay FindOverLaps(TourAimer aimer, TourAim latest, double latestUT, double notBeforeUT, bool orNearest)
        {
            var before = new TourAimer(Before.Plan, aimer.Bodies);
            double comesUT = side.LaunchUT(latest) + Before.Stay.MostCutSeconds;
            for (int tried = 0; tried < MostTriesRound; tried++)
            {
                FlownWay there = Before.Find(before, comesUT, notBeforeUT, orNearest);
                if (there == null)
                    return null;
                TourAim from = there.Aim;
                if (TryGoOnFrom(aimer, ref from, out TourAim aim) && side.StopUT(aim) <= latestUT + TourAimer.StayRoundsSeconds)
                    return new FlownWay { Aim = aim, StopUT = side.StopUT(aim) };
                comesUT = there.StopUT - TourAimer.StayRoundsSeconds - 1.0;
            }
            return null;
        }

        // The first way here once the ship, there by `before`, has gone round its laps.
        private bool TryGoOnFrom(TourAimer aimer, ref TourAim before, out TourAim aim)
        {
            double comesUT = Before.side.StopUT(before);
            aim = side.First(aimer, comesUT - Before.Stay.MostCutSeconds, comesUT + StationLadder.LoopLongestWaitSeconds, false);
            if (aim == null || Before.Stay.IsLaps && !Before.TryEndTheLap(side, true, aimer, ref before, ref aim))
                return false;
            After(before, aim);
            return true;
        }

        private TourAim After(TourAim before, TourAim aim)
        {
            aim.WayThere = new FlownWay { Aim = before, StopUT = Before.side.StopUT(before) };
            aim.CornerDeg = Math.Max(aim.CornerDeg, before.CornerDeg);
            return aim;
        }

        internal double LaunchUT(TourAim aim) => Before != null ? Before.LaunchUT(aim.WayThere.Aim) : side.LaunchUT(aim);

        // ------------------------------------------------------------------ one launch of a flight that never leaves its planet

        private const int MostTries = 12, MostPasses = 60;
        // By the hour through the days a moon is in reach, to the next such days.
        private const int MostTriesPastAMoon = 60;

        /// <summary>
        /// The next launch, no sooner than <paramref name="notBeforeUT"/>, of a flight that never leaves its planet: the first way to the stop, the
        /// first way on after it (<paramref name="wayOn"/>), and then the last way there that still goes with that, so the ship waits no
        /// longer than it has to. One that misses a moon only when there is no other; null when there is none. Pure.
        /// </summary>
        internal TourAim Next(TourSide wayOn, TourAimer thereAimer, TourAimer onAimer, double notBeforeUT)
        {
            double untilUT = notBeforeUT + StationLadder.LoopLongestWaitSeconds;
            TourAim first = FirstThere(thereAimer, notBeforeUT, untilUT);
            if (first == null)
                return null;
            // The ship waits no longer at the stops before this one than it has to.
            if (Stay.IsLaps && Before != null)
                first = Find(thereAimer, side.StopUT(first), notBeforeUT, false)?.Aim ?? first;
            double leavesFromUT = side.StopUT(first) - Stay.MostCutSeconds;
            TourAim pastItsMoon = null;
            for (int tried = 0; tried < (pastItsMoon != null ? MostTriesPastAMoon : MostTries); tried++)
            {
                TourAim on = wayOn.First(onAimer, leavesFromUT, untilUT, true);
                if (on == null)
                    return pastItsMoon;
                TourAim there;
                if (!Stay.IsLaps)
                    // The last way to this stop may begin before the ship can be at the one before it.
                {
                    there = Find(thereAimer, wayOn.StopUT(on) + Stay.MostCutSeconds, notBeforeUT, false)?.Aim ?? first;
                    // Of two moons one may then be out of reach, which the first way there waited for.
                    if (wayOn.Plan.TurnsFreelyAtItsMoon && there.CornerDeg >= TourSearch.OutOfReachDeg && first.CornerDeg < TourSearch.OutOfReachDeg)
                        there = first;
                    // That one may be here sooner than the first: with other laps before it.
                    if (wayOn.AnyTimeWillDo && wayOn.First(onAimer, side.StopUT(there) - Stay.MostCutSeconds, untilUT, true) is TourAim sooner && wayOn.StopUT(sooner) < wayOn.StopUT(on))
                        on = sooner;
                }
                else if (wayOn.AnyTimeWillDo)
                {
                    there = first;
                    if (!TryGoRound(wayOn, thereAimer, onAimer, notBeforeUT, untilUT, true, ref there, ref on))
                        return pastItsMoon;
                }
                else
                {
                    there = side.Last(thereAimer, wayOn.StopUT(on) + Stay.MostCutSeconds, notBeforeUT, false);
                    if (there != null && !TryEndTheLap(wayOn, false, thereAimer, ref there, ref on))
                        there = null;
                }
                // Sooner than it may launch, or not where the way on begins: the next way on leaves more room.
                if (there == null || LaunchUT(there) < notBeforeUT - TourAimer.StayRoundsSeconds)
                {
                    leavesFromUT = wayOn.StopUT(on) + wayOn.StepSeconds(onAimer.Bodies);
                    continue;
                }
                on.WayThere = new FlownWay { Aim = there, StopUT = side.StopUT(there) };
                on.CornerDeg = Math.Max(on.CornerDeg, there.CornerDeg);
                if (thereAimer.ReachesItsMoons(there) && onAimer.ReachesItsMoons(on))
                    return on;
                // Ending the lap took it past the time its moon is in reach.
                on.CornerDeg = TourSearch.OutOfReachDeg;
                pastItsMoon = pastItsMoon ?? on;
                leavesFromUT = wayOn.StopUT(on) + wayOn.StepSeconds(onAimer.Bodies);
            }
            return pastItsMoon;
        }

        // The first way there, over the stops before this one.
        private TourAim FirstThere(TourAimer aimer, double notBeforeUT, double untilUT)
        {
            if (Before == null)
                return side.First(aimer, notBeforeUT, untilUT, false);
            TourAim before = Before.FirstThere(new TourAimer(Before.Plan, aimer.Bodies), notBeforeUT, untilUT);
            if (before != null && Before.Stay.IsLaps)
            {
                TourAim on = side.First(aimer, Before.side.StopUT(before) - Before.Stay.MostCutSeconds, untilUT, false);
                return on != null && Before.TryGoRound(side, new TourAimer(Before.Plan, aimer.Bodies), aimer, notBeforeUT, untilUT, false, ref before, ref on) ? After(before, on) : null;
            }
            TourAim first = before == null ? null : side.First(aimer, Before.side.StopUT(before) - Before.Stay.MostCutSeconds, untilUT, false);
            return first == null ? null : After(before, first);
        }

        /// <summary>For a wait in laps: the part of a lap the ship goes on round that orbit from where the way there ends to where the way on begins, for
        /// the two are turned by different angles. Null for none, or where no circle near the orbit leads there. Pure.</summary>
        internal LadderCircling PartOfALap(TourAim there, TourAim on)
        {
            double turn = TurnBetween(there, on), seconds = Stay.Leaves.SecondsFor(turn, 0.0);
            return Stay.Leaves.TryMake(seconds, turn, out LadderCircling wait) ? wait : null;
        }

        /// <summary>The same for all of a wait of <paramref name="seconds"/> (<see cref="TourStay.HasNoWholeLap"/>).</summary>
        internal LadderCircling AllOfTheWait(TourAim there, TourAim on, double seconds)
            => Stay.Leaves.TryMake(seconds, TurnBetween(there, on), out LadderCircling wait) ? wait : null;

        internal double PartOfALapSeconds(TourAim there, TourAim on) => Stay.Leaves.SecondsFor(TurnBetween(there, on), 0.0);

        private static double TurnBetween(TourAim there, TourAim on) => (on.TurnDeg[0] - there.TurnDeg[0]) * Math.PI / 180.0;

        // Moves one of the two sides, the way on to later or the way there to earlier, to where the wait is whole laps and that part of one.
        // It may be flown at any time. Where the orbit is tilted a little no circle leads about half way round it, so a few laps more are tried.
        private bool TryEndTheLap(TourSide wayOn, bool movesTheWayOn, TourAimer aimer, ref TourAim there, ref TourAim on)
        {
            TourAim nearThere = null, nearOn = null;
            double pace = PaceOf(wayOn, movesTheWayOn, aimer, there, on);
            for (int more = 0; more <= MostTries && Math.Abs(pace) > 0.0; more++)
            {
                TourAim before = there, after = on;
                if (!TryEndTheLap(wayOn, movesTheWayOn, aimer, pace, more, ref before, ref after))
                    continue;
                nearThere = nearThere ?? before;
                nearOn = nearOn ?? after;
                if (PartOfALapSeconds(before, after) < SettledSeconds || PartOfALap(before, after) != null)
                {
                    nearThere = before;
                    nearOn = after;
                    break;
                }
            }
            if (nearThere == null)
                return false;
            there = nearThere;
            on = nearOn;
            return true;
        }

        private bool TryEndTheLap(TourSide wayOn, bool movesTheWayOn, TourAimer aimer, double pace, int more, ref TourAim there, ref TourAim on)
        {
            TourAim fromThere = there, fromOn = on;
            double laps = LapsLonger(wayOn, there, on), to = pace > 0.0 ? Math.Max(Math.Ceiling(laps), -MostLapsLess) + more : Math.Floor(laps) - more;
            double at = (to - laps) / pace, off = 0.0;
            // How far from whole laps it is so many seconds on, in laps.
            bool TryAt(double seconds, ref TourAim movedThere, ref TourAim movedOn)
            {
                (movedThere, movedOn) = (fromThere, fromOn);
                if (seconds != 0.0 && !TryMove(wayOn, movesTheWayOn, aimer, seconds, ref movedThere, ref movedOn))
                    return false;
                off = LapsLonger(wayOn, movedThere, movedOn);
                off -= Math.Round(off);
                return true;
            }
            bool isSettled = false;
            double near = at, nearOff = double.PositiveInfinity;
            for (int pass = 0; pass < MostPassesAtOnePace && !isSettled; pass++)
            {
                if (!TryAt(at, ref there, ref on))
                    return false;
                if (Math.Abs(off) < Math.Abs(nearOff))
                    (near, nearOff) = (at, off);
                isSettled = Math.Abs(off) * Stay.LapSeconds <= SettledSeconds;
                at -= isSettled ? 0.0 : off / pace;
            }
            // A station on a stretched orbit goes faster and slower than that: from the nearest time on until it is past, and then between the two.
            double step = -Math.Sign(nearOff) * Math.Sign(pace) * (movesTheWayOn ? wayOn : side).TurnsRoundInSeconds(Stay.LapSeconds) / StepsOfALap;
            for (int pass = 0; pass < 2 * MostPasses && !isSettled; pass++)
            {
                if (!TryAt(near + step, ref there, ref on))
                    return false;
                if (Math.Sign(off) != Math.Sign(nearOff) && Math.Abs(off - nearOff) < 0.5)
                    step *= 0.5;
                else
                    (near, nearOff) = (near + step, off);
                at = near;
                isSettled = Math.Abs(off) * Stay.LapSeconds <= SettledSeconds;
            }
            if (!isSettled)
                return false;
            double longer = movesTheWayOn ? on.AnchorUT[0] - fromOn.AnchorUT[0] : fromThere.AnchorUT[0] - there.AnchorUT[0];
            return longer >= -TourAimer.StayRoundsSeconds && longer <= (1 + more) * MostLapsRound * Stay.LapSeconds
                && Math.Round(LapsLonger(wayOn, there, on)) >= -MostLapsLess;
        }

        // How many laps the ship gains in a second of waiting, as the mean of a lap of what it is turned to: that may go round as well (a
        // station), and then a second of waiting is not a second of a lap.
        private double PaceOf(TourSide wayOn, bool movesTheWayOn, TourAimer aimer, TourAim there, TourAim on)
        {
            double sum = 0.0, round = (movesTheWayOn ? wayOn : side).TurnsRoundInSeconds(Stay.LapSeconds);
            for (int i = 0; i < PlacesOfALap; i++)
            {
                TourAim fromThere = there, fromOn = on;
                if (!TryMove(wayOn, movesTheWayOn, aimer, round * i / PlacesOfALap, ref fromThere, ref fromOn))
                    return double.NaN;
                double beganUT = wayOn.StopUT(fromOn, Stay.AtUT) - side.StopUT(fromThere), began = TurnBetween(fromThere, fromOn);
                if (!TryMove(wayOn, movesTheWayOn, aimer, 1.0, ref fromThere, ref fromOn))
                    return double.NaN;
                // By the turn itself: the part of a lap steps where the orbit is tilted a little and the turn comes past half way round.
                double turned = TourAimer.Wrap180((TurnBetween(fromThere, fromOn) - began) * 180.0 / Math.PI) / 360.0;
                sum += (wayOn.StopUT(fromOn, Stay.AtUT) - side.StopUT(fromThere) - beganUT) / Stay.LapSeconds - turned * Math.Sign(Stay.Leaves.Rate);
            }
            return sum / PlacesOfALap;
        }

        private const int MostPassesAtOnePace = 6, StepsOfALap = 16, PlacesOfALap = 8;

        // The way on after laps, and where a station on nearly the same orbit would let the ship go round for too long, one after a later way there.
        private bool TryGoRound(TourSide wayOn, TourAimer thereAimer, TourAimer onAimer, double notBeforeUT, double untilUT, bool fromTheStop, ref TourAim there, ref TourAim on)
        {
            double latestUT = side.StopUT(there);
            for (int tried = 0; tried < MostTriesRound; tried++)
            {
                TourAim before = there, after = on;
                if (TryEndTheLap(wayOn, true, onAimer, ref before, ref after))
                {
                    there = before;
                    on = after;
                    return true;
                }
                TourAim later = null;
                for (int steps = 0; steps < MostTries && !(later != null && side.StopUT(later) > side.StopUT(there) + 1.0); steps++)
                {
                    latestUT += side.StepSeconds(thereAimer.Bodies);
                    later = Find(thereAimer, latestUT, notBeforeUT, false)?.Aim;
                }
                if (later == null || (on = wayOn.First(onAimer, side.StopUT(there = later) - Stay.MostCutSeconds, untilUT, fromTheStop)) == null)
                    return false;
            }
            return false;
        }

        private const int MostTriesRound = 120;

        // An orbit whose laps come by the next station no oftener is no stop, nor does a ship go round for longer than that takes.
        private const double LeastShareOfALap = 0.01, MostLapsRound = 1.1 / LeastShareOfALap;

        private double MostLapsLess => Math.Round(Stay.MostCutSeconds / Stay.LapSeconds);

        // How many laps more than recorded the ship goes round, the part of one left aside.
        private double LapsLonger(TourSide wayOn, TourAim there, TourAim on) => (wayOn.StopUT(on, Stay.AtUT) - side.StopUT(there) - PartOfALapSeconds(there, on)) / Stay.LapSeconds;

        private bool TryMove(TourSide wayOn, bool movesTheWayOn, TourAimer aimer, double seconds, ref TourAim there, ref TourAim on)
        {
            TourAim moved = movesTheWayOn ? on : there;
            if (!(movesTheWayOn ? wayOn : side).TryAim(aimer, moved.AnchorUT[0] + (movesTheWayOn ? seconds : -seconds), out moved) || !aimer.TryWaitInLowOrbit(moved))
                return false;
            if (movesTheWayOn)
                on = moved;
            else
                there = moved;
            return true;
        }

        // A ship in a low orbit goes a few centimetres in that time.
        private const double SettledSeconds = 1e-5;

        internal ulong Mix(ulong digest)
        {
            digest = side.Mix(ReaimWindowDigest.Mix(ReaimWindowDigest.Mix(ReaimWindowDigest.Mix(digest, Moon), Stay.FromUT), Stay.UntilUT));
            return Before != null ? Before.Mix(digest) : digest;
        }
    }
}
