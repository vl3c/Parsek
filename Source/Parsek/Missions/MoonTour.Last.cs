using System;

namespace Parsek
{
    // The last moon of a flight from a moon of a planet to another, docking with a station there (rules file section 7). The
    // station has a lap of its own, so it hardly ever stands where the turned path comes to it when all before it fits. The
    // coast to that moon is flown up to MoonWay.MaxStretch longer or shorter then, until the station does.
    internal sealed partial class MoonTour
    {
        private const double SettledSeconds = 1e-5, SameTimeSeconds = 1e-3;
        private const int SettleSteps = 20;

        /// <summary>The moon whose station is reached that way; null when every station is met as long after the launch as
        /// recorded.</summary>
        internal string EndsAt { get; private set; }

        /// <summary>How many passes of that station have been tried, over all launches asked for.</summary>
        internal int PassesTried { get; private set; }

        private bool IsLast(string moon) => EndsAt != null && string.Equals(EndsAt, moon, StringComparison.Ordinal);

        /// <summary>The clock its launches are timed to at <paramref name="moon"/>, null where none has to fit the time
        /// it leaves.</summary>
        internal StationClock TimedBy(VisitedMoon moon) => IsLast(moon.Name) ? null : moon.Clock;

        /// <summary>Has the coast to <paramref name="moon"/> take as long as its station asks for. False when no station
        /// there times the flight.</summary>
        internal bool TryEndAt(string moon)
        {
            if (Find(moon)?.Clock == null)
                return false;
            EndsAt = moon;
            return true;
        }

        /// <summary>
        /// How much longer than recorded the coast to the last moon takes on a flight that is on a path turned by
        /// <paramref name="pathTurn"/>, <paramref name="offsetSeconds"/> later than recorded: until the station there stands
        /// where that path comes to it, on the pass that is nearest to the recorded time; else as near to that as the coast
        /// can be changed. False when it cannot be flown. Pure.
        /// </summary>
        internal bool TryReachLast(MoonBends bends, double offsetSeconds, double pathTurn, int price, out double extraSeconds)
        {
            StationClock clock = Find(EndsAt).Clock;
            double most = bends.MostExtraSeconds(MoonLeg.Home), lap = TwoPi / Math.Abs(clock.Rate);
            double first = 0.0, step = double.PositiveInfinity;
            for (int i = 0; i < SettleSteps && Math.Abs(step) > SettledSeconds; i++)
                first -= step = Near(clock.TurnAt(offsetSeconds + first) - pathTurn) / clock.Rate;
            extraSeconds = 0.0;
            if (Math.Abs(first) > most)
                return Fits(Math.Sign(first) * most, out extraSeconds);
            // Every pass within reach, the nearest first.
            int side = first < 0.0 ? -1 : 1;
            for (int laps = 0; laps * lap - Math.Abs(first) <= most; laps++)
                if (Fits(first - side * laps * lap, out extraSeconds) || (laps > 0 && Fits(first + side * laps * lap, out extraSeconds)))
                    return true;
            return false;

            bool Fits(double extra, out double flown)
            {
                PassesTried++;
                flown = Math.Abs(extra) < SameTimeSeconds ? 0.0 : extra;
                if (Math.Abs(flown) > most || !clock.IsMet(offsetSeconds + flown))
                    return false;
                foreach (MoonBend bend in bends.All)
                    if (IsLast(bend.Moon) && !TryAim(bend, offsetSeconds, pathTurn, price, new MoonLaunch.Way(flown, 0.0), out _))
                        return false;
                return true;
            }
        }
    }
}
