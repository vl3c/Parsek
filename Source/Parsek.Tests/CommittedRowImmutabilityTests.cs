using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;
using static Parsek.Tests.OptimizerSplitShapes;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo COMMITTED-ROW-IMMUTABILITY-GAPS for rows of split rules 1 to 3 (owner statement
    /// 2026-12-03: a committed row is organized at its commit and later flying only appends;
    /// docs/parsek-flight-recorder-design.md 14.1). Gap 1: a committed vessel flown again within
    /// 10 s of its row's end no longer records into that row in place. Gap 5: a player setting
    /// that refused a merge, trim or split keeps refusing after it is undone (the settings hold).
    /// The frozen rules of gaps 3 and 4 and the fixed-point byte cell live in
    /// <see cref="SplitRuleFrozenProofTests"/>.
    /// </summary>
    [Collection("Sequential")]
    public class CommittedRowImmutabilityTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public CommittedRowImmutabilityTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            RecordingStore.SuppressLogging = true;
            OptimizerRepeatPassSweepTests.Reset();
        }

        public void Dispose()
        {
            OptimizerRepeatPassSweepTests.Reset();
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
        }

        // ------------------------------------------------------------ gap 1: resume in place

        [Theory]
        // stored version (0 = key absent on a Recording built in memory), expected
        [InlineData(0, true)]
        [InlineData(1, true)]
        [InlineData(2, true)]
        [InlineData(3, true)]
        [InlineData(4, false)]
        [InlineData(5, false)]
        [InlineData(6, true)]
        public void ResumeInPlaceWouldRewriteCommittedRow_ByVersion(int version, bool expected)
        {
            var target = new Recording { RecordingId = "t", SplitRuleVersion = version };
            Assert.Equal(expected, ParsekFlight.ResumeInPlaceWouldRewriteCommittedRow(target, out string reason));
            if (expected)
                Assert.Contains("split rules v", reason);
            else
                Assert.Null(reason);
        }

        [Fact]
        public void ResumeInPlaceWouldRewriteCommittedRow_NullTarget_False()
        {
            Assert.False(ParsekFlight.ResumeInPlaceWouldRewriteCommittedRow(null, out string reason));
            Assert.Null(reason);
        }

        [Fact]
        public void ResumeInPlaceWouldRewriteCommittedRow_NewerRow_NamesTheForwardGate()
        {
            var target = new Recording { RecordingId = "t", SplitRuleVersion = RecordingOptimizer.SplitRuleVersionNewest + 1 };
            Assert.True(ParsekFlight.ResumeInPlaceWouldRewriteCommittedRow(target, out string reason));
            Assert.Contains("newer than this build", reason);
        }

        // The restore asks the frozen-row question after the debris and gap checks and before
        // the in-place branch, and routes a true answer to the new segment.
        // catches: the check moved after the in-place branch, or its branch resuming in place.
        [Fact]
        public void Restore_RoutesAFrozenRowToANewSegmentBeforeTheInPlaceBranch()
        {
            string path = Path.Combine(OptimizerRepeatPassSweepTests.RepoRoot(),
                "Source", "Parsek", "Controllers", "ParsekFlight.TreeRestore.cs");
            string src = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(path));
            int method = src.IndexOf("internal bool TryRestoreCommittedTreeForSpawnedActiveVessel(", StringComparison.Ordinal);
            Assert.True(method >= 0);
            int gap = src.IndexOf("IsResumeAcrossRecordingGap(", method, StringComparison.Ordinal);
            int frozen = src.IndexOf("ResumeInPlaceWouldRewriteCommittedRow(targetRec", method, StringComparison.Ordinal);
            int inPlace = src.IndexOf("resumes in place (parts", method, StringComparison.Ordinal);
            Assert.True(gap > method && frozen > gap && inPlace > frozen,
                $"order gap={gap} frozen={frozen} inPlace={inPlace}");
            string branch = src.Substring(frozen, inPlace - frozen);
            Assert.Contains("TryContinueRestoredSpawnInNewSegment(", branch);
            Assert.DoesNotContain("ResumeCommittedActiveRecording(", branch);
        }

        // ------------------------------------------------------------ gap 5: the settings hold

        [Fact]
        public void SettingsRefusalsNow_TruthTable()
        {
            Assert.Equal(SettingsHoldKind.None, RecordingOptimizer.SettingsRefusalsNow(new Recording()));
            Assert.Equal(SettingsHoldKind.Merge, RecordingOptimizer.SettingsRefusalsNow(new Recording { Hidden = true }));
            Assert.Equal(SettingsHoldKind.Merge, RecordingOptimizer.SettingsRefusalsNow(new Recording { PlaybackEnabled = false }));
            Assert.Equal(SettingsHoldKind.Merge, RecordingOptimizer.SettingsRefusalsNow(new Recording { LoopIntervalSeconds = 99.0 }));
            Assert.Equal(SettingsHoldKind.Merge, RecordingOptimizer.SettingsRefusalsNow(new Recording { LoopAnchorVesselId = 7u }));
            Assert.Equal(SettingsHoldKind.Merge | SettingsHoldKind.Trim,
                RecordingOptimizer.SettingsRefusalsNow(new Recording { LoopPlayback = true }));
            Assert.Equal(SettingsHoldKind.Merge | SettingsHoldKind.Trim | SettingsHoldKind.Split,
                RecordingOptimizer.SettingsRefusalsNow(new Recording { LoopStartUT = 10.0 }));
            Assert.Equal(SettingsHoldKind.None, RecordingOptimizer.SettingsRefusalsNow(null));
        }

        [Fact]
        public void StampSettingsHolds_OnlyRowsOfVersionsOneToThree_NeverClears_SkipsHeld()
        {
            var v1 = new Recording { RecordingId = "v1", Hidden = true };
            var v3 = new Recording { RecordingId = "v3", SplitRuleVersion = 3, LoopPlayback = true };
            var v4 = new Recording { RecordingId = "v4", SplitRuleVersion = 4, Hidden = true };
            var newer = new Recording { RecordingId = "v9", SplitRuleVersion = RecordingOptimizer.SplitRuleVersionNewest + 1, Hidden = true };
            var skipped = new Recording { RecordingId = "skip", SplitRuleVersion = 2, Hidden = true };
            var plain = new Recording { RecordingId = "plain", SplitRuleVersion = 2 };
            var rows = new List<Recording> { v1, v3, v4, newer, skipped, plain };

            int stamped = RecordingOptimizer.StampSettingsHolds(rows, r => r.RecordingId == "skip");

            Assert.Equal(2, stamped);
            Assert.Equal((int)SettingsHoldKind.Merge, v1.SettingsHold);
            Assert.Equal((int)(SettingsHoldKind.Merge | SettingsHoldKind.Trim), v3.SettingsHold);
            Assert.Equal(0, v4.SettingsHold);
            Assert.Equal(0, newer.SettingsHold);
            Assert.Equal(0, skipped.SettingsHold);
            Assert.Equal(0, plain.SettingsHold);
            Assert.Contains(logLines, l => l.Contains("[RecordingStore]") && l.Contains("settings hold recorded on 2 row(s)"));

            // Undoing the settings clears nothing; a second stamp with nothing new is silent.
            v1.Hidden = false;
            v3.LoopPlayback = false;
            logLines.Clear();
            Assert.Equal(0, RecordingOptimizer.StampSettingsHolds(rows, r => r.RecordingId == "skip"));
            Assert.Equal((int)SettingsHoldKind.Merge, v1.SettingsHold);
            Assert.Equal((int)(SettingsHoldKind.Merge | SettingsHoldKind.Trim), v3.SettingsHold);
            Assert.DoesNotContain(logLines, l => l.Contains("settings hold recorded"));
        }

        private static (Recording a, Recording b) MergeablePair(string id, int version)
        {
            var a = Make(id + "-a", 0, Exo(500));
            var b = Make(id + "-b", 500, Exo(500));
            a.SplitRuleVersion = b.SplitRuleVersion = version;
            a.ChainId = b.ChainId = "chain-" + id;
            a.ChainIndex = 0;
            b.ChainIndex = 1;
            a.SegmentPhase = b.SegmentPhase = "exo";
            a.SegmentBodyName = b.SegmentBodyName = "Kerbin";
            a.TreeId = b.TreeId = "tree-" + id;
            var tree = new RecordingTree { Id = a.TreeId, TreeName = id, RootRecordingId = a.RecordingId };
            tree.AddOrReplaceRecording(a);
            tree.AddOrReplaceRecording(b);
            RecordingStore.AddCommittedTreeForTesting(tree);
            RecordingStore.AddRecordingWithTreeForTesting(a);
            RecordingStore.AddRecordingWithTreeForTesting(b);
            return (a, b);
        }

        [Fact]
        public void CanAutoMerge_RefusesAPairWithAMergeHold()
        {
            var (a, b) = MergeablePair("pair", 1);
            Assert.True(RecordingOptimizer.CanAutoMerge(a, b));
            b.SettingsHold = (int)SettingsHoldKind.Merge;
            Assert.False(RecordingOptimizer.CanAutoMerge(a, b));
            Assert.Contains(logLines, l => l.Contains("a settings hold keeps the rows apart"));
            // A trim-only bit holds no merge.
            b.SettingsHold = (int)SettingsHoldKind.Trim;
            Assert.True(RecordingOptimizer.CanAutoMerge(a, b));
        }

        // The control merges; a pair the player hid once stays two rows after the unhide.
        // catches: the hold not stamped by the pass, or not read by the merge.
        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        public void Pass_HideThenUnhide_KeepsTheRowsApart_VersionsOneToThree(int version)
        {
            var (ca, _) = MergeablePair("control", version);
            var (ha, hb) = MergeablePair("hidden", version);
            hb.Hidden = true;

            CommittedListOptimizer.RunOptimizationPass();
            Assert.Single(ChainOf(ca.TreeId));
            Assert.Equal(2, ChainOf(ha.TreeId).Count);
            Assert.Equal((int)SettingsHoldKind.Merge, hb.SettingsHold);

            hb.Hidden = false;
            CommittedListOptimizer.RunOptimizationPass();
            Assert.Equal(2, ChainOf(ha.TreeId).Count);
        }

        // Version 4 is untouched: its rows carry no hold (an organized row never merges anyway).
        [Fact]
        public void Pass_VersionFourRow_GetsNoHold()
        {
            var (_, b) = MergeablePair("v4", 4);
            b.Hidden = true;
            CommittedListOptimizer.RunOptimizationPass();
            Assert.Equal(0, b.SettingsHold);
        }

        // A loop range refused the split; cleared, the row still stays whole.
        // catches: the split scan not reading the hold.
        [Fact]
        public void Pass_LoopRangeThenCleared_KeepsTheRowWhole()
        {
            var control = CommitAlone(Make("split-control", 0, Exo(2000), Atmo(300), Ground(100)));
            var ranged = CommitAlone(Make("split-ranged", 0, Exo(2000), Atmo(300), Ground(100)));
            control.SplitRuleVersion = ranged.SplitRuleVersion = 1;
            ranged.LoopStartUT = 100.0;
            ranged.LoopEndUT = 900.0;

            CommittedListOptimizer.RunOptimizationPass();
            Assert.True(ChainOf(control.TreeId).Count > 1);
            Assert.Single(ChainOf(ranged.TreeId));
            Assert.True(RecordingOptimizer.HoldsSettings(ranged, SettingsHoldKind.Split));

            ranged.LoopStartUT = double.NaN;
            ranged.LoopEndUT = double.NaN;
            logLines.Clear();
            CommittedListOptimizer.RunOptimizationPass();
            Assert.Single(ChainOf(ranged.TreeId));
            Assert.Contains(logLines, l => l.Contains("a settings hold (a loop range the player set before)"));
        }

        // A loop the player turned off keeps the tail trim refused: the summary names the hold;
        // with the loop still on it names the loop, as before.
        [Fact]
        public void Trim_LoopTurnedOff_SkipsAsSettingsHold()
        {
            var rec = Make("trim", 0, Burn(50), Exo(5000));
            rec.SplitRuleVersion = 1;
            rec.SettingsHold = (int)(SettingsHoldKind.Merge | SettingsHoldKind.Trim);
            rec.LoopPlayback = true;
            CommittedListOptimizer.TrimBoringTailsForOptimization(new List<Recording> { rec });
            Assert.Contains(logLines, l => l.Contains("TrimBoringTail skipped") && l.Contains("loop-settings=1"));

            logLines.Clear();
            rec.LoopPlayback = false;
            CommittedListOptimizer.TrimBoringTailsForOptimization(new List<Recording> { rec });
            Assert.Contains(logLines, l => l.Contains("TrimBoringTail skipped") && l.Contains("settings-hold=1"));
        }

        [Fact]
        public void SettingsHold_CodecRoundTrip_WrittenOnlyWhenSet()
        {
            var plain = new Recording
            {
                RecordingId = "plain",
                RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion,
                RecordingSchemaGeneration = RecordingStore.CurrentRecordingSchemaGeneration,
            };
            var node = new ConfigNode("RECORDING");
            RecordingTreeRecordCodec.SaveRecordingInto(node, plain);
            Assert.Null(node.GetValue("settingsHold"));
            var back = new Recording();
            RecordingTreeRecordCodec.LoadRecordingFrom(node, back);
            Assert.Equal(0, back.SettingsHold);

            plain.SettingsHold = (int)(SettingsHoldKind.Merge | SettingsHoldKind.Split);
            node = new ConfigNode("RECORDING");
            RecordingTreeRecordCodec.SaveRecordingInto(node, plain);
            Assert.Equal("5", node.GetValue("settingsHold"));
            back = new Recording();
            RecordingTreeRecordCodec.LoadRecordingFrom(node, back);
            Assert.Equal(5, back.SettingsHold);
        }

        [Fact]
        public void SettingsHold_CopiedByCloneSplitAndReplace()
        {
            var src = new Recording { RecordingId = "src", SettingsHold = 3 };
            Assert.Equal(3, Recording.DeepClone(src).SettingsHold);

            var second = new Recording();
            CommittedListOptimizer.CopySplitIdentityFields(src, second);
            Assert.Equal(3, second.SettingsHold);

            var incoming = new Recording { RecordingId = "src", SettingsHold = 4 };
            int n = TreeCommitService.PreservePlayerOwnedFieldsOnReplace(src, incoming, false, out string fields);
            Assert.Equal(7, incoming.SettingsHold);
            Assert.Contains("SettingsHold", fields);
            Assert.True(n >= 1);
        }

        // ------------------------------------------------------------------ gap 4: stored rows

        private static string WithoutSettingsHoldLines(string text)
            => string.Join("\n", text.Split('\n').Where(l => !l.TrimStart().StartsWith("settingsHold", StringComparison.Ordinal)));

        // Todo COMMITTED-ROW-IMMUTABILITY-GAPS gap 4: the fixtures that carry a stored split rule
        // version of 2 or 3 (written by a build that stamped it, so their commit pass organized
        // every row) load unchanged: one cold-load pass leaves every tree node and trajectory
        // byte-equal, apart from a settings hold key the pass adds, and that only where a setting
        // already refused something.
        // catches: a role re-read, trim, merge or split that re-cuts a row a stamped build already
        // organized (gaps 3 and 4 on real saves rather than forced ones).
        [Fact]
        public void StoredVersionFixtures_AColdLoadPassChangesNoRow()
        {
            int fixtures = 0;
            var moved = new List<string>();
            foreach (string saveDir in OptimizerRepeatPassSweepTests.FixtureSaveDirs())
            {
                OptimizerRepeatPassSweepTests.Reset();
                if (OptimizerRepeatPassSweepTests.LoadFixture(saveDir) == 0) continue;
                List<Recording> rows = RecordingStore.CommittedRecordings.ToList();
                if (!rows.Any(r => r.SplitRuleVersion == 2 || r.SplitRuleVersion == 3)) continue;
                fixtures++;
                string before = WithoutSettingsHoldLines(SplitRuleFrozenProofTests.SerializeCommittedTrees());
                CommittedListOptimizer.RunOptimizationPass();
                string after = WithoutSettingsHoldLines(SplitRuleFrozenProofTests.SerializeCommittedTrees());
                if (after != before) moved.Add(Path.GetFileName(saveDir));
            }
            OptimizerRepeatPassSweepTests.Reset();
            Assert.True(fixtures >= 1, "fixtures=" + fixtures);
            Assert.True(moved.Count == 0, "a cold-load pass changed " + moved.Count
                + " fixture(s) with stored versions 2 or 3: " + string.Join(", ", moved));
        }
    }
}
