using System;
using System.Collections.Generic;
using System.IO;
using Parsek.Tests.Generators;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The save gate's verified stamp (todo SAVE-CLEAN-RECORDINGS-RECHECKED): a recording whose
    /// sidecars passed the deep check is not read again while its id, epoch, expected snapshots,
    /// paths and every file's length and write time are unchanged. Each cell that changes one
    /// of those proves the next check reads the files again, and a corrupted file is still
    /// caught through the stamped path.
    /// </summary>
    [Collection("Sequential")]
    public class SidecarVerifiedStampTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly string saveRoot;
        private readonly string tempDir;

        public SidecarVerifiedStampTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RecordingStore.ResetForTesting();
            GameStateStore.ResetForTesting();
            RecordingStore.SuppressLogging = true;
            RecordingSidecarStore.WriteReadableSidecarMirrorsOverrideForTesting = false;

            saveRoot = Path.Combine(Path.GetTempPath(), "parsek-verified-stamp-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(saveRoot);
            RecordingPaths.SaveRootOverrideForTesting = saveRoot;
            tempDir = Path.Combine(saveRoot, "direct");
            Directory.CreateDirectory(tempDir);
        }

        public void Dispose()
        {
            RecordingPaths.SaveRootOverrideForTesting = null;
            RecordingSidecarStore.WriteReadableSidecarMirrorsOverrideForTesting = null;
            RecordingStore.ResetForTesting();
            GameStateStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            try { Directory.Delete(saveRoot, true); } catch { }
        }

        // ---- fixtures ----

        private static Recording BuildRecording(string id, bool withSnapshots = true)
        {
            var rec = new Recording
            {
                RecordingId = id,
                TreeId = "tree_" + id,
                VesselName = "Stamp " + id,
                RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion,
                RecordingSchemaGeneration = RecordingStore.CurrentRecordingSchemaGeneration,
                SidecarEpoch = 1,
            };
            for (int i = 0; i < 8; i++)
            {
                rec.Points.Add(new TrajectoryPoint
                {
                    ut = 100.0 + i * 10.0, altitude = 1000.0 + i, bodyName = "Kerbin",
                    rotation = Quaternion.identity, velocity = Vector3.zero,
                });
            }
            rec.ExplicitStartUT = rec.Points[0].ut;
            rec.ExplicitEndUT = rec.Points[rec.Points.Count - 1].ut;
            if (withSnapshots)
            {
                rec.VesselSnapshot = new VesselSnapshotBuilder()
                    .WithName("Stamp " + id).AddPart("mk1pod.v2").AddPart("fuelTankSmallFlat").Build();
                rec.GhostVisualSnapshot = new VesselSnapshotBuilder()
                    .WithName("Ghost " + id).AddPart("mk1pod.v2").Build();
                rec.GhostSnapshotMode = GhostSnapshotMode.Separate;
            }
            return rec;
        }

        private (string prec, string vessel, string ghost) WriteDirect(Recording rec)
        {
            string prec = Path.Combine(tempDir, rec.RecordingId + ".prec");
            string vessel = Path.Combine(tempDir, rec.RecordingId + "_vessel.craft");
            string ghost = Path.Combine(tempDir, rec.RecordingId + "_ghost.craft");
            Assert.True(RecordingSidecarStore.SaveRecordingFilesToPathsForTesting(
                rec, prec, vessel, ghost, incrementEpoch: false));
            AgeFiles(prec, vessel, ghost);
            return (prec, vessel, ghost);
        }

        // Files written a moment ago are racily fresh and never stamped; age them so a pass stamps.
        private static void AgeFiles(params string[] paths)
        {
            DateTime old = DateTime.UtcNow.AddHours(-1);
            foreach (string p in paths)
                if (File.Exists(p))
                    File.SetLastWriteTimeUtc(p, old);
        }

        private static bool Check(Recording rec, (string prec, string vessel, string ghost) paths,
            out string reason, out bool fromStamp)
        {
            return RecordingSidecarStore.AreRecordingFilesCurrentAtPathsStamped(
                rec, paths.prec, paths.vessel, paths.ghost, out reason, out fromStamp);
        }

        // ---- the stamp itself ----

        [Fact]
        public void PassedDeepCheck_SecondCheckReadsNothing()
        {
            var rec = BuildRecording("hit");
            var paths = WriteDirect(rec);

            long reads0 = SidecarVerifiedStamps.PayloadReads;
            Assert.True(Check(rec, paths, out string reason, out bool fromStamp), reason);
            Assert.False(fromStamp);
            Assert.Equal(3, SidecarVerifiedStamps.PayloadReads - reads0);

            long reads1 = SidecarVerifiedStamps.PayloadReads;
            long deep1 = SidecarVerifiedStamps.DeepChecks;
            Assert.True(Check(rec, paths, out reason, out fromStamp), reason);
            Assert.True(fromStamp);
            Assert.Equal(0, SidecarVerifiedStamps.PayloadReads - reads1);
            Assert.Equal(0, SidecarVerifiedStamps.DeepChecks - deep1);
        }

        [Fact]
        public void LengthChange_Misses_AndTheDeepCheckCatchesTheTruncation()
        {
            var rec = BuildRecording("len");
            var paths = WriteDirect(rec);
            Assert.True(Check(rec, paths, out _, out _));

            DateTime keptTime = File.GetLastWriteTimeUtc(paths.prec);
            using (var fs = new FileStream(paths.prec, FileMode.Open, FileAccess.Write))
                fs.SetLength(fs.Length - 3);
            // Restore the write time so only the length differs.
            File.SetLastWriteTimeUtc(paths.prec, keptTime);

            long deep = SidecarVerifiedStamps.DeepChecks;
            Assert.False(Check(rec, paths, out string reason, out bool fromStamp));
            Assert.False(fromStamp);
            Assert.Equal(1, SidecarVerifiedStamps.DeepChecks - deep);
            Assert.StartsWith("trajectory-payload-invalid", reason);
        }

        [Fact]
        public void WriteTimeChange_Misses_AndASameLengthBitFlipIsCaught()
        {
            var rec = BuildRecording("flip");
            var paths = WriteDirect(rec);
            Assert.True(Check(rec, paths, out _, out _));

            // Same length, new bytes: File.WriteAllBytes gives the file a new write time.
            byte[] bytes = File.ReadAllBytes(paths.vessel);
            bytes[40] ^= 0xFF;
            File.WriteAllBytes(paths.vessel, bytes);
            Assert.Equal(bytes.Length, new FileInfo(paths.vessel).Length);

            Assert.False(Check(rec, paths, out string reason, out bool fromStamp));
            Assert.False(fromStamp);
            Assert.StartsWith("snapshot-vessel-payload-invalid", reason);
        }

        [Fact]
        public void WriteTimeChangeAlone_Misses_ThenRestamps()
        {
            var rec = BuildRecording("touch");
            var paths = WriteDirect(rec);
            Assert.True(Check(rec, paths, out _, out _));

            File.SetLastWriteTimeUtc(paths.ghost, DateTime.UtcNow.AddHours(-2));
            long deep = SidecarVerifiedStamps.DeepChecks;
            Assert.True(Check(rec, paths, out _, out bool fromStamp));
            Assert.False(fromStamp);
            Assert.Equal(1, SidecarVerifiedStamps.DeepChecks - deep);

            Assert.True(Check(rec, paths, out _, out fromStamp));
            Assert.True(fromStamp);
        }

        [Fact]
        public void EpochChange_Misses_AndTheDeepCheckReportsTheMismatch()
        {
            var rec = BuildRecording("epoch");
            var paths = WriteDirect(rec);
            Assert.True(Check(rec, paths, out _, out _));

            rec.SidecarEpoch++;
            Assert.False(Check(rec, paths, out string reason, out bool fromStamp));
            Assert.False(fromStamp);
            Assert.Equal("trajectory-epoch-mismatch", reason);
        }

        [Fact]
        public void ExpectedSnapshotWhoseFileIsMissing_Misses()
        {
            var rec = BuildRecording("expect");
            var paths = WriteDirect(rec);
            File.Delete(paths.ghost);
            rec.GhostVisualSnapshot = null;
            Assert.True(Check(rec, paths, out _, out _));
            Assert.True(Check(rec, paths, out _, out bool fromStamp));
            Assert.True(fromStamp);

            // A ghost snapshot now expected: the missing file must be reported, not stamped over.
            rec.GhostVisualSnapshot = new VesselSnapshotBuilder().WithName("g").AddPart("mk1pod.v2").Build();
            Assert.False(Check(rec, paths, out string reason, out fromStamp));
            Assert.False(fromStamp);
            Assert.Equal("snapshot-ghost-missing", reason);
        }

        [Fact]
        public void SnapshotDroppedFromMemory_OrBack_IsNotReadAgain_ButAChangedFileIs()
        {
            // A load outside the Space Center drops the vessel snapshots of all past flights.
            var rec = BuildRecording("dropped");
            var paths = WriteDirect(rec);
            Assert.True(Check(rec, paths, out _, out _));
            ConfigNode vessel = rec.VesselSnapshot;
            Assert.NotNull(vessel);

            rec.VesselSnapshot = null;
            long reads = SidecarVerifiedStamps.PayloadReads;
            Assert.True(Check(rec, paths, out _, out bool fromStamp));
            Assert.True(fromStamp);
            rec.VesselSnapshot = vessel;
            Assert.True(Check(rec, paths, out _, out fromStamp));
            Assert.True(fromStamp);
            Assert.Equal(reads, SidecarVerifiedStamps.PayloadReads);

            // The file is still watched while memory holds no snapshot.
            rec.VesselSnapshot = null;
            File.WriteAllBytes(paths.vessel, new byte[] { 1, 2, 3 });
            Assert.False(Check(rec, paths, out string reason, out fromStamp));
            Assert.False(fromStamp);
            Assert.StartsWith("magic-mismatch", reason);
        }

        [Fact]
        public void ColdLoadReset_DropsEveryStamp()
        {
            var rec = BuildRecording("cold");
            var paths = WriteDirect(rec);
            Assert.True(Check(rec, paths, out _, out _));
            Assert.Equal(1, SidecarVerifiedStamps.Count);

            RecordingStore.ResetSaveScopedStateForLoad(out _);

            Assert.Equal(0, SidecarVerifiedStamps.Count);
            Assert.True(Check(rec, paths, out _, out bool fromStamp));
            Assert.False(fromStamp);
        }

        [Fact]
        public void OtherSaveFolder_SamePaths_DoesNotInheritTheStamp()
        {
            var rec = BuildRecording("folder");
            var paths = WriteDirect(rec);
            Assert.True(Check(rec, paths, out _, out _));

            // The same files copied (write times kept) into another folder.
            string other = Path.Combine(saveRoot, "other");
            Directory.CreateDirectory(other);
            var copied = (
                Path.Combine(other, Path.GetFileName(paths.prec)),
                Path.Combine(other, Path.GetFileName(paths.vessel)),
                Path.Combine(other, Path.GetFileName(paths.ghost)));
            File.Copy(paths.prec, copied.Item1);
            File.Copy(paths.vessel, copied.Item2);
            File.Copy(paths.ghost, copied.Item3);

            Assert.True(Check(rec, copied, out _, out bool fromStamp));
            Assert.False(fromStamp);
        }

        [Fact]
        public void SaveFolderChange_ClearsTheStamps()
        {
            // DetectSaveFolderChange reads HighLogic.SaveFolder, so the wiring is pinned on its source.
            string path = Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..",
                "Source", "Parsek", "Controllers", "ParsekScenario.LoadSteps.cs");
            string src = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(path));
            int start = src.IndexOf("private void DetectSaveFolderChange()", StringComparison.Ordinal);
            Assert.True(start >= 0);
            int end = src.IndexOf("\n        }", start, StringComparison.Ordinal);
            string body = src.Substring(start, end - start);
            Assert.Contains("SidecarVerifiedStamps.Clear()", body);
        }

        [Fact]
        public void RacilyFreshFiles_AreNotStamped()
        {
            var rec = BuildRecording("racy");
            string prec = Path.Combine(tempDir, "racy.prec");
            string vessel = Path.Combine(tempDir, "racy_vessel.craft");
            string ghost = Path.Combine(tempDir, "racy_ghost.craft");
            Assert.True(RecordingSidecarStore.SaveRecordingFilesToPathsForTesting(
                rec, prec, vessel, ghost, incrementEpoch: false));
            var paths = (prec, vessel, ghost);

            Assert.True(Check(rec, paths, out _, out _));
            Assert.Equal(0, SidecarVerifiedStamps.Count);
            long deep = SidecarVerifiedStamps.DeepChecks;
            Assert.True(Check(rec, paths, out _, out bool fromStamp));
            Assert.False(fromStamp);
            Assert.Equal(1, SidecarVerifiedStamps.DeepChecks - deep);
        }

        [Fact]
        public void FailedDeepCheck_ForgetsAnEarlierStamp()
        {
            var rec = BuildRecording("forget");
            var paths = WriteDirect(rec);
            Assert.True(Check(rec, paths, out _, out _));
            Assert.Equal(1, SidecarVerifiedStamps.Count);

            rec.SidecarEpoch++;
            Assert.False(Check(rec, paths, out _, out _));
            Assert.Equal(0, SidecarVerifiedStamps.Count);
        }

        [Fact]
        public void IsRacy_TruthTable()
        {
            var now = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
            var window = TimeSpan.FromSeconds(2);
            var missing = new SidecarVerifiedStamps.FileState();
            Assert.False(SidecarVerifiedStamps.IsRacy(missing, now, window));
            var old = new SidecarVerifiedStamps.FileState { Exists = true, WriteTicksUtc = now.AddSeconds(-3).Ticks };
            Assert.False(SidecarVerifiedStamps.IsRacy(old, now, window));
            var fresh = new SidecarVerifiedStamps.FileState { Exists = true, WriteTicksUtc = now.AddSeconds(-1).Ticks };
            Assert.True(SidecarVerifiedStamps.IsRacy(fresh, now, window));
            var future = new SidecarVerifiedStamps.FileState { Exists = true, WriteTicksUtc = now.AddMinutes(5).Ticks };
            Assert.True(SidecarVerifiedStamps.IsRacy(future, now, window));
        }

        // ---- through the real save path ----

        private RecordingTree AddCommittedTree(string treeId, params Recording[] recs)
        {
            var tree = new RecordingTree { Id = treeId, TreeName = treeId, RootRecordingId = recs[0].RecordingId };
            foreach (Recording rec in recs)
            {
                rec.TreeId = treeId;
                rec.SidecarEpoch = 0;
                rec.FilesDirty = true;
                tree.AddOrReplaceRecording(rec);
                RecordingStore.AddCommittedInternal(rec);
            }
            tree.RebuildBackgroundMap();
            RecordingStore.AddCommittedTreeForTesting(tree);
            return tree;
        }

        private void AgeSaveScopedFiles(IEnumerable<Recording> recs)
        {
            foreach (Recording rec in recs)
            {
                AgeFiles(
                    RecordingPaths.ResolveSaveScopedPath(RecordingPaths.BuildTrajectoryRelativePath(rec.RecordingId)),
                    RecordingPaths.ResolveSaveScopedPath(RecordingPaths.BuildVesselSnapshotRelativePath(rec.RecordingId)),
                    RecordingPaths.ResolveSaveScopedPath(RecordingPaths.BuildGhostSnapshotRelativePath(rec.RecordingId)));
            }
        }

        [Fact]
        public void CleanSecondSave_DoesZeroFullPayloadReads()
        {
            var recs = new[] { BuildRecording("s1"), BuildRecording("s2"), BuildRecording("s3", withSnapshots: false) };
            AddCommittedTree("tree_save", recs);

            // Save 1 writes the dirty recordings; their files are racily fresh until aged.
            ParsekScenario.SaveTreeRecordings(new ConfigNode("PARSEK_SCENARIO"));
            foreach (Recording rec in recs)
                Assert.False(rec.FilesDirty);
            AgeSaveScopedFiles(recs);

            // Save 2 (the first clean save, as after a load): one deep check each, stamped.
            long reads = SidecarVerifiedStamps.PayloadReads;
            ParsekScenario.SaveTreeRecordings(new ConfigNode("PARSEK_SCENARIO"));
            Assert.Equal(7, SidecarVerifiedStamps.PayloadReads - reads); // 3 .prec + 2 vessel + 2 ghost
            Assert.Equal(3, SidecarVerifiedStamps.Count);

            // Save 3: clean, every recording current by its stamp, no file contents read.
            logLines.Clear();
            reads = SidecarVerifiedStamps.PayloadReads;
            long deep = SidecarVerifiedStamps.DeepChecks;
            var epochs = new int[recs.Length];
            for (int i = 0; i < recs.Length; i++) epochs[i] = recs[i].SidecarEpoch;
            ConfigNode node = new ConfigNode("PARSEK_SCENARIO");
            ParsekScenario.SaveTreeRecordings(node);
            Assert.Equal(0, SidecarVerifiedStamps.PayloadReads - reads);
            Assert.Equal(0, SidecarVerifiedStamps.DeepChecks - deep);
            for (int i = 0; i < recs.Length; i++) Assert.Equal(epochs[i], recs[i].SidecarEpoch);
            Assert.Single(node.GetNodes("RECORDING_TREE"));
            Assert.Contains(logLines, l => l.Contains("[Scenario]")
                && l.Contains("OnSave: sidecar gate checked=3 current=3 skippedByStamp=3 deepChecked=0 payloadReads=0"));
        }

        [Fact]
        public void DirtyRecording_IsRewrittenAndRecheckedDespiteAStamp()
        {
            var rec = BuildRecording("dirty");
            AddCommittedTree("tree_dirty", rec);
            ParsekScenario.SaveTreeRecordings(new ConfigNode("PARSEK_SCENARIO"));
            AgeSaveScopedFiles(new[] { rec });
            ParsekScenario.SaveTreeRecordings(new ConfigNode("PARSEK_SCENARIO"));
            Assert.Equal(1, SidecarVerifiedStamps.Count);
            int epoch = rec.SidecarEpoch;

            rec.Points.Add(new TrajectoryPoint { ut = 500.0, altitude = 5.0, bodyName = "Kerbin", rotation = Quaternion.identity });
            rec.FilesDirty = true;
            long deep = SidecarVerifiedStamps.DeepChecks;
            ParsekScenario.SaveTreeRecordings(new ConfigNode("PARSEK_SCENARIO"));
            Assert.False(rec.FilesDirty);
            Assert.Equal(epoch + 1, rec.SidecarEpoch);
            // The pre-write check hit the stamp; the post-write check read the new files.
            Assert.Equal(1, SidecarVerifiedStamps.DeepChecks - deep);
        }

        [Fact]
        public void CorruptedAfterStamp_SaveRewritesFromMemory()
        {
            var rec = BuildRecording("heal");
            AddCommittedTree("tree_heal", rec);
            ParsekScenario.SaveTreeRecordings(new ConfigNode("PARSEK_SCENARIO"));
            AgeSaveScopedFiles(new[] { rec });
            ParsekScenario.SaveTreeRecordings(new ConfigNode("PARSEK_SCENARIO"));
            Assert.Equal(1, SidecarVerifiedStamps.Count);
            int epoch = rec.SidecarEpoch;

            string prec = RecordingPaths.ResolveSaveScopedPath(RecordingPaths.BuildTrajectoryRelativePath(rec.RecordingId));
            using (var fs = new FileStream(prec, FileMode.Open, FileAccess.Write))
                fs.SetLength(32);

            ParsekScenario.SaveTreeRecordings(new ConfigNode("PARSEK_SCENARIO"));
            Assert.Equal(epoch + 1, rec.SidecarEpoch);
            Assert.True(RecordingSidecarStore.AreRecordingFilesCurrentForSave(rec, out string reason), reason);
        }

        // ---- snapshot CRC verify ----

        [Fact]
        public void TryVerifyPayload_AcceptsIntact_RejectsBitFlip()
        {
            var rec = BuildRecording("crc");
            var paths = WriteDirect(rec);
            Assert.True(SnapshotSidecarCodec.TryVerifyPayload(paths.vessel, out SnapshotSidecarProbe probe));
            Assert.True(probe.Supported);

            byte[] bytes = File.ReadAllBytes(paths.vessel);
            bytes[bytes.Length - 2] ^= 0x5A;
            File.WriteAllBytes(paths.vessel, bytes);
            Assert.False(SnapshotSidecarCodec.TryVerifyPayload(paths.vessel, out probe));
            Assert.False(string.IsNullOrEmpty(probe.FailureReason));
            Assert.False(SnapshotSidecarCodec.TryLoad(paths.vessel, out ConfigNode node, out _));
            Assert.Null(node);
        }

        // ---- unchanged mirror files ----

        [Fact]
        public void MirrorWrite_SkipsUnchangedText_WritesOnAnyChange()
        {
            string path = Path.Combine(saveRoot, "mirror.pgsb");
            var node = new ConfigNode("PARSEK_BASELINE");
            node.AddValue("ut", "100");

            Assert.False(GameStateStore.WriteMirrorUnlessUnchanged(node, path));
            Assert.True(File.Exists(path));
            Assert.True(GameStateStore.WriteMirrorUnlessUnchanged(node, path));

            // Changed text writes.
            node.AddValue("funds", "5");
            Assert.False(GameStateStore.WriteMirrorUnlessUnchanged(node, path));
            Assert.Contains("funds", File.ReadAllText(path));
            Assert.True(GameStateStore.WriteMirrorUnlessUnchanged(node, path));

            // A file someone else touched or removed is written again.
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddHours(-3));
            Assert.False(GameStateStore.WriteMirrorUnlessUnchanged(node, path));
            File.Delete(path);
            Assert.False(GameStateStore.WriteMirrorUnlessUnchanged(node, path));
            Assert.True(File.Exists(path));

            // A Cold load forgets what this process wrote; the file itself then answers.
            GameStateStore.ResetForSaveLoad();
            DateTime before = File.GetLastWriteTimeUtc(path);
            Assert.True(GameStateStore.WriteMirrorUnlessUnchanged(node, path));
            Assert.Equal(before, File.GetLastWriteTimeUtc(path));
            GameStateStore.ResetForSaveLoad();
            node.SetValue("funds", "6");
            Assert.False(GameStateStore.WriteMirrorUnlessUnchanged(node, path));
            Assert.Contains("funds = 6", File.ReadAllText(path));
        }

        [Fact]
        public void OnlyTheLastBaselineOfOneUT_WritesTheirFile()
        {
            var node = new ConfigNode("BASELINES");
            foreach (double ut in new[] { 0.0, 0.0, 50.0 })
                node.AddNode(GameStateStore.BuildBaselineNode(new GameStateBaseline { ut = ut }));
            Assert.True(GameStateStore.LoadBaselinesFromSaveNode(node));

            Assert.True(GameStateStore.LaterBaselineSharesFile(0));
            Assert.False(GameStateStore.LaterBaselineSharesFile(1));
            Assert.False(GameStateStore.LaterBaselineSharesFile(2));
        }
    }
}
