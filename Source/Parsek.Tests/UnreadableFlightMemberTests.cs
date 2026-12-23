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
    /// written over, and a later load reads its data again once the file is healthy. An
    /// unreadable root holds the whole flight at a cold load (<see cref="HeldFlightTests"/>);
    /// at an in-session load the root, and always the active recording, a never-committed Re-Fly provisional and a schema mismatch keep the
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
            SidecarFileCommitBatch.BeforeFileOperationForTesting = null;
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

        // The root recording's file unreadable at an in-session load, with no live copy in memory
        // to salvage from: the whole flight is dropped. A cold load holds it instead (below).
        [Fact]
        public void RootFileUnreadableAtInSessionLoad_FlightDroppedAsBefore()
        {
            ConfigNode saved = SaveFlight(PendingTreeState.Limbo);
            FreshStore();
            File.WriteAllBytes(TrajectoryPath("rec_rocket"), new byte[] { 1, 2, 3 });

            Assert.False(ParsekScenario.TryRestoreActiveTreeNode(saved));
            Assert.Contains(logLines, l => l.Contains("dropped entire tree 'Mun Flight'"));
            Assert.Equal(0, InertRecordingTrees.Count);
        }

        // The same at a cold load: held, for an active and for a pending tree
        // (ParsekScenarioOnLoadStepOrderTests.HeldFlight_* runs the whole load).
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void RootFileUnreadableAtColdLoad_FlightHeld(bool active)
        {
            ConfigNode saved = SaveFlight(active ? PendingTreeState.Limbo : PendingTreeState.Finalized);
            FreshStore();
            File.WriteAllBytes(TrajectoryPath("rec_rocket"), new byte[] { 1, 2, 3 });

            Assert.False(active
                ? ParsekScenario.TryRestoreActiveTreeNode(saved, EarlyLoadKind.Cold, loadedSceneIsFlight: false)
                : ParsekScenario.TryRestorePendingTreeNode(saved, false, EarlyLoadKind.Cold));
            Assert.False(PendingTreeSlot.HasPendingTree);
            Assert.DoesNotContain(logLines, l => l.Contains("dropped entire tree"));
            Assert.Equal(new[] { "rec_booster", "rec_fairing", "rec_rocket" }, SavedIds(Save()));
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

        private Recording PendingFairing => PendingTreeSlot.PendingTree.Recordings["rec_fairing"];

        private void AssertFairingPointsAfterAColdLoadOf(ConfigNode save, int points)
        {
            FreshStore();
            Assert.True(ParsekScenario.TryRestoreActiveTreeNode(save));
            Assert.Equal(points, PendingFairing.Points.Count);
            Assert.False(PendingFairing.SidecarLoadFailed);
        }

        // Takes the restored flight out of the pending slot and puts it in the committed store.
        private static void CommitRestoredFlight()
        {
            RecordingTree tree = PendingTreeSlot.PendingTree;
            PendingTreeSlot.PopPendingTree();
            Assert.True(TreeCommitService.CommitTree(tree));
        }

        // F5 then F9 in the same session while the file is still unreadable: the salvage from the
        // live flight keeps the mark, so the next save does not write the empty copy over the file.
        [Fact]
        public void KeptRecording_F9WhileStillUnreadable_StaysKept()
        {
            SaveFlight(PendingTreeState.Limbo);
            ConfigNode saved = Save();
            string path = TrajectoryPath("rec_fairing");
            byte[] good = File.ReadAllBytes(path);
            FreshStore();
            File.WriteAllBytes(path, new byte[] { 1, 2, 3 });
            Assert.True(ParsekScenario.TryRestoreActiveTreeNode(saved));
            ConfigNode f5 = Save();

            Assert.True(ParsekScenario.TryRestoreActiveTreeNode(f5));
            Assert.True(PendingFairing.SidecarUnreadableKept);

            File.WriteAllBytes(path, good);
            ConfigNode next = Save();
            Assert.Equal(good, File.ReadAllBytes(path));
            AssertFairingPointsAfterAColdLoadOf(next, 4);
        }

        // The same F9 after the kept vessel was flown: the flying only memory has survives it,
        // also when that vessel is the active one, and joins the old data once the file reads.
        [Fact]
        public void KeptRecording_FlownThenF9WhileStillHeld_KeepsTheNewFlying()
        {
            ConfigNode saved = SaveFlight(PendingTreeState.Limbo);
            string path = TrajectoryPath("rec_fairing");
            byte[] good = File.ReadAllBytes(path);
            FreshStore();
            SidecarLockRetry.WaitForTesting = ms => { };
            SidecarLockRetry.HeldByAnotherProgramForTesting = p => p == path && File.ReadAllBytes(path).Length == 3;
            File.WriteAllBytes(path, new byte[] { 1, 2, 3 });
            Assert.True(ParsekScenario.TryRestoreActiveTreeNode(saved));
            PendingTreeSlot.PendingTree.ActiveRecordingId = "rec_fairing";
            PendingFairing.Points.Add(new TrajectoryPoint
            {
                ut = 200.0, bodyName = "Kerbin", rotation = new UnityEngine.Quaternion(0, 0, 0, 1),
            });
            PendingFairing.MarkFilesDirty();
            ConfigNode f5 = Save();

            Assert.True(ParsekScenario.TryRestoreActiveTreeNode(f5));
            Assert.True(PendingFairing.SidecarUnreadableKept);
            Assert.Single(PendingFairing.Points);

            File.WriteAllBytes(path, good);
            AssertFairingPointsAfterAColdLoadOf(Save(), 5);
        }

        // Held at the commit, readable by the next in-session load of the flight (a Re-Fly, a
        // quickload): the committed copy without data never replaces the data the load read.
        [Fact]
        public void KeptRecording_CommittedWhileHeld_LaterInSessionLoadKeepsTheData()
        {
            ConfigNode saved = SaveFlight(PendingTreeState.Limbo);
            string path = TrajectoryPath("rec_fairing");
            byte[] good = File.ReadAllBytes(path);
            FreshStore();
            SidecarLockRetry.WaitForTesting = ms => { };
            SidecarLockRetry.HeldByAnotherProgramForTesting = p => p == path && File.ReadAllBytes(path).Length == 3;
            File.WriteAllBytes(path, new byte[] { 1, 2, 3 });
            Assert.True(ParsekScenario.TryRestoreActiveTreeNode(saved));
            CommitRestoredFlight();
            Assert.True(RecordingStore.CommittedTrees[0].Recordings["rec_fairing"].SidecarUnreadableKept);
            Assert.Contains(logLines, l => l.Contains("CommitTree: read the files of 1 recording(s)")
                && l.Contains("rec_fairing:still-unreadable"));

            File.WriteAllBytes(path, good);
            Assert.True(ParsekScenario.TryRestoreActiveTreeNode(saved));
            Assert.Equal(4, PendingFairing.Points.Count);
            AssertFairingPointsAfterAColdLoadOf(Save(), 4);
        }

        // The committed copy still cannot be read while the loaded save's own (older) bytes can.
        [Fact]
        public void CommittedCopyStillUnreadable_LoadedDataIsKept()
        {
            ConfigNode saved = SaveFlight(PendingTreeState.Limbo);
            FreshStore();
            RecordingTree committed = UnwritableFlightMemberTests.Flight();
            Recording waiting = committed.Recordings["rec_fairing"];
            waiting.Points.Clear();
            waiting.SidecarLoadFailed = true;
            waiting.SidecarLoadFailureReason = "trajectory-invalid";
            waiting.SidecarUnreadableKept = true;
            waiting.SidecarEpoch = 77; // names bytes no file holds: its read fails
            waiting.ChildBranchPointId = "bp_new";
            RecordingStore.CommittedTrees.Add(committed);

            Assert.True(ParsekScenario.TryRestoreActiveTreeNode(saved));

            Assert.Equal(4, PendingFairing.Points.Count);
            Assert.False(PendingFairing.SidecarLoadFailed);
            Assert.Equal("bp_new", PendingFairing.ChildBranchPointId);
        }

        // A debris file torn for good: the merge drops that debris, as the load did before kept
        // recordings, so the next start does not set the whole mission aside.
        [Fact]
        public void TornFile_ResumedAndMerged_MissionSurvivesTheNextStart()
        {
            KeepFairingWithGarbledFile(out _, out _);
            CommitRestoredFlight();
            Assert.Contains(logLines, l => l.Contains("rec_fairing:dropped:magic-mismatch"));
            ConfigNode next = Save();

            FreshStore();
            ParsekScenario.LoadRecordingTrees(next, RecordingStore.CommittedRecordings);

            RecordingTree back = Assert.Single(RecordingStore.CommittedTrees);
            Assert.Equal(new[] { "rec_booster", "rec_rocket" },
                back.Recordings.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray());
        }

        // The file reads again by the merge: the debris is whole in the mission.
        [Fact]
        public void FileReadableAgainAtTheMerge_IsReadBack()
        {
            ConfigNode saved = SaveFlight(PendingTreeState.Limbo);
            string path = TrajectoryPath("rec_fairing");
            byte[] good = File.ReadAllBytes(path);
            FreshStore();
            File.WriteAllBytes(path, new byte[] { 1, 2, 3 });
            Assert.True(ParsekScenario.TryRestoreActiveTreeNode(saved));
            File.WriteAllBytes(path, good);

            CommitRestoredFlight();

            Recording fairing = RecordingStore.CommittedTrees[0].Recordings["rec_fairing"];
            Assert.False(fairing.SidecarUnreadableKept);
            Assert.Equal(4, fairing.Points.Count);
        }

        private static ConfigNode Snapshot(string name)
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("name", name);
            snapshot.AddValue("pid", Guid.NewGuid().ToString("N"));
            snapshot.AddNode("PART").AddValue("name", "p");
            return snapshot;
        }

        private static string SaveFlightWithTornVesselSnapshot(ConfigNode ghost, out RecordingTree flight, out ConfigNode saved)
        {
            flight = UnwritableFlightMemberTests.Flight();
            Recording fairing = flight.Recordings["rec_fairing"];
            fairing.VesselSnapshot = Snapshot("end");
            fairing.GhostVisualSnapshot = ghost ?? fairing.VesselSnapshot.CreateCopy();
            PendingTreeSlot.StashPendingTree(flight, PendingTreeState.Limbo);
            saved = Save();
            string path = RecordingPaths.ResolveSaveScopedPath(RecordingPaths.BuildVesselSnapshotRelativePath("rec_fairing"));
            byte[] bytes = File.ReadAllBytes(path);
            File.WriteAllBytes(path, bytes.Take(bytes.Length - 12).ToArray());
            return path;
        }

        // A torn snapshot while memory still holds the committed copy: the snapshot comes from it.
        [Fact]
        public void TornSnapshot_CommittedCopyInMemory_HealsFromIt()
        {
            SaveFlightWithTornVesselSnapshot(null, out RecordingTree flight, out ConfigNode saved);
            PendingTreeSlot.PopPendingTree();
            RecordingStore.CommittedTrees.Add(flight);

            Assert.True(ParsekScenario.TryRestoreActiveTreeNode(saved));

            Assert.Equal(4, PendingFairing.Points.Count);
            Assert.NotNull(PendingFairing.VesselSnapshot);
            Assert.False(PendingFairing.SidecarUnreadableKept);
        }

        // A torn vessel snapshot beside a good ghost snapshot: the merge keeps the recording, and
        // the save stops naming the torn file, so the next start loads the mission.
        [Fact]
        public void TornVesselSnapshot_Merged_KeepsTheRecordingAndTheMission()
        {
            SaveFlightWithTornVesselSnapshot(Snapshot("start"), out _, out ConfigNode saved);
            FreshStore();
            Assert.True(ParsekScenario.TryRestoreActiveTreeNode(saved));
            Assert.True(PendingFairing.SidecarUnreadableKept);
            CommitRestoredFlight();
            Assert.Contains(logLines, l => l.Contains("rec_fairing:read-without-a-snapshot"));
            ConfigNode next = Save();

            FreshStore();
            ParsekScenario.LoadRecordingTrees(next, RecordingStore.CommittedRecordings);

            Recording back = Assert.Single(RecordingStore.CommittedTrees).Recordings["rec_fairing"];
            Assert.Equal(4, back.Points.Count);
            Assert.NotNull(back.GhostVisualSnapshot);
        }

        // Flown since the keep, trajectory torn for good AND its snapshot torn: the merge keeps
        // the new flying and names no torn file.
        [Fact]
        public void TornTrajectoryAndSnapshot_FlownAndMerged_KeepsTheNewFlying()
        {
            SaveFlightWithTornVesselSnapshot(null, out _, out ConfigNode saved);
            FreshStore();
            File.WriteAllBytes(TrajectoryPath("rec_fairing"), new byte[] { 1, 2, 3 });
            Assert.True(ParsekScenario.TryRestoreActiveTreeNode(saved));
            UnwritableFlightMemberTests.AddPoints(PendingFairing, 5);
            CommitRestoredFlight();
            Assert.Contains(logLines, l => l.Contains("rec_fairing:kept-new-data-only"));
            ConfigNode next = Save();

            FreshStore();
            ParsekScenario.LoadRecordingTrees(next, RecordingStore.CommittedRecordings);

            Assert.Equal(5, Assert.Single(RecordingStore.CommittedTrees).Recordings["rec_fairing"].Points.Count);
        }

        // A save in the one frame of a deferred split joins the files with the parked data and
        // writes both; the lists the split needs come back, and so does the wait for the files.
        [Fact]
        public void KeptRecording_SaveDuringADeferredSplit_LosesNothing()
        {
            ConfigNode saved = SaveFlight(PendingTreeState.Limbo);
            string path = TrajectoryPath("rec_fairing");
            byte[] good = File.ReadAllBytes(path);
            FreshStore();
            File.WriteAllBytes(path, new byte[] { 1, 2, 3 });
            Assert.True(ParsekScenario.TryRestoreActiveTreeNode(saved));
            File.WriteAllBytes(path, good);
            Recording fairing = PendingFairing;
            var parked = new List<TrajectoryPoint>
            {
                new TrajectoryPoint { ut = 500.0, bodyName = "Kerbin", rotation = new UnityEngine.Quaternion(0, 0, 0, 1) },
            };

            ParkedSplitSaveOverlay overlay = ParkedSplitSaveOverlay.Apply(fairing, parked, null, null, null, null, null, null);
            Save();
            Assert.Equal(5, fairing.Points.Count);
            overlay.Restore();
            Assert.Empty(fairing.Points);
            Assert.True(fairing.SidecarUnreadableKept);

            fairing.Points.AddRange(parked); // the split's stop capture
            fairing.MarkFilesDirty();
            AssertFairingPointsAfterAColdLoadOf(Save(), 5);
        }

        // A committed flight resumed in place, its save torn by a crash: the committed copy reads
        // its bytes from the retained version, the resumed one waits for its torn file and is flown
        // on. The merge replaces the committed row, so the committed trajectory goes under the new
        // flying, whether or not a save comes before the merge, and also when the file is held at
        // the merge and only the next save finds it torn ("torn") or whole after all ("whole": then
        // the resumed flight's own points come back too).
        [Theory]
        [InlineData(1, false, false, null)]
        [InlineData(4, false, false, null)]
        [InlineData(1, true, false, null)]
        [InlineData(4, true, false, null)]
        [InlineData(1, false, true, null)]
        [InlineData(4, true, true, null)]
        [InlineData(1, false, false, "torn")]
        [InlineData(4, true, false, "torn")]
        [InlineData(1, false, false, "whole")]
        [InlineData(4, true, false, "whole")]
        public void ResumedCommittedFlight_TornFileFlownOnAndMerged_KeepsTheCommittedData(
            int splitRules, bool snapshots, bool saveBeforeMerge, string heldAtTheMergeThen)
        {
            RecordingTree first = UnwritableFlightMemberTests.Flight();
            if (snapshots)
            {
                first.Recordings["rec_fairing"].VesselSnapshot = Snapshot("Fairing Debris");
                first.Recordings["rec_fairing"].GhostVisualSnapshot = Snapshot("Fairing Debris");
            }
            Assert.True(TreeCommitService.CommitTree(first));
            foreach (Recording r in first.Recordings.Values)
                r.SplitRuleVersion = splitRules;
            ConfigNode save = Save();
            RecordingTree attempt = RecordingTree.DeepClone(first);
            CommittedTreeRestoreAttempt.ArmCommittedTreeRestoreAttempt(first, "test");
            UnwritableFlightMemberTests.AddPoints(attempt.Recordings["rec_fairing"], 3);
            attempt.Recordings["rec_fairing"].MarkFilesDirty();
            UnwritableFlightMemberTests.WriteActiveTreeNode(save, attempt);
            FreshStore();
            string path = TrajectoryPath("rec_fairing");
            byte[] whole = File.ReadAllBytes(path);
            File.WriteAllBytes(path, new byte[] { 1, 2, 3 });

            SidecarVersionResolution.BeginColdLoad(save);
            ParsekScenario.LoadRecordingTrees(save, RecordingStore.CommittedRecordings);
            RecordingTree committed = Assert.Single(RecordingStore.CommittedTrees);
            Assert.Equal(4, committed.Recordings["rec_fairing"].Points.Count);
            CommittedTreeRestoreAttempt.ArmCommittedTreeRestoreAttempt(committed, "test");
            Assert.True(ParsekScenario.TryRestoreActiveTreeNode(save));
            SidecarVersionResolution.End("test");
            RecordingTree live = PendingTreeSlot.PendingTree;
            Assert.True(live.Recordings["rec_fairing"].SidecarUnreadableKept);
            PendingTreeSlot.PopPendingTree();
            foreach (string id in new[] { "rec_fairing", "rec_rocket" })
            {
                for (int i = 0; i < 3; i++)
                    live.Recordings[id].Points.Add(new TrajectoryPoint
                    {
                        ut = 300.0 + 10 * i, bodyName = "Kerbin", rotation = new UnityEngine.Quaternion(0, 0, 0, 1),
                    });
                live.Recordings[id].MarkFilesDirty();
            }
            if (saveBeforeMerge)
                UnwritableFlightMemberTests.WriteActiveTreeNode(new ConfigNode("PARSEK"), live);

            if (heldAtTheMergeThen == "whole")
                File.WriteAllBytes(path, whole);
            if (heldAtTheMergeThen != null)
                SidecarLockRetry.HeldByAnotherProgramForTesting = p => p == path;
            Assert.True(TreeCommitService.CommitTree(live));
            SidecarLockRetry.HeldByAnotherProgramForTesting = null;
            ConfigNode merged = Save();
            FreshStore();
            SidecarVersionResolution.BeginColdLoad(merged);
            ParsekScenario.LoadRecordingTrees(merged, RecordingStore.CommittedRecordings);
            SidecarVersionResolution.End("test");

            double[] uts = Assert.Single(RecordingStore.CommittedTrees).Recordings.Values
                .Where(r => r.VesselPersistentId == 13u).SelectMany(r => r.Points).Select(p => p.ut)
                .Distinct().OrderBy(ut => ut).ToArray();
            double[] expected = heldAtTheMergeThen == "whole"
                ? attempt.Recordings["rec_fairing"].Points.Select(p => p.ut).Concat(new[] { 300.0, 310.0, 320.0 }).ToArray()
                : new[] { 100.0, 110.0, 120.0, 130.0, 300.0, 310.0, 320.0 };
            Assert.Equal(expected, uts);
        }

        private RecordingTree ResumeWithATornFile(int splitRules, out string path)
        {
            RecordingTree first = UnwritableFlightMemberTests.Flight();
            Assert.True(TreeCommitService.CommitTree(first));
            foreach (Recording r in first.Recordings.Values)
                r.SplitRuleVersion = splitRules;
            ConfigNode save = Save();
            RecordingTree attempt = RecordingTree.DeepClone(first);
            CommittedTreeRestoreAttempt.ArmCommittedTreeRestoreAttempt(first, "test");
            UnwritableFlightMemberTests.AddPoints(attempt.Recordings["rec_fairing"], 3);
            attempt.Recordings["rec_fairing"].MarkFilesDirty();
            UnwritableFlightMemberTests.WriteActiveTreeNode(save, attempt);
            WritePersistentSfs(save);
            FreshStore();
            path = TrajectoryPath("rec_fairing");
            File.WriteAllBytes(path, new byte[] { 1, 2, 3 });
            SidecarVersionResolution.BeginColdLoad(save);
            ParsekScenario.LoadRecordingTrees(save, RecordingStore.CommittedRecordings);
            RecordingTree committed = Assert.Single(RecordingStore.CommittedTrees);
            CommittedTreeRestoreAttempt.ArmCommittedTreeRestoreAttempt(committed, "test");
            Assert.True(ParsekScenario.TryRestoreActiveTreeNode(save));
            SidecarVersionResolution.End("test");
            RecordingTree live = PendingTreeSlot.PendingTree;
            Assert.True(live.Recordings["rec_fairing"].SidecarUnreadableKept);
            PendingTreeSlot.PopPendingTree();
            FlyOn(live, 300.0);
            return live;
        }

        private static void FlyOn(RecordingTree live, double from)
        {
            foreach (string id in new[] { "rec_fairing", "rec_rocket" })
            {
                for (int i = 0; i < 3; i++)
                    live.Recordings[id].Points.Add(new TrajectoryPoint
                    {
                        ut = from + 10 * i, bodyName = "Kerbin", rotation = new UnityEngine.Quaternion(0, 0, 0, 1),
                    });
                live.Recordings[id].MarkFilesDirty();
            }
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
            string p = Path.Combine(saveRoot, "persistent.sfs");
            root.Save(p);
            ParsekScenario.PersistentSavePathOverrideForTesting = p;
        }

        private double[] FairingUtsAfterAColdLoadOf(ConfigNode node)
        {
            FreshStore();
            SidecarVersionResolution.BeginColdLoad(node);
            ParsekScenario.LoadRecordingTrees(node, RecordingStore.CommittedRecordings);
            SidecarVersionResolution.End("test");
            return RecordingStore.CommittedTrees.SelectMany(t => t.Recordings.Values)
                .Where(r => r.VesselPersistentId == 13u).SelectMany(r => r.Points).Select(q => q.ut)
                .OrderBy(ut => ut).ToArray();
        }

        // The torn file was given up and the committed data put under the new flying, then another
        // program holds the file when that is written: the save names the committed bytes, never the
        // lost ones, which would set the whole mission aside on every later start.
        [Theory]
        [InlineData(1, false)]
        [InlineData(1, true)]
        [InlineData(4, true)]
        public void TornFileSettled_ThenHeldAtTheWrite_TheCommittedDataStillLoads(int rules, bool heldAtMerge)
        {
            RecordingTree live = ResumeWithATornFile(rules, out string path);
            SidecarLockRetry.WaitForTesting = ms => { };
            bool held = heldAtMerge;
            SidecarLockRetry.HeldByAnotherProgramForTesting = p => held && p == path;
            void HoldFromTheNextWrite()
            {
                held = false;
                SidecarFileCommitBatch.BeforeFileOperationForTesting = (op, src, dst, bak) =>
                {
                    if (src != path && dst != path) return;
                    held = true;
                    throw new IOException("Sharing violation", unchecked((int)0x80070020));
                };
            }
            if (!heldAtMerge) HoldFromTheNextWrite();
            Assert.True(TreeCommitService.CommitTree(live));
            if (heldAtMerge) HoldFromTheNextWrite();
            ConfigNode merged = Save();
            Assert.True(held);
            SidecarFileCommitBatch.BeforeFileOperationForTesting = null;
            SidecarLockRetry.HeldByAnotherProgramForTesting = null;
            double[] uts = FairingUtsAfterAColdLoadOf(merged);
            Assert.Equal(new[] { 100.0, 110.0, 120.0, 130.0 }, uts.Where(u => u < 200).ToArray());
        }

        // Split rules 4 cut the later flight off the live copy at the committed end; a copy that
        // still waits for its file holds no committed part, so the cut took the new flight's start.
        [Theory]
        [InlineData(1)]
        [InlineData(4)]
        public void TornFile_HeldAtTheMerge_TwoSectionsFlown_BothStay(int rules)
        {
            RecordingTree live = ResumeWithATornFile(rules, out string path);
            Recording f = live.Recordings["rec_fairing"];
            f.Points.Clear();
            var q = new UnityEngine.Quaternion(0, 0, 0, 1);
            for (int s = 0; s < 2; s++)
            {
                var fr = new List<TrajectoryPoint>();
                for (int i = 0; i < 2; i++)
                    fr.Add(new TrajectoryPoint { ut = 300.0 + 20 * s + 10 * i, bodyName = "Kerbin", rotation = q });
                f.Points.AddRange(fr);
                f.TrackSections.Add(new TrackSection { startUT = fr[0].ut, endUT = fr[1].ut, frames = fr,
                    environment = s == 0 ? SegmentEnvironment.Atmospheric : SegmentEnvironment.ExoBallistic,
                    referenceFrame = ReferenceFrame.Absolute, checkpoints = new List<OrbitSegment>() });
            }
            SidecarLockRetry.WaitForTesting = ms => { };
            SidecarLockRetry.HeldByAnotherProgramForTesting = p => p == path;
            Assert.True(TreeCommitService.CommitTree(live));
            SidecarLockRetry.HeldByAnotherProgramForTesting = null;
            double[] uts = FairingUtsAfterAColdLoadOf(Save());
            Assert.Equal(new[] { 100.0, 110.0, 120.0, 130.0, 300, 310, 320, 330 }, uts.Distinct().ToArray());
        }

        // Held at one or two merges in a row, and found torn by the save after them.
        [Theory]
        [InlineData(1, 1)]
        [InlineData(4, 1)]
        [InlineData(1, 2)]
        [InlineData(4, 2)]
        public void HeldAtEveryMerge_ThenFoundTorn_NothingIsLost(int rules, int merges)
        {
            RecordingTree live = ResumeWithATornFile(rules, out string path);
            SidecarLockRetry.WaitForTesting = ms => { };
            SidecarLockRetry.HeldByAnotherProgramForTesting = p => p == path;
            Assert.True(TreeCommitService.CommitTree(live));
            if (merges == 2)
            {
                Save();
                RecordingTree committed = Assert.Single(RecordingStore.CommittedTrees);
                RecordingTree again = RecordingTree.DeepClone(committed);
                CommittedTreeRestoreAttempt.ArmCommittedTreeRestoreAttempt(committed, "test");
                FlyOn(again, 400.0);
                Assert.True(TreeCommitService.CommitTree(again));
            }
            SidecarLockRetry.HeldByAnotherProgramForTesting = null;
            ConfigNode merged = Save();
            double[] uts = FairingUtsAfterAColdLoadOf(merged);
            Assert.Equal(new[] { 100.0, 110.0, 120.0, 130.0, 300.0, 310.0, 320.0 }
                .Concat(merges == 2 ? new[] { 400.0, 410.0, 420.0 } : new double[0]).ToArray(), uts.Distinct().ToArray());
        }

        // A file that exists but cannot be opened for another reason than a hold (access denied, a
        // cloud file not downloaded) proves nothing about its bytes: it is never settled as gone.
        [Fact]
        public void ExistsButCannotBeOpened_FollowsTheOpenItself()
        {
            string path = Path.Combine(saveRoot, "probe.bin");
            Assert.False(SidecarLockRetry.ExistsButCannotBeOpened(path));
            File.WriteAllBytes(path, new byte[] { 1 });
            Assert.False(SidecarLockRetry.ExistsButCannotBeOpened(path));
            SidecarLockRetry.HeldByAnotherProgramForTesting = p => p == path;
            Assert.True(SidecarLockRetry.ExistsButCannotBeOpened(path));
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
