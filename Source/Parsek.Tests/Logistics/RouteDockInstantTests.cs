using System;
using System.Collections.Generic;
using Parsek;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// Warp catch-up step 1 (docs/dev/done/plans/plan-route-warp-catch-up.md 4.1): a window's
    /// INSTANT, the clock inverted. Pins the precondition the bisection rests on (the dock
    /// cycle index never decreases in UT, per unit kind), the closed form equal to the
    /// bisection on flat units, the bisection's instant on the non-flat kinds, and every
    /// refusal. Pure math; Sequential only because the descent-trigger unit reads the re-aim
    /// resolver's static cache, which is reset around each test.
    /// </summary>
    [Collection("Sequential")]
    public class RouteDockInstantTests : IDisposable
    {
        private const double Tol = RouteLoopClock.DockInstantToleranceSeconds;

        public RouteDockInstantTests()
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

        // ==================================================================
        // Unit kinds
        // ==================================================================

        internal static GhostPlaybackLogic.LoopUnit FlatUnit(
            double spanStart = 1000.0, double spanEnd = 1300.0,
            double cadence = 500.0, double anchor = 1000.0)
        {
            return new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 },
                spanStartUT: spanStart, spanEndUT: spanEnd,
                cadenceSeconds: cadence, phaseAnchorUT: anchor);
        }

        // Zero-drift schedule launching at 1000 + k*300 (k >= 1), span [1000, 1300].
        internal static GhostPlaybackLogic.LoopUnit UniformScheduledUnit()
        {
            var schedule = new MissionRelaunchSchedule(
                ut0: 1000.0, anchorPeriod: 300.0,
                otherPeriods: null, otherTolerances: null,
                floorUT: 1000.0, lookaheadMultiples: 8);
            return new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 },
                spanStartUT: 1000.0, spanEndUT: 1300.0,
                cadenceSeconds: 300.0, phaseAnchorUT: schedule.FirstLaunchUT,
                overlapCadenceSeconds: 300.0, memberWindows: null,
                relaunchSchedule: schedule);
        }

        // Non-uniform 100/31 schedule (launches at 900, 1300, 1800, ...), span [0, 50].
        internal static GhostPlaybackLogic.LoopUnit NonUniformScheduledUnit()
        {
            var schedule = new MissionRelaunchSchedule(
                0.0, 100.0, new double[] { 31.0 }, new double[] { 2.0 }, floorUT: 0.0,
                lookaheadMultiples: 100);
            double cad = Math.Max(50.0, schedule.MinIntervalSeconds);
            return new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 }, spanStartUT: 0.0, spanEndUT: 50.0,
                cadenceSeconds: cad, phaseAnchorUT: schedule.FirstLaunchUT,
                overlapCadenceSeconds: cad, memberWindows: null, relaunchSchedule: schedule);
        }

        // Re-aim-shaped (it carries a plan, so its cuts are not the static kind of
        // RouteStaticCutClockTests): a 40 s loiter cut at [1050, 1090], span [1000, 1300], cadence 300.
        internal static GhostPlaybackLogic.LoopUnit LoiterCutUnit()
        {
            var cuts = new List<GhostPlaybackLogic.LoopCut>
            {
                new GhostPlaybackLogic.LoopCut { StartUT = 1050.0, LengthSeconds = 40.0 },
            };
            return new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 },
                spanStartUT: 1000.0, spanEndUT: 1300.0,
                cadenceSeconds: 300.0, phaseAnchorUT: 1000.0,
                overlapCadenceSeconds: 300.0, memberWindows: null,
                relaunchSchedule: null, reaimPlan: default(Parsek.Reaim.ReaimMissionPlan), reaimSchedule: null,
                loiterCuts: cuts);
        }

        private static GhostPlaybackLogic.LoopUnit HoldUnit(
            double spanStart, double spanEnd, double cadence, double anchor,
            double arrivalHoldSeconds = 0.0, double arrivalHoldAtUT = double.NaN,
            double arrivalAlignPeriodSeconds = double.NaN,
            double launchBodyRotationPeriodSeconds = double.NaN, bool launchHoldEngaged = false,
            double recordedSoiExitUT = double.NaN)
        {
            return new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 },
                spanStartUT: spanStart, spanEndUT: spanEnd,
                cadenceSeconds: cadence, phaseAnchorUT: anchor,
                overlapCadenceSeconds: cadence, memberWindows: null,
                relaunchSchedule: null, reaimPlan: null, reaimSchedule: null,
                loiterCuts: null,
                arrivalHoldSeconds: arrivalHoldSeconds, arrivalHoldAtUT: arrivalHoldAtUT,
                arrivalAlignPeriodSeconds: arrivalAlignPeriodSeconds, arrivalAmberReason: null,
                launchBodyRotationPeriodSeconds: launchBodyRotationPeriodSeconds,
                launchHoldEngaged: launchHoldEngaged, recordedSoiExitUT: recordedSoiExitUT);
        }

        // The ArrivalAlignHoldTests fixture: span [0, 1000], cadence 2000, 200 s hold at 600.
        internal static GhostPlaybackLogic.LoopUnit ArrivalHoldUnit()
        {
            return HoldUnit(0.0, 1000.0, 2000.0, 0.0, arrivalHoldSeconds: 200.0, arrivalHoldAtUT: 600.0);
        }

        // The same with a per-loop re-alignment period, so the hold differs from loop to loop.
        internal static GhostPlaybackLogic.LoopUnit RealignedArrivalHoldUnit()
        {
            return HoldUnit(0.0, 1000.0, 2000.0, 0.0, arrivalHoldSeconds: 200.0, arrivalHoldAtUT: 600.0,
                arrivalAlignPeriodSeconds: 700.0);
        }

        // The zero-slack launch-hold fixture: span [0, 1000], cadence == span, anchor 300.
        internal static GhostPlaybackLogic.LoopUnit LaunchHoldUnit()
        {
            return HoldUnit(0.0, 1000.0, 1000.0, 300.0,
                launchBodyRotationPeriodSeconds: 700.0, launchHoldEngaged: true, recordedSoiExitUT: 600.0);
        }

        // The RouteDescentDeliveryClockTests fixture: a descent-trigger unit.
        internal static GhostPlaybackLogic.LoopUnit DescentUnit()
        {
            var plan = new Parsek.Reaim.ReaimMissionPlan { Supported = true };
            var sched = new Parsek.Reaim.ReaimWindowPlanner.ReaimWindowSchedule { Valid = true };
            return new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 1, memberIndices: new[] { 0, 1 },
                spanStartUT: 0.0, spanEndUT: 2000.0, cadenceSeconds: 4000.0, phaseAnchorUT: 0.0,
                overlapCadenceSeconds: 4000.0, memberWindows: null, relaunchSchedule: null,
                reaimPlan: plan, reaimSchedule: sched,
                loiterCuts: null, arrivalHoldSeconds: 0.0, arrivalHoldAtUT: double.NaN,
                arrivalAlignPeriodSeconds: double.NaN, arrivalAmberReason: null,
                launchBodyRotationPeriodSeconds: double.NaN, launchHoldEngaged: false,
                recordedSoiExitUT: double.NaN,
                descentMemberIndices: new[] { 0 }, recordedDeorbitUT: 1200.0,
                descentEndUT: 1300.0, destinationBodyRotationPeriodSeconds: 300.0,
                loiterPeriodSeconds: 80.0, captureShiftSeconds: -1000.0,
                transferMemberIndex: 1);
        }

        // ==================================================================
        // 1. The precondition: the dock cycle index never decreases (per unit kind)
        // ==================================================================

        private static void AssertDockCycleIndexMonotonic(
            string kind, GhostPlaybackLogic.LoopUnit unit, double fromUT, double toUT, double stepUT)
        {
            double span = unit.SpanEndUT - unit.SpanStartUT;
            double[] docks =
            {
                unit.SpanStartUT, unit.SpanStartUT + 1.0, unit.SpanStartUT + span * 0.25,
                unit.SpanStartUT + span * 0.5, unit.SpanStartUT + span * 0.75,
                unit.SpanEndUT - 1.0, unit.SpanEndUT,
            };
            int samples = 0;
            int advances = 0;
            foreach (double dock in docks)
            {
                long prev = long.MinValue;
                double prevUT = double.NaN;
                for (double ut = fromUT; ut <= toUT; ut += stepUT)
                {
                    long idx = RouteLoopClock.DockCycleIndexAt(unit, dock, ut);
                    Assert.True(idx >= prev,
                        $"{kind}: dock cycle index fell from {prev} at ut={prevUT} to {idx} at ut={ut} (dock={dock})");
                    if (prev != long.MinValue && idx > prev)
                        advances++;
                    prev = idx;
                    prevUT = ut;
                    samples++;
                }
            }
            Assert.True(samples > 1000, kind + ": too few samples to mean anything");
            Assert.True(advances >= docks.Length * 2,
                kind + ": the sampled range must cross several docks, got " + advances + " advances");
        }

        // catches: a clock change that makes the dock cycle index step backwards on some unit
        // kind, which would make the bisection pick a wrong instant (plan 4.1 precondition).
        [Fact]
        public void DockCycleIndex_IsNonDecreasing_OnAFlatUnit_CadenceAboveSpan()
        {
            AssertDockCycleIndexMonotonic("flat cadence>span", FlatUnit(), 900.0, 4600.0, 1.7);
        }

        [Fact]
        public void DockCycleIndex_IsNonDecreasing_OnAFlatUnit_CadenceEqualToSpan()
        {
            AssertDockCycleIndexMonotonic("flat cadence==span", FlatUnit(cadence: 300.0), 900.0, 3400.0, 1.3);
        }

        [Fact]
        public void DockCycleIndex_IsNonDecreasing_OnAUniformScheduledUnit()
        {
            AssertDockCycleIndexMonotonic("scheduled uniform", UniformScheduledUnit(), 900.0, 3400.0, 1.3);
        }

        [Fact]
        public void DockCycleIndex_IsNonDecreasing_OnANonUniformScheduledUnit()
        {
            AssertDockCycleIndexMonotonic("scheduled non-uniform", NonUniformScheduledUnit(), 0.0, 6000.0, 1.9);
        }

        [Fact]
        public void DockCycleIndex_IsNonDecreasing_OnALoiterCutUnit()
        {
            AssertDockCycleIndexMonotonic("loiter cut", LoiterCutUnit(), 900.0, 3400.0, 1.3);
        }

        [Fact]
        public void DockCycleIndex_IsNonDecreasing_OnAnArrivalHoldUnit()
        {
            AssertDockCycleIndexMonotonic("arrival hold", ArrivalHoldUnit(), -100.0, 12100.0, 3.1);
            AssertDockCycleIndexMonotonic("arrival hold realigned", RealignedArrivalHoldUnit(), -100.0, 12100.0, 3.1);
        }

        [Fact]
        public void DockCycleIndex_IsNonDecreasing_OnALaunchHoldUnit()
        {
            AssertDockCycleIndexMonotonic("launch hold", LaunchHoldUnit(), -500.0, 7300.0, 1.9);
        }

        [Fact]
        public void DockCycleIndex_IsNonDecreasing_OnADescentTriggerUnit()
        {
            AssertDockCycleIndexMonotonic("descent trigger", DescentUnit(), -100.0, 20100.0, 3.7);
        }

        // ==================================================================
        // 2. Closed form equals bisection on flat units
        // ==================================================================

        // catches: the closed form drifting from the clock the ghost is drawn on (a cadence
        // clamp, an anchor or a phase offset computed differently), on every flat shape.
        [Fact]
        public void ClosedForm_EqualsBisection_OnFlatUnits()
        {
            var units = new[]
            {
                FlatUnit(),
                FlatUnit(cadence: 300.0),
                FlatUnit(spanStart: 100.0, spanEnd: 400.0, cadence: 777.0, anchor: 1234.5),
                FlatUnit(spanStart: 0.0, spanEnd: 50.0, cadence: 50.0, anchor: 86400.25),
            };
            int compared = 0;
            foreach (GhostPlaybackLogic.LoopUnit unit in units)
            {
                Assert.True(RouteLoopClock.IsClosedFormDockInstantUnit(unit));
                double span = unit.SpanEndUT - unit.SpanStartUT;
                foreach (double frac in new[] { 0.0, 0.1, 0.37, 0.5, 0.9 })
                {
                    double dock = unit.SpanStartUT + span * frac;
                    for (long cycle = 0; cycle <= 6; cycle++)
                    {
                        double closed = RouteLoopClock.ComputeClosedFormDockInstant(unit, dock, cycle);
                        Assert.True(RouteLoopClock.TryBisectDockInstant(
                            unit, dock, cycle, unit.PhaseAnchorUT - 1.0, closed + unit.CadenceSeconds * 0.5,
                            out double bisected, out DockInstantRefusal refusal),
                            $"bisection refused {refusal} (dock={dock} cycle={cycle})");
                        Assert.True(Math.Abs(bisected - closed) <= Tol + 1e-6,
                            $"closed={closed} bisected={bisected} dock={dock} cycle={cycle}");

                        Assert.True(RouteLoopClock.TryGetDockInstant(
                            unit, dock, cycle, double.NegativeInfinity, closed + 1.0,
                            out double viaApi, out DockInstantMethod method, out _));
                        Assert.Equal(DockInstantMethod.ClosedForm, method);
                        Assert.Equal(closed, viaApi);
                        compared++;
                    }
                }
            }
            Assert.Equal(4 * 5 * 7, compared);
        }

        // catches: a closed form used on a unit whose phase is not the identity (it would put
        // the instant where the uniform formula says, not where the ghost docks).
        [Fact]
        public void IsClosedFormDockInstantUnit_RefusesEveryNonFlatKind()
        {
            Assert.True(RouteLoopClock.IsClosedFormDockInstantUnit(FlatUnit()));
            Assert.False(RouteLoopClock.IsClosedFormDockInstantUnit(UniformScheduledUnit()));
            Assert.False(RouteLoopClock.IsClosedFormDockInstantUnit(LoiterCutUnit()));
            Assert.False(RouteLoopClock.IsClosedFormDockInstantUnit(ArrivalHoldUnit()));
            Assert.False(RouteLoopClock.IsClosedFormDockInstantUnit(LaunchHoldUnit()));
            Assert.False(RouteLoopClock.IsClosedFormDockInstantUnit(DescentUnit()));
        }

        // ==================================================================
        // 3. Bisection on the non-flat kinds
        // ==================================================================

        private static double BisectedInstant(
            GhostPlaybackLogic.LoopUnit unit, double dock, long cycle, double lo, double hi)
        {
            Assert.True(RouteLoopClock.TryGetDockInstant(
                unit, dock, cycle, lo, hi, out double ut, out DockInstantMethod method,
                out DockInstantRefusal refusal), "refused: " + refusal);
            Assert.Equal(DockInstantMethod.Bisection, method);
            // The instant is where the crossing detector first fires: reached at ut, not
            // reached just before it.
            Assert.True(RouteLoopClock.DockCycleIndexAt(unit, dock, ut) >= cycle);
            Assert.True(RouteLoopClock.DockCycleIndexAt(unit, dock, ut - 2.0 * Tol) < cycle);
            return ut;
        }

        // catches: the bisection reading another clock than the drawn one on a loiter cut
        // (the cut skips 40 s of the recorded span, so dock 1150 is reached 40 s early).
        [Fact]
        public void Bisection_LoiterCutUnit_DockReachedWhenTheCompressedClockGetsThere()
        {
            var unit = LoiterCutUnit();
            Assert.Equal(1110.0, BisectedInstant(unit, 1150.0, 0, 900.0, 1500.0), 2);
            Assert.Equal(1410.0, BisectedInstant(unit, 1150.0, 1, 1200.0, 1500.0), 2);
            // A dock before the cut is unaffected.
            Assert.Equal(1030.0, BisectedInstant(unit, 1030.0, 0, 900.0, 1200.0), 2);
        }

        // catches: the hold arguments missing from the clock the bisection reads: a dock
        // after a 200 s arrival hold at 600 is reached 200 s late.
        [Fact]
        public void Bisection_ArrivalHoldUnit_DockAfterTheHoldIsReachedLate()
        {
            var unit = ArrivalHoldUnit();
            Assert.Equal(900.0, BisectedInstant(unit, 700.0, 0, -10.0, 1900.0), 2);
            Assert.Equal(500.0, BisectedInstant(unit, 500.0, 0, -10.0, 1900.0), 2);
        }

        // catches: the last dock of a run (the span end itself) counted a whole launch late when the wait at the target
        // or a cut of a re-aimed flight puts the parked end one rounding short of it.
        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public void DockAtTheSpanEnd_CountsInTheWait_WhateverTheRounding(bool holds, bool cut)
        {
            var random = new Random(3834);
            for (int i = 0; i < 2000; i++)
            {
                double start = 1e5 * (1.0 + random.NextDouble()), span = 1e7 * (0.2 + random.NextDouble()), end = start + span;
                double anchor = 1e8 * random.NextDouble() + end, hold = holds ? 1e4 * random.NextDouble() : 0.0;
                var unit = new GhostPlaybackLogic.LoopUnit(
                    ownerIndex: 0, memberIndices: new[] { 0 }, spanStartUT: start, spanEndUT: end,
                    cadenceSeconds: 2.0 * span, phaseAnchorUT: anchor, overlapCadenceSeconds: 2.0 * span, memberWindows: null,
                    relaunchSchedule: null, reaimPlan: default(Parsek.Reaim.ReaimMissionPlan), reaimSchedule: null,
                    loiterCuts: !cut ? null : new List<GhostPlaybackLogic.LoopCut>
                        { new GhostPlaybackLogic.LoopCut { StartUT = start + 0.3 * span, LengthSeconds = 0.1 * span * random.NextDouble() } },
                    arrivalHoldSeconds: hold, arrivalHoldAtUT: holds ? start + 0.8 * span : double.NaN);
                Assert.Equal(0L, RouteLoopClock.DockCycleIndexAt(unit, end, anchor + 1.2 * span));
                Assert.Equal(-1L, RouteLoopClock.DockCycleIndexAt(unit, end, anchor + 0.8 * span));
            }
        }

        // catches: the bisection using anchor + k * cadence on a non-uniform schedule
        // (launches at 900, 1300 and 1800: the docks 25 s after each).
        [Fact]
        public void Bisection_NonUniformScheduledUnit_FollowsTheScheduledLaunches()
        {
            var unit = NonUniformScheduledUnit();
            long c0 = RouteLoopClock.DockCycleIndexAt(unit, 25.0, 930.0);
            Assert.True(c0 >= 0);
            Assert.Equal(925.0, BisectedInstant(unit, 25.0, c0, 0.0, 2000.0), 2);
            Assert.Equal(1325.0, BisectedInstant(unit, 25.0, c0 + 1, 0.0, 2000.0), 2);
            Assert.Equal(1825.0, BisectedInstant(unit, 25.0, c0 + 2, 0.0, 2000.0), 2);
        }

        // catches: a launch-hold unit whose instants are not in the order of their cycles.
        [Fact]
        public void Bisection_LaunchHoldUnit_InstantsRiseWithTheCycle()
        {
            var unit = LaunchHoldUnit();
            double prev = double.NegativeInfinity;
            for (long cycle = 0; cycle <= 5; cycle++)
            {
                double ut = BisectedInstant(unit, 500.0, cycle, -1000.0, 8000.0);
                Assert.True(ut > prev, $"cycle {cycle} instant {ut} not after {prev}");
                prev = ut;
            }
        }

        // ==================================================================
        // 4. Refusals
        // ==================================================================

        private static DockInstantRefusal Refusal(
            GhostPlaybackLogic.LoopUnit unit, double dock, long cycle, double lo, double hi)
        {
            Assert.False(RouteLoopClock.TryGetDockInstant(
                unit, dock, cycle, lo, hi, out double ut, out DockInstantMethod method,
                out DockInstantRefusal refusal));
            Assert.True(double.IsNaN(ut));
            Assert.Equal(DockInstantMethod.None, method);
            return refusal;
        }

        // catches: an instant handed out for a window that never fires or for a bracket that
        // cannot hold it.
        [Fact]
        public void Refusals_NameTheirReason()
        {
            var flat = FlatUnit();
            Assert.Equal(DockInstantRefusal.DockOutOfSpan, Refusal(flat, 999.0, 0, 0.0, 5000.0));
            Assert.Equal(DockInstantRefusal.DockOutOfSpan, Refusal(flat, 1300.5, 0, 0.0, 5000.0));
            Assert.Equal(DockInstantRefusal.NegativeCycle, Refusal(flat, 1150.0, -1, 0.0, 5000.0));
            Assert.Equal(DockInstantRefusal.DegenerateSpan,
                Refusal(FlatUnit(spanStart: 1000.0, spanEnd: 1000.0), 1000.0, 0, 0.0, 5000.0));
            Assert.Equal(DockInstantRefusal.BadBracket, Refusal(flat, 1150.0, 0, 5000.0, 5000.0));
            Assert.Equal(DockInstantRefusal.BadBracket, Refusal(flat, 1150.0, 0, double.NaN, 5000.0));
            Assert.Equal(DockInstantRefusal.BadBracket, Refusal(flat, 1150.0, 0, 0.0, double.PositiveInfinity));

            // Closed form: instant 1150 (cycle 0), 1650 (cycle 1).
            Assert.Equal(DockInstantRefusal.NotReachedByHigh, Refusal(flat, 1150.0, 1, 0.0, 1649.0));
            Assert.Equal(DockInstantRefusal.ReachedAtOrBeforeLow, Refusal(flat, 1150.0, 0, 1150.0, 5000.0));

            // Bisection: the same two bracket refusals, and an infinite low end.
            var cut = LoiterCutUnit();
            Assert.Equal(DockInstantRefusal.NotReachedByHigh, Refusal(cut, 1150.0, 0, 900.0, 1100.0));
            Assert.Equal(DockInstantRefusal.ReachedAtOrBeforeLow, Refusal(cut, 1150.0, 0, 1200.0, 1300.0));
            Assert.Equal(DockInstantRefusal.BadBracket,
                Refusal(cut, 1150.0, 0, double.NegativeInfinity, 1300.0));
        }

        // catches: the descent-trigger refusal left in place after its arrival re-stitch offset
        // became exact cold (todo REAIM-S4-DELIVERY-OFFSET-COLD-CACHE): the unit bisects to the
        // instant the rendered ghost docks (live 350 in this fixture, RouteDescentDeliveryClockTests).
        [Fact]
        public void DescentTriggerUnit_Bisects_ToTheRenderedDockInstant()
        {
            var unit = DescentUnit();
            Assert.True(unit.HasDescentTrigger);
            Assert.True(RouteLoopClock.TryGetDockInstant(
                unit, 1250.0, 0, 0.0, 1000.0, out double ut, out DockInstantMethod method,
                out DockInstantRefusal refusal));
            Assert.Equal(DockInstantMethod.Bisection, method);
            Assert.Equal(DockInstantRefusal.None, refusal);
            Assert.InRange(ut, 350.0 - Tol - 1e-6, 350.0 + Tol + 1e-6);
            Assert.True(RouteLoopClock.DockCycleIndexAt(unit, 1250.0, ut) >= 0);
        }

        // ==================================================================
        // 5. DockCycleIndexAt
        // ==================================================================

        // catches: the pre-anchor reading taken as cycle 0 (it would owe a window before the
        // route's first launch).
        [Fact]
        public void DockCycleIndexAt_IsMinusOneBeforeTheFirstLaunch_AndFollowsTheDocks()
        {
            var unit = FlatUnit();
            Assert.Equal(-1L, RouteLoopClock.DockCycleIndexAt(unit, 1150.0, 999.0));
            Assert.Equal(-1L, RouteLoopClock.DockCycleIndexAt(unit, 1150.0, 1149.0));
            Assert.Equal(0L, RouteLoopClock.DockCycleIndexAt(unit, 1150.0, 1150.0));
            Assert.Equal(0L, RouteLoopClock.DockCycleIndexAt(unit, 1150.0, 1649.0));
            Assert.Equal(1L, RouteLoopClock.DockCycleIndexAt(unit, 1150.0, 1650.0));
        }
    }
}
