using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The Rewind-to-Launch refusal for a recorded line that began in flight (a vessel already
    /// flying when Parsek started recording it, such as one from before Parsek was installed):
    /// the pure line-start resolution and launch test, the reason the gate picks, the Mission
    /// Rewatch hover that reuses it, and the wording's fit in the strips that show it.
    /// </summary>
    [Collection("Sequential")]
    public class RewindNoLaunchReasonTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public RewindNoLaunchReasonTests()
        {
            RecordingStore.SuppressLogging = false;
            RecordingStore.ResetForTesting();
            RewindContext.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            RewindContext.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
        }

        private static Recording Rec(string id, string treeId, string situation, string site,
            string rewindSave = null)
        {
            return new Recording
            {
                RecordingId = id,
                TreeId = treeId,
                VesselName = "Old Station",
                StartSituation = situation,
                LaunchSiteName = site,
                RewindSaveFileName = rewindSave,
            };
        }

        private static RecordingTree Tree(string id, Recording root, params Recording[] others)
        {
            var tree = new RecordingTree { Id = id, RootRecordingId = root.RecordingId };
            tree.AddOrReplaceRecording(root);
            foreach (Recording r in others)
                tree.AddOrReplaceRecording(r);
            return tree;
        }

        // ---------- IsStartWithoutLaunch ----------

        [Theory]
        [InlineData("Orbiting", null, true)]
        [InlineData("Sub-orbital", null, true)]
        [InlineData("Flying", null, true)]
        [InlineData("Landed", null, true)]
        [InlineData("Docked", "", true)]
        [InlineData("Prelaunch", null, false)]
        [InlineData("Flying", "Launch Pad", false)]
        [InlineData("Landed", "Runway", false)]
        [InlineData("EVA", null, false)]
        [InlineData(null, null, false)]
        [InlineData("", null, false)]
        public void IsStartWithoutLaunch_TruthTable(string situation, string site, bool expected)
        {
            Assert.Equal(expected,
                RewindLauncher.IsStartWithoutLaunch(Rec("r", null, situation, site)));
        }

        [Fact]
        public void IsStartWithoutLaunch_Null_IsFalse()
        {
            Assert.False(RewindLauncher.IsStartWithoutLaunch(null));
        }

        // ---------- ResolveLineStartRecording ----------

        [Fact]
        public void ResolveLineStart_BranchOfTree_ReturnsTreeRoot()
        {
            Recording root = Rec("root", "t1", "Orbiting", null);
            Recording branch = Rec("branch", "t1", "EVA", null);
            var trees = new List<RecordingTree> { Tree("t1", root, branch) };

            Assert.Same(root, RewindLauncher.ResolveLineStartRecording(branch, trees));
            Assert.Same(root, RewindLauncher.ResolveLineStartRecording(root, trees));
        }

        [Fact]
        public void ResolveLineStart_NoTreeOrUnknownTreeOrMissingRoot_ReturnsRecordingItself()
        {
            Recording loose = Rec("loose", null, "Orbiting", null);
            Recording orphan = Rec("orphan", "gone", "Orbiting", null);
            var rootless = new RecordingTree { Id = "t2", RootRecordingId = "absent" };
            Recording member = Rec("member", "t2", "Orbiting", null);
            rootless.AddOrReplaceRecording(member);
            var trees = new List<RecordingTree> { rootless };

            Assert.Same(loose, RewindLauncher.ResolveLineStartRecording(loose, trees));
            Assert.Same(orphan, RewindLauncher.ResolveLineStartRecording(orphan, trees));
            Assert.Same(member, RewindLauncher.ResolveLineStartRecording(member, trees));
            Assert.Same(loose, RewindLauncher.ResolveLineStartRecording(loose, null));
            Assert.Null(RewindLauncher.ResolveLineStartRecording(null, trees));
        }

        // ---------- CanRewindPreFileCheck ----------

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void PreCheck_NoSave_FlewBeforeRecording_SaysWhy(string save)
        {
            Assert.False(RewindLauncher.CanRewindPreFileCheck(save, out string reason, false,
                flewBeforeRecording: true));
            Assert.Equal(RewindLauncher.FlewBeforeRecordingReason, reason);
        }

        [Fact]
        public void PreCheck_NoSave_LaunchLine_KeepsThePlainReason()
        {
            Assert.False(RewindLauncher.CanRewindPreFileCheck(null, out string reason, false,
                flewBeforeRecording: false));
            Assert.Equal("No rewind save available", reason);
            Assert.Equal(RewindLauncher.NoRewindSaveReason, reason);
        }

        [Fact]
        public void PreCheck_SavePresent_FlagHasNoEffect()
        {
            Assert.True(RewindLauncher.CanRewindPreFileCheck("parsek_rw_x", out string reason, false,
                flewBeforeRecording: true));
            Assert.Equal("", reason);
        }

        [Fact]
        public void PreCheck_RewindInProgress_StillWinsOverTheNoLaunchReason()
        {
            RewindContext.BeginRewind(10.0, default(BudgetSummary), 0, 0, 0f);
            Assert.False(RewindLauncher.CanRewindPreFileCheck(null, out string reason, false,
                flewBeforeRecording: true));
            Assert.Equal("Rewind already in progress", reason);
        }

        // ---------- CanRewind over committed trees ----------

        [Fact]
        public void CanRewind_LineBeganInFlight_RootAndBranch_SayWhy_AndLog()
        {
            Recording root = Rec("root-old", "t-old", "Orbiting", null);
            Recording branch = Rec("branch-old", "t-old", "EVA", null);
            RecordingStore.AddCommittedTreeForTesting(Tree("t-old", root, branch));

            Assert.False(RewindLauncher.CanRewind(root, out string rootReason, isRecording: false));
            Assert.Equal(RewindLauncher.FlewBeforeRecordingReason, rootReason);
            Assert.False(RewindLauncher.CanRewind(branch, out string branchReason, isRecording: false));
            Assert.Equal(RewindLauncher.FlewBeforeRecordingReason, branchReason);

            Assert.Contains(logLines, l => l.Contains("[Rewind]")
                && l.Contains("No rewind save for rec=root-old lineStart=root-old")
                && l.Contains("startSituation=Orbiting")
                && l.Contains("line began in flight"));
        }

        [Fact]
        public void CanRewind_LaunchLineWithoutSave_KeepsThePlainReason_AndLogs()
        {
            Recording root = Rec("root-launch", "t-launch", "Prelaunch", "Launch Pad");
            RecordingStore.AddCommittedTreeForTesting(Tree("t-launch", root));

            Assert.False(RewindLauncher.CanRewind(root, out string reason, isRecording: false));
            Assert.Equal("No rewind save available", reason);
            Assert.Contains(logLines, l => l.Contains("[Rewind]")
                && l.Contains("lineStart=root-launch")
                && l.Contains("launch line, save missing"));
        }

        [Fact]
        public void CanRewind_NullRecording_KeepsThePlainReason()
        {
            Assert.False(RewindLauncher.CanRewind(null, out string reason, isRecording: false));
            Assert.Equal("No rewind save available", reason);
        }

        [Fact]
        public void ResolvedSaveFileMissing_KeepsItsOwnReason()
        {
            Assert.False(RewindLauncher.CanRewindWithResolvedSaveState(
                "parsek_rw_abc", saveExists: false, out string reason, isRecording: false));
            Assert.Equal("Rewind save file missing", reason);
        }

        // ---------- Mission Rewatch hover ----------

        [Fact]
        public void RewatchEntry_NoLaunchSaveWithTheReason_ShowsIt()
        {
            var i = new RewatchEntryInputs
            {
                SceneIsSpaceCenter = true,
                HasRoot = true,
                CanRewind = false,
                CanRewindReason = RewindLauncher.FlewBeforeRecordingReason,
                FreeDiskBytes = -1,
            };
            RewatchEntryVerdict v = RewatchDecisions.EvaluateEntry(i);
            Assert.Equal(RewatchDecisions.TokenNoLaunchSave, v.Token);
            Assert.Equal(RewindLauncher.FlewBeforeRecordingReason, v.Hover);
        }

        // ---------- Wording ----------

        [Fact]
        public void Reason_IsPlainPlayerWords_InTheHouseVoice()
        {
            string r = RewindLauncher.FlewBeforeRecordingReason;
            Assert.Equal(
                "This ship was already flying before Parsek recorded it, so there is no launch to go back to",
                r);
            Assert.False(r.EndsWith(".", StringComparison.Ordinal));
            foreach (char c in r)
                Assert.True(c < 128, "reason must be plain ASCII");
        }
    }
}
