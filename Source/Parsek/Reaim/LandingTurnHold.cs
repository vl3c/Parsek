using System;

namespace Parsek.Reaim
{
    /// <summary>
    /// The clock side of a looped landing's turn: how long the ship waits at the edge of its target's sphere
    /// in each window, and the turn of its way in (<see cref="LandingAim"/>) that leaves no wait. The replay's
    /// clock and the window's path both read these formulas; the type names no other, so neither pulls the
    /// other in. Pure.
    /// </summary>
    internal static partial class LandingTurnHold
    {
        /// <summary>A target whose day is longer than this always turns its way in: its landing place can be
        /// weeks away, so neither a wait nor an aimed arrival is asked for (owner, 2026-12-23, "Moho turns too
        /// slowly for it"). 24 hours, the longest wait the rules allow.</summary>
        internal const double SlowTargetDaySeconds = 86400.0;

        /// <summary>The clock terms the turned way in has to cancel, stamped on the plan by the loop unit's
        /// build: the unit's first arrival hold, its cadence and the target's day. A default value (no day)
        /// is a unit whose windows wait.</summary>
        internal partial struct Terms
        {
            public double FirstHoldSeconds;
            public double CadenceSeconds;
            public double TargetDaySeconds;
            /// <summary><see cref="TargetDaySeconds"/> is a moon's way round the target, for a flight that ends
            /// at that moon: it comes round in a few days at most, and the ship meets it by arriving then.</summary>
            public bool IsMoonOrbit;
            /// <summary>The clock waits in an orbit round the target, for the moon the flight goes on to: at the
            /// edge nothing waits and nothing has to be in place.</summary>
            public bool WaitsInOrbit;

            /// <summary>How much later than the even step window N arrives (a flight that starts at a moon,
            /// <see cref="MoonLaunchTiming.DepartureOffsetSeconds"/>); null on a unit of even steps.</summary>
            public Func<long, double> WindowOffsetSeconds;

            /// <summary>On a flight to a moon that does not go round evenly (<c>MoonArrivalAim</c>): how far the
            /// clock's day has to go on for a turn of the way in, and the turn for a clock. Null where the two
            /// are one angle. The clock of a moon of a moon also hangs on the window
            /// (<see cref="ArrivalShiftSeconds"/>, the first argument).</summary>
            public Func<double, double, double> ClockDegreesOf;
            public Func<double, double> PathDegreesOf;

            /// <summary>On a flight to several moons (<c>MoonsArrivalAim</c>): the wait of a window whose way in is
            /// turned so far, which no one day gives (the same arguments). Null on any other.</summary>
            public Func<double, double, double> WaitSecondsOf;

            /// <summary>On a landing past a moon that goes round on a clock of its own (<c>PassedMoonClock</c>): the
            /// target's day, where <see cref="TargetDaySeconds"/> is how long a window may take to meet that moon and
            /// <see cref="WaitSecondsOf"/> knows both; <see cref="GroundAheadSeconds"/> is how much further round than its
            /// recorded place the target is when no time has gone by. 0 on any other.</summary>
            public double LandsEverySeconds;

            /// <summary>How much later than recorded the first window reaches the target's edge.</summary>
            public double FirstArrivalShiftSeconds;

            /// <summary>What arriving when the place has come round may cost (<see cref="LandingAim"/>).</summary>
            public SpeedLimits Limits;

            /// <summary>The same for window <paramref name="window"/>, before any wait.</summary>
            internal double ArrivalShiftSeconds(long window)
                => FirstArrivalShiftSeconds + window * CadenceSeconds
                    + (WindowOffsetSeconds == null ? 0.0 : WindowOffsetSeconds(window));

            internal bool Usable
                => FirstHoldSeconds > 0.0 && TargetDaySeconds > 0.0 && !double.IsInfinity(TargetDaySeconds)
                    && !double.IsNaN(CadenceSeconds) && !double.IsInfinity(CadenceSeconds);

            /// <summary>Every window turns its way in (<see cref="SlowTargetDaySeconds"/>).</summary>
            internal bool EveryWindowTurns => Usable && !IsMoonOrbit
                && (LandsEverySeconds > 0.0 ? LandsEverySeconds : TargetDaySeconds) > SlowTargetDaySeconds;

            /// <summary>The unturned arrival's wait at the edge in window <paramref name="window"/>, by the
            /// clock's own formula.</summary>
            internal double HoldSeconds(long window)
                => PerLoopHoldSeconds(
                    WindowOffsetSeconds == null ? FirstHoldSeconds
                        : HoldArrivingLater(FirstHoldSeconds, WindowOffsetSeconds(window), TargetDaySeconds),
                    window, CadenceSeconds, TargetDaySeconds);

            /// <summary>The same terms for a unit whose every arrival is <paramref name="laterSeconds"/>
            /// later.</summary>
            internal Terms ArrivingLater(double laterSeconds)
            {
                Terms moved = this;
                moved.FirstHoldSeconds = HoldArrivingLater(FirstHoldSeconds, laterSeconds, TargetDaySeconds);
                moved.FirstArrivalShiftSeconds += laterSeconds;
                return moved;
            }

            /// <summary>The turn (<see cref="GroundTurnDegrees"/>) that leaves window <paramref name="window"/>
            /// no wait.</summary>
            internal double GroundTurn(long window)
            {
                if (LandsEverySeconds > 0.0)
                    return GroundTurnDegrees(
                        WaitUntilAsRecorded(ArrivalShiftSeconds(window) + GroundAheadSeconds, LandsEverySeconds), LandsEverySeconds);
                double clockDeg = GroundTurnDegrees(HoldSeconds(window), TargetDaySeconds);
                return PathDegreesOf == null ? clockDeg : PathDegreesOf(clockDeg);
            }

            /// <summary>The wait of an arrival turned by <paramref name="psiDeg"/>.</summary>
            internal double HoldSeconds(long window, double psiDeg)
                => WaitSecondsOf != null ? WaitSecondsOf(ArrivalShiftSeconds(window), psiDeg)
                    : TurnedHoldSeconds(HoldSeconds(window), ClockDegrees(window, psiDeg), TargetDaySeconds);

            /// <summary>How far the clock's day goes on in window <paramref name="window"/> for a turn of its way
            /// in: as far as makes it wait <see cref="HoldSeconds(long, double)"/>.</summary>
            internal double ClockDegrees(long window, double psiDeg)
                => WaitSecondsOf != null
                    ? 360.0 * (WaitSecondsOf(ArrivalShiftSeconds(window), psiDeg) - HoldSeconds(window)) / TargetDaySeconds
                    : ClockDegreesOf == null ? psiDeg : ClockDegreesOf(ArrivalShiftSeconds(window), psiDeg);
        }

        /// <summary>The clock's hold of window <paramref name="window"/> without a turn
        /// (<see cref="GhostPlaybackLogic.ComputePerLoopArrivalHoldSeconds"/> has the contract). Pure.</summary>
        internal static double PerLoopHoldSeconds(double w0, long window, double cadence, double targetDaySeconds)
        {
            if (!(w0 > 0.0))
                return w0;
            if (double.IsNaN(targetDaySeconds) || double.IsInfinity(targetDaySeconds) || targetDaySeconds <= 0.0)
                return w0;
            double inner = (w0 - window * (cadence % targetDaySeconds)) % targetDaySeconds;
            return (inner + targetDaySeconds) % targetDaySeconds;
        }

        /// <summary>How long after an arrival <paramref name="arrivalShiftSeconds"/> later than recorded something that
        /// comes round once in <paramref name="periodSeconds"/> is where it was recorded, in [0, period). Pure.</summary>
        internal static double WaitUntilAsRecorded(double arrivalShiftSeconds, double periodSeconds)
            => PerLoopHoldSeconds(periodSeconds, 1L, arrivalShiftSeconds, periodSeconds);

        /// <summary>A unit's first hold <paramref name="w0"/> for an arrival <paramref name="laterSeconds"/>
        /// later: what is lined up at the target has moved on by that much, so the wait is that much shorter,
        /// round the period. In (0, period]: a whole period stands for no wait, since 0 is a unit that holds
        /// nothing; <see cref="PerLoopHoldSeconds"/> takes it back out. <paramref name="w0"/> bit-equal for no
        /// hold, no move or a degenerate period. Pure.</summary>
        internal static double HoldArrivingLater(double w0, double laterSeconds, double periodSeconds)
        {
            if (!(w0 > 0.0) || laterSeconds == 0.0 || double.IsNaN(laterSeconds) || double.IsInfinity(laterSeconds)
                || double.IsNaN(periodSeconds) || double.IsInfinity(periodSeconds) || periodSeconds <= 0.0)
                return w0;
            double inner = ((w0 - laterSeconds) % periodSeconds + periodSeconds) % periodSeconds;
            return inner > 0.0 ? inner : periodSeconds;
        }

        /// <summary>How long the target takes to turn by <paramref name="turnDegrees"/> (signed); 0 for no
        /// turn or a degenerate day. Pure.</summary>
        internal static double TurnSeconds(double turnDegrees, double targetDaySeconds)
        {
            if (turnDegrees == 0.0 || double.IsNaN(turnDegrees) || double.IsInfinity(turnDegrees))
                return 0.0;
            if (double.IsNaN(targetDaySeconds) || double.IsInfinity(targetDaySeconds) || targetDaySeconds <= 0.0)
                return 0.0;
            return turnDegrees / 360.0 * targetDaySeconds;
        }

        /// <summary>A hold this close to 0 or to a whole target day is no hold: the turn that cancels the
        /// wait rounds to either side of it, and a hair under a day would wait the whole day. Far under one
        /// physics frame of planet turn.</summary>
        internal const double HoldSnapSeconds = 1e-4;

        /// <summary><c>(W_N + psi / 360 * day) mod day</c> in [0, day), 0 within
        /// <see cref="HoldSnapSeconds"/> of either end; <paramref name="perLoopHold"/> bit-equal for no
        /// turn or a degenerate day. Pure.</summary>
        internal static double TurnedHoldSeconds(double perLoopHold, double turnDegrees, double targetDaySeconds)
        {
            double s = TurnSeconds(turnDegrees, targetDaySeconds);
            if (s == 0.0)
                return perLoopHold;
            double inner = ((perLoopHold + s) % targetDaySeconds + targetDaySeconds) % targetDaySeconds;
            return inner < HoldSnapSeconds || targetDaySeconds - inner < HoldSnapSeconds ? 0.0 : inner;
        }

        /// <summary>The turn (degrees, (-180, 180]) that needs no wait in a window whose unturned arrival
        /// would wait <paramref name="holdSeconds"/>: the target stands that much short of the landing place,
        /// so the way in turns back by it.</summary>
        internal static double GroundTurnDegrees(double holdSeconds, double targetDaySeconds)
        {
            if (!(targetDaySeconds > 0.0) || double.IsInfinity(targetDaySeconds)
                || double.IsNaN(holdSeconds) || double.IsInfinity(holdSeconds))
                return 0.0;
            double psi = -360.0 * (holdSeconds % targetDaySeconds) / targetDaySeconds;
            return psi <= -180.0 ? psi + 360.0 : psi;
        }
    }
}
