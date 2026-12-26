using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek.Tests.Generators;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// What a save no longer does for recordings that did not change (todo
    /// SAVE-FREEZE-MANY-RECORDINGS): ask the disk for every file, print a line for every detail,
    /// write a snapshot that is already on disk, and read every file again right after a load.
    /// Each shortcut has a cell that shows the case it must not take.
    /// </summary>
    [Collection("Sequential")]
    public class SaveCostManyRecordingsTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly string saveRoot;

        public SaveCostManyRecordingsTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RecordingStore.ResetForTesting();
            RecordingStore.SuppressLogging = false;
            RecordingSidecarStore.WriteReadableSidecarMirrorsOverrideForTesting = false;
            SnapshotHeadMemo.Clear();

            saveRoot = Path.Combine(Path.GetTempPath(), "parsek-save-cost-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(saveRoot);
            RecordingPaths.SaveRootOverrideForTesting = saveRoot;
        }

        public void Dispose()
        {
            RecordingPaths.SaveRootOverrideForTesting = null;
            RecordingSidecarStore.WriteReadableSidecarMirrorsOverrideForTesting = null;
            RecordingStore.ResetForTesting();
            SnapshotHeadMemo.Clear();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            try { Directory.Delete(saveRoot, true); } catch { }
        }

        private static ConfigNode Snapshot(string name, params string[] parts)
        {
            var builder = new VesselSnapshotBuilder().WithName(name);
            foreach (string part in parts)
                builder.AddPart(part);
            return builder.Build();
        }

        private static Recording BuildRecording(string id)
        {
            var rec = new Recording
            {
                RecordingId = id,
                TreeId = "tree",
                VesselName = "Ship " + id,
                RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion,
                RecordingSchemaGeneration = RecordingStore.CurrentRecordingSchemaGeneration,
                SidecarEpoch = 1,
                FilesDirty = true,
                VesselSnapshot = Snapshot("Ship " + id, "mk1pod.v2", "fuelTankSmallFlat"),
                GhostVisualSnapshot = Snapshot("Ghost " + id, "mk1pod.v2"),
                GhostSnapshotMode = GhostSnapshotMode.Separate,
                Controllers = new List<ControllerInfo> { new ControllerInfo { type = "CrewedPod", partName = "mk1pod.v2" } },
                CrewEndStates = new Dictionary<string, KerbalEndState> { ["Jebediah Kerman"] = KerbalEndState.Aboard },
            };
            for (int i = 0; i < 6; i++)
                AddPoint(rec, 100.0 + i * 10.0);
            return rec;
        }

        private static void AddPoint(Recording rec, double ut)
        {
            rec.Points.Add(new TrajectoryPoint
            {
                ut = ut, altitude = 1000.0, bodyName = "Kerbin",
                rotation = Quaternion.identity, velocity = Vector3.zero,
            });
            rec.ExplicitStartUT = rec.Points[0].ut;
            rec.ExplicitEndUT = ut;
        }

        private static void Commit(params Recording[] recs)
        {
            var tree = new RecordingTree
            {
                Id = "tree", TreeName = "tree",
                RootRecordingId = recs[0].RecordingId, ActiveRecordingId = recs[0].RecordingId,
            };
            foreach (Recording rec in recs)
            {
                tree.AddOrReplaceRecording(rec);
                RecordingStore.AddCommittedInternal(rec);
            }
            tree.RebuildBackgroundMap();
            RecordingStore.AddCommittedTreeForTesting(tree);
        }

        private static ConfigNode Save()
        {
            var node = new ConfigNode("PARSEK_SCENARIO");
            ParsekScenario.SaveTreeRecordings(node);
            return node;
        }

        private static string Prec(string id) =>
            RecordingPaths.ResolveSaveScopedPath(RecordingPaths.BuildTrajectoryRelativePath(id));
        private static string Vessel(string id) =>
            RecordingPaths.ResolveSaveScopedPath(RecordingPaths.BuildVesselSnapshotRelativePath(id));
        private static string Ghost(string id) =>
            RecordingPaths.ResolveSaveScopedPath(RecordingPaths.BuildGhostSnapshotRelativePath(id));

        private static void Age(string id)
        {
            DateTime old = DateTime.UtcNow.AddHours(-1);
            foreach (string path in new[] { Prec(id), Vessel(id), Ghost(id) })
                if (File.Exists(path))
                    File.SetLastWriteTimeUtc(path, old);
        }

        // ---- the text writer ----

        private static ConfigNode OddNode()
        {
            var node = new ConfigNode("ODD");
            node.id = "7";
            node.comment = "a comment";
            node.AddValue("plain", "1");
            node.AddValue("commented", "2", "why");
            node.AddValue("empty", "");
            ConfigNode child = node.AddNode("CHILD");
            child.AddNode("EMPTY");
            child.AddValue("text", "Valentina \u00e9\u4e16 { } //");
            return node;
        }

        [Fact]
        public void NodeText_IsStocksTextCharacterForCharacter()
        {
            foreach (ConfigNode node in new[] { OddNode(), new ConfigNode("BARE"), new ConfigNode(),
                Snapshot("Ship", "mk1pod.v2", "fuelTankSmallFlat", "liquidEngine2") })
            {
                Assert.Equal(node.ToString(), ConfigNodeText.Write(node));

                var wrapper = new ConfigNode("SNAPSHOT_SIDECAR");
                wrapper.AddNode("RENAMED", node.CreateCopy());
                Assert.Equal(wrapper.ToString(), ConfigNodeText.WriteWrapped("SNAPSHOT_SIDECAR", "RENAMED", node));
            }
        }

        [Fact]
        public void NodeText_IsStocksText_OnACommittedSave()
        {
            string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "harness", "fixtures", "saves");
            string save = Directory.GetFiles(dir, "persistent.sfs", SearchOption.AllDirectories)
                .OrderBy(p => new FileInfo(p).Length).ThenBy(p => p, StringComparer.Ordinal)
                .First(p => FixtureCorpus.LoadNode(p).GetNode("GAME")?.GetNode("FLIGHTSTATE")?.GetNodes("VESSEL").Length > 0);
            foreach (ConfigNode vessel in FixtureCorpus.LoadNode(save).GetNode("GAME").GetNode("FLIGHTSTATE").GetNodes("VESSEL"))
                Assert.Equal(vessel.ToString(), ConfigNodeText.Write(vessel));
        }

        [Fact]
        public void FileHoldsContentsOf_IsTrueForStocksOwnFile_AndFalseForAnyOtherLine()
        {
            string path = Path.Combine(saveRoot, "mirror.pgsb");
            ConfigNode node = Snapshot("Ship", "mk1pod.v2");
            string text = ConfigNodeText.Write(node);
            Assert.False(ConfigNodeText.FileHoldsContentsOf(text, path));
            node.Save(path);
            Assert.True(ConfigNodeText.FileHoldsContentsOf(text, path));

            string[] lines = File.ReadAllLines(path);
            for (int i = 0; i < lines.Length; i++)
            {
                string[] changed = (string[])lines.Clone();
                changed[i] += "x";
                File.WriteAllLines(path, changed);
                Assert.False(ConfigNodeText.FileHoldsContentsOf(text, path));
            }
            File.WriteAllLines(path, lines.Take(lines.Length - 1));
            Assert.False(ConfigNodeText.FileHoldsContentsOf(text, path));
            File.WriteAllLines(path, lines.Concat(new[] { "extra = 1" }));
            Assert.False(ConfigNodeText.FileHoldsContentsOf(text, path));
        }

        // ---- the folder listing ----

        private static SidecarFolderListing ListByHand(params string[] ids)
        {
            var files = new Dictionary<string, SidecarVerifiedStamps.FileState>(StringComparer.OrdinalIgnoreCase);
            foreach (string id in ids)
                foreach (string path in new[] { Prec(id), Vessel(id), Ghost(id) })
                    if (File.Exists(path))
                        files[Path.GetFileName(path)] = SidecarVerifiedStamps.ReadFileState(path);
            return new SidecarFolderListing(Path.GetDirectoryName(Prec("x")), files);
        }

        [Fact]
        public void Listing_AnswersOnlyForTheKindsAndTheFolderItRead()
        {
            Commit(BuildRecording("a"));
            Save();
            SidecarFolderListing listing = ListByHand("a");
            string folder = Path.GetDirectoryName(Prec("a"));

            Assert.True(listing.TryGetState(Prec("a"), out SidecarVerifiedStamps.FileState state));
            Assert.True(state.SameAs(SidecarVerifiedStamps.ReadFileState(Prec("a"))));
            Assert.True(listing.TryGetState(Prec("absent"), out state));
            Assert.True(state.SameAs(SidecarVerifiedStamps.ReadFileState(Prec("absent"))));
            Assert.False(listing.TryGetState(Path.Combine(folder, "a.pann"), out _));
            Assert.False(listing.TryGetState(Path.Combine(folder, "_versions", "a.prec"), out _));
            Assert.False(listing.TryGetState(Path.Combine(saveRoot, "a.prec"), out _));
            Assert.False(listing.TryGetState(null, out _));
        }

        [Fact]
        public void ListingRead_AgreesWithEachFile_OnWindows_AndIsNoneElsewhere()
        {
            Commit(BuildRecording("a"), BuildRecording("b"));
            Save();
            Age("a");
            SidecarFolderListing listing = SidecarFolderListing.TryRead(Path.GetDirectoryName(Prec("a")));
            if (Environment.OSVersion.Platform != PlatformID.Win32NT)
            {
                Assert.Null(listing);
                return;
            }
            Assert.Equal(6, listing.Count);
            foreach (string id in new[] { "a", "b", "absent" })
                foreach (string path in new[] { Prec(id), Vessel(id), Ghost(id) })
                {
                    Assert.True(listing.TryGetState(path, out SidecarVerifiedStamps.FileState state));
                    Assert.True(state.SameAs(SidecarVerifiedStamps.ReadFileState(path)), path);
                }
            Assert.Null(SidecarFolderListing.TryRead(Path.Combine(saveRoot, "no such folder")));
        }

        [Fact]
        public void Listing_ConfirmsAStamp_WithoutAskingTheFile()
        {
            Recording rec = BuildRecording("a");
            Commit(rec);
            Save();
            Age("a");
            Assert.True(RecordingSidecarStore.AreRecordingFilesCurrentForSave(rec, out string reason), reason);
            SidecarFolderListing listing = ListByHand("a");
            File.Delete(Prec("a"));

            Assert.True(RecordingSidecarStore.AreRecordingFilesCurrentForSave(rec, listing, out reason), reason);
            Assert.False(RecordingSidecarStore.AreRecordingFilesCurrentForSave(rec, out reason));
            Assert.Equal("trajectory-missing", reason);
        }

        [Fact]
        public void Listing_ThatDisagrees_IsAskedAgainFileByFile_AndNeverStamped()
        {
            Recording rec = BuildRecording("a");
            Commit(rec);
            Save();
            Age("a");
            var stale = new SidecarFolderListing(Path.GetDirectoryName(Prec("a")),
                new Dictionary<string, SidecarVerifiedStamps.FileState>(StringComparer.OrdinalIgnoreCase));

            long deep = SidecarVerifiedStamps.DeepChecks;
            Assert.True(RecordingSidecarStore.AreRecordingFilesCurrentForSave(rec, stale, out string reason), reason);
            Assert.Equal(1, SidecarVerifiedStamps.DeepChecks - deep);
            // The stamp holds the files' own states: the same wrong listing now misses it, the files hit it.
            Assert.True(RecordingSidecarStore.AreRecordingFilesCurrentForSave(rec, stale, out reason), reason);
            Assert.Equal(1, SidecarVerifiedStamps.DeepChecks - deep);
        }

        // ---- the first save after a load ----

        private static Recording LoadBack(Recording saved)
        {
            SidecarVerifiedStamps.Clear();
            var loaded = new Recording
            {
                RecordingId = saved.RecordingId, TreeId = saved.TreeId, VesselName = saved.VesselName,
                RecordingFormatVersion = saved.RecordingFormatVersion,
                RecordingSchemaGeneration = saved.RecordingSchemaGeneration,
                SidecarEpoch = saved.SidecarEpoch, GhostSnapshotMode = saved.GhostSnapshotMode,
            };
            Assert.True(RecordingSidecarStore.LoadRecordingFiles(loaded), loaded.SidecarLoadFailureReason);
            return loaded;
        }

        private static long ReadsOfASaveCheck(Recording rec)
        {
            long reads = SidecarVerifiedStamps.PayloadReads;
            Assert.True(RecordingSidecarStore.AreRecordingFilesCurrentForSave(rec, out string reason), reason);
            return SidecarVerifiedStamps.PayloadReads - reads;
        }

        [Fact]
        public void FirstSaveAfterALoad_ReadsNoFileAgain()
        {
            Recording rec = BuildRecording("a");
            Commit(rec);
            Save();
            Age("a");
            Assert.Equal(0, ReadsOfASaveCheck(LoadBack(rec)));
        }

        [Fact]
        public void FileChangedAfterTheLoad_IsReadAgain()
        {
            Recording rec = BuildRecording("a");
            Commit(rec);
            Save();
            Age("a");
            Recording loaded = LoadBack(rec);
            File.WriteAllBytes(Vessel("a"), new byte[] { 1, 2, 3 });
            Assert.False(RecordingSidecarStore.AreRecordingFilesCurrentForSave(loaded, out string reason));
            Assert.StartsWith("magic-mismatch", reason);
        }

        [Fact]
        public void SnapshotFileTheLoadDidNotOpen_IsNotStamped()
        {
            Recording rec = BuildRecording("a");
            rec.GhostVisualSnapshot = rec.VesselSnapshot.CreateCopy();
            Commit(rec);
            Save();
            Assert.Equal(GhostSnapshotMode.AliasVessel, rec.GhostSnapshotMode);
            Assert.False(File.Exists(Ghost("a")));
            Age("a");
            Assert.Equal(0, ReadsOfASaveCheck(LoadBack(rec)));

            File.WriteAllBytes(Ghost("a"), new byte[] { 1, 2, 3 });
            Age("a");
            Recording loaded = LoadBack(rec);
            Assert.False(RecordingSidecarStore.AreRecordingFilesCurrentForSave(loaded, out string reason));
            Assert.StartsWith("magic-mismatch", reason);
        }

        // ---- the recording a flight keeps writing ----

        [Fact]
        public void UnchangedSnapshots_AreLeftOnDisk_WhileTheTrajectoryIsWritten()
        {
            Recording rec = BuildRecording("a");
            Commit(rec);
            Save();
            Age("a");
            // Aged from outside, so the process no longer knows the files: written once more.
            rec.FilesDirty = true;
            Save();
            string vesselHash = rec.VesselSnapshotHash, ghostHash = rec.GhostSnapshotHash, precHash = rec.PrecHash;
            DateTime vesselTime = File.GetLastWriteTimeUtc(Vessel("a"));
            Assert.Equal(SidecarContentHash.ComputeFile(Vessel("a")), vesselHash);

            AddPoint(rec, 500.0);
            rec.FilesDirty = true;
            int epoch = rec.SidecarEpoch;
            logLines.Clear();
            Save();

            Assert.False(rec.FilesDirty);
            Assert.Equal(epoch + 1, rec.SidecarEpoch);
            Assert.NotEqual(precHash, rec.PrecHash);
            Assert.Equal(SidecarContentHash.ComputeFile(Prec("a")), rec.PrecHash);
            Assert.Equal(vesselHash, rec.VesselSnapshotHash);
            Assert.Equal(ghostHash, rec.GhostSnapshotHash);
            Assert.Equal(vesselTime, File.GetLastWriteTimeUtc(Vessel("a")));
            Assert.Contains(logLines, l => l.Contains("SaveRecordingFiles: id=a")
                && l.Contains("wroteVessel=False wroteGhost=False unchangedVessel=True unchangedGhost=True"));
            Assert.Equal(500.0, LoadBack(rec).Points.Last().ut);
        }

        [Fact]
        public void ChangedSnapshot_IsWritten_AndTheUnchangedOneIsNot()
        {
            Recording rec = BuildRecording("a");
            Commit(rec);
            Save();
            string vesselHash = rec.VesselSnapshotHash;

            rec.VesselSnapshot.GetNodes("PART")[0].AddValue("changedInPlace", "1");
            rec.FilesDirty = true;
            logLines.Clear();
            Save();
            Assert.NotEqual(vesselHash, rec.VesselSnapshotHash);
            Assert.Equal(SidecarContentHash.ComputeFile(Vessel("a")), rec.VesselSnapshotHash);
            Assert.Contains(logLines, l => l.Contains("wroteVessel=True wroteGhost=False unchangedVessel=False unchangedGhost=True"));
            Assert.Equal("1", LoadBack(rec).VesselSnapshot.GetNodes("PART")[0].GetValue("changedInPlace"));
        }

        [Fact]
        public void SnapshotFileChangedOrGone_IsWrittenAgain()
        {
            Recording rec = BuildRecording("a");
            Commit(rec);
            Save();
            File.WriteAllBytes(Vessel("a"), new byte[] { 1, 2, 3 });
            File.Delete(Ghost("a"));
            rec.FilesDirty = true;
            logLines.Clear();
            Save();
            Assert.Contains(logLines, l => l.Contains("wroteVessel=True wroteGhost=True"));
            Assert.NotNull(LoadBack(rec).GhostVisualSnapshot);

            // A cold load starts with nothing remembered.
            SnapshotHeadMemo.Clear();
            rec.FilesDirty = true;
            logLines.Clear();
            Save();
            Assert.Contains(logLines, l => l.Contains("wroteVessel=True wroteGhost=True"));
        }

        [Fact]
        public void NewRecording_IsWrittenOnce_ItsFilesNotReadBeforeTheWrite()
        {
            Recording rec = BuildRecording("a");
            Commit(rec);
            logLines.Clear();
            Save();
            Assert.Contains(logLines, l => l.Contains("rewriting sidecars") && l.Contains("reason=trajectory-missing"));

            rec.FilesDirty = true;
            long deep = SidecarVerifiedStamps.DeepChecks;
            Save();
            // Only the check of what was written.
            Assert.Equal(1, SidecarVerifiedStamps.DeepChecks - deep);
        }

        // ---- the detail lines ----

        [Fact]
        public void ASave_PrintsOneDetailLine_AndASingleTreeWritePrintsThemAll()
        {
            Commit(BuildRecording("a"), BuildRecording("b"));
            logLines.Clear();
            ConfigNode node = Save();
            Assert.Equal(2, node.GetNode("RECORDING_TREE").GetNodes("RECORDING").Count(r => r.HasNode("CONTROLLER")));
            Assert.DoesNotContain(logLines, l => l.Contains("SaveRecordingResourceAndState: saved")
                || l.Contains("SerializeCrewEndStates: wrote"));
            Assert.Single(logLines, l => l.Contains("[Scenario]")
                && l.Contains("OnSave: tree details written: Controllers=2 CrewEndStates=2 "));

            logLines.Clear();
            RecordingStore.CommittedTrees[0].Save(new ConfigNode("RECORDING_TREE"));
            Assert.Equal(2, logLines.Count(l => l.Contains("SaveRecordingResourceAndState: saved")));
            Assert.Equal(2, logLines.Count(l => l.Contains("SerializeCrewEndStates: wrote")));
        }
    }
}
