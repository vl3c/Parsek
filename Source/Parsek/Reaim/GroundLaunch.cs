using System;

namespace Parsek.Reaim
{
    /// <summary>
    /// A looped flight to another planet that starts on the ground. The recorded climb is drawn over that ground, so it
    /// leaves in the direction the ground has turned to: the launch time is the turn, as at a moon
    /// (<see cref="MoonLaunchTurns"/>), with the planet's own day in the place of the moon's round. Nothing waits before
    /// the planet's edge (owner ruling 2026-12-24).
    /// <para>The hour at which the ground points the climb where the window's path goes comes once a day, within half a
    /// day of the window's best one, and a launch takes it (<see cref="MoonLaunchTurns"/> settles it as it does a moon's).
    /// On a planet with a long day (Moho: 56 Kerbin days; todo LOOP-LAUNCH-FROM-A-SLOW-PLANET) that is too far from the
    /// best one: there a launch keeps the best hour, with a corner at the edge, and only moves where that corner would be
    /// more than <see cref="OrbitDepartureTurn.MaxFixedExitCornerDegrees"/> (<see cref="Settle"/>).</para>
    /// <para>Plain numbers, pure: the solve is a delegate.</para>
    /// </summary>
    internal sealed class GroundLaunch
    {
        // A corner of 180 degrees comes down to 90 in a quarter of a day; the rest is for the planet, which moves on
        // meanwhile, and for a window that does not solve from the nearest hours.
        private const int MostSteps = 15;
        // Seven degrees of ground: a window is cheap to ask, but not free.
        private const double StepDays = 0.02;

        /// <summary>Test-only: such a flight launches on whole days of its planet and waits before the edge, as one whose
        /// hour cannot turn it still does.</summary>
        internal static bool OffForTesting;

        internal string Planet { get; }
        /// <summary>The planet's day against the stars, negative where it turns backwards.</summary>
        internal double DaySeconds { get; }

        /// <summary>The day is too long to wait for the hour that points the climb right: a corner is left at the edge.</summary>
        internal bool LongDay { get; }

        internal GroundLaunch(string planet, double daySeconds, bool longDay)
        {
            Planet = planet;
            DaySeconds = daySeconds;
            LongDay = longDay;
        }

        /// <summary>The most two launches can be closer together than the cadence says. Pure.</summary>
        internal double SpreadSeconds => (LongDay ? 2.0 * MostSteps * StepDays : 1.0) * Math.Abs(DaySeconds);

        /// <summary>How far the ground has turned after <paramref name="seconds"/>, degrees in (-180, 180]. Pure.</summary>
        internal double TurnDegrees(double seconds) => OrbitArrivalTurn.Wrap180(seconds / DaySeconds % 1.0 * 360.0);

        /// <summary>
        /// On a long day, the launch of a window that leaves the planet at <paramref name="wholeDepartureUT"/> when it is a whole number
        /// of the planet's days after the recorded one, <paramref name="offBestSeconds"/> from the window's best hour: the
        /// hour near that one from which the ship changes course least, with the ground where it stands then. (A window
        /// close to half a round of the Sun has hours whose path is tilted far out of the planets' plane; the first
        /// that solves may be one.) A window that solves from none leaves at its best hour, with its reason.
        /// <paramref name="solveFromTheGroundAt"/> answers for a departure at a live UT. Where
        /// <paramref name="solveQuicklyAt"/> is given every hour is asked that way first, and the way in to the target's
        /// moon, which takes ten times as long, is looked for from the best of them on until none that is left looks
        /// better. Pure.
        /// </summary>
        internal MoonWindowTurn Settle(
            double wholeDepartureUT, double offBestSeconds, Func<double, MoonTurnAnswer> solveFromTheGroundAt,
            Func<double, MoonTurnAnswer> solveQuicklyAt = null)
        {
            var shifts = new double[2 * MostSteps + 1];
            shifts[0] = -offBestSeconds;
            for (int step = 1; step <= MostSteps; step++)
                for (int way = 0; way <= 1; way++)
                    shifts[2 * step - 1 + way] = -offBestSeconds + (2 * way - 1) * step * StepDays * Math.Abs(DaySeconds);
            MoonTurnAnswer[] answers = Array.ConvertAll(
                shifts, shift => (solveQuicklyAt ?? solveFromTheGroundAt)(wholeDepartureUT + shift));
            int at = Best(answers);
            while (answers[at].MoonWayLeftOut)
            {
                answers[at] = solveFromTheGroundAt(wholeDepartureUT + shifts[at]);
                at = Best(answers);
            }
            double bestShift = shifts[at];
            MoonTurnAnswer best = answers[at];
            return new MoonWindowTurn
            {
                TurnDegrees = TurnDegrees(bestShift), ShiftSeconds = bestShift, Decline = best.Decline, Detail = best.Detail,
            };
        }

        // The first of the best: the hours stand in the order of how far they are from the window's best one.
        private static int Best(MoonTurnAnswer[] answers)
        {
            int best = 0;
            for (int i = 1; i < answers.Length; i++)
                if (IsBetter(answers[i], answers[best]))
                    best = i;
            return best;
        }

        // A path that meets both planets before one that jumps at the target, that one before none; then the one that
        // changes course least.
        internal static bool IsBetter(in MoonTurnAnswer a, in MoonTurnAnswer than)
        {
            if (a.Decline != null || than.Decline != null)
                return a.Decline == null && than.Decline != null;
            return a.ArrivalJumps != than.ArrivalJumps ? than.ArrivalJumps
                : a.BendMetersPerSecond < than.BendMetersPerSecond;
        }
    }
}
