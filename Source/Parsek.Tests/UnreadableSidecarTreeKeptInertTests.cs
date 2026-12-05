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
    /// provisional keep their existing handling. Driven over real hashed sidecars through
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
            Ledger.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ParsekScenario.TakeLoadDroppedRecordingIds();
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
            // No "different Parsek version" notice for it.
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
