using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Reaim
{
    /// <summary>
    /// The launches of a flight from a station of a moon to one of its planet, or back, before it goes on to another
    /// planet, where no turn of the whole way finds both stations and the moon in place
    /// (<see cref="MoonCarriedLeg"/>: a moon on a tilted orbit, docs/dev/route-and-loop-rules.md section 9). What is flown
    /// round the planet is turned onto the planet's station as it stands then, what is flown round the moon onto the
    /// moon's, and the ship changes its course once on the way between the two (<see cref="MoonBend"/>). So only the two
    /// stations have to fit: that comes round once in a few laps of the lower one. Pure.
    /// </summary>
    internal sealed class AimedLeg
    {
        // The passes of the planet's station read for the longest wait: three laps of the moon and so many launches, no more
        // than so many passes.
        private const int LapsRead = 3, LaunchesRead = 100, MostPassesRead = 6000;
        // A pass further off than any gap that was read is waited for as long as twice that.
        private const double LongestSearched = 2.0;
        // The cheapest moment lies within this share of a lap of the pass: both sides are asked for, and halved so often.
        private const double SearchedShare = 1.0 / 16.0;
        private const int HalvingsToRead = 6, HalvingsToFly = 18;
        // A path that would step by this much more than is allowed at the moon's edge as recorded cannot be aimed to step less.
        private const double EdgeStepAimedAway = 0.5;
        private const int MostKnown = 16, MostLaunchesKnown = 256;

        // Read over thousands of passes, and a route builds its flight again for every ship and at every change.
        private sealed class Answers
        {
            internal double LongestGap, MeanGap;
            internal readonly Dictionary<double, double> LastBefore = new Dictionary<double, double>();
        }

        private static readonly Dictionary<string, Answers> known = new Dictionary<string, Answers>();
        private readonly Answers answers;
        private readonly Dictionary<double, AimedMoonExit> exits = new Dictionary<double, AimedMoonExit>();

        private readonly StationOverhead atPlanet, atMoon;
        private readonly MoonCarriedTurn moon;
        private readonly MoonBends bends;
        private readonly double[] key;

        /// <summary>The longest time between two launches; infinite for fewer than two.</summary>
        internal double LongestGapSeconds => answers.LongestGap;
        /// <summary>The same on the average.</summary>
        internal double MeanGapSeconds => answers.MeanGap;

        /// <param name="atPlanet">The passes of the planet's station over its place turned with the moon.</param>
        /// <param name="atMoon">Those of the moon's station.</param>
        /// <param name="bends">The coasts between the two that are aimed.</param>
        internal AimedLeg(StationOverhead atPlanet, StationOverhead atMoon, MoonCarriedTurn moon, MoonBends bends)
        {
            this.atPlanet = atPlanet;
            this.atMoon = atMoon;
            this.moon = moon;
            this.bends = bends;
            var numbers = new List<double>();
            atPlanet.AddKeyTo(numbers);
            atMoon.AddKeyTo(numbers);
            moon.AddKeyTo(numbers);
            foreach (MoonBend b in bends.All)
                numbers.AddRange(b.Numbers());
            key = numbers.ToArray();
            string name = string.Join(" ", numbers.ConvertAll(v => v.ToString("R", CultureInfo.InvariantCulture)));
            if (known.TryGetValue(name, out answers))
                return;
            if (known.Count >= MostKnown)
                known.Clear();
            known[name] = answers = ReadGaps();
        }

        /// <summary>Everything the launches are worked out from, for the digest of a window.</summary>
        internal IReadOnlyList<double> DigestValues => key;

        private Answers ReadGaps()
        {
            double begun = double.NaN, last = double.NaN, longest = 0.0, until = LapsRead * Math.Abs(moon.TurnsAs.RotationPeriod);
            int found = 0;
            for (int k = 0; k < MostPassesRead && (found < LaunchesRead || last - begun < until); k++)
            {
                double at = CheapestNear(k, HalvingsToRead, out _, out bool allowed);
                if (!allowed)
                    continue;
                if (found++ == 0)
                    begun = at;
                else
                    longest = Math.Max(longest, at - last);
                last = at;
            }
            return found > 1 ? new Answers { LongestGap = longest, MeanGap = (last - begun) / (found - 1) }
                : new Answers { LongestGap = double.PositiveInfinity, MeanGap = double.PositiveInfinity };
        }

        // The moment by pass k of the planet's station at which the ships are aimed for least, and whether a launch may stand
        // on it; not a number where they cannot be aimed.
        private double CheapestNear(long k, int halvings, out double cost, out bool allowed)
        {
            double at = atPlanet.NearestStep(k);
            cost = double.PositiveInfinity;
            allowed = false;
            if (!MayFit(at))
                return double.NaN;
            cost = Cost(at, out allowed);
            double half = SearchedShare * atPlanet.PeriodSeconds;
            for (int i = 0; i < halvings; i++, half *= 0.5)
            {
                double middle = at;
                foreach (double next in new[] { middle - half, middle + half })
                {
                    double there = Cost(next, out bool may);
                    if (!(there < cost))
                        continue;
                    cost = there;
                    allowed = may;
                    at = next;
                }
            }
            return double.IsInfinity(cost) ? double.NaN : at;
        }

        // Asked cheaply first: whether the moon's station has gone round about as far as the way has to turn.
        private bool MayFit(double offsetSeconds)
        {
            if (!atMoon.TryTurnOnto(offsetSeconds, out TrajectoryMath.AxisTurn there))
                return false;
            TrajectoryMath.AxisTurn path = TrajectoryMath.AxisTurn.About(new Vector3d(0.0, 0.0, 1.0), moon.Degrees(offsetSeconds));
            foreach (MoonBend b in bends.All)
                if (b.EdgeStepBetween(there, path) > b.Limit.EdgeStep + EdgeStepAimedAway)
                    return false;
            return true;
        }

        // All the steps in the ships' velocities together (m/s); infinite where a ship cannot be aimed or a station is out of reach.
        private double Cost(double offsetSeconds, out bool allowed)
        {
            allowed = false;
            if (!TryAim(offsetSeconds, out MoonBend.Aim[] aims, out _, out _))
                return double.PositiveInfinity;
            double cost = 0.0;
            allowed = true;
            for (int i = 0; i < aims.Length; i++)
            {
                cost += aims[i].BurnMetersPerSecond + aims[i].EdgeStep * bends.All[i].EdgeSpeed;
                allowed &= bends.All[i].Limit.Allow(aims[i]);
            }
            return cost;
        }

        private bool TryAim(double offsetSeconds, out MoonBend.Aim[] aims, out TrajectoryMath.AxisTurn planetTurn, out TrajectoryMath.AxisTurn moonTurn)
        {
            aims = null;
            moonTurn = default(TrajectoryMath.AxisTurn);
            if (!atPlanet.TryTurnOnto(offsetSeconds, out planetTurn) || !atMoon.TryTurnOnto(offsetSeconds, out moonTurn))
                return false;
            var all = new MoonBend.Aim[bends.All.Count];
            for (int i = 0; i < all.Length; i++)
            {
                moon.StateAt(bends.All[i].CrossingUT + offsetSeconds, out Vector3d position, out Vector3d velocity);
                if (!bends.All[i].TryAim(0.0, 0.0, position, velocity, out all[i], tilt: moonTurn, planetTilt: planetTurn))
                    return false;
            }
            aims = all;
            return true;
        }

        /// <summary>The last launch at or before <paramref name="offsetSeconds"/>; the cheapest there was when none comes within
        /// <see cref="LongestSearched"/> times <see cref="LongestGapSeconds"/>.</summary>
        internal double LastBefore(double offsetSeconds)
        {
            if (answers.LastBefore.TryGetValue(offsetSeconds, out double last))
                return last;
            if (answers.LastBefore.Count >= MostLaunchesKnown)
                answers.LastBefore.Clear();
            return answers.LastBefore[offsetSeconds] = ReadLastBefore(offsetSeconds);
        }

        private double ReadLastBefore(double offsetSeconds)
        {
            double earliest = offsetSeconds - LongestSearched * LongestGapSeconds, best = double.NaN, bestCost = double.PositiveInfinity;
            long first = (long)Math.Floor((offsetSeconds + atPlanet.BiasSeconds) / atPlanet.PeriodSeconds) + 1;
            for (long k = first; k * atPlanet.PeriodSeconds - atPlanet.BiasSeconds >= earliest; k--)
            {
                double at = CheapestNear(k, HalvingsToFly, out double cost, out bool allowed);
                if (!(at <= offsetSeconds))
                    continue;
                if (allowed)
                    return at;
                if (cost < bestCost)
                {
                    bestCost = cost;
                    best = at;
                }
            }
            return double.IsNaN(best) ? (first - 1) * atPlanet.PeriodSeconds - atPlanet.BiasSeconds : best;
        }

        /// <summary>What a launch <paramref name="offsetSeconds"/> later than recorded flies in place of the recorded coasts,
        /// with the turns at the planet and at the moon; null where the ships cannot be aimed then.</summary>
        internal AimedMoonExit WayOf(double offsetSeconds)
        {
            if (exits.TryGetValue(offsetSeconds, out AimedMoonExit way))
                return way;
            if (exits.Count >= MostLaunchesKnown)
                exits.Clear();
            return exits[offsetSeconds] = Write(offsetSeconds);
        }

        private AimedMoonExit Write(double offsetSeconds)
        {
            if (!TryAim(offsetSeconds, out MoonBend.Aim[] aims, out TrajectoryMath.AxisTurn planetTurn, out TrajectoryMath.AxisTurn moonTurn))
                return null;
            var coasts = new OrbitSegment[aims.Length];
            for (int i = 0; i < aims.Length; i++)
                if (!bends.All[i].TryWriteSegment(aims[i], moon.Planet.BodyName, out coasts[i]))
                    return null;
            return new AimedMoonExit(moon.Planet, moon.Moon.BodyName, 0.0, bends, coasts, aims, atTheMoon: moonTurn, atThePlanet: planetTurn);
        }

        /// <summary>What a launch asks of its ships, each with what is allowed, for the log.</summary>
        internal string DescribeLineUp(double offsetSeconds)
        {
            var ic = CultureInfo.InvariantCulture;
            if (!TryAim(offsetSeconds, out MoonBend.Aim[] aims, out _, out _))
                return "not aimed";
            var parts = new string[aims.Length];
            for (int i = 0; i < parts.Length; i++)
                parts[i] = "burn=" + aims[i].BurnMetersPerSecond.ToString("F2", ic) + " of " + bends.All[i].Limit.BurnMetersPerSecond.ToString("F0", ic)
                    + "m/s, edge step=" + aims[i].EdgeStep.ToString("F3", ic) + " of " + bends.All[i].Limit.EdgeStep.ToString("F2", ic);
            return string.Join("; ", parts);
        }

        public override string ToString()
        {
            var ic = CultureInfo.InvariantCulture;
            return "aimed between [" + atPlanet + "] and [" + atMoon + "] round " + moon.Moon.BodyName + " (" + bends + ") every "
                + MeanGapSeconds.ToString("F0", ic) + "s, at most " + LongestGapSeconds.ToString("F0", ic) + "s";
        }
    }
}
