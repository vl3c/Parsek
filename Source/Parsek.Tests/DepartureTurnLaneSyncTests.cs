using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.MapRender;
using Parsek.Reaim;
using Parsek.Tests.LoopRules;
using Xunit;
using Xunit.Abstractions;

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
        private readonly ITestOutputHelper output;
        private readonly List<string> lines = new List<string>();

        public DepartureTurnLaneSyncTests(ITestOutputHelper output)
        {
            this.output = output;
            ReaimPlaybackResolver.FoldPolicyForTesting = null;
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

        internal static string ReadSpec(string name)
            => File.ReadAllText(Path.Combine(SyntheticRecordingTests.ProjectRoot, "harness", "scenarios", name)).Replace("\r\n", "\n");

        // The strings of a log contract list, TOML escapes undone.
        internal static List<string> Patterns(string spec, string list)
        {
            string body = Regex.Match(spec, @"\n" + list + @"\s*=\s*\[\n(.*?)\n\]", RegexOptions.Singleline).Groups[1].Value;
            return Regex.Matches(body, @"(?m)^  ""((?:[^""\\]|\\.)*)"",?$").Cast<Match>()
                .Select(m => Regex.Replace(m.Groups[1].Value, @"\\(.)", "$1")).ToList();
        }

        // The loop as a lane switches it on. earlierRules: the clock a loop from before 1.0.6 had. bodies: none is a
        // table of the bodies without their orbits, on which every window keeps its even step; the game's own
        // (LoopWorld) is what a lane flies. rules107FromUT: when a loop from before 1.0.7 was loaded in it.
        internal static GhostPlaybackLogic.LoopUnit Unit(string fixture, double loopAnchorUT, out Recording transfer,
            Action<Recording> edit = null, bool earlierRules = false, double timedFromUT = double.NaN,
            IBodyInfo bodies = null, double rules107FromUT = double.NaN)
        {
            OptimizerRepeatPassSweepTests.Reset();
            OptimizerRepeatPassSweepTests.LoadFixture(Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture));
            // The game loads the save through the optimizer: a flight it cuts plays its transfer from a new
            // row with a new id, so a pin on the stored id never matches in a flight.
            CommittedListOptimizer.RunOptimizationPass();
            List<RecordingTree> trees = RecordingStore.CommittedTrees.ToList();
            List<Recording> committed = RecordingStore.CommittedRecordings.ToList();
            if (edit != null)
                committed.ForEach(edit);
            CommittedListOptimizer.PopulateLoopSyncParentIndices(committed);
            foreach (RecordingTree tree in trees)
            {
                var mission = new Mission("m-" + tree.Id, tree.Id, fixture)
                {
                    LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto, LoopIntervalSeconds = 0.0,
                };
                mission.LoopTrueWindowsFromUT = mission.LoopAnchorUT = Math.Max(1.0, loopAnchorUT);
                if (!double.IsNaN(timedFromUT))
                    mission.LoopTrueWindowsFromUT = timedFromUT;
                mission.LoopRules107FromUT = rules107FromUT;
                bodies = bodies ?? new OrbitArrivalTurnFixtureTests.RotatingStockBodies(gameYears: true);
                GhostPlaybackLogic.LoopUnit unit;
                if ((earlierRules
                        ? MissionLoopUnitBuilder.TryBuildEarlierLoopUnitForTesting(
                            mission, trees, committed, 30.0, bodies, TransitedBodyRotationMode.Loose, false, out unit)
                        : MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(
                            mission, trees, committed, 30.0, bodies, TransitedBodyRotationMode.Loose, false, out unit))
                    && unit.IsReaim)
                {
                    transfer = committed[unit.TransferMemberIndex];
                    return unit;
                }
            }
            throw new Xunit.Sdk.XunitException(fixture + ": no re-aimed unit");
        }

        private static bool SwitchesTheLoopOn(string spec)
            => Regex.IsMatch(spec, @"\n  \{ cmd = ""MissionConfig"", +args = \{ [^}]*loop = ""true""");

        // A loop switched on while a window is still open is built twice, and the build that is dropped has
        // written its windows too: only the lines of the loop that flies may answer for a lane's pins.
        internal static void ForgetTheWindowsOfADroppedBuild(List<string> lines)
        {
            lines.RemoveAll(l => l.Contains(" window=") || l.Contains("[ReaimSeam]"));
            ReaimPlaybackResolver.Shared.ResetForTesting();
        }

        // Builds one window and returns the engaged line the resolver wrote for it.
        private string EngagedLine(GhostPlaybackLogic.LoopUnit unit, Recording transfer, long window, out double launchUT)
        {
            Assert.True(ReaimPlaybackResolver.Shared.TryGetWindowDecision(
                unit.ResolveReaimMemberKey(transfer.RecordingId, transfer.OrbitSegments), transfer.OrbitSegments,
                unit.ReaimPlan.Value, unit.ReaimSchedule.Value, window, out _));
            Assert.NotNull(unit.PathClock); // the lanes fly each window's own path
            launchUT = unit.LaunchUTForCycle(window);
            return Assert.Single(lines, l => l.Contains("departure turn engaged member=" + transfer.RecordingId
                + " window=" + window.ToString(IC) + " "));
        }

        // edge: the lane holds the ghost over the SOI edge with its own warp steps and reads the crossing.
        // A lane whose loop anchor is not the fixture's default names it (its header's).
        [Theory]
        [InlineData("V10-dres-loop-arrival.toml", "dres-orbit-recorded", 0.0, 1, true)]
        [InlineData("V12A-eeloo-loop-arrival.toml", "eeloo-orbit-recorded", 0.0, 1, true)]
        [InlineData("V11A-moho-loop-arrival.toml", "moho-orbit-recorded", 0.0, 1, true)]
        [InlineData("V13A-jool-loop-arrival.toml", "jool-orbit-recorded", 0.0, 1, true)]
        [InlineData("V3L-eve3-landing-loop.toml", "eve3-landing-stock", 149661400.0, 2, true)]
        [InlineData("V3L2-duna-landing-loop.toml", "duna-direct-landing-recorded", 0.0, 2, false)]
        [InlineData("V3A-duna-aerocapture-loop.toml", "duna-aerocapture-recorded", 0.0, 2, false)]
        [InlineData("V3P-duna-long-park-landing-loop.toml", "duna-long-park-landing-recorded", 0.0, 2, false)]
        [InlineData("V2-loop-arrival-dwell.toml", "duna-direct-recorded", 0.0, 1, false)]
        [InlineData("V3R-flight-arrival-reaim.toml", "duna-direct-recorded", 0.0, 1, false)]
        public void TheLanesNumbersAndPatterns_AreTheLoopUnits(
            string specName, string fixture, double loopAnchorUT, int windows, bool edge)
        {
            string spec = ReadSpec(specName);
            Assert.Contains("fixtures/saves/" + fixture + "\"", spec);
            List<string> required = Patterns(spec, "required"), forbidden = Patterns(spec, "forbidden");
            using (LoopWorld world = LoopWorld.StockAsTheGameReadsIt())
            {
                GhostPlaybackLogic.LoopUnit unit = Unit(fixture, loopAnchorUT, out Recording transfer, bodies: world.Bodies);
                ForgetTheWindowsOfADroppedBuild(lines);
                List<string> engaged = required.Where(p => p.StartsWith("departure turn engaged ", StringComparison.Ordinal)).ToList();
                Assert.Equal(windows, engaged.Count);
                // The arrival's own lines: one arc or two, and the turn the first solve printed.
                List<string> planes = required.Where(p => p.StartsWith("transfer plane:", StringComparison.Ordinal)
                    || p.Contains(" turn engaged: psi=")).ToList();
                double launch0 = double.NaN;
                for (int w = 0; w < windows; w++)
                {
                    string line = EngagedLine(unit, transfer, w, out double launchUT);
                    output.WriteLine(line + " launchUT=" + launchUT.ToString("R", IC));
                    foreach (string l in lines.Where(l => (l.Contains("transfer plane:") || l.Contains(" turn engaged: psi="))
                            && l.Contains(" window=" + w.ToString(IC) + " ")))
                        output.WriteLine(l);
                    Assert.True(Regex.IsMatch(line, engaged[w]), line + "\n" + engaged[w]);
                    if (w == 0)
                        launch0 = launchUT;
                }
                foreach (string p in planes)
                    Assert.True(lines.Any(l => Regex.IsMatch(l, p)), p + "\nagainst\n" + string.Join("\n", lines.Where(l => l.Contains("transfer plane:") || l.Contains(" turn engaged: psi="))));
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

            // The arrival's own crossing (V3L, V3L2) is held by ArrivalHoldSeamTests.
            List<string> seam = required.Where(p => p.StartsWith("seam-crossing ", StringComparison.Ordinal) && !p.Contains(" from=Sun ")).ToList();
            if (seam.Count > 0)
            {
                Assert.Equal(2, seam.Count);
                Assert.Matches(seam[0], Crossing(SeamCrossingTracker.VerdictClean, null, 0.0003));
                Assert.DoesNotMatch(seam[0], Crossing(SeamCrossingTracker.VerdictJump, null, 1.0001));
                string no = Assert.Single(forbidden, p => p.Contains("to=Sun verdict="));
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

        // What the build of the loop unit says, for the lanes that switch on a loop from Kerbin's ground: the
        // spacing, the hour of the first launch, the landing's room, the turned pieces.
        // catches: a pin left at the whole-day launches with their wait at the edge.
        [Theory]
        [InlineData("V3L-eve3-landing-loop.toml", "eve3-landing-stock", 149661400.0)]
        [InlineData("V3L2-duna-landing-loop.toml", "duna-direct-landing-recorded", 0.0)]
        [InlineData("V3A-duna-aerocapture-loop.toml", "duna-aerocapture-recorded", 0.0)]
        [InlineData("V3P-duna-long-park-landing-loop.toml", "duna-long-park-landing-recorded", 0.0)]
        [InlineData("V11-moho-player-loop.toml", "moho-orbit-recorded", 0.0)]
        public void TheLanesBuildLines_AreTheLoopUnits(string specName, string fixture, double loopAnchorUT)
        {
            string spec = ReadSpec(specName);
            Assert.True(SwitchesTheLoopOn(spec));
            lines.Clear();
            using (LoopWorld world = LoopWorld.StockAsTheGameReadsIt())
                Unit(fixture, loopAnchorUT, out _, bodies: world.Bodies);
            // The piece count is the game's alone: its load adds a one-point row this one does not (V3L2's header).
            List<string> pins = Patterns(spec, "required").Where(p => (p.Contains("MissionLoopUnit: ") && !p.Contains("later pieces")) || p.StartsWith("synodic=", StringComparison.Ordinal)
                || p.StartsWith("cadence=", StringComparison.Ordinal)).ToList();
            Assert.Contains(pins, p => p.Contains(" TIMED to its ground: "));
            Assert.Contains(pins, p => p.Contains("ground launch turn ELIGIBLE "));
            foreach (string l in lines.Where(l => l.Contains("TIMED to its ground") || l.Contains("ELIGIBLE (") || l.Contains("synodic=")))
                output.WriteLine(l);
            foreach (string p in pins.Select(p => Regex.Replace(p, @"mission='[\w -]+'", "mission='[^']*'")))
                Assert.True(lines.Any(l => Regex.IsMatch(l, p)), p);
        }

        // catches: a pattern on a recording id the game never prints. A load cuts the stored flight and the row
        // after a cut gets a new id each time, so a spec may name only an id that is still there afterwards.
        [Theory]
        [InlineData("V10-dres-loop-arrival.toml", "dres-orbit-recorded")]
        [InlineData("V11A-moho-loop-arrival.toml", "moho-orbit-recorded")]
        [InlineData("V12A-eeloo-loop-arrival.toml", "eeloo-orbit-recorded")]
        [InlineData("V13A-jool-loop-arrival.toml", "jool-orbit-recorded")]
        [InlineData("V8-eve-player-loop.toml", "eve-orbit-recorded")]
        [InlineData("V2-loop-arrival-dwell.toml", "duna-direct-recorded")]
        [InlineData("V3R-flight-arrival-reaim.toml", "duna-direct-recorded")]
        [InlineData("V3L-eve3-landing-loop.toml", "eve3-landing-stock")]
        [InlineData("V3L2-duna-landing-loop.toml", "duna-direct-landing-recorded")]
        [InlineData("V3A-duna-aerocapture-loop.toml", "duna-aerocapture-recorded")]
        [InlineData("V3P-duna-long-park-landing-loop.toml", "duna-long-park-landing-recorded")]
        [InlineData("LH-1-reaim-first-launch-on-pad.toml", "duna-park-recorded")]
        [InlineData("LH-2-reaim-later-loop-launch-burns.toml", "dres-orbit-recorded")]
        [InlineData("LH-3-reaim-switched-on-after-launch.toml", "duna-park-recorded")]
        public void ThePinnedIds_AreStillThereAfterTheLoad(string specName, string fixture)
        {
            string spec = ReadSpec(specName);
            Assert.Contains("fixtures/saves/" + fixture + "\"", spec);
            OptimizerRepeatPassSweepTests.Reset();
            OptimizerRepeatPassSweepTests.LoadFixture(Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture));
            CommittedListOptimizer.RunOptimizationPass();
            var there = new HashSet<string>(RecordingStore.CommittedRecordings.Select(r => r.RecordingId)
                .Concat(RecordingStore.CommittedTrees.Select(t => t.Id)));
            // The row after a cut: there, but under another id next time.
            var stored = new HashSet<string>(there.Where(id => File.ReadAllText(Path.Combine(
                FixtureCorpus.HarnessSavesRoot(), fixture, "persistent.sfs")).Contains(id)));
            foreach (string p in Patterns(spec, "required"))
                foreach (Match m in Regex.Matches(p, "[0-9a-f]{32}"))
                {
                    output.WriteLine(m.Value);
                    Assert.True(stored.Contains(m.Value), m.Value + " is not in the loaded save: " + p);
                }
            Assert.DoesNotContain(Patterns(spec, "required"), p => Regex.IsMatch(p, "transfer plane: member=[0-9a-f]{8}|departure turn engaged member=[0-9a-f]{8}"));
        }

        // The slow pass of the Eve landing lane brackets what it was sized to see: the entry and the held
        // wait at speed, then both dropped stages, the descent, the touchdown and the span end at 100x.
        [Fact]
        public void TheEveLandingLane_WatchesTheDescentAtSlowWarp()
        {
            string spec = ReadSpec("V3L-eve3-landing-loop.toml");
            using (LoopWorld world = LoopWorld.StockAsTheGameReadsIt())
            {
                GhostPlaybackLogic.LoopUnit unit = Unit("eve3-landing-stock", 149661400.0, out Recording transfer, bodies: world.Bodies);
                double Live(int window, double loopUT)
                {
                    double from = unit.ReaimSchedule.Value.DepartureUTForWindow(window) + 1.0;
                    Assert.True(GhostPlaybackLogic.TryResolveLiveUTAtLoopUT(unit, from, loopUT, out double live), window + " " + loopUT.ToString("R", IC) + " from " + from.ToString("R", IC));
                    return live;
                }
                for (int w = 0; w < 2; w++)
                {
                    Assert.True(ReaimPlaybackResolver.Shared.TryGetWindowDecision(
                        unit.ResolveReaimMemberKey(transfer.RecordingId, transfer.OrbitSegments), transfer.OrbitSegments,
                        unit.ReaimPlan.Value, unit.ReaimSchedule.Value, w, out ReaimPlaybackResolver.WindowDecision d));
                    output.WriteLine("window " + w.ToString(IC) + " drawn psi=" + d.OrbitArrivalTurnDeg.ToString("F3", IC) + " depart="
                        + d.DepartureTurnDeg.ToString("F3", IC) + " " + string.Join(" ", new[] { 44377615.535, 44377616.535,
                            44439568.684, 44439630.544, 44439791.417, 44440787.090, 44440881.0 }
                            .Select(ut => Live(w, ut).ToString("F1", IC))));
                }
                double[] warps = Regex.Matches(spec, @"\n  \{ cmd = ""WarpToUT"", +args = \{ ut = ""([0-9.]+)"", maxRate = ""100"" \}")
                    .Cast<Match>().Select(m => double.Parse(m.Groups[1].Value, IC)).ToArray();
                double end = Assert.Single(warps);
                double start = Regex.Matches(spec, @"\n  \{ cmd = ""WarpToUT"", +args = \{ ut = ""([0-9.]+)"", maxRate = ""10000"" \}")
                    .Cast<Match>().Select(m => double.Parse(m.Groups[1].Value, IC)).Last();
                Assert.InRange(Live(0, 44439568.684) - start, 120.0, 180.0);
                Assert.InRange(end - Live(0, 44440787.090), 120.0, 180.0);
            }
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
