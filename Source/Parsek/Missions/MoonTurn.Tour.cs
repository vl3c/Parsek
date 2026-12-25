using System;
using System.Collections.Generic;

namespace Parsek
{
    // A flight that visits several moons of one planet (MoonTour). Two things can be in place at every launch:
    // the ground and one moon, or two moons. The path turns with the first and the launches stand where the
    // second has come round to it, as for one moon. Every other moon, and one of those two whose orbit is tilted
    // or stretched, is aimed at on the way, and a launch that finds one out of reach is left out.
    //
    // A flight timed by its stations (MoonTour.Stations.cs) has the station of one moon in place of that moon: it
    // passes far more often, and the launches at which all the others fit too are picked out.
    //
    // Which two is tried out: the pair with the most launches is taken, of equals the one with the smaller burns.
    internal sealed partial class MoonTurn
    {
        /// <summary>As long as this a flight to several moons may find no launch; where it would be longer,
        /// dearer ones are flown (<see cref="MoonTour.Prices"/>): twenty of Kerbin's years (owner ruling 2026-12-23, rules file "Rare alignments").</summary>
        internal const double MaxTourSilentSeconds = 20.0 * 9203545.0;

        // The most launches in a row whose coasts are worked out to rate one pair. Past them one in so many is, and
        // each one after a launch that does not fit; for the others only where the moons stand counts.
        private const int LaunchesAsked = 200;
        private const int AskedOneIn = 64;
        private const int MaxTourSteps = 65536;
        // How far ahead the launches are rated: moons a hair off an even ratio drift out of line in a century or two.
        private const double TourHoldsForSeconds = 3e9;
        // Two pairs with as many launches as this of each other are equals.
        private const double AsOften = 0.95;

        // The most steps a flight timed by its stations is asked at: their laps are short, and few of them fit.
        private const int MaxStationSteps = 262144;

        private MoonTour tour;
        // How far each moon may stand from the turned path (MoonTour.ReachOf).
        private double[] tourReach;
        private double meanBurn;

        /// <summary>
        /// The launches of <paramref name="trip"/>, a flight to several moons round
        /// <paramref name="planet"/>, or null with <paramref name="reason"/>. <paramref name="pieces"/> is every
        /// recording it draws. Pure.
        /// </summary>
        internal static MoonTurn TryBuildTour(
            in MoonTrip trip, IReadOnlyList<MoonTrip.Piece> pieces, MoonTour moons,
            in TrajectoryMath.BoundaryFrame.BodyRotation planet, out string reason)
        {
            if (!planet.Rotates || !Finite(planet.RotationPeriod) || planet.RotationPeriod == 0.0)
                return Refuse("the planet does not turn", out reason);
            reason = null;
            MoonTurn best = null;
            var aimed = new Dictionary<string, MoonBends>(StringComparer.Ordinal);
            var reached = new Dictionary<string, double[]>(StringComparer.Ordinal);
            for (int f = 0; f < (trip.TouchesPlanet ? 1 : moons.Moons.Count); f++)
                foreach (MoonTour.VisitedMoon with in moons.Moons)
                {
                    MoonTour.VisitedMoon followed = trip.TouchesPlanet ? null : moons.Moons[f];
                    // A station has the most laps to choose from, and has to be in place at every launch.
                    if (moons.MeetsStations ? with.Clock == null : ReferenceEquals(with, followed))
                        continue;
                    MoonTurn turn = OfPair(trip, moons, planet, followed, with);
                    MoonTour own = turn.tour;
                    if (own.OnPath.Count < own.Moons.Count)
                    {
                        string key = string.Join(",", own.OnPath);
                        if (!aimed.TryGetValue(key, out MoonBends bends))
                        {
                            aimed[key] = bends = MoonBends.TryRead(trip, pieces, planet.GravParameter, own.Targets(), out string why);
                            reached[key] = bends != null ? own.ReachOf(bends) : null;
                            reason = reason ?? why;
                        }
                        if (bends == null)
                            continue;
                        turn.bends = bends;
                    }
                    turn.ReadTourShare(turn.bends != null ? reached[string.Join(",", own.OnPath)] : null, 0);
                    if (turn.UsableShare <= 0.0)
                    {
                        reason = "the moons never line up [" + turn + "]";
                        continue;
                    }
                    if (best == null || turn.IsBetterThan(best))
                        best = turn;
                }
            for (int price = 1; best?.bends != null && price < MoonTour.Prices && best.TourSilentSeconds > MaxTourSilentSeconds; price++)
                best.ReadTourShare(best.tour.ReachOf(best.bends, price), price);
            reason = best != null ? null : reason ?? "no two of its moons line up";
            return best;
        }

        /// <summary>True when the stations of the flight have to be in place at every launch.</summary>
        internal bool MeetsStations => tour != null && tour.MeetsStations;

        /// <summary>When it was at the last of them, negative infinity for none.</summary>
        internal double LastStationUT => tour?.LastStationUT ?? double.NegativeInfinity;

        /// <summary>How many steps one search for a launch takes, null for the schedule's own number.</summary>
        internal long? StepsPerSearch => MeetsStations
            ? (long)(MaxTourSilentSeconds / PeriodSeconds) + 1 : (long?)null;

        private double TourSilentSeconds => SilentSteps * PeriodSeconds;

        // A moon that keeps to a path turning as fast as it goes round.
        private static bool StaysOnPath(MoonTour.VisitedMoon moon)
            => moon.FurthestMiss <= SeamlessShareOfReach * moon.ReachMeters
               && (!moon.Touched || Math.Abs(moon.SpinRate - moon.Rate) <= SamePeriod * Math.Abs(moon.Rate));

        // The path follows one moon, or the ground when that is null, and a launch stands wherever the other
        // moon has come round to it.
        private static MoonTurn OfPair(
            in MoonTrip trip, MoonTour moons, in TrajectoryMath.BoundaryFrame.BodyRotation planet,
            MoonTour.VisitedMoon followed, MoonTour.VisitedMoon with)
        {
            double planetRate = TwoPi / planet.RotationPeriod;
            double turnRate = followed != null ? followed.Rate : planetRate;
            bool AsFast(double rate) => Math.Abs(rate - turnRate) <= SamePeriod * Math.Abs(turnRate);
            double withRate = with.Clock?.Rate ?? with.Rate;
            bool anyTime = AsFast(withRate);
            // A path that follows a tilted or stretched orbit goes round unevenly, and no moon keeps to it.
            bool even = followed == null || StaysOnPath(followed);
            var onPath = new HashSet<string>(StringComparer.Ordinal);
            var shares = new Dictionary<string, double>(StringComparer.Ordinal);
            var turns = new Dictionary<string, Func<double, double>>(StringComparer.Ordinal);
            if (!trip.TouchesPlanet)
                shares[trip.PlanetName] = turnRate / planetRate;
            foreach (MoonTour.VisitedMoon moon in moons.Moons)
            {
                if (even && moon.Clock == null && StaysOnPath(moon) && (ReferenceEquals(moon, with) || AsFast(moon.Rate)))
                    onPath.Add(moon.Name);
                if (moon.Clock != null)
                    turns[moon.Name] = offset => Math.Abs(offset) < 1.0 ? 1.0 : moon.Clock.TurnAt(offset) / (moon.SpinRate * offset);
                else if (!moon.Touched)
                    shares[moon.Name] = turnRate / moon.SpinRate;
            }
            MoonTour.VisitedMoon lead = followed ?? with;
            var turn = new MoonTurn(lead.Orbit, turnRate, lead.Rate, lead.Speed, lead.CrossingUTs)
            {
                tour = moons.With(onPath),
                AnyTime = anyTime,
                planetBody = planet,
                followsMoon = followed != null,
                recordedAzimuth = Math.Atan2(lead.Recorded[0].y, lead.Recorded[0].x),
                PeriodSeconds = anyTime ? lead.Orbit.Period / AnyTimeSteps : TwoPi / Math.Abs(withRate - turnRate),
                BiasSeconds = with.Clock != null && !anyTime ? with.Clock.TurnAt(0.0) / (withRate - turnRate) : 0.0,
                MissLimitMeters = double.PositiveInfinity,
            };
            foreach (MoonTour.VisitedMoon moon in moons.Moons)
                if (moon.TurnsIntoOrbit)
                    turn.Tilts(moon.Body, moon.TiltAt);
            foreach (MoonTour.VisitedMoon moon in moons.Moons)
                turn.MissLimitMeters = Math.Min(turn.MissLimitMeters, MissShareOfReach * moon.ReachMeters);
            turn.PathTurn = shares.Count + turns.Count == 0 ? LoopPathTurn.WithGround
                : new LoopPathTurn(shares, followed != null ? turn.OverMeanTurn : (Func<double, double>)null, turns);
            return turn;
        }

        private bool IsBetterThan(MoonTurn other)
        {
            bool goesOn = TourSilentSeconds <= MaxTourSilentSeconds;
            if (goesOn != other.TourSilentSeconds <= MaxTourSilentSeconds)
                return goesOn;
            double often = UsableShare / PeriodSeconds, others = other.UsableShare / other.PeriodSeconds;
            return often * AsOften > others || (often >= others * AsOften && meanBurn < other.meanBurn);
        }

        // Whether every moon stands near enough to the turned path for a ship to be aimed at it.
        private bool MayReachMoons(double offsetSeconds)
        {
            double ahead = 0.0;
            for (int i = 0; followsMoon && i < tour.Moons.Count; i++)
                ahead = Math.Max(ahead, tour.Moons[i].FurthestAhead);
            for (int b = 0; bends != null && b < tourReach.Length; b++)
                if (!(Math.Abs(MoonTour.Near((tour.Find(bends.All[b].Moon).Rate - turnRate) * offsetSeconds)) <= tourReach[b] + ahead))
                    return false;
            return true;
        }

        // The same with every station of the flight in its place: what is cheap to ask before a coast is aimed.
        private bool MayMeet(double offsetSeconds, double pathTurn, int price)
            => MayReachMoons(offsetSeconds) && tour.StationsAreMet(offsetSeconds, pathTurn, price);

        // The steps ahead at which every moon can be flown to, the longest run of steps without one, and what
        // their ships burn on average. At the dearest price only the droughts of the one before are
        // asked again: a run without a launch for longer than MaxTourSilentSeconds.
        private void ReadTourShare(double[] reach, int price)
        {
            int steps = (int)Math.Min(AnyTime ? MaxStepsAhead : tour.MeetsStations ? MaxStationSteps : MaxTourSteps,
                Math.Max(ShareSamples, (tour.MeetsStations ? 2.0 * MaxTourSilentSeconds : TourHoldsForSeconds) / PeriodSeconds));
            tourReach = reach;
            int longest = (int)(MaxTourSilentSeconds / PeriodSeconds);
            var droughts = new List<MoonTour.Drought>();
            int good = 0, silent = 0, asked = 0, met = 0, since = 0;
            bool last = true;
            double burns = 0.0;
            SilentSteps = 0;
            for (int i = 0; i <= steps; i++)
            {
                double offset = i * PeriodSeconds - BiasSeconds;
                bool fits = i < steps && tour.PriceAt(offset) >= price - 1;
                if (i < steps && !fits)
                {
                    // Launched for less before.
                    good++;
                    silent = 0;
                    continue;
                }
                // Most steps end at the moons: where they and the stations stand costs a solved orbit each.
                fits = fits && MayReachMoons(offset)
                    && (!tour.MeetsStations || tour.StationsAreMet(offset, TurnRadians(offset) % TwoPi, price));
                if (fits && bends != null && (asked < LaunchesAsked || !last || ++since >= AskedOneIn))
                {
                    asked++;
                    since = 0;
                    MoonBend.Aim[] aims = tour.AimAll(bends, offset, TurnRadians(offset) % TwoPi, price);
                    fits = last = aims != null;
                    for (int b = 0; fits && b < aims.Length; b++)
                        burns += aims[b].BurnMetersPerSecond;
                    if (fits)
                        met++;
                }
                if (fits || i == steps)
                {
                    if (silent > longest)
                        droughts.Add(new MoonTour.Drought
                        {
                            FromSeconds = (i - silent - 0.5) * PeriodSeconds, ToSeconds = (i - 0.5) * PeriodSeconds, Price = price + 1,
                        });
                    silent = 0;
                }
                else if (++silent > SilentSteps)
                    SilentSteps = silent;
                if (fits)
                    good++;
            }
            // The recorded flight itself always fits.
            UsableShare = tour.MeetsStations && good <= 1 ? 0.0 : good / (double)steps;
            if (price == 0)
                meanBurn = met > 0 ? burns / met : 0.0;
            tour.Droughts.AddRange(droughts);
        }
    }
}
