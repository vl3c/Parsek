using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Xunit;
using F = Parsek.Tests.RouteDestinationLockTests;
using G = Parsek.GhostPlaybackLogic;

namespace Parsek.Tests
{
    /// <summary>
    /// <see cref="LaunchTimings"/>: the active launch, a launch's time and the next launch are one
    /// answer on every kind of unit, and the one the span clock draws.
    /// </summary>
    [Collection("Sequential")]
    public class LaunchTimingsTests : IDisposable
    {
        public LaunchTimingsTests() => Reset();

        public void Dispose() => Reset();

        private static void Reset()
        {
            OptimizerRepeatPassSweepTests.Reset();
            StationLockMemo.ResetForTesting();
            StationLaunchCommitment.ResetForTesting();
            StationLoopCancel.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // The next launch after a launch is the one with the next number, it is up from its own time
        // (once its predecessor's cycle is over, when it leaves early), and the clock counts the same.
        private static void Agree(G.LoopUnit unit, long first, int launches)
        {
            LaunchTimings t = unit.Launches;
            Assert.False(t.TryGetActive(t.LaunchUT(first) - 1.0, out _));
            for (long n = first; n < first + launches; n++)
            {
                double at = t.LaunchUT(n), next = t.LaunchUT(n + 1);
                Assert.True(next > at);
                Assert.Equal(next, t.NextLaunchUT(at + 1.0), 6);
                double up = Math.Max(at, unit.PhaseAnchorUT + (unit.LaunchHoldEngaged ? n * unit.CadenceSeconds : 0.0)) + 1.0;
                Assert.True(t.TryGetActive(up, out long launch));
                Assert.Equal(n, launch);
                Assert.True(G.TryComputeUnitLoopUT(unit, up, out _, out long cycle));
                Assert.Equal(n, cycle);
            }
        }

        // catches: a reader that counts a ladder's launches from 0, which reads another launch.
        [Fact]
        public void AStationLadder_KeepsItsAbsoluteCycles_AndGivesTheActiveLaunchsWaits()
        {
            F.Loaded f = F.Load();
            Route route = RouteStationLadderFixtureTests.Lsd6Route(f);
            route.LastObservedLoopCycleIndex = 7; // a route already seven runs in, on its older clock
            foreach (RouteStop stop in route.Stops)
                stop.LastFiredCycleIndex = 7;
            route.BackingCadenceSeconds = 165.0;
            route.BackingPhaseAnchorUT = 4201.57;
            G.LoopUnit unit = Assert.Single(MissionLoopUnitBuilder.Build(
                new List<Mission> { RouteBackingMission.BuildMission(route, 4201.57) },
                new[] { f.Tree }, f.Committed, 30.0, f.Source).UnitsByOwner.Values);
            MissionRelaunchSchedule s = unit.RelaunchSchedule;
            Assert.True(s.IsStationLadder && s.LadderFirstCycle > 0);
            Assert.True(unit.Launches.IsListed);
            Assert.Equal(s.MinIntervalSeconds, unit.Launches.MinIntervalSeconds);
            Assert.Equal(s.MaxIntervalSeconds, unit.Launches.MaxIntervalSeconds);
            Assert.Equal(s.AllLaunchesWithinTolerance, unit.Launches.AllWithinTolerance);

            Agree(unit, s.LadderFirstCycle, 20);
            Assert.True(double.IsNaN(unit.Launches.LaunchUT(s.LadderFirstCycle - 1)));

            int timed = 0;
            for (long n = s.LadderFirstCycle; n < s.LadderFirstCycle + 20; n++)
            {
                bool expected = s.TryGetLaunchTiming(n, out LaunchTimingEntry entry);
                Assert.Equal(expected, unit.Launches.TryGetActiveTiming(
                    unit.Launches.LaunchUT(n) + 1.0, out long launch, out LaunchTimingEntry timing));
                Assert.Equal(n, launch);
                Assert.Same(entry.Inserts, timing.Inserts);
                timed += expected ? 1 : 0;
            }
            Assert.True(timed > 0);
        }

        // catches: the early departure of a held launch lost or taken off twice, and a moon launch put
        // on the even step.
        [Theory]
        [InlineData("dres-orbit-recorded", true, false)]
        [InlineData("minmus-duna-recorded", false, true)]
        public void TransferWindows_LeaveEarlyOrWithTheMoon(string fixture, bool held, bool moon)
        {
            G.LoopUnit unit = OrbitArrivalTurnFixtureTests.BuildUnit(fixture).Unit;
            Assert.Equal(held, unit.LaunchHoldEngaged);
            Assert.Equal(moon, unit.MoonLaunch != null);

            Agree(unit, 0, 12);
            LaunchTimings t = unit.Launches;
            Assert.Contains(Enumerable.Range(1, 12),
                n => Math.Abs(t.LaunchUT(n) - (unit.PhaseAnchorUT + n * unit.CadenceSeconds)) > 60.0);
            Assert.False(t.IsListed);
            Assert.True(double.IsNaN(t.MinIntervalSeconds) && double.IsNaN(t.LaunchUT(-1)));
            Assert.False(t.TryGetActiveTiming(t.LaunchUT(3) + 1.0, out _, out _));
            Assert.False(t.TryGetRecheckUT(0.0, out _, out _));
        }

        // A mission that overlaps itself launches on its own step; the span clock, which the scenes
        // with one copy read, still counts whole missions.
        [Fact]
        public void AnOverlappingUnit_NamesEveryCopysLaunch_WhileItsNumbersCountTheSpanClock()
        {
            var unit = new G.LoopUnit(0, new[] { 0 }, 100.0, 400.0, 300.0, 1000.0, 50.0);

            Assert.Equal(1050.0, unit.Launches.NextLaunchUT(1001.0));
            Assert.Equal(1300.0, unit.Launches.LaunchUT(1));
            Assert.True(unit.Launches.TryGetActive(1350.0, out long launch));
            Assert.Equal(1, launch);
            Agree(new G.LoopUnit(0, new[] { 0 }, 100.0, 400.0, 300.0, 1000.0), 0, 5);
        }

        // The countdown of a route whose station lines up with no launch searched so far.
        [Fact]
        public void AListWithNoLaunchYet_SaysWhenItLooksAgain()
        {
            LaunchTimings t = new ListedLaunches(StationPhaseBiasTests.StrictSchedule(8, 0.0));

            Assert.True(double.IsNaN(t.NextLaunchUT(0.0)));
            Assert.True(t.TryGetRecheckUT(0.0, out double recheck, out double searchedUntil));
            Assert.Equal(200.0, recheck, 9);
            Assert.Equal(900.0, searchedUntil, 9);
            Assert.True(double.IsNaN(t.LaunchUT(0)));
            Assert.Equal(1000.0, t.NextLaunchUT(500.0), 9);
            Assert.False(t.TryGetRecheckUT(500.0, out _, out _));
        }
    }
}
