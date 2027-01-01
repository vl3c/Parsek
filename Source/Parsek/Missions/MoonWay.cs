using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>What the planet's end of a flight to its moon stands on, and so when and how far turned it can be
    /// flown: the turning ground, a station that goes round by itself, or a station that the flight meets over the
    /// recorded ground.</summary>
    internal struct PlanetTie
    {
        /// <summary>The planet turns the path by this much a second (radians); 0 at a station, whose orbit stands
        /// still in space.</summary>
        public double TurnRate;
        /// <summary>The station's lap; 0 on the ground, where any time will do.</summary>
        public double LapSeconds;
        /// <summary>How far the live station is ahead of the recorded one (seconds of its lap).</summary>
        public double BiasSeconds;
        /// <summary>For a flight that comes to the station from the ground, or goes down from it: when the station
        /// passes over the recorded ground as it did. Null for every other end.</summary>
        public StationOverhead Passes;
        /// <summary>For a flight whose part at the station turns with the moon it comes from or goes to: that moon, the
        /// station being met wherever on its orbit the turned path then crosses it (<see cref="Passes"/>). Null for every
        /// other end.</summary>
        public MoonTurn Moon;
        // The planet's own turning (radians a second), where the path turns with the moon.
        private double groundRate;
        /// <summary>For a flight that meets two stations of the planet on this way: how it comes from the one to the other. Null
        /// for every other.</summary>
        public StationHop Hop;

        internal static PlanetTie Ground(double daySeconds) => new PlanetTie { TurnRate = 2.0 * Math.PI / daySeconds };

        internal static PlanetTie Station(double lapSeconds, double biasSeconds)
            => new PlanetTie { LapSeconds = lapSeconds, BiasSeconds = biasSeconds };

        /// <summary>A station that has to stand over the recorded ground: the planet turns the path there too, and the
        /// station comes by once per lap of it over that ground.</summary>
        internal static PlanetTie StationOverGround(StationOverhead passes, double daySeconds)
            => new PlanetTie
            {
                TurnRate = 2.0 * Math.PI / daySeconds, LapSeconds = passes.PeriodSeconds, BiasSeconds = passes.BiasSeconds, Passes = passes,
            };

        /// <summary>A station that is met wherever the path crosses its orbit, turned as far as <paramref name="moon"/> has
        /// gone round: once per lap of it against the moon.</summary>
        internal static PlanetTie StationOnThePath(StationOverhead passes, MoonTurn moon, double daySeconds)
            => new PlanetTie
            {
                TurnRate = 2.0 * Math.PI / moon.MeanLapSeconds, LapSeconds = passes.PeriodSeconds, BiasSeconds = passes.BiasSeconds, Passes = passes,
                Moon = moon, groundRate = 2.0 * Math.PI / daySeconds,
            };

        /// <summary>The second of two stations on the way out, met as it stands to the first.</summary>
        internal static PlanetTie StationAfterAnother(StationHop hop)
            => new PlanetTie
            {
                TurnRate = hop.Turn.Rate, LapSeconds = hop.Passes.PeriodSeconds, BiasSeconds = hop.Passes.BiasSeconds, Passes = hop.Passes, Hop = hop,
            };

        internal bool IsStation => LapSeconds > 0.0;

        /// <summary>How far the path is turned at this end (radians) on a flight that is there
        /// <paramref name="offsetSeconds"/> later than recorded. Pure.</summary>
        internal double TurnRadians(double offsetSeconds)
            => Moon?.MoonRadians(offsetSeconds) ?? (Passes != null && Hop != null ? Hop.Turn.Radians(offsetSeconds) : TurnRate * offsetSeconds);

        /// <summary>The same as the seconds the planet takes to turn so far. Pure.</summary>
        internal double TurnedSeconds(double offsetSeconds) => Moon != null ? Moon.MoonRadians(offsetSeconds) / groundRate : offsetSeconds;

        /// <summary>How long after <paramref name="offsetSeconds"/> the station is next in its recorded place (0 to
        /// one lap); 0 on the ground.</summary>
        internal double SecondsToPlace(double offsetSeconds)
        {
            if (!IsStation)
                return 0.0;
            double past = (offsetSeconds + BiasSeconds) % LapSeconds;
            return past > 0.0 ? LapSeconds - past : -past;
        }

        /// <summary>How the path at this end of the flight is turned about <paramref name="planetName"/>. Pure.</summary>
        internal LoopPathTurn PathTurnAt(string planetName)
        {
            LoopPathTurn turn = Moon != null ? Moon.PathTurnWithTheMoon(planetName, groundRate)
                : !IsStation || Passes != null ? LoopPathTurn.WithGround
                : new LoopPathTurn(new Dictionary<string, double>(StringComparer.Ordinal) { [planetName] = 0.0 });
            // Up to the first station such a flight goes with the ground, which a flight that starts docked never touches.
            if (Hop?.AtTheSecond != null && Hop.Beside != null)
                turn = LoopPathTurn.WithGround;
            return Hop?.PathTurnAfter(turn) ?? turn;
        }

        public override string ToString()
            => Moon != null ? "station on the path turned with the moon [" + Passes + "]" : Hop != null ? "two stations [" + Hop + "]"
                : Passes != null ? "station over the ground [" + Passes + "]" : IsStation ? "station lap=" + LapSeconds.ToString("F2", CultureInfo.InvariantCulture) + "s" : "ground";
    }

    // One of the two ways between a planet and its moon: out from where the flight starts to the moon, or home
    // from the moon to where it ends (rules file section 6, plan-route-catch-up-hop.md section 11).
    //
    // The moon's end is fixed first: when the ship is there, a station of the moon stands where it is met, and the
    // path is turned to where the moon is (MoonTurn). The planet's end stands on the turning ground or at a station,
    // and those are somewhere else then. Two things bring the ends together, in the order the owner set:
    //  - a round, level low orbit is left, or come down from, at another point of the lap (LowOrbitWait): any
    //    angle fits, and the time follows from it;
    //  - the coast is flown up to a twentieth longer or shorter (MoonBend): a ship comes to a launch site some
    //    degrees off, or to a station some minutes off, with a small burn on the way.
    // The home way is the way out seen backwards in time, so one rule serves both. Pure.
    internal sealed class MoonWay
    {
        /// <summary>The most a coast is flown longer or shorter, as a share of it (owner ruling 2026-12-24).</summary>
        internal const double MaxStretch = MoonBends.MaxStretch;

        // The lengths a coast is tried at on each side of the recorded one.
        private const int StretchSteps = 16;
        // How many more laps in the low orbit are tried to come to a station in time.
        private const int MostExtraLaps = 8;
        // No launch within the burn's limit bends the path by more than this much (radians).
        private const double MaxBend = 0.35;
        // Shorter than this a ship neither waits nor coasts longer.
        private const double SameTimeSeconds = 1e-3;
        private const double TwoPi = 2.0 * Math.PI;
        // A wait that hangs on when the ship is at the moon is settled to this. The moon's mean turn is in every step, so
        // what is left is only by how much it runs ahead of that on a stretched or tilted orbit.
        private const double SettledSeconds = 1e-6;
        private const int SettleSteps = 32;

        private readonly bool isHome;
        private readonly PlanetTie tie;
        private readonly MoonTurn moon;
        private readonly LowOrbitWait lowOrbit;
        private readonly double mostExtraSeconds;
        // The way to the last of several moons, whose station it takes as long as it has to for.
        private readonly bool endsAtAMoon;
        private readonly List<MoonBend> bends = new List<MoonBend>();

        /// <summary>What one launch changes on this way.</summary>
        internal struct FlownWay
        {
            /// <summary>Null when the low orbit is left as recorded, and with none.</summary>
            public LadderCircling Wait;
            public MoonLaunch.Way Way;
            /// <summary>Docked at the first of two stations of the planet; null for none.</summary>
            public LadderCircling Beside;
            /// <summary>How far that station was moved ahead since the ship left it.</summary>
            public double MovedSeconds;
            public bool Changes => Beside != null || Wait != null || Way.ExtraSeconds != 0.0 || Way.PlanetSideTurn != 0.0;
            public double Seconds => ToStationSeconds + (Beside?.Seconds ?? 0.0);
            /// <summary>Between the moon and the station of the planet next to it.</summary>
            public double ToStationSeconds => (Wait?.Seconds ?? 0.0) + Way.ExtraSeconds;
        }

        internal LowOrbitWait LowOrbit => lowOrbit;
        internal PlanetTie Tie => tie;

        /// <summary>The recorded instant at which the path goes over from the planet's end to the moon's turn, or
        /// back. What was recorded where an aimed coast ends has the turn that coast brings the ship to.</summary>
        internal double TurnsAtUT
            => lowOrbit?.LeaveUT ?? (endsAtAMoon ? bends[0].CrossingUT - LoopPathTurn.JustBeforeSeconds : isHome ? moon.Bends.JointUTOf(MoonLeg.Home) - LoopPathTurn.JustBeforeSeconds : moon.Bends.JointUTOf(MoonLeg.Out));

        /// <summary>The recorded instant up to which the planet's ground fits the path on the way out, or from which on it does on the
        /// way home: positive infinity for one that ends at two stations.</summary>
        internal double FitsGroundUntilUT => tie.Hop?.Beside?.LeaveUT ?? TurnsAtUT;
        internal double FitsGroundFromUT => tie.Hop != null ? double.PositiveInfinity : TurnsAtUT;

        /// <summary>The recorded instant the clock first changes at on this way.</summary>
        internal double ChangesFromUT => lowOrbit?.LeaveUT ?? bends[0].HoldUT;

        /// <summary>True for a ship that flies this way.</summary>
        internal bool Flies(uint ship) => tie.Hop?.Beside?.Ship == ship || tie.Hop?.AtTheSecond?.Docked?.Ship == ship || (lowOrbit != null ? lowOrbit.Ship == ship : bends.Exists(b => b.Ship == ship));

        private MoonWay(bool isHome, in PlanetTie tie, MoonTurn moon, LowOrbitWait lowOrbit)
        {
            this.isHome = isHome;
            this.tie = tie;
            this.moon = moon;
            this.lowOrbit = lowOrbit;
            endsAtAMoon = isHome && moon.EndsWhenItFits;
            MoonLeg leg = isHome ? MoonLeg.Home : MoonLeg.Out;
            double shortest = double.PositiveInfinity;
            for (int i = 0; moon.Bends != null && i < moon.Bends.All.Count; i++)
                if (moon.Bends.All[i].Leg == leg && lowOrbit?.BodyName != moon.Bends.All[i].Moon)
                {
                    bends.Add(moon.Bends.All[i]);
                    shortest = Math.Min(shortest, moon.Bends.All[i].EndUT - moon.Bends.All[i].StartUT);
                }
            mostExtraSeconds = bends.Count > 0 && !double.IsNaN(bends[0].HoldUT) ? MaxStretch * shortest : 0.0;
        }

        /// <summary>
        /// The way out, or <paramref name="isHome"/> the way home, of the flight <paramref name="moon"/> turns, from or
        /// to <paramref name="tie"/>. <paramref name="lowOrbit"/> is null for one that flew none. Null with
        /// <paramref name="reason"/> when nothing brings its two ends together. Pure.
        /// </summary>
        internal static MoonWay TryBuild(
            bool isHome, in PlanetTie tie, MoonTurn moon, LowOrbitWait lowOrbit, out string reason)
        {
            var way = new MoonWay(isHome, tie, moon, lowOrbit);
            bool aimedAlready = lowOrbit != null && way.bends.Exists(b => isHome ? b.EndUT > lowOrbit.LeaveUT : b.StartUT < lowOrbit.LeaveUT);
            reason = aimedAlready ? "the ship is aimed at the moon before it leaves the low orbit"
                : lowOrbit == null && way.bends.Count == 0 ? "the coast to the moon is not aimed" : null;
            return reason == null ? way : null;
        }

        /// <summary>The way of a flight from moon to moon to the one it ends at (<see cref="MoonTour.EndsAt"/>).</summary>
        internal static MoonWay ToTheLastMoon(MoonTurn moon) => new MoonWay(true, default, moon, null);

        /// <summary>How the path is turned at this end of the flight. Pure.</summary>
        internal LoopPathTurn PathTurnAt(string planetName) => endsAtAMoon ? moon.PathTurn : tie.PathTurnAt(planetName);

        /// <summary>
        /// The way of a launch that is at its station of the planet <paramref name="offsetSeconds"/> later than recorded,
        /// where that time is given and the one at the moon, <paramref name="atTheMoonSeconds"/>, follows from it.
        /// False when it cannot be flown. Pure.
        /// </summary>
        internal bool TryFlyFromStation(double offsetSeconds, out double atTheMoonSeconds, out FlownWay flown)
        {
            flown = default;
            atTheMoonSeconds = offsetSeconds;
            if (lowOrbit == null)
                return TryFlyStraightFromStation(offsetSeconds, ref atTheMoonSeconds, out flown);
            // The moon goes on while the ship waits, faster than the ship when that waits in a very high orbit.
            // Ahead counts the ground's turning over the wait too, which the ship leaves behind: a way home flies to a station alone.
            double seconds = 0.0, moonRate = moon.MeanTurnRate - tie.TurnRate;
            for (int i = 0; i < SettleSteps; i++)
            {
                double last = seconds;
                seconds = lowOrbit.SecondsFor(Ahead(atTheMoonSeconds) - moonRate * seconds, moon.MeanTurnRate);
                atTheMoonSeconds = isHome ? offsetSeconds - seconds : offsetSeconds + seconds;
                if (Math.Abs(seconds - last) < SettledSeconds)
                    return !(seconds > SameTimeSeconds) || lowOrbit.TryMake(seconds, Ahead(atTheMoonSeconds) + tie.TurnRate * seconds, out flown.Wait);
            }
            return false;
        }

        /// <summary>
        /// The way of a launch that is at its station of the planet <paramref name="offsetSeconds"/> later than recorded and
        /// at the moon <paramref name="atTheMoonSeconds"/> later, both given: the low orbit takes the turn and as many laps
        /// as fit, the coast the rest. False when it cannot be flown. Pure.
        /// </summary>
        internal bool TryFlyBetween(double offsetSeconds, double atTheMoonSeconds, out FlownWay flown)
        {
            flown = default;
            double left = isHome ? offsetSeconds - atTheMoonSeconds : atTheMoonSeconds - offsetSeconds;
            if (lowOrbit == null)
                return TryCoast(atTheMoonSeconds, left, SideTurn(atTheMoonSeconds, left), out flown.Way, out _);
            double ahead = Ahead(atTheMoonSeconds), lap = TwoPi / Math.Abs(lowOrbit.Rate - tie.TurnRate), wait = lowOrbit.SecondsFor(ahead, tie.TurnRate);
            if (lap - wait < SameTimeSeconds)
                wait = 0.0;
            wait += Math.Max(0.0, Math.Round((left - wait) / lap)) * lap;
            return TryCoast(atTheMoonSeconds, left - wait, 0.0, out flown.Way, out _)
                && (!(wait > SameTimeSeconds) || lowOrbit.TryMake(wait, ahead + tie.TurnRate * wait, out flown.Wait));
        }

        // As TryFlyStraight, from the other end. When it is at the moon goes with the length of the coast, and with that how
        // far the moon's ground has turned: what the ship's speed steps by at the edge counts as a burn too.
        private bool TryFlyStraightFromStation(double offsetSeconds, ref double atTheMoonSeconds, out FlownWay flown)
        {
            flown = default;
            double least = double.PositiveInfinity;
            for (int i = -StretchSteps; i <= StretchSteps; i++)
            {
                double extra = mostExtraSeconds == 0.0 ? 0.0 : i * mostExtraSeconds / StretchSteps, at = isHome ? offsetSeconds - extra : offsetSeconds + extra;
                if (TryCoast(at, extra, SideTurn(at, extra), out MoonLaunch.Way way, out double burn, true) && burn < least)
                {
                    least = burn;
                    atTheMoonSeconds = at;
                    flown.Way = way;
                }
            }
            return least < double.PositiveInfinity;
        }

        private double TieTurn(double offsetSeconds) => tie.TurnRadians(offsetSeconds);

        /// <summary>What a launch that is at the moon <paramref name="offsetSeconds"/> later than recorded changes on this
        /// way; false when it cannot be flown. Pure.</summary>
        internal bool TryFly(double offsetSeconds, out FlownWay flown)
            => endsAtAMoon ? TryFlyToTheLastMoon(offsetSeconds, out flown)
                : tie.Moon != null ? TryFlyToThePath(offsetSeconds, out flown)
                : tie.Passes != null ? TryFlyOverGround(offsetSeconds, out flown)
                : (lowOrbit != null ? TryFlyFromLowOrbit(offsetSeconds, out flown) : TryFlyStraight(offsetSeconds, out flown))
                    && (tie.Hop == null || (isHome ? tie.Hop.TryFlyOn(offsetSeconds + flown.ToStationSeconds, out flown.Beside)
                        : TryWaitAtTheSecond(offsetSeconds, ref flown)));

        private bool TryWaitAtTheSecond(double offsetSeconds, ref FlownWay flown)
            => tie.Hop.TryComeToTheSecondBefore(offsetSeconds - flown.ToStationSeconds, lowOrbit, flown.Wait?.Seconds ?? 0.0, lowOrbit == null ? 0.0 : Ahead(offsetSeconds),
                out flown.Wait, out flown.Beside);

        private bool TryFlyToTheLastMoon(double offsetSeconds, out FlownWay flown)
        {
            bool flies = moon.TryReachLast(offsetSeconds, out double extra);
            flown = new FlownWay { Way = new MoonLaunch.Way(flies ? extra : 0.0, 0.0) };
            return flies;
        }

        // The planet's end after its own changes, which come before the moon on the way out and after it at home.
        private double EndOffset(double offsetSeconds, double seconds) => isHome ? offsetSeconds + seconds : offsetSeconds - seconds;

        // How much further round a ship leaves the low orbit than it came into it, before the wait's own seconds.
        private double Ahead(double offsetSeconds)
        {
            double ahead = moon.TurnRadians(offsetSeconds) - TieTurn(offsetSeconds);
            return (isHome ? -ahead : ahead) % TwoPi;
        }

        // How much longer the way has to take for the station to be in its place: 0 to a lap.
        private double SecondsToStation(double offsetSeconds, double seconds)
        {
            double left = tie.SecondsToPlace(EndOffset(offsetSeconds, seconds));
            return isHome || left == 0.0 ? left : tie.LapSeconds - left;
        }

        /// <summary>How many seconds after the station a launch that changes <paramref name="flown"/> on this way
        /// comes to its place there, negative before it: 0 as launched, not once the station was moved.</summary>
        internal double LateAtStation(double offsetSeconds, in FlownWay flown)
        {
            double end = EndOffset(offsetSeconds, flown.ToStationSeconds);
            if (tie.Hop?.AtTheSecond != null)
                return tie.Hop.LateAtSecond(end, 0.0);
            if (tie.Passes != null)
                return !isHome && tie.Hop != null ? tie.Hop.LateAtSecond(end, flown.MovedSeconds) : tie.Passes.LeftoverOrNaN(end);
            double left = tie.SecondsToPlace(end);
            return left <= 0.5 * tie.LapSeconds ? -left : tie.LapSeconds - left;
        }

        /// <summary>The same at the other of two stations of the planet: the first on the way out, the last at home.</summary>
        internal double LateAtOtherStation(double offsetSeconds, in FlownWay flown)
            => isHome ? tie.Hop.LateAtSecond(offsetSeconds + flown.Seconds, flown.MovedSeconds) : tie.Hop.LateAtFirst(offsetSeconds - flown.Seconds);

        private bool TryFlyFromLowOrbit(double offsetSeconds, out FlownWay flown)
        {
            flown = default;
            double ahead = Ahead(offsetSeconds);
            if (!tie.IsStation)
                return lowOrbit.TryWaitForGround(ahead, tie.TurnRate, SameTimeSeconds, out flown.Wait);
            double seconds = lowOrbit.SecondsFor(ahead, tie.TurnRate);
            double lap = TwoPi / Math.Abs(lowOrbit.Rate - tie.TurnRate);
            for (int laps = 0; laps <= MostExtraLaps; laps++, seconds += lap)
            {
                double late = SecondsToStation(offsetSeconds, seconds);
                // The last digits of the station's lap: no coast is aimed again for them.
                if (tie.LapSeconds - late < SameTimeSeconds)
                    late = 0.0;
                if (!TryStretch(offsetSeconds, late, out MoonLaunch.Way way))
                    continue;
                flown.Way = way;
                return !(seconds > SameTimeSeconds) || lowOrbit.TryMake(seconds, ahead + tie.TurnRate * seconds, out flown.Wait);
            }
            return false;
        }

        // The planet's end is flown over the ground, so it stands on one of the station's passes there. From the pass
        // nearest in time to the moon on, each asks for one turn of the path and leaves so long for it: the low orbit
        // takes the turn and as many laps as fit, the coast takes the rest.
        private bool TryFlyOverGround(double offsetSeconds, out FlownWay flown)
        {
            flown = default;
            int away = isHome ? 1 : -1;
            double nearest = (offsetSeconds - away * mostExtraSeconds + tie.BiasSeconds) / tie.LapSeconds;
            long step = (long)(isHome ? Math.Ceiling(nearest) : Math.Floor(nearest));
            for (int i = 0; i <= MostExtraLaps; i++, step += away)
            {
                LadderCircling beside = null;
                if (!tie.Passes.TryReadExactPass(step, out double end) || (tie.Hop != null && !tie.Hop.TryComeUpBefore(end, out beside)))
                    continue;
                flown.Beside = beside;
                double left = away * (end - offsetSeconds);
                if (lowOrbit == null)
                {
                    if (TryCoast(offsetSeconds, left, SideTurn(offsetSeconds, left), out flown.Way, out _))
                        return true;
                    continue;
                }
                double turn = away * (TieTurn(end) - moon.TurnRadians(offsetSeconds)) % TwoPi, lap = TwoPi / Math.Abs(lowOrbit.Rate);
                double wait = lowOrbit.SecondsFor(turn, 0.0);
                if (lap - wait < SameTimeSeconds)
                    wait = 0.0;
                double laps = Math.Max(0.0, Math.Round((left - wait) / lap));
                foreach (double seconds in new[] { wait + laps * lap, wait + (laps + (left > wait + laps * lap ? 1.0 : -1.0)) * lap })
                {
                    double extra = left - seconds;
                    flown.Way = default;
                    if (seconds < 0.0 || (Math.Abs(extra) >= SameTimeSeconds && !TryCoast(offsetSeconds, extra, 0.0, out flown.Way, out _)))
                        continue;
                    if (!(seconds > SameTimeSeconds) || lowOrbit.TryMake(seconds, turn, out flown.Wait))
                        return true;
                }
            }
            flown = default;
            return false;
        }

        // The path is turned with the moon at both ends, so any pass of the station will do that the coast can be flown
        // to: the one that asks least of the ship.
        private bool TryFlyToThePath(double offsetSeconds, out FlownWay flown)
        {
            flown = default;
            double least = double.PositiveInfinity;
            long last = (long)Math.Floor((offsetSeconds + mostExtraSeconds + tie.BiasSeconds) / tie.LapSeconds);
            for (long step = (long)Math.Ceiling((offsetSeconds - mostExtraSeconds + tie.BiasSeconds) / tie.LapSeconds); step <= last; step++)
            {
                if (!tie.Passes.TryReadExactPass(step, out double end))
                    continue;
                double extra = isHome ? end - offsetSeconds : offsetSeconds - end;
                if (TryCoast(offsetSeconds, extra, SideTurn(offsetSeconds, extra), out MoonLaunch.Way way, out double burn) && burn < least)
                {
                    least = burn;
                    flown.Way = way;
                }
            }
            return least < double.PositiveInfinity;
        }

        // The coast `late` seconds longer, or as much shorter as brings it to the station's pass before.
        private bool TryStretch(double offsetSeconds, double late, out MoonLaunch.Way way)
        {
            way = default;
            if (late < SameTimeSeconds)
                return true;
            double early = late - tie.LapSeconds;
            return TryCoast(offsetSeconds, late <= -early ? late : early, 0.0, out way, out _)
                || TryCoast(offsetSeconds, late <= -early ? early : late, 0.0, out way, out _);
        }

        private bool TryCoast(double offsetSeconds, double extraSeconds, double sideTurn, out MoonLaunch.Way way, out double burn, bool withEdgeStep = false)
        {
            burn = 0.0;
            way = new MoonLaunch.Way(extraSeconds, sideTurn);
            if (!(Math.Abs(extraSeconds) <= mostExtraSeconds) || !(Math.Abs(sideTurn) <= MaxBend))
                return false;
            foreach (MoonBend bend in bends)
            {
                if (!moon.TryAimOne(bend, offsetSeconds, way, out MoonBend.Aim aim))
                    return false;
                burn += aim.BurnMetersPerSecond + (withEdgeStep ? aim.EdgeStep * bend.EdgeSpeed : 0.0);
            }
            return true;
        }

        // Without a low orbit the ends meet at an angle, and the burn on the way takes it out: of the lengths the
        // coast can have, the one that asks least of the ship.
        private bool TryFlyStraight(double offsetSeconds, out FlownWay flown)
        {
            flown = default;
            if (tie.IsStation)
            {
                double late = SecondsToStation(offsetSeconds, 0.0), turn = SideTurn(offsetSeconds, 0.0);
                return TryCoast(offsetSeconds, late, turn, out flown.Way, out _)
                    || TryCoast(offsetSeconds, late - tie.LapSeconds, turn, out flown.Way, out _);
            }
            double least = double.PositiveInfinity;
            for (int i = -StretchSteps; i <= StretchSteps; i++)
            {
                double extra = i * mostExtraSeconds / StretchSteps;
                if (TryCoast(offsetSeconds, extra, SideTurn(offsetSeconds, extra), out MoonLaunch.Way way, out double burn) && burn < least)
                {
                    least = burn;
                    flown.Way = way;
                }
                if (mostExtraSeconds == 0.0)
                    break;
            }
            return least < double.PositiveInfinity;
        }

        private double SideTurn(double offsetSeconds, double extraSeconds, double movedSeconds = 0.0)
        {
            double turn = (TieTurn(EndOffset(offsetSeconds, extraSeconds) - movedSeconds) - moon.TurnRadians(offsetSeconds)) % TwoPi;
            return turn > Math.PI ? turn - TwoPi : turn < -Math.PI ? turn + TwoPi : turn;
        }

        internal bool WaitsAt(double ut) => (tie.Hop?.AtTheSecond?.Docked ?? lowOrbit) is LowOrbitWait wait && IsAt(ut, wait.LeaveUT);

        internal bool WaitsDockedAt(double ut) => tie.Hop?.Beside != null && IsAt(ut, tie.Hop.Beside.LeaveUT);

        internal bool StretchesAt(double ut) => bends.Count > 0 && IsAt(ut, bends[0].HoldUT);

        private static bool IsAt(double ut, double placeUT) => Math.Abs(ut - placeUT) <= StationLadder.CommitmentMoveSlackSeconds;

        /// <summary>This way as a launch that is at the moon <paramref name="offsetSeconds"/> later than recorded flew
        /// it, with such a wait, so much longer a coast and so long docked at the other station (for so many
        /// laps, where it left after whole ones). False when the recording has no place for them any
        /// more. Pure.</summary>
        internal bool TryRestore(double offsetSeconds, double waitSeconds, double extraSeconds, out FlownWay flown, double dockedSeconds = 0.0, long dockedLaps = 1, long waitLaps = 1)
        {
            double leaves = tie.Hop == null ? 0.0 : EndOffset(offsetSeconds, waitSeconds + extraSeconds + (isHome ? dockedSeconds : 0.0));
            double moved = tie.Hop == null ? 0.0 : MovedSince();
            flown = new FlownWay
            {
                MovedSeconds = moved, Way = new MoonLaunch.Way(extraSeconds, lowOrbit != null || endsAtAMoon ? 0.0 : SideTurn(offsetSeconds, extraSeconds, isHome ? 0.0 : moved)),
            };
            return (extraSeconds == 0.0 || mostExtraSeconds > 0.0)
                && (waitSeconds == 0.0 || (tie.Hop?.AtTheSecond != null
                    ? tie.Hop.TryWaitAtTheSecond(lowOrbit, waitSeconds, lowOrbit == null ? 0.0 : Ahead(offsetSeconds), waitLaps, out flown.Wait)
                    : lowOrbit != null && lowOrbit.TryMake(waitSeconds, TurnInOrbit(), out flown.Wait)))
                && (dockedSeconds == 0.0 || (tie.Hop != null && tie.Hop.TryWaitAgain(dockedSeconds, leaves, moved, dockedLaps, out flown.Beside)));

            // How far the first of two stations was moved since: read where the ship came to it, else by the low orbit it left for the moon.
            double MovedSince()
                => isHome ? LateAtStation(offsetSeconds, new FlownWay { Way = new MoonLaunch.Way(waitSeconds + extraSeconds, 0.0) })
                    : tie.Hop.Beside != null ? tie.Hop.MovedSinceItCame(leaves - dockedSeconds)
                    : lowOrbit != null && tie.Hop.AtTheSecond == null ? tie.Hop.MovedSinceItLeft(leaves, moon.TurnRadians(offsetSeconds) - lowOrbit.TurnAfter(waitSeconds)) : 0.0;

            double TurnInOrbit() => tie.Passes != null && tie.Hop != null ? moon.TurnRadians(offsetSeconds) - TieTurn(leaves - moved)
                : Ahead(offsetSeconds) + tie.TurnRate * (waitSeconds + extraSeconds);
        }

        /// <summary>Adds what <paramref name="flown"/> changes on this way, in the order it is flown.</summary>
        internal void AddChanges(in FlownWay flown, List<PathChange> changes)
        {
            if (!isHome && flown.Beside != null)
                changes.Add(new PathChange { AtUT = flown.Beside.AtUT, Seconds = flown.Beside.Seconds });
            if (!isHome && flown.Wait != null)
                changes.Add(new PathChange { AtUT = flown.Wait.AtUT, Seconds = flown.Wait.Seconds });
            if (flown.Way.ExtraSeconds != 0.0)
                changes.Add(new PathChange { AtUT = bends[0].HoldUT, Seconds = flown.Way.ExtraSeconds });
            if (isHome && flown.Wait != null)
                changes.Add(new PathChange { AtUT = flown.Wait.AtUT, Seconds = flown.Wait.Seconds });
            if (isHome && flown.Beside != null)
                changes.Add(new PathChange { AtUT = flown.Beside.AtUT, Seconds = flown.Beside.Seconds });
        }

        public override string ToString()
        {
            var ic = CultureInfo.InvariantCulture;
            return (endsAtAMoon ? "to the last moon's station" : tie.ToString()) + " " + (lowOrbit != null ? "low orbit=[" + lowOrbit + "]" : "no low orbit, turnsAt=" + TurnsAtUT.ToString("F2", ic))
                + " stretch<=" + mostExtraSeconds.ToString("F1", ic) + "s";
        }
    }
}
