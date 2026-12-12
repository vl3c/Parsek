using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo REWIND-RESURRECTS-CLEARED-SWITCH-SESSION: a switch-segment session a load
    /// installs from its save is dropped when the save no longer describes the live game
    /// (a plain rewind, or a segment committed after the save was written and held by no
    /// live tree), and kept otherwise.
    /// </summary>
    [Collection("Sequential")]
    public class SwitchSegmentStaleLoadedSessionTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public SwitchSegmentStaleLoadedSessionTests()
        {
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekScenario.SetInstanceForTesting(null);
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static SwitchSegmentSession MakeSession(string segmentId, string treeId = "tree_seg")
        {
            return new SwitchSegmentSession
            {
                SessionId = Guid.NewGuid(),
                IntentId = Guid.NewGuid(),
                EntryReason = SwitchSegmentEntryReason.MapSwitchTo,
                TreeId = treeId,
                ParentRecordingId = "rec_parent",
                ActiveSegmentRecordingId = segmentId,
                SwitchUT = 100.0,
                PreSessionBranchPointIds = new List<string>(),
            };
        }

        private static RecordingTree MakeTree(string treeId, params string[] recordingIds)
        {
            var tree = new RecordingTree { Id = treeId, TreeName = "Duna 2" };
            foreach (string id in recordingIds)
                tree.Recordings[id] = new Recording { RecordingId = id, TreeId = treeId, VesselName = "Duna 2" };
            return tree;
        }

        private static ParsekScenario ArmScenario(SwitchSegmentSession session)
        {
            var scenario = new ParsekScenario();
            ParsekScenario.SetInstanceForTesting(scenario);
            scenario.ArmSwitchSegmentSession(session);
            return scenario;
        }

        // catches: a classifier that keeps the save's session on a plain rewind, which is
        // exactly how the play test's committed Duna 2 session came back.
        [Fact]
        public void Classify_PlainRewind_IsStaleWhateverTheSegment()
        {
            Assert.Equal("plain-rewind", SwitchSegmentAttempts.ClassifyStaleLoadedSession(
                MakeSession("rec_seg"), plainRewind: true, id => false, id => true));
        }

        // catches: dropping a live segment (F5 then F9 mid-segment) or keeping a committed one.
        [Theory]
        [InlineData(false, false, null)]
        [InlineData(false, true, null)]
        [InlineData(true, true, null)]
        [InlineData(true, false, "segment-committed")]
        public void Classify_CommittedAndHeld_Matrix(bool committed, bool heldByLiveTree, string expected)
        {
            Assert.Equal(expected, SwitchSegmentAttempts.ClassifyStaleLoadedSession(
                MakeSession("rec_seg"), plainRewind: false, id => committed, id => heldByLiveTree));
        }

        // catches: a null segment id read as "committed".
        [Fact]
        public void Classify_NoSegmentId_IsKept()
        {
            Assert.Null(SwitchSegmentAttempts.ClassifyStaleLoadedSession(
                MakeSession(null), plainRewind: false, id => true, id => false));
        }

        // catches: a drop wired to the wrong store, so a committed segment survives the load.
        [Fact]
        public void Drop_SegmentCommittedAndNoLiveTree_ClearsAndLogs()
        {
            RecordingStore.AddCommittedInternal(
                new Recording { RecordingId = "rec_seg", TreeId = "tree_seg", VesselName = "Duna 2" });
            var scenario = ArmScenario(MakeSession("rec_seg"));

            string reason = scenario.DropStaleLoadedSwitchSegmentSession(false, "test");

            Assert.Equal("segment-committed", reason);
            Assert.Null(scenario.ActiveSwitchSegmentSession);
            Assert.Contains(logLines, l => l.Contains("[SwitchSegment]")
                && l.Contains("cleared:") && l.Contains("stale-loaded-session: segment-committed")
                && l.Contains("segment=rec_seg"));
        }

        // catches: a drop that ignores the pending tree, so a resumed copy of a committed tree
        // that still holds the segment loses its session.
        [Fact]
        public void Drop_SegmentHeldByPendingTree_IsKept()
        {
            RecordingStore.AddCommittedInternal(
                new Recording { RecordingId = "rec_seg", TreeId = "tree_seg", VesselName = "Duna 2" });
            PendingTreeSlot.StashPendingTree(MakeTree("tree_seg", "rec_parent", "rec_seg"));
            var scenario = ArmScenario(MakeSession("rec_seg"));

            Assert.Null(scenario.DropStaleLoadedSwitchSegmentSession(false, "test"));
            Assert.NotNull(scenario.ActiveSwitchSegmentSession);
            Assert.Contains(logLines, l => l.Contains("[SwitchSegment]") && l.Contains("loaded session kept:"));
        }

        // catches: a drop that clears a live, uncommitted segment (an F9 into a mid-segment save).
        [Fact]
        public void Drop_UncommittedSegment_IsKept()
        {
            PendingTreeSlot.StashPendingTree(MakeTree("tree_seg", "rec_parent", "rec_seg"));
            var scenario = ArmScenario(MakeSession("rec_seg"));

            Assert.Null(scenario.DropStaleLoadedSwitchSegmentSession(false, "test"));
            Assert.NotNull(scenario.ActiveSwitchSegmentSession);
        }

        // catches: the plain-rewind branch keeping the session it read from persistent.sfs.
        [Fact]
        public void Drop_PlainRewind_Clears()
        {
            var scenario = ArmScenario(MakeSession("rec_seg"));

            Assert.Equal("plain-rewind", scenario.DropStaleLoadedSwitchSegmentSession(true, "test"));
            Assert.Null(scenario.ActiveSwitchSegmentSession);
        }

        // catches: the policy table drifting from the drop (a plain rewind keeping the save's copy).
        [Fact]
        public void Policy_PlainRewindClears_OtherKindsInstallTheSave()
        {
            Assert.Equal(LoadReconcileAction.Clear,
                LoadReconcilePolicy.Decide(LoadKind.PlainRewind, LoadStateCategory.SwitchSegmentSession).Action);
            foreach (LoadKind kind in new[] { LoadKind.Cold, LoadKind.ReFlyStart, LoadKind.DiscardReFly,
                LoadKind.StockRevert, LoadKind.QuickloadFlight, LoadKind.InSessionOther })
            {
                var d = LoadReconcilePolicy.Decide(kind, LoadStateCategory.SwitchSegmentSession);
                Assert.Equal(LoadReconcileAction.Save, d.Action);
                Assert.Contains("DropStaleLoadedSwitchSegmentSession", d.Reason);
            }
        }
    }
}
