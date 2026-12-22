using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A recording whose files cannot be written must not cost the flight it belongs to
    /// (todo SAVE-LOCKED-FILE-DROPS-FLIGHT): the active and pending tree writers write the tree
    /// node from memory anyway, naming the failed recording by the epoch and hashes of its last
    /// good files, and the recording stays dirty so the next save writes it.
    /// </summary>
    [Collection("Sequential")]
    public class UnwritableFlightMemberTests : IDisposable
    {
        private const string TreeId = "tree_flight";
        private readonly List<string> logLines = new List<string>();
        private readonly string saveRoot;
        private readonly GameScenes originalScene;
        private readonly bool priorStoreSuppress;

        public UnwritableFlightMemberTests()
        {
            originalScene = HighLogic.LoadedScene;
            priorStoreSuppress = RecordingStore.SuppressLogging;
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            RewindContext.ResetForTesting();
            ParsekScenario.SetInstanceForTesting(null);
            SidecarLockRetry.ResetForTesting();
            SidecarFileCommitBatch.BeforeFileOperationForTesting = null;
            RecordingSidecarStore.SkipSidecarCurrencyCheckForTesting = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            HighLogic.LoadedScene = GameScenes.SPACECENTER;
            saveRoot = Path.Combine(Path.GetTempPath(), "parsek-unwritable-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(saveRoot);
            RecordingPaths.SaveRootOverrideForTesting = saveRoot;
        }

        public void Dispose()
        {
            HighLogic.LoadedScene = originalScene;
            SidecarFileCommitBatch.BeforeFileOperationForTesting = null;
            SidecarLockRetry.ResetForTesting();
            ParsekScenario.PersistentSavePathOverrideForTesting = null;
            RecordingPaths.SaveRootOverrideForTesting = null;
            try { Directory.Delete(saveRoot, true); } catch { }
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            RewindContext.ResetForTesting();
            ParsekScenario.SetInstanceForTesting(null);
            RecordingStore.SuppressLogging = priorStoreSuppress;
            ParsekLog.SuppressLogging = true;
        }

        internal static Recording Rec(string id, string name, uint pid, string treeId = TreeId, int points = 4)
        {
            var rec = new Recording
            {
                RecordingId = id,
                RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion,
                RecordingSchemaGeneration = RecordingStore.CurrentRecordingSchemaGeneration,
                VesselName = name,
                VesselPersistentId = pid,
                TreeId = treeId,
            };
            AddPoints(rec, points);
            rec.MarkFilesDirty();
            return rec;
        }

        internal static void AddPoints(Recording rec, int count)
        {
            int start = rec.Points.Count;
            for (int i = start; i < start + count; i++)
                rec.Points.Add(new TrajectoryPoint
                {
                    ut = 100.0 + 10 * i, altitude = 1000.0 * i, bodyName = "Kerbin",
                    rotation = new UnityEngine.Quaternion(0, 0, 0, 1),
                });
        }

        // One flight: the rocket plus two pieces of debris.
        internal static RecordingTree Flight(string treeId = TreeId)
        {
            var tree = new RecordingTree
            {
                Id = treeId, TreeName = "Mun Flight",
                RootRecordingId = "rec_rocket", ActiveRecordingId = "rec_rocket",
            };
            tree.AddOrReplaceRecording(Rec("rec_rocket", "Mun Rocket", 11u, treeId));
            tree.AddOrReplaceRecording(Rec("rec_booster", "Booster Debris", 12u, treeId));
            tree.AddOrReplaceRecording(Rec("rec_fairing", "Fairing Debris", 13u, treeId));
            return tree;
        }

        internal static string TrajectoryPath(string id)
        {
            return RecordingPaths.ResolveSaveScopedPath(RecordingPaths.BuildTrajectoryRelativePath(id));
        }

        internal static ConfigNode Save()
        {
            var node = new ConfigNode("PARSEK");
            ParsekScenario.SaveTreeRecordings(node);
            return node;
        }

        internal static string[] SavedIds(ConfigNode node)
        {
            return node.GetNodes("RECORDING_TREE")
                .SelectMany(t => t.GetNodes("RECORDING")).Select(r => r.GetValue("recordingId"))
                .OrderBy(s => s, StringComparer.Ordinal).ToArray();
        }

        internal static ConfigNode SavedRecording(ConfigNode node, string id)
        {
            return node.GetNodes("RECORDING_TREE")
                .SelectMany(t => t.GetNodes("RECORDING"))
                .First(r => r.GetValue("recordingId") == id);
        }

        internal static void WriteActiveTreeNode(ConfigNode node, RecordingTree tree)
        {
            typeof(ParsekScenario).GetMethod("WriteActiveTreeNode",
                    System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
                .Invoke(null, new object[] { node, tree, null, false });
        }

        /// <summary>Every rename that touches one recording's files fails with a non-lock error.</summary>
        private static void FailWritesOf(string recordingId)
        {
            SidecarFileCommitBatch.BeforeFileOperationForTesting = (op, source, destination, backup) =>
            {
                if (Path.GetFileName(destination ?? "").StartsWith(recordingId, StringComparison.Ordinal)
                    || Path.GetFileName(source ?? "").StartsWith(recordingId, StringComparison.Ordinal))
                    throw new IOException("injected disk error", unchecked((int)0x8007001F));
            };
        }

        // Control: with every file writable the flight is in the save.
        [Fact]
        public void EveryFileWritable_FlightIsSaved()
        {
            PendingTreeSlot.StashPendingTree(Flight(), PendingTreeState.Limbo);
            Assert.Equal(new[] { "rec_booster", "rec_fairing", "rec_rocket" }, SavedIds(Save()));
            Assert.DoesNotContain(logLines, l => l.Contains("whose files could not be written"));
        }

        // Fails if: the pending writer skips its tree node again when one recording's file
        // cannot be replaced (a folder in its place makes the move throw the IOException a
        // locked file gives). The whole flight must stay in the save, the failed recording too.
        [Fact]
        public void OneDebrisFileUnwritable_PendingWriter_TheWholeFlightIsStillSaved()
        {
            RecordingTree tree = Flight();
            PendingTreeSlot.StashPendingTree(tree, PendingTreeState.Limbo);
            Directory.CreateDirectory(TrajectoryPath("rec_fairing"));

            ConfigNode saved = Save();

            Assert.True(File.Exists(TrajectoryPath("rec_rocket")), "the rocket's own file was written");
            Assert.Equal(new[] { "rec_booster", "rec_fairing", "rec_rocket" }, SavedIds(saved));
            Assert.True(tree.Recordings["rec_fairing"].FilesDirty, "the failed recording is written again next save");
            Assert.False(tree.Recordings["rec_rocket"].FilesDirty);
            Assert.Contains(logLines, l => l.Contains("[Scenario]") && l.Contains("SavePendingTreeIfAny")
                && l.Contains("whose files could not be written [rec_fairing]"));
        }

        // Fails if: the live flight writer (an F5 in flight) skips the node again.
        [Fact]
        public void OneDebrisFileUnwritable_ActiveWriter_TheWholeFlightIsStillSaved()
        {
            RecordingTree tree = Flight();
            Directory.CreateDirectory(TrajectoryPath("rec_fairing"));
            var node = new ConfigNode("PARSEK");

            WriteActiveTreeNode(node, tree);

            Assert.True(File.Exists(TrajectoryPath("rec_rocket")), "the rocket's own file was written");
            Assert.Equal(new[] { "rec_booster", "rec_fairing", "rec_rocket" }, SavedIds(node));
            Assert.True(ParsekScenario.IsActiveTreeNode(node.GetNode("RECORDING_TREE")));
            Assert.True(tree.Recordings["rec_fairing"].FilesDirty);
            Assert.Contains(logLines, l => l.Contains("SaveActiveTreeIfAny") && l.Contains("active tree 'Mun Flight'")
                && l.Contains("whose files could not be written [rec_fairing]"));
            Assert.Contains(logLines, l => l.Contains("OnSave: wrote ACTIVE tree 'Mun Flight' (3 recording(s)"));
        }

        // Fails if: a dirty recording that shares its id with a committed one stops cancelling
        // the pending tree. It protects committed history before the player agrees to a merge.
        [Fact]
        public void PendingTree_DirtyCommittedOverlap_IsStillSkipped()
        {
            RecordingTree tree = Flight();
            var committedCopy = new RecordingTree { Id = "tree_committed", TreeName = "Committed", RootRecordingId = "rec_booster" };
            Recording committedBooster = Rec("rec_booster", "Booster Debris", 12u, "tree_committed");
            committedCopy.AddOrReplaceRecording(committedBooster);
            RecordingStore.AddCommittedTreeForTesting(committedCopy);
            RecordingStore.AddCommittedInternal(committedBooster);
            RecordingSidecarStore.SkipSidecarCurrencyCheckForTesting = true;
            PendingTreeSlot.StashPendingTree(tree, PendingTreeState.Finalized);

            ConfigNode saved = Save();

            Assert.DoesNotContain(saved.GetNodes("RECORDING_TREE"), n => ParsekScenario.IsPendingTreeNode(n));
            Assert.Contains(logLines, l => l.Contains("SavePendingTreeIfAny: skipped pending tree 'Mun Flight'")
                && l.Contains("share an id with a committed recording"));
        }

        // The real shape of lane QL-20's first flight: another program holds the file so that it
        // cannot even be opened, and the currency check, which reads before anything is written,
        // threw and ended the whole save. A real no-sharing handle over the whole save.
        [Theory]
        [InlineData("active", true)]
        [InlineData("active", false)]
        [InlineData("pending", true)]
        [InlineData("pending", false)]
        [InlineData("committed", false)]
        public void FileHeldWithNoSharing_TheSaveStillHoldsTheFlight(string writer, bool recordedMore)
        {
            RecordingTree tree = Flight();
            ConfigNode Write()
            {
                if (writer != "active")
                    return Save();
                var node = new ConfigNode("PARSEK");
                SidecarLockRetry.BeginScope("save"); // SaveTreeRecordings' scope, which calls this writer
                try { WriteActiveTreeNode(node, tree); }
                finally { SidecarLockRetry.EndScope(); }
                return node;
            }
            if (writer == "pending")
                PendingTreeSlot.StashPendingTree(tree, PendingTreeState.Limbo);
            else if (writer == "committed")
                Assert.True(TreeCommitService.CommitTree(tree));
            string firstHash = SavedRecording(Write(), "rec_fairing").GetValue("precHash");
            Assert.False(string.IsNullOrEmpty(firstHash));
            Recording fairing = tree.Recordings["rec_fairing"];
            if (recordedMore)
            {
                AddPoints(fairing, 3);
                fairing.MarkFilesDirty();
            }
            SidecarVerifiedStamps.ResetForTesting();
            int waits = 0;
            SidecarLockRetry.WaitForTesting = ms => waits++;

            // Linux refuses the open but not the rename; Windows refuses both.
            string heldPath = TrajectoryPath("rec_fairing");
            SidecarFileCommitBatch.BeforeFileOperationForTesting = (op, source, destination, backup) =>
            {
                if (source == heldPath || destination == heldPath)
                    throw new IOException("Sharing violation", unchecked((int)0x80070020));
            };

            ConfigNode held;
            using (new FileStream(heldPath, FileMode.Open, FileAccess.Read, FileShare.None))
                held = Write();
            SidecarFileCommitBatch.BeforeFileOperationForTesting = null;

            Assert.Equal(new[] { "rec_booster", "rec_fairing", "rec_rocket" }, SavedIds(held));
            Assert.Equal(firstHash, SavedRecording(held, "rec_fairing").GetValue("precHash"));
            Assert.InRange(waits, 1, SidecarLockRetry.BudgetMs / SidecarLockRetry.RetryWaitMs);
            if (writer != "committed")
                Assert.Contains(logLines, l => l.Contains(
                    "written from memory with 1 recording(s) whose files could not be written [rec_fairing]"));

            ConfigNode free = Write();
            Assert.Equal(recordedMore, SavedRecording(free, "rec_fairing").GetValue("precHash") != firstHash);
            Assert.False(fairing.FilesDirty);
        }

        // A committed flight flown again and merged: persistent.sfs still names its files from
        // before the merge. A save that cannot check or write the merged recording's file names the
        // merged bytes on disk, not the older ones, or the merged flying would be out of the save.
        // "saved": a quicksave wrote the merged bytes before. "merged": only the commit did.
        // "after": the hold starts right after this save wrote them.
        [Theory]
        [InlineData("saved")]
        [InlineData("merged")]
        [InlineData("after")]
        public void MergedFlight_FileHeldAtTheNextSave_TheSaveNamesTheMergedData(string mode)
        {
            RecordingTree first = Flight();
            Assert.True(TreeCommitService.CommitTree(first));
            WritePersistentSfs(Save());
            RecordingTree again = RecordingTree.DeepClone(first);
            CommittedTreeRestoreAttempt.ArmCommittedTreeRestoreAttempt(first, "test");
            foreach (string id in new[] { "rec_fairing", "rec_rocket" })
            {
                AddPoints(again.Recordings[id], 3);
                again.Recordings[id].MarkFilesDirty();
            }
            Assert.True(TreeCommitService.CommitTree(again));
            if (mode == "saved")
                Save();
            SidecarVerifiedStamps.ResetForTesting();
            SidecarLockRetry.WaitForTesting = ms => { };

            string heldPath = TrajectoryPath("rec_fairing");
            ConfigNode held;
            if (mode == "after")
            {
                bool written = false;
                SidecarFileCommitBatch.BeforeFileOperationForTesting =
                    (op, source, destination, backup) => written |= destination == heldPath;
                SidecarLockRetry.HeldByAnotherProgramForTesting = p => written && p == heldPath;
                held = Save();
                Assert.True(written);
            }
            else
            {
                SidecarFileCommitBatch.BeforeFileOperationForTesting = (op, source, destination, backup) =>
                {
                    if (source == heldPath || destination == heldPath)
                        throw new IOException("Sharing violation", unchecked((int)0x80070020));
                };
                using (new FileStream(heldPath, FileMode.Open, FileAccess.Read, FileShare.None))
                    held = Save();
            }
            SidecarFileCommitBatch.BeforeFileOperationForTesting = null;
            SidecarLockRetry.HeldByAnotherProgramForTesting = null;
            Assert.Contains(logLines, l => l.Contains("unwritable recording(s) [rec_fairing]")
                && l.Contains("splicedFromDisk=0") && l.Contains("namedByMemory=1"));

            RecordingStore.ResetForTesting();
            RecordingPaths.SaveRootOverrideForTesting = saveRoot;
            SidecarVersionResolution.BeginColdLoad(held);
            ParsekScenario.LoadRecordingTrees(held, RecordingStore.CommittedRecordings);
            SidecarVersionResolution.End("test");
            Assert.Equal(7, Assert.Single(RecordingStore.CommittedTrees).Recordings.Values
                .Where(r => r.VesselPersistentId == 13u).SelectMany(r => r.Points).Select(p => p.ut).Distinct().Count());
        }

        private void WritePersistentSfs(ConfigNode parsek)
        {
            ConfigNode scenario = parsek.CreateCopy();
            scenario.name = "SCENARIO";
            scenario.AddValue("name", "ParsekScenario");
            var game = new ConfigNode("GAME");
            game.AddNode(scenario);
            var root = new ConfigNode();
            root.AddNode(game);
            string path = Path.Combine(saveRoot, "persistent.sfs");
            root.Save(path);
            ParsekScenario.PersistentSavePathOverrideForTesting = path;
        }

        // A hold that ends within the wait: the check goes on as if nothing had happened, and a
        // recording with nothing new is not rewritten.
        [Fact]
        public void FileHeldForAMoment_TheCheckWaits_AndNothingIsRewritten()
        {
            PendingTreeSlot.StashPendingTree(Flight(), PendingTreeState.Limbo);
            string firstHash = SavedRecording(Save(), "rec_fairing").GetValue("precHash");
            int epoch = PendingTreeSlot.PendingTree.Recordings["rec_fairing"].SidecarEpoch;
            SidecarVerifiedStamps.ResetForTesting();
            FileStream holder = new FileStream(
                TrajectoryPath("rec_fairing"), FileMode.Open, FileAccess.Read, FileShare.None);
            int waits = 0;
            SidecarLockRetry.WaitForTesting = ms =>
            {
                waits++;
                holder?.Dispose();
                holder = null;
            };
            ConfigNode saved;
            try { saved = Save(); }
            finally { holder?.Dispose(); }

            Assert.Equal(1, waits);
            Assert.Equal(firstHash, SavedRecording(saved, "rec_fairing").GetValue("precHash"));
            Assert.Equal(epoch, PendingTreeSlot.PendingTree.Recordings["rec_fairing"].SidecarEpoch);
            Assert.DoesNotContain(logLines, l => l.Contains("written from memory with"));
        }

        // The repeating form: a recording that came back from a load with no file of its own.
        // Nothing is locked any more, yet every later save of the flight used to leave it out.
        [Fact]
        public void MemberLoadedWithoutItsFile_PendingWriter_LaterSavesStillHoldTheFlight()
        {
            RecordingTree tree = Flight();
            tree.AddOrReplaceRecording(LoadedWithoutItsFile());
            PendingTreeSlot.StashPendingTree(tree, PendingTreeState.Limbo);

            Save();
            ConfigNode second = Save();

            Assert.Equal(new[] { "rec_booster", "rec_empty", "rec_fairing", "rec_rocket" }, SavedIds(second));
        }

        // The same repeating form through the active writer: the plan still skips the empty
        // recording's write (never nothing over a good file) but the node is written.
        [Fact]
        public void MemberLoadedWithoutItsFile_ActiveWriter_LaterSavesStillHoldTheFlight()
        {
            RecordingTree tree = Flight();
            Recording empty = LoadedWithoutItsFile();
            empty.MarkFilesDirty();
            tree.AddOrReplaceRecording(empty);

            var first = new ConfigNode("PARSEK");
            WriteActiveTreeNode(first, tree);
            var second = new ConfigNode("PARSEK");
            WriteActiveTreeNode(second, tree);

            Assert.Equal(new[] { "rec_booster", "rec_empty", "rec_fairing", "rec_rocket" }, SavedIds(second));
            Assert.False(File.Exists(TrajectoryPath("rec_empty")), "nothing is written for the empty recording");
            Assert.Contains(logLines, l => l.Contains("skipped empty sidecar overwrite for hydration-failed recording 'rec_empty'"));
        }

        private static Recording LoadedWithoutItsFile()
        {
            var empty = new Recording
            {
                RecordingId = "rec_empty", VesselName = "Probe", VesselPersistentId = 14u, TreeId = TreeId,
                RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion,
                RecordingSchemaGeneration = RecordingStore.CurrentRecordingSchemaGeneration,
            };
            Assert.False(RecordingSidecarStore.LoadRecordingFiles(empty));
            Assert.Equal("trajectory-missing", empty.SidecarLoadFailureReason);
            return empty;
        }

        // The main round trip: save a flight, record more, one recording's write fails, save,
        // load. Every recording is there, the failed one with its earlier data, the others with
        // the new data. After one more good save everything is up to date.
        [Fact]
        public void OneWriteFails_RoundTrip_FailedRecordingKeepsItsEarlierData()
        {
            RecordingTree tree = Flight();
            PendingTreeSlot.StashPendingTree(tree, PendingTreeState.Limbo);
            Save();
            Recording fairing = tree.Recordings["rec_fairing"];
            int goodEpoch = fairing.SidecarEpoch;
            string goodHash = fairing.PrecHash;
            Assert.False(string.IsNullOrEmpty(goodHash));

            foreach (Recording rec in tree.Recordings.Values)
            {
                AddPoints(rec, 2);
                rec.MarkFilesDirty();
            }
            FailWritesOf("rec_fairing");
            ConfigNode failedSave = Save();
            SidecarFileCommitBatch.BeforeFileOperationForTesting = null;

            // Memory names the last good files: the epoch is restored, no hash of the bytes
            // that never reached the disk is assigned, and the recording stays dirty.
            Assert.Equal(goodEpoch, fairing.SidecarEpoch);
            Assert.Equal(goodHash, fairing.PrecHash);
            Assert.True(fairing.FilesDirty);
            ConfigNode fairingNode = SavedRecording(failedSave, "rec_fairing");
            Assert.Equal(goodEpoch.ToString(System.Globalization.CultureInfo.InvariantCulture),
                fairingNode.GetValue("sidecarEpoch"));
            Assert.Equal(goodHash, fairingNode.GetValue("precHash"));
            Assert.Equal(goodHash, SidecarContentHash.ComputeFile(TrajectoryPath("rec_fairing")));

            // Load the save the failed write produced.
            Assert.True(LoadInFreshStore(failedSave, out RecordingTree loaded));
            Assert.Equal(3, loaded.Recordings.Count);
            Assert.Equal(4, loaded.Recordings["rec_fairing"].Points.Count);
            Assert.Equal(6, loaded.Recordings["rec_rocket"].Points.Count);
            Assert.Equal(6, loaded.Recordings["rec_booster"].Points.Count);
            Assert.False(loaded.Recordings["rec_fairing"].SidecarLoadFailed);

            // Back in the session that kept flying: one good save brings everything up to date.
            RecordingStore.ResetForTesting();
            RecordingPaths.SaveRootOverrideForTesting = saveRoot;
            PendingTreeSlot.StashPendingTree(tree, PendingTreeState.Limbo);
            ConfigNode goodSave = Save();
            Assert.All(tree.Recordings.Values, r => Assert.False(r.FilesDirty));
            Assert.True(LoadInFreshStore(goodSave, out RecordingTree reloaded));
            Assert.All(reloaded.Recordings.Values, r => Assert.Equal(6, r.Points.Count));
        }

        private bool LoadInFreshStore(ConfigNode saved, out RecordingTree loaded)
        {
            RecordingStore.ResetForTesting();
            RecordingPaths.SaveRootOverrideForTesting = saveRoot;
            bool restored = ParsekScenario.TryRestoreActiveTreeNode(saved);
            loaded = PendingTreeSlot.PendingTree;
            return restored && loaded != null;
        }

        // A write whose batch fails partway leaves the files the epoch names in place: the
        // trajectory replaced first is rolled back, so memory's last good hash is still the
        // head's, and the epoch bumped for the write is restored.
        [Fact]
        public void BatchFailsPartway_MemoryAndDiskStillAgreeOnTheLastGoodFiles()
        {
            Recording rec = Rec("rec_probe", "Probe", 21u);
            rec.VesselSnapshot = new ConfigNode("VESSEL");
            rec.VesselSnapshot.AddValue("name", "Probe");
            Assert.True(RecordingSidecarStore.SaveRecordingFiles(rec));
            int goodEpoch = rec.SidecarEpoch;
            string goodPrec = rec.PrecHash;
            string goodVessel = rec.VesselSnapshotHash;
            string vesselPath = RecordingPaths.ResolveSaveScopedPath(
                RecordingPaths.BuildVesselSnapshotRelativePath("rec_probe"));

            AddPoints(rec, 3);
            rec.VesselSnapshot.SetValue("name", "Probe Mk2");
            rec.MarkFilesDirty();
            SidecarFileCommitBatch.BeforeFileOperationForTesting = (op, source, destination, backup) =>
            {
                if (string.Equals(destination, vesselPath, StringComparison.Ordinal))
                    throw new IOException("injected disk error", unchecked((int)0x8007001F));
            };

            Assert.False(RecordingSidecarStore.SaveRecordingFiles(rec));

            Assert.Equal(goodEpoch, rec.SidecarEpoch);
            Assert.Equal(goodPrec, rec.PrecHash);
            Assert.Equal(goodVessel, rec.VesselSnapshotHash);
            Assert.True(rec.FilesDirty);
            Assert.Equal(goodPrec, SidecarContentHash.ComputeFile(TrajectoryPath("rec_probe")));
            Assert.Equal(goodVessel, SidecarContentHash.ComputeFile(vesselPath));
        }
    }
}
