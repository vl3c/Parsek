using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek.Logistics;
using Xunit;
using F = Parsek.Tests.RouteDestinationLockTests;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests
{
    /// <summary>
    /// The station ladder wired into a two-station supply route (docs/dev/plans/plan-route-destination-lock.md
    /// step 2b part 2) over the LSD-6 host fixture (`station-pair-dock`, the tug's leg from
    /// Station A to Station B, 471.57 .. 633.95): the route builds a ladder unit, an existing
    /// route switches to it at once from its cursors (4.6 item 4), the start station's bias
    /// rebuilds the unit, and a moved station keeps the route off the ladder (it holds).
    /// Readings: S = Station A (T 1956.82 s, bias -0.04 s), D = Station B (T 1957.13 s, bias
    /// -0.19 s), spacing 165 s, floor 4201.57.
    /// </summary>
    [Collection("Sequential")]
    public class RouteStationLadderFixtureTests : IDisposable
    {
        private readonly List<string> lines = new List<string>();

        public RouteStationLadderFixtureTests()
        {
            VesselNameStore.EnsureLaunchIdentityLinkRuleInstalled();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = true;
            MissionPeriodicity.SuppressLogging = true;
            StationLockMemo.ResetForTesting();
            StationLaunchCommitment.ResetForTesting();
            StationLoopCancel.ResetForTesting();
            VesselNameStore.ResetForTesting();
            // The rungs under circling (rung 3), which a flight with no circling orbit falls back to; the lane cells switch it back.
            StationLadder.CirclingEnabledForTesting = false;
        }

        public void Dispose()
        {
            VesselNameStore.EnsureLaunchIdentityLinkRuleInstalled();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = false;
            MissionPeriodicity.SuppressLogging = false;
            StationLockMemo.ResetForTesting();
            StationLaunchCommitment.ResetForTesting();
            StationLoopCancel.ResetForTesting();
            VesselNameStore.ResetForTesting();
            StationLadder.CirclingEnabledForTesting = null;
        }

        private void AssertLine(Func<string, bool> match)
        {
            Assert.True(lines.Any(match), "no matching log line in:\n"
                + string.Join("\n", lines.Where(l => l.Contains("ladder") || l.Contains("cursor clock"))));
        }

        private void CaptureLogs()
        {
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            ParsekLog.VerboseOverrideForTesting = true;
            MissionLoopUnitBuilder.SuppressLogging = false;
        }

        // The LSD-6 route: the tug's A-to-B leg alone (the trim the lane's route carries), the
        // lane's loop anchor and dispatch interval.
        internal static Route Lsd6Route(F.Loaded f)
        {
            Route route = F.TwoStationRoute();
            route.LoopAnchorUT = 4201.57;
            route.SpanStartFloorUT = 471.57;
            route.DockMemberRecordingId = F.TugToB;
            route.ExcludedIntervalKeys = RouteBackingMission.ComputeExcludedIntervalKeys(f.Tree, F.FirstBDockUT, 471.57);
            route.DispatchInterval = 165.0;
            route.TransitDuration = 162.38;
            route.CadenceMultiplier = 1;
            return route;
        }

        // The LSD-6 restore save: 22 cycles consumed on the 1.0.5-era plain clock (165 s from
        // the anchor), stamped.
        private static void StampLatticeCursors(Route route, long cursor)
        {
            route.LastObservedLoopCycleIndex = cursor;
            foreach (RouteStop s in route.Stops)
                s.LastFiredCycleIndex = cursor;
            route.BackingCadenceSeconds = 165.0;
            route.BackingPhaseAnchorUT = 4201.57;
        }

        private static GhostPlaybackLogic.LoopUnit BuildUnit(F.Loaded f, Route route, double ut, out Mission backing)
        {
            backing = RouteBackingMission.BuildMission(route, ut);
            GhostPlaybackLogic.LoopUnitSet set = MissionLoopUnitBuilder.Build(
                new List<Mission> { backing }, new[] { f.Tree }, f.Committed, 30.0, f.Source);
            return Assert.Single(set.UnitsByOwner.Values);
        }

        private static LadderLaunch Launch(MissionRelaunchSchedule s, long cycle)
        {
            Assert.True(s.TryGetLadderLaunch(cycle, out LadderLaunch l), "no ladder launch for cycle " + cycle);
            return l;
        }

        // catches: a two-station route not on the station ladder (the builder never calling the
        // ladder, or the Solve gate still deciding first). A fresh route's chain starts at the
        // floor with cycle 0 on rung 1 (both stations line up as flown), one launch per
        // start-station lap; the destination drifts 0.30 s per lap against it and leaves its
        // tolerance at cycle 15, which flies on rung 4 (timed to the destination). The unit
        // keeps the re-anchored LiveApproach plan and logs one ladder line.
        [Fact]
        public void FreshRoute_StationLadder_Rung1EveryStartLap_DriftsToRung4()
        {
            F.Loaded f = F.Load();
            Route route = Lsd6Route(f);
            CaptureLogs();
            GhostPlaybackLogic.LoopUnit unit = BuildUnit(f, route, 4201.57, out Mission backing);

            MissionRelaunchSchedule s = unit.RelaunchSchedule;
            Assert.NotNull(s);
            Assert.True(s.IsStationLadder);
            Assert.Equal(0L, s.LadderFirstCycle);
            Assert.Equal(4385.25, s.FirstLaunchUT, 2);
            Assert.Equal(s.FirstLaunchUT, unit.PhaseAnchorUT);
            Assert.Equal(1956.82, unit.CadenceSeconds, 2);
            double[] expected = { 4385.25, 6342.08, 8298.90, 10255.72, 12212.55 };
            for (int c = 0; c < expected.Length; c++)
            {
                LadderLaunch l = Launch(s, c);
                Assert.Equal(expected[c], l.LaunchUT, 2);
                Assert.Equal((byte)1, l.Rung);
            }
            Assert.Equal((byte)1, Launch(s, 14).Rung);
            Assert.Equal((byte)4, Launch(s, 15).Rung);
            Assert.Equal(33742.89, Launch(s, 15).LaunchUT, 2);
            // The dock of cycle 0: the launch plus the recorded leg's launch-to-dock time.
            Assert.Equal(4547.63, Launch(s, 0).LaunchUT + route.RecordedDockUT - unit.SpanStartUT, 2);

            Assert.NotNull(unit.StationApproach);
            Assert.Equal(StationApproachMode.LiveApproach, unit.StationApproach.Mode);
            Assert.True(unit.StationApproach.IsReanchored);
            Assert.Equal("-", MissionLoopUnitBuilder.LadderBaseSignatureToken(backing));
            AssertLine(l => l.Contains("[INFO][Mission]")
                && l.Contains("station ladder: base=[none] pins=none firstCycle=0 firstLaunch=4385.25 spacing=165.00s"));
        }

        // catches: a fresh route recording a base before anything launched (a stall or a
        // double run after a load), or not recording the first launch once it flew. Before the
        // first launch only that launch is stored, as announced; once cycle 0
        // launched it is the base and cycle 1 the announced launch, and the token becomes "0"
        // (one rebuild).
        [Fact]
        public void FreshRoute_TickRecordsTheFirstLaunchAsTheBase_NothingBefore()
        {
            F.Loaded f = F.Load();
            Route route = Lsd6Route(f);
            GhostPlaybackLogic.LoopUnit unit = BuildUnit(f, route, 4201.57, out _);

            Assert.False(RouteOrchestrator.ReconcileCursorClock(route, unit, 4300.0));
            Assert.False(route.HasLadderBase);
            Assert.Equal(0L, route.LadderNextCycle);
            Assert.Equal(4385.25, route.LadderNextUT, 2);

            CaptureLogs();
            Assert.False(RouteOrchestrator.ReconcileCursorClock(route, unit, 4400.0));
            Assert.True(route.HasLadderBase);
            Assert.Equal(0L, route.LadderBaseCycle);
            Assert.Equal(4385.25, route.LadderBaseUT, 2);
            Assert.Equal((byte)1, route.LadderBaseRung);
            Assert.True(route.HasLadderNext);
            Assert.Equal(1L, route.LadderNextCycle);
            Assert.Equal(6342.08, route.LadderNextUT, 2);
            AssertLine(l => l.Contains("[VERBOSE][Route]")
                && l.Contains("Route ladder base: route ") && l.Contains(" base cycle=0 rung=1 laps=0 ut=4385.25")
                && l.Contains("(was none) next cycle=1 rung=1 laps=0 ut=6342.07") && l.Contains("consumed=-1"));

            Mission backing = RouteBackingMission.BuildMission(route, 4400.0);
            Assert.Equal("0", MissionLoopUnitBuilder.LadderBaseSignatureToken(backing));
            Assert.True(backing.RouteLadderNextSet);
            Assert.Equal(1L, backing.RouteLadderNext.Cycle);
        }

        // catches: the LSD-6 restore (22 cycles consumed on the stamped 165 s clock, ut 8000.5)
        // converting through the lattice formula, dropping the run in flight, or owing every
        // ladder cycle up to now. The old clock's launch of cycle 23 (7996.57) has passed, so it
        // is the chain's real base (rung 1, the run in flight); cycle 24 is the next ladder
        // launch at 8298.90 (dock 8461.28). The tick records base and next, drops the stamp and
        // leaves the cursors alone; a rebuild from the stored base (a cold load: the pin comes
        // from the route) keeps the announced launch.
        [Fact]
        public void Lsd6Restore_StampedCursorRunInFlight_RealBaseAtTheOldClocksLaunch()
        {
            F.Loaded f = F.Load();
            Route route = Lsd6Route(f);
            StampLatticeCursors(route, 22);
            CaptureLogs();
            GhostPlaybackLogic.LoopUnit unit = BuildUnit(f, route, 8000.5, out Mission backing);

            Assert.True(backing.RouteLadderBase.Set);
            Assert.Equal(23L, backing.RouteLadderBase.Cycle);
            Assert.Equal(7996.57, backing.RouteLadderBase.LaunchUT, 6);
            Assert.Equal((byte)1, backing.RouteLadderBase.Rung);
            AssertLine(l => l.Contains("[VERBOSE][Route]")
                && l.Contains("Route ladder base: route ") && l.Contains("derived source=StampedRunInFlight")
                && l.Contains("base=[cycle=23 rung=1 laps=0 ut=7996.57") && l.Contains("consumed=22 stamped=yes"));
            AssertLine(l => l.Contains("station ladder: base=[cycle=23 rung=1 laps=0 ut=7996.57")
                && l.Contains("firstCycle=23 firstLaunch=7996.57 "));

            MissionRelaunchSchedule s = unit.RelaunchSchedule;
            Assert.True(s.IsStationLadder);
            Assert.Equal(23L, s.LadderFirstCycle);
            Assert.Equal(7996.57, s.FirstLaunchUT, 2);
            Assert.Equal(7996.57, Launch(s, 23).LaunchUT, 2);
            Assert.Equal(8298.90, Launch(s, 24).LaunchUT, 2);
            Assert.Equal(10255.72, Launch(s, 25).LaunchUT, 2);
            Assert.Equal(12212.55, Launch(s, 26).LaunchUT, 2);
            Assert.Equal(8461.28, Launch(s, 24).LaunchUT + route.RecordedDockUT - unit.SpanStartUT, 2);

            Assert.False(RouteOrchestrator.ReconcileCursorClock(route, unit, 8000.5));
            Assert.False(route.HasBackingClock);
            Assert.Equal(22L, route.LastObservedLoopCycleIndex);
            Assert.Equal(22L, route.Stops[0].LastFiredCycleIndex);
            Assert.Equal(23L, route.LadderBaseCycle);
            Assert.Equal(7996.57, route.LadderBaseUT, 6);
            Assert.Equal(24L, route.LadderNextCycle);
            Assert.Equal(8298.90, route.LadderNextUT, 2);
            Assert.DoesNotContain(lines, l => l.Contains("cursors moved from the stamped clock"));

            // A cold load: the session's commitment is gone, the route's announced launch pins.
            StationLaunchCommitment.ResetForTesting();
            StationLockMemo.ResetForTesting();
            lines.Clear();
            ParsekLog.ResetRateLimitsForTesting();
            GhostPlaybackLogic.LoopUnit reloaded = BuildUnit(f, route, 8001.0, out Mission again);
            Assert.True(again.RouteLadderNextSet);
            Assert.Equal(23L, reloaded.RelaunchSchedule.LadderFirstCycle);
            Assert.Equal(Launch(s, 24).LaunchUT, Launch(reloaded.RelaunchSchedule, 24).LaunchUT, 6);
            Assert.Equal(1, reloaded.RelaunchSchedule.CommittedLaunchesKept);
            AssertLine(l => l.Contains("station ladder: base=[cycle=23 rung=1 laps=0 ut=7996.57") && l.Contains("pins=route"));
        }

        // catches: the LSD-6 sequence in one session: the commitment the pre-move ladder build
        // published (cycles from 0) still in force when the restore build starts the chain at
        // base 23, pinning a stale launch or re-deriving the chain differently from a cold
        // build. The moved build publishes nothing; the restore build's chain matches the cold
        // one (cycle 24 at 8298.90, 25 at 10255.72) whether the old pins are kept or released.
        [Fact]
        public void Lsd6Sequence_PreMoveCommitmentKept_RestoreChainMatchesTheColdBuild()
        {
            F.Loaded f = F.Load();
            Route route = Lsd6Route(f);
            GhostPlaybackLogic.LoopUnit fresh = BuildUnit(f, route, 4201.57, out _);
            Assert.True(fresh.RelaunchSchedule.IsStationLadder);
            Assert.Equal(0L, fresh.RelaunchSchedule.LadderFirstCycle);

            F.MoveStation(f, F.StationBPid, 20000.0);
            StationLockMemo.ResetForTesting();
            GhostPlaybackLogic.LoopUnit moved = BuildUnit(f, route, 4210.0, out _);
            Assert.False(moved.RelaunchSchedule != null && moved.RelaunchSchedule.IsStationLadder);

            StampLatticeCursors(route, 22);
            F.MoveStation(f, F.StationBPid, -20000.0);
            StationLockMemo.ResetForTesting();
            CaptureLogs();
            GhostPlaybackLogic.LoopUnit restored = BuildUnit(f, route, 8000.5, out Mission backing);
            MissionRelaunchSchedule s = restored.RelaunchSchedule;
            Assert.True(s.IsStationLadder);
            Assert.Equal(23L, backing.RouteLadderBase.Cycle);
            Assert.Equal(23L, s.LadderFirstCycle);
            Assert.Equal(8298.90, Launch(s, 24).LaunchUT, 2);
            Assert.Equal(10255.72, Launch(s, 25).LaunchUT, 2);
            Assert.Equal(12212.55, Launch(s, 26).LaunchUT, 2);
            AssertLine(l => l.Contains("station ladder: base=[cycle=23 rung=1 laps=0 ut=7996.57")
                && l.Contains("pins=session"));

            StationLaunchCommitment.ResetForTesting();
            StationLockMemo.ResetForTesting();
            GhostPlaybackLogic.LoopUnit cold = BuildUnit(f, route, 8000.5, out _);
            for (long c = 24; c <= 26; c++)
                Assert.Equal(Launch(cold.RelaunchSchedule, c).LaunchUT, Launch(s, c).LaunchUT, 6);
        }

        // Advances a live station along its own orbit by `seconds` of its period (the orbit's
        // path, and so its Match reading, unchanged; positive = ahead, passing its points earlier).
        internal static void ShiftStationPhase(F.Loaded f, uint pid, double seconds)
        {
            StationLiveOrbit o = f.Source.Live[pid];
            double a = o.Elements.semiMajorAxis;
            double period = 2.0 * Math.PI * Math.Sqrt(a * a * a / o.BodyGravParameter);
            o.Elements.meanAnomalyAtEpoch += 2.0 * Math.PI * seconds / period;
            f.Source.Live[pid] = o;
        }

        // catches: the LSD-6 restore taking a rung-1 launch whose destination error is outside
        // its tolerance, or waiting past the 2 Kd lookahead instead of flying at once on rung 4
        // (R-1), when the start station is out of step with the destination. The first ladder
        // flight (`2026-12-20_0622`) read Station A at least 4.5 s off the save's phase: with A
        // 5 s ahead every start-station launch in the lookahead misses B by more than its
        // 5.24 s tolerance (-5.75 s at the first and falling 0.31 s a lap), so the fresh chain
        // is rung 4 from cycle 0 (4386.01, one B lap apart) and the restore's cycle 24 is rung 4
        // at 8300.26 (B's lap after the due 8158.95), docking 8462.64; 25 docks 10419.76 and 26
        // launches 12214.51: the flight's lines to the hundredth.
        [Fact]
        public void Lsd6Restore_StartStationOutOfStep_Cycle24FliesOnRung4AtOnce()
        {
            F.Loaded f = F.Load();
            ShiftStationPhase(f, F.StationAPid, 5.0);
            Route route = Lsd6Route(f);
            route.DispatchInterval = 162.38;
            GhostPlaybackLogic.LoopUnit fresh = BuildUnit(f, route, 4201.57, out _);
            MissionRelaunchSchedule s0 = fresh.RelaunchSchedule;
            Assert.True(s0.IsStationLadder);
            Assert.Equal((byte)4, Launch(s0, 0).Rung);
            Assert.Equal(4386.01, Launch(s0, 0).LaunchUT, 2);
            Assert.Equal(1957.13, fresh.CadenceSeconds, 2);

            StationLaunchCommitment.ResetForTesting();
            StationLockMemo.ResetForTesting();
            StampLatticeCursors(route, 22);
            CaptureLogs();
            GhostPlaybackLogic.LoopUnit unit = BuildUnit(f, route, 8000.5, out Mission backing);
            MissionRelaunchSchedule s = unit.RelaunchSchedule;
            Assert.True(s.IsStationLadder);
            Assert.Equal(23L, backing.RouteLadderBase.Cycle);
            LadderLaunch c24 = Launch(s, 24);
            Assert.Equal((byte)4, c24.Rung);
            Assert.Equal(8158.95, c24.DueUT, 2);
            Assert.Equal(8300.26, c24.LaunchUT, 2);
            Assert.True(c24.LaunchUT - c24.DueUT < 1957.13, "rung 4 waited past one destination lap");
            double leg = route.RecordedDockUT - unit.SpanStartUT;
            Assert.Equal(8462.64, c24.LaunchUT + leg, 2);
            Assert.Equal(10419.76, Launch(s, 25).LaunchUT + leg, 2);
            Assert.Equal(12214.51, Launch(s, 26).LaunchUT, 2);
            AssertLine(l => l.Contains("station ladder: base=[cycle=23 rung=1 laps=0 ut=7996.57")
                && l.Contains("cadence=303.69s"));

            Assert.False(RouteOrchestrator.ReconcileCursorClock(route, unit, 8001.0));
            Assert.Equal(24L, route.LadderNextCycle);
            Assert.Equal(8300.26, route.LadderNextUT, 2);
            AssertLine(l => l.Contains("Route ladder base: route ")
                && l.Contains(" base cycle=23 rung=1 laps=0 ut=7996.57")
                && l.Contains("(was none) next cycle=24 rung=4 laps=0 ut=8300.2"));
        }

        // Lane LSD-6 (harness/scenarios/LSD-6-route-destination-lock.toml): its jump of two whole
        // Station A laps leaves the stations in step, so after the restore at 8139 the run in
        // flight and the next ones are as recorded, none circling.
        [Fact]
        public void LaneLsd6_RestoredAfterTwoStartLaps_FliesAsRecorded()
        {
            StationLadder.CirclingEnabledForTesting = null;
            F.Loaded f = F.Load();
            Route route = Lsd6Route(f);
            route.DispatchInterval = 162.38;
            StampLatticeCursors(route, 22);
            CaptureLogs();
            GhostPlaybackLogic.LoopUnit unit = BuildUnit(f, route, 8139.2, out _);
            var launches = new[] { 7996.57, 8298.90, 10255.72, 12212.55 };
            for (int k = 0; k < launches.Length; k++)
            {
                LadderLaunch l = Launch(unit.RelaunchSchedule, 23 + k);
                Assert.Equal((byte)1, l.Rung);
                Assert.Equal(launches[k], l.LaunchUT, 2);
            }
            AssertLine(l => l.Contains("derived source=StampedRunInFlight base=[cycle=23 rung=1 laps=0 ut=7996.57"));
            DumpLinesForLane("lsd6");
        }

        // catches: a stamped cursor whose old clock has not launched its next cycle getting a
        // real base it never flew (a phantom owed run), or the chain restarting at cycle 0.
        // At 7990 the old clock's cycle 23 (7996.57) is still ahead: the base is virtual at 22,
        // and the first ladder launch is cycle 23 at the start station's next lap, 8298.90.
        [Fact]
        public void StampedCursor_NextOldLaunchAhead_VirtualBase_FirstLadderLaunchIsTheNextCycle()
        {
            F.Loaded f = F.Load();
            Route route = Lsd6Route(f);
            StampLatticeCursors(route, 22);
            GhostPlaybackLogic.LoopUnit unit = BuildUnit(f, route, 7990.0, out Mission backing);

            Assert.True(backing.RouteLadderBase.IsVirtual);
            Assert.Equal(22L, backing.RouteLadderBase.Cycle);
            MissionRelaunchSchedule s = unit.RelaunchSchedule;
            Assert.True(s.IsStationLadder);
            Assert.Equal(23L, s.LadderFirstCycle);
            Assert.Equal(8298.90, s.FirstLaunchUT, 2);
            Assert.False(s.TryGetLadderLaunch(22, out _));

            // The tick before the first ladder launch records the virtual base it was built from.
            Assert.False(RouteOrchestrator.ReconcileCursorClock(route, unit, 7991.0));
            Assert.True(route.HasLadderBase);
            Assert.Equal(22L, route.LadderBaseCycle);
            Assert.Equal((byte)0, route.LadderBaseRung);
            Assert.Equal(7990.0, route.LadderBaseUT);
            Assert.Equal(23L, route.LadderNextCycle);
            Assert.False(route.HasBackingClock);
        }

        // catches: a 1.0.5 save (cursors with no clock stamp) not switching at once. The base is
        // virtual at the cursor with the build UT as its floor: the next ladder launch is the
        // next cycle, and no consumed cycle is delivered again.
        [Fact]
        public void UnstampedCursor_105Save_VirtualBaseAtTheBuild()
        {
            F.Loaded f = F.Load();
            Route route = Lsd6Route(f);
            route.LastObservedLoopCycleIndex = 22;
            route.Stops[0].LastFiredCycleIndex = 22;
            CaptureLogs();
            GhostPlaybackLogic.LoopUnit unit = BuildUnit(f, route, 8000.5, out Mission backing);

            Assert.True(backing.RouteLadderBase.IsVirtual);
            Assert.Equal(22L, backing.RouteLadderBase.Cycle);
            Assert.Equal(8000.5, backing.RouteLadderBase.LaunchUT);
            AssertLine(l => l.Contains("derived source=UnstampedVirtual") && l.Contains("stamped=no"));
            Assert.Equal(23L, unit.RelaunchSchedule.LadderFirstCycle);
            Assert.Equal(8298.90, unit.RelaunchSchedule.FirstLaunchUT, 2);
        }

        // catches: a cold load (UT 0) on a route with consumed cursors and no base putting the
        // unit on a ladder from a guessed base. The base is deferred: the token reads "?", the
        // unit keeps the destination lock alone this build, and the next build at a real UT
        // derives the base (the token changes, so the unit rebuilds).
        [Fact]
        public void ColdLoadUT0_CursorsWithoutABase_DeferredOffTheLadder()
        {
            F.Loaded f = F.Load();
            Route route = Lsd6Route(f);
            StampLatticeCursors(route, 22);
            GhostPlaybackLogic.LoopUnit unit = BuildUnit(f, route, 0.0, out Mission backing);
            Assert.True(backing.RouteLadderBaseDeferred);
            Assert.Equal("?", MissionLoopUnitBuilder.LadderBaseSignatureToken(backing));
            Assert.False(unit.RelaunchSchedule != null && unit.RelaunchSchedule.IsStationLadder);

            Mission later = RouteBackingMission.BuildMission(route, 8000.5);
            Assert.False(later.RouteLadderBaseDeferred);
            Assert.Equal("0", MissionLoopUnitBuilder.LadderBaseSignatureToken(later));
        }

        // catches: the LB: token not following the base (no rebuild when it is set, cleared or
        // deferred, or every 4096 cycles). Pure over the mission's fields.
        // catches: the Solve gate (now a predicate, so the ladder can sit ahead of it) locking
        // on a solution that did not ask for it or that has no usable window or period.
        [Fact]
        public void SolveLocksPhase_NeedsTheAskAWindowAndAPositivePeriod()
        {
            var ok = new PeriodicitySolution { ShouldPhaseLock = true, NextWindowUT = 100.0, P = 50.0 };
            Assert.True(MissionLoopUnitBuilder.SolveLocksPhase(ok));
            var notAsked = ok; notAsked.ShouldPhaseLock = false;
            var noWindow = ok; noWindow.NextWindowUT = double.NaN;
            var noPeriod = ok; noPeriod.P = double.NaN;
            var zeroPeriod = ok; zeroPeriod.P = 0.0;
            Assert.False(MissionLoopUnitBuilder.SolveLocksPhase(notAsked));
            Assert.False(MissionLoopUnitBuilder.SolveLocksPhase(noWindow));
            Assert.False(MissionLoopUnitBuilder.SolveLocksPhase(noPeriod));
            Assert.False(MissionLoopUnitBuilder.SolveLocksPhase(zeroPeriod));
        }

        [Fact]
        public void LadderBaseToken_NoneDeferredAndEvery4096Cycles()
        {
            var m = new Mission("m", "t", "n");
            Assert.Equal("-", MissionLoopUnitBuilder.LadderBaseSignatureToken(null));
            Assert.Equal("-", MissionLoopUnitBuilder.LadderBaseSignatureToken(m));
            m.RouteLadderBase = new StationLadderBase { Set = true, Cycle = 0, LaunchUT = 10.0, Rung = 1 };
            // Built without a clock: another token, so the unit is built again once there is one.
            Assert.Equal("0~", MissionLoopUnitBuilder.LadderBaseSignatureToken(m));
            m.RouteLadderBuildUT = 20.0;
            Assert.Equal("0", MissionLoopUnitBuilder.LadderBaseSignatureToken(m));
            m.RouteLadderBase.Cycle = 4095;
            Assert.Equal("0", MissionLoopUnitBuilder.LadderBaseSignatureToken(m));
            m.RouteLadderBase.Cycle = 4096;
            Assert.Equal("1", MissionLoopUnitBuilder.LadderBaseSignatureToken(m));
            m.RouteLadderBaseDeferred = true;
            Assert.Equal("?", MissionLoopUnitBuilder.LadderBaseSignatureToken(m));
        }

        // catches: a start station that drifts in phase not rebuilding the unit (the SO: token
        // carrying the class alone). Shifting Station A along its orbit by 0.01 rad (about 3.1 s)
        // keeps it Match, changes the origin token's bias and the build signature, and moves the
        // ladder's first launch.
        [Fact]
        public void OriginBias_ChangesTheSignatureAndTheChain()
        {
            F.Loaded f = F.Load();
            Route route = Lsd6Route(f);
            GhostPlaybackLogic.LoopUnit unit = BuildUnit(f, route, 4201.57, out Mission backing);
            var missions = new List<Mission> { backing };
            string sig0 = MissionLoopUnitBuilder.BuildSignature(missions, new[] { f.Tree }, f.Committed, 30.0, f.Source);
            string so0 = StationLockMemo.SignatureToken(StationOriginLock.MemoKey(backing.Id), f.Source);
            Assert.Contains(StationAPidText + "=Match", so0);
            double first0 = unit.RelaunchSchedule.FirstLaunchUT;

            StationLiveOrbit a = f.Source.Live[F.StationAPid];
            a.Elements.meanAnomalyAtEpoch += 0.01;
            f.Source.Live[F.StationAPid] = a;
            string so1 = StationLockMemo.SignatureToken(StationOriginLock.MemoKey(backing.Id), f.Source);
            Assert.Contains(StationAPidText + "=Match", so1);
            Assert.NotEqual(so0, so1);
            string sig1 = MissionLoopUnitBuilder.BuildSignature(missions, new[] { f.Tree }, f.Committed, 30.0, f.Source);
            Assert.NotEqual(sig0, sig1);

            // A route that starts coming back to its start station rebuilds too.
            backing.KnownTrip.AddStop(F.StationAPid, null, 958.55, false);
            string sigReturn = MissionLoopUnitBuilder.BuildSignature(missions, new[] { f.Tree }, f.Committed, 30.0, f.Source);
            Assert.NotEqual(sig1, sigReturn);
            Assert.Contains(",s" + StationAPidText + "//958.55@", sigReturn);
            backing.KnownTrip.Stops.RemoveAt(backing.KnownTrip.Stops.Count - 1);
            Assert.Equal(sig1, MissionLoopUnitBuilder.BuildSignature(missions, new[] { f.Tree }, f.Committed, 30.0, f.Source));

            StationLaunchCommitment.ResetForTesting();
            GhostPlaybackLogic.LoopUnit moved = BuildUnit(f, route, 4201.57, out _);
            Assert.True(moved.RelaunchSchedule.IsStationLadder);
            Assert.True(Math.Abs(moved.RelaunchSchedule.FirstLaunchUT - first0) > 1.0,
                "first launch did not move: " + first0 + " vs " + moved.RelaunchSchedule.FirstLaunchUT);
        }

        private static readonly string StationAPidText = F.StationAPid.ToString(System.Globalization.CultureInfo.InvariantCulture);

        // catches: a moved station still timed by the ladder (a launch on a stale reading). A
        // moved destination fails the lock and a moved start station fails the origin reading:
        // either way the unit is not a ladder, and the route holds on that station (the hold
        // gate the destination-lock cells pin). The token cleared when the unit left the ladder.
        [Fact]
        public void MovedStation_NoLadder_TheRouteHolds_BaseCleared()
        {
            F.Loaded f = F.Load();
            Route route = Lsd6Route(f);
            GhostPlaybackLogic.LoopUnit unit = BuildUnit(f, route, 4201.57, out Mission backing);
            Assert.True(unit.RelaunchSchedule.IsStationLadder);
            Assert.False(RouteOrchestrator.ReconcileCursorClock(route, unit, 4400.0));
            Assert.True(route.HasLadderBase);

            F.MoveStation(f, F.StationBPid, 20000.0);
            StationLockMemo.ResetForTesting();
            StationLaunchCommitment.ResetForTesting();
            GhostPlaybackLogic.LoopUnit movedB = BuildUnit(f, route, 4400.0, out Mission b2);
            Assert.False(movedB.RelaunchSchedule != null && movedB.RelaunchSchedule.IsStationLadder);
            Assert.True(RouteStationOrbitGate.TryGetHold(route, b2.Id, out string detail, out int stop, out _));
            Assert.Equal(0, stop);
            Assert.StartsWith("stop-0-endpoint-station-off-orbit:Moved", detail);

            CaptureLogs();
            RouteOrchestrator.ReconcileCursorClock(route, movedB, 4400.0);
            Assert.False(route.HasLadderBase);
            Assert.False(route.HasLadderNext);
            AssertLine(l => l.Contains("[INFO][Route]")
                && l.Contains("Route ladder base: route ") && l.Contains("cleared (was cycle=0 rung=1")
                && l.Contains("the unit is not a station ladder now"));

            F.MoveStation(f, F.StationBPid, -20000.0);
            F.MoveStation(f, F.StationAPid, 20000.0);
            StationLockMemo.ResetForTesting();
            StationLaunchCommitment.ResetForTesting();
            StationLoopCancel.ResetForTesting();
            GhostPlaybackLogic.LoopUnit movedA = BuildUnit(f, route, 4400.0, out Mission a2);
            Assert.False(movedA.RelaunchSchedule != null && movedA.RelaunchSchedule.IsStationLadder);
            Assert.True(RouteStationOrbitGate.TryGetHold(route, a2.Id, out string originDetail, out int originStop, out _));
            Assert.Equal(-1, originStop);
            Assert.True(RouteStationOrbitGate.IsOriginStationHold(originDetail));
        }

        // --- Lock plan step 3: the lanes' numbers (LSD-10 timing half, LSD-7, LSD-8) ---

        // A fresh LSD-10 / LSD-7 / LSD-8 route: activated with no time jump (the lanes warp on
        // rails, so the focused Station A keeps the save's phase), the floor at the activation.
        private void CaptureAllLogs()
        {
            CaptureLogs();
            MissionPeriodicity.SuppressLogging = false;
        }

        private static Route FreshLaneRoute(F.Loaded f, double activationUT)
        {
            Route route = Lsd6Route(f);
            route.LoopAnchorUT = activationUT;
            route.DispatchInterval = 162.38;
            return route;
        }

        private static void FireThrough(Route route, long cycle)
        {
            route.LastObservedLoopCycleIndex = cycle;
            foreach (RouteStop s in route.Stops)
                s.LastFiredCycleIndex = cycle;
        }

        // The seam's `SetVesselOrbit op=phase` on Station B, in seconds of its period.
        private static double ThirtyDegreesOfB(F.Loaded f) => DegreesOfB(f, 30.0);

        private static double DegreesOfB(F.Loaded f, double degrees)
        {
            StationLiveOrbit o = f.Source.Live[F.StationBPid];
            double a = o.Elements.semiMajorAxis;
            double period = 2.0 * Math.PI * Math.Sqrt(a * a * a / o.BodyGravParameter);
            return Parsek.TestCommands.TestCommandSetVesselOrbit.PhaseAheadSeconds(degrees, period);
        }

        // catches: the LSD-10 timing half reading another chain than the lane pins. Activated
        // anywhere in (2428.43, 4385.25] the fresh chain is rung 1 at 4385.25 / 6342.08 /
        // 8298.90 (docks 4547.63 / 6504.46 / 8461.28) with the re-anchored LiveApproach plan at the first B
        // dock. A save and load mid-wait (the session pins gone, the route's announced launch
        // pins) keeps cycle 1 at 6342.08. Station B moved 30 degrees ahead during the wait for
        // cycle 2 (bias +163.09 s) leaves no rung-1 launch in the lookahead: cycle 2 flies on
        // rung 4 at B's shifted grid point after the due (8137.16); put back, the announced
        // rung-4 launch follows B's grid back to 8300.26, and each change is one
        // `Route ladder base:` line.
        [Fact]
        public void LaneLsd10_TimingHalf_SaveLoadKeepsTheLaunch_PhaseMoveAndBack()
        {
            StationLadder.CirclingEnabledForTesting = null;
            F.Loaded f = F.Load();
            Route route = FreshLaneRoute(f, 3960.0);
            CaptureAllLogs();
            GhostPlaybackLogic.LoopUnit unit = BuildUnit(f, route, 3960.0, out _);
            MissionRelaunchSchedule s = unit.RelaunchSchedule;
            Assert.True(s.IsStationLadder);
            double leg = route.RecordedDockUT - unit.SpanStartUT;
            Assert.Equal(162.38, leg, 2);
            double[] launches = { 4385.25, 6342.08, 8298.90 };
            for (int c = 0; c < launches.Length; c++)
            {
                Assert.Equal(launches[c], Launch(s, c).LaunchUT, 2);
                Assert.Equal((byte)1, Launch(s, c).Rung);
            }
            Assert.Equal(4547.63, Launch(s, 0).LaunchUT + leg, 2);
            Assert.Equal(6504.46, Launch(s, 1).LaunchUT + leg, 2);
            Assert.Equal(8461.28, Launch(s, 2).LaunchUT + leg, 2);
            Assert.NotNull(unit.StationApproach);
            Assert.Equal(StationApproachMode.LiveApproach, unit.StationApproach.Mode);
            Assert.True(unit.StationApproach.IsReanchored);
            Assert.Equal(F.StationBPid, unit.StationApproach.StationPid);
            Assert.Equal(F.FirstBDockUT, unit.StationApproach.DockUT, 6);
            AssertLine(l => l.Contains("station approach plan: mode=LiveApproach station=2710513000 ")
                && l.Contains(" meeting=527.99 handOverEnd=580.97 dock=633.95 section=2 ")
                && l.Contains(" dockBp=fea94d8cf31448db849c46a6805a4ff3 ")
                && l.Contains(" reanchoredFrom=recording 4d13592ffc0c48978029999056e44069 via docked stack 191b0849fc54442691d5d79e13b1d535 reanchoredFrames=724"));
            AssertLine(l => l.Contains("station ladder schedule: ") && l.Contains(" coast=[none] "));
            AssertLine(l => l.Contains("station ladder schedule: ") && l.Contains(" T_S=1956.82s ")
                && l.Contains(" floor=3960.00 ") && l.Contains(" firstCycle=0 firstLaunch=4385.25 firstRung=1 "));
            // Activated later, up to the first launch, the chain is the same.
            Assert.Equal(4385.25, BuildUnit(f, FreshLaneRoute(f, 4300.0), 4300.0, out _).RelaunchSchedule.FirstLaunchUT, 2);
            StationLaunchCommitment.ResetForTesting();
            StationLockMemo.ResetForTesting();
            unit = BuildUnit(f, route, 3960.0, out _);
            s = unit.RelaunchSchedule;

            // Cycle 0 launched: the tick records it as the base, cycle 1 announced.
            Assert.False(RouteOrchestrator.ReconcileCursorClock(route, unit, 4400.0));
            Assert.Equal(0L, route.LadderBaseCycle);
            Assert.Equal(1L, route.LadderNextCycle);
            Assert.Equal(6342.08, route.LadderNextUT, 2);
            FireThrough(route, 0);

            // The save and load at 5600: the session's pins are gone, the route's pin holds.
            StationLaunchCommitment.ResetForTesting();
            StationLockMemo.ResetForTesting();
            lines.Clear();
            ParsekLog.ResetRateLimitsForTesting();
            GhostPlaybackLogic.LoopUnit loaded = BuildUnit(f, route, 5600.0, out _);
            Assert.Equal(0L, loaded.RelaunchSchedule.LadderFirstCycle);
            Assert.Equal(6342.08, Launch(loaded.RelaunchSchedule, 1).LaunchUT, 2);
            Assert.Equal((byte)1, Launch(loaded.RelaunchSchedule, 1).Rung);
            Assert.Equal(1, loaded.RelaunchSchedule.CommittedLaunchesKept);
            AssertLine(l => l.Contains("station ladder: base=[cycle=0 rung=1 laps=0 ut=4385.25")
                && l.Contains("pins=route firstCycle=0 firstLaunch=4385.25 "));
            AssertLine(l => l.Contains("Route station ladder: ") && l.Contains(" cycle=1 due=4547.63 rung=1 ")
                && l.Contains(" launchUT=6342.08 from=commitment"));
            Assert.False(RouteOrchestrator.ReconcileCursorClock(route, loaded, 5600.0));
            Assert.Equal(6342.08, route.LadderNextUT, 2);

            // Cycle 1 flew: the base moves to it, cycle 2 announced on rung 1.
            FireThrough(route, 1);
            Assert.False(RouteOrchestrator.ReconcileCursorClock(route, loaded, 6510.0));
            Assert.Equal(1L, route.LadderBaseCycle);
            Assert.Equal(2L, route.LadderNextCycle);
            Assert.Equal(8298.90, route.LadderNextUT, 2);
            Assert.Equal((byte)1, route.LadderNextRung);

            // Station B 30 degrees ahead at 6600: still Match, cycle 2 leaves as announced and
            // circles.
            double ahead = ThirtyDegreesOfB(f);
            Assert.Equal(163.09, ahead, 2);
            ShiftStationPhase(f, F.StationBPid, ahead);
            StationLockMemo.ResetForTesting();
            lines.Clear();
            ParsekLog.ResetRateLimitsForTesting();
            GhostPlaybackLogic.LoopUnit moved = BuildUnit(f, route, 6600.0, out _);
            Assert.True(moved.RelaunchSchedule.IsStationLadder);
            LadderLaunch c2 = Launch(moved.RelaunchSchedule, 2);
            Assert.Equal((byte)3, c2.Rung);
            Assert.Equal(6504.46, c2.DueUT, 2);
            Assert.Equal(8298.90, c2.LaunchUT, 2);
            Assert.Equal(4L, c2.Circling.Laps);
            Assert.NotNull(moved.StationApproach);
            AssertLine(l => l.Contains("station ladder schedule: ") && l.Contains(" biasD=162.9"));
            Assert.False(RouteOrchestrator.ReconcileCursorClock(route, moved, 6601.0));
            Assert.Equal(2L, route.LadderNextCycle);
            Assert.Equal((byte)3, route.LadderNextRung);
            Assert.Equal(8298.90, route.LadderNextUT, 2);
            AssertLine(l => l.Contains("Route ladder base: route ") && l.Contains(" base cycle=1 rung=1 laps=0 ut=6342.0")
                && l.Contains("next cycle=2 rung=3 laps=0 ut=8298.89") && l.Contains("consumed=1 "));

            // Put back at 7000: the announced laps would end where B no longer is, so the ship
            // is picked again and flies as recorded, docking 8461.28.
            ShiftStationPhase(f, F.StationBPid, -ahead);
            StationLockMemo.ResetForTesting();
            lines.Clear();
            ParsekLog.ResetRateLimitsForTesting();
            GhostPlaybackLogic.LoopUnit back = BuildUnit(f, route, 7000.0, out _);
            LadderLaunch c2b = Launch(back.RelaunchSchedule, 2);
            Assert.Equal((byte)1, c2b.Rung);
            Assert.Null(c2b.Circling);
            Assert.Equal(8298.90, c2b.LaunchUT, 2);
            Assert.Equal(8461.28, c2b.LaunchUT + leg, 2);
            AssertLine(l => l.Contains("Route station ladder: ") && l.Contains(" cycle=2 due=6504.46 rung=1 ")
                && l.Contains(" launchUT=8298.90 "));
            Assert.False(RouteOrchestrator.ReconcileCursorClock(route, back, 7001.0));
            Assert.Equal((byte)1, route.LadderNextRung);
            Assert.Equal(8298.90, route.LadderNextUT, 2);
            AssertLine(l => l.Contains("Route ladder base: route ") && l.Contains(" base cycle=1 rung=1 laps=0 ut=6342.0")
                && l.Contains("next cycle=2 rung=1 laps=0 ut=8298.89"));
            DumpLinesForLane("lsd10");
        }

        // catches: LSD-7 (the stations out of step) reading another chain than the lane pins.
        // Station B 10 degrees ahead before the activation: the lock still reads it Match, no
        // start-station launch of the lookahead has B inside its tolerance, so the ship leaves
        // Station A at its first recorded place after the activation (4385.25) and circles two
        // laps until B is in place, docking at 8408.27.
        [Fact]
        public void LaneLsd7_StationsOutOfStep_CirclesTwoLapsFromTheFirstLaunch()
        {
            StationLadder.CirclingEnabledForTesting = null;
            F.Loaded f = F.Load();
            ShiftStationPhase(f, F.StationBPid, DegreesOfB(f, 10.0));
            Route route = FreshLaneRoute(f, 3960.0);
            CaptureAllLogs();
            GhostPlaybackLogic.LoopUnit unit = BuildUnit(f, route, 3960.0, out Mission backing);
            MissionRelaunchSchedule s = unit.RelaunchSchedule;
            Assert.True(s.IsStationLadder);
            double leg = route.RecordedDockUT - unit.SpanStartUT;
            LadderLaunch c0 = Launch(s, 0);
            Assert.Equal((byte)3, c0.Rung);
            Assert.Equal(4385.25, c0.LaunchUT, 2);
            Assert.Equal(2L, c0.Circling.Laps);
            Assert.Equal(1930.32, c0.Circling.LapSeconds, 2);
            Assert.Equal(8408.27, c0.LaunchUT + leg + c0.Circling.Seconds, 2);
            LadderLaunch c1 = Launch(s, 1);
            Assert.Equal((byte)3, c1.Rung);
            Assert.Equal(10255.72, c1.LaunchUT, 2);
            Assert.NotNull(unit.StationApproach);
            Assert.Equal(StationApproachMode.LiveApproach, unit.StationApproach.Mode);
            Assert.True(unit.StationApproach.IsReanchored);
            Assert.False(RouteStationOrbitGate.TryGetHold(route, backing.Id, out _, out _, out _));
            AssertLine(l => l.Contains("station ladder schedule: ") && l.Contains(" coast=[none] "));
            AssertLine(l => l.Contains("station ladder schedule: ") && l.Contains(" biasD=54.18")
                && l.Contains(" firstCycle=0 firstLaunch=4385.25 firstRung=3 "));
            AssertLine(l => l.Contains("Route station ladder: ") && l.Contains(" cycle=0 due=3960.00 rung=3 ")
                && l.Contains(" launchUT=4385.25 from=scan"));

            // The lane saves and loads (focused on Station B) before the first launch: a tick
            // before it records no base but the announced launch, and the cold load (the session
            // pins gone) keeps it with its laps.
            Assert.False(RouteOrchestrator.ReconcileCursorClock(route, unit, 3970.0));
            Assert.False(route.HasLadderBase);
            Assert.True(route.HasLadderNext);
            Assert.Equal(0L, route.LadderNextCycle);
            StationLaunchCommitment.ResetForTesting();
            StationLockMemo.ResetForTesting();
            lines.Clear();
            ParsekLog.ResetRateLimitsForTesting();
            GhostPlaybackLogic.LoopUnit loaded = BuildUnit(f, route, 3975.0, out _);
            LadderLaunch l0 = Launch(loaded.RelaunchSchedule, 0);
            Assert.Equal((byte)3, l0.Rung);
            Assert.Equal(4385.25, l0.LaunchUT, 2);
            Assert.True(LadderCircling.Same(c0.Circling, l0.Circling));
            Assert.Equal(LadderLaunchSource.Commitment, l0.Source);
            AssertLine(l => l.Contains("station ladder schedule: ") && l.Contains(" biasD=54.18")
                && l.Contains(" floor=3960.00 ") && l.Contains(" base=[none] firstCycle=0 firstLaunch=4385.25 firstRung=3 "));
            Assert.False(RouteOrchestrator.ReconcileCursorClock(route, loaded, 4400.0));
            Assert.Equal((byte)3, route.LadderBaseRung);
            DumpLinesForLane("lsd7");
        }

        // The recorded ship's own vessel snapshots, and its thruster as KSP ships it (RCSBlock.v2:
        // MonoPropellant, 240 s). The caller resets RouteCirclingFuel.
        internal static void LoadShipsThatBurnRcsFuel(F.Loaded f)
        {
            RouteCirclingFuel.DensityForTesting = name =>
                name == "MonoPropellant" ? 0.004 : name == "Ore" ? 0.01 : name == "SolidFuel" ? 0.0075
                : name == "ElectricCharge" ? 0.0 : 0.005;
            RouteCirclingFuel.EngineForTesting = module =>
            {
                Assert.Equal("RCSBlock.v2", module.PartName);
                var engine = new RouteCirclingFuel.EngineFacts { VacuumIsp = 240.0, Thrust = 1.0 };
                engine.Propellants.Add(new RouteCirclingFuel.EnginePropellant { Name = "MonoPropellant", Ratio = 1.0, Density = 0.004 });
                return engine;
            };
            string sidecars = Path.Combine(FixtureCorpus.HarnessSavesRoot(), "bdock-redock-transfer-recorded", "Parsek", "Recordings");
            foreach (Recording rec in f.Committed)
                if (SnapshotSidecarCodec.TryLoad(Path.Combine(sidecars, rec.RecordingId + "_vessel.craft"), out ConfigNode craft, out _))
                    rec.VesselSnapshot = craft;
        }

        // What Station A pays for LSD-7's two laps, with the ship's thruster as KSP ships it
        // (RCSBlock.v2: MonoPropellant, 240 s): the number the lane reads back on Station A.
        [Fact]
        public void LaneLsd7_StationAPaysForTheTwoLaps()
        {
            StationLadder.CirclingEnabledForTesting = null;
            try
            {
                F.Loaded f = F.Load();
                LoadShipsThatBurnRcsFuel(f);
                ShiftStationPhase(f, F.StationBPid, DegreesOfB(f, 10.0));
                Route route = FreshLaneRoute(f, 3960.0);
                CaptureAllLogs();
                GhostPlaybackLogic.LoopUnit unit = BuildUnit(f, route, 3960.0, out _);
                Dictionary<string, double> fuel = RouteCirclingFuel.ForRun(route, unit, 0);
                DumpLinesForLane("lsd7fuel");
                Assert.Equal(3.02, Assert.Single(fuel, kv => kv.Key == "MonoPropellant").Value, 2);
                AssertLine(l => l.Contains("CirclingFuel: route ") && l.Contains(" cycle=0 leg=out dv=17.78 mass=1.602t engines=4 "));
            }
            finally
            {
                RouteCirclingFuel.ResetForTesting();
            }
        }

        private static TwoBodyOrbit LiveOrbit(F.Loaded f, uint pid)
        {
            StationLiveOrbit o = f.Source.Live[pid];
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(o.Elements, o.BodyGravParameter, out TwoBodyOrbit t));
            return t;
        }

        private static GhostPlaybackLogic.SpanLoopFrame Clock(in GhostPlaybackLogic.LoopUnit unit, double ut)
            => GhostPlaybackLogic.ComputeSpanLoopFrame(
                ut, unit.PhaseAnchorUT, unit.SpanStartUT, unit.SpanEndUT, unit.CadenceSeconds,
                unit.RelaunchSchedule, unit.LoiterCuts, unit.ArrivalHoldSeconds, unit.ArrivalHoldAtUT,
                unit.ArrivalAlignPeriodSeconds, unit.LaunchBodyRotationPeriodSeconds, unit.LaunchHoldEngaged,
                unit.RecordedSoiExitUT, unit.ArrivalJointSecondaryPeriodSeconds,
                unit.ArrivalJointSecondaryToleranceSeconds, unit.ArrivalJointMaxWholeHoldPeriods);

        // catches: LSD-7's docking ship drawn against the live start station where it is instead
        // of where the recording had it (its first flight, 2026-12-20: `dock reached ...
        // ghostToStation=357806.76m`). The tug's approach sections are Relative to Station A's
        // piece, and the route's live-anchor bind draws them against the loaded live Station A
        // at now. On rung 4 the launch is on B's grid, so live A stands 162 s (30 degrees) behind
        // where the recording had it at the drawn UT, and the ship docks beside A's recorded
        // spot carried with A: about 357 km from B. Read 162.34 s ahead along A's own orbit
        // (StartStationPhase.LeadSeconds over the ladder's start-station bias), A stands where
        // the recording had it and the recorded offset ends at live B. The lane's own run circles
        // two laps with B 10 degrees ahead: the same reading, 53 s ahead at its later dock.
        [Theory]
        [InlineData(false, 30.0, 4385.29, 162.34, 357000.0, 358700.0)]
        [InlineData(true, 10.0, 8408.27, 53.0, 117800.0, 118000.0)]
        public void LaneLsd7_StartStationReadWhereTheRecordingHadIt_ShipDocksAtB(
            bool circles, double degrees, double dockUT, double leadSeconds, double leastAsItWas, double mostAsItWas)
        {
            // The recorded A -> B offset at the dock, read off the unshifted save's rung-1 cycle 0:
            // live A is at its recorded phase on the loop clock, and live B stands where the
            // recording had it `skew` later (its -0.75 s destination error).
            F.Loaded rec = F.Load();
            Route recRoute = FreshLaneRoute(rec, 3960.0);
            GhostPlaybackLogic.LoopUnit recUnit = BuildUnit(rec, recRoute, 3960.0, out _);
            double recDock = Launch(recUnit.RelaunchSchedule, 0).LaunchUT + recRoute.RecordedDockUT - recUnit.SpanStartUT;
            // The destination error is the launch's stored leftover (what a timing-only lead skew
            // applied in full; the re-anchored plan's final stretch returns it to 0 at the dock).
            Assert.True(recUnit.RelaunchSchedule.TryGetStationLeftoverSeconds(0, out double recSkew));
            Assert.InRange(recSkew, -0.80, -0.70);
            Vector3d recordedOffset = LiveOrbit(rec, F.StationBPid).GetPositionAtUT(recDock - recSkew)
                - LiveOrbit(rec, F.StationAPid).GetPositionAtUT(recDock);
            StationLaunchCommitment.ResetForTesting();
            StationLockMemo.ResetForTesting();

            F.Loaded f = F.Load();
            StationLadder.CirclingEnabledForTesting = circles;
            ShiftStationPhase(f, F.StationBPid, DegreesOfB(f, degrees));
            Route route = FreshLaneRoute(f, 3960.0);
            GhostPlaybackLogic.LoopUnit unit = BuildUnit(f, route, 3960.0, out _);
            LoopStationApproachPlan plan = unit.StationApproach;
            Assert.NotNull(plan);
            Assert.Equal(StationApproachMode.LiveApproach, plan.Mode);
            Assert.True(plan.IsReanchored);
            LadderLaunch c0 = Launch(unit.RelaunchSchedule, 0);
            Assert.Equal((byte)(circles ? 3 : 4), c0.Rung);
            double dockLive = c0.LaunchUT + route.RecordedDockUT - unit.SpanStartUT + (c0.Circling?.Seconds ?? 0.0);
            Assert.Equal(dockUT, dockLive, 2);

            StartStationPhase phase = GhostPlaybackEngine.ResolveCarrierStartStationPhase(unit, plan.CarrierIndex);
            Assert.True(phase.IsSet);
            Assert.Equal(F.StationAPid, phase.Pid);
            Assert.Equal(1956.82, phase.PeriodSeconds, 2);
            double lead = phase.LeadSeconds(route.RecordedDockUT, dockLive);
            Assert.Equal(leadSeconds, lead, 1);
            // Only the carrier reads it.
            Assert.False(GhostPlaybackEngine.ResolveCarrierStartStationPhase(unit, plan.CarrierIndex + 1).IsSet);

            TwoBodyOrbit a = LiveOrbit(f, F.StationAPid);
            TwoBodyOrbit b = LiveOrbit(f, F.StationBPid);
            Vector3d liveB = b.GetPositionAtUT(dockLive);
            double asItWas = (a.GetPositionAtUT(dockLive) + recordedOffset - liveB).magnitude;
            double asRecorded = (a.GetPositionAtUT(dockLive + lead) + recordedOffset - liveB).magnitude;
            // Rung 4: the flight's 357806.76 m (its ghost and station are part positions, not the CoMs).
            Assert.InRange(asItWas, leastAsItWas, mostAsItWas);
            Assert.InRange(asRecorded, 0.0, 5.0);
        }

        // catches: the rung-1 docking ship drawn against live Station A while its lead clock is
        // skewed by B's destination error (LSD-10 / LSD-8: `ghostToStation=1662.52 m` at
        // leftover -0.75, about 0.75 s of orbital travel). On rung 1 live A is at its recorded
        // phase at the loop clock, so the start-station lead is the frame's skew. Read 1 s
        // before the re-anchored plan's meeting, where the lead stretch holds the whole skew
        // (the hand-over and final stretches then carry the ship onto live B).
        [Fact]
        public void LaneLsd10_Rung1_StartStationLeadIsTheApproachSkew()
        {
            F.Loaded f = F.Load();
            Route route = FreshLaneRoute(f, 3960.0);
            GhostPlaybackLogic.LoopUnit unit = BuildUnit(f, route, 3960.0, out _);
            LoopStationApproachPlan plan = unit.StationApproach;
            LadderLaunch c0 = Launch(unit.RelaunchSchedule, 0);
            Assert.Equal((byte)1, c0.Rung);
            double live = c0.LaunchUT + plan.MeetingUT - unit.SpanStartUT - 1.0;
            GhostPlaybackLogic.SpanLoopFrame clock = Clock(unit, live);
            Assert.True(clock.Resolved);
            LoopStationApproachFrame frame = GhostPlaybackEngine.ResolveStationApproachFrame(
                unit, plan.CarrierIndex, live, clock.LoopUT);
            Assert.True(frame.IsActive);
            Assert.InRange(frame.SkewSeconds, -0.80, -0.70);
            StartStationPhase phase = GhostPlaybackEngine.ResolveCarrierStartStationPhase(unit, plan.CarrierIndex);
            Assert.Equal(frame.SkewSeconds, phase.LeadSeconds(frame.PositionUT, live), 2);
            // Unskewed, the live station is where the recording had it.
            Assert.Equal(0.0, phase.LeadSeconds(clock.LoopUT, live), 2);
        }

        [Fact]
        public void StartStationPhase_LeadWrapsIntoHalfAPeriod_AndUnsetIsZero()
        {
            var p = new StartStationPhase(7u, -100.0, 1000.0);
            Assert.True(p.IsSet);
            Assert.Equal(50.0, p.LeadSeconds(550.0, 600.0), 9);
            Assert.Equal(-200.0, p.LeadSeconds(0.0, 300.0 + 1000.0 * 3), 9);
            Assert.Equal(500.0, p.LeadSeconds(400.0, 0.0), 9);
            Assert.Equal(-499.0, p.LeadSeconds(401.0, 0.0), 9);
            Assert.Equal(0.0, p.LeadSeconds(double.NaN, 0.0));
            Assert.False(default(StartStationPhase).IsSet);
            Assert.Equal(0.0, default(StartStationPhase).LeadSeconds(550.0, 600.0));
            Assert.False(new StartStationPhase(7u, 0.0, 0.0).IsSet);
            Assert.False(new StartStationPhase(7u, double.NaN, 1000.0).IsSet);
        }

        [Fact]
        public void StartStationPhase_RidesThePlacement_AndTheEngineStampClearsIt()
        {
            var state = new GhostPlaybackState();
            GhostPlaybackLogic.StampLoopTurnBack(state, null, 4000.0);
            state.startStationPhase = new StartStationPhase(F.StationAPid, -0.04, 1956.82);
            LoopTurnBack t = GhostPlaybackLogic.BeginLoopTurnBackPlacement(state, 633.9);
            Assert.Equal(F.StationAPid, t.StartStation.Pid);
            Assert.Equal(F.StationAPid, GhostPlaybackLogic.StateLoopTurnBack(state).StartStation.Pid);
            GhostPlaybackLogic.StampLoopTurnBack(state, null, 4001.0);
            Assert.False(state.startStationPhase.IsSet);
            Assert.False(GhostPlaybackLogic.BeginLoopTurnBackPlacement(state, 634.0).StartStation.IsSet);
        }

        // catches: the zone distance, far-watch follow and playback position read judging a
        // rung-4 carrier beside the live start station (357 km off on LSD-7) while its mesh
        // docks at B: the world-position read must carry the same start station as the draw,
        // with and without loop bodies.
        [Fact]
        public void StartStationPhase_RidesTheWorldPositionRead()
        {
            var state = new GhostPlaybackState();
            GhostPlaybackLogic.StampLoopTurnBack(state, null, 4000.0);
            state.startStationPhase = new StartStationPhase(F.StationAPid, -0.04, 1956.82);
            LoopTurnBack t = ParsekFlightGhostPositioner.WorldPositionLoopTurnBack(state, 633.9);
            Assert.Equal(F.StationAPid, t.StartStation.Pid);
            Assert.False(t.IsActive);
            GhostPlaybackLogic.StampLoopTurnBack(state, null, 4001.0);
            Assert.False(ParsekFlightGhostPositioner.WorldPositionLoopTurnBack(state, 634.0).StartStation.IsSet);
            Assert.False(ParsekFlightGhostPositioner.WorldPositionLoopTurnBack(null, 634.0).StartStation.IsSet);
        }

        // catches: LSD-8's two passes (rails warp, then one time jump of three whole Station A
        // laps from the same save) reading different chains. From a 4000 floor cycles 0 to 3
        // are rung 1 (4385.25 .. 10255.72); a jump that is not exactly three A laps leaves the
        // focused Station A behind by the difference, and up to a second of it moves every
        // launch by the same amount and keeps every rung.
        [Fact]
        public void LaneLsd8_WarpAndOneJump_SameCyclesAndRungs()
        {
            StationLadder.CirclingEnabledForTesting = null;
            F.Loaded f = F.Load();
            Route route = FreshLaneRoute(f, 4000.0);
            GhostPlaybackLogic.LoopUnit unit = BuildUnit(f, route, 4000.0, out _);
            MissionRelaunchSchedule s = unit.RelaunchSchedule;
            double[] launches = { 4385.25, 6342.08, 8298.90, 10255.72 };
            for (int c = 0; c < launches.Length; c++)
            {
                Assert.Equal(launches[c], Launch(s, c).LaunchUT, 2);
                Assert.Equal((byte)1, Launch(s, c).Rung);
            }
            Assert.Equal(1956.82, unit.CadenceSeconds, 2);
            Assert.Equal(5870.47, 3.0 * unit.CadenceSeconds, 2);
            foreach (double lag in new[] { -1.0, 1.0 })
            {
                F.Loaded g = F.Load();
                ShiftStationPhase(g, F.StationAPid, lag);
                StationLaunchCommitment.ResetForTesting();
                StationLockMemo.ResetForTesting();
                MissionRelaunchSchedule t = BuildUnit(g, FreshLaneRoute(g, 4000.0), 4000.0, out _).RelaunchSchedule;
                for (int c = 0; c < launches.Length; c++)
                {
                    Assert.Equal((byte)1, Launch(t, c).Rung);
                    Assert.InRange(Launch(t, c).LaunchUT - launches[c], -lag - 0.01, -lag + 0.01);
                }
            }
        }

        private void DumpLinesForLane(string name)
        {
            string dir = Environment.GetEnvironmentVariable("PARSEK_LANE_LINE_DUMP");
            if (string.IsNullOrEmpty(dir))
                return;
            System.IO.File.WriteAllLines(System.IO.Path.Combine(dir, name + ".txt"), lines);
        }

        // catches (lock plan R-4): a route A to B to C not timed to B, or its base derived from
        // the route's own cursor while a later stop still owes a cycle. The ladder times the
        // first leg (A to B); the consumed cursor is the smallest stop cursor (20), so the base
        // is the old clock's launch of cycle 21 (7666.57, passed at 8000.5) and stop 1's owed
        // runs stay in the chain.
        [Fact]
        public void ThreeStations_TimedToB_BaseFromTheSmallestStopCursor()
        {
            const uint StationCPid = 2710519999u;
            F.Loaded f = F.Load();
            Route route = Lsd6Route(f);
            route.Stops = new List<RouteStop>
            {
                new RouteStop { Endpoint = new RouteEndpoint { VesselPersistentId = F.StationBPid }, RecordedDockUT = F.FirstBDockUT },
                new RouteStop { Endpoint = new RouteEndpoint { VesselPersistentId = StationCPid }, RecordedDockUT = 900.0 },
            };
            StampLatticeCursors(route, 22);
            route.Stops[1].LastFiredCycleIndex = 20;
            Assert.Equal(20L, RouteLadderChain.ConsumedCursor(route));

            GhostPlaybackLogic.LoopUnit unit = BuildUnit(f, route, 8000.5, out Mission backing);
            Assert.Equal(F.StationBPid, backing.KnownTrip.DestinationFocus.StationPid);
            Assert.Equal(21L, backing.RouteLadderBase.Cycle);
            Assert.Equal(7666.57, backing.RouteLadderBase.LaunchUT, 6);
            Assert.True(unit.RelaunchSchedule.IsStationLadder);
            Assert.Equal(21L, unit.RelaunchSchedule.LadderFirstCycle);

            // The tick records no base past the smallest cursor + 1, so the owed cycle stays.
            Assert.False(RouteOrchestrator.ReconcileCursorClock(route, unit, 8000.5));
            Assert.Equal(21L, route.LadderBaseCycle);
        }
    }
}
