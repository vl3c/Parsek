using System;
using System.Collections.Generic;
using System.Linq;
using Parsek;
using Parsek.Logistics;
using Parsek.MapRender;
using Xunit;
using LoopCut = Parsek.GhostPlaybackLogic.LoopCut;
using LoopUnit = Parsek.GhostPlaybackLogic.LoopUnit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// A flat loop unit that leaves out the same time in every launch
    /// (<see cref="GhostPlaybackLogic.CarriesStaticCuts"/>, plan-route-instant-docks.md 9.2): when
    /// its docks happen, that its runs fold, and that nothing draws a second copy of it. The
    /// numbers are the ground relay fixture's (<c>rover-relay-c-recorded</c>): run 111.44 to
    /// 274.18, docks at 155.82 and 274.18, 160.82 to 207.54 left out, so 116.02 s instead of
    /// 162.74 s.
    /// </summary>
    [Collection("Sequential")]
    public class RouteStaticCutClockTests : IDisposable
    {
        private const double Start = 111.44;
        private const double End = 274.18;
        private const double FirstDock = 155.82;
        private const double CutStart = 160.82;
        private const double CutEnd = 207.54;

        // 116.02 s: the span less the cut as the builder and the clock subtract them. A literal
        // 116.02 is a rounding shorter, which reads as a run repeating before it ends.
        private const double Played = End - Start - (CutEnd - CutStart);

        private const double Anchor = 5000.0;

        public RouteStaticCutClockTests()
        {
            ParsekLog.SuppressLogging = true;
            GhostPlaybackLogic.ResetForTesting();
            RouteEventLog.ResetForTesting();
        }

        public void Dispose()
        {
            RouteEventLog.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static LoopCut Cut(double from, double to)
        {
            return new LoopCut { StartUT = from, LengthSeconds = to - from };
        }

        private static LoopUnit Unit(double cadence, double start = Start, double end = End, double anchor = Anchor,
            Parsek.Reaim.ReaimMissionPlan? plan = null, MissionRelaunchSchedule schedule = null, params LoopCut[] cuts)
        {
            return new LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 },
                spanStartUT: start, spanEndUT: end, cadenceSeconds: cadence, phaseAnchorUT: anchor,
                overlapCadenceSeconds: cadence, memberWindows: null, relaunchSchedule: schedule,
                reaimPlan: plan, reaimSchedule: null, loiterCuts: cuts);
        }

        private static LoopUnit Relay(double cadence = Played)
        {
            return Unit(cadence, cuts: Cut(CutStart, CutEnd));
        }

        private static GhostPlaybackLogic.LoopUnitSet Set(LoopUnit unit)
        {
            return new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, LoopUnit> { { 0, unit } }, new Dictionary<int, int> { { 0, 0 } });
        }

        // A route's "every N" changes while its flight to another planet leaves whole turns round the Sun out: 4 runs
        // docked since the last delivery are owed, not the 2 that a flight with its turns would have made.
        // catches: the dock read at its recorded distance from the launch.
        [Fact]
        public void AChangedInterval_OwesTheRunsThatDocked_WithTurnsRoundTheSunLeftOut()
        {
            LoopUnit unit = Unit(100.0, 0.0, 400.0, 1000.0, plan: default(Parsek.Reaim.ReaimMissionPlan), cuts: Cut(50.0, 250.0));
            // The older clock: every 100 s from 1000, each dock 300 - 200 s after its launch, seen at 1550.
            Assert.Equal(9 - 4, RouteLoopClock.OldestCursorAfterClockChange(0, 100.0, 1000.0, unit, 300.0, 9, 1550.0));
        }

        // ------------------------------------------------------------------
        // Which units
        // ------------------------------------------------------------------

        // catches: a re-aimed or scheduled unit's cuts read as static ones (their clocks count
        // them another way), a re-aimed run counted as long as the recorded one, or the played run of any
        // other unit moving from its recorded span.
        [Fact]
        public void OnlyAFlatUnitsOwnCutsShortenThePlayedRun()
        {
            Assert.True(GhostPlaybackLogic.CarriesStaticCuts(Relay()));
            Assert.Equal(Played, GhostPlaybackLogic.PlayedSpanSeconds(Relay()), 9);

            LoopUnit reaimed = Unit(300.0, plan: default(Parsek.Reaim.ReaimMissionPlan), cuts: Cut(CutStart, CutEnd));
            LoopUnit scheduled = Unit(300.0,
                schedule: new MissionRelaunchSchedule(1000.0, 300.0, null, null, 1000.0, 8), cuts: Cut(CutStart, CutEnd));
            LoopUnit plain = Unit(300.0);
            foreach (LoopUnit unit in new[] { reaimed, scheduled, plain })
            {
                Assert.False(GhostPlaybackLogic.CarriesStaticCuts(unit));
                Assert.Equal(unit.ReaimPlan.HasValue ? Played : End - Start, GhostPlaybackLogic.PlayedSpanSeconds(unit), 9);
            }
            // Cuts that leave nothing are ignored, as the span clock ignores them.
            LoopUnit nothingLeft = Unit(300.0, cuts: Cut(Start, End));
            Assert.Equal(End - Start, GhostPlaybackLogic.PlayedSpanSeconds(nothingLeft));
            Assert.Equal(Anchor + (FirstDock - Start),
                RouteLoopClock.ComputeClosedFormDockInstant(Unit(300.0, cuts: Cut(Start - 5.0, End + 5.0)), FirstDock, 0));
        }

        // ------------------------------------------------------------------
        // Dock times
        // ------------------------------------------------------------------

        // catches: the second dock still timed with the docked wait in it (162.74 s after the
        // launch), or the first one moved.
        [Theory]
        [InlineData(0L, Played)]
        [InlineData(7L, Played)]
        [InlineData(2L, 3 * Played)]
        public void RelayDocks_44AndThen116SecondsAfterALaunch(long cycle, double cadence)
        {
            LoopUnit unit = Relay(cadence);
            double launch = Anchor + cycle * cadence;
            Assert.Equal(launch + 44.38, RouteLoopClock.ComputeClosedFormDockInstant(unit, FirstDock, cycle), 6);
            Assert.Equal(launch + 116.02, RouteLoopClock.ComputeClosedFormDockInstant(unit, End, cycle), 6);
        }

        // catches: the exact form drifting from the clock the ghost is drawn on: one cut and two,
        // docks before, between and after them, at the span end, with and without a wait between
        // launches.
        [Fact]
        public void ClosedForm_EqualsBisection_OnCutUnits()
        {
            var units = new[]
            {
                Relay(), Relay(2 * Played), Relay(1000.25),
                Unit(90.0, 1000.0, 1300.0, 1234.5, null, null, Cut(1020.0, 1200.0), Cut(1230.0, 1260.0)),
                Unit(777.0, 1000.0, 1300.0, 86400.25, null, null, Cut(1020.0, 1200.0), Cut(1230.0, 1260.0)),
            };
            int compared = 0;
            foreach (LoopUnit unit in units)
            {
                Assert.True(RouteLoopClock.IsClosedFormDockInstantUnit(unit));
                double[] docks = unit.SpanStartUT < 200.0
                    ? new[] { Start, FirstDock, 250.0, End }
                    : new[] { 1010.0, 1215.0, 1280.0, 1300.0 };
                foreach (double dock in docks)
                {
                    for (long cycle = 0; cycle <= 5; cycle++)
                    {
                        double closed = RouteLoopClock.ComputeClosedFormDockInstant(unit, dock, cycle);
                        Assert.True(RouteLoopClock.TryBisectDockInstant(unit, dock, cycle, unit.PhaseAnchorUT - 1.0,
                            closed + unit.CadenceSeconds * 0.5, out double bisected, out DockInstantRefusal refusal),
                            $"bisection refused {refusal} (dock={dock} cycle={cycle})");
                        Assert.True(Math.Abs(bisected - closed) <= RouteLoopClock.DockInstantToleranceSeconds + 1e-6,
                            $"closed={closed} bisected={bisected} dock={dock} cycle={cycle}");
                        compared++;
                    }
                }
            }
            Assert.Equal(5 * 4 * 6, compared);
        }

        // catches: the countdown refusing a cut unit, or counting the time left out.
        [Fact]
        public void Countdown_CountsAcrossTheCut()
        {
            LoopUnit unit = Relay();
            Assert.True(RouteLoopClock.TryComputeSecondsToNextDockCrossing(unit, Anchor + 50.0, End, -1, out double seconds));
            Assert.Equal(66.02, seconds, 6);
            Assert.True(RouteLoopClock.TryComputeSecondsToNextDockCrossing(unit, Anchor + 50.0, FirstDock, 0, out seconds));
            Assert.Equal(Played + 44.38 - 50.0, seconds, 6);
        }

        // catches: the last dock of a run (the span end itself) counted a whole launch late when
        // the span end put back through the cuts rounds just short of it. The sweep holds such
        // roundings, or the cell would prove nothing.
        [Fact]
        public void DockAtTheSpanEnd_CountsInTheWait_WhateverTheRounding()
        {
            int roundedShort = 0;
            for (int i = 0; i < 400; i++)
            {
                double start = 102.36345776319871 + i * 0.0371;
                double end = start + 300.0 + i * 0.137;
                LoopUnit unit = Unit(400.0, start: start, end: end,
                    cuts: new LoopCut { StartUT = start + 40.0, LengthSeconds = 25.04314438010502 + i * 0.0713 });
                double mid = Anchor + 399.0;
                Assert.True(GhostPlaybackLogic.TryComputeSpanLoopUT(mid, unit.PhaseAnchorUT, unit.SpanStartUT,
                    unit.SpanEndUT, unit.CadenceSeconds, out double raw, out _, out bool tail, loiterCuts: unit.LoiterCuts));
                Assert.True(tail);
                if (raw < end)
                    roundedShort++;
                Assert.Equal(0L, RouteLoopClock.DockCycleIndexAt(unit, end, mid));
            }
            Assert.True(roundedShort > 0, "no rounding fell short; the sweep needs other numbers");
        }

        // catches: the exact form out of the warp queue, or a hundred runs of a warp catch-up
        // kept as rows of their own because their spacing is off by the bisection's noise.
        [Fact]
        public void AHundredWarpRuns_AreExact_AndFold()
        {
            LoopUnit unit = Relay();
            var route = new Route
            {
                Id = "relay", Status = RouteStatus.Active, BackingMissionTreeId = "tree", RecordedDockUT = End,
                Stops = new List<RouteStop> { new RouteStop() }
            };
            double tick = Anchor + 100.5 * Played;
            RouteEventLog.BeginCatchUp(Anchor);
            int runs = 0;
            while (RouteOrchestrator.NextOwedWindow(route, unit, tick, out OwedWindow w))
            {
                Assert.Equal(DockInstantMethod.ClosedForm, w.Method);
                Assert.Equal(Anchor + (runs + 1) * Played, w.InstantUT, 6);
                RouteEventLog.BeginRunStamp(route.Id, w.InstantUT);
                RouteEventLog.Add(new RouteEvent
                {
                    Type = RouteEventType.RouteDispatched, UT = tick, RouteId = route.Id, RouteCycleId = "cycle-" + w.Cycle
                });
                RouteEventLog.Add(new RouteEvent
                {
                    Type = RouteEventType.RouteCargoDelivered, UT = tick, RouteId = route.Id,
                    RouteCycleId = "cycle-" + w.Cycle, Sequence = 1, RouteStopIndex = 0,
                    RouteResourceManifest = new Dictionary<string, double> { { "Ore", 5.0 } }
                });
                RouteEventLog.EndRunStamp();
                route.LastObservedLoopCycleIndex = w.Cycle;
                RouteEventLog.FoldFinishedRun(route.Id, "cycle-" + (w.Cycle + 1));
                Assert.True(++runs < 1000);
            }
            Assert.Equal(100, runs);
            RouteRunTable table = Assert.Single(RouteEventLog.StoredRows).RunTable;
            Assert.Equal(100, table.RunCount);
            Assert.Equal(Played, table.PeriodSeconds, 6);
        }

        // ------------------------------------------------------------------
        // One copy, in every reader
        // ------------------------------------------------------------------

        // The trap of a run that repeats faster than its recording is long: every reader that
        // compares the cadence with the recorded span draws or follows a second ghost ship.

        // catches: flight, the KSC and the map sweeps drawing two copies.
        [Fact]
        public void ACutRunRepeatingBackToBack_IsOneCopy()
        {
            LoopUnit unit = Relay();
            Assert.True(unit.OverlapCadenceSeconds < End - Start); // the recorded span would say overlap
            Assert.False(GhostPlaybackLogic.UnitMemberOverlaps(unit));
        }

        // catches: the watch camera following a copy that is not drawn. 100 s into launch 3 the
        // ghost is past the cut, at recorded 111.44 + 100 + 46.72; an overlap reading gives a copy
        // 100 s into the recording.
        [Fact]
        public void WatchClock_FollowsTheOneCopy()
        {
            var engine = new GhostPlaybackEngine(null);
            engine.SetLoopUnits(Set(Relay()));
            Assert.True(engine.TryResolveUnitMemberPlaybackUT(
                0, Anchor + 3 * Played + 100.0, Start, End, out double loopUT));
            Assert.Equal(258.16, loopUT, 6);
        }

        // catches: "Warp to..." reading the overlap cadence of a unit that does not overlap.
        [Fact]
        public void NextRelaunch_IsTheSpanClocks()
        {
            var unit = new LoopUnit(0, new[] { 0 }, Start, End, 150.0, Anchor, 120.0, null, null, null, null,
                new List<LoopCut> { Cut(CutStart, CutEnd) });
            Assert.Equal(Anchor + 150.0, MissionsWindowUI.ComputeNextRelaunchUT(unit, Anchor + 1.0), 6);
        }

        // catches: the map shadow driver reading an overlap.
        [Fact]
        public void MapShadowDriver_ReadsOneCopy()
        {
            Assert.Equal(ShadowRenderDriver.ShadowScope.Faithful,
                ShadowRenderDriver.ClassifyOverlapForMember(Set(Relay()), 0, out _, out _, Start, End));
        }

        // catches: the played run hiding a real overlap: a launch every 60 s of a 116 s run is
        // still two copies.
        [Fact]
        public void ACadenceUnderTheCutRun_StillOverlaps()
        {
            LoopUnit unit = Relay(60.0);
            Assert.True(GhostPlaybackLogic.UnitMemberOverlaps(unit));
            Assert.Equal(ShadowRenderDriver.ShadowScope.SkipOverlap,
                ShadowRenderDriver.ClassifyOverlapForMember(Set(unit), 0, out _, out _, Start, End));
        }

        // catches: a cut unit admitted to the uniform fall schedule, which plays a member 1:1
        // from its recorded offset after the launch: a stage dropped after the stop would fall
        // 46.72 s late. The per-cycle path reads the cuts: every fall starts at the played end.
        [Fact]
        public void Falls_UseThePerCyclePath_FromThePlayedEnd()
        {
            LoopUnit unit = Relay();
            Assert.False(GhostPlaybackLogic.UnitHasUniformCycles(unit));
            Assert.True(GhostPlaybackLogic.TryComputeCycleSpanEndLiveUT(unit, 4, out double endUT));
            Assert.Equal(Anchor + 5 * Played, endUT, 6);
        }

        // catches: a stage still falling when the run ends whose fall starts at the recorded run's
        // length after the launch instead of the played one (it would hang in the air for the 46.72 s
        // left out), or a next launch ending the last one's fall. As on a run played whole, each
        // launch's copy falls 1:1 from its own run's end to its own end, next to the next launch.
        [Theory]
        [InlineData(true, Played)]
        [InlineData(true, 2 * Played)]
        [InlineData(false, End - Start)]
        public void DebrisStillFallingAtTheRunsEnd_FallsOnFromThere_InEveryLaunch(bool cut, double cadence)
        {
            const double stageDropUT = 250.0;
            const double stageEndUT = End + 40.0;
            var unit = new LoopUnit(
                0, new[] { 0 }, Start, End, cadence, Anchor, cadence, null, null, null, null,
                cut ? new[] { Cut(CutStart, CutEnd) } : null, renderSpanEndUT: stageEndUT);
            double played = GhostPlaybackLogic.PlayedSpanSeconds(unit);
            Assert.True(GhostPlaybackLogic.MemberHasLoopFall(unit, stageEndUT));
            for (long cycle = 0; cycle < 3; cycle++)
            {
                double runEndUT = Anchor + cycle * cadence + played;
                Assert.False(GhostPlaybackLogic.TryComputeFallLoopUT(unit, cycle, runEndUT - 0.1, out _));
                foreach (double after in new[] { 0.0, 12.5, 39.0 })
                {
                    Assert.True(GhostPlaybackLogic.TryComputeFallLoopUT(unit, cycle, runEndUT + after, out double fallUT));
                    Assert.Equal(End + after, fallUT, 6);
                    Assert.Equal(End + after - stageDropUT, GhostPlaybackLogic.OverlapCopyPhaseSeconds(
                        runEndUT + after, cycle, 0.0, cadence, stageDropUT, unit), 6);
                }
                Assert.False(GhostPlaybackLogic.HasSingleCopyFallEnded(
                    unit, 0, runEndUT + 39.9, stageEndUT, cycle, out _));
                Assert.True(GhostPlaybackLogic.HasSingleCopyFallEnded(
                    unit, 0, runEndUT + 40.5, stageEndUT, cycle, out double past));
                Assert.Equal(0.5, past, 6);
            }
        }
    }
}
