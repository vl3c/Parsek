using System;

namespace Parsek.Reaim
{
    /// <summary>
    /// A looped flight to another planet that starts on the ground of a planet with a long day (Moho: 56 Kerbin days;
    /// todo LOOP-LAUNCH-FROM-A-SLOW-PLANET). The recorded climb is drawn over that ground, so it leaves in the
    /// direction the ground has turned to: the launch time is the turn, as at a moon (<see cref="MoonLaunchTurns"/>),
    /// with the planet's own day in the place of the moon's round. Nothing waits before the planet's edge (owner
    /// ruling 2026-12-24).
    /// <para>The hour at which the ground points the climb where the window's path goes can be half a day away, too far
    /// from the window's best one. So a launch keeps the best hour, with a corner at the edge, and only moves where that
    /// corner would be more than <see cref="OrbitDepartureTurn.MaxFixedExitCornerDegrees"/>.</para>
    /// <para>Plain numbers, pure: the solve is a delegate.</para>
    /// </summary>
    internal sealed class GroundLaunch
    {
        // A corner of 180 degrees comes down to 90 in a quarter of a day; the rest is for the planet, which moves on
        // meanwhile, and for a window that does not solve from the nearest hours.
        private const int MostSteps = 15;
        // Seven degrees of ground: a window is cheap to ask, but not free.
        private const double StepDays = 0.02;

        internal string Planet { get; }
        /// <summary>The planet's day against the stars, negative where it turns backwards.</summary>
        internal double DaySeconds { get; }

        internal GroundLaunch(string planet, double daySeconds)
        {
            Planet = planet;
            DaySeconds = daySeconds;
        }

        /// <summary>The most two launches can be closer together than the cadence says. Pure.</summary>
        internal double SpreadSeconds => 2.0 * MostSteps * StepDays * Math.Abs(DaySeconds);

        /// <summary>How far the ground has turned after <paramref name="seconds"/>, degrees in (-180, 180]. Pure.</summary>
        internal double TurnDegrees(double seconds) => OrbitArrivalTurn.Wrap180(seconds / DaySeconds % 1.0 * 360.0);

        /// <summary>
        /// The launch of a window that leaves the planet at <paramref name="wholeDepartureUT"/> when it is a whole number
        /// of the planet's days after the recorded one, <paramref name="offBestSeconds"/> from the window's best hour: the
        /// hour near that one from which the ship changes course least, with the ground where it stands then. (A window
        /// close to half a round of the Sun has hours whose path is tilted far out of the planets' plane; the first
        /// that solves may be one.) A window that solves from none leaves at its best hour, with its reason.
        /// <paramref name="solveFromTheGroundAt"/> answers for a departure at a live UT. Pure.
        /// </summary>
        internal MoonWindowTurn Settle(
            double wholeDepartureUT, double offBestSeconds, Func<double, MoonTurnAnswer> solveFromTheGroundAt)
        {
            double bestShift = -offBestSeconds;
            MoonTurnAnswer best = solveFromTheGroundAt(wholeDepartureUT + bestShift);
            for (int step = 1; step <= MostSteps; step++)
                for (int way = -1; way <= 1; way += 2)
                {
                    double shift = -offBestSeconds + way * step * StepDays * Math.Abs(DaySeconds);
                    MoonTurnAnswer a = solveFromTheGroundAt(wholeDepartureUT + shift);
                    if (!IsBetter(a, best))
                        continue;
                    best = a;
                    bestShift = shift;
                }
            return new MoonWindowTurn
            {
                TurnDegrees = TurnDegrees(bestShift), ShiftSeconds = bestShift, Decline = best.Decline, Detail = best.Detail,
            };
        }

        // A path that meets both planets before one that jumps at the target, that one before none; then the one that
        // changes course least.
        private static bool IsBetter(in MoonTurnAnswer a, in MoonTurnAnswer than)
        {
            if (a.Decline != null || than.Decline != null)
                return a.Decline == null && than.Decline != null;
            return a.ArrivalJumps != than.ArrivalJumps ? than.ArrivalJumps
                : a.BendMetersPerSecond < than.BendMetersPerSecond;
        }
    }
}
