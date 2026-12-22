using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.MapRender;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The lanes that prove the departure turn in the game (docs/dev/plans/plan-reaim-departure-restitch.md
    /// section 8) carry numbers of the loop unit: warp targets around the SOI exit, launch instants, the
    /// turn of a window. This class works each one out from the committed flight on the stock planets and
    /// holds the spec to it, and matches every pattern the spec requires against the line the code's own
    /// formatter prints, so a wrong number or pattern reds here instead of costing a flight.
    /// </summary>
    [Collection("Sequential")]
    public class DepartureTurnLaneSyncTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly List<string> lines = new List<string>();

        public DepartureTurnLaneSyncTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            ReaimPlaybackResolver.Shared.ResetForTesting();
            OrbitDepartureTurn.SwitchOffForTesting = false;
        }

        public void Dispose()
        {
            ReaimPlaybackResolver.Shared.ResetForTesting();
            OptimizerRepeatPassSweepTests.Reset();
            ParsekLog.ResetTestOverrides();
        }

        private static string ReadSpec(string name)
            => File.ReadAllText(Path.Combine(SyntheticRecordingTests.ProjectRoot, "harness", "scenarios", name)).Replace("\r\n", "\n");

        // The strings of a log contract list, TOML escapes undone.
        private static List<string> Patterns(string spec, string list)
        {
            string body = Regex.Match(spec, @"\n" + list + @"\s*=\s*\[\n(.*?)\n\]", RegexOptions.Singleline).Groups[1].Value;
            return Regex.Matches(body, @"(?m)^  ""((?:[^""\\]|\\.)*)"",?$").Cast<Match>()
                .Select(m => Regex.Replace(m.Groups[1].Value, @"\\(.)", "$1")).ToList();
        }

        private static GhostPlaybackLogic.LoopUnit Unit(string fixture, double loopAnchorUT, out Recording transfer)
        {
            OptimizerRepeatPassSweepTests.Reset();
            OptimizerRepeatPassSweepTests.LoadFixture(Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture));
            List<RecordingTree> trees = RecordingStore.CommittedTrees.ToList();
            List<Recording> committed = RecordingStore.CommittedRecordings.ToList();
            CommittedListOptimizer.PopulateLoopSyncParentIndices(committed);
            foreach (RecordingTree tree in trees)
            {
                var mission = new Mission("m-" + tree.Id, tree.Id, fixture)
                {
                    LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto, LoopIntervalSeconds = 0.0,
                };
                if (loopAnchorUT > 0.0)
                    mission.LoopAnchorUT = loopAnchorUT;
                if (MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(mission, trees, committed, 30.0,
                        new OrbitArrivalTurnFixtureTests.RotatingStockBodies(), TransitedBodyRotationMode.Loose, false,
                        out GhostPlaybackLogic.LoopUnit unit) && unit.IsReaim)
                {
                    transfer = committed[unit.TransferMemberIndex];
                    return unit;
                }
            }
            throw new Xunit.Sdk.XunitException(fixture + ": no re-aimed unit");
        }

        // Builds one window and returns the engaged line the resolver wrote for it.
        private string EngagedLine(GhostPlaybackLogic.LoopUnit unit, Recording transfer, long window, out double launchUT)
        {
            Assert.True(ReaimPlaybackResolver.Shared.TryGetWindowDecision(
                unit.ResolveReaimMemberKey(transfer.RecordingId, transfer.OrbitSegments), transfer.OrbitSegments,
                unit.ReaimPlan.Value, unit.ReaimSchedule.Value, window, out _));
            launchUT = unit.PhaseAnchorUT + window * unit.CadenceSeconds
                - GhostPlaybackLogic.ComputePerLoopLaunchAdvanceSeconds(unit.PhaseAnchorUT, unit.SpanStartUT,
                    window, unit.CadenceSeconds, unit.LaunchBodyRotationPeriodSeconds, unit.ArrivalTurnSource);
            return Assert.Single(lines, l => l.Contains("departure turn engaged member=" + transfer.RecordingId
                + " window=" + window.ToString(IC) + " "));
        }

        // edge: the lane holds the ghost over the SOI edge with its own warp steps and reads the crossing.
        // A lane whose loop anchor is not the fixture's default names it (its header's).
        [Theory]
        [InlineData("V10-dres-loop-arrival.toml", "dres-orbit-recorded", 0.0, 1, true)]
        [InlineData("V12A-eeloo-loop-arrival.toml", "eeloo-orbit-recorded", 0.0, 1, true)]
        [InlineData("V3L-eve3-landing-loop.toml", "eve3-landing-stock", 149661400.0, 2, true)]
        [InlineData("V3L2-duna-landing-loop.toml", "duna-direct-landing-recorded", 0.0, 2, false)]
        [InlineData("V2-loop-arrival-dwell.toml", "duna-direct-recorded", 0.0, 1, false)]
        [InlineData("V3R-flight-arrival-reaim.toml", "duna-direct-recorded", 0.0, 1, false)]
        public void TheLanesNumbersAndPatterns_AreTheLoopUnits(
            string specName, string fixture, double loopAnchorUT, int windows, bool edge)
        {
            string spec = ReadSpec(specName);
            Assert.Contains("fixtures/saves/" + fixture + "\"", spec);
            List<string> required = Patterns(spec, "required"), forbidden = Patterns(spec, "forbidden");
            using (new StockReaimBodies())
            {
                GhostPlaybackLogic.LoopUnit unit = Unit(fixture, loopAnchorUT, out Recording transfer);
                List<string> engaged = required.Where(p => p.StartsWith("departure turn engaged ", StringComparison.Ordinal)).ToList();
                Assert.Equal(windows, engaged.Count);
                double launch0 = double.NaN;
                for (int w = 0; w < windows; w++)
                {
                    string line = EngagedLine(unit, transfer, w, out double launchUT);
                    Assert.True(Regex.IsMatch(line, engaged[w]), line + "\n" + engaged[w]);
                    if (w == 0)
                        launch0 = launchUT;
                }
                foreach (string p in required.Where(p => p.Contains(" relaunchUt=")))
                {
                    string line = "startloopplayback initiated: mission='m' tree=t relaunchUt=" + launch0.ToString("R", IC) + " nowUt=1";
                    Assert.True(Regex.IsMatch(line, p), line + "\n" + p);
                }
                if (edge)
                {
                    Assert.Contains(required, p => p.Contains(" relaunchUt="));
                    double exitUT = unit.ReaimSchedule.Value.DepartureUTForWindow(0);
                    List<Match> warps = Regex.Matches(spec, @"\n  \{ cmd = ""(WarpToUT|TimeJump)"", +args = \{ ut = ""([0-9.]+)""(?:, maxRate = ""([0-9]+)"")?")
                        .Cast<Match>().ToList();
                    int across = warps.FindIndex(m => double.Parse(m.Groups[2].Value, IC) > exitUT);
                    Assert.Equal("1", warps[across].Groups[3].Value);
                    Assert.InRange(double.Parse(warps[across].Groups[2].Value, IC) - exitUT, 45.0, 75.0);
                    Assert.InRange(exitUT - double.Parse(warps[across - 1].Groups[2].Value, IC), 45.0, 75.0);
                }
            }

            List<string> seam = required.Where(p => p.StartsWith("seam-crossing ", StringComparison.Ordinal)).ToList();
            if (seam.Count > 0)
            {
                Assert.Equal(2, seam.Count);
                Assert.Matches(seam[0], Crossing(SeamCrossingTracker.VerdictClean, null, 0.0003));
                Assert.DoesNotMatch(seam[0], Crossing(SeamCrossingTracker.VerdictJump, null, 1.0001));
                string no = Assert.Single(forbidden, p => p.Contains("verdict="));
                Assert.DoesNotMatch(no, Crossing(SeamCrossingTracker.VerdictClean, null, 0.0003));
                Assert.Matches(no, Crossing(SeamCrossingTracker.VerdictJump, null, 1.0001));
                Assert.Matches(no, Crossing(SeamCrossingTracker.VerdictUnmeasured, SeamCrossingTracker.WhyReaimed, double.NaN));
                Assert.Matches(seam[1], OneCleanCrossingCensus());
            }
            Assert.Equal(edge || specName.StartsWith("V2-", StringComparison.Ordinal), seam.Count > 0);
            string declined = Assert.Single(forbidden, p => p.Contains("departure turn declined"));
            Assert.Contains("member=", declined);
            Assert.DoesNotContain(required, p => Regex.IsMatch(p, @"departure turn declined"));
        }

        private static string Crossing(string verdict, string why, double ratio)
            => SeamCrossingTracker.FormatCrossing(new SeamCrossingTracker.Crossing
            {
                Pid = 4123456789, RecId = "bc4a3a6d361549d2a7cdd9d4eb5574c1", Cycle = "u0", FromBody = "Kerbin", ToBody = "Sun",
                Verdict = verdict, Why = why, GapMeters = ratio * 84159286.0, SoiBody = "Kerbin", SoiMeters = 84159286.0,
                Ratio = ratio, Tolerance = SeamCrossingTracker.CleanRatio, RecordedUT = 8490936.2, Shift = 22785807.8,
                AtRecordedSeam = false, Reaimed = true,
            });

        // The census line a tracker prints after a re-aimed ghost held at the edge steps onto its Sun leg.
        private static string OneCleanCrossingCensus()
        {
            var kerbin = new OrbitSegment { bodyName = "Kerbin", startUT = 0, endUT = 1000, epoch = 10, semiMajorAxis = -1e6 };
            var sun = new OrbitSegment { bodyName = "Sun", startUT = 1000, endUT = 9000, epoch = 20, semiMajorAxis = 1e10 };
            var tracker = new SeamCrossingTracker(new NoGap());
            var found = new List<SeamCrossingTracker.Crossing>();
            for (int i = 0; i < 6; i++)
            {
                // Three frames of waiting (the clock stands at the exit, live time runs), then the leg.
                bool gone = i >= 3;
                double head = gone ? 1000.0 + (i - 3) * 0.02 : 1000.0, live = 5000.0 + i * 0.02;
                OrbitSegment conic = gone ? sun : kerbin;
                OrbitSegment seed = conic;
                conic.epoch += live - head;
                tracker.Observe(new SeamCrossingTracker.Sample
                {
                    Pid = 7, RecId = "r", Cycle = "u0", HeadUT = head, Shift = live - head, Conic = conic, Seed = seed,
                    OnConic = true, Reaimed = true, Segments = new[] { kerbin, sun },
                }, found);
            }
            Assert.Equal(SeamCrossingTracker.VerdictClean, Assert.Single(found).Verdict);
            return tracker.FormatCensus();
        }

        private sealed class NoGap : SeamCrossingTracker.IGeometry
        {
            public bool TryGapMeters(OrbitSegment oldConic, double oldReadUT, OrbitSegment newConic, double newReadUT,
                double liveUT, out double meters) { meters = 25000.0; return true; }
            public double SoiRadius(string bodyName) => bodyName == "Kerbin" ? 84159286.0 : double.PositiveInfinity;
            public double PhaseLockAllowance(string bodyName, double shift) => 0.0;
            public bool TryNextRecording(string recId, out string nextRecId, out IReadOnlyList<OrbitSegment> legs)
            { nextRecId = null; legs = null; return false; }
        }
    }
}
