using System;
using System.Collections.Generic;
using Parsek;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// W1 landings PR C, review F6: the route countdown of a unit that carries a hold or
    /// launch-alignment argument counts to the instant the drawn clock reaches the dock, not to
    /// the uniform instant (which is off by the per-window hold W_N). The reference instant is a
    /// brute scan of <see cref="RouteLoopClock.DockCycleIndexAt"/>, independent of the bisection.
    /// </summary>
    [Collection("Sequential")]
    public class RouteHeldCountdownTests : IDisposable
    {
        // ArrivalAlignHoldTests' fixture: span [0,1000], cadence 2000, a 200 s hold at 600, T_rot 700.
        private const double SpanStart = 0.0, SpanEnd = 1000.0, Cadence = 2000.0;
        private const double W0 = 200.0, HoldAt = 600.0, Trot = 700.0;
        private const double DockAfterHold = 800.0, DockBeforeHold = 300.0;

        public RouteHeldCountdownTests()
        {
            ParsekLog.SuppressLogging = true;
            GhostPlaybackLogic.ResetForTesting();
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            GhostPlaybackLogic.ResetForTesting();
        }

        private static GhostPlaybackLogic.LoopUnit Unit(
            double w0, bool launchHold = false, GhostPlaybackLogic.ArrivalTurnSource source = null)
        {
            double cadence = launchHold ? 1500.0 : Cadence;
            double anchor = launchHold ? 300.0 : 0.0;
            return new GhostPlaybackLogic.LoopUnit(
                0, new[] { 0 }, SpanStart, SpanEnd, cadence, anchor, cadence, null, null, null, null,
                loiterCuts: null,
                arrivalHoldSeconds: w0,
                arrivalHoldAtUT: HoldAt,
                arrivalAlignPeriodSeconds: Trot,
                launchBodyRotationPeriodSeconds: launchHold ? 650.0 : double.NaN,
                launchHoldEngaged: launchHold,
                recordedSoiExitUT: launchHold ? 200.0 : double.NaN,
                arrivalTurnSource: source);
        }

        // The first UT after now (to 1 ms) whose dock cycle index reaches k, by a forward scan.
        private static double ScanInstant(GhostPlaybackLogic.LoopUnit unit, double dock, long k, double nowUT)
        {
            double step = 1.0;
            double ut = nowUT;
            while (RouteLoopClock.DockCycleIndexAt(unit, dock, ut + step) < k)
                ut += step;
            double lo = ut, hi = ut + step;
            while (hi - lo > 1e-4)
            {
                double mid = 0.5 * (lo + hi);
                if (RouteLoopClock.DockCycleIndexAt(unit, dock, mid) >= k) hi = mid; else lo = mid;
            }
            return hi;
        }

        private static IEnumerable<double> Nows(GhostPlaybackLogic.LoopUnit unit)
        {
            for (double now = unit.PhaseAnchorUT - 400.0; now < unit.PhaseAnchorUT + 8.0 * unit.CadenceSeconds;
                 now += unit.CadenceSeconds / 13.0)
                yield return now;
        }

        // catches: the countdown of a held unit taking the uniform formula, off by W_N in every
        // window whose dock comes after the hold (red on the uniform countdown).
        [Theory]
        [InlineData(false, DockAfterHold)]
        [InlineData(true, DockAfterHold)]
        [InlineData(false, DockBeforeHold)]
        [InlineData(true, DockBeforeHold)]
        public void HeldUnit_CountdownIsTheDrawnClocksDockInstant(bool launchHold, double dock)
        {
            var unit = Unit(W0, launchHold);
            Assert.True(RouteLoopClock.CarriesHoldArgs(unit));
            int checkedCount = 0;
            foreach (double now in Nows(unit))
            {
                Assert.True(RouteLoopClock.TryComputeSecondsToNextDockCrossing(unit, now, dock, -1, out double seconds));
                long k = Math.Max(RouteLoopClock.DockCycleIndexAt(unit, dock, now) + 1, 0);
                double expected = ScanInstant(unit, dock, k, now) - now;
                Assert.True(Math.Abs(expected - seconds) < 2e-3,
                    $"now={now} k={k} expected={expected} got={seconds}");
                Assert.True(seconds > 0.0);
                checkedCount++;
            }
            Assert.True(checkedCount > 50);
        }

        // catches: the fixture not exercising the error (a hold unit whose countdown already equals
        // the uniform one would make the cell above prove nothing).
        [Fact]
        public void HeldUnit_DockAfterTheHold_DiffersFromTheUniformInstant()
        {
            var unit = Unit(W0);
            double uniform = 0.0 + 1 * Cadence + (DockAfterHold - SpanStart);
            double now = Cadence + 100.0; // window 1, before its dock
            Assert.True(RouteLoopClock.TryComputeSecondsToNextDockCrossing(unit, now, DockAfterHold, -1, out double s));
            double wN = GhostPlaybackLogic.ComputePerLoopArrivalHoldSeconds(W0, 1, Cadence, Trot);
            Assert.True(wN > 1.0);
            Assert.Equal(uniform + wN - now, s, 2);
        }

        // catches: the held countdown counting to a window already delivered.
        [Fact]
        public void HeldUnit_NeverCountsToADeliveredWindow()
        {
            var unit = Unit(W0);
            double now = 100.0;
            Assert.True(RouteLoopClock.TryComputeSecondsToNextDockCrossing(unit, now, DockAfterHold, 2, out double s));
            double expected = ScanInstant(unit, DockAfterHold, 3, now) - now;
            Assert.True(Math.Abs(expected - s) < 2e-3, $"expected={expected} got={s}");
        }

        // catches: the countdown not moving with the arrival turn the drawn clock applies.
        [Fact]
        public void TurnedUnit_CountdownMovesWithTheTurnLikeTheShiftedHoldUnit()
        {
            const double psi = 90.0;
            double shift = psi / 360.0 * Trot;
            var turned = Unit(W0, source: new GhostPlaybackLogic.ArrivalTurnSource(
                "xfer", null, new Parsek.Reaim.ReaimMemberKey("xfer", true, 0xabcUL), _ => psi));
            var shifted = Unit(((W0 + shift) % Trot + Trot) % Trot);
            var plain = Unit(W0);
            bool moved = false;
            foreach (double now in Nows(turned))
            {
                Assert.Equal(
                    RouteLoopClock.TryComputeSecondsToNextDockCrossing(shifted, now, DockAfterHold, -1, out double b),
                    RouteLoopClock.TryComputeSecondsToNextDockCrossing(turned, now, DockAfterHold, -1, out double a));
                Assert.True(Math.Abs(a - b) < 2e-3, $"now={now} turned={a} shifted={b}");
                RouteLoopClock.TryComputeSecondsToNextDockCrossing(plain, now, DockAfterHold, -1, out double c);
                if (Math.Abs(a - c) > 1.0)
                    moved = true;
            }
            Assert.True(moved);
        }

        // catches: the held path leaking onto a flat unit (its countdown must stay the closed form, bit for bit).
        [Fact]
        public void FlatUnit_KeepsTheClosedFormBitForBit()
        {
            var flat = new GhostPlaybackLogic.LoopUnit(
                0, new[] { 0 }, SpanStart, SpanEnd, Cadence, 0.0, Cadence, null, null, null, null);
            Assert.False(RouteLoopClock.CarriesHoldArgs(flat));
            foreach (double now in Nows(flat))
            {
                Assert.True(RouteLoopClock.TryComputeSecondsToNextDockCrossing(flat, now, DockAfterHold, -1, out double s));
                double cycleZero = flat.PhaseAnchorUT + (DockAfterHold - SpanStart);
                long k = Math.Max((long)Math.Floor((now - cycleZero) / Cadence) + 1, 0);
                double next = cycleZero + k * Cadence;
                if (next <= now) next += Cadence;
                Assert.Equal(next - now, s);
            }
        }
    }
}
