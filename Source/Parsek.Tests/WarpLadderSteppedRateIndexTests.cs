using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The stepped slowdown shared by the Mission Rewatch jump and end approach
    /// (<see cref="WarpLadder.SteppedRateIndex"/>; owner 2026-12-03, docs/dev/design-mission-rewatch.md
    /// 11.21 and 13): the highest rung that still leaves the game time of the whole descent below
    /// it (stock's 1 s linear ease into each lower rung, plus a hold on every rung above the floor)
    /// after one more Update at it. Pure, no shared state.
    /// </summary>
    public class WarpLadderSteppedRateIndexTests
    {
        private static readonly float[] Rails = { 1f, 5f, 10f, 50f, 100f, 1000f, 10000f, 100000f };
        private static readonly float[] Btw = { 1f, 10f, 100f, 1000f, 10000f, 100000f };
        private static readonly float[] Physics = { 1f, 2f, 3f, 4f };
        private const double Hold = 1.0;
        private const double Ramp = 1.0;
        private const double Tick = 0.02;

        private static int Stepped(double remaining, IList<float> rates, int ceiling, int floor = 0,
            double hold = Hold, double ramp = Ramp, double tick = Tick)
        {
            return WarpLadder.SteppedRateIndex(remaining, rates, ceiling, floor, hold, ramp, tick);
        }

        private static float[] Ladder(string name)
        {
            switch (name)
            {
                case "rails": return Rails;
                case "btw": return Btw;
                default: return Physics;
            }
        }

        // catches: a descent budget that drops a rung's ease or hold (the warp would reach 1x
        // late, past the target or into the settle), or one that over-counts (stepping down early).
        [Theory]
        // Stock rails: the descent below rung k is the ease into each lower rung
        // ((r[j+1] + r[j]) / 2 game s) plus a 1 s hold on each one above 1x: 5x 3, 10x 15.5,
        // 50x 55.5, 100x 180.5, 1000x 830.5, 10000x 7330.5, 100000x 72330.5; plus one Update.
        [InlineData(3.09, 0)]
        [InlineData(3.11, 1)]
        [InlineData(15.69, 1)]
        [InlineData(15.71, 2)]
        [InlineData(56.49, 2)]
        [InlineData(56.51, 3)]
        [InlineData(182.49, 3)]
        [InlineData(182.51, 4)]
        [InlineData(850.49, 4)]
        [InlineData(850.51, 5)]
        [InlineData(7530.4, 5)]
        [InlineData(7530.6, 6)]
        [InlineData(74330.0, 6)]
        [InlineData(74331.0, 7)]
        [InlineData(1e9, 7)]
        public void StockRailsLadder(double remaining, int expected)
        {
            Assert.Equal(expected, Stepped(remaining, Rails, 7));
        }

        // catches: a budget tied to stock's 5x bottom rung (BetterTimeWarp's x10 ladder, 10x bottom).
        [Theory]
        // 10x 5.5, 100x 70.5, 1000x 720.5, 10000x 7220.5, 100000x 72220.5; plus one Update.
        [InlineData(5.69, 0)]
        [InlineData(5.71, 1)]
        [InlineData(72.49, 1)]
        [InlineData(72.51, 2)]
        [InlineData(740.4, 2)]
        [InlineData(740.6, 3)]
        [InlineData(7420.4, 3)]
        [InlineData(7420.6, 4)]
        [InlineData(74220.0, 4)]
        [InlineData(74221.0, 5)]
        public void BetterTimeWarpLadder(double remaining, int expected)
        {
            Assert.Equal(expected, Stepped(remaining, Btw, 5));
        }

        // catches: the physics ladder (1, 2, 3, 4) read with rails assumptions.
        [Theory]
        // 2x 1.5, 3x 6.0, 4x 12.5; plus one Update (0.04, 0.06, 0.08).
        [InlineData(1.53, 0)]
        [InlineData(1.55, 1)]
        [InlineData(6.05, 1)]
        [InlineData(6.07, 2)]
        [InlineData(12.57, 2)]
        [InlineData(12.59, 3)]
        [InlineData(1000.0, 3)]
        public void PhysicsLadder(double remaining, int expected)
        {
            Assert.Equal(expected, Stepped(remaining, Physics, 3));
        }

        // catches: a ceiling that indexes past the ladder or is raised, and a floor that is not the
        // descent's end (the jump's seam cap steps down to 100x, not 1x, by the seam).
        [Fact]
        public void FloorAndCeiling()
        {
            // The ceiling clamps into the ladder and is never exceeded.
            Assert.Equal(7, Stepped(1e9, Rails, 99));
            Assert.Equal(3, Stepped(1e9, Rails, 3));
            Assert.Equal(0, Stepped(1e9, Rails, 0));
            Assert.Equal(0, Stepped(1e9, Rails, -1));
            // A floor at 100x: the descent ends there, no hold on it, so 1000x needs only its
            // 550 s ease to 100x plus one Update; 10000x 550 + 1000 + 5500 = 7050 plus 200.
            Assert.Equal(4, Stepped(569.0, Rails, 7, 4));
            Assert.Equal(5, Stepped(571.0, Rails, 7, 4));
            Assert.Equal(5, Stepped(7249.0, Rails, 7, 4));
            Assert.Equal(6, Stepped(7251.0, Rails, 7, 4));
            Assert.Equal(6, Stepped(74049.0, Rails, 7, 4));
            Assert.Equal(7, Stepped(74051.0, Rails, 7, 4));
            // A ceiling at or below the floor is the answer (never raised to the floor).
            Assert.Equal(3, Stepped(1e9, Rails, 3, 4));
            Assert.Equal(3, Stepped(0.0, Rails, 3, 4));
            Assert.Equal(4, Stepped(1e9, Rails, 4, 4));
            // A negative floor reads as 1x.
            Assert.Equal(Stepped(56.51, Rails, 7), Stepped(56.51, Rails, 7, -3));
            Assert.Equal(0, Stepped(3.0, Rails, 7, -3));
        }

        // catches: a NaN, zero or negative remaining read as time to spend (the warp kept high).
        [Fact]
        public void NoTimeLeft_IsTheFloor()
        {
            Assert.Equal(0, Stepped(double.NaN, Rails, 7));
            Assert.Equal(0, Stepped(0.0, Rails, 7));
            Assert.Equal(0, Stepped(-5.0, Rails, 7));
            Assert.Equal(4, Stepped(double.NaN, Rails, 7, 4));
            Assert.Equal(4, Stepped(0.0, Rails, 7, 4));
            Assert.Equal(2, Stepped(-100.0, Rails, 7, 2));
        }

        // catches: a missing ladder indexed, or a rung at 0 read as a rate.
        [Fact]
        public void MissingLadderAndZeroRungs()
        {
            Assert.Equal(0, Stepped(1e9, null, 7));
            Assert.Equal(0, Stepped(1e9, new float[0], 7));
            Assert.Equal(0, Stepped(1e9, new[] { 1f }, 7));
            // A rung at 0 is skipped: never answered, and the ease into the rung below it is
            // planned from the next real rung (10x eases into 5x).
            var holed = new[] { 1f, 5f, 0f, 10f };
            Assert.Equal(3, Stepped(1e9, holed, 3));
            Assert.Equal(1, Stepped(15.69, holed, 3));
            Assert.Equal(3, Stepped(15.71, holed, 3));
            Assert.Equal(1, Stepped(4.0, holed, 2));
        }

        // catches: the ease's budget leaking into the plain hold: with no ramp each rung above the
        // floor costs exactly its hold (an instant step), the margin is one Update at the rung.
        [Fact]
        public void ZeroRamp_IsAPlainHold()
        {
            // Stock rails, 1 s hold, instant steps: 5x 0, 10x 5, 50x 15, 100x 65, 1000x 165,
            // 10000x 1165, 100000x 11165; plus one Update.
            Assert.Equal(0, Stepped(0.09, Rails, 7, ramp: 0.0));
            Assert.Equal(1, Stepped(0.11, Rails, 7, ramp: 0.0));
            Assert.Equal(1, Stepped(5.19, Rails, 7, ramp: 0.0));
            Assert.Equal(2, Stepped(5.21, Rails, 7, ramp: 0.0));
            Assert.Equal(4, Stepped(184.9, Rails, 7, ramp: 0.0));
            Assert.Equal(5, Stepped(185.1, Rails, 7, ramp: 0.0));
            Assert.Equal(6, Stepped(13164.0, Rails, 7, ramp: 0.0));
            Assert.Equal(7, Stepped(13166.0, Rails, 7, ramp: 0.0));
            // A NaN, negative or infinite ramp reads as none; the same for the hold.
            foreach (double bad in new[] { double.NaN, -1.0, double.PositiveInfinity })
            {
                Assert.Equal(Stepped(185.1, Rails, 7, ramp: 0.0), Stepped(185.1, Rails, 7, ramp: bad));
                Assert.Equal(Stepped(185.1, Rails, 7, hold: 0.0), Stepped(185.1, Rails, 7, hold: bad));
            }
            // Against a reference over a sweep: rung k while remaining - r[k] * tick >= the holds
            // of the rungs between the floor and k.
            foreach (float[] rates in new[] { Rails, Btw, Physics })
                for (int floor = 0; floor < rates.Length - 1; floor++)
                    for (double remaining = 0.05; remaining < 2e5; remaining *= 1.07)
                        Assert.Equal(PlainHoldReference(remaining, rates, rates.Length - 1, floor, 2.5, Tick),
                            Stepped(remaining, rates, rates.Length - 1, floor, hold: 2.5, ramp: 0.0));
        }

        private static int PlainHoldReference(double remaining, float[] rates, int ceiling, int floor, double hold, double tick)
        {
            int best = floor;
            for (int k = floor + 1; k <= ceiling; k++)
            {
                double holds = 0.0;
                for (int j = floor + 1; j < k; j++)
                    holds += rates[j] * hold;
                if (remaining - rates[k] * tick < holds)
                    break;
                best = k;
            }
            return best;
        }

        // catches: a zero tick read as no margin (stock's 0.02 s physics tick is assumed).
        [Fact]
        public void ZeroTick_IsStocksPhysicsTick()
        {
            Assert.Equal(Stepped(850.51, Rails, 7), Stepped(850.51, Rails, 7, tick: 0.0));
            Assert.Equal(Stepped(850.49, Rails, 7), Stepped(850.49, Rails, 7, tick: double.NaN));
            Assert.Equal(4, Stepped(850.51, Rails, 7, tick: 0.04));
        }

        // catches: a descent that skips a rung, revisits one, lands at the floor early (a long
        // wait at 1x) or late (past the target), or holds a rung much longer or shorter than the
        // ease plus the hold. The walk models stock's eased change: the rate lerps linearly from
        // the live rate to the new rung over the ramp, the clock advancing at the live rate.
        [Theory]
        [InlineData("rails", 7, 2e6)]
        [InlineData("rails", 5, 5000.0)]
        [InlineData("btw", 5, 2e6)]
        [InlineData("physics", 3, 200.0)]
        public void SimulatedDescent_VisitsEveryRungOnceInOrder_ReachingTheFloorAtAboutZero(string ladderName,
            int top, double start)
        {
            float[] rates = Ladder(ladderName);
            const double dt = 0.02;
            double remaining = start;
            int index = top;
            double easeFrom = rates[top];
            double easeStart = double.NegativeInfinity;
            double real = 0.0;
            var steps = new List<int>();
            var stepReals = new List<double>();
            double floorReachedAt = double.NaN;
            for (int f = 0; f < 10000000 && remaining > -1.0; f++)
            {
                double live = LiveRate(rates, index, easeFrom, easeStart, real);
                int next = Stepped(remaining, rates, index);
                if (next != index)
                {
                    Assert.True(next < index, "raised from " + index + " to " + next);
                    steps.Add(next);
                    stepReals.Add(real);
                    easeFrom = live;
                    easeStart = real;
                    index = next;
                    live = LiveRate(rates, index, easeFrom, easeStart, real);
                }
                if (index == 0 && double.IsNaN(floorReachedAt) && live <= rates[0] + 1e-9)
                {
                    floorReachedAt = remaining;
                    break;
                }
                remaining -= live * dt;
                real += dt;
            }
            var expected = new List<int>();
            for (int k = top - 1; k >= 0; k--)
                expected.Add(k);
            Assert.Equal(expected, steps);
            // The floor's rate is reached at about zero game seconds left (within one Update at
            // the bottom rung and the lerp's frame error).
            Assert.InRange(floorReachedAt, -rates[1] * Tick, rates[1] * Tick + 0.05);
            // Every rung the descent passes through: the 1 s ease into it, then the 1 s hold.
            for (int k = 1; k < stepReals.Count; k++)
                Assert.InRange(stepReals[k] - stepReals[k - 1], Ramp + Hold - 0.2, Ramp + Hold + 0.1);
        }

        private static double LiveRate(float[] rates, int index, double easeFrom, double easeStart, double real)
        {
            double t = (real - easeStart) / Ramp;
            if (t >= 0.0 && t < 1.0)
                return easeFrom + (rates[index] - easeFrom) * t;
            return rates[index];
        }

        // catches: an eased step down that stock would start from its previous target rate (a
        // multi-rung drop, a rate still easing), or a planned one-rung step set instantly.
        [Theory]
        [InlineData(5, 4, 1000.0, true)]
        [InlineData(5, 4, 995.0, true)]
        [InlineData(5, 4, 700.0, false)]
        [InlineData(5, 3, 1000.0, false)]
        [InlineData(5, 5, 1000.0, false)]
        [InlineData(5, 6, 1000.0, false)]
        [InlineData(0, -1, 1.0, false)]
        [InlineData(8, 7, 1.0, false)]
        [InlineData(1, 0, double.NaN, false)]
        public void CanEaseStepDown_OnlyOneRungFromASettledRate(int current, int target, double live, bool expected)
        {
            float[] rails = { 1f, 5f, 10f, 50f, 100f, 1000f, 10000f, 100000f };
            Assert.Equal(expected, WarpLadder.CanEaseStepDown(current, target, live, rails));
        }

        // catches: an instant step down that raises the clock first (V's Steam log 2026-12-03:
        // live 23x easing toward 1000x, capped to 100x instantly = a jump up to 100x).
        [Theory]
        [InlineData(2, 23.1, 1)]
        [InlineData(2, 100.0, 2)]
        [InlineData(2, 99.5, 2)]
        [InlineData(2, 5.0, 0)]
        [InlineData(4, 70000.0, 4)]
        [InlineData(0, 0.5, 0)]
        [InlineData(2, double.NaN, 2)]
        public void InstantStepDownIndex_NeverAboveTheLiveRate(int target, double live, int expected)
        {
            float[] btw = { 1f, 10f, 100f, 1000f, 10000f, 100000f };
            Assert.Equal(expected, WarpLadder.InstantStepDownIndex(target, live, btw));
        }

        [Fact]
        public void CanEaseStepDown_NoLadder_False()
        {
            Assert.False(WarpLadder.CanEaseStepDown(1, 0, 5.0, null));
            Assert.False(WarpLadder.CanEaseStepDown(1, 0, 0.0, new float[] { 1f, 0f }));
        }
    }
}
