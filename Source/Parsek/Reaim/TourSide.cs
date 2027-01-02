using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek.Reaim
{
    /// <summary>
    /// What is flown on one side of a stop that a launch makes as long as it needs (route-and-loop-rules.md, "Where a wait goes"): it
    /// is turned and timed for itself. At most two things have to be in place in it. One says how it is turned, a moon or ground that
    /// comes round slowly, and the other one says when.
    /// </summary>
    internal sealed class TourSide
    {
        /// <summary>It as a plan of one piece.</summary>
        internal readonly TourPlan Plan;
        internal TourPiece Piece => Plan.Pieces[0];
        private readonly double stopsAtUT;
        // Null where nothing has to be in place: then it is flown as recorded.
        private TourTie? turner;
        private TourTie? exact;
        // How often the second of two stations is in place while the turn follows the first; NaN for anything else.
        private double meetSeconds = double.NaN;
        // The second of two stations that go round in nearly the same time: the first one says when, and nothing is turned.
        private TourTie? partner;
        // The station or the ground at the moon this side leads to or from, where a station round the planet is at its other end: a pass of
        // that one has it in place too now and then.
        private TourTie? atTheMoon;
        // Where the two go round different axes, a turn has both in place only as long as it is this small, degrees.
        private double mostTurnDeg = double.PositiveInfinity;
        /// <summary>True when it has more in place than a flight whose stops before the last one are no waits.</summary>
        internal bool FitsTwoStops => !double.IsNaN(meetSeconds) || partner.HasValue || atTheMoon.HasValue || !double.IsInfinity(mostTurnDeg) && !(turner.Value.Ground && turner.Value.Body == exact.Value.Body);

        // What says when comes round in at most this share of the time the other one takes: each pass of TryAim then halves what is left.
        private const double MostPaceShare = 0.5;
        // Turns and times are solved to this, degrees: a moon of 12,000 km then stands within a metre.
        private const double SettledDeg = 1e-6;
        private const int MostPasses = 60, MostTries = 12, MostTriesForAMoon = 500;
        private const double AnyTimeStepSeconds = 3600.0;
        // Two stations on nearly the same orbit are in place once in years. A hundred of Kerbin's days.
        private const double MostMeetSeconds = 100.0 * 21600.0;
        // Before a flight to another planet, which leaves once a window, the ship has the time from one launch to the next. A thousand of Kerbin's days.
        private const double MostWaitBeforeAWindowSeconds = 1000.0 * 21600.0;
        // A ship slides over to the second station while that is no farther than this from its place (the 50 km of a pushed station, route-and-loop-rules.md section 2).
        private const double MostSlideMeters = 50e3;
        // What is flown at a moon is turned by at most this much more or less than the way there, degrees, which the station or the ground there
        // then lacks on one pass in some 450 of a station round the planet. At the edge of the moon's space it is up to some 15 km.
        private const double MostTurnedApartDeg = 0.4;
        // Some stations round the planet keep step with the one at the moon. Past so long a wait the time that lacks least of all looked at is flown, once
        // that is at most as many times this angle as such waits have gone.
        private const double WaitsForTheStationSeconds = 45.0 * 21600.0;
        private const int MostTriesForBoth = 2000;
        // Two moons are where the ship can go from the one to the other, and its stations or its ground on the way, once in some weeks. A hundred of Kerbin's days.
        private const double LooksAheadSeconds = 100.0 * 21600.0;
        private const int MostTriesForTwoMoons = 4000;
        // How far the station the ship comes to may be from where the turned path leads: the last coast before the dock takes it up.
        // One it leaves is that far from it at once, but on its way down to the ground of the planet it has as much room.
        private const double MostApartMeters = 1000.0, MostApartAtAnUndockMeters = 300.0;

        private TourSide(TourPlan plan, double stopsAtUT)
        {
            Plan = plan;
            this.stopsAtUT = stopsAtUT;
        }

        /// <summary>Null when more has to be in place than a turn and a time can do. Pure.</summary>
        /// <param name="stopsAtUT">The recorded instant of the stop this side is counted at.</param>
        internal static TourSide Read(TourPlan plan, double stopsAtUT, ITourBodies bodies)
        {
            var side = new TourSide(plan, stopsAtUT);
            if (plan.MoonToMoon != null)
                return side.TryTakeTwoMoons(bodies) ? side : null;
            List<TourTie> ties = side.Piece.Ties;
            var exacts = new List<TourTie>();
            foreach (TourTie tie in ties)
                // One station at its dock and its undock, or one ground at two times, is one thing.
                if (tie.IsExact && !exacts.Exists(known => known.Body == tie.Body && known.Station?.Pid == tie.Station?.Pid))
                    exacts.Add(tie);
            if (exacts.Count == 2 && exacts.Count(tie => tie.Station != null) == 2 && ties.TrueForAll(tie => tie.IsExact))
                return side.TryTakeTwoStations(exacts[0], exacts[1], bodies) ? side : null;
            int there = exacts.FindIndex(tie => tie.Body != side.Piece.Planet);
            if (plan.WaitsBetweenStations && exacts.Count == 2 && exacts[0].Body != exacts[1].Body)
            {
                if (exacts[1 - there].Body != side.Piece.Planet)
                    return null;
                side.atTheMoon = exacts[there];
                exacts.RemoveAt(there);
            }
            int moon = ties.FindIndex(tie => !tie.IsExact), ground = exacts.FindIndex(tie => tie.Ground);
            if (moon >= 0)
                side.turner = ties[moon];
            else if (exacts.Count > 0)
            {
                int at = Math.Max(ground, 0);
                side.turner = exacts[at];
                exacts.RemoveAt(at);
            }
            // Ground comes round about the pole, which does not bring a tilted station back.
            if (exacts.Count > 1 || moon < 0 && exacts.Count == 1 && ground < 0)
                return null;
            if (moon < 0 && exacts.Count == 1 && exacts[0].Station?.Axis != null
                && !(plan.MayTurnALittle && side.TryTurnALittle(null, exacts[0], bodies)))
                return null;
            // From a tilted station down to ground that comes round with its moon: turned with the moon, about the pole.
            if (moon >= 0 && exacts.Count == 1 && exacts[0].Station != null && plan.MayTurnALittle && side.Piece.MoonAxis == null
                && plan.Recorded.All(s => s.bodyName == ties[moon].Body || s.endUT <= side.Piece.FromUT) && !side.TryTurnALittle(null, exacts[0], bodies))
                return null;
            if (exacts.Count == 1)
                side.exact = exacts[0];
            // The two are brought together by the one going round faster than the other. Ground that turns with the moon (Duna's with
            // Ike) never comes to where the moon is.
            if (side.exact.HasValue && !(side.StepSeconds(bodies) < MostPaceShare * Math.Abs(side.turner.Value.ComesBackSeconds(bodies.Find(side.turner.Value.Body)))))
                return null;
            // What was flown before a wait in the low orbit is turned by another angle.
            return plan.LowOrbit == null || !ties.Exists(tie => tie.RecordedUT <= plan.LowOrbit.LeaveUT) ? side : null;
        }

        // The turn follows the one moon, and the time is when what is left or met there is in place. The other moon is aimed at.
        private bool TryTakeTwoMoons(ITourBodies bodies)
        {
            turner = Piece.Ties[0];
            exact = Piece.Ties.Count > 2 ? Piece.Ties[2] : (TourTie?)null;
            return !exact.HasValue || StepSeconds(bodies) < MostPaceShare * Math.Abs(turner.Value.ComesBackSeconds(bodies.Find(turner.Value.Body)));
        }

        // The turn follows the slower one, and the time is when the faster one has caught up with it.
        private bool TryTakeTwoStations(TourTie one, TourTie other, ITourBodies bodies)
        {
            // On one orbit the two keep their distance: a launch that leaves the one where it was has the other in place too.
            if (Math.Abs(1.0 / one.Station.LapSeconds - 1.0 / other.Station.LapSeconds) * MostMeetSeconds <= 1.0)
            {
                exact = one;
                partner = other;
                return true;
            }
            bool isSlower = one.Station.LapSeconds >= other.Station.LapSeconds;
            turner = isSlower ? one : other;
            exact = isSlower ? other : one;
            if (GoesWithTheTurn(one) != GoesWithTheTurn(other))
                return false;
            if (!TryTurnALittle(one, other, bodies))
                return false;
            meetSeconds = 1.0 / (1.0 / exact.Value.Station.LapSeconds - 1.0 / turner.Value.Station.LapSeconds);
            return true;
        }

        // By how much the path may be turned about the axis of `one` (null: the pole, with the ground) while it still leads to the station `other`.
        private bool TryTurnALittle(TourTie? one, TourTie other, ITourBodies bodies)
        {
            if (one.HasValue && !one.Value.Station.Axis.HasValue && !other.Station.Axis.HasValue)
                return true;
            double mu = bodies.Find(other.Body).Mu, lap = other.Station.LapSeconds;
            if (!(other.Station.NormalOf(mu) is Vector3d to) || !((one.HasValue ? one.Value.Station.NormalOf(mu) : new Vector3d(0.0, 0.0, 1.0)) is Vector3d about))
                return false;
            if (TourStation.IsSameAxis(about, to))
                return true;
            bool leadsDown = one == null && other.Body == Piece.Planet;
            double apart = Vector3d.Cross(about, to).magnitude * Math.Pow(mu * lap * lap / (4.0 * Math.PI * Math.PI), 1.0 / 3.0);
            mostTurnDeg = (other.Undocks && !leadsDown ? MostApartAtAnUndockMeters : MostApartMeters) / apart * 180.0 / Math.PI;
            return Vector3d.Dot(about, to) > 0.0;
        }

        private static bool GoesWithTheTurn(TourTie tie) => TourAimer.Wrap180(tie.Station.SecondsTo(1.0) / tie.Station.LapSeconds * 360.0) > 0.0;

        /// <summary>True when it may be flown at any time, only turned otherwise.</summary>
        internal bool AnyTimeWillDo => !exact.HasValue;

        /// <summary>True when nothing has to be in place in it.</summary>
        internal bool TurnsWithNothing => !turner.HasValue && !exact.HasValue;

        /// <summary>The next time all is in place again, or some step where any time will do.</summary>
        internal double StepSeconds(ITourBodies bodies)
            => !double.IsNaN(meetSeconds) ? meetSeconds : exact.HasValue ? Math.Abs(exact.Value.ComesBackSeconds(bodies.Find(exact.Value.Body))) : AnyTimeStepSeconds;

        /// <summary>How long a ship that goes round once in <paramref name="lapSeconds"/> may have to go round until this side, flown at any time,
        /// begins or ends where the ship then is: the ground turns meanwhile, and a station goes round itself.</summary>
        /// <param name="asRecorded">By the orbit the ship was on as it met the station, which no push changes.</param>
        internal double MeetsLapsWithinSeconds(double lapSeconds, ITourBodies bodies, bool asRecorded = false)
        {
            if (!turner.HasValue)
                return lapSeconds;
            TourTie to = turner.Value;
            TourBody body = bodies.Find(to.Body);
            OrbitSegment met = asRecorded && to.Station != null ? Plan.Recorded.LastOrDefault(s => s.bodyName == to.Body && s.startUT < to.RecordedUT && !s.isPredicted) : default;
            double round = met.semiMajorAxis > 0.0 ? ReaimLoiterCompressor.OrbitalPeriod(met.semiMajorAxis, body.Mu) : Math.Abs(to.ComesBackSeconds(body));
            return 1.0 / Math.Abs(1.0 / lapSeconds - 1.0 / round);
        }

        /// <summary>The lap of the station this side is turned to, in which the turn goes faster and slower; <paramref name="lapSeconds"/> for all that
        /// comes round evenly.</summary>
        internal double TurnsRoundInSeconds(double lapSeconds) => turner?.Station?.LapSeconds ?? lapSeconds;

        /// <summary>The live time of the stop, by a launch of this side.</summary>
        internal double StopUT(TourAim aim) => StopUT(aim, stopsAtUT);

        /// <summary>The same of the stop at <paramref name="recordedUT"/>, at either end of this side.</summary>
        internal double StopUT(TourAim aim, double recordedUT)
            => aim.AnchorUT[0] + Piece.PlayedSinceAnchor(recordedUT) - (Plan.LowOrbit != null && Plan.LowOrbit.LeaveUT > recordedUT ? aim.LowOrbit?.Seconds ?? 0.0 : 0.0);

        /// <summary>When the flight begins, for the side that begins it.</summary>
        internal double LaunchUT(TourAim aim) => aim.AnchorUT[0] + Piece.PlayedSinceAnchor(Plan.StartUT) - (aim.LowOrbit?.Seconds ?? 0.0);

        /// <summary>
        /// The last flight of this side that comes to the stop no later than <paramref name="latestUT"/> and launches no sooner than
        /// <paramref name="notBeforeUT"/>; null when there is none. Where the moon can hardly be reached then an earlier time is looked
        /// at; with <paramref name="orNearest"/>, where none of them has all in place or reaches the other one of two moons, the one that asks least as in <see cref="First"/>. Pure.
        /// </summary>
        internal TourAim Last(TourAimer aimer, double latestUT, double notBeforeUT, bool orNearest, bool waitsForThePartner = true)
        {
            if (partner.HasValue)
                return WithThePartner(aimer, latestUT - Piece.PlayedSinceAnchor(stopsAtUT), false, waitsForThePartner ? MostWaitBeforeAWindowSeconds : 0.0,
                    aim => StopUT(aim) <= latestUT + TourAimer.StayRoundsSeconds, aim => LaunchUT(aim) >= notBeforeUT);
            if (MeetsByFitsAndStarts)
                return LastOfBoth(aimer, latestUT, notBeforeUT);
            TourAim last = null, nearest = null;
            double at = latestUT - Piece.PlayedSinceAnchor(stopsAtUT), step = StepSeconds(aimer.Bodies), fromUT = at, least = double.PositiveInfinity, lacks = double.PositiveInfinity;
            for (int tried = 0, tries = Tries(aimer, step, MostTries); tried < tries; tried++, at -= step)
            {
                if (!TryAim(aimer, at, out TourAim aim))
                    break;
                for (int late = 0; StopUT(aim) > latestUT + TourAimer.StayRoundsSeconds; late++)
                    if (late == MostTries || !TryAim(aimer, at -= step, out aim))
                        return last ?? nearest;
                if (!aimer.TryWaitInLowOrbit(aim))
                    continue;
                if (LaunchUT(aim) < notBeforeUT)
                    break;
                double docks = ShareOfTheRoom(aimer, aim, out double edge);
                if (!(docks <= 1.0 && edge <= 1.0))
                {
                    // Some pairs keep step and are in place at none of these times: then it is the one that lacks least. To a station as near as this the
                    // ship slides over, for more another launch is looked for (Lacks).
                    double share = Math.Max(docks * MostApartMeters / MostSlideMeters, edge <= 1.0 ? 0.0 : edge);
                    if (orNearest && share < lacks && aimer.ReachesItsMoons(aim))
                    {
                        (nearest, lacks) = (aim, share);
                        aim.Lacks = share <= 1.0 ? 0.0 : share;
                    }
                    continue;
                }
                if (aimer.ReachesItsMoons(aim))
                    return aim;
                if (orNearest && Plan.MoonToMoon != null)
                {
                    double over = aimer.OverItsReach(aim);
                    if (over < least)
                    {
                        aim.AsNearAsItComes = true;
                        (last, least) = (aim, over);
                    }
                    if (least <= (fromUT - at) / WaitsForTheStationSeconds)
                        return last;
                    continue;
                }
                aim.CornerDeg = TourSearch.OutOfReachDeg;
                last = last ?? aim;
            }
            return last ?? nearest;
        }

        /// <summary>The first flight of this side that launches, or with <paramref name="fromTheStop"/> leaves the stop, no sooner than
        /// <paramref name="notBeforeUT"/>; one that hardly reaches a moon only when there is no better one soon after. Of two stations on other tilts
        /// the one that brings them nearest where none has both in place until <paramref name="untilUT"/>. Pure.</summary>
        internal TourAim First(TourAimer aimer, double notBeforeUT, double untilUT, bool fromTheStop)
        {
            if (partner.HasValue)
                return WithThePartner(aimer, notBeforeUT - Piece.PlayedSinceAnchor(fromTheStop ? stopsAtUT : Plan.StartUT), true, MostMeetSeconds,
                    aim => (fromTheStop ? StopUT(aim) : LaunchUT(aim)) >= notBeforeUT - TourAimer.StayRoundsSeconds, aim => true);
            if (MeetsByFitsAndStarts)
                return FirstOfBoth(aimer, notBeforeUT, untilUT, fromTheStop);
            TourAim first = null, leastStep = null, nearest = null;
            double fromAnchorUT = notBeforeUT - Piece.PlayedSinceAnchor(fromTheStop ? stopsAtUT : Plan.StartUT), untilAnchorUT = fromAnchorUT + untilUT - notBeforeUT;
            double at = fromAnchorUT, nextAt = at, step = StepSeconds(aimer.Bodies), nearestShare = double.PositiveInfinity, leastStepShare = double.PositiveInfinity;
            bool isRare = !double.IsInfinity(mostTurnDeg);
            int tries = Tries(aimer, step, 2 * MostTries), looksAhead = isRare && !atTheMoon.HasValue ? tries : 0;
            var rhythm = new Rhythm(step);
            for (int tried = 0; tried < tries + looksAhead && (tried < 2 * MostTries || !isRare || at <= untilAnchorUT); tried++, at = nextAt)
            {
                nextAt = at + step;
                if (!TryAim(aimer, at, out TourAim aim) || !aimer.TryWaitInLowOrbit(aim))
                    continue;
                rhythm.Note(aim.AnchorUT[0], aim.TurnDeg[0]);
                // Past the tries that are looked at one by one it goes from each time that should do to the next.
                if (tried >= tries)
                    nextAt = rhythm.NextWithin(mostTurnDeg, untilAnchorUT);
                if ((fromTheStop ? StopUT(aim) : LaunchUT(aim)) < notBeforeUT - TourAimer.StayRoundsSeconds)
                    continue;
                double docks = ShareOfTheRoom(aimer, aim, out double edge);
                if (docks <= 1.0 && edge <= 1.0)
                {
                    if (aimer.ReachesItsMoons(aim))
                        return aim;
                    // Between two moons there may be none for years: then the one that asks least for its burn and its corner at the moon's edge.
                    double over = Plan.MoonToMoon == null ? double.PositiveInfinity : aimer.OverItsReach(aim);
                    if (over < leastStepShare)
                    {
                        aim.AsNearAsItComes = true;
                        (leastStep, leastStepShare) = (aim, over);
                    }
                    else
                    {
                        aim.CornerDeg = TourSearch.OutOfReachDeg;
                        first = first ?? aim;
                    }
                }
                else if (!(docks <= 1.0))
                {
                    if (docks < nearestShare)
                        (nearest, nearestShare) = (aim, docks);
                }
                else if (edge < leastStepShare && aimer.ReachesItsMoons(aim))
                    (leastStep, leastStepShare) = (aim, edge);
                // Of all the times gone by it is the best one, not the one the wait has come to.
                if (leastStepShare <= (at - fromAnchorUT) / WaitsForTheStationSeconds)
                    return leastStep;
            }
            return (Plan.MoonToMoon == null ? first ?? leastStep : leastStep ?? first) ?? nearest;
        }

        /// <summary>True where two stations on nearly one orbit have to be in place, which may be long ago or long after (<see cref="Last"/>).</summary>
        internal bool WaitsForAPartner => partner.HasValue;

        // Two stations on nearly one orbit drift apart by a few metres to some km a lap. On the laps of the first, from `fromUT` on or back for as long as
        // `mostSeconds`, it is the nearest at which the second is in place too, else the one at which it lacks least. Farther off than a ship slides,
        // the first says when alone.
        private TourAim WithThePartner(TourAimer aimer, double fromUT, bool onward, double mostSeconds, Func<TourAim, bool> begins, Func<TourAim, bool> goesOn)
        {
            double step = (onward ? 1.0 : -1.0) * StepSeconds(aimer.Bodies), nearestMeters = double.PositiveInfinity, lastDeg = double.NaN;
            double metersPerDegree = Math.Pow(aimer.Bodies.Find(partner.Value.Body).Mu * Math.Pow(partner.Value.Station.LapSeconds / (2.0 * Math.PI), 2.0), 1.0 / 3.0) * Math.PI / 180.0;
            TourAim alone = null, nearest = null;
            double laps = 1.0;
            for (double at = fromUT; alone == null || Math.Abs(at - fromUT) <= mostSeconds; at += laps * step)
            {
                if (!TryAim(aimer, at, out TourAim aim))
                    break;
                if (!begins(aim) || !aimer.TryWaitInLowOrbit(aim))
                    continue;
                if (!goesOn(aim))
                    break;
                alone = alone ?? aim;
                double lagDeg = aimer.ExactLagDeg(0, partner.Value, aim.AnchorUT[0], 0.0), beside = Math.Abs(lagDeg) * metersPerDegree;
                if (beside < nearestMeters)
                    (nearest, nearestMeters) = (aim, beside);
                if (beside <= MostApartMeters)
                    break;
                // Half the laps it would take at the pace of the last ones, for a stretched orbit has no even pace.
                double paceDeg = Math.Abs(TourAimer.Wrap180(lagDeg - lastDeg)) / laps;
                laps = paceDeg > 0.0 ? Math.Max(1.0, Math.Floor(0.5 * Math.Abs(lagDeg) / paceDeg)) : 1.0;
                lastDeg = lagDeg;
            }
            return nearestMeters <= MostSlideMeters ? nearest : alone;
        }

        // Of two stations on other tilts, one recorded on a stretched orbit, each is the faster one for a part of every lap. The times both are in place
        // then come by fits and starts, some close together, and steps of their mean length pass by the very ones the path is hardly turned at.
        private bool MeetsByFitsAndStarts => !double.IsNaN(meetSeconds) && !double.IsInfinity(mostTurnDeg) && (turner.Value.Station.IsStretched || exact.Value.Station.IsStretched);

        // Where none has both in place in that time, one that nearly has: some pairs keep step for years. So with the first one.
        private TourAim LastOfBoth(TourAimer aimer, double latestUT, double notBeforeUT)
        {
            TourAim last = null;
            double fromUT = latestUT - Piece.PlayedSinceAnchor(stopsAtUT) + TourAimer.StayRoundsSeconds;
            double leastUT = Math.Max(fromUT - MostTriesForBoth * meetSeconds, notBeforeUT - Piece.PlayedSinceAnchor(Plan.StartUT));
            for (double most = mostTurnDeg; last == null; most *= WidensBy)
            {
                double at = fromUT;
                while (TryNextOfBoth(aimer, at, leastUT, most, out TourAim aim))
                {
                    at = aim.AnchorUT[0];
                    if (!aimer.TryWaitInLowOrbit(aim))
                        continue;
                    if (LaunchUT(aim) < notBeforeUT)
                        break;
                    if (aimer.ReachesItsMoons(aim))
                        return aim;
                    aim.CornerDeg = TourSearch.OutOfReachDeg;
                    last = last ?? aim;
                }
                if (most >= MostLookedAtDeg)
                    break;
            }
            return last;
        }

        private TourAim FirstOfBoth(TourAimer aimer, double notBeforeUT, double untilUT, bool fromTheStop)
        {
            TourAim first = null;
            double fromUT = notBeforeUT - Piece.PlayedSinceAnchor(fromTheStop ? stopsAtUT : Plan.StartUT) - TourAimer.StayRoundsSeconds;
            for (double most = mostTurnDeg; first == null; most *= WidensBy)
            {
                double at = fromUT;
                while (TryNextOfBoth(aimer, at, fromUT + untilUT - notBeforeUT, most, out TourAim aim))
                {
                    at = aim.AnchorUT[0];
                    if (!aimer.TryWaitInLowOrbit(aim) || (fromTheStop ? StopUT(aim) : LaunchUT(aim)) < notBeforeUT - TourAimer.StayRoundsSeconds)
                        continue;
                    if (aimer.ReachesItsMoons(aim))
                        return aim;
                    aim.CornerDeg = TourSearch.OutOfReachDeg;
                    first = first ?? aim;
                }
                if (most >= MostLookedAtDeg)
                    break;
            }
            return first;
        }

        // How wide the turns looked at are at most, and in how wide a part of them both are in place at most once.
        private const double MostLookedAtDeg = 120.0, PartDeg = 10.0, WidensBy = 2.0;
        // Two times both are in place are no nearer to each other than this.
        private const double ApartSeconds = 1.0;

        // The next time after `fromUT`, or the last one before it where `untilUT` is earlier, at which both are in place with the path turned by at most
        // `mostDeg`. On each lap of the one station the turns it may be met with are gone through, and the other one is asked what it lacks at each.
        private bool TryNextOfBoth(TourAimer aimer, double fromUT, double untilUT, double mostDeg, out TourAim aim)
        {
            aim = null;
            if (!(Math.Abs(untilUT - fromUT) > 0.0))
                return false;
            mostDeg = Math.Min(mostDeg, MostLookedAtDeg);
            double lap = turner.Value.Station.LapSeconds, way = Math.Sign(untilUT - fromUT);
            double inPlaceUT = fromUT + aimer.ExactLagDeg(0, turner.Value, fromUT, 0.0) / 360.0 * lap;
            // It stands there as much earlier or later on every lap.
            double Later(double turnDeg) => aimer.ExactLagDeg(0, turner.Value, inPlaceUT, turnDeg) / 360.0 * lap;
            int parts = (int)Math.Ceiling(2.0 * mostDeg / PartDeg);
            bool turnsBack = Later(mostDeg) > Later(-mostDeg) != way > 0.0;
            var turns = new double[parts + 1];
            var later = new double[parts + 1];
            for (int i = 0; i <= parts; i++)
                later[i] = Later(turns[i] = (turnsBack ? -1.0 : 1.0) * (2.0 * i / parts - 1.0) * mostDeg);
            aim = new TourAim(new[] { fromUT }) { Limits = Plan.Limits };
            for (double at = inPlaceUT - way * lap; way * (untilUT - at) > -lap; at += way * lap)
            {
                double LagAt(double turnDeg, double laterSeconds) => aimer.ExactLagDeg(0, exact.Value, at + laterSeconds, turnDeg);
                double before = LagAt(turns[0], later[0]);
                for (int i = 1; i <= parts; i++)
                {
                    double next = LagAt(turns[i], later[i]);
                    if (IsPassed(before, next))
                    {
                        double low = turns[i - 1], high = turns[i], turn = low, lag = before;
                        for (int pass = 0; pass < MostPasses && Math.Abs(lag) > SettledDeg; pass++)
                        {
                            turn = 0.5 * (low + high);
                            lag = LagAt(turn, Later(turn));
                            if (lag <= 0.0 == before <= 0.0)
                                low = turn;
                            else
                                high = turn;
                        }
                        aim.AnchorUT[0] = at + Later(turn);
                        if (way * (aim.AnchorUT[0] - fromUT) >= ApartSeconds && way * (untilUT - aim.AnchorUT[0]) >= 0.0 && Math.Abs(lag) <= SettledDeg)
                            return Settled(aim, turn);
                    }
                    before = next;
                }
            }
            return false;
        }

        // How the angle that says whether all is in place goes on from one time to the next: by the same angle, after as long, where the orbits are round.
        private sealed class Rhythm
        {
            // What the angle of a pass is known to.
            private const double PassExactDeg = 2e-6;
            private readonly double leastSeconds;
            private double lastUT = double.NaN, lastDeg, passSeconds = double.NaN, passDeg = double.NaN;

            /// <param name="stepSeconds">About how long a pass takes. The path turns meanwhile, so it is not the lap of what comes round.</param>
            internal Rhythm(double stepSeconds) => leastSeconds = 0.5 * stepSeconds;

            internal void Note(double ut, double deg)
            {
                if (!double.IsNaN(lastUT))
                {
                    if (!(ut - lastUT > leastSeconds))
                        return;
                    double by = double.IsNaN(passSeconds) ? 1.0 : Math.Max(1.0, Math.Round((ut - lastUT) / passSeconds));
                    passDeg = by == 1.0 ? TourAimer.Wrap180(deg - lastDeg) : passDeg + TourAimer.Wrap180(deg - lastDeg - by * passDeg) / by;
                    passSeconds = (ut - lastUT) / by;
                }
                lastUT = ut;
                lastDeg = deg;
            }

            // The next time the angle is within `mostDeg`, or where it is at none until `untilUT`, the one it is smallest at.
            internal double NextWithin(double mostDeg, double untilUT)
            {
                double most = Math.Floor((untilUT - lastUT) / passSeconds), nearest = Math.Max(0.0, most) + 1.0, nearestDeg = Math.Abs(lastDeg);
                for (double by = 1.0; by <= most; by++)
                {
                    double deg = Math.Abs(TourAimer.Wrap180(lastDeg + by * passDeg));
                    if (deg <= mostDeg + by * PassExactDeg)
                        return lastUT + by * passSeconds;
                    if (deg < nearestDeg)
                    {
                        nearestDeg = deg;
                        nearest = by;
                    }
                }
                return lastUT + nearest * passSeconds;
            }
        }

        // How far it is from docking with both stations, as a share of what may be missing. The same for what is flown at the moon, which steps at
        // the edge of that moon's space instead (`edge`): the ship docks with both either way.
        private double ShareOfTheRoom(TourAimer aimer, TourAim aim, out double edge)
        {
            edge = 0.0;
            if (atTheMoon.HasValue && !Plan.TurnsFreelyAtItsMoon)
            {
                aim.TurnedMoreAtTheMoonDeg = -aimer.ExactLagDeg(0, atTheMoon.Value, aim.AnchorUT[0], aim.TurnDeg[0]);
                edge = Math.Abs(aim.TurnedMoreAtTheMoonDeg) / MostTurnedApartDeg;
            }
            return Math.Abs(aim.TurnDeg[0]) / mostTurnDeg;
        }

        // A moon on a stretched orbit (Gilly) is out of reach for days: it is in reach somewhere on its lap.
        private int Tries(TourAimer aimer, double step, int least)
            => atTheMoon.HasValue && !Plan.TurnsFreelyAtItsMoon || !double.IsInfinity(mostTurnDeg) ? MostTriesForBoth : Plan.MoonToMoon != null || Plan.TurnsFreelyAtItsMoon ? (int)Math.Max(least, Math.Min(MostTriesForTwoMoons, LooksAheadSeconds / step)) : Plan.MoonAims[0] == null ? least : (int)Math.Max(least, Math.Min(MostTriesForAMoon, Math.Ceiling(Math.Abs(turner.Value.ComesBackSeconds(aimer.Bodies.Find(turner.Value.Body))) / step) + 1.0));

        /// <summary>The flight of this side at the time nearest to <paramref name="nearUT"/> (of its anchor) at which all is in place, and
        /// the turn that has all in place then. Pure.</summary>
        internal bool TryAim(TourAimer aimer, double nearUT, out TourAim aim)
        {
            aim = new TourAim(new[] { nearUT }) { Limits = Plan.Limits };
            double turnDeg = 0.0;
            for (int pass = 0; pass < MostPasses; pass++)
            {
                if (!TryTurn(aimer, aim.AnchorUT[0], ref turnDeg))
                    return false;
                double lag = exact.HasValue ? aimer.ExactLagDeg(0, exact.Value, aim.AnchorUT[0], turnDeg) : 0.0;
                if (Math.Abs(lag) <= SettledDeg)
                {
                    aim.TurnDeg[0] = turnDeg;
                    aim.Turn[0] = Piece.TurnBy(turnDeg);
                    return Plan.MoonToMoon != null ? TryTurnAtTheAimed(aimer, aim) : !(Plan.TurnsFreelyAtItsMoon && atTheMoon.HasValue) || TryTurnAtTheMoon(aimer, aim);
                }
                aim.AnchorUT[0] += lag / 360.0 * (!double.IsNaN(meetSeconds) ? meetSeconds : exact.Value.ComesBackSeconds(aimer.Bodies.Find(exact.Value.Body)));
            }
            return !double.IsNaN(meetSeconds) && TryLookForBoth(aimer, nearUT, aim);
        }

        // How finely a lap is looked at where two stations come together by fits and starts, and how many looks that may take.
        private const double LooksPerLap = 16.0;
        private const int MostLooks = 4000;

        // Two stations with laps nearly as long, one on a stretched orbit: each is the faster one for a part of every lap, so no time still
        // lacking says how far off the next meeting is. It is looked for from the time on, both ways.
        private bool TryLookForBoth(TourAimer aimer, double nearUT, TourAim aim)
        {
            double turnDeg = 0.0, step = exact.Value.Station.LapSeconds / LooksPerLap;
            double LagAt(double ut) => TryTurn(aimer, ut, ref turnDeg) ? aimer.ExactLagDeg(0, exact.Value, ut, turnDeg) : double.NaN;
            double after = LagAt(nearUT), before = after;
            for (int k = 1; k <= MostLooks && (k - 1) * step <= Math.Abs(meetSeconds); k++)
            {
                double next = LagAt(nearUT + k * step), last = LagAt(nearUT - k * step);
                double from = IsPassed(after, next) ? nearUT + (k - 1) * step : IsPassed(last, before) ? nearUT - k * step : double.NaN;
                if (!double.IsNaN(from))
                    return TrySettle(LagAt, from, from + step, aim) && TryTurn(aimer, aim.AnchorUT[0], ref turnDeg) && Settled(aim, turnDeg);
                after = next;
                before = last;
            }
            return false;
        }

        // The lag goes through nothing between the two, not through half a lap.
        private static bool IsPassed(double one, double other) => one <= 0.0 != other <= 0.0 && Math.Abs(one - other) < 180.0;

        private static bool TrySettle(Func<double, double> lagAt, double from, double until, TourAim aim)
        {
            bool begins = lagAt(from) <= 0.0;
            for (int pass = 0; pass < MostPasses; pass++)
            {
                double middle = aim.AnchorUT[0] = 0.5 * (from + until), lag = lagAt(middle);
                if (Math.Abs(lag) <= SettledDeg)
                    return true;
                if (lag <= 0.0 == begins)
                    from = middle;
                else
                    until = middle;
            }
            return false;
        }

        private bool Settled(TourAim aim, double turnDeg)
        {
            aim.TurnDeg[0] = turnDeg;
            aim.Turn[0] = Piece.TurnBy(turnDeg);
            return true;
        }

        private bool TryTurn(TourAimer aimer, double anchorUT, ref double turnDeg)
        {
            if (!turner.HasValue)
                return true;
            TourTie to = turner.Value;
            // On a stretched orbit (Gilly) the lag of an aimed moon, said in degrees of its own lap, is no measure of the turn.
            double aimed = aimer.TurnToTheMoonDeg(0, to, anchorUT);
            if (!double.IsNaN(aimed))
            {
                turnDeg = aimed;
                return true;
            }
            return TryTurnTo(aimer, to, anchorUT, ref turnDeg);
        }

        // What is flown at the aimed one of two moons, to where its station or its ground is.
        private bool TryTurnAtTheAimed(TourAimer aimer, TourAim aim)
        {
            aim.TurnedAtTheAimedDeg = aim.TurnDeg[0];
            return !(Plan.MoonToMoon.AtTheAimed is TourTie there) || TryTurnTo(aimer, there, aim.AnchorUT[0], ref aim.TurnedAtTheAimedDeg);
        }

        // The same at the one moon of this side.
        private bool TryTurnAtTheMoon(TourAimer aimer, TourAim aim)
        {
            double turnDeg = aim.TurnDeg[0];
            bool turns = TryTurnTo(aimer, atTheMoon.Value, aim.AnchorUT[0], ref turnDeg);
            aim.TurnedMoreAtTheMoonDeg = TourAimer.Wrap180(turnDeg - aim.TurnDeg[0]);
            return turns;
        }

        private static bool TryTurnTo(TourAimer aimer, in TourTie to, double anchorUT, ref double turnDeg)
        {
            // The lag of a station is said in degrees of its clock.
            double way = to.Station != null ? Math.Sign(TourAimer.Wrap180(aimer.ExactLagDeg(0, to, anchorUT, turnDeg + 1.0) - aimer.ExactLagDeg(0, to, anchorUT, turnDeg)))
                : 1.0;
            for (int pass = 0; pass < MostPasses; pass++)
            {
                double lag = to.IsExact ? aimer.ExactLagDeg(0, to, anchorUT, turnDeg) : aimer.MoonLagDeg(0, to, anchorUT, turnDeg);
                turnDeg = TourAimer.Wrap180(turnDeg - way * lag);
                if (Math.Abs(lag) <= SettledDeg)
                    return true;
            }
            return false;
        }

        internal ulong Mix(ulong digest)
        {
            // The present orbit of a station at the moon says whether that one is aimed at, and a push of it moves no launch that has left.
            bool aims = Plan.MoonAims[0] != null && !Piece.Ties.Exists(tie => tie.Station != null && tie.Body != Piece.Planet);
            digest = ReaimWindowDigest.Mix(ReaimWindowDigest.Mix(digest, Plan.LowOrbit?.LeaveUT ?? 0.0), aims ? 1 : 0);
            foreach (GhostPlaybackLogic.LoopCut cut in Piece.Cuts)
                digest = ReaimWindowDigest.Mix(ReaimWindowDigest.Mix(digest, cut.StartUT), cut.LengthSeconds);
            return digest;
        }
    }
}
