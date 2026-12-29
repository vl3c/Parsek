using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Build step 4 of split rule version 4 (docs/dev/design-split-rule-v4.md 7.3 step 4): the
    /// dispatch behind <see cref="RecordingOptimizer.SplitRuleVersionManeuverCuts"/>, current
    /// since step 5. The cells written before the flip set the current version to 4 through the
    /// test-only hook <see cref="SplitRuleV4.CurrentVersionForTesting"/> (reset by
    /// <see cref="OptimizerRepeatPassSweepTests.Reset"/>), which now changes nothing; a cell
    /// that pins the version-3 stamps forces 3 through it. They run the real
    /// <see cref="CommittedListOptimizer.RunOptimizationPass()"/>, the real stamps and the real
    /// <see cref="RecordingOptimizer.CanAutoMerge"/>.
    /// </summary>
    public partial class SplitRuleV4JudgmentTests
    {
        // ------------------------------------------------------------------ helpers

        /// <summary>A tree committed the way the commit stamps it (1.6): every row unstamped,
        /// then the real first stamp at version 4 (pending), the commit's marker, then the
        /// store. Returns the tree as stored.</summary>
        private static RecordingTree CommitAtVersion4(RecordingTree tree, IList<RecordingSupersedeRelation> rels = null)
        {
            SplitRuleV4.CurrentVersionForTesting = SplitRuleV4.Version;
            return CommitWithItsStamp(tree, rels);
        }

        // The version is the running system's (SplitRuleV4.VersionForNewRows).
        private static RecordingTree CommitWithItsStamp(RecordingTree tree, IList<RecordingSupersedeRelation> rels = null)
        {
            foreach (Recording r in tree.Recordings.Values)
            {
                r.TreeId = tree.Id;
                r.SplitRuleVersion = RecordingOptimizer.SplitRuleVersionUnset;
                r.SplitPending = false;
                r.SplitCommitEnd = false;
                Assert.True(RecordingOptimizer.StampSplitRulesAtCommit(r, "v4 cell"));
            }
            SplitRuleV4.MarkCommitEnds(tree, rels);
            RecordingStore.AddCommittedTreeForTesting(tree);
            foreach (Recording r in tree.Recordings.Values.OrderBy(r => r.StartUT).ToList())
                RecordingStore.AddRecordingWithTreeForTesting(r);
            return tree;
        }

        private static RecordingTree Stored(string treeId) => SplitRuleV4Phase0Tests.Trees().Single(t => t.Id == treeId);

        private static string F3(double ut) => ut.ToString("F3", CultureInfo.InvariantCulture);

        /// <summary>The start of every row of the tree that is not where its vessel's first row
        /// starts: the row boundaries the pass made.</summary>
        private static SortedSet<string> RowCuts(RecordingTree tree)
        {
            var firsts = new HashSet<string>(tree.Recordings.Values.GroupBy(r => r.ChainId ?? r.RecordingId)
                .Select(g => g.OrderBy(r => r.StartUT).First().RecordingId), StringComparer.Ordinal);
            return new SortedSet<string>(tree.Recordings.Values.Where(r => !firsts.Contains(r.RecordingId))
                .Select(r => F3(r.StartUT)), StringComparer.Ordinal);
        }

        private static string RowsWithFlags(RecordingTree tree)
            => RowSummary(tree) + "\n" + string.Join(",", tree.Recordings.Values.OrderBy(r => r.StartUT)
                .Select(r => (r.SplitPending ? "P" : "-") + (r.SplitCommitEnd ? "E" : "-")));

        /// <summary>The rows the version-2 pass leaves of a shape (its version-2 boundaries).</summary>
        private static SortedSet<string> Version2Cuts(RecordingTree tree)
        {
            OptimizerRepeatPassSweepTests.Reset();
            foreach (Recording r in tree.Recordings.Values) r.TreeId = tree.Id;
            RecordingStore.AddCommittedTreeForTesting(tree);
            foreach (Recording r in tree.Recordings.Values.ToList()) RecordingStore.AddRecordingWithTreeForTesting(r);
            RecordingOptimizer.ForceSplitRuleVersionForTesting(RecordingStore.CommittedRecordings.ToList(),
                RecordingOptimizer.SplitRuleVersionPassRules);
            CommittedListOptimizer.RunOptimizationPass();
            SortedSet<string> cuts = RowCuts(Stored(tree.Id));
            OptimizerRepeatPassSweepTests.Reset();
            return cuts;
        }

        // ------------------------------------------------------------------ the shapes through the real version-4 pass

        // Design 7.3 step 4 (and the step-3 shapes again): every shape committed at version 4
        // (the real stamp, the commit's marker) and run twice through the real pass. The first
        // pass makes exactly the version-2 boundaries plus the kept cuts of the shape's judgment
        // (the step-3 pins), names each tail by its cut's role, and organizes every row (no
        // flag, no marker); the second pass changes nothing.
        // catches: the scan ORing version 4 with version 2, a kept cut the pass does not make or
        // an extra one, a cut set read from the trimmed rows, a role taken from the content
        // instead of the cut, a row left pending, or a second pass that moves an organized row.
        [Theory]
        [MemberData(nameof(PassShapeNames))]
        public void Shape_TwiceThroughTheRealVersion4Pass_TheKeptCutsAndNothingElse(string name)
        {
            JudgeAll(PassShapes[name](), out Dictionary<string, string> refKept);
            var kept = new List<SplitRuleV4.CutCandidate>();
            foreach (SplitRuleV4.LineInput line in CheckedLines(PassShapes[name](), null))
                kept.AddRange(SplitRuleV4.Judge(line, SplitRuleV4.FixedTierOptions(log: false)).Kept.Where(c => !c.AtPieceEdge && c.CutRec != null));
            SortedSet<string> v2 = Version2Cuts(PassShapes[name]());

            RecordingTree tree = CommitAtVersion4(PassShapes[name]());
            Assert.All(tree.Recordings.Values, r => Assert.True(r.SplitPending));
            string afterFirst = null;
            for (int pass = 1; pass <= 2; pass++)
            {
                CommittedListOptimizer.RunOptimizationPass();
                RecordingTree stored = Stored(tree.Id);
                string rows = RowsWithFlags(stored);
                output.WriteLine("pass " + pass + ":\n" + rows);
                if (pass == 1) afterFirst = rows;
                else Assert.Equal(afterFirst, rows);
                Assert.All(stored.Recordings.Values, r =>
                {
                    Assert.Equal(SplitRuleV4.Version, r.SplitRuleVersion);
                    Assert.False(r.SplitPending, r.RecordingId + " still pending");
                    Assert.False(r.SplitCommitEnd, r.RecordingId + " still marked");
                });
            }
            RecordingTree after = Stored(tree.Id);
            var expected = new SortedSet<string>(v2, StringComparer.Ordinal);
            foreach (SplitRuleV4.CutCandidate c in kept) expected.Add(F3(c.CutUT));
            Assert.Equal(expected, RowCuts(after));
            foreach (SplitRuleV4.CutCandidate c in kept)
            {
                Recording tail = after.Recordings.Values.Single(r => F3(r.StartUT) == F3(c.CutUT) && r.VesselPersistentId == c.CutRec.VesselPersistentId);
                Assert.Equal(c.Role, tail.SegmentRole);
            }
            string keptAll = string.Join(" / ", refKept.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => k.Value).Where(v => v.Length > 0));
            Assert.Equal(PassShapeKept[name], keptAll);
            Assert.Contains(logLines, l => l.Contains("[Optimizer]") && l.Contains("Split rules v4: judged lines="));
            Assert.Contains(logLines, l => l.Contains("[Optimizer]") && l.Contains("Organized: rows="));
            // The logs of 3.10: one line per judged candidate and the judgment summary; one
            // placement line per cut the scan reaches.
            Assert.Contains(logLines, l => l.Contains("Judgment: rules=v4 line="));
            if (kept.Count > 0)
            {
                Assert.Contains(logLines, l => l.Contains("Maneuver cut: line="));
                Assert.Contains(logLines, l => l.Contains("Maneuver cut placed: rec="));
            }
        }

        // ------------------------------------------------------------------ the judgment ahead of the trim

        // Step 3 finding, now required (3.9 order): the judgment reads the rows before the pass's
        // boring-tail trim. A line that ends in a physics coast: the trim would shorten the
        // uncut row (shown on a copy), and the line trimmed first keeps no cut (the held tier
        // reads the coast's length); the real pass cuts where the untrimmed line's judgment
        // cuts, so the judgment ran on the rows before the trim.
        // catches: BeginPass moved after TrimBoringTailsForOptimization, or the judgment re-run
        // on the trimmed rows.
        [Fact]
        public void Judgment_RunsBeforeTheBoringTailTrim_OnALineEndingInAPhysicsCoast()
        {
            Func<RecordingTree> make = () => Shape(Held(Build("trim", 0, Suborbital(200), Burn(60), Coast(3000)), 2));
            string untrimmed = KeptSummary(SplitRuleV4.Judge(CheckedLines(make(), null).Single(), SplitRuleV4.FixedTierOptions(log: false)));
            RecordingTree trimmedFirst = make();
            Recording only = trimmedFirst.Recordings.Values.Single();
            Assert.True(RecordingOptimizer.TrimBoringTailInternal(only, new List<Recording> { only },
                RecordingOptimizer.DefaultTailBufferSeconds, false, out _));
            string afterTrim = KeptSummary(SplitRuleV4.Judge(CheckedLines(trimmedFirst, null).Single(), SplitRuleV4.FixedTierOptions(log: false)));
            output.WriteLine("untrimmed=" + untrimmed + " trimmed-first=" + afterTrim);
            Assert.NotEqual(untrimmed, afterTrim);

            RecordingTree tree = CommitAtVersion4(make());
            CommittedListOptimizer.RunOptimizationPass();
            RecordingTree stored = Stored(tree.Id);
            output.WriteLine(RowsWithFlags(stored));
            var expected = new SortedSet<string>(StringComparer.Ordinal);
            foreach (string k in untrimmed.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                expected.Add(F3(double.Parse(k.Substring(k.IndexOf('@') + 1, k.IndexOf(':') - k.IndexOf('@') - 1), CultureInfo.InvariantCulture)));
            Assert.NotEmpty(expected);
            Assert.Equal(expected, RowCuts(stored));
        }

        // ------------------------------------------------------------------ the merge guard over the real CanAutoMerge

        private static Recording ChainPiece(Recording r, string chain, int index)
        {
            r.ChainId = chain;
            r.ChainIndex = index;
            r.ChainBranch = 0;
            r.TreeId = "tp-mg";
            return r;
        }

        /// <summary>Two consecutive pieces of one chain, version 4 and pending, that every other
        /// check of <see cref="RecordingOptimizer.CanAutoMerge"/> lets join.</summary>
        private static (Recording, Recording) MergeablePair(string kind)
        {
            Recording a, b;
            switch (kind)
            {
                case "eva":
                    a = Build("mg-eva-a", 0, Atmo(40));
                    b = Build("mg-eva-b", 40, Ground(40));
                    a.EvaCrewName = b.EvaCrewName = "Jeb";
                    a.SegmentPhase = "atmo";
                    b.SegmentPhase = "surface";
                    a.SegmentBodyName = b.SegmentBodyName = "Kerbin";
                    break;
                case "debris":
                    a = Build("mg-deb-a", 0, Coast(60));
                    b = Build("mg-deb-b", 60, Coast(60));
                    a.IsDebris = b.IsDebris = true;
                    break;
                default:
                    a = Build("mg-ves-a", 0, Coast(60));
                    b = Build("mg-ves-b", 60, Coast(60));
                    break;
            }
            foreach (Recording r in new[] { a, b }) Stamped(r);
            return (ChainPiece(a, "mg-" + kind, 0), ChainPiece(b, "mg-" + kind, 1));
        }

        // Design 3.9 "The merge guard" through the real CanAutoMerge (not the pure predicate): a
        // vessel, an EVA kerbal (the continuous atmo / surface EVA join) and a debris piece. Two
        // pending rows join; the commit marker on the first refuses ("commit-end"); an organized
        // row refuses ("organized"); a join at a UT of the pass's cut set refuses ("cut-set");
        // the same pair stamped version 3 joins in every one of those states.
        // catches: the version-4 branch missing from CanAutoMerge, reading only one of the three
        // refusals, or touching a version-3 pair.
        [Theory]
        [InlineData("vessel")]
        [InlineData("eva")]
        [InlineData("debris")]
        public void MergeGuard_TheRealCanAutoMerge_EveryRowKind(string kind)
        {
            SplitRuleV4.CurrentVersionForTesting = SplitRuleV4.Version;
            var (a, b) = MergeablePair(kind);
            Assert.True(RecordingOptimizer.CanAutoMerge(a, b), "two pending rows join");

            a.SplitCommitEnd = true;
            Assert.False(RecordingOptimizer.CanAutoMerge(a, b));
            Assert.Contains(logLines, l => l.Contains("split rules v4 commit-end") && l.Contains(a.RecordingId));
            a.SplitCommitEnd = false;

            b.SplitPending = false;
            Assert.False(RecordingOptimizer.CanAutoMerge(a, b));
            Assert.Contains(logLines, l => l.Contains("split rules v4 organized") && l.Contains(a.RecordingId));
            b.SplitPending = true;

            // A cut set entry at the join: the pass's state as BeginPass leaves it.
            var tree = new RecordingTree { Id = "tp-mg", TreeName = "mg", RootRecordingId = a.RecordingId };
            tree.AddOrReplaceRecording(a);
            tree.AddOrReplaceRecording(b);
            SplitRuleV4.ForgetPass();
            SplitRuleV4.BeginPass(new List<Recording> { a, b }, null, new List<RecordingTree> { tree }, null);
            SplitRuleV4.PassState state = SplitRuleV4.ActivePassForTesting;
            if (kind == "vessel")
            {
                Assert.NotNull(state);
                string key = state.LinesOfRec[a.RecordingId].Single();
                state.CutsByLine[key].Add(new SplitRuleV4.PassCut { UT = a.EndUT, Rule = SplitRuleV4.Rule.L1 });
                Assert.False(RecordingOptimizer.CanAutoMerge(a, b));
                Assert.Contains(logLines, l => l.Contains("split rules v4 cut-set"));
            }
            else
                Assert.Null(state); // no line starts on an EVA kerbal or debris: no cut set
            SplitRuleV4.ForgetPass();

            // Version 3: every state above joins.
            var (c, d) = MergeablePair(kind);
            c.SplitRuleVersion = d.SplitRuleVersion = RecordingOptimizer.SplitRuleVersionBurnCuts;
            c.SplitCommitEnd = true;
            d.SplitPending = false;
            Assert.True(RecordingOptimizer.CanAutoMerge(c, d), "a version-3 pair is untouched");
        }

        // Section 12 step 4, the merge round's survivor (REQUIRED): MergeInto keeps the first
        // row's id and takes the second's end and terminal fields, not the commit marker. Two
        // pending pieces of one commit, the second marked (its path's end): the real pass
        // merges them and the survivor ends organized with no marker, because every pair the
        // merge round joins passes the skip list the end of the pass clears by (committed, not
        // superseded, no loop range, no route source, no held tree), so no merge leaves a
        // pending survivor that lost the marker.
        // catches: the end of the pass skipping a merge survivor (its absorbed piece's marker
        // lost while the row stays pending) or the merge copying nothing and leaving the flag.
        [Fact]
        public void MergeSurvivor_TheRealMergeRound_SurvivorOrganizedWithNoMarker()
        {
            var tree = new RecordingTree { Id = "tp-surv", TreeName = "surv", RootRecordingId = "surv-a" };
            Recording a = ChainPiece(Build("surv-a", 0, Lko(3000)), "surv", 0);
            Recording b = ChainPiece(Build("surv-b", 3000, Lko(3000)), "surv", 1);
            a.TreeId = b.TreeId = tree.Id;
            tree.AddOrReplaceRecording(a);
            tree.AddOrReplaceRecording(b);
            CommitAtVersion4(tree);
            Assert.False(a.SplitCommitEnd);
            Assert.True(b.SplitCommitEnd, "the path's end carries the marker");
            CommittedListOptimizer.RunOptimizationPass();
            RecordingTree stored = Stored(tree.Id);
            output.WriteLine(RowsWithFlags(stored));
            Recording survivor = stored.Recordings.Values.Single();
            Assert.Equal("surv-a", survivor.RecordingId);
            Assert.Equal(6000, survivor.EndUT, 3);
            Assert.False(survivor.SplitPending);
            Assert.False(survivor.SplitCommitEnd);
            Assert.Contains(logLines, l => l.Contains("Optimization pass: merged 1 segment pair(s)"));
        }

        // A row the pass skipped keeps the flag (1.6, revision 4): a tree held by a live copy
        // (a held recording id), a NotCommitted Re-Fly attempt, and a player loop range. The
        // NotCommitted row's line is still judged (the merge's pass must judge the origin's
        // line, 5.3) but the row is neither cut nor cleared.
        // catches: the end of the pass clearing a row whose judgment or rounds it skipped.
        [Fact]
        public void SkippedRows_KeepTheFlag_HeldNotCommittedAndLoopRange()
        {
            Func<string, RecordingTree> make = id => Shape(Build(id, 0, Lko(3000), Burn(60), KickToward(20000, 3060, 12000000, true)));
            RecordingTree held = CommitAtVersion4(make("skip-held"));
            RecordingTree prov = CommitAtVersion4(make("skip-prov"));
            prov.Recordings["skip-prov"].MergeState = MergeState.NotCommitted;
            RecordingTree loop = CommitAtVersion4(make("skip-loop"));
            Recording loopRec = loop.Recordings["skip-loop"];
            loopRec.LoopStartUT = 100;
            loopRec.LoopEndUT = 200;
            Assert.True(RecordingOptimizer.HasPlayerLoopRange(loopRec));
            RecordingTree free = CommitAtVersion4(make("skip-free"));

            SplitRuleV4.BeginPass(RecordingStore.CommittedRecordings, new HashSet<string> { "skip-held" },
                RecordingStore.CommittedTrees, null);
            SplitRuleV4.PassState state = SplitRuleV4.ActivePassForTesting;
            Assert.Contains(held.Id, state.HeldTrees);
            Assert.True(state.LinesOfRec.ContainsKey("skip-prov"), "the NotCommitted row's line is judged");
            SplitRuleV4.EndPass(RecordingStore.CommittedRecordings, new HashSet<string> { "skip-held" }, null);

            Assert.True(held.Recordings["skip-held"].SplitPending);
            Assert.True(held.Recordings["skip-held"].SplitCommitEnd);
            Assert.True(prov.Recordings["skip-prov"].SplitPending);
            Assert.True(loopRec.SplitPending);
            Assert.False(free.Recordings["skip-free"].SplitPending);
            Assert.False(free.Recordings["skip-free"].SplitCommitEnd);
            Assert.Contains(logLines, l => l.Contains("Organized: rows=1 ") && l.Contains("still-pending=3"));
        }

        // ------------------------------------------------------------------ versions 1 to 3 unchanged by the 1.5 edits

        /// <summary>Every pass shape plus an air / ground shape, committed at <paramref name="version"/>
        /// and run through the real pass with the current version as given: the rows (ids aside)
        /// and roles of every tree.</summary>
        private string RowsOfEveryShapeAt(int version, int currentForTesting)
        {
            var all = new List<string>();
            var shapes = PassShapes.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => k.Value()).ToList();
            shapes.Add(Shape(Build("env", 0, Ground(60), Atmo(200), Coast(300), Atmo(200), Ground(60))));
            foreach (RecordingTree tree in shapes)
            {
                OptimizerRepeatPassSweepTests.Reset();
                SplitRuleV4.CurrentVersionForTesting = currentForTesting;
                foreach (Recording r in tree.Recordings.Values) { r.TreeId = tree.Id; r.SplitRuleVersion = version; }
                RecordingStore.AddCommittedTreeForTesting(tree);
                foreach (Recording r in tree.Recordings.Values.ToList()) RecordingStore.AddRecordingWithTreeForTesting(r);
                CommittedListOptimizer.RunOptimizationPass();
                all.Add(tree.Id + ": " + string.Join(" ", Stored(tree.Id).Recordings.Values.OrderBy(r => r.StartUT)
                    .Select(r => string.Format(CultureInfo.InvariantCulture, "[{0:R},{1:R}]{2}{3}{4}", r.StartUT, r.EndUT,
                        r.SegmentRole, r.SplitPending ? "P" : "", r.SplitCommitEnd ? "E" : ""))));
            }
            OptimizerRepeatPassSweepTests.Reset();
            return string.Join("\n", all);
        }

        // Review note 3 of step 3: the 1.5 edits re-pinned in the source hash
        // (UsesBurnCutRules "==", the two stamps setting the flag) each backed by a shape cell,
        // not only by the fixture row pins. Rows stamped 1, 2 and 3 come out of the real pass
        // the same with the current version 4 (step 5, the flip) as with the current version
        // forced back to 3, the current version before the flip (the version-3 burn
        // cuts included: the version-3 rows differ from the version-2 ones, so the burn map is
        // exercised), and no row of theirs is flagged.
        // catches: UsesBurnCutRules read against the current version (a version-3 row losing
        // its burn cuts once 4 is current), the version-4 scan, merge guard, trim or role skip
        // reaching a version 1 to 3 row, or a flag set on one.
        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        public void Versions1To3_TheRealPassIsTheSameWithVersion4Current(int version)
        {
            string at3 = RowsOfEveryShapeAt(version, RecordingOptimizer.SplitRuleVersionBurnCuts);
            string at4 = RowsOfEveryShapeAt(version, 0);
            output.WriteLine(at3);
            Assert.Equal(at3, at4);
            Assert.False(System.Text.RegularExpressions.Regex.IsMatch(at3, @"\][a-z]*[PE]"), "a version 1 to 3 row flagged");
            if (version == RecordingOptimizer.SplitRuleVersionBurnCuts)
                Assert.NotEqual(RowsOfEveryShapeAt(RecordingOptimizer.SplitRuleVersionPassRules, 0), at3);
        }

        // The UsesBurnCutRules edit (1.5): true for version 3 only, whatever the current version.
        // catches: ">=" restored (a version-4 row given the version-3 burn map) or the version-3
        // row losing it.
        [Fact]
        public void UsesBurnCutRules_VersionThreeOnly()
        {
            foreach (int current in new[] { RecordingOptimizer.SplitRuleVersionBurnCuts, 0 })
            {
                SplitRuleV4.CurrentVersionForTesting = current;
                foreach (int v in new[] { 1, 2, 3, 4 })
                {
                    Recording r = Build("ubc" + v, 0, Coast(10));
                    r.SplitRuleVersion = v;
                    Assert.Equal(v == 3, RecordingOptimizer.UsesBurnCutRules(r));
                }
            }
        }

        // The two stamp edits (1.5, 1.6): with the current version forced to 3 both stamps stamp 3
        // and flag nothing, and leave a row that has a version as it is; with 4 current, both
        // flag every row they stamp, a vessel, an EVA kerbal and debris alike, and still leave a
        // stamped row (and its flag) alone.
        // catches: a flag set on a version-3 stamp, a flag missing on an EVA or debris row, or a
        // stamp touching a row that already has a version.
        [Fact]
        public void Stamps_FlagOnlyAVersion4Stamp_EveryRowKind_NeverARestamp()
        {
            Func<string, Recording> fresh = kind =>
            {
                Recording r = Build("st-" + kind, 0, Coast(10));
                r.SplitRuleVersion = RecordingOptimizer.SplitRuleVersionUnset;
                if (kind == "eva") r.EvaCrewName = "Val";
                if (kind == "debris") r.IsDebris = true;
                return r;
            };
            foreach (int current in new[] { RecordingOptimizer.SplitRuleVersionBurnCuts, 0 })
            {
                SplitRuleV4.CurrentVersionForTesting = current;
                int expected = current == 0 ? SplitRuleV4.Version : RecordingOptimizer.SplitRuleVersionBurnCuts;
                foreach (string kind in new[] { "vessel", "eva", "debris" })
                {
                    Recording a = fresh(kind);
                    Assert.True(RecordingOptimizer.StampSplitRulesAtCommit(a, "cell"));
                    Assert.Equal(expected, a.SplitRuleVersion);
                    Assert.Equal(current == 0, a.SplitPending);
                    Assert.False(a.SplitCommitEnd);

                    Recording b = fresh(kind);
                    var tree = new RecordingTree { Id = "st-tree-" + kind, TreeName = "st", RootRecordingId = b.RecordingId };
                    tree.AddOrReplaceRecording(b);
                    RecordingOptimizer.StampSplitRulesForSave(tree, "cell");
                    Assert.Equal(expected, b.SplitRuleVersion);
                    Assert.Equal(current == 0, b.SplitPending);

                    // A row that has a version: neither stamp touches it or its flag.
                    foreach (int had in new[] { 2, 3, 4 })
                    {
                        Recording c = fresh(kind);
                        c.SplitRuleVersion = had;
                        c.SplitPending = false;
                        Assert.False(RecordingOptimizer.StampSplitRulesAtCommit(c, "cell"));
                        var t2 = new RecordingTree { Id = "st-had", TreeName = "st", RootRecordingId = c.RecordingId };
                        t2.AddOrReplaceRecording(c);
                        RecordingOptimizer.StampSplitRulesForSave(t2, "cell");
                        Assert.Equal(had, c.SplitRuleVersion);
                        Assert.False(c.SplitPending);
                    }
                }
            }
        }

        // ------------------------------------------------------------------ R-NAMES (3.8)

        // Review note 5 of step 3, ruling R-NAMES: a version-4 row's role is causal and set once.
        // A deorbit later undone (the vessel burns back to orbit) keeps "deorbit" after a later
        // pass and after a cold load (the rows through the real codecs, then a pass); an
        // aerobraking row whose content the version-2 re-read would name "space" keeps
        // "aerobraking". Organized rows are never re-read.
        // catches: ReReadRowRoles reaching a version-4 row (pending in its own pass, or
        // organized later), or a role recomputed from hindsight.
        [Theory]
        [InlineData("deorbit-undone", "deorbit")]
        [InlineData("A3", "aerobraking")]
        public void RNames_TheCutsRoleSurvivesALaterPassAndAColdLoad(string shape, string role)
        {
            Func<RecordingTree> make = shape == "A3" ? PassShapes["A3"]
                : () => Shape(Build("undone", 0, Lko(3000), Burn(30), Falling(1000), Burn(60), Lko(3000)));
            RecordingTree tree = CommitAtVersion4(make());
            CommittedListOptimizer.RunOptimizationPass();
            RecordingTree stored = Stored(tree.Id);
            string first = RowsWithFlags(stored);
            output.WriteLine(first);
            Assert.Contains(stored.Recordings.Values, r => r.SegmentRole == role);

            CommittedListOptimizer.RunOptimizationPass();
            Assert.Equal(first, RowsWithFlags(Stored(tree.Id)));

            RecordingTree loaded = ThroughTheCodec(Stored(tree.Id));
            OptimizerRepeatPassSweepTests.Reset();
            SplitRuleV4.CurrentVersionForTesting = SplitRuleV4.Version;
            RecordingStore.AddCommittedTreeForTesting(loaded);
            foreach (Recording r in loaded.Recordings.Values.OrderBy(r => r.StartUT).ToList())
                RecordingStore.AddRecordingWithTreeForTesting(r);
            CommittedListOptimizer.RunOptimizationPass();
            Assert.Equal(first, RowsWithFlags(Stored(tree.Id)));
        }

        // ------------------------------------------------------------------ the saved-before-commit cells (1.6)

        private static Func<Recording> DepartureShape(string id, double start = 0)
            => () => Build(id, start, Lko(3000), Burn(60), KickToward(20000, start + 3060, 12000000, true));

        // Design 1.6 (revision 5, review finding 1), the gate for step 5: most flights are first
        // stamped by a save, not by the commit. The active tree is stamped through the real
        // StampSplitRulesForSave, goes through the codecs (a save and a load), and is then
        // committed through the real TreeCommitService.CommitTree (the commit stamps nothing,
        // the row has a version) and the real pass: pending at the pass, marked as its path's
        // end by the commit, the version-4 cut made, and organized afterwards.
        // catches: the flag set by one stamp only (most flights organized with no cut), the
        // flag lost by the codec, MarkCommitEnds missing from the tree commit, or the pass not
        // judging a row first stamped by a save.
        [Fact]
        public void SavedBeforeCommit_ActiveTree_SaveStampCodecCommitPass_TheCutMade()
        {
            SplitRuleV4.CurrentVersionForTesting = SplitRuleV4.Version;
            Recording rec = DepartureShape("sbc")();
            rec.SplitRuleVersion = RecordingOptimizer.SplitRuleVersionUnset;
            rec.TerminalStateValue = TerminalState.Orbiting;
            var tree = new RecordingTree { Id = "tp-sbc", TreeName = "sbc", RootRecordingId = rec.RecordingId, ActiveRecordingId = rec.RecordingId };
            rec.TreeId = tree.Id;
            tree.AddOrReplaceRecording(rec);
            RecordingOptimizer.StampSplitRulesForSave(tree, "active tree save");
            Assert.True(rec.SplitPending);

            RecordingTree loaded = ThroughTheCodec(tree);
            Recording back = loaded.Recordings["sbc"];
            Assert.Equal(SplitRuleV4.Version, back.SplitRuleVersion);
            Assert.True(back.SplitPending, "the flag rides the save");
            Assert.False(back.SplitCommitEnd);

            bool? pendingAtPass = null, markedAtPass = null;
            Assert.True(TreeCommitService.CommitTree(loaded));
            Recording committed = RecordingStore.CommittedRecordings.Single(r => r.RecordingId == "sbc");
            pendingAtPass = committed.SplitPending;
            markedAtPass = committed.SplitCommitEnd;
            Assert.True(pendingAtPass.Value, "pending at the pass");
            Assert.True(markedAtPass.Value, "the commit marked its path's end");
            Assert.Contains(logLines, l => l.Contains("Split rules v4: commit ends marked=1 at tree commit"));

            CommittedListOptimizer.RunOptimizationPass();
            RecordingTree stored = Stored("tp-sbc");
            output.WriteLine(RowsWithFlags(stored));
            Assert.Equal(new SortedSet<string>(StringComparer.Ordinal) { F3(3000) }, RowCuts(stored));
            Assert.All(stored.Recordings.Values, r => { Assert.False(r.SplitPending); Assert.False(r.SplitCommitEnd); });
            Assert.Equal(RecordingOptimizer.SegmentRoles.Transfer, stored.Recordings.Values.Single(r => F3(r.StartUT) == F3(3000)).SegmentRole);
        }

        // The same for a Re-Fly provisional (1.6): stamped by RecordingStore.AddProvisional at
        // the session's start, saved through the codec during the session, loaded, then merged
        // through the real journal merge (MergeJournalOrchestrator.RunMerge), whose post-merge
        // pass judges it: pending through the session (no pass judges a NotCommitted row),
        // the version-4 cut made by the merge's pass, organized afterwards; the superseded
        // origin's flag is cleared by the supersede commit (ClearOnSupersede).
        // catches: the provisional organized before its merge, the flag lost by the save during
        // the session, or the superseded row left pending forever.
        [Fact]
        public void SavedBeforeCommit_ReFlyProvisional_SavedInSessionThenMerged_TheCutMade()
        {
            SplitRuleV4.CurrentVersionForTesting = SplitRuleV4.Version;
            var origin = Build("rf-origin", 0, Lko(500));
            origin.TreeId = "tree_rf";
            origin.TerminalStateValue = TerminalState.Destroyed;
            origin.SplitRuleVersion = RecordingOptimizer.SplitRuleVersionUnset;
            Assert.True(RecordingOptimizer.StampSplitRulesAtCommit(origin, "tree commit"));
            Assert.True(origin.SplitPending);
            Recording prov = DepartureShape("rf-prov", 600)();
            prov.TreeId = "tree_rf";
            prov.MergeState = MergeState.NotCommitted;
            prov.TerminalStateValue = TerminalState.Orbiting;
            prov.SplitRuleVersion = RecordingOptimizer.SplitRuleVersionUnset;
            var tree = new RecordingTree { Id = "tree_rf", TreeName = "rf", RootRecordingId = origin.RecordingId };
            tree.AddOrReplaceRecording(origin);
            RecordingStore.AddCommittedTreeForTesting(tree);
            RecordingStore.AddRecordingWithTreeForTesting(origin, "tree_rf");
            RecordingStore.AddProvisional(prov);
            tree.AddOrReplaceRecording(prov);
            Assert.True(prov.SplitPending, "AddProvisional's stamp flags it");

            // A pass during the session (the ghost-only auto-commit, a cold load) leaves it pending.
            CommittedListOptimizer.RunOptimizationPass();
            Assert.True(prov.SplitPending);
            Assert.Equal(1, RecordingStore.CommittedRecordings.Count(r => r.TreeId == "tree_rf" && r.VesselPersistentId == prov.VesselPersistentId && r.MergeState == MergeState.NotCommitted));

            // A save and a load during the session.
            RecordingTree loaded = ThroughTheCodec(tree);
            Assert.True(loaded.Recordings["rf-prov"].SplitPending);
            OptimizerRepeatPassSweepTests.Reset();
            SplitRuleV4.CurrentVersionForTesting = SplitRuleV4.Version;
            RecordingStore.AddCommittedTreeForTesting(loaded);
            foreach (Recording r in loaded.Recordings.Values.OrderBy(r => r.StartUT).ToList())
                RecordingStore.AddRecordingWithTreeForTesting(r, "tree_rf");
            Recording provLoaded = loaded.Recordings["rf-prov"];
            // The provisional forks at the staging the rewind point was authored at; its slot
            // names the origin (an Orbiting terminal needs the slot-aware classification).
            provLoaded.ParentBranchPointId = "bp_v4";
            // The origin was organized by the in-session pass; a route source or a held live
            // copy would have kept it pending, the case the supersede commit must clear.
            Assert.False(loaded.Recordings["rf-origin"].SplitPending);
            loaded.Recordings["rf-origin"].SplitPending = true;
            var scenario = new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation>(),
                LedgerTombstones = new List<LedgerTombstone>(),
                RewindPoints = new List<RewindPoint>
                {
                    new RewindPoint
                    {
                        RewindPointId = "rp_v4", BranchPointId = "bp_v4", FocusSlotIndex = 0,
                        ChildSlots = new List<ChildSlot> { new ChildSlot { SlotIndex = 0, OriginChildRecordingId = "rf-origin", Controllable = true } },
                    },
                },
                ActiveReFlySessionMarker = new ReFlySessionMarker
                {
                    SessionId = "sess_v4", TreeId = "tree_rf", ActiveReFlyRecordingId = "rf-prov",
                    OriginChildRecordingId = "rf-origin", RewindPointId = "rp_v4", InvokedUT = 0.0,
                },
            };
            ParsekScenario.SetInstanceForTesting(scenario);
            scenario.BumpSupersedeStateVersion();
            EffectiveState.ResetCachesForTesting();
            MergeJournalOrchestrator.ResetTestOverrides();
            MergeJournalOrchestrator.DurableSaveForTesting = label => { };
            try
            {
                Assert.True(MergeJournalOrchestrator.RunMerge(scenario.ActiveReFlySessionMarker, provLoaded));
            }
            finally
            {
                MergeJournalOrchestrator.ResetTestOverrides();
            }
            RecordingTree stored = Stored("tree_rf");
            output.WriteLine(RowsWithFlags(stored));
            var provRows = stored.Recordings.Values.Where(r => r.RecordingId == "rf-prov" || r.ChainId != null && r.ChainId == provLoaded.ChainId).ToList();
            Assert.Contains(provRows, r => F3(r.StartUT) == F3(3600));
            Assert.All(provRows, r => { Assert.False(r.SplitPending); Assert.False(r.SplitCommitEnd); });
            Recording originAfter = stored.Recordings["rf-origin"];
            Assert.Contains(scenario.RecordingSupersedes, rel => rel.OldRecordingId == "rf-origin");
            Assert.False(originAfter.SplitPending, "the supersede commit cleared the superseded row");
            Assert.Contains(logLines, l => l.Contains("Split rules v4: cleared pending on 1 superseded row(s)"));
        }
    }
}
