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
    // Where that is seldom (MostSecondsBetween) any time may be a launch time, in small steps: the stations of two moons need
    // not stand as recorded, each part turns with its own and the coasts take up the angles. Of the steps in a row at which all
    // fit, the one with the smallest corner is a launch.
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

        // A flight timed by its stations launches seldom when it does less often than this, two of Kerbin's months (rules file
        // section 7), and then at any of so many places on the lap of its fastest station.
        private const double MostSecondsBetween = 60.0 * 21549.425;
        private const int PlacesOnStationLap = 24;
        // So many are read in all, whichever moon the path follows, and no more once this many launches are found: a build waits for it.
        private const int MaxSmallSteps = 4 * MaxStationSteps;
        private const int SmallStepLaunches = 20;
        // From a base only the moons say when, and the small steps are parts of a lap of the station at the last one.
        private const int PlacesFromABase = 12;
        // A flight that ends where its coast fits the station (MoonTour.EndsAt) is left to the timing that meets it at the recorded time
        // where its first SmallStepLaunches flights are not found within so many steps, or passes of that station: only between Bop and
        // Pol, and from a base on Tylo to Bop, do the moons and the station line up that seldom. Looking on would hold a build up for up to
        // 17 s; these take a few.
        private const int MostTried = 80000;
        private const string TooRare = "its launches are too rare to look for";

        private bool smallSteps, gaveUp;
        // Launches a second over the time looked ahead. Of a flight that ends where its coast fits the station (MoonTour.EndsAt)
        // only those count that leave when the ship before is back.
        private double flightsPerSecond, spanSeconds;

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
            MoonTurn best = TryBuildTour(trip, pieces, moons, planet, false, out reason);
            if (!moons.MeetsStations || (best != null && best.PeriodSeconds < best.UsableShare * MostSecondsBetween && moons.EndsAt == null))
                return best;
            MoonTurn often = TryBuildTour(trip, pieces, moons, planet, true, out string rare);
            if (often == null && rare == TooRare)
                return Refuse(rare, out reason);
            if (often == null || (best != null && !often.IsBetterThan(best)))
                return best;
            reason = null;
            return often;
        }

        private static MoonTurn TryBuildTour(
            in MoonTrip trip, IReadOnlyList<MoonTrip.Piece> pieces, MoonTour moons,
            in TrajectoryMath.BoundaryFrame.BodyRotation planet, bool smallSteps, out string reason)
        {
            reason = null;
            MoonTurn best = null;
            var aimed = new Dictionary<string, MoonBends>(StringComparer.Ordinal);
            var reached = new Dictionary<string, double[]>(StringComparer.Ordinal);
            double startUT = double.PositiveInfinity, endUT = double.NegativeInfinity;
            foreach (MoonTrip.Piece piece in pieces)
            {
                startUT = Math.Min(startUT, Math.Max(piece.FromUT, piece.Recording.StartUT));
                endUT = Math.Max(endUT, Math.Min(piece.ToUT, piece.Recording.EndUT));
            }
            double span = moons.EndsAt != null ? endUT - startUT : 0.0;
            bool timed = false;
            foreach (MoonTour.VisitedMoon moon in moons.Moons)
                timed |= moons.TimedBy(moon) != null;
            int paths = trip.TouchesPlanet ? 1 : moons.Moons.Count, triedSmall = -1;
            for (int f = 0; f < paths; f++)
                foreach (MoonTour.VisitedMoon with in moons.Moons)
                {
                    MoonTour.VisitedMoon followed = trip.TouchesPlanet ? null : moons.Moons[f];
                    // A station has the most laps to choose from, and has to be in place at every launch.
                    if (timed ? moons.TimedBy(with) == null : ReferenceEquals(with, followed))
                        continue;
                    MoonTurn turn = OfPair(trip, moons, planet, followed, with, smallSteps);
                    turn.spanSeconds = span;
                    // Where any time may be a launch the second of the two only sets where the steps stand: one will do.
                    if (smallSteps && (triedSmall == f || !turn.TakeSmallSteps()))
                        continue;
                    triedSmall = f;
                    MoonTour own = turn.tour;
                    if (own.OnPath.Count < own.Moons.Count)
                    {
                        string key = string.Join(",", own.OnPath);
                        if (!aimed.TryGetValue(key, out MoonBends bends))
                        {
                            aimed[key] = bends = MoonBends.TryRead(trip, pieces, planet.GravParameter, own.Targets(), out string why,
                                ways: new MoonBends.Ways { HomeStretches = own.EndsAt != null, EndsAt = own.EndsAt });
                            reached[key] = bends != null ? own.ReachOf(bends) : null;
                            reason = reason ?? why;
                        }
                        if (bends == null)
                            continue;
                        turn.bends = bends;
                    }
                    turn.ReadTourShare(turn.bends != null ? reached[string.Join(",", own.OnPath)] : null, 0, MaxSmallSteps / paths);
                    if (turn.gaveUp)
                    {
                        reason = TooRare;
                        return null;
                    }
                    if (turn.UsableShare <= 0.0)
                    {
                        reason = "the moons never line up [" + turn + "]";
                        continue;
                    }
                    if (best == null || turn.IsBetterThan(best))
                        best = turn;
                }
            for (int price = 1; best?.bends != null && price < MoonTour.Prices && best.TourSilentSeconds > MaxTourSilentSeconds; price++)
                best.ReadTourShare(best.tour.ReachOf(best.bends, price), price, MaxSmallSteps);
            reason = best != null ? null : reason ?? "no two of its moons line up";
            return best;
        }

        /// <summary>True when the stations of the flight have to be in place at every launch.</summary>
        internal bool MeetsStations => tour != null && tour.MeetsStations;

        /// <summary>The coast to its last moon takes as long as the station there asks for (<see cref="MoonTour.EndsAt"/>).</summary>
        internal bool EndsWhenItFits => tour?.EndsAt != null;

        /// <summary>Whether both turn the part of a flight at each moon alike on a launch so long after the recorded one: that
        /// part goes with the station there, so with another reading of the station it is another path. Pure.</summary>
        internal static bool TurnAlike(MoonTurn a, MoonTurn b, double offsetSeconds, double radians)
            => a == null || b == null ? a == b : MoonTour.TurnAlike(a.tour, b.tour, offsetSeconds, radians);

        /// <summary>How much longer that is on a launch <paramref name="offsetSeconds"/> after the recorded one. False when it
        /// cannot be flown. Pure.</summary>
        internal bool TryReachLast(double offsetSeconds, out double extraSeconds)
            => tour.TryReachLast(bends, offsetSeconds, TurnRadians(offsetSeconds) % TwoPi, tour.PriceAt(offsetSeconds), out extraSeconds);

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
            MoonTour.VisitedMoon followed, MoonTour.VisitedMoon with, bool smallSteps)
        {
            double planetRate = TwoPi / planet.RotationPeriod;
            double turnRate = followed != null ? followed.Rate : planetRate;
            bool AsFast(double rate) => Math.Abs(rate - turnRate) <= SamePeriod * Math.Abs(turnRate);
            MoonTour.StationClock timedBy = moons.TimedBy(with);
            double withRate = timedBy?.Rate ?? with.Rate;
            bool anyTime = AsFast(withRate);
            // The other moon is on the path where the two line up, and beside it on the small steps between.
            // A path that follows a tilted or stretched orbit goes round unevenly, and no moon keeps to it.
            bool even = followed == null || StaysOnPath(followed);
            var onPath = new HashSet<string>(StringComparer.Ordinal);
            var shares = new Dictionary<string, double>(StringComparer.Ordinal);
            var turns = new Dictionary<string, Func<double, double>>(StringComparer.Ordinal);
            if (!trip.TouchesPlanet)
                shares[trip.PlanetName] = turnRate / planetRate;
            foreach (MoonTour.VisitedMoon moon in moons.Moons)
            {
                if (even && moon.Clock == null && StaysOnPath(moon) && ((ReferenceEquals(moon, with) && !smallSteps) || AsFast(moon.Rate)))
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
                BiasSeconds = timedBy != null && !anyTime ? timedBy.TurnAt(0.0) / (withRate - turnRate) : 0.0,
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

        private bool TakeSmallSteps()
        {
            double lap = double.PositiveInfinity;
            foreach (MoonTour.VisitedMoon moon in tour.Moons)
                if (tour.TimedBy(moon) != null)
                    lap = Math.Min(lap, moon.Clock.LapSeconds);
            // From a base only the moons say when: beside their line-up the station at the last one may stand better.
            bool fromABase = double.IsInfinity(lap) && tour.EndsAt != null;
            if (fromABase)
                lap = tour.Find(tour.EndsAt).Clock.LapSeconds;
            double steps = Math.Ceiling(PeriodSeconds * (fromABase ? PlacesFromABase : PlacesOnStationLap) / lap);
            smallSteps = !AnyTime && steps > 1.0;
            if (smallSteps)
                PeriodSeconds /= steps;
            return smallSteps;
        }

        // Of small steps in a row that all fit, the one before and the one after this one have no smaller corner. Of a flight
        // that ends where its coast fits the station every step will do: it leaves as soon as the ship before is back.
        private bool HasTheSmallestCorner(double offsetSeconds, MoonBend.Aim[] aims)
        {
            if (tour.EndsAt != null)
                return true;
            double corner = WorstCorner(aims);
            return !(WorstCorner(AimAll(new MoonLaunch(offsetSeconds - PeriodSeconds))) <= corner)
                && !(WorstCorner(AimAll(new MoonLaunch(offsetSeconds + PeriodSeconds))) < corner);
        }

        // Not a number where not all fits.
        private static double WorstCorner(MoonBend.Aim[] aims)
        {
            double worst = aims == null ? double.NaN : 0.0;
            for (int i = 0; aims != null && i < aims.Length; i++)
                worst = Math.Max(worst, aims[i].EdgeStep);
            return worst;
        }

        private bool IsBetterThan(MoonTurn other)
        {
            bool goesOn = TourSilentSeconds <= MaxTourSilentSeconds;
            if (goesOn != other.TourSilentSeconds <= MaxTourSilentSeconds)
                return goesOn;
            double often = flightsPerSecond, others = other.flightsPerSecond;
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
        private void ReadTourShare(double[] reach, int price, int mostSmallSteps)
        {
            int steps = (int)Math.Min(AnyTime ? MaxStepsAhead : smallSteps ? mostSmallSteps : tour.MeetsStations ? MaxStationSteps : MaxTourSteps,
                Math.Max(ShareSamples, (tour.MeetsStations ? 2.0 * MaxTourSilentSeconds : TourHoldsForSeconds) / PeriodSeconds));
            tourReach = reach;
            int longest = (int)(MaxTourSilentSeconds / PeriodSeconds);
            var droughts = new List<MoonTour.Drought>();
            int triedBefore = tour.PassesTried;
            int good = 0, silent = 0, asked = 0, met = 0, since = 0;
            bool last = true;
            double burns = 0.0, freeFrom = double.NegativeInfinity;
            int flights = 0;
            SilentSteps = 0;
            for (int i = 0; i <= steps; i++)
            {
                double offset = i * PeriodSeconds - BiasSeconds;
                if (tour.EndsAt != null && price == 0 && i < steps && offset < freeFrom)
                {
                    // No ship leaves while the one before is on its way.
                    silent++;
                    last = false;
                    continue;
                }
                bool fits = i < steps && tour.PriceAt(offset) >= price - 1;
                if (i < steps && !fits)
                {
                    // Launched for less before.
                    good++;
                    flights++;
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
                    if (gaveUp = tour.EndsAt != null && Math.Max(asked, tour.PassesTried - triedBefore) > MostTried)
                        return;
                    MoonBend.Aim[] aims = tour.AimAll(bends, offset, TurnRadians(offset) % TwoPi, price);
                    fits = last = aims != null && (!smallSteps || HasTheSmallestCorner(offset, aims));
                    for (int b = 0; fits && b < aims.Length; b++)
                        burns += aims[b].BurnMetersPerSecond;
                    if (fits)
                        met++;
                    if (smallSteps && tour.EndsAt == null && price == 0 && met >= SmallStepLaunches)
                        steps = i + 1;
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
                if (!fits)
                    continue;
                good++;
                if (offset >= freeFrom)
                {
                    flights++;
                    freeFrom = offset + spanSeconds;
                }
                if (tour.EndsAt != null && price == 0 && flights >= SmallStepLaunches)
                    steps = i + 1;
            }
            // The recorded flight itself always fits.
            UsableShare = tour.MeetsStations && good <= 1 ? 0.0 : good / (double)steps;
            flightsPerSecond = UsableShare > 0.0 ? flights / (steps * PeriodSeconds) : 0.0;
            if (price == 0)
                meanBurn = met > 0 ? burns / met : 0.0;
            tour.Droughts.AddRange(droughts);
        }
    }
}
