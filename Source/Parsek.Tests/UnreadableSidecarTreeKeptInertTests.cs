using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Owner ruling 2026-12-05 (todo UNREADABLE-SIDECAR-DROPS-MISSION-FOR-GOOD): a committed
    /// tree with a committed recording whose sidecar file is there but cannot be read (a head
    /// torn or zero-filled by a power loss, a file another program holds locked during the load)
    /// is set aside inert on a cold load instead of being dropped: its node is written back
    /// verbatim, its recording ids stay known (so its ledger rows keep their tags), and the next
    /// cold load with a good file restores it. A missing trajectory and a failing Re-Fly
    /// provisional keep their existing handling, and so does a tree whose active or pending
    /// node the same save also holds (a restore attempt or a resumed Re-Fly session restores
    /// against the committed copy). Driven over real hashed sidecars through
    /// <c>ParsekScenario.SaveTreeRecordings</c> and <c>ParsekScenario.LoadRecordingTrees</c>.
    /// </summary>
    [Collection("Sequential")]
    public class UnreadableSidecarTreeKeptInertTests : IDisposable
    {
        private const string TreeId = "tree_unreadable";
        private const string RootId = "root_unreadable";
        private const string ChildId = "child_unreadable";

        private readonly List<string> logLines = new List<string>();
        private readonly string saveRoot;

        public UnreadableSidecarTreeKeptInertTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ResetAll();
            RecordingStore.SuppressLogging = false;
            RecordingSidecarStore.WriteReadableSidecarMirrorsOverrideForTesting = false;
            KspStatePatcher.SuppressUnityCallsForTesting = true;

            saveRoot = Path.Combine(Path.GetTempPath(), "parsek-unreadable-sidecar-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(saveRoot);
            RecordingPaths.SaveRootOverrideForTesting = saveRoot;
        }

        public void Dispose()
        {
            RecordingPaths.SaveRootOverrideForTesting = null;
            RecordingSidecarStore.WriteReadableSidecarMirrorsOverrideForTesting = null;
            try { Directory.Delete(saveRoot, true); } catch { }
            ResetAll();
            Parsek.Rendering.SmoothingPipeline.ResetForTesting();
            KspStatePatcher.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
        }

        private static void ResetAll()
        {
            SidecarVersionResolution.ResetForTesting();
            RecordingStore.ResetForTesting();
            GameStateStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            Ledger.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ParsekScenario.TakeLoadDroppedRecordingIds();
            ParsekScenario.ClearPendingQuickloadResumeContext();
            ParsekScenario.ClearRestoredQuicksaveTreeFactsForTesting();
            ParsekScenario.pendingActiveTreeResumeRewindSave = null;
            RewindContext.ResetForTesting();
            RevertDetector.ResetForTesting();
        }

        // ---------------------------------------------------------------- end to end

        // catches: DropFailedSidecarHydrationRecordings dropping the whole tree when the ROOT's
        // head is torn (a power loss after the swap, the .sfs naming the new hash), so the next
        // save no longer names it and the mission is gone for good.
        [Fact]
        public void TornRootHead_TreeKeptInert_SavedVerbatim_AndRestoredOnceTheFileIsGood()
        {
            ConfigNode saved = SaveCommittedTree();
            ConfigNode savedTree = saved.GetNode("RECORDING_TREE");
            string rootHead = HeadPath(RootId);
            byte[] good = File.ReadAllBytes(rootHead);
            File.WriteAllBytes(rootHead, Garble(good));

            ColdLoad(saved);

            Assert.Empty(RecordingStore.CommittedTrees);
            Assert.Empty(RecordingStore.CommittedRecordings);
            InertRecordingTrees.Entry entry = Assert.Single(InertRecordingTrees.Entries);
            Assert.Equal(TreeId, entry.TreeId);
            Assert.True(InertRecordingTrees.IsUnreadableSidecarReason(entry.Reason), entry.Reason);
            Assert.True(InertRecordingTrees.ContainsRecordingId(RootId));
            Assert.True(InertRecordingTrees.ContainsRecordingId(ChildId));
            // Not handed to the ledger as dropped: its rows keep their tags.
            Assert.Null(ParsekScenario.TakeLoadDroppedRecordingIds());
            Assert.Contains(RootId, ParsekScenario.BuildValidRecordingIdsForKspLoad());
            Assert.Contains(logLines, l => l.Contains("[WARN][Scenario]")
                && l.Contains("id=" + TreeId) && l.Contains("whose sidecar could not be read")
                && l.Contains("next cold load reads it again"));
            Assert.Contains(logLines, l => l.Contains("[InertTrees]")
                && l.Contains("1 committed tree(s) with an unreadable sidecar file kept inert"));
            // The player hears of it once per load (owner, 2026-12-29).
            Assert.Equal("1 recorded mission could not be read. It is kept and read again when you load the save; "
                + "until then a rewind does not bring back its ships.",
                InertRecordingTrees.TakeLoadNotice());
            Assert.Null(InertRecordingTrees.TakeLoadNotice());
            // The torn head is left where it was: nothing rewrote it.
            Assert.Equal(Garble(good), File.ReadAllBytes(rootHead));

            // The next save writes the node back verbatim.
            var next = new ConfigNode("PARSEK_SCENARIO");
            ParsekScenario.SaveTreeRecordings(next);
            ConfigNode reEmitted = Assert.Single(next.GetNodes("RECORDING_TREE"));
            Assert.Equal(savedTree.ToString(), reEmitted.ToString());

            // A later cold load with the file readable again restores the tree normally.
            File.WriteAllBytes(rootHead, good);
            ResetAll();
            ColdLoad(next);
            Assert.Equal(0, InertRecordingTrees.Count);
            RecordingTree restored = Assert.Single(RecordingStore.CommittedTrees);
            Assert.Equal(TreeId, restored.Id);
            Assert.Equal(2, restored.Recordings.Count);
            Assert.Equal(3, restored.Recordings[RootId].Points.Count);
            Assert.Equal(2, RecordingStore.CommittedRecordings.Count);
        }

        // catches: a zero-filled CHILD head (no hash resolution: the epoch rule reads the bytes)
        // pruning just that member, rewriting the tree's branch points and losing it on save.
        [Fact]
        public void ZeroFilledChildHead_WithoutNamedHash_TreeKeptInertWhole()
        {
            ConfigNode saved = SaveCommittedTree();
            foreach (ConfigNode recNode in saved.GetNode("RECORDING_TREE").GetNodes("RECORDING"))
                recNode.RemoveValue("precHash");
            string childHead = HeadPath(ChildId);
            File.WriteAllBytes(childHead, new byte[new FileInfo(childHead).Length]);

            ColdLoad(saved);

            Assert.Empty(RecordingStore.CommittedTrees);
            InertRecordingTrees.Entry entry = Assert.Single(InertRecordingTrees.Entries);
            Assert.True(InertRecordingTrees.IsUnreadableSidecarReason(entry.Reason), entry.Reason);
            Assert.Equal(2, entry.Node.GetNodes("RECORDING").Length);
            Assert.Null(ParsekScenario.TakeLoadDroppedRecordingIds());
        }

        // catches: a read exception (antivirus or cloud sync holding the file during the load)
        // reading as a broken recording and dropping the mission.
        [Fact]
        public void HeadLockedDuringTheLoad_TreeKeptInert_AndRestoredOnTheNextLoad()
        {
            ConfigNode saved = SaveCommittedTree();
            string rootHead = HeadPath(RootId);

            using (new FileStream(rootHead, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                ColdLoad(saved);
            }

            Assert.Empty(RecordingStore.CommittedTrees);
            InertRecordingTrees.Entry entry = Assert.Single(InertRecordingTrees.Entries);
            Assert.True(InertRecordingTrees.IsUnreadableSidecarReason(entry.Reason), entry.Reason);

            var next = new ConfigNode("PARSEK_SCENARIO");
            ParsekScenario.SaveTreeRecordings(next);
            ResetAll();
            ColdLoad(next);
            Assert.Single(RecordingStore.CommittedTrees);
            Assert.Equal(0, InertRecordingTrees.Count);
        }

        // The unchanged half: a MISSING head still loads the tree with that recording empty
        // and its named hash kept (retried on the next load), never inert.
        [Fact]
        public void MissingRootHead_TreeStillLoads_NotInert()
        {
            ConfigNode saved = SaveCommittedTree();
            string namedHash = saved.GetNode("RECORDING_TREE").GetNodes("RECORDING")
                .First(n => n.GetValue("recordingId") == RootId).GetValue("precHash");
            File.Delete(HeadPath(RootId));

            ColdLoad(saved);

            Assert.Equal(0, InertRecordingTrees.Count);
            RecordingTree loaded = Assert.Single(RecordingStore.CommittedTrees);
            Assert.True(loaded.Recordings[RootId].SidecarLoadFailed);
            Assert.Equal("trajectory-missing", loaded.Recordings[RootId].SidecarLoadFailureReason);
            Assert.Equal(namedHash, loaded.Recordings[RootId].PrecHash);
        }

        // ---------------------------------------------------------------- active clone beside

        private const string AttemptArmReason = "TryTakeCommittedTreeForSpawnedVesselRestore copy-on-write";
        private const string NewSegmentId = "segment_unreadable";

        // catches: a save written inside a committed-tree restore attempt (committed T beside
        // its isActive clone, GAME_STATE/ATTEMPT_EVENTS naming T) whose committed original was
        // set aside inert by a zero-filled head: the clone then restores with no committed copy,
        // the attempt is not re-armed (its held-back events dropped), and once the clone commits
        // under the same id the inert node is skipped on save, so the recording is lost anyway.
        // The tree keeps the per-recording drop instead and the attempt re-arms. (An unreadable
        // ROOT still drops the whole tree there, as before the ruling.)
        [Fact]
        public void ZeroFilledChildHead_WithActiveCloneBeside_NotSetAside_AttemptRearmsAgainstTheCommittedCopy()
        {
            ConfigNode save = SaveCommittedTreeWithActiveAttemptClone();
            Assert.Equal(2, save.GetNodes("RECORDING_TREE").Length);
            Assert.True(ParsekScenario.IsActiveTreeNode(save.GetNodes("RECORDING_TREE")[1]));
            Assert.Equal(TreeId, save.GetNode(ParsekScenario.GameStateNodeName)
                .GetNode(GameStateStore.AttemptEventsNodeName).GetValue(GameStateStore.AttemptTreeIdKey));
            string childHead = HeadPath(ChildId);
            File.WriteAllBytes(childHead, new byte[new FileInfo(childHead).Length]);

            ParsekScenario.LoadGameStateFromNodeOrFiles(save);
            SidecarVersionResolution.BeginColdLoad(save);
            try
            {
                ParsekScenario.LoadRecordingTrees(save, RecordingStore.CommittedRecordings);

                Assert.Equal(0, InertRecordingTrees.Count);
                RecordingTree committed = Assert.Single(RecordingStore.CommittedTrees);
                Assert.Equal(TreeId, committed.Id);
                // The per-recording drop as before the ruling: the child goes, the tree stays.
                Assert.True(committed.Recordings.ContainsKey(RootId));
                Assert.False(committed.Recordings.ContainsKey(ChildId));
                Assert.Contains(logLines, l => l.Contains("[WARN][Scenario]")
                    && l.Contains("id=" + TreeId) && l.Contains("whose sidecar could not be read")
                    && l.Contains("also holds the active node of the same tree")
                    && l.Contains("so it is not set aside"));
                Assert.DoesNotContain(logLines, l => l.Contains("kept inert, not loaded"));

                Assert.True(ParsekScenario.TryRestoreActiveTreeNode(
                    save, EarlyLoadKind.Cold, loadedSceneIsFlight: true));
            }
            finally
            {
                SidecarVersionResolution.End("test-cold-load");
            }

            Assert.Equal(0, InertRecordingTrees.Count);
            Assert.True(CommittedTreeRestoreAttempt.IsCommittedTreeRestoreAttemptTree(TreeId));
            Assert.Contains(RecordingStore.CommittedTrees, t => t.Id == TreeId);
            RecordingTree restored = PendingTreeSlot.PendingTree;
            Assert.NotNull(restored);
            Assert.Equal(TreeId, restored.Id);
            Assert.True(restored.Recordings.ContainsKey(NewSegmentId));
            Assert.True(restored.Recordings.ContainsKey(RootId));
            Assert.Contains(logLines, l => l.Contains("[INFO][Scenario]")
                && l.Contains("re-armed the save's committed-tree restore attempt for tree")
                && l.Contains("id=" + TreeId));
        }

        [Fact]
        public void ResolveSetAside_PendingNodeOfTheSameTree_KeepsTheDrop()
        {
            RecordingTree tree = MakeTree();
            RecordingSidecarStore.MarkSidecarLoadFailure(tree.Recordings[RootId], "stale-sidecar-epoch");
            var committedNode = new ConfigNode("RECORDING_TREE");
            committedNode.AddValue("id", TreeId);
            var pendingNode = new ConfigNode("RECORDING_TREE");
            pendingNode.AddValue("id", TreeId);
            pendingNode.AddValue("isPending", "True");
            var otherActive = new ConfigNode("RECORDING_TREE");
            otherActive.AddValue("id", "tree_other");
            otherActive.AddValue("isActive", "True");

            Assert.Null(ParsekScenario.ResolveUnreadableSidecarSetAside(
                tree, new[] { committedNode, pendingNode }, out string examples));
            Assert.Equal("", examples);
            Assert.Contains(logLines, l => l.Contains("[WARN][Scenario]")
                && l.Contains("also holds the pending node of the same tree"));

            // Another tree's active node, or none, does not change the set-aside.
            Assert.Equal(InertRecordingTrees.UnreadableSidecarReasonPrefix + "stale-sidecar-epoch",
                ParsekScenario.ResolveUnreadableSidecarSetAside(
                    tree, new[] { committedNode, otherActive }, out examples));
            Assert.Equal(RootId + ":stale-sidecar-epoch", examples);

            Assert.Equal("active", ParsekScenario.FindParkedTreeNodeKind(new[] { otherActive }, "tree_other"));
            Assert.Null(ParsekScenario.FindParkedTreeNodeKind(new[] { committedNode }, TreeId));
            Assert.Null(ParsekScenario.FindParkedTreeNodeKind(new[] { pendingNode }, ""));
            Assert.Null(ParsekScenario.FindParkedTreeNodeKind(null, TreeId));
        }

        // ---------------------------------------------------------------- classifier

        [Theory]
        [InlineData("exception:IOException")]
        [InlineData("trajectory-invalid")]
        [InlineData("stale-sidecar-epoch")]
        [InlineData("trajectory-id-mismatch")]
        [InlineData("snapshot-vessel-invalid")]
        [InlineData("generation-mismatch")]
        public void Classify_PresentButUnreadable_IsInert(string reason)
        {
            RecordingTree tree = MakeTree();
            RecordingSidecarStore.MarkSidecarLoadFailure(tree.Recordings[ChildId], reason);

            string inert = ParsekScenario.ClassifyUnreadableCommittedSidecars(tree, out string examples);

            Assert.Equal(InertRecordingTrees.UnreadableSidecarReasonPrefix + reason, inert);
            Assert.Equal(ChildId + ":" + reason, examples);
        }

        [Fact]
        public void Classify_MissingTrajectoryWithNoPoints_KeepsTheLoadsHandling()
        {
            RecordingTree tree = MakeTree();
            Recording child = tree.Recordings[ChildId];
            child.Points.Clear();
            RecordingSidecarStore.MarkSidecarLoadFailure(child, "trajectory-missing");

            Assert.Null(ParsekScenario.ClassifyUnreadableCommittedSidecars(tree, out _));
        }

        // A never-committed Re-Fly provisional keeps the per-recording drop the load sweep expects.
        [Fact]
        public void Classify_FailingNotCommittedProvisional_KeepsTheDrop()
        {
            RecordingTree tree = MakeTree();
            Recording child = tree.Recordings[ChildId];
            child.MergeState = MergeState.NotCommitted;
            RecordingSidecarStore.MarkSidecarLoadFailure(child, "trajectory-invalid");

            Assert.Null(ParsekScenario.ClassifyUnreadableCommittedSidecars(tree, out _));
            Assert.Equal(1, ParsekScenario.DropFailedSidecarHydrationRecordings(tree, "test"));
        }

        [Fact]
        public void Classify_NoFailure_IsNull()
        {
            Assert.Null(ParsekScenario.ClassifyUnreadableCommittedSidecars(MakeTree(), out string examples));
            Assert.Equal("", examples);
            Assert.Null(ParsekScenario.ClassifyUnreadableCommittedSidecars(null, out _));
        }

        // ---------------------------------------------------------------- fixtures

        private ConfigNode SaveCommittedTree()
        {
            RecordingTree tree = MakeTree();
            foreach (Recording rec in tree.Recordings.Values)
                RecordingStore.AddCommittedInternal(rec);
            RecordingStore.AddCommittedTreeForTesting(tree);
            var node = new ConfigNode("PARSEK_SCENARIO");
            ParsekScenario.SaveTreeRecordings(node);
            Assert.True(File.Exists(HeadPath(RootId)));
            Assert.True(File.Exists(HeadPath(ChildId)));
            string path = Path.Combine(saveRoot, "persistent-parsek-" + Guid.NewGuid().ToString("N") + ".cfg");
            node.Save(path);
            ConfigNode text = ConfigNode.Load(path);
            Assert.NotNull(text);
            ResetAll();
            logLines.Clear();
            return text;
        }

        // Committed T (root, child) saved first, then the restore attempt's isActive clone
        // (root, child and a new segment off the root's branch point) and GAME_STATE/ATTEMPT_EVENTS naming
        // T, the shape an OnSave inside a live attempt writes.
        private ConfigNode SaveCommittedTreeWithActiveAttemptClone()
        {
            RecordingTree committed = MakeTree();
            foreach (Recording rec in committed.Recordings.Values)
                RecordingStore.AddCommittedInternal(rec);
            RecordingStore.AddCommittedTreeForTesting(committed);
            var node = new ConfigNode("PARSEK_SCENARIO");
            ParsekScenario.SaveTreeRecordings(node);
            Assert.False(committed.Recordings[RootId].FilesDirty);

            RecordingTree clone = RecordingTree.DeepClone(committed);
            Recording segment = NewRecording(NewSegmentId, 200.0, 240.0, 280.0);
            segment.VesselPersistentId = 333u;
            segment.ParentBranchPointId = "bp_unreadable";
            clone.AddOrReplaceRecording(segment);
            clone.BranchPoints.Single(b => b.Id == "bp_unreadable").ChildRecordingIds.Add(NewSegmentId);
            clone.ActiveRecordingId = NewSegmentId;
            clone.RebuildBackgroundMap();
            PendingTreeSlot.StashPendingTree(clone, PendingTreeState.Limbo);
            CommittedTreeRestoreAttempt.ArmCommittedTreeRestoreAttempt(committed, AttemptArmReason);

            ParsekScenario.SaveTreeRecordings(node);
            var eventsBuild = GameStateStore.BuildEventsNode(
                RecordingStore.CommittedTreeRestoreAttemptTreeId,
                RecordingStore.CommittedTreeRestoreAttemptReason);
            Assert.NotNull(eventsBuild.AttemptEvents);
            node.AddNode(ParsekScenario.BuildGameStateNode(
                Ledger.BuildSaveNode(), eventsBuild.Root, MilestoneStore.BuildMilestonesNode(),
                new ConfigNode(ParsekScenario.BaselinesNodeName),
                GameStateRecorder.BuildPendingScienceNode(GameStateRecorder.PendingScienceSubjects),
                eventsBuild.AttemptEvents));
            Assert.True(File.Exists(HeadPath(NewSegmentId)));

            string path = Path.Combine(saveRoot, "persistent-parsek-" + Guid.NewGuid().ToString("N") + ".cfg");
            node.Save(path);
            ConfigNode text = ConfigNode.Load(path);
            Assert.NotNull(text);
            ResetAll();
            logLines.Clear();
            return text;
        }

        private static void ColdLoad(ConfigNode scenario)
        {
            SidecarVersionResolution.BeginColdLoad(scenario);
            ParsekScenario.LoadRecordingTrees(scenario, RecordingStore.CommittedRecordings);
            SidecarVersionResolution.End("test-cold-load");
        }

        private static RecordingTree MakeTree()
        {
            var tree = new RecordingTree
            {
                Id = TreeId, TreeName = "Unreadable", RootRecordingId = RootId, ActiveRecordingId = null,
            };
            var root = NewRecording(RootId, 100.0, 150.0, 200.0);
            root.ChildBranchPointId = "bp_unreadable";
            var child = NewRecording(ChildId, 200.0, 260.0);
            child.ParentBranchPointId = "bp_unreadable";
            tree.AddOrReplaceRecording(root);
            tree.AddOrReplaceRecording(child);
            var bp = new BranchPoint { Id = "bp_unreadable", UT = 200.0, Type = BranchPointType.Undock };
            bp.ParentRecordingIds.Add(RootId);
            bp.ChildRecordingIds.Add(ChildId);
            tree.BranchPoints.Add(bp);
            tree.RebuildBackgroundMap();
            return tree;
        }

        private static Recording NewRecording(string id, params double[] uts)
        {
            var rec = new Recording
            {
                RecordingId = id, TreeId = TreeId, VesselName = "Unreadable " + id, VesselPersistentId = 222u,
                RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion,
                RecordingSchemaGeneration = RecordingStore.CurrentRecordingSchemaGeneration,
                SidecarEpoch = 0,
                FilesDirty = true,
            };
            foreach (double ut in uts)
            {
                rec.Points.Add(new TrajectoryPoint
                {
                    ut = ut, altitude = 1000.0, bodyName = "Kerbin",
                    rotation = Quaternion.identity, velocity = Vector3.zero,
                });
            }
            rec.ExplicitStartUT = uts[0];
            rec.ExplicitEndUT = uts[uts.Length - 1];
            return rec;
        }

        private static byte[] Garble(byte[] good)
        {
            var torn = new byte[good.Length];
            for (int i = 0; i < torn.Length; i++)
                torn[i] = (byte)(i < torn.Length / 2 ? good[i] : 0xA5);
            return torn;
        }

        private static string HeadPath(string id) =>
            RecordingPaths.ResolveSaveScopedPath(RecordingPaths.BuildTrajectoryRelativePath(id));
    }
}
