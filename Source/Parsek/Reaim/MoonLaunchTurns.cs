using System;
using System.Collections.Generic;

namespace Parsek.Reaim
{
    // The turned windows of a flight that starts at a moon (todo REAIM-MOON-LAUNCH,
    // docs/dev/plans/plan-reaim-moon-launch.md section 6; owner rulings 2026-12-22: "No jump" at the
    // planet's edge, and the ship leaves the moon where the moon is).
    //
    // A launch theta / 360 of a moon orbit later leaves a moon that stands theta further round, so the
    // moon, the climb out of its SOI and the fall past the planet all turn by theta about the planet's
    // pole (about the moon's own orbit normal when that orbit is tilted, as Minmus's is): the launch time
    // IS the turn. The turn wanted is the departure turn's psiD
    // (OrbitDepartureTurn), read for the day the ship leaves on, and that day moves with the launch. So
    // the two are solved together, by feeding each the other: the planet moves about 1/70 as fast as the
    // Mun does and 1/9 as fast as Minmus, so the rounds close in on it by about that much each.
    //
    // PURE: the solve itself is a delegate (ReaimPlaybackResolver.SolveMoonTurnAt).

    /// <summary>One window's turn, or why it launches on a whole moon orbit.</summary>
    internal struct MoonWindowTurn
    {
        /// <summary>Null on a turned window.</summary>
        public string Decline;
        public string Detail;
        /// <summary>The turn of the moon and of everything drawn up to the planet's edge; 0 when declined.</summary>
        public double TurnDegrees;
        /// <summary>The launch shift from the whole moon orbit nearest the window's best day that turns
        /// the moon by it; 0 when declined.</summary>
        public double ShiftSeconds;
    }

    /// <summary>What the departure solve answers for one departure instant.</summary>
    internal struct MoonTurnAnswer
    {
        /// <summary>Null when the departure turns by <see cref="PsiDeg"/>.</summary>
        public string Decline;
        public string Detail;
        public double PsiDeg;
    }

    /// <summary>
    /// The turns of one unit's windows, each solved when first asked for and kept, so every reader of the
    /// unit's launch times (<c>MoonLaunchTiming.WindowAt</c>) gets one answer. A window whose solve declines or does not
    /// settle keeps its whole-orbit launch, turn 0.
    /// </summary>
    internal sealed class MoonLaunchTurns
    {
        internal const string ReasonNotSettled = "launch-turn-not-settled";
        internal const int MaxRounds = 32;
        /// <summary>The launch shift is settled when a round moves it by less than this: under half a
        /// metre at the planet's edge for the Mun.</summary>
        internal const double SettledSeconds = 1e-4;

        private readonly Func<long, double> wholeDepartureUT;
        private readonly Func<long, double> wholeOffBestSeconds;
        private readonly double moonPeriodSeconds;
        private readonly Func<double, MoonTurnAnswer> solveAt;
        private readonly Dictionary<long, MoonWindowTurn> byWindow = new Dictionary<long, MoonWindowTurn>();

        /// <param name="wholeDepartureUT">Each window's planet departure without a turn.</param>
        /// <param name="wholeOffBestSeconds">How far that is from the window's best day.</param>
        /// <param name="moonPeriodSeconds">One orbit of the moon.</param>
        /// <param name="solveAt">The departure turn wanted for a planet departure at a live UT.</param>
        internal MoonLaunchTurns(
            Func<long, double> wholeDepartureUT, Func<long, double> wholeOffBestSeconds,
            double moonPeriodSeconds, Func<double, MoonTurnAnswer> solveAt)
        {
            this.wholeDepartureUT = wholeDepartureUT;
            this.wholeOffBestSeconds = wholeOffBestSeconds;
            this.moonPeriodSeconds = moonPeriodSeconds;
            this.solveAt = solveAt;
        }

        internal MoonWindowTurn For(long window)
        {
            if (window < 0)
                return default(MoonWindowTurn);
            if (!byWindow.TryGetValue(window, out MoonWindowTurn turn))
            {
                turn = Settle(wholeDepartureUT(window), wholeOffBestSeconds(window), moonPeriodSeconds, solveAt);
                byWindow[window] = turn;
            }
            return turn;
        }

        /// <summary>
        /// The launch shift from the whole-orbit departure <paramref name="wholeDepartureUT"/>, itself
        /// <paramref name="offBestSeconds"/> from the window's best day, at which the moon has turned as far
        /// as the departure solve then asks. The turn comes back once a moon orbit; the one nearest the best
        /// day is taken. Pure.
        /// </summary>
        internal static MoonWindowTurn Settle(
            double wholeDepartureUT, double offBestSeconds, double moonPeriodSeconds,
            Func<double, MoonTurnAnswer> solveAt)
        {
            double shift = 0.0;
            for (int round = 0; round < MaxRounds; round++)
            {
                MoonTurnAnswer a = solveAt(wholeDepartureUT + shift);
                if (a.Decline != null || double.IsNaN(a.PsiDeg) || double.IsInfinity(a.PsiDeg))
                    return new MoonWindowTurn { Decline = a.Decline ?? ReasonNotSettled, Detail = a.Detail };
                double turned = a.PsiDeg / 360.0 * moonPeriodSeconds;
                // Which turn round the planet: nearest the best day, then the one the rounds are on, so
                // two equally good ones cannot swap for ever.
                double near = round < 3 ? -offBestSeconds : shift;
                double next = turned + Math.Round((near - turned) / moonPeriodSeconds) * moonPeriodSeconds;
                bool settled = Math.Abs(next - shift) < SettledSeconds;
                shift = next;
                if (settled)
                    return new MoonWindowTurn { TurnDegrees = a.PsiDeg, ShiftSeconds = shift };
            }
            return new MoonWindowTurn { Decline = ReasonNotSettled };
        }
    }
}
