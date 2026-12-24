using System;
using System.Collections.Generic;
using System.IO;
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
                // Played to the end when it says, waits and cuts counted: the clock is there then.
                Assert.True(G.TryComputeUnitLoopUT(unit, t.EndUT(n) - 0.5, out double nearEnd, out cycle));
                Assert.Equal(n, cycle);
                Assert.Equal(unit.SpanEndUT - 0.5, nearEnd, 3);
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
            Assert.Same(s, unit.Launches.StationLadder);
            Assert.False(unit.Launches.EvenlySpaced);
            Assert.True(unit.Launches.TryGetGaps(out double typical, out double longest));
            Assert.Equal((s.AverageIntervalSeconds, s.MaxIntervalSeconds), (typical, longest));
            Assert.Equal(MissionRelaunchSchedule.StayCuts.RefusalLadder, unit.Launches.RefuseStayCuts(
                new[] { new G.LoopCut { StartUT = unit.SpanEndUT - 10.0, LengthSeconds = 1.0 } }, 0));

            Agree(unit, s.LadderFirstCycle, 20);
            Assert.True(double.IsNaN(unit.Launches.LaunchUT(s.LadderFirstCycle - 1)));
            Assert.True(double.IsNaN(unit.Launches.EndUT(s.LadderFirstCycle - 1)));
            Assert.Equal(s.TryGetLadderStartStation(out uint pid, out double bias, out double period),
                unit.Launches.TryGetStartStation(out uint startPid, out double startBias, out double startPeriod));
            Assert.Equal((pid, bias, period), (startPid, startBias, startPeriod));

            int timed = 0, asRecorded = 0;
            for (long n = s.LadderFirstCycle; n < s.LadderFirstCycle + 20; n++)
            {
                bool expected = s.TryGetLaunchTiming(n, out LaunchTimingEntry entry);
                Assert.Equal(expected, unit.Launches.TryGetActiveTiming(
                    unit.Launches.LaunchUT(n) + 1.0, out long launch, out LaunchTimingEntry timing));
                Assert.Equal(n, launch);
                Assert.Same(entry.Inserts, timing.Inserts);
                timed += expected ? 1 : 0;

                // The station error is this launch's own, and the planet has turned on by its waits.
                double at = unit.Launches.LaunchUT(n), end = unit.Launches.EndUT(n) - 1.0;
                Assert.Equal(s.TryGetStationLeftoverSeconds(n, out double leftover),
                    unit.Launches.TryGetActiveStationLeftover(at + 1.0, false, out launch, out double got));
                Assert.Equal(n, launch);
                Assert.Equal(leftover, got);
                double waited = end + 1.0 - at - (unit.SpanEndUT - unit.SpanStartUT);
                Assert.Equal(waited, unit.Launches.PlanetTurnSeconds(end, unit.SpanEndUT - 1.0, false), 6);

                // When it reaches a recorded time is what the clock says, whatever it waited before it.
                double middle = (unit.SpanStartUT + unit.SpanEndUT) / 2.0;
                foreach (double recorded in new[] { unit.SpanStartUT, middle, unit.SpanEndUT })
                {
                    Assert.True(unit.Launches.TryGetEventUT(n, recorded, out double live));
                    Assert.True(G.TryComputeUnitLoopUT(unit, live + 1e-3, out double played, out _));
                    Assert.InRange(played, recorded - 0.01, recorded + 0.01);
                }
                Assert.Equal(waited, unit.Launches.NextExtraSeconds(at - 1.0), 6);
                Assert.True(s.TryGetLadderLaunch(n, out LadderLaunch ladder));
                Assert.Equal(ladder.Circling != null, unit.Launches.TryGetCircling(n, false, out LadderCircling circling, out _));
                Assert.Same(ladder.Circling, circling);
                Assert.Equal(ladder.CirclingBack != null, unit.Launches.TryGetCircling(n, true, out circling, out _));
                Assert.Same(ladder.CirclingBack, circling);
                if (s.LaunchRetimesCoast(n))
                    continue;
                // Flown as recorded: only a ship drawn beside the clock is off, by that much.
                asRecorded++;
                double loopUT = unit.SpanEndUT - 1.0;
                Assert.Equal(0.0, unit.Launches.PlanetTurnSeconds(end, loopUT - 90.0, false));
                Assert.Equal(90.0, unit.Launches.PlanetTurnSeconds(end, loopUT - 90.0, true), 6);
            }
            Assert.True(timed > 0);
            Assert.Equal(20, timed + asRecorded);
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
            Assert.False(t.IsListed || t.EvenlySpaced);
            Assert.Null(t.StationLadder);
            Assert.Null(t.RefuseStayCuts(new G.LoopCut[0], 0));
            Assert.True(t.TryGetGaps(out double typical, out double longest));
            Assert.Equal((unit.CadenceSeconds, unit.CadenceSeconds), (typical, longest));
            Assert.True(double.IsNaN(t.MinIntervalSeconds) && double.IsNaN(t.LaunchUT(-1)));
            Assert.False(t.TryGetActiveTiming(t.LaunchUT(3) + 1.0, out _, out _));
            Assert.False(t.TryGetRecheckUT(0.0, out _, out _));
            Assert.True(double.IsNaN(t.EndUT(-1)));
            Assert.False(t.TryGetActiveStationLeftover(t.LaunchUT(3) + 1.0, false, out _, out _));
            Assert.False(t.TryGetStartStation(out _, out _, out _));
            Assert.Equal(0.0, t.PlanetTurnSeconds(t.LaunchUT(3) + 1.0, unit.SpanStartUT, true));
            Assert.False(t.TryGetEventUT(3, unit.SpanEndUT, out _));
            Assert.Equal(0.0, t.NextExtraSeconds(t.LaunchUT(3)));
            Assert.False(t.TryGetCircling(3, false, out _, out _) || t.TryGetCircling(3, true, out _, out _));
        }

        // A mission that overlaps itself launches on its own step; the span clock, which the scenes
        // with one copy read, still counts whole missions.
        [Fact]
        public void AnOverlappingUnit_NamesEveryCopysLaunch_WhileItsNumbersCountTheSpanClock()
        {
            var unit = new G.LoopUnit(0, new[] { 0 }, 100.0, 400.0, 300.0, 1000.0, 50.0);

            Assert.True(unit.Launches.EvenlySpaced);
            Assert.True(unit.Launches.TryGetGaps(out double typical, out double longest));
            Assert.Equal((50.0, 50.0), (typical, longest));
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
            LaunchTimings t = new ListedLaunches(StationPhaseBiasTests.StrictSchedule(8, 0.0), 0.0, 100.0);

            Assert.True(double.IsNaN(t.NextLaunchUT(0.0)));
            Assert.True(t.TryGetRecheckUT(0.0, out double recheck, out double searchedUntil));
            Assert.Equal(200.0, recheck, 9);
            Assert.Equal(900.0, searchedUntil, 9);
            Assert.True(double.IsNaN(t.LaunchUT(0)));
            // Not a station ladder, so a recorded time is searched for on the clock.
            Assert.False(t.TryGetEventUT(0, 50.0, out _));
            Assert.Equal(0.0, t.NextExtraSeconds(500.0));
            Assert.Equal(1000.0, t.NextLaunchUT(500.0), 9);
            Assert.False(t.TryGetRecheckUT(500.0, out _, out _));
            Assert.Null(t.StationLadder);
        }

        // catches: a gap told for a list that found no launch or only one (the average is then a guess
        // the schedule makes for its own spacing).
        [Fact]
        public void AListWithFewerThanTwoLaunches_KnowsNoGap()
        {
            LaunchTimings t = new ListedLaunches(StationPhaseBiasTests.StrictSchedule(8, 0.0), 0.0, 100.0);
            Assert.False(t.TryGetGaps(out _, out _));
        }

        // The arrival a route shows is its next launch, its run length and what that launch adds or
        // leaves out. catches: the laps of a list that is no station ladder left out of it (the shown
        // arrival was hours off), and the docked time left out counted twice.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AListWithLaps_NextExtraIsWhatTheNextLaunchPlaysLonger(bool withStayCut)
        {
            const double start = 0.0, end = 2000.0, cut = 50.0;
            var knob = new PhasingKnobConfig
            {
                RunStartUT = 100.0, RunEndUT = 1350.0, PeriodSeconds = 250.0, RecordedRevs = 5,
                StaticCuts = new List<G.LoopCut>(), SpanSeconds = end - start,
                ShiftPeriods = new[] { 600.0 }, ShiftTolerances = new[] { 1.0 }, ShiftMin = -4, ShiftMax = 10,
            };
            var cuts = withStayCut ? new MissionRelaunchSchedule.StayCuts(
                new[] { new G.LoopCut { StartUT = 1500.0, LengthSeconds = cut } }, 0, end - start) : null;
            MissionRelaunchSchedule.StayCuts.MergeInto(knob, cuts);
            var s = new MissionRelaunchSchedule(0.0, 1000.0, new double[0], new double[0], 0.0,
                MissionPeriodicity.ScheduleLookaheadMultiples, 0.0, knob, stayCuts: cuts);
            Assert.Equal(withStayCut, s.CarriesStayCuts);
            double left = withStayCut ? cut : 0.0;
            LaunchTimings t = new ListedLaunches(s, start, end);

            var extras = new List<double>();
            for (long n = 0; n < 5; n++)
            {
                double extra = t.NextExtraSeconds(t.LaunchUT(n) - 1.0);
                Assert.Equal(t.EndUT(n) - t.LaunchUT(n), end - start - left + extra, 6);
                extras.Add(extra);
            }
            Assert.Equal(-1000.0, extras[0], 6); // four laps left out
            Assert.Equal(1000.0, extras[1], 6);  // four added
        }

        // The clock and the builder know a unit's launch list; everybody else asks unit.Launches.
        // catches: a reader that tells a listed launch from a stepped one itself, a chance to forget a
        // kind of launch.
        [Fact]
        public void OnlyTheClockAndTheBuilder_ReadAUnitsLaunchList()
        {
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek"));
            var readers = new List<string>();
            foreach (string path in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                string rel = path.Substring(root.Length + 1).Replace('\\', '/');
                if (rel.StartsWith("bin/") || rel.StartsWith("obj/") || rel.StartsWith("InGameTests/"))
                    continue;
                string raw = SourceTextCache.ReadAllText(path);
                if (raw.Contains(".RelaunchSchedule") && !rel.StartsWith("Missions/MissionLoopUnitBuilder.")
                    && SourceScanText.StripCSharpComments(raw).Contains(".RelaunchSchedule"))
                    readers.Add(rel);
            }
            Assert.Equal(new[] { "Ghost/GhostPlaybackLogic.UnitClock.cs" }, readers);
        }
    }
}
