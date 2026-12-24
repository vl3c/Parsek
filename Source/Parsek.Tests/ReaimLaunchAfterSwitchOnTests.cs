using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.Reaim;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// The first copy of a re-aimed loop lifts off after the loop was switched on (todo
    /// REAIM-LAUNCH-BEFORE-LOOP-ANCHOR), over every re-aimed unit the committed fixtures build, through
    /// the real builder and the resolver's real windows; the run a loop from before the rule finishes is
    /// still timed as it was started.
    /// </summary>
    [Collection("Sequential")]
    public class ReaimLaunchAfterSwitchOnTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;

        public ReaimLaunchAfterSwitchOnTests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = true;
            ReaimPlaybackResolver.Shared.ResetForTesting();
            OptimizerRepeatPassSweepTests.Reset();
        }

        public void Dispose()
        {
            ReaimPlaybackResolver.Shared.ResetForTesting();
            OptimizerRepeatPassSweepTests.Reset();
            MissionLoopUnitBuilder.SuppressLogging = false;
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
        }

        private static bool TryUnit(RecordingTree tree, List<RecordingTree> trees, List<Recording> committed,
            double anchorUT, bool switchedOnNow, out GhostPlaybackLogic.LoopUnit unit)
        {
            var mission = new Mission("m-" + tree.Id, tree.Id, "m")
            {
                LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto, LoopIntervalSeconds = 0.0,
                LoopAnchorUT = anchorUT, LoopTrueWindowsFromUT = anchorUT,
            };
            var bodies = new OrbitArrivalTurnFixtureTests.RotatingStockBodies(gameYears: true);
            return (switchedOnNow
                ? MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(
                    mission, trees, committed, 30.0, bodies, TransitedBodyRotationMode.Loose, false, out unit)
                : MissionLoopUnitBuilder.TryBuildEarlierLoopUnitForTesting(
                    mission, trees, committed, 30.0, bodies, TransitedBodyRotationMode.Loose, false, out unit))
                && unit.IsReaim;
        }

        // Anchors over two cycles, and close around the launches themselves, where the gap is.
        private static List<double> Anchors(GhostPlaybackLogic.LoopUnit unit)
        {
            var list = new List<double>();
            for (int i = 0; i < 24; i++)
                list.Add(unit.SpanEndUT + (i + 0.5) / 24.0 * 2.0 * unit.CadenceSeconds);
            double launch = unit.PhaseAnchorUT, lead = unit.ReaimSchedule.Value.FirstDepartureUT - launch;
            foreach (double off in new[] { -40000.0, -30000.0, -20000.0, -1.0, 1.0, 6000.0, lead / 2.0, lead - 1.0, lead + 1.0 })
                list.Add(launch + unit.CadenceSeconds + off);
            return list;
        }

        // Every third save a case: all of them in one test take over 10 s.
        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        public void EveryCommittedReaimLoop_SwitchedOnAtAnyTime_LaunchesItsFirstCopyAfterThat(int third)
        {
            var bad = new List<string>();
            int units = 0, early = 0;
            using (new StockReaimBodies())
                foreach (string fx in FixtureCorpus.FixturesWithTrees().Where((_, i) => i % 3 == third))
                {
                    OptimizerRepeatPassSweepTests.Reset();
                    OptimizerRepeatPassSweepTests.LoadFixture(Path.Combine(FixtureCorpus.HarnessSavesRoot(), fx));
                    CommittedListOptimizer.RunOptimizationPass();
                    List<RecordingTree> trees = RecordingStore.CommittedTrees.ToList();
                    List<Recording> committed = RecordingStore.CommittedRecordings.ToList();
                    CommittedListOptimizer.PopulateLoopSyncParentIndices(committed);
                    foreach (RecordingTree tree in trees)
                    {
                        if (!TryUnit(tree, trees, committed, 1.0, false, out GhostPlaybackLogic.LoopUnit probe))
                            continue;
                        units++;
                        double day = Math.Abs(new OrbitArrivalTurnFixtureTests.RotatingStockBodies().RotationPeriod(probe.ReaimPlan.Value.LaunchBody));
                        double synodic = probe.ReaimSchedule.Value.SynodicPeriodSeconds;
                        List<double> anchors = Anchors(probe);
                        int before = 0, moved = 0;
                        double worst = 0.0;
                        foreach (double anchor in anchors)
                        {
                            Assert.True(TryUnit(tree, trees, committed, anchor, false, out GhostPlaybackLogic.LoopUnit old));
                            Assert.True(TryUnit(tree, trees, committed, anchor, true, out GhostPlaybackLogic.LoopUnit now));
                            double was = GhostPlaybackLogic.ComputeFirstLoopInstanceStartUT(old) - anchor;
                            double launch = GhostPlaybackLogic.ComputeFirstLoopInstanceStartUT(now);
                            if (was < 0.0) before++;
                            worst = Math.Min(worst, was);
                            if (now.PhaseAnchorUT > old.PhaseAnchorUT + 0.5 * synodic) moved++;
                            string row = fx + " " + tree.Id.Substring(0, 8) + " anchor=" + anchor.ToString("F0", IC)
                                + " launch-anchor=" + (launch - anchor).ToString("F1", IC);
                            if (launch < anchor)
                                bad.Add(row + " EARLY");
                            // Not a window later than it has to be: a flight from a moon stands up to one of
                            // its orbits (Minmus 1077311 s) off its window.
                            double slack = now.MoonLaunch != null ? now.MoonLaunch.MoonPeriodSeconds * 1.5 : 2.0 * day;
                            if (now.PhaseAnchorUT - synodic > anchor + slack)
                                bad.Add(row + " LATE by " + (now.PhaseAnchorUT - synodic - anchor).ToString("F0", IC));
                        }
                        early += before;
                        output.WriteLine(fx + " " + tree.Id.Substring(0, 8) + " lead="
                            + (probe.ReaimSchedule.Value.FirstDepartureUT - probe.PhaseAnchorUT).ToString("F0", IC)
                            + " synodic=" + synodic.ToString("F0", IC) + " anchors=" + anchors.Count.ToString(IC)
                            + " launchedBeforeAnchor(old rule)=" + before.ToString(IC) + " worst=" + worst.ToString("F0", IC)
                            + " aWindowLaterNow=" + moved.ToString(IC));
                    }
                }
            output.WriteLine("units=" + units.ToString(IC));
            Assert.True(units >= 7, units.ToString(IC));
            Assert.True(early > 0, "no anchor of the census falls in the gap");
            Assert.True(bad.Count == 0, bad.Count.ToString(IC) + " of them:\n" + string.Join("\n", bad.Take(60)));
        }

        // A lane switches its loop on a little after its save's own time and pins that loop's launches.
        // catches: a rule that moves a lane's first window, which would cost a flight to find out.
        [Fact]
        public void EveryCommittedReaimLoop_SwitchedOnAtItsSavesTime_KeepsItsFirstWindow()
        {
            int units = 0;
            foreach (string fx in FixtureCorpus.FixturesWithTrees())
            {
                OptimizerRepeatPassSweepTests.Reset();
                string dir = Path.Combine(FixtureCorpus.HarnessSavesRoot(), fx);
                OptimizerRepeatPassSweepTests.LoadFixture(dir);
                List<RecordingTree> trees = RecordingStore.CommittedTrees.ToList();
                List<Recording> committed = RecordingStore.CommittedRecordings.ToList();
                double saveUT = double.Parse(Regex.Match(File.ReadAllText(Path.Combine(dir, "persistent.sfs")),
                    @"FLIGHTSTATE\s*\{[^{]*?UT = ([\d.]+)").Groups[1].Value, IC);
                foreach (RecordingTree tree in trees)
                    foreach (double anchor in new[] { saveUT, saveUT + 600.0 })
                    {
                        if (!TryUnit(tree, trees, committed, anchor, false, out GhostPlaybackLogic.LoopUnit old))
                            continue;
                        units++;
                        // The committed solar-park loop has a descent trigger, built on the geometric time.
                        Assert.False(old.ReaimPlan.Value.ParkingKeepsRecordedFlightTime, fx);
                        Assert.True(TryUnit(tree, trees, committed, anchor, true, out GhostPlaybackLogic.LoopUnit now));
                        // A flight from a moon goes to one of that moon's orbits instead of the planet's window.
                        // A flight that starts in orbit has no pad, so it no longer waits for a whole day of the planet.
                        // One that leaves whole turns round the Sun out has windows of its own.
                        double off = now.ReaimPlan.Value.KeptLeg?.LeftOutSeconds > 0.0 ? now.ReaimSchedule.Value.SynodicPeriodSeconds
                            : now.MoonLaunch != null ? 1.5 * now.MoonLaunch.MoonPeriodSeconds
                            : now.ReaimPlan.Value.DepartureTurnInPlace ? 21549.425183 : 0.01;
                        Assert.True(Math.Abs(now.PhaseAnchorUT - old.PhaseAnchorUT) < off, fx + " "
                            + old.PhaseAnchorUT.ToString("R", IC) + " -> " + now.PhaseAnchorUT.ToString("R", IC));
                    }
            }
            Assert.True(units >= 40, units.ToString(IC));
        }
    }
}
