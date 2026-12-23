using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// Split rule version 4, build step 5 (docs/dev/design-split-rule-v4.md 7.3 step 5, 6.2): the
    /// rows the version-4 pass makes, joined with the Mission Profile's phase edges at the 2 s
    /// tolerance of section 2 (the Phase 0 probe's join, <see cref="SplitRuleV4Phase0Tests.ProfileLines"/>),
    /// and the lane clauses the flip pre-registers.
    ///
    /// 1. The join over every fixture save that carries organized version-4 rows (a save
    ///    harvested from a flight flown on a version-4 build), and over the hosts of the three
    ///    live proof lanes forced to version 4, pinned in SplitRulePins/alignment-v4.txt
    ///    (re-pinned with PARSEK_SPLIT_PINS_WRITE=1, named in the commit).
    /// 2. The recordings.count windows of the three proof lanes and of the exact windows of the
    ///    lanes that fly the same mission machines, read from their specs and held against the
    ///    version-4 row count of the save each lane last produced (or, for a lane with no
    ///    produced save, its version-3 window moved by an analog flight's change).
    /// 3. The version-4 log tokens those specs pin, matched against the log of the same forced
    ///    pass, so a pre-registered token is known to match the line the build writes.
    /// </summary>
    [Collection("Sequential")]
    public class SplitRuleV4FixtureAlignmentTests : IDisposable
    {
        private const string WriteEnv = "PARSEK_SPLIT_PINS_WRITE";
        private const double Tol = 2.0;
        private static readonly CultureInfo Ic = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;
        private readonly List<string> logLines = new List<string>();
        private readonly EncounterMemo memo;

        public SplitRuleV4FixtureAlignmentTests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            RecordingStore.SuppressLogging = true;
            MissionStructureListBuilder.SuppressLogging = true;
            MissionCompositionBuilder.SuppressLogging = true;
            DockEventGraph.SuppressLogging = true;
            OptimizerRepeatPassSweepTests.Reset();
            memo = new EncounterMemo();
        }

        public void Dispose()
        {
            memo.Dispose();
            OptimizerRepeatPassSweepTests.Reset();
            RecordingStore.SuppressLogging = false;
            MissionStructureListBuilder.SuppressLogging = false;
            MissionCompositionBuilder.SuppressLogging = false;
            DockEventGraph.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
        }

        /// <summary>A lane and the save it last produced (its harvested fixture), with the
        /// version-4 log tokens its spec pins.</summary>
        internal sealed class Lane
        {
            internal string Spec;
            internal string Host;
            /// <summary>True when the spec's count window is exact (min == max == the forced
            /// version-4 row count); false when the window only has to hold it.</summary>
            internal bool ExactCount;
            /// <summary>Set for a lane with no produced save of its own: its window must equal
            /// this version-3 window plus the version-3 to version-4 row change of
            /// <see cref="Host"/>, the produced save of another lane flying the same mission
            /// machine (an analog), whose own template is <see cref="AnalogTemplate"/>.</summary>
            internal int AnalogVersion3Window = -1;
            internal string AnalogTemplate;
            internal string[] Required = new string[0];
            internal string[] Forbidden = new string[0];
        }

        /// <summary>The judgment summary the commit's pass writes when it judged a line.</summary>
        internal const string JudgedToken = "Split rules v4: judged lines=[1-9]";
        /// <summary>The end of the commit's pass: rows organized, none left pending.</summary>
        internal const string OrganizedToken = "Organized: rows=[1-9][0-9]* \\(judged=[1-9][0-9]* eva-or-debris=[0-9]+\\) still-pending=0";
        /// <summary>A version-4 cut placed by the split scan.</summary>
        internal const string CutPlacedToken = "Maneuver cut placed: rec=[\\w-]+ ut=[0-9.]+ rule=\\S+ placed=";
        /// <summary>The descent row of a Mun landing (design 3.4, Orbit > Descent).</summary>
        internal const string DescentRowToken = "Split roles: '\\w+'=\\w+ '\\w+'=descent \\(cut";

        internal static readonly Lane[] Lanes =
        {
            // The three live proof lanes of 7.3 step 5.
            new Lane { Spec = "BDOCK-1-station-interceptor", Host = "bdock-recorded", ExactCount = false,
                Required = new[] { JudgedToken } },
            // Minmus to Mun is a transfer between two children of one body: one row by ruling
            // (8.0 item 2, guards G1 / G3), so no version-4 cut may be placed.
            new Lane { Spec = "B46-minmus-mun-transfer", Host = "minmus-mun-recorded", ExactCount = false,
                Required = new[] { JudgedToken, OrganizedToken }, Forbidden = new[] { CutPlacedToken } },
            // B13 and KSS-1 hold 15 or 16: a Mun parking stay under the 120 s maneuver gap is one
            // maneuver with the capture and the descent burn (B13's first version-4 flight,
            // 2026-12-06_2324, parked 60 s and read 15; the fixture's flight parked 181 s). The
            // host stays the version-3 save: the cells replay the lane's commit by forcing the
            // host's rows pending, and B13's version-4 save (mun-landing-recorded-v4, already cut)
            // would re-judge pieces and place no cut. That save is pinned in section 1 instead.
            new Lane { Spec = "B13-mun-landing", Host = "mun-landing-recorded", ExactCount = false,
                Required = new[] { JudgedToken, OrganizedToken, CutPlacedToken, DescentRowToken } },
            // Exact windows the flip moves (their produced save's version-3 row count equals the
            // window each was re-pinned to after its version-3 flight).
            new Lane { Spec = "B11-mun-orbit", Host = "mun-orbit-recorded-v3", ExactCount = true },
            new Lane { Spec = "CS-5-career-mun-flyby", Host = "cs-career-mun1", ExactCount = false },
            // B13's flight verbatim before its Rewind-to-Launch, so B13's produced save.
            new Lane { Spec = "KSS-1-mun-lander-ksc-end-spawn", Host = "mun-landing-recorded", ExactCount = false },
            // A career continuation: the template's own trees keep their stamped rows.
            new Lane { Spec = "CS-6-career-mun-orbit", Host = "cs-career-mun2", ExactCount = false },
            new Lane { Spec = "CS-6c-career-mun-science", Host = "cs-career-mun4", ExactCount = false },
            // Exact windows the flip leaves alone (the version-4 pass over the produced save
            // places the version-3 cuts and no other).
            new Lane { Spec = "B12-minmus-orbit", Host = "minmus-orbit-recorded", ExactCount = true },
            new Lane { Spec = "B16-eve-orbit", Host = "eve-orbit-recorded", ExactCount = true },
            new Lane { Spec = "B17-duna-direct-orbit", Host = "duna-direct-recorded", ExactCount = true },
            new Lane { Spec = "B19-dres-orbit", Host = "dres-orbit-recorded", ExactCount = true },
            new Lane { Spec = "B20-moho-orbit", Host = "moho-orbit-recorded", ExactCount = true },
            new Lane { Spec = "B21-eeloo-orbit", Host = "eeloo-orbit-recorded", ExactCount = true },
            new Lane { Spec = "B22-jool-orbit", Host = "jool-orbit-recorded", ExactCount = true },
            // B5 has no produced save. Its analog is CS-5's flight (`b5_mun_flyby_return`, the same
            // `mlib.b5_decide` ascent, TLI and course corrections with a reentry after the
            // flyby): version 4 adds one transfer | transfer cut at the course correction, as on
            // every Mun flight of that machine among the fixtures (B11 twice, B13, CS-5, CS-6).
            new Lane { Spec = "B5-mun-flyby", Host = "cs-career-mun1", ExactCount = true,
                AnalogVersion3Window = 11, AnalogTemplate = "cs-career-ts1" },
        };

        private static bool Writing => Environment.GetEnvironmentVariable(WriteEnv) == "1";

        private static string PinPath(string name) => Path.Combine(
            OptimizerRepeatPassSweepTests.RepoRoot(), "Source", "Parsek.Tests", "SplitRulePins", name);

        private static string HostDir(string host) => Path.Combine(
            OptimizerRepeatPassSweepTests.RepoRoot(), "harness", "fixtures", "saves", host);

        private static string SpecText(string spec) => File.ReadAllText(Path.Combine(
            OptimizerRepeatPassSweepTests.RepoRoot(), "harness", "scenarios", spec + ".toml"));

        /// <summary>Loads a fixture save with its snapshots (the judgment's snapshot tier reads
        /// them, as in the game) and, when <paramref name="force"/>, forces every row to version
        /// 4 the way its commit leaves it (pending, the commit's marker per tree) before one real
        /// pass. Returns false when the save holds no committed tree.</summary>
        private static bool LoadAndPass(string saveDir, bool force)
        {
            OptimizerRepeatPassSweepTests.Reset();
            if (OptimizerRepeatPassSweepTests.LoadFixture(saveDir) == 0) return false;
            SplitRuleV4Phase0Tests.LoadSnapshots(saveDir, withoutParts: true);
            if (force)
            {
                RecordingOptimizer.ForceSplitRuleVersionForTesting(RecordingStore.CommittedRecordings.ToList(), SplitRuleV4.Version);
                foreach (Recording r in RecordingStore.CommittedRecordings) r.SplitPending = true;
                foreach (RecordingTree t in RecordingStore.CommittedTrees) SplitRuleV4.MarkCommitEnds(t, null);
            }
            CommittedListOptimizer.RunOptimizationPass();
            return true;
        }

        private static bool Near(IEnumerable<double> xs, double u) => xs.Any(x => Math.Abs(x - u) <= Tol);

        /// <summary>Every drawn non-EVA Profile line of the loaded save: each phase edge with
        /// "row" (a row boundary within 2 s) or "miss", then each row boundary no edge is near
        /// ("off-edge").</summary>
        private static List<string> Join(string saveDir, string label)
        {
            var lines = new List<string>();
            Dictionary<string, SplitRuleV4Phase0Tests.PLine> pl = SplitRuleV4Phase0Tests.ProfileLines(
                label, SplitRuleV4Phase0Tests.ScenarioAt(saveDir));
            int edges = 0, onRow = 0;
            foreach (SplitRuleV4Phase0Tests.PLine p in pl.Values.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                List<double> bounds = p.Committed.Distinct().OrderBy(u => u).ToList();
                lines.Add(string.Format(Ic, "line {0} rows={1} span=[{2:F1},{3:F1}]", p.Key, bounds.Count + 1, p.Start, p.End));
                foreach (KeyValuePair<double, string> e in p.Edges)
                {
                    bool hit = Near(bounds, e.Key);
                    edges++;
                    if (hit) onRow++;
                    lines.Add(string.Format(Ic, "  edge {0:F1} {1} {2}", e.Key, e.Value, hit ? "row" : "miss"));
                }
                foreach (double b in bounds)
                    if (!Near(p.Edges.Select(e => e.Key), b))
                        lines.Add(string.Format(Ic, "  off-edge {0:F1}", b));
            }
            lines.Insert(0, string.Format(Ic, "# {0} edges={1} on-row={2}", label, edges, onRow));
            return lines;
        }

        /// <summary>The fixture saves that carry version-4 rows (a flight flown on a version-4
        /// build and harvested), found by the codec key in their persistent.sfs.</summary>
        internal static List<string> OrganizedVersion4Saves()
            => OptimizerRepeatPassSweepTests.FixtureSaveDirs()
                .Where(d => Regex.IsMatch(File.ReadAllText(Path.Combine(d, "persistent.sfs")), @"^\s*splitRuleVersion = 4\s*$", RegexOptions.Multiline))
                .ToList();

        private static string Rel(string saveDir)
            => saveDir.Substring(OptimizerRepeatPassSweepTests.RepoRoot().Length).TrimStart('/', '\\').Replace('\\', '/');

        // Design 7.3 step 5 and 6.2: the produced rows pinned against the Profile edges. Two
        // sections: (1) every committed fixture save with version-4 rows, loaded as the game
        // loads it (one cold-load pass), every version-4 row organized (no flag, no marker);
        // (2) the three proof lanes' hosts forced to version 4, the prediction a re-harvest is
        // compared with (mun-landing-recorded's prediction against B13's harvested flight,
        // mun-landing-recorded-v4, in section 1).
        // catches: a harvested version-4 row left pending, a cold-load pass that moves an
        // organized row off its edge, or a judgment change that moves a lane's rows.
        [Fact]
        public void Alignment_ProducedRowsAgainstTheProfileEdges_Pinned()
        {
            var now = new List<string> { "## organized version-4 fixtures" };
            List<string> organized = OrganizedVersion4Saves();
            foreach (string saveDir in organized)
            {
                Assert.True(LoadAndPass(saveDir, force: false), "no committed tree in " + saveDir);
                List<Recording> v4 = RecordingStore.CommittedRecordings.Where(r => r.SplitRuleVersion == SplitRuleV4.Version).ToList();
                Assert.NotEmpty(v4);
                Assert.All(v4, r => Assert.False(r.SplitPending || r.SplitCommitEnd,
                    Rel(saveDir) + ": " + r.RecordingId + " still pending after its commit's pass"));
                now.AddRange(Join(saveDir, Rel(saveDir)));
            }
            now.Add("## lane hosts forced to version 4");
            foreach (string host in Lanes.Take(3).Select(l => l.Host))
            {
                string dir = HostDir(host);
                Assert.True(LoadAndPass(dir, force: true), "no committed tree in " + dir);
                now.AddRange(Join(dir, Rel(dir)));
            }
            OptimizerRepeatPassSweepTests.Reset();
            output.WriteLine(string.Join("\n", now));

            string path = PinPath("alignment-v4.txt");
            if (Writing) File.WriteAllText(path, string.Join("\n", now) + "\n");
            List<string> pinned = File.ReadAllLines(path).Where(l => l.Length > 0).ToList();
            int first = 0;
            while (first < now.Count && first < pinned.Count && now[first] == pinned[first]) first++;
            Assert.True(now.Count == pinned.Count && first == now.Count,
                "version-4 rows against the Profile edges moved (design-split-rule-v4.md 7.3 step 5): first difference at line "
                + (first + 1) + ": now '" + (first < now.Count ? now[first] : "<end>") + "', pinned '"
                + (first < pinned.Count ? pinned[first] : "<end>") + "'");
        }

        /// <summary>The spec's [expectations.recordings] count window.</summary>
        private static void CountWindow(string spec, out int min, out int max)
        {
            string text = SpecText(spec);
            int at = text.IndexOf("\n[expectations.recordings]", StringComparison.Ordinal);
            Assert.True(at >= 0, spec + ": no [expectations.recordings] block");
            Match m = Regex.Match(text.Substring(at), @"\ncount\s*=\s*\{\s*min\s*=\s*(\d+)\s*,\s*max\s*=\s*(\d+)\s*\}");
            Assert.True(m.Success, spec + ": no count window");
            min = int.Parse(m.Groups[1].Value, Ic);
            max = int.Parse(m.Groups[2].Value, Ic);
        }

        /// <summary>The spec's fixture.saveTemplate leaf (the save the lane starts from).</summary>
        private static string TemplateOf(string spec)
        {
            Match m = Regex.Match(SpecText(spec), @"\n\s*saveTemplate\s*=\s*""fixtures/saves/([^""]+)""");
            Assert.True(m.Success, spec + ": no committed saveTemplate");
            return m.Groups[1].Value;
        }

        /// <summary>The rows a lane leaves: <paramref name="host"/> (the save a flight from
        /// <paramref name="template"/> produced) loaded with its snapshots, the template's own
        /// trees left at their stamped versions (the lane does not re-commit them) and every other
        /// tree, the lane's flight, forced to <paramref name="version"/> the way its commit leaves
        /// it, then one real pass.</summary>
        private static int LaneRows(string host, string template, int version)
        {
            OptimizerRepeatPassSweepTests.Reset();
            var templateTrees = new HashSet<string>(StringComparer.Ordinal);
            if (OptimizerRepeatPassSweepTests.LoadFixture(HostDir(template)) > 0)
                foreach (RecordingTree t in RecordingStore.CommittedTrees) templateTrees.Add(t.Id);
            OptimizerRepeatPassSweepTests.Reset();
            Assert.True(OptimizerRepeatPassSweepTests.LoadFixture(HostDir(host)) > 0, host);
            SplitRuleV4Phase0Tests.LoadSnapshots(HostDir(host), withoutParts: true);
            List<Recording> flown = RecordingStore.CommittedRecordings.Where(r => !templateTrees.Contains(r.TreeId)).ToList();
            Assert.NotEmpty(flown);
            RecordingOptimizer.ForceSplitRuleVersionForTesting(flown, version);
            if (version == SplitRuleV4.Version)
            {
                foreach (Recording r in flown) r.SplitPending = true;
                foreach (RecordingTree t in RecordingStore.CommittedTrees.Where(t => !templateTrees.Contains(t.Id)))
                    SplitRuleV4.MarkCommitEnds(t, null);
            }
            CommittedListOptimizer.RunOptimizationPass();
            return RecordingStore.CommittedRecordings.Count;
        }

        // Pre-registration (7.3 step 5): each lane's recordings.count window against the rows
        // the version-4 pass leaves of the save that lane last produced (LaneRows: the lane's
        // own flight forced to version 4, the template's trees as stamped). An exact window must
        // equal it; the windows of BDOCK-1 and B46 must hold it; an analog lane's window must be
        // its version-3 window moved by the analog's version-3 to version-4 change. The count is
        // read with the snapshots loaded, as the commit reads it.
        // catches: a flip that leaves a nightly lane's exact window on its version-3 count (the
        // first flight reds PARSEK-FAIL(expectation) on the count alone), or a judgment change
        // that moves a lane's rows without its spec.
        [Fact]
        public void LaneCountWindows_HoldTheVersion4RowsOfTheirLastProducedSave()
        {
            var report = new StringBuilder();
            foreach (Lane lane in Lanes)
            {
                CountWindow(lane.Spec, out int min, out int max);
                if (lane.AnalogVersion3Window >= 0)
                {
                    int v3 = LaneRows(lane.Host, lane.AnalogTemplate, RecordingOptimizer.SplitRuleVersionBurnCuts);
                    int v4 = LaneRows(lane.Host, lane.AnalogTemplate, SplitRuleV4.Version);
                    int expected = lane.AnalogVersion3Window + v4 - v3;
                    report.AppendLine(string.Format(Ic, "{0} analog={1} v3rows={2} v4rows={3} expected={4} window={{{5},{6}}}",
                        lane.Spec, lane.Host, v3, v4, expected, min, max));
                    Assert.True(min == expected && max == expected,
                        string.Format(Ic, "{0}: count window {{{1},{2}}} is not its version-3 window {3} moved by the analog {4}'s change {5} -> {6}",
                            lane.Spec, min, max, lane.AnalogVersion3Window, lane.Host, v3, v4));
                    continue;
                }
                int rows = LaneRows(lane.Host, TemplateOf(lane.Spec), SplitRuleV4.Version);
                report.AppendLine(string.Format(Ic, "{0} host={1} v4rows={2} window={{{3},{4}}}", lane.Spec, lane.Host, rows, min, max));
                if (lane.ExactCount)
                {
                    Assert.True(min == rows && max == rows,
                        string.Format(Ic, "{0}: count window {{{1},{2}}} is not the version-4 row count {3} of {4}", lane.Spec, min, max, rows, lane.Host));
                }
                else
                {
                    Assert.True(min <= rows && rows <= max,
                        string.Format(Ic, "{0}: count window {{{1},{2}}} does not hold the version-4 row count {3} of {4}", lane.Spec, min, max, rows, lane.Host));
                }
            }
            OptimizerRepeatPassSweepTests.Reset();
            output.WriteLine(report.ToString());
        }

        /// <summary>One walk over half of the fixture saves, loaded with their snapshots and forced to
        /// version 3, then loaded again and forced to version 4 (every row pending, the commit's
        /// marker: the commit's pass) and passed a second time (a later load): the pass times,
        /// the judgment summaries of the two version-4 passes and the row counts.</summary>
        private sealed class PassWalk
        {
            internal int Fixtures, JudgedLines;
            internal double V3Ms, V4Ms, V4SecondMs, JudgedMs;
            internal readonly List<KeyValuePair<double, string>> JudgmentMs = new List<KeyValuePair<double, string>>();
            /// <summary>What R8 asserts of a save, one line per breach.</summary>
            internal readonly List<string> SummaryProblems = new List<string>();
            /// <summary>Fixture folder name, rows after the version-3 pass, rows after the
            /// version-4 pass, in inventory order.</summary>
            internal readonly List<(string Name, int V3, int V4)> Rows = new List<(string, int, int)>();
        }

        /// <summary>The walks: every second save of the inventory each, because one walk over all of
        /// them runs past the 10 s a test may take on a busy box.</summary>
        private const int PassWalkParts = 2;
        private static readonly PassWalk[] passWalks = new PassWalk[PassWalkParts];

        private static IEnumerable<string> PassWalkSaveDirs(int part)
            => OptimizerRepeatPassSweepTests.FixtureSaveDirs().Where((dir, i) => i % PassWalkParts == part);

        private static string FolderName(string saveDir) => Path.GetFileName(saveDir.TrimEnd('/', '\\'));

        /// <summary>One part's walk, run once per test process by whichever of its two cells comes first.
        /// Counts, times and strings only, so no loaded recording outlives it; a walk that throws
        /// is not kept, so both cells throw. The judgment runs outside the encounter memo: its
        /// time is one of the numbers R8 reports.</summary>
        private PassWalk Version3AgainstVersion4Walk(int part)
            => passWalks[part] ?? (passWalks[part] = EncounterMemo.Bypass(() => WalkVersion3AgainstVersion4(part)));

        private PassWalk WalkVersion3AgainstVersion4(int part)
        {
            var walk = new PassWalk();
            foreach (string saveDir in PassWalkSaveDirs(part))
            {
                OptimizerRepeatPassSweepTests.Reset();
                if (OptimizerRepeatPassSweepTests.LoadFixture(saveDir) == 0) continue;
                SplitRuleV4Phase0Tests.LoadSnapshots(saveDir, withoutParts: true);
                walk.Fixtures++;
                RecordingOptimizer.ForceSplitRuleVersionForTesting(RecordingStore.CommittedRecordings.ToList(), RecordingOptimizer.SplitRuleVersionBurnCuts);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                CommittedListOptimizer.RunOptimizationPass();
                walk.V3Ms += clock.Elapsed.TotalMilliseconds;
                int v3Rows = RecordingStore.CommittedRecordings.Count;

                Assert.True(LoadAndPassTimed(saveDir, out double first));
                walk.V4Ms += first;
                walk.Rows.Add((FolderName(saveDir), v3Rows, RecordingStore.CommittedRecordings.Count));
                List<string> summaries = logLines.Where(l => l.Contains("Split rules v4: judged lines=")).ToList();
                if (summaries.Count > 1)
                    walk.SummaryProblems.Add(Rel(saveDir) + ": " + summaries.Count + " judgment summaries in one pass");
                if (summaries.Count == 1)
                {
                    Match m = Regex.Match(summaries[0], @"judged lines=(\d+) .* ms=([0-9.]+)");
                    if (m.Success)
                    {
                        walk.JudgedLines += int.Parse(m.Groups[1].Value, Ic);
                        double ms = double.Parse(m.Groups[2].Value, Ic);
                        walk.JudgedMs += ms;
                        walk.JudgmentMs.Add(new KeyValuePair<double, string>(ms, Rel(saveDir)));
                    }
                    else walk.SummaryProblems.Add(Rel(saveDir) + ": unread summary " + summaries[0]);
                }

                logLines.Clear();
                clock.Restart();
                CommittedListOptimizer.RunOptimizationPass();
                walk.V4SecondMs += clock.Elapsed.TotalMilliseconds;
                if (logLines.Any(l => l.Contains("Split rules v4: judged lines=")))
                    walk.SummaryProblems.Add(Rel(saveDir) + ": the second pass judged again");
            }
            OptimizerRepeatPassSweepTests.Reset();
            return walk;
        }

        // R8 (design 7.1, 11.4): the pass time on every fixture save, forced to version 3,
        // forced to version 4 (every row pending, the commit's marker: the commit's pass), and
        // a second version-4 pass (nothing pending: a later load). The judgment's own time is
        // the ms= of its summary line. Report-only on time (the numbers go to the design);
        // asserted: the second pass judges nothing (no summary line, so a load after the
        // commit costs no judgment) and the first pass judges once at most.
        // catches: a later pass that re-judges organized rows (the cost would repeat on every
        // load of a large career).
        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        public void R8_PassTime_ForcedVersion3AgainstVersion4AndASecondPass(int part)
        {
            PassWalk walk = Version3AgainstVersion4Walk(part);
            Assert.True(walk.SummaryProblems.Count == 0, string.Join("; ", walk.SummaryProblems));
            Assert.True(walk.Fixtures >= 50 / PassWalkParts, "fixtures=" + walk.Fixtures);
            var report = new StringBuilder();
            report.AppendLine(string.Format(Ic,
                "R8 part {6} over {0} fixture saves: pass forced v3 {1:F0} ms, forced v4 {2:F0} ms (judgment {3:F0} ms over {4} lines), second v4 pass {5:F0} ms",
                walk.Fixtures, walk.V3Ms, walk.V4Ms, walk.JudgedMs, walk.JudgedLines, walk.V4SecondMs, part));
            foreach (KeyValuePair<double, string> k in walk.JudgmentMs.OrderByDescending(k => k.Key).Take(5))
                report.AppendLine(string.Format(Ic, "  judgment {0:F1} ms  {1}", k.Key, k.Value));
            output.WriteLine(report.ToString());
            SplitRuleV4Phase0Tests.WriteScratch("r8-pass-time-" + part.ToString(Ic), report);
        }

        // The lane prediction table (todo PROFILE-SECTION-EDGE-UNKNOWN-ORBIT, "Lanes whose produced
        // fixture changes row count"): every fixture save loaded WITH its snapshots, as the game
        // and the commit read it, forced to version 3 and, separately, to version 4 (pending, the
        // commit's marker), one real pass each, and the row counts compared. The row pins
        // (SplitRuleFrozenProofTests) load no snapshots, so their counts differ from these on the
        // saves where the judgment's snapshot tier decides a cut; a lane window is read against
        // THESE counts. Report-only (output and the scratch dir); asserted: the inventory is
        // covered and the counts of the lanes above agree with the window cell's.
        // catches: a todo or spec count quoted from the snapshot-less row pins.
        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        public void RowCounts_ForcedVersion3AgainstVersion4_EveryFixtureWithItsSnapshots(int part)
        {
            PassWalk walk = Version3AgainstVersion4Walk(part);
            var report = new StringBuilder();
            int changed = 0;
            var v4Counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach ((string name, int v3, int v4) in walk.Rows)
            {
                v4Counts[name] = v4;
                if (v3 != v4)
                {
                    changed++;
                    report.AppendLine(string.Format(Ic, "  {0} {1} -> {2}", name, v3, v4));
                }
            }
            Assert.True(walk.Fixtures >= 50 / PassWalkParts, "fixtures=" + walk.Fixtures);
            // A host of the other part is that part's to cover; one that is in neither fails both.
            var otherParts = new HashSet<string>(Enumerable.Range(0, PassWalkParts).Where(p => p != part)
                .SelectMany(PassWalkSaveDirs).Select(FolderName), StringComparer.Ordinal);
            foreach (Lane lane in Lanes)
                Assert.True(v4Counts.ContainsKey(lane.Host) || otherParts.Contains(lane.Host),
                    lane.Host + " is not in the fixture inventory");
            report.Insert(0, string.Format(Ic, "row counts with snapshots, part {2}, over {0} fixture saves, {1} change (forced v3 -> forced v4):\n", walk.Fixtures, changed, part));
            output.WriteLine(report.ToString());
            SplitRuleV4Phase0Tests.WriteScratch("row-counts-v3-v4-" + part.ToString(Ic), report);
        }

        /// <summary><see cref="LoadAndPass"/> forced to version 4, with the log cleared before
        /// the pass and the pass alone timed.</summary>
        private bool LoadAndPassTimed(string saveDir, out double ms)
        {
            ms = 0;
            OptimizerRepeatPassSweepTests.Reset();
            if (OptimizerRepeatPassSweepTests.LoadFixture(saveDir) == 0) return false;
            SplitRuleV4Phase0Tests.LoadSnapshots(saveDir, withoutParts: true);
            RecordingOptimizer.ForceSplitRuleVersionForTesting(RecordingStore.CommittedRecordings.ToList(), SplitRuleV4.Version);
            foreach (Recording r in RecordingStore.CommittedRecordings) r.SplitPending = true;
            foreach (RecordingTree t in RecordingStore.CommittedTrees) SplitRuleV4.MarkCommitEnds(t, null);
            logLines.Clear();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            CommittedListOptimizer.RunOptimizationPass();
            ms = clock.Elapsed.TotalMilliseconds;
            return true;
        }

        /// <summary>A token as it is written in a TOML basic string.</summary>
        private static string Toml(string token) => "\"" + token.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

        // Pre-registration (7.3 step 5): every version-4 token a proof lane's spec pins is in
        // that spec under the right key and, against the log of the version-4 pass over the
        // save the lane last produced, a required token matches and a forbidden one does not.
        // The harness matches each token with re.search over the whole KSP.log; .NET reads these
        // patterns the same way (no construct differs).
        // catches: a reworded summary or role line (the lane would red on its first flight with
        // no Parsek fault), a token missing from its spec, or a B46 cut the sibling guard forbids.
        [Fact]
        public void LaneLogTokens_PinnedInTheSpecs_MatchTheVersion4PassLog()
        {
            foreach (Lane lane in Lanes.Where(l => l.Required.Length + l.Forbidden.Length > 0))
            {
                string text = SpecText(lane.Spec);
                int at = text.IndexOf("\n[expectations.logContracts]", StringComparison.Ordinal);
                Assert.True(at >= 0, lane.Spec + ": no [expectations.logContracts] block");
                int end = text.IndexOf("\n[", at + 1, StringComparison.Ordinal);
                string block = end < 0 ? text.Substring(at) : text.Substring(at, end - at);
                int forbiddenAt = block.IndexOf("\nforbidden", StringComparison.Ordinal);
                Assert.True(forbiddenAt > 0, lane.Spec + ": no forbidden list after required");
                string required = block.Substring(0, forbiddenAt), forbidden = block.Substring(forbiddenAt);
                foreach (string t in lane.Required)
                    Assert.True(required.Contains(Toml(t)), lane.Spec + ": required token missing: " + Toml(t));
                foreach (string t in lane.Forbidden)
                    Assert.True(forbidden.Contains(Toml(t)), lane.Spec + ": forbidden token missing: " + Toml(t));

                logLines.Clear();
                Assert.True(LoadAndPass(HostDir(lane.Host), force: true), lane.Host);
                string log = string.Join("\n", logLines);
                foreach (string t in lane.Required)
                    Assert.True(Regex.IsMatch(log, t), lane.Spec + ": required token does not match the version-4 pass log: " + t);
                foreach (string t in lane.Forbidden)
                    Assert.False(Regex.IsMatch(log, t), lane.Spec + ": forbidden token matches the version-4 pass log: " + t);
                output.WriteLine(lane.Spec + ": " + string.Join(" | ", logLines.Where(l =>
                    l.Contains("Split rules v4: judged") || l.Contains("Organized: rows=") || l.Contains("Maneuver cut placed:"))));
            }
            OptimizerRepeatPassSweepTests.Reset();
        }
    }
}
