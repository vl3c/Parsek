using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A recording of a flight in progress whose file cannot be read at the load is kept, not
    /// dropped for good (todo LOAD-UNREADABLE-FILE-DROPS-RECORDING): it stays in the active or
    /// pending tree with only what did load and the epoch and hashes its save named, is never
    /// written over, and a later load reads its data again once the file is healthy. The root,
    /// the active recording, a never-committed Re-Fly provisional and a schema mismatch keep the
    /// old drop.
    /// </summary>
    [Collection("Sequential")]
    public class UnreadableFlightMemberTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly string saveRoot;
        private readonly GameScenes originalScene;
        private readonly bool priorStoreSuppress;

        public UnreadableFlightMemberTests()
        {
            originalScene = HighLogic.LoadedScene;
            priorStoreSuppress = RecordingStore.SuppressLogging;
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            RewindContext.ResetForTesting();
            ParsekScenario.SetInstanceForTesting(null);
            SidecarLockRetry.ResetForTesting();
            SidecarLockRetry.HeldByAnotherProgramForTesting = p => false;
            SidecarFileCommitBatch.BeforeFileOperationForTesting = null;
            RecordingSidecarStore.SkipSidecarCurrencyCheckForTesting = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            HighLogic.LoadedScene = GameScenes.SPACECENTER;
            saveRoot = Path.Combine(Path.GetTempPath(), "parsek-unreadable-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(saveRoot);
            RecordingPaths.SaveRootOverrideForTesting = saveRoot;
        }

        public void Dispose()
        {
            HighLogic.LoadedScene = originalScene;
            SidecarLockRetry.ResetForTesting();
            RecordingPaths.SaveRootOverrideForTesting = null;
            try { Directory.Delete(saveRoot, true); } catch { }
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            RewindContext.ResetForTesting();
            ParsekScenario.SetInstanceForTesting(null);
            RecordingStore.SuppressLogging = priorStoreSuppress;
            ParsekLog.SuppressLogging = true;
        }

        private static string TrajectoryPath(string id) => UnwritableFlightMemberTests.TrajectoryPath(id);
        private static ConfigNode Save() => UnwritableFlightMemberTests.Save();
        private static string[] SavedIds(ConfigNode node) => UnwritableFlightMemberTests.SavedIds(node);

        private void FreshStore()
        {
            RecordingStore.ResetForTesting();
            RecordingPaths.SaveRootOverrideForTesting = saveRoot;
        }

        private ConfigNode SaveFlight(PendingTreeState state)
        {
            PendingTreeSlot.StashPendingTree(UnwritableFlightMemberTests.Flight(), state);
            ConfigNode saved = Save();
            Assert.Equal(new[] { "rec_booster", "rec_fairing", "rec_rocket" }, SavedIds(saved));
            return saved;
        }

        // One debris file is unreadable at the load. The flight resumes with that debris kept
        // empty; the next save still names its files, and a load after the file is healthy
        // brings its data back.
        [Fact]
        public void OneDebrisFileUnreadableAtLoad_ActiveTree_KeptAndReadAgainLater()
        {
            ConfigNode saved = SaveFlight(PendingTreeState.Limbo);
            ConfigNode savedFairing = UnwritableFlightMemberTests.SavedRecording(saved, "rec_fairing");
            string path = TrajectoryPath("rec_fairing");
            byte[] good = File.ReadAllBytes(path);

            FreshStore();
            File.WriteAllBytes(path, new byte[] { 1, 2, 3 });
            Assert.True(ParsekScenario.TryRestoreActiveTreeNode(saved));
            RecordingTree restored = PendingTreeSlot.PendingTree;
            Recording fairing = restored.Recordings["rec_fairing"];
            Assert.True(fairing.SidecarLoadFailed);
            Assert.True(fairing.SidecarUnreadableKept);
            Assert.Empty(fairing.Points);
            Assert.Equal(savedFairing.GetValue("precHash"), fairing.PrecHash);
            Assert.Contains(logLines, l => l.Contains("TryRestoreActiveTreeNode: kept 1 recording(s) whose files could not be read")
                && l.Contains("rec_fairing:magic-mismatch"));

            // The next save names the same files, and never writes over them.
            ConfigNode next = Save();
            Assert.Equal(new[] { "rec_booster", "rec_fairing", "rec_rocket" }, SavedIds(next));
            ConfigNode nextFairing = UnwritableFlightMemberTests.SavedRecording(next, "rec_fairing");
            Assert.Equal(savedFairing.GetValue("sidecarEpoch"), nextFairing.GetValue("sidecarEpoch"));
            Assert.Equal(savedFairing.GetValue("precHash"), nextFairing.GetValue("precHash"));
            Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(path));

            // The fault was transient: a later load reads the data again.
            File.WriteAllBytes(path, good);
            FreshStore();
            Assert.True(ParsekScenario.TryRestoreActiveTreeNode(next));
            Recording back = PendingTreeSlot.PendingTree.Recordings["rec_fairing"];
            Assert.False(back.SidecarLoadFailed);
            Assert.False(back.SidecarUnreadableKept);
            Assert.Equal(4, back.Points.Count);
        }

        // The pending (merge-waiting) tree restore keeps it the same way.
        [Fact]
        public void OneDebrisFileUnreadableAtLoad_PendingTree_Kept()
        {
            ConfigNode saved = SaveFlight(PendingTreeState.Finalized);
            Assert.Contains(saved.GetNodes("RECORDING_TREE"), n => ParsekScenario.IsPendingTreeNode(n));
            string path = TrajectoryPath("rec_booster");

            FreshStore();
            File.WriteAllBytes(path, new byte[] { 0, 0, 0, 0, 0, 0, 0, 0 });
            Assert.True(ParsekScenario.TryRestorePendingTreeNode(saved));

            RecordingTree restored = PendingTreeSlot.PendingTree;
            Assert.Equal(3, restored.Recordings.Count);
            Assert.True(restored.Recordings["rec_booster"].SidecarUnreadableKept);
            Assert.Equal(new[] { "rec_booster", "rec_fairing", "rec_rocket" }, SavedIds(Save()));
        }

        // The root recording's file unreadable: the whole flight is still dropped (owner
        // decision pending, todo LOAD-UNREADABLE-FILE-DROPS-RECORDING).
        [Fact]
        public void RootFileUnreadableAtLoad_FlightDroppedAsBefore()
        {
            ConfigNode saved = SaveFlight(PendingTreeState.Limbo);
            FreshStore();
            File.WriteAllBytes(TrajectoryPath("rec_rocket"), new byte[] { 1, 2, 3 });

            Assert.False(ParsekScenario.TryRestoreActiveTreeNode(saved));
            Assert.Contains(logLines, l => l.Contains("dropped entire tree 'Mun Flight'"));
        }

        // Pure: who is kept and who keeps the old drop.
        [Fact]
        public void ShouldKeepUnreadableRecordingOnRestore_Table()
        {
            RecordingTree tree = UnwritableFlightMemberTests.Flight();
            tree.ActiveRecordingId = "rec_booster";
            Recording Failed(string id, string reason)
            {
                Recording r = tree.Recordings[id];
                r.SidecarLoadFailed = true;
                r.SidecarLoadFailureReason = reason;
                return r;
            }

            Assert.True(ParsekScenario.ShouldKeepUnreadableRecordingOnRestore(tree, Failed("rec_fairing", "trajectory-invalid")));
            Assert.True(ParsekScenario.ShouldKeepUnreadableRecordingOnRestore(tree, Failed("rec_fairing", "exception:IOException")));
            Assert.True(ParsekScenario.ShouldKeepUnreadableRecordingOnRestore(tree, Failed("rec_fairing", "stale-sidecar-epoch")));
            Assert.True(ParsekScenario.ShouldKeepUnreadableRecordingOnRestore(tree, Failed("rec_fairing", "snapshot-ghost-invalid")));
            Assert.False(ParsekScenario.ShouldKeepUnreadableRecordingOnRestore(tree, Failed("rec_fairing", "generation-mismatch")));
            Assert.False(ParsekScenario.ShouldKeepUnreadableRecordingOnRestore(tree, Failed("rec_fairing", "snapshot-vessel-unsupported")));
            Assert.False(ParsekScenario.ShouldKeepUnreadableRecordingOnRestore(tree, Failed("rec_rocket", "trajectory-invalid")));
            Assert.False(ParsekScenario.ShouldKeepUnreadableRecordingOnRestore(tree, Failed("rec_booster", "trajectory-invalid")));
            Recording provisional = Failed("rec_fairing", "trajectory-invalid");
            provisional.MergeState = MergeState.NotCommitted;
            Assert.False(ParsekScenario.ShouldKeepUnreadableRecordingOnRestore(tree, provisional));
            Recording healthy = tree.Recordings["rec_rocket"];
            healthy.SidecarLoadFailed = false;
            Assert.False(ParsekScenario.ShouldKeepUnreadableRecordingOnRestore(tree, healthy));
        }

        // A schema mismatch, a NotCommitted provisional and the active recording keep the drop;
        // an unreadable debris file is kept beside them. Without the restore flag (the committed
        // load and the existing direct callers) nothing is kept.
        [Fact]
        public void DropFailedSidecarHydration_KeepsOnlyUnreadableMembers()
        {
            RecordingTree Build()
            {
                RecordingTree t = UnwritableFlightMemberTests.Flight();
                t.ActiveRecordingId = "rec_rocket";
                t.AddOrReplaceRecording(UnwritableFlightMemberTests.Rec("rec_schema", "Schema", 41u));
                t.AddOrReplaceRecording(UnwritableFlightMemberTests.Rec("rec_provisional", "Provisional", 42u));
                t.Recordings["rec_provisional"].MergeState = MergeState.NotCommitted;
                void Fail(string id, string reason)
                {
                    t.Recordings[id].SidecarLoadFailed = true;
                    t.Recordings[id].SidecarLoadFailureReason = reason;
                    t.Recordings[id].Points.Clear();
                }
                Fail("rec_fairing", "trajectory-invalid");
                Fail("rec_schema", "generation-mismatch");
                Fail("rec_provisional", "trajectory-invalid");
                return t;
            }

            RecordingTree restore = Build();
            Assert.Equal(2, ParsekScenario.DropFailedSidecarHydrationRecordings(restore, "test", keepUnreadableMembers: true));
            Assert.Equal(new[] { "rec_booster", "rec_fairing", "rec_rocket" },
                restore.Recordings.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray());
            Assert.True(restore.Recordings["rec_fairing"].SidecarUnreadableKept);

            RecordingTree committed = Build();
            Assert.Equal(3, ParsekScenario.DropFailedSidecarHydrationRecordings(committed, "test"));
            Assert.False(committed.Recordings.ContainsKey("rec_fairing"));
        }

        private Recording KeepFairingWithGarbledFile(out ConfigNode saved, out string path)
        {
            saved = SaveFlight(PendingTreeState.Limbo);
            path = TrajectoryPath("rec_fairing");
            FreshStore();
            File.WriteAllBytes(path, new byte[] { 1, 2, 3 });
            Assert.True(ParsekScenario.TryRestoreActiveTreeNode(saved));
            Recording fairing = PendingTreeSlot.PendingTree.Recordings["rec_fairing"];
            Assert.True(fairing.SidecarUnreadableKept);
            return fairing;
        }

        // A kept recording into which nothing was recorded is never written, whatever else
        // changed in memory (a finalize's metadata or snapshot): its files are the only copy of
        // its data.
        [Fact]
        public void KeptRecording_NothingRecordedIntoIt_IsNeverWrittenOver()
        {
            Recording fairing = KeepFairingWithGarbledFile(out _, out string path);
            int epoch = fairing.SidecarEpoch;

            fairing.VesselSnapshot = new ConfigNode("VESSEL");
            fairing.ExplicitEndUT = 999.0;
            fairing.MarkFilesDirty();
            Assert.True(RecordingSidecarStore.SaveRecordingFiles(fairing, incrementEpoch: false));
            Save();

            Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(path));
            Assert.Equal(epoch, fairing.SidecarEpoch);
            Assert.True(fairing.FilesDirty);
            Assert.True(fairing.SidecarUnreadableKept);
            Assert.Contains(logLines, l => l.Contains("SaveRecordingFiles: skipping write for rec_fairing")
                && l.Contains("kept although its files could not be read"));
        }

        // Flight data recorded into a kept recording whose save-named bytes no file holds any
        // more (the head is garbled, no retained version) is written: the mark goes, the next load
        // reads the new data, and the garbled head is kept as a retained version.
        [Fact]
        public void KeptRecording_RecordedIntoWithItsBytesGone_IsWrittenWithTheNewData()
        {
            Recording fairing = KeepFairingWithGarbledFile(out _, out string path);
            RecordingTree tree = PendingTreeSlot.PendingTree;
            tree.ActiveRecordingId = "rec_fairing";
            UnwritableFlightMemberTests.AddPoints(fairing, 5);
            fairing.MarkFilesDirty();

            ConfigNode next = Save();

            Assert.False(fairing.SidecarUnreadableKept);
            Assert.False(fairing.SidecarLoadFailed);
            Assert.False(fairing.FilesDirty);
            Assert.NotEqual(new byte[] { 1, 2, 3 }, File.ReadAllBytes(path));
            Assert.Equal(fairing.PrecHash, UnwritableFlightMemberTests.SavedRecording(next, "rec_fairing").GetValue("precHash"));
            Assert.Contains(logLines, l => l.Contains("no file holds the bytes its save named in a readable form"));
            string versions = Path.Combine(Path.GetDirectoryName(path), "_versions");
            Assert.True(Directory.Exists(versions) && Directory.GetFiles(versions).Length > 0,
                "the replaced head is kept as a retained version");

            FreshStore();
            Assert.True(ParsekScenario.TryRestoreActiveTreeNode(next));
            Assert.Equal(5, PendingTreeSlot.PendingTree.Recordings["rec_fairing"].Points.Count);
        }

        // The transient case: the file reads again by the time something is recorded into the
        // kept recording. Its files' data goes under what was recorded since; nothing is lost.
        [Fact]
        public void KeptRecording_RecordedIntoAfterTheFileHealed_KeepsBothOldAndNewData()
        {
            ConfigNode saved = SaveFlight(PendingTreeState.Limbo);
            string path = TrajectoryPath("rec_fairing");
            byte[] good = File.ReadAllBytes(path);
            FreshStore();
            File.WriteAllBytes(path, new byte[] { 1, 2, 3 });
            Assert.True(ParsekScenario.TryRestoreActiveTreeNode(saved));
            Recording fairing = PendingTreeSlot.PendingTree.Recordings["rec_fairing"];
            Assert.True(fairing.SidecarUnreadableKept);
            File.WriteAllBytes(path, good);

            // Bookkeeping, not flying: one orbit segment appended at the end.
            fairing.OrbitSegments.Add(new OrbitSegment { startUT = 500.0, endUT = 600.0, bodyName = "Kerbin" });
            fairing.MarkFilesDirty();
            ConfigNode next = Save();

            Assert.False(fairing.SidecarUnreadableKept);
            Assert.Equal(4, fairing.Points.Count);
            Assert.Single(fairing.OrbitSegments);
            Assert.Contains(logLines, l => l.Contains("its files read now and their 4 item(s) go under the 1 recorded since"));
            FreshStore();
            Assert.True(ParsekScenario.TryRestoreActiveTreeNode(next));
            Recording back = PendingTreeSlot.PendingTree.Recordings["rec_fairing"];
            Assert.Equal(4, back.Points.Count);
            Assert.Single(back.OrbitSegments);
        }

        // The files' data is cut where what memory recorded since starts: a predicted ending the
        // takeover drop could not reach (memory was empty) never runs over the live points.
        [Fact]
        public void KeptRecording_FilesPredictedEnding_IsCutWhereTheNewDataStarts()
        {
            RecordingTree flight = UnwritableFlightMemberTests.Flight();
            flight.Recordings["rec_fairing"].OrbitSegments.Add(new OrbitSegment
            {
                startUT = 130.0, endUT = 1000.0, bodyName = "Kerbin", isPredicted = true,
            });
            PendingTreeSlot.StashPendingTree(flight, PendingTreeState.Limbo);
            ConfigNode saved = Save();
            string path = TrajectoryPath("rec_fairing");
            byte[] good = File.ReadAllBytes(path);

            FreshStore();
            File.WriteAllBytes(path, new byte[] { 1, 2, 3 });
            Assert.True(ParsekScenario.TryRestoreActiveTreeNode(saved));
            Recording fairing = PendingTreeSlot.PendingTree.Recordings["rec_fairing"];
            Assert.True(fairing.SidecarUnreadableKept);
            File.WriteAllBytes(path, good);

            fairing.Points.Add(new TrajectoryPoint
            {
                ut = 200.0, altitude = 5000.0, bodyName = "Kerbin", rotation = new UnityEngine.Quaternion(0, 0, 0, 1),
            });
            fairing.MarkFilesDirty();
            Save();

            Assert.Equal(5, fairing.Points.Count);
            Assert.Equal(200.0, fairing.Points[4].ut);
            Assert.All(fairing.OrbitSegments, s => Assert.True(s.endUT <= 200.0, "segment ends past the live data"));
            for (int i = 1; i < fairing.Points.Count; i++)
                Assert.True(fairing.Points[i].ut > fairing.Points[i - 1].ut);
        }

        // A load of an older save whose head was rewritten since (stale-sidecar-epoch): the kept
        // recording's save-named bytes sit in a retained version, and that is what goes under
        // the new data, not the newer head.
        [Fact]
        public void KeptRecording_StaleHead_ReadsTheNamedVersionBeforeItsFirstWrite()
        {
            RecordingTree flight = UnwritableFlightMemberTests.Flight();
            PendingTreeSlot.StashPendingTree(flight, PendingTreeState.Limbo);
            ConfigNode older = Save();
            UnwritableFlightMemberTests.AddPoints(flight.Recordings["rec_fairing"], 3);
            flight.Recordings["rec_fairing"].MarkFilesDirty();
            Save();

            FreshStore();
            Assert.True(ParsekScenario.TryRestoreActiveTreeNode(older));
            Recording fairing = PendingTreeSlot.PendingTree.Recordings["rec_fairing"];
            Assert.Equal(ParsekScenario.StaleSidecarEpochReason, fairing.SidecarLoadFailureReason);
            Assert.True(fairing.SidecarUnreadableKept);

            fairing.OrbitSegments.Add(new OrbitSegment { startUT = 500.0, endUT = 600.0, bodyName = "Kerbin" });
            fairing.MarkFilesDirty();
            Save();

            Assert.False(fairing.SidecarUnreadableKept);
            Assert.Equal(4, fairing.Points.Count);
            Assert.Single(fairing.OrbitSegments);
        }

        // Still held by another program when something was recorded into it: not written yet.
        [Fact]
        public void KeptRecording_RecordedIntoWhileStillHeld_IsNotWritten()
        {
            Recording fairing = KeepFairingWithGarbledFile(out _, out string path);
            SidecarLockRetry.WaitForTesting = ms => { };
            SidecarLockRetry.HeldByAnotherProgramForTesting = p => p == path;
            UnwritableFlightMemberTests.AddPoints(fairing, 5);
            fairing.MarkFilesDirty();

            Save();

            Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(path));
            Assert.True(fairing.SidecarUnreadableKept);
            Assert.True(fairing.FilesDirty);
            Assert.Contains(logLines, l => l.Contains("its files are still held by another program: not written"));
        }

        // The optimizer holds a kept recording whole: a merge into it or of it, a split or a
        // trim would lose data nothing writes.
        [Fact]
        public void KeptRecording_IsHeldFromTheOptimizer()
        {
            var kept = UnwritableFlightMemberTests.Rec("rec_kept", "Kept", 51u);
            kept.SidecarUnreadableKept = true;
            var plain = UnwritableFlightMemberTests.Rec("rec_plain", "Plain", 52u);
            var held = new HashSet<string>(StringComparer.Ordinal) { "rec_route" };

            HashSet<string> result = CommittedListOptimizer.HoldUnreadableKeptRecordingsForOptimizer(
                held, new List<Recording> { kept, plain });

            Assert.Contains("rec_kept", result);
            Assert.Contains("rec_route", result);
            Assert.DoesNotContain("rec_plain", result);
            Assert.DoesNotContain("rec_kept", held);
            Assert.Same(held, CommittedListOptimizer.HoldUnreadableKeptRecordingsForOptimizer(
                held, new List<Recording> { plain }));
        }

        // Fails if: the optimizer pass stops holding kept recordings before its rounds (the
        // settings stamp, the merge, split and trim all read the held set it builds).
        [Fact]
        public void OptimizationPass_HoldsKeptRecordingsBeforeItsRounds()
        {
            string root = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string src = SourceTextCache.ReadAllText(Path.Combine(root, "Source", "Parsek", "Recording", "CommittedListOptimizer.cs"));
            int pass = src.IndexOf("internal static void RunOptimizationPass(string liveContinuationRecordingId)", StringComparison.Ordinal);
            Assert.True(pass >= 0, "RunOptimizationPass not found");
            int hold = src.IndexOf("routeSourceIds = HoldUnreadableKeptRecordingsForOptimizer(routeSourceIds, recordings);", pass, StringComparison.Ordinal);
            int stamp = src.IndexOf("RecordingOptimizer.StampSettingsHolds(", pass, StringComparison.Ordinal);
            int rounds = src.IndexOf("RunMergeSplitToFixedPoint(recordings, routeSourceIds", pass, StringComparison.Ordinal);
            Assert.True(hold > pass, "RunOptimizationPass no longer holds kept recordings");
            Assert.True(hold < stamp && hold < rounds, "kept recordings must be held before the stamp and the rounds");
        }

        // A successful later hydration clears the mark with the failure.
        [Fact]
        public void ClearSidecarLoadFailure_ClearsTheKeptMark()
        {
            var rec = new Recording { RecordingId = "r", SidecarLoadFailed = true, SidecarUnreadableKept = true };
            RecordingSidecarStore.ClearSidecarLoadFailure(rec);
            Assert.False(rec.SidecarUnreadableKept);
            Assert.True(Recording.DeepClone(new Recording { RecordingId = "c", SidecarUnreadableKept = true }).SidecarUnreadableKept);
        }
    }
}
