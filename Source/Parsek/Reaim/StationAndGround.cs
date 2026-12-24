using System;

namespace Parsek.Reaim
{
    /// <summary>
    /// The clock of an arrival that docks with a real station round its target and then comes down to the target's own
    /// ground. Both have to be right together: the whole arrival is turned by psi, the station has gone on by psi
    /// (<see cref="StationLap"/>) and so has the ground. The station gains on the ground by almost a whole round in every
    /// lap, so such a turn comes up about once a lap, each a little further round than the last, and a launch takes the one
    /// its path leads to best. The ship comes that much later, a day at most.
    /// The unit's clock counts those laps (<see cref="Laps"/>) as its one period; this type puts a turn into it and reads
    /// one out.
    /// Immutable, pure.
    /// </summary>
    internal sealed class StationAndGround
    {
        /// <summary>The most laps a ship may need for its first turn. A station that nearly keeps step with the ground needs
        /// more: such a flight is not timed to both.</summary>
        internal const int MostLapsToTheFirst = 4;

        private readonly StationLap lap;
        private readonly double lapSeconds, daySeconds, holdOnTimeSeconds;

        /// <summary>The laps in which every launch looks for its turn.</summary>
        internal int Laps { get; }

        /// <summary>What the unit's clock counts as one period.</summary>
        internal double PeriodSeconds => Laps * lapSeconds;

        private StationAndGround(StationLap lap, double lapSeconds, double daySeconds, double holdOnTimeSeconds, int laps)
        {
            this.lap = lap;
            this.lapSeconds = lapSeconds;
            this.daySeconds = daySeconds;
            this.holdOnTimeSeconds = holdOnTimeSeconds;
            Laps = laps;
        }

        /// <summary>
        /// Null when no turn has both in place soon enough (<see cref="LapsToTheFirst"/>), or the station is turned about its own
        /// tilted orbit, which carries the landing place off its latitude.
        /// <paramref name="daySeconds"/>: negative for a planet that turns backwards. The unit's first launch arrives
        /// <paramref name="firstShiftSeconds"/> later than recorded and would wait
        /// <paramref name="firstHoldSeconds"/> for the station to stand as recorded. <paramref name="roomSeconds"/>: how
        /// long a launch may wait. Pure.
        /// </summary>
        internal static StationAndGround TryMake(
            StationLap lap, double lapSeconds, double daySeconds, double firstShiftSeconds, double firstHoldSeconds,
            double roomSeconds)
        {
            int laps = lap == null || lap.Axis != null ? 0 : LapsToTheFirst(lapSeconds, daySeconds, lap.Direction);
            // Past one turn of the ground the same turns come again.
            double longest = Math.Min(Math.Min(LandingTurnHold.SlowTargetDaySeconds, Math.Abs(daySeconds)), roomSeconds);
            if (laps > 0 && longest > laps * lapSeconds)
                laps = (int)(longest / lapSeconds);
            double onTime = firstShiftSeconds + firstHoldSeconds;
            return laps == 0 || double.IsNaN(onTime) || double.IsInfinity(onTime)
                ? null : new StationAndGround(lap, lapSeconds, daySeconds, onTime, laps);
        }

        /// <summary>Whole laps in which a station (<paramref name="direction"/> +1 with the pole, -1 against it) gains or
        /// loses a whole round on the ground; 0 past <see cref="MostLapsToTheFirst"/>. Pure.</summary>
        internal static int LapsToTheFirst(double lapSeconds, double daySeconds, int direction)
        {
            if (!(lapSeconds > 0.0) || double.IsInfinity(lapSeconds) || daySeconds == 0.0 || double.IsNaN(daySeconds))
                return 0;
            double roundsPerLap = Math.Abs(direction - lapSeconds / daySeconds);
            return roundsPerLap * MostLapsToTheFirst >= 1.0 ? (int)Math.Ceiling(1.0 / roundsPerLap - 1e-9) : 0;
        }

        /// <summary><see cref="LandingTurnHold.Terms.PathDegreesOf"/>. Pure.</summary>
        internal double PathDegrees(double clockDeg) => lap.PathDegrees(OrbitArrivalTurn.Wrap180(Laps * (clockDeg % 360.0)));

        /// <summary><see cref="LandingTurnHold.Terms.ClockDegreesOf"/>: of the laps that have the station over an arrival
        /// turned by <paramref name="pathDeg"/>, the one that has the ground nearest to it. Pure.</summary>
        internal double ClockDegrees(double arrivalShiftSeconds, double pathDeg)
        {
            double unturned = Round(holdOnTimeSeconds - arrivalShiftSeconds), best = 0.0, least = double.PositiveInfinity;
            for (int k = 0; k < Laps; k++)
            {
                double clockDeg = (lap.ClockDegrees(pathDeg) + 360.0 * k) / Laps;
                double later = arrivalShiftSeconds + Round(unturned + clockDeg / 360.0 * PeriodSeconds);
                double miss = Math.Abs(Math.IEEERemainder(360.0 * (later % daySeconds) / daySeconds - pathDeg, 360.0));
                if (miss < least)
                {
                    least = miss;
                    best = clockDeg;
                }
            }
            return OrbitArrivalTurn.Wrap180(best);

            double Round(double seconds) => (seconds % PeriodSeconds + PeriodSeconds) % PeriodSeconds;
        }
    }
}
