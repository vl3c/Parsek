using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Parsek.Reaim;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// A loop that ran before today's launch timing (owner ruling 2026-12-23): the run under way at the first
    /// load is finished on the clock it was started with, then every launch follows today's rules, over every
    /// flight between planets the committed fixtures hold and through the real builder.
    /// </summary>
    [Collection("Sequential")]
    public class LoopTimingHandOverTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private const double SwitchOnUT = 1.0;
        private readonly ITestOutputHelper output;
        // The bodies with their orbits: without them no window has a path of its own.
        private static LoopRules.LoopWorld world;

        public LoopTimingHandOverTests(ITestOutputHelper output)
        {
            world = LoopRules.LoopWorld.Stock();
            this.output = output;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = true;
            ReaimPlaybackResolver.Shared.ResetForTesting();
        }

        public void Dispose()
        {
            world.Dispose();
            KeptFirstLeg.FlyWholeStayForTesting = false;
            ReaimPlaybackResolver.Shared.ResetForTesting();
            OptimizerRepeatPassSweepTests.Reset();
            MissionLoopUnitBuilder.SuppressLogging = false;
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
        }

        // Written by the released 1.0.5 (tag v1.0.5) over these fixtures, each loop switched on at UT 1:
        // launch spacing, first launch's window start, whether launches leave early (hold) or on whole
        // Kerbin days, the wait before a landing, and whether the landing is timed on its own.
        private static readonly string[] ReleasedClocks =
        {
            "dres-orbit-recorded f0c17a69 22785806.612 31222080.681 hold 0.0 -",
            "duna-aerocapture-recorded 70723b19 19653075.767 24306580.051 days 2281.9 -",
            "duna-direct-landing-recorded d7c1c298 19653075.767 24306580.071 days 2281.9 -",
            "duna-direct-recorded ccb5e4af 19653075.767 24306580.071 days 0.0 -",
            "duna-ike-recorded ccb5e4af 19653075.767 24306580.071 days 2282.8 -",
            "duna-ike-recorded-career ccb5e4af 19653075.767 24306580.071 days 2282.8 -",
            "duna-ike-recorded-replay-scope ccb5e4af 19653075.767 24306580.071 days 2282.8 -",
            "duna-long-park-landing-recorded 5d738093 19653075.767 24306580.031 days 1185.2 -",
            "duna-one-recorded 1ccdb192 19653075.767 83600406.442 days 18054.9 -",
            "duna-park-recorded ced78481 39291394.500 2566923174.681 hold 17653.9 descent",
            "eeloo-orbit-recorded d4ce5c45 48883481.633 53969923.597 hold 0.0 -",
            "eve-gilly-recorded 16af6b5e 29374070.903 26506918.973 hold 79286.5 -",
            "eve-orbit-recorded 16af6b5e 29374070.903 26506918.973 hold 0.0 -",
            "eve3-landing-stock 2361705a 14696707.975 55991019.778 days 40171.1 -",
            "interbody-route-recorded 54c5efe5 19653075.767 62527107.387 days 0.0 -",
            "interbody-route-recorded 3daf0cff 19653075.767 83478760.405 days 0.0 descent",
            "jool-bop-recorded 6ec68e87 30272705.131 34378351.111 hold 219710.9 -",
            "jool-laythe-bop-recorded 6ec68e87 30272705.131 34378351.111 hold 0.0 -",
            "jool-laythe-recorded 6ec68e87 30272705.131 34378351.111 hold 32357.7 -",
            "jool-orbit-recorded 6ec68e87 30272705.131 34378351.111 hold 0.0 -",
            "jool-pol-recorded 6ec68e87 30272705.131 34378351.111 hold 391983.9 -",
            "jool-tour-recorded 6ec68e87 30272705.131 34378351.111 hold 32452.6 -",
            "jool-tylo-recorded 6ec68e87 30272705.131 34378351.111 hold 32764.3 -",
            "jool-vall-recorded 6ec68e87 30272705.131 34378351.111 hold 32452.6 -",
            "minmus-kpark-duna-recorded 3f264913 19653075.767 24950225.312 days 0.0 -",
            "moho-orbit-recorded da917056 2909172.400 3318637.778 days 0.0 -"
        };

        private sealed class Flight
        {
            internal string Name;
            internal RecordingTree Tree;
            internal List<RecordingTree> Trees;
            internal List<Recording> Committed;

            private Mission Loop(double timedFromUT) => new Mission("m-" + Tree.Id, Tree.Id, Name)
            {
                LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto, LoopIntervalSeconds = 0.0,
                LoopAnchorUT = SwitchOnUT, LoopTrueWindowsFromUT = timedFromUT,
            };

            internal bool TryEarlier(out GhostPlaybackLogic.LoopUnit unit, IBodyInfo bodies = null)
                => MissionLoopUnitBuilder.TryBuildEarlierLoopUnitForTesting(Loop(double.NaN), Trees, Committed, 30.0,
                    bodies ?? world.Bodies, TransitedBodyRotationMode.Loose, false, out unit) && unit.IsReaim;

            internal GhostPlaybackLogic.LoopUnit Timed(double fromUT)
            {
                Assert.True(MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(Loop(fromUT), Trees, Committed, 30.0,
                    world.Bodies, TransitedBodyRotationMode.Loose, false, out GhostPlaybackLogic.LoopUnit unit), Name);
                return unit;
            }
        }

        private static IEnumerable<Flight> Flights(string fixture)
        {
            OptimizerRepeatPassSweepTests.Reset();
            OptimizerRepeatPassSweepTests.LoadFixture(Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture));
            CommittedListOptimizer.PopulateLoopSyncParentIndices(RecordingStore.CommittedRecordings);
            List<RecordingTree> trees = RecordingStore.CommittedTrees.ToList();
            List<Recording> committed = RecordingStore.CommittedRecordings.ToList();
            return trees.Select(t => new Flight
                { Name = fixture + " " + t.Id.Substring(0, 8), Tree = t, Trees = trees, Committed = committed });
        }

        public static IEnumerable<object[]> ReleasedFixtures()
            => ReleasedClocks.Select(r => r.Split(' ')[0]).Distinct().Select(f => new object[] { f });

        // catches: a change to today's rules that reaches the frozen clock, and so cuts short or stretches
        // the run a player's 1.0.5 save has under way.
        [Theory]
        [MemberData(nameof(ReleasedFixtures))]
        public void TheEarlierClock_IsTheReleasedOne(string fixture)
        {
            var got = new List<string>();
            var pinned = new OrbitArrivalTurnFixtureTests.RotatingStockBodies(gameYears: true);
            foreach (Flight f in Flights(fixture))
                if (f.TryEarlier(out GhostPlaybackLogic.LoopUnit u, pinned))
                    got.Add(string.Join(" ", f.Name, u.CadenceSeconds.ToString("F3", IC), u.PhaseAnchorUT.ToString("F3", IC),
                        u.LaunchHoldEngaged ? "hold" : "days", u.ArrivalHoldSeconds.ToString("F1", IC),
                        u.HasDescentTrigger ? "descent" : "-"));
            Assert.Equal(string.Join("\n", ReleasedClocks.Where(r => r.StartsWith(fixture + " ", StringComparison.Ordinal))),
                string.Join("\n", got));
        }

        private static List<double> Launches(in GhostPlaybackLogic.LoopUnit unit, double fromUT, int count)
        {
            var list = new List<double>();
            for (double ut = fromUT; list.Count < count; ut = list[list.Count - 1] + 1.0)
                list.Add(GhostPlaybackLogic.NextLoopLaunchUT(unit, ut));
            return list;
        }

        private static GhostPlaybackLogic.LoopUnitSet SetOf(GhostPlaybackLogic.LoopUnit unit)
            => new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { unit.OwnerIndex, unit } },
                unit.MemberIndices.ToDictionary(i => i, i => unit.OwnerIndex));

        public static IEnumerable<object[]> ReleasedLaunches()
            => ReleasedFixtures().SelectMany(f => new[] { 0, 1, 6 }.Select(k => new[] { f[0], k }));

        // The save is first loaded at every part of the older clock: before its first launch, just before and
        // after a launch, along the run, at its end, along the wait after it, and years later.
        [Theory]
        [MemberData(nameof(ReleasedLaunches))]
        public void TheRunUnderWay_IsFinishedAsStarted_ThenTheTrueWindowsFollow_NoneTwiceAndNoneLost(string fixture, int k)
        {
            var bad = new List<string>();
            int handed = 0, finished = 0;
            foreach (Flight f in Flights(fixture))
            {
                if (!f.TryEarlier(out GhostPlaybackLogic.LoopUnit old))
                    continue;
                List<double> oldLaunches = Launches(old, old.SpanEndUT, 8);
                double cadence = old.CadenceSeconds, run = old.SpanEndUT - old.SpanStartUT;
                var loads = new List<double>();
                if (k == 0)
                    loads.AddRange(new[] { oldLaunches[0] - 5000.0, 0.5 * (old.SpanEndUT + oldLaunches[0]) });
                foreach (double at in new[] { -50.0, 50.0, 0.01 * run, 0.3 * run, 0.7 * run, 0.98 * run, 0.8 * cadence, cadence - 90000.0 })
                    loads.Add(oldLaunches[k] + at);
                foreach (double loadUT in loads.Where(l => l > old.SpanEndUT))
                {
                    string at = f.Name + " load=" + loadUT.ToString("F0", IC) + " (launch+"
                        + ((loadUT - oldLaunches[0]) / cadence).ToString("F3", IC) + " cadences)";
                    GhostPlaybackLogic.LoopUnit unit = f.Timed(loadUT);
                    if (unit.EarlierRun == null)
                    {
                        GhostPlaybackLogic.TryComputeUnitLoopUT(old, loadUT, out double drawn, out _);
                        GhostPlaybackLogic.TryComputeUnitLoopUT(unit, loadUT, out double drawnNow, out _);
                        if (Math.Abs(GhostPlaybackLogic.NextLoopLaunchUT(unit, loadUT) - GhostPlaybackLogic.NextLoopLaunchUT(old, loadUT)) > 1.0
                            || Math.Abs(drawnNow - drawn) > 1.0)
                            bad.Add(at + " another clock and no hand-over");
                        continue;
                    }
                    handed++;
                    double untilUT = unit.EarlierRun.UntilUT;
                    GhostPlaybackLogic.LoopUnitSet set = SetOf(unit);
                    // To the run's end, and not a second of it on another clock.
                    if (GhostPlaybackLogic.TryGetRunUnderWay(old, loadUT, out _, out double endUT))
                    {
                        finished++;
                        if (Math.Abs(endUT - untilUT) > 0.01)
                            bad.Add(at + " run ends " + endUT.ToString("F1", IC) + " handed over at " + untilUT.ToString("F1", IC));
                    }
                    for (int i = 0; i <= 20 && untilUT > loadUT; i++)
                    {
                        double ut = loadUT + (untilUT - loadUT - 0.01) * i / 20.0;
                        bool wasShown = GhostPlaybackLogic.TryComputeUnitLoopUT(old, ut, out double was, out long wasCycle);
                        bool isShown = set.LiveAt(ut).TryGetUnitForMember(unit.OwnerIndex, out GhostPlaybackLogic.LoopUnit live)
                            & GhostPlaybackLogic.TryComputeUnitLoopUT(live, ut, out double now, out long cycle);
                        if (isShown != wasShown || (isShown && (now != was || cycle != wasCycle)))
                            bad.Add(at + " at " + ut.ToString("F0", IC) + " drawn at " + now.ToString("F1", IC) + " was " + was.ToString("F1", IC));
                    }
                    if (set.LiveAt(untilUT).TryGetUnitForMember(unit.OwnerIndex, out GhostPlaybackLogic.LoopUnit after)
                        && after.EarlierRun == null)
                        bad.Add(at + " still on the older clock at the end of its run");
                    // Every launch of this loop, one per window.
                    List<double> all = oldLaunches.Where(l => l <= untilUT - 1.0).ToList();
                    double last = all.Count == 0 ? double.NaN : all[all.Count - 1];
                    List<double> next = Launches(unit, untilUT, 4);
                    if (next[0] < untilUT)
                        bad.Add(at + " launches " + (untilUT - next[0]).ToString("F0", IC) + " s before the run ended");
                    double synodic = old.ReaimSchedule.Value.SynodicPeriodSeconds;
                    double gap = next[0] - (double.IsNaN(last) ? loadUT : last);
                    if (!double.IsNaN(last) && gap < 0.5 * synodic)
                        bad.Add(at + " one window flown twice, " + gap.ToString("F0", IC) + " s apart");
                    if (gap > 1.6 * Math.Max(unit.CadenceSeconds, cadence))
                        bad.Add(at + " a window lost, " + (gap / synodic).ToString("F2", IC) + " synodic periods without a launch");
                    // The countdown names the launch that is flown next.
                    double named = GhostPlaybackLogic.NextLoopLaunchUT(unit, loadUT);
                    double expected = oldLaunches.Where(l => l > loadUT && l < untilUT).DefaultIfEmpty(next[0]).First();
                    if (Math.Abs(named - expected) > 0.01)
                        bad.Add(at + " counts down to " + named.ToString("F0", IC) + " not " + expected.ToString("F0", IC));
                }
            }
            output.WriteLine(fixture + " launch " + k.ToString(IC) + " handed over " + handed.ToString(IC) + ", with a run under way " + finished.ToString(IC));
            Assert.True(bad.Count == 0, bad.Count.ToString(IC) + ":\n" + string.Join("\n", bad.Take(40)));
        }

        // catches: two clocks on one lattice taken for one timing. duna-park's window turns to the planet and so
        // leaves 40 minutes after the untimed one: 100 s after that launch the ship would go back to the pad.
        [Fact]
        public void ARunUnderWay_DoesNotStartOver_WhereBothClocksShareTheirWindows()
        {
            KeptFirstLeg.FlyWholeStayForTesting = true; // without the turn left out of its wait both fly every second window
            Flight f = Flights("duna-park-recorded").Single(x => x.TryEarlier(out _));
            Assert.True(f.TryEarlier(out GhostPlaybackLogic.LoopUnit old));
            double launch = Launches(old, old.SpanEndUT, 1)[0];
            GhostPlaybackLogic.LoopUnit unit = f.Timed(launch + 100.0);
            Assert.Equal(old.CadenceSeconds, unit.CadenceSeconds, 0);
            Assert.NotNull(unit.EarlierRun);
            Assert.True(SetOf(unit).LiveAt(launch + 100.0).TryGetUnitForMember(unit.OwnerIndex, out GhostPlaybackLogic.LoopUnit live));
            Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(live, launch + 100.0, out double drawn, out _));
            Assert.Equal(old.SpanStartUT + 100.0, drawn, 1);
        }
    }
}
