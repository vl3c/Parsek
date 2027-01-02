using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Split rule version 4, build step 1 (design-split-rule-v4.md 1.4, 7.3 step 1): the frozen
    /// proof. Two halves, both required (1.5: AND, never OR):
    ///
    /// 1. The source pin: every member of RecordingOptimizer.SplitRules.cs (version 2, the pass
    ///    map, the stamps) and RecordingOptimizer.BurnCuts.cs (version 3, the six named helpers
    ///    among them), and the version-1 predicate family of RecordingOptimizer.cs, comment
    ///    stripped and whitespace collapsed, hashed and pinned in
    ///    SplitRulePins/frozen-members.txt. Any change to a body, a new or removed member, or a
    ///    member moved between files reds.
    /// 2. The row pins: every committed fixture loaded, forced to version 2 and to version 3,
    ///    run through the real CommittedListOptimizer.RunOptimizationPass, its rows (tree, id,
    ///    start and end UT, role) pinned in SplitRulePins/rows-v2.txt and rows-v3.txt. A row the
    ///    pass made carries a fresh Guid, so it is written as "new".
    ///
    /// A deliberate change re-pins with PARSEK_SPLIT_PINS_WRITE=1 and is named in the commit;
    /// the dispatch members design 1.5 lists (UsesBurnCutRules, the two stamps) are expected to
    /// re-pin in build step 4, and SplitRuleVersionCurrent in build step 5 (the flip to 4), with
    /// the row pins unchanged as the proof.
    /// </summary>
    [Collection("Sequential")]
    public class SplitRuleFrozenProofTests : IDisposable
    {
        private const string WriteEnv = "PARSEK_SPLIT_PINS_WRITE";

        /// <summary>The version-1 predicate family inside RecordingOptimizer.cs (design 1.4:
        /// `IsSplittableEnvOrBodyBoundary` and what its version-1 body reads).</summary>
        internal static readonly string[] VersionOneMembers =
        {
            "BriefSectionMaxSeconds",
            "IsSplittableEnvOrBodyBoundary",
            "IsGrazePattern",
            "IsSurfaceGrazePattern",
            "IsSurfaceGrazeBriefClass",
            "IsLaunchSiteStart",
            "FindLaunchSiteDepartureSection",
            "IsLaunchSiteDepartureBoundary",
            "SectionBodyChanged",
            "ShouldKeepCohesiveCrossBodyExoCoast",
            "GetSectionBody",
            "GetSectionBody#2",
            "SplitEnvironmentClass",
        };

        /// <summary>The six helpers design 1.4 names (4.8.2 and 4.9 list them).</summary>
        internal static readonly string[] SixNamedHelpers =
        {
            "IsBurnSection", "ExtendBurnRun", "BurnMergeGapSeconds", "BurnCorrectionRelSma",
            "FindCoastElements", "OrbitAlreadyReaches",
        };

        public SplitRuleFrozenProofTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            OptimizerRepeatPassSweepTests.Reset();
        }

        public void Dispose()
        {
            OptimizerRepeatPassSweepTests.Reset();
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
        }

        private static string PinPath(string name) => Path.Combine(
            OptimizerRepeatPassSweepTests.RepoRoot(), "Source", "Parsek.Tests", "SplitRulePins", name);

        private static bool Writing => Environment.GetEnvironmentVariable(WriteEnv) == "1";

        // ------------------------------------------------------------------ the source pin

        internal static List<string> CurrentMemberPins()
        {
            string dir = Path.Combine(OptimizerRepeatPassSweepTests.RepoRoot(), "Source", "Parsek", "Recording");
            var lines = new List<string>();
            foreach (string file in new[] { "RecordingOptimizer.SplitRules.cs", "RecordingOptimizer.BurnCuts.cs" })
                foreach (KeyValuePair<string, string> m in FrozenSource.Members(File.ReadAllText(Path.Combine(dir, file)), "RecordingOptimizer"))
                    lines.Add(file + "|" + m.Key + "|" + FrozenSource.Hash(m.Value));
            Dictionary<string, string> v1 = FrozenSource.Members(
                File.ReadAllText(Path.Combine(dir, "RecordingOptimizer.cs")), "RecordingOptimizer")
                .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
            foreach (string name in VersionOneMembers)
                lines.Add("RecordingOptimizer.cs|" + name + "|"
                    + (v1.TryGetValue(name, out string body) ? FrozenSource.Hash(body) : "MISSING"));
            return lines;
        }

        [Fact]
        public void FrozenMembers_SourceHashesEqualThePins()
        {
            List<string> now = CurrentMemberPins();
            string path = PinPath("frozen-members.txt");
            if (Writing)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, string.Join("\n", now) + "\n");
            }
            List<string> pinned = File.ReadAllLines(path).Where(l => l.Length > 0).ToList();
            var added = now.Except(pinned, StringComparer.Ordinal).ToList();
            var removed = pinned.Except(now, StringComparer.Ordinal).ToList();
            Assert.True(added.Count == 0 && removed.Count == 0,
                "a frozen split rule member changed (design-split-rule-v4.md 1.4); now: "
                + string.Join("; ", added) + " | pinned: " + string.Join("; ", removed));
            Assert.DoesNotContain(now, l => l.EndsWith("|MISSING", StringComparison.Ordinal));
            foreach (string helper in SixNamedHelpers)
                Assert.Contains(now, l => l.StartsWith("RecordingOptimizer.BurnCuts.cs|" + helper + "|", StringComparison.Ordinal));
            Assert.True(now.Count >= 60, "the member split found " + now.Count + " members");
        }

        [Fact]
        public void FrozenSource_StripsCommentsNotStrings_AndSplitsMembers()
        {
            const string src = "namespace N { static partial class K {\n"
                + "  // a comment\n"
                + "  internal const double A = 1.0; /* block */\n"
                + "  private static string B(int x) { return \"// not a comment\" + @\"\"\"/*\" + '\\''; }\n"
                + "  private static int B(string s) => s.Length;\n"
                + "  [Obsolete] internal static List<int> C<T>(T t) { if (t == null) { return null; } return new List<int>(); }\n"
                + "  internal sealed class D : E { int f; }\n"
                + "  internal static int P { get; } = 3;\n"
                + "  private static readonly Func<int, int> Q = v => { return v; };\n"
                + "} }";
            List<KeyValuePair<string, string>> m = FrozenSource.Members(src, "K");
            Assert.Equal(new[] { "A", "B", "B#2", "C", "D", "P", "Q" }, m.Select(kv => kv.Key).ToArray());
            Assert.Contains("\"// not a comment\"", m[1].Value);
            Assert.Contains("@\"\"\"/*\"", m[1].Value);
            Assert.DoesNotContain("block", m[0].Value);
            Assert.EndsWith("= 3;", m[5].Value);
            Assert.EndsWith("};", m[6].Value);
            // Comment edits and re-indentation leave the hash alone; a token change does not.
            string a = FrozenSource.Hash(FrozenSource.Members("class K { int F() { return 1; } }", "K")[0].Value);
            string b = FrozenSource.Hash(FrozenSource.Members("class K {\r\n  // why\r\n  int F()\r\n  {\r\n    return 1; /* x */\r\n  }\r\n}", "K")[0].Value);
            string c = FrozenSource.Hash(FrozenSource.Members("class K { int F() { return 2; } }", "K")[0].Value);
            Assert.Equal(a, b);
            Assert.NotEqual(a, c);
            // Review note (step 3): a string nested in an interpolation hole is a string, so a
            // "//" in it hides nothing after it on the line, in a regular and a verbatim one.
            foreach (string open in new[] { "$\"", "$@\"", "@$\"" })
            {
                string h1 = FrozenSource.Hash(FrozenSource.Members("class K { string F(string x) { var s = " + open + "a{x ?? \"//\"}b{{c}}\"; return s + 1; } }", "K")[0].Value);
                string h2 = FrozenSource.Hash(FrozenSource.Members("class K { string F(string x) { var s = " + open + "a{x ?? \"//\"}b{{c}}\"; return s + 2; } }", "K")[0].Value);
                Assert.NotEqual(h1, h2);
            }
            Assert.Equal("int F() { var s = $\"a{(x ? \"/*\" : \"y\")}\"; }",
                FrozenSource.Collapse(FrozenSource.StripComments("int F() { var s = $\"a{(x ? \"/*\" : \"y\")}\"; } // gone")));
        }

        // ------------------------------------------- the unversioned rules (gaps 3 to 5)

        /// <summary>
        /// Todo COMMITTED-ROW-IMMUTABILITY-GAPS gaps 3 and 4: the optimizer rules that carry no
        /// split rule version (the merge conditions, the boring-tail trim, the checkpoint
        /// normalizer, the role re-read, the split scan's driver and the settings hold) are
        /// frozen the way the split predicate is: their comment-stripped source is pinned in
        /// SplitRulePins/unversioned-members.txt, and the rows every fixture gets from them at
        /// version 1 in rows-v1.txt (versions 2 and 3 have rows-v2.txt / rows-v3.txt). A change
        /// to one re-organizes every row of split rules 1 to 3 on its next cold load, so it reds
        /// here and must be made as a new split rule version (docs/parsek-flight-recorder-design.md
        /// 14.1), never an edit of the shared body.
        /// </summary>
        internal static readonly (string File, string Class, string[] Names)[] UnversionedMembers =
        {
            ("Recording/RecordingOptimizer.cs", "RecordingOptimizer", new[]
            {
                "CanAutoMerge", "PairIsHeldByLiveReFlyMerge", "IsSupersededForOptimizer", "TryGetHeldReason",
                "CanAutoSplitIgnoringGhostTriggers", "SplitHalvesCarryPayload", "FindMergeCandidates",
                "FindSplitCandidatesForOptimizer", "MergeInto", "HasPlayerLoopRange",
                "CanMergeContinuousEvaAtmoSurfaceBoundary", "ShouldKeepContinuousEvaAtmoSurfaceTogether",
                "GroupsEqual",
            }),
            ("Recording/RecordingOptimizer.TailTrim.cs", "RecordingOptimizer", null),
            ("Recording/RecordingOptimizer.TailBeside.cs", "RecordingOptimizer", null),
            ("Recording/RecordingOptimizer.SettingsHold.cs", "RecordingOptimizer", null),
            ("Recording/OrbitSegmentCheckpointBridge.cs", "OrbitSegmentCheckpointBridge", null),
            ("Recording/CommittedListOptimizer.cs", "CommittedListOptimizer", new[]
            {
                "RunMergeSplitToFixedPoint", "ReReadRowRoles", "TrimBoringTailsForOptimization",
                "DescribeTrimHold", "BuildSettingsHoldSkip", "CopySplitIdentityFields",
            }),
            ("Ghost/GhostingTriggerClassifier.cs", "GhostingTriggerClassifier", new[] { "HasGhostingTriggerEvents" }),
        };

        internal static List<string> CurrentUnversionedPins()
        {
            string root = Path.Combine(OptimizerRepeatPassSweepTests.RepoRoot(), "Source", "Parsek");
            var lines = new List<string>();
            foreach (var entry in UnversionedMembers)
            {
                List<KeyValuePair<string, string>> members = FrozenSource.Members(
                    File.ReadAllText(Path.Combine(root, entry.File)), entry.Class);
                if (entry.Names == null)
                {
                    foreach (KeyValuePair<string, string> m in members)
                        lines.Add(entry.File + "|" + m.Key + "|" + FrozenSource.Hash(m.Value));
                    continue;
                }
                Dictionary<string, string> byName = members.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
                foreach (string name in entry.Names)
                    lines.Add(entry.File + "|" + name + "|"
                        + (byName.TryGetValue(name, out string body) ? FrozenSource.Hash(body) : "MISSING"));
            }
            return lines;
        }

        // catches: an edit of a merge condition, the tail trim, the checkpoint normalizer, the
        // role re-read or the settings hold that would re-organize rows of split rules 1 to 3.
        [Fact]
        public void UnversionedRules_SourceHashesEqualThePins()
        {
            List<string> now = CurrentUnversionedPins();
            string path = PinPath("unversioned-members.txt");
            if (Writing)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, string.Join("\n", now) + "\n");
            }
            List<string> pinned = File.ReadAllLines(path).Where(l => l.Length > 0).ToList();
            var added = now.Except(pinned, StringComparer.Ordinal).ToList();
            var removed = pinned.Except(now, StringComparer.Ordinal).ToList();
            Assert.True(added.Count == 0 && removed.Count == 0,
                "an unversioned optimizer rule changed (todo COMMITTED-ROW-IMMUTABILITY-GAPS gap 3: make it a new "
                + "split rule version); now: " + string.Join("; ", added) + " | pinned: " + string.Join("; ", removed));
            Assert.DoesNotContain(now, l => l.EndsWith("|MISSING", StringComparison.Ordinal));
            Assert.Contains(now, l => l.StartsWith("Recording/OrbitSegmentCheckpointBridge.cs|EnsureCheckpointSectionsForTopLevelOrbitSegments|", StringComparison.Ordinal));
            Assert.Contains(now, l => l.StartsWith("Recording/RecordingOptimizer.TailTrim.cs|TrimBoringTailInternal|", StringComparison.Ordinal));
        }

        /// <summary>Every committed tree serialized through the production codecs, sorted by tree
        /// id: the tree node (every recording's metadata, role, version, settings hold, branch
        /// points) as text, and each recording's trajectory as the hash of the bytes the save's
        /// binary sidecar writer encodes (points, orbit segments, part / flag / segment events and
        /// track sections, every number bit for bit). The format-2 body is used for every
        /// recording because it is the one the writer hands out without touching the disk; it is
        /// lossless on every fixture (TrajectorySidecarV2Tests.LosslessContract_*). Formatting the
        /// same trajectories as text was most of this class's time and of its memory.</summary>
        internal static string SerializeCommittedTrees()
        {
            var sb = new StringBuilder();
            using (var sha = SHA256.Create())
            foreach (RecordingTree tree in RecordingStore.CommittedTrees.OrderBy(t => t.Id, StringComparer.Ordinal))
            {
                var node = new ConfigNode("RECORDING_TREE");
                tree.Save(node);
                AppendNodeText(sb, node, "");
                sb.Append('\n');
                foreach (Recording rec in tree.Recordings.Values.OrderBy(r => r.RecordingId, StringComparer.Ordinal))
                {
                    // Every writer does this first (it is part of what a save leaves in memory).
                    RecordingStore.EnsureCheckpointSectionsForTopLevelOrbitSegments(
                        rec, markDirty: false, context: "SerializeCommittedTrees");
                    TrajectorySidecarV2.WritePlan plan = TrajectorySidecarV2.PlanWrite(rec);
                    byte[] body = TrajectorySidecarV2.EncodeBody(rec, plan);
                    sb.Append(rec.RecordingId).Append(' ').Append(plan.HeaderFlags).Append(' ').Append(body.Length)
                        .Append(' ').Append(Convert.ToBase64String(sha.ComputeHash(body))).Append('\n');
                }
            }
            return sb.ToString();
        }

        /// <summary>Appends exactly the text ConfigNode.ToString() returns for
        /// <paramref name="node"/> (stock ToStringRecursive: the name, " (id)" unless the id is
        /// "", " // comment" when there is one, the braces, each value as "name = value" one tab
        /// in, each child node recursively), into one builder. Stock builds the same text by
        /// concatenating a new string per value, which is quadratic in the node's size and was
        /// most of this class's time on the long trajectories.</summary>
        internal static void AppendNodeText(StringBuilder sb, ConfigNode node, string indent)
        {
            sb.Append(indent).Append(node.name);
            if (node.id != "") sb.Append(" (").Append(node.id).Append(')');
            if (!string.IsNullOrEmpty(node.comment)) sb.Append(" // ").Append(node.comment);
            sb.Append('\n').Append(indent).Append("{\n");
            string inner = indent + "\t";
            for (int i = 0; i < node.values.Count; i++)
            {
                ConfigNode.Value v = node.values[i];
                sb.Append(inner).Append(v.name).Append(" = ").Append(v.value);
                if (!string.IsNullOrEmpty(v.comment)) sb.Append(" // ").Append(v.comment);
                sb.Append('\n');
            }
            for (int i = 0; i < node.nodes.Count; i++)
                AppendNodeText(sb, node.nodes[i], inner);
            sb.Append(indent).Append("}\n");
        }

        // Todo COMMITTED-ROW-IMMUTABILITY-GAPS: a save already at the pass's fixed point loads
        // byte-identically. Every fixture forced to version 1, 2 and 3 is settled by one pass (the
        // commit's, or the first cold load's catch-up) and serialized; a second pass, a later cold
        // load, must leave every tree node and trajectory byte-equal. The forced fixtures carry
        // player settings only as recorded, so this also proves the settings hold stamps nothing a
        // settled save did not already refuse.
        // catches: a pass that rewrites a settled row of split rules 1 to 3 (a re-read role, a
        // re-trimmed tail, a normalizer that is not idempotent, a hold bit added on a reload).
        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        public void FixedPointSave_ASecondPassLeavesEveryTreeByteEqual(int version)
        {
            Sweep sweep = SweepAt(version);
            int fixtures = sweep.Fixtures;
            IReadOnlyList<string> moved = sweep.Moved;
            Assert.True(fixtures >= 50, "fixtures=" + fixtures);
            Assert.True(moved.Count == 0, "a second pass changed the saved bytes of " + moved.Count
                + " settled fixture(s) at version " + version + ": " + string.Join(", ", moved));
        }

        // ------------------------------------------------------------------ the row pins

        /// <summary>What one walk over the fixtures at a forced version gives every cell of this
        /// class that reads that version: the rows after the first pass and after the second
        /// (<see cref="RowsAfterPass"/>), and for versions 1 to 3 the fixtures whose serialized
        /// trees the second pass changed. Strings and counts only, so no loaded recording
        /// outlives the walk.</summary>
        internal sealed class Sweep
        {
            internal int Fixtures;
            internal IReadOnlyList<string> RowsAfterOnePass;
            internal IReadOnlyList<string> RowsAfterTwoPasses;
            internal IReadOnlyList<string> Moved;
        }

        private static readonly object SweepGate = new object();
        private static readonly Dictionary<int, Sweep> Sweeps = new Dictionary<int, Sweep>();

        /// <summary>The walk at <paramref name="forcedVersion"/>, run once per test process and
        /// shared by the cells that read it. Each fixture is loaded fresh, forced, run through
        /// the real pass, its rows read, its trees serialized (versions 1 to 3), run through a
        /// second pass and read again: the same steps, in the same order, as
        /// RowsAfterPass(version, 1), RowsAfterPass(version, 2) and the fixed-point walk each
        /// took on its own. Reading rows or serializing changes no recording, so one walk gives
        /// all three. A walk that throws is not kept, so every cell that reads it throws.</summary>
        internal static Sweep SweepAt(int forcedVersion)
        {
            lock (SweepGate)
            {
                if (Sweeps.TryGetValue(forcedVersion, out Sweep done)) return done;
                bool serialize = forcedVersion != SplitRuleV4.Version;
                var once = new List<string>();
                var twice = new List<string>();
                var moved = new List<string>();
                int fixtures = 0;
                string root = OptimizerRepeatPassSweepTests.RepoRoot();
                // Only version 4 judges lines; the other versions never call the encounter test.
                EncounterMemo memo = forcedVersion == SplitRuleV4.Version ? new EncounterMemo() : null;
                try
                {
                    foreach (string saveDir in OptimizerRepeatPassSweepTests.FixtureSaveDirs())
                    {
                        OptimizerRepeatPassSweepTests.Reset();
                        if (OptimizerRepeatPassSweepTests.LoadFixture(saveDir) == 0) continue;
                        fixtures++;
                        var before = new HashSet<string>(
                            RecordingStore.CommittedRecordings.Select(r => r.RecordingId), StringComparer.Ordinal);
                        RecordingOptimizer.ForceSplitRuleVersionForTesting(
                            RecordingStore.CommittedRecordings.ToList(), forcedVersion);
                        if (forcedVersion == SplitRuleV4.Version)
                        {
                            // Version 4 (current since build step 5; the hook keeps the cell independent of it), every
                            // row pending as its first stamp leaves it, the commit's marker per tree.
                            SplitRuleV4.CurrentVersionForTesting = SplitRuleV4.Version;
                            foreach (Recording r in RecordingStore.CommittedRecordings) r.SplitPending = true;
                            foreach (RecordingTree t in RecordingStore.CommittedTrees) SplitRuleV4.MarkCommitEnds(t, null);
                        }
                        string header = "# " + saveDir.Substring(root.Length).TrimStart('/', '\\').Replace('\\', '/');
                        CommittedListOptimizer.RunOptimizationPass();
                        once.Add(header);
                        once.AddRange(RowLines(before, forcedVersion));
                        string settled = serialize ? SerializeCommittedTrees() : null;
                        CommittedListOptimizer.RunOptimizationPass();
                        twice.Add(header);
                        twice.AddRange(RowLines(before, forcedVersion));
                        if (serialize && SerializeCommittedTrees() != settled)
                            moved.Add(Path.GetFileName(saveDir));
                    }
                }
                finally
                {
                    memo?.Dispose();
                    OptimizerRepeatPassSweepTests.Reset();
                }
                var sweep = new Sweep
                {
                    Fixtures = fixtures,
                    RowsAfterOnePass = once.AsReadOnly(),
                    RowsAfterTwoPasses = twice.AsReadOnly(),
                    Moved = moved.AsReadOnly(),
                };
                Sweeps[forcedVersion] = sweep;
                return sweep;
            }
        }

        private static IEnumerable<string> RowLines(HashSet<string> before, int forcedVersion)
        {
            return RecordingStore.CommittedRecordings
                .Select(r => string.Join("|",
                    r.TreeId ?? "",
                    before.Contains(r.RecordingId) ? r.RecordingId : "new",
                    r.StartUT.ToString("R", CultureInfo.InvariantCulture),
                    r.EndUT.ToString("R", CultureInfo.InvariantCulture),
                    r.SegmentRole ?? "")
                    + (forcedVersion == SplitRuleV4.Version ? (r.SplitPending ? "|pending" : "") + (r.SplitCommitEnd ? "|end" : "") : ""))
                .OrderBy(l => l, StringComparer.Ordinal)
                .ToList();
        }

        /// <summary>Every fixture's rows after <paramref name="passes"/> (1 or 2) real passes at
        /// the forced version, each fixture headed by its path.</summary>
        internal static List<string> RowsAfterPass(int forcedVersion, out int fixtures, int passes = 1)
        {
            if (passes != 1 && passes != 2)
                throw new ArgumentOutOfRangeException(nameof(passes), passes, "the shared walk reads one or two passes");
            Sweep sweep = SweepAt(forcedVersion);
            fixtures = sweep.Fixtures;
            return new List<string>(passes == 1 ? sweep.RowsAfterOnePass : sweep.RowsAfterTwoPasses);
        }

        private static void AssertRowPins(int version, string file)
        {
            List<string> now = RowsAfterPass(version, out int fixtures);
            string path = PinPath(file);
            if (Writing)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, string.Join("\n", now) + "\n");
            }
            Assert.True(fixtures >= 50, "the row pins must cover the fixture inventory (covered " + fixtures + ")");
            List<string> pinned = File.ReadAllLines(path).Where(l => l.Length > 0).ToList();
            int first = 0;
            while (first < now.Count && first < pinned.Count && now[first] == pinned[first]) first++;
            Assert.True(now.Count == pinned.Count && first == now.Count,
                "version-" + version + " rows moved (design-split-rule-v4.md 7.3 step 1): first difference at line "
                + (first + 1) + ": now '" + (first < now.Count ? now[first] : "<end>") + "', pinned '"
                + (first < pinned.Count ? pinned[first] : "<end>") + "' (" + now.Count + " lines against " + pinned.Count + ")");
        }

        // Todo COMMITTED-ROW-IMMUTABILITY-GAPS gap 3: the version-1 rows (merge, trim, normalizer
        // and the version-1 split) every fixture gets, pinned like the version-2 and 3 rows.
        [Fact]
        public void RowPins_ForcedToVersionOne_EveryFixtureAfterThePass()
        {
            AssertRowPins(RecordingOptimizer.SplitRuleVersionLegacy, "rows-v1.txt");
        }

        [Fact]
        public void RowPins_ForcedToVersionTwo_EveryFixtureAfterThePass()
        {
            AssertRowPins(RecordingOptimizer.SplitRuleVersionPassRules, "rows-v2.txt");
        }

        [Fact]
        public void RowPins_ForcedToVersionThree_EveryFixtureAfterThePass()
        {
            AssertRowPins(RecordingOptimizer.SplitRuleVersionBurnCuts, "rows-v3.txt");
        }

        // Build step 4 (7.3): every fixture's rows forced to version 4 (pending, the commit's
        // marker) after one real pass with the current version raised by the test hook.
        [Fact]
        public void RowPins_ForcedToVersionFour_EveryFixtureAfterThePass()
        {
            AssertRowPins(SplitRuleV4.Version, "rows-v4.txt");
        }

        // Build step 4 (7.3, 3.9 "Fixed point"): a second pass over the organized rows finds no
        // pending row and changes nothing, on every fixture.
        // catches: an organized row merged, cut, re-named or trimmed by a later pass.
        [Fact]
        public void RowPins_ForcedToVersionFour_ASecondPassChangesNothing()
        {
            List<string> once = RowsAfterPass(SplitRuleV4.Version, out int fixtures);
            List<string> twice = RowsAfterPass(SplitRuleV4.Version, out _, passes: 2);
            Assert.True(fixtures >= 50, "fixtures=" + fixtures);
            Assert.Equal(once, twice);
            Assert.DoesNotContain(once, l => l.EndsWith("|pending", StringComparison.Ordinal) || l.EndsWith("|end", StringComparison.Ordinal));
        }
    }

    /// <summary>The comment-stripping member splitter behind the frozen source pin. A lexer, not
    /// a regex: string, verbatim string and character literals are kept whole, so a `//` inside
    /// a literal is code and a comment never reads as code.</summary>
    internal static class FrozenSource
    {
        internal static string StripComments(string src)
        {
            var sb = new StringBuilder(src.Length);
            int i = 0;
            Lex(src, ref i, sb, false);
            return sb.ToString();
        }

        /// <summary>Copies code, dropping comments and keeping every literal whole. Inside an
        /// interpolation hole (<paramref name="inHole"/>) it stops at the hole's closing brace,
        /// so a string nested in a hole (<c>$"{x ?? "//"}"</c>) is lexed as a string and a
        /// <c>//</c> in it never reads as a comment.</summary>
        private static void Lex(string src, ref int i, StringBuilder sb, bool inHole)
        {
            int n = src.Length, depth = 0;
            while (i < n)
            {
                char ch = src[i];
                char nx = i + 1 < n ? src[i + 1] : '\0';
                if (inHole)
                {
                    if (ch == '{') depth++;
                    else if (ch == '}' && depth-- == 0) return;
                }
                if (ch == '/' && nx == '/')
                {
                    while (i < n && src[i] != '\n') i++;
                    continue;
                }
                if (ch == '/' && nx == '*')
                {
                    i += 2;
                    while (i < n && !(src[i] == '*' && i + 1 < n && src[i + 1] == '/')) i++;
                    i = Math.Min(n, i + 2);
                    sb.Append(' ');
                    continue;
                }
                bool interpolated = (ch == '$' && (nx == '"' || nx == '@')) || (ch == '@' && nx == '$');
                if (interpolated)
                {
                    int q = src.IndexOf('"', i);
                    bool verbatimI = src.IndexOf('@', i, q - i) >= 0;
                    sb.Append(src, i, q - i + 1);
                    i = q + 1;
                    CopyInterpolated(src, ref i, sb, verbatimI);
                    continue;
                }
                if (ch == '@' && nx == '"')
                {
                    sb.Append("@\"");
                    i += 2;
                    while (i < n)
                    {
                        if (src[i] == '"' && i + 1 < n && src[i + 1] == '"') { sb.Append("\"\""); i += 2; continue; }
                        sb.Append(src[i]);
                        if (src[i++] == '"') break;
                    }
                    continue;
                }
                if (ch == '"' || ch == '\'')
                {
                    sb.Append(ch);
                    i++;
                    while (i < n)
                    {
                        if (src[i] == '\\' && i + 1 < n) { sb.Append(src, i, 2); i += 2; continue; }
                        sb.Append(src[i]);
                        if (src[i++] == ch) break;
                    }
                    continue;
                }
                sb.Append(ch);
                i++;
            }
        }

        /// <summary>The text of an interpolated string after its opening quote, through its
        /// closing quote: literal text as it is (<c>{{</c>, <c>}}</c>, escapes, <c>""</c> in a
        /// verbatim one), and each hole lexed as code.</summary>
        private static void CopyInterpolated(string src, ref int i, StringBuilder sb, bool verbatim)
        {
            int n = src.Length;
            while (i < n)
            {
                char ch = src[i];
                char nx = i + 1 < n ? src[i + 1] : '\0';
                if ((ch == '{' && nx == '{') || (ch == '}' && nx == '}')) { sb.Append(ch).Append(nx); i += 2; continue; }
                if (ch == '{')
                {
                    sb.Append('{');
                    i++;
                    Lex(src, ref i, sb, true);
                    if (i < n) { sb.Append('}'); i++; }
                    continue;
                }
                if (!verbatim && ch == '\\' && i + 1 < n) { sb.Append(src, i, 2); i += 2; continue; }
                if (verbatim && ch == '"' && nx == '"') { sb.Append("\"\""); i += 2; continue; }
                sb.Append(ch);
                i++;
                if (ch == '"') return;
            }
        }

        internal static string Collapse(string s)
        {
            var sb = new StringBuilder(s.Length);
            bool space = false;
            foreach (char c in s)
            {
                if (char.IsWhiteSpace(c)) { space = sb.Length > 0; continue; }
                if (space) sb.Append(' ');
                space = false;
                sb.Append(c);
            }
            return sb.ToString();
        }

        internal static string Hash(string member)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes(member));
                return BitConverter.ToString(h, 0, 12).Replace("-", "").ToLowerInvariant();
            }
        }

        /// <summary>The members of <paramref name="className"/>'s body in source order, each
        /// comment stripped and whitespace collapsed, keyed by name (an overload gets `#2`,
        /// `#3` in order). Literals are already masked out of the brace count by the lexer's
        /// rules, so the walk below counts braces only outside literals.</summary>
        internal static List<KeyValuePair<string, string>> Members(string source, string className)
        {
            string s = StripComments(source.Replace("\r", ""));
            int at = s.IndexOf("class " + className, StringComparison.Ordinal);
            if (at < 0) return new List<KeyValuePair<string, string>>();
            int open = s.IndexOf('{', at);
            var result = new List<KeyValuePair<string, string>>();
            var seen = new Dictionary<string, int>(StringComparer.Ordinal);
            int i = open + 1, start = i, depth = 0;
            while (i < s.Length)
            {
                char c = s[i];
                if (c == '"' || c == '\'' || (c == '@' && i + 1 < s.Length && s[i + 1] == '"'))
                {
                    i = SkipLiteral(s, i);
                    continue;
                }
                if (c == '{' || c == '(' || c == '[') depth++;
                else if (c == ')' || c == ']') depth--;
                else if (c == '}')
                {
                    if (depth == 0) break; // the class body ends
                    depth--;
                    if (depth == 0)
                    {
                        int k = i + 1;
                        while (k < s.Length && char.IsWhiteSpace(s[k])) k++;
                        bool continues = k < s.Length && (s[k] == '=' || s[k] == ';' || s[k] == ')' || s[k] == ',' || s[k] == '.');
                        if (!continues && !HasTopLevelAssign(s, start, i))
                        {
                            Add(result, seen, s.Substring(start, i + 1 - start));
                            start = i + 1;
                        }
                    }
                }
                else if (c == ';' && depth == 0)
                {
                    Add(result, seen, s.Substring(start, i + 1 - start));
                    start = i + 1;
                }
                i++;
            }
            return result;
        }

        private static int SkipLiteral(string s, int i)
        {
            if (s[i] == '@')
            {
                i += 2;
                while (i < s.Length)
                {
                    if (s[i] == '"' && i + 1 < s.Length && s[i + 1] == '"') { i += 2; continue; }
                    if (s[i++] == '"') break;
                }
                return i;
            }
            char q = s[i++];
            while (i < s.Length)
            {
                if (s[i] == '\\') { i += 2; continue; }
                if (s[i++] == q) break;
            }
            return i;
        }

        /// <summary>A member whose head holds a top-level `=` before its first brace is a field
        /// or property initializer with a lambda or object body: it ends at its `;`.</summary>
        private static bool HasTopLevelAssign(string s, int from, int to)
        {
            int depth = 0;
            for (int i = from; i < to; i++)
            {
                char c = s[i];
                if (c == '(' || c == '[' || c == '<') depth++;
                else if (c == ')' || c == ']' || c == '>') depth--;
                else if (c == '{') return false;
                else if (c == '=' && depth == 0 && i + 1 < to && s[i + 1] != '>' && s[i + 1] != '=' && s[i - 1] != '=' && s[i - 1] != '!' && s[i - 1] != '<' && s[i - 1] != '>')
                    return true;
            }
            return false;
        }

        private static void Add(List<KeyValuePair<string, string>> result, Dictionary<string, int> seen, string text)
        {
            string body = Collapse(text);
            if (body.Length == 0 || body == ";") return;
            string name = NameOf(body);
            seen.TryGetValue(name, out int count);
            seen[name] = ++count;
            result.Add(new KeyValuePair<string, string>(count == 1 ? name : name + "#" + count, body));
        }

        private static readonly string[] TypeKeywords = { "class", "struct", "enum", "interface" };

        private static string NameOf(string body)
        {
            var words = new List<string>();
            int i = 0, angle = 0;
            while (i < body.Length)
            {
                char c = body[i];
                if (c == '[' && words.Count == 0 || c == '[' && angle == 0 && words.Count > 0 && words[words.Count - 1] == "]")
                {
                    int d = 0;
                    for (; i < body.Length; i++)
                    {
                        if (body[i] == '[') d++;
                        else if (body[i] == ']' && --d == 0) { i++; break; }
                    }
                    continue;
                }
                if (c == '<') { angle++; i++; continue; }
                if (c == '>') { angle--; i++; continue; }
                if (angle == 0 && (c == '(' || c == '=' || c == '{' || c == ';' || c == ':')) break;
                if (char.IsLetterOrDigit(c) || c == '_')
                {
                    int j = i;
                    while (j < body.Length && (char.IsLetterOrDigit(body[j]) || body[j] == '_')) j++;
                    if (angle == 0) words.Add(body.Substring(i, j - i));
                    i = j;
                    continue;
                }
                i++;
            }
            for (int k = 0; k + 1 < words.Count; k++)
                if (Array.IndexOf(TypeKeywords, words[k]) >= 0) return words[k + 1];
            return words.Count > 0 ? words[words.Count - 1] : "?";
        }
    }
}
