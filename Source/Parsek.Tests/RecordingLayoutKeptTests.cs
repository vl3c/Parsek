using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The layout follows the recording (design-recorder-format-step.md 4.1, 4.3, 6.3, 10.2):
    /// <see cref="Recording.RecordingFormatVersion"/> names the trajectory layout a recording is
    /// written in, set at creation and never relabelled by a save, a load, a sidecar write, a
    /// split or an append. Written in build step 2 at current 1 with the step 3 shape simulated
    /// through the <see cref="SaveFormat"/> test seams; since step 3 (current 2, the two
    /// decode-branch steps registered) the cells run on the production registry, which
    /// <see cref="RequireLayoutTwoBuild"/> asserts.
    /// </summary>
    [Collection("Sequential")]
    public class RecordingLayoutKeptTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly string saveRoot;

        public RecordingLayoutKeptTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RecordingStore.ResetForTesting();
            SaveFormat.ResetForTesting();
            RecordingStore.SuppressLogging = false;
            RecordingSidecarStore.WriteReadableSidecarMirrorsOverrideForTesting = false;

            saveRoot = Path.Combine(Path.GetTempPath(), "parsek-layout-kept-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(saveRoot);
            RecordingPaths.SaveRootOverrideForTesting = saveRoot;
        }

        public void Dispose()
        {
            RecordingPaths.SaveRootOverrideForTesting = null;
            RecordingSidecarStore.WriteReadableSidecarMirrorsOverrideForTesting = null;
            SaveFormat.ResetForTesting();
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            try { Directory.Delete(saveRoot, true); } catch { }
        }

        // ---- fixtures ----

        /// <summary>The shape build step 3 ships: current layout 2 and a registered 1 -> 2 step on
        /// both rows (a null node delegate, a decode branch in the reader).</summary>
        internal static void RequireLayoutTwoBuild()
        {
            Assert.Equal(2, SaveFormat.RecordingFormat.Current);
            Assert.Equal(2, SaveFormat.TrajectoryBinary.Current);
            Assert.True(SaveFormat.HasUpgradePath(SaveFormat.RecordingFormat, 1));
            Assert.True(SaveFormat.HasUpgradePath(SaveFormat.TrajectoryBinary, 1));
        }

        internal static Recording BuildRecording(string id, int layout, double startUT = 1000.0)
        {
            var rec = new Recording
            {
                RecordingId = id,
                TreeId = "tree-" + id,
                VesselName = "Layout " + id,
                RecordingFormatVersion = layout,
                RecordingSchemaGeneration = RecordingStore.CurrentRecordingSchemaGeneration,
                SidecarEpoch = 1,
            };
            var frames = new List<TrajectoryPoint>();
            for (int i = 0; i < 6; i++)
            {
                var p = new TrajectoryPoint
                {
                    ut = startUT + i * 2.0,
                    latitude = -0.1 + i * 1e-4,
                    longitude = -74.5 + i * 2e-4,
                    altitude = 100.0 + i * 37.5,
                    bodyName = "Kerbin",
                    rotation = UnityEngine.Quaternion.identity,
                    velocity = new UnityEngine.Vector3(0f, 10f + i, 0f),
                };
                rec.Points.Add(p);
                frames.Add(p);
            }
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric,
                referenceFrame = ReferenceFrame.Absolute,
                source = TrackSectionSource.Active,
                startUT = frames[0].ut,
                endUT = frames[frames.Count - 1].ut,
                frames = frames,
                checkpoints = new List<OrbitSegment>(),
            });
            return rec;
        }

        private static string PrecPath(Recording rec)
        {
            return RecordingPaths.ResolveSaveScopedPath(RecordingPaths.BuildTrajectoryRelativePath(rec.RecordingId));
        }

        private static int HeaderFormat(string prec)
        {
            Assert.True(TrajectorySidecarBinary.TryProbe(prec, out TrajectorySidecarProbe probe));
            return probe.FormatVersion;
        }

        private static string SavedFormatValue(Recording rec)
        {
            var node = new ConfigNode("RECORDING");
            RecordingTree.SaveRecordingInto(node, rec);
            return node.GetValue("recordingFormatVersion");
        }

        // ---- save three times: bytes and number kept ----

        // catches (mutation 3 / 4 of 10.3): a save relabelling the recording, or the save-time
        // currency check comparing the header with the build's current number, which rewrites
        // (converts) a file whose layout is the recording's own.
        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        public void SavedThreeTimes_OnALayoutTwoBuild_KeepsItsNumberAndEveryPrecByte(int layout)
        {
            RequireLayoutTwoBuild();
            Recording rec = BuildRecording("kept" + layout, layout);
            Assert.True(RecordingSidecarStore.SaveRecordingFiles(rec));
            string prec = PrecPath(rec);
            byte[] first = File.ReadAllBytes(prec);
            Assert.Equal(layout, HeaderFormat(prec));
            int epoch = rec.SidecarEpoch;

            for (int save = 0; save < 3; save++)
            {
                logLines.Clear();
                long rowBefore = ParsekScenario.SidecarGateLayoutRow;
                long columnBefore = ParsekScenario.SidecarGateLayoutColumn;
                long rewritesBefore = ParsekScenario.SidecarGateRewrites;
                Assert.True(ParsekScenario.EnsureRecordingFilesCurrentForSave(rec, ParsekScenario.CommittedTreeKind));
                // The save's layout summary counts it under its own layout, never as rewritten.
                Assert.Equal(layout == 1 ? 1 : 0, ParsekScenario.SidecarGateLayoutRow - rowBefore);
                Assert.Equal(layout == 2 ? 1 : 0, ParsekScenario.SidecarGateLayoutColumn - columnBefore);
                Assert.Equal(0, ParsekScenario.SidecarGateRewrites - rewritesBefore);
                Assert.Equal(first, File.ReadAllBytes(prec));
                Assert.Equal(epoch, rec.SidecarEpoch);
                Assert.DoesNotContain(logLines, l => l.Contains("rewriting sidecars"));
                Assert.Equal(layout.ToString(), SavedFormatValue(rec));
                Assert.Equal(layout, rec.RecordingFormatVersion);
            }
        }

        // catches: the load's upgrade lane stamping the current number on a v1 recording, or the
        // stamp agreement refusing a v1 file under its own (older-layout) metadata.
        [Fact]
        public void V1Recording_LoadedOnALayoutTwoBuild_KeepsLayoutOne()
        {
            RequireLayoutTwoBuild();
            Recording rec = BuildRecording("load1", 1);
            Assert.True(RecordingSidecarStore.SaveRecordingFiles(rec));
            var node = new ConfigNode("RECORDING");
            RecordingTree.SaveRecordingInto(node, rec);
            Assert.Equal("1", node.GetValue("recordingFormatVersion"));

            var loaded = new Recording();
            RecordingTree.LoadRecordingFrom(node, loaded);
            Assert.Equal(1, loaded.RecordingFormatVersion);
            Assert.True(RecordingSidecarStore.LoadRecordingFiles(loaded));
            Assert.False(loaded.SidecarLoadFailed, loaded.SidecarLoadFailureReason);
            Assert.Equal(1, loaded.RecordingFormatVersion);
            Assert.Equal(rec.Points.Count, loaded.Points.Count);
            Assert.Equal("1", SavedFormatValue(loaded));
        }

        // catches (6.3): today's agreement accepted a current-layout metadata over an older file,
        // which the next write would silently convert.
        [Fact]
        public void V1FileUnderV2Metadata_OnALayoutTwoBuild_IsASidecarLoadFailure()
        {
            RequireLayoutTwoBuild();
            Recording rec = BuildRecording("mixed", 1);
            Assert.True(RecordingSidecarStore.SaveRecordingFiles(rec));
            var node = new ConfigNode("RECORDING");
            RecordingTree.SaveRecordingInto(node, rec);
            node.SetValue("recordingFormatVersion", "2");

            var loaded = new Recording();
            RecordingTree.LoadRecordingFrom(node, loaded);
            Assert.Equal(2, loaded.RecordingFormatVersion);
            Assert.False(RecordingSidecarStore.LoadRecordingFiles(loaded));
            Assert.True(loaded.SidecarLoadFailed);
            Assert.Equal("format-version-mismatch", loaded.SidecarLoadFailureReason);
        }

        // ---- each layout on today's build (current 2) ----

        // catches (mutation 3): the metadata save or the sidecar writer stamping the build's
        // current number on a recording of another layout (a v1 recording relabelled to 2).
        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        public void OwnLayout_OnTodaysBuild_MetadataAndSidecarKeepIt(int layout)
        {
            Assert.Equal(2, RecordingStore.CurrentRecordingFormatVersion);
            Recording rec = BuildRecording("own" + layout, layout);
            Assert.Equal(layout.ToString(), SavedFormatValue(rec));
            Assert.Equal(layout, rec.RecordingFormatVersion);

            Assert.True(RecordingSidecarStore.SaveRecordingFiles(rec));
            Assert.Equal(layout, rec.RecordingFormatVersion);
            Assert.Equal(layout, HeaderFormat(PrecPath(rec)));
        }

        // catches: the currency check accepting a file whose layout is not the recording's (a
        // lifted merge target keeps its v1 file until its next save) or rewriting it for the
        // wrong reason.
        [Fact]
        public void V1FileUnderAV2Recording_IsNotCurrent_AndIsRewrittenInLayoutTwo()
        {
            // A build that reads layout 2 (the rewritten file must pass the gate's re-check).
            RequireLayoutTwoBuild();
            Recording rec = BuildRecording("lift", 1);
            Assert.True(RecordingSidecarStore.SaveRecordingFiles(rec));
            string prec = PrecPath(rec);
            Assert.True(RecordingSidecarStore.AreRecordingFilesCurrentForSave(rec, out string reason), reason);

            rec.RecordingFormatVersion = 2;
            Assert.False(RecordingSidecarStore.AreRecordingFilesCurrentForSave(rec, out reason));
            Assert.Equal("trajectory-layout-mismatch", reason);

            logLines.Clear();
            long columnBefore = ParsekScenario.SidecarGateLayoutColumn;
            long rewritesBefore = ParsekScenario.SidecarGateRewrites;
            Assert.True(ParsekScenario.EnsureRecordingFilesCurrentForSave(rec, ParsekScenario.CommittedTreeKind));
            Assert.Equal(2, HeaderFormat(prec));
            Assert.Equal(2, rec.RecordingFormatVersion);
            Assert.Contains(logLines, l => l.Contains("rewriting sidecars") && l.Contains("reason=trajectory-layout-mismatch"));
            Assert.Equal(1, ParsekScenario.SidecarGateLayoutColumn - columnBefore);
            Assert.Equal(1, ParsekScenario.SidecarGateRewrites - rewritesBefore);
        }

        [Fact]
        public void LayoutSummary_NamesEachLayoutAndTheRewrites()
        {
            Assert.Equal("Recording layouts: v1=12 v2=3 rewritten=1",
                ParsekScenario.FormatRecordingLayoutSummary(12, 3, 1));
        }

        [Fact]
        public void ANumberThatNamesNoLayout_IsStampedCurrentAtTheWrite()
        {
            Recording rec = BuildRecording("nolayout", 0);
            Assert.Equal(RecordingStore.CurrentRecordingFormatVersion.ToString(), SavedFormatValue(rec));
            Assert.Equal(RecordingStore.CurrentRecordingFormatVersion, rec.RecordingFormatVersion);
            Assert.Contains(logLines, l => l.Contains("[RecordingStore]") && l.Contains("SaveRecordingMetadata")
                && l.Contains("format=0 names no layout"));

            Recording other = BuildRecording("nolayout2", -1);
            Assert.True(RecordingSidecarStore.SaveRecordingFiles(other));
            Assert.Equal(RecordingStore.CurrentRecordingFormatVersion, other.RecordingFormatVersion);
            Assert.Equal(RecordingStore.CurrentRecordingFormatVersion, HeaderFormat(PrecPath(other)));
        }

        [Fact]
        public void TheV1Writer_WritesHeaderOne_WhateverTheCurrentNumber()
        {
            Assert.Equal(1, TrajectorySidecarBinary.V1FormatVersion);
            RequireLayoutTwoBuild();
            Recording rec = BuildRecording("hdr1", 1);
            string path = Path.Combine(saveRoot, "hdr1.prec");
            TrajectorySidecarBinary.Write(path, rec, 1);
            Assert.Equal(1, HeaderFormat(path));
        }

        // ---- creation, split, append ----

        [Fact]
        public void ANewRecording_TakesTheCurrentLayout()
        {
            Assert.Equal(RecordingStore.CurrentRecordingFormatVersion, new Recording().RecordingFormatVersion);
            var points = new List<TrajectoryPoint>
            {
                new TrajectoryPoint { ut = 1.0, bodyName = "Kerbin" },
                new TrajectoryPoint { ut = 2.0, bodyName = "Kerbin" },
            };
            Recording created = RecordingStore.CreateRecordingFromFlightData(points, "New");
            Assert.NotNull(created);
            Assert.Equal(RecordingStore.CurrentRecordingFormatVersion, created.RecordingFormatVersion);
        }

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        public void ASplit_KeepsTheParentsLayoutOnBothHalves(int layout)
        {
            var rec = new Recording { RecordingId = "split" + layout, RecordingFormatVersion = layout };
            rec.Points.Add(new TrajectoryPoint { ut = 17000, altitude = 80000, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = 17099, altitude = 40000, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = 17100, altitude = 30000, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = 17200, altitude = 100, bodyName = "Kerbin" });
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic, startUT = 17000, endUT = 17100,
                frames = new List<TrajectoryPoint>(),
            });
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric, startUT = 17100, endUT = 17200,
                frames = new List<TrajectoryPoint>(),
            });

            Recording second = RecordingOptimizer.SplitAtSection(rec, 1);
            Assert.NotNull(second);
            Assert.Equal(layout, rec.RecordingFormatVersion);
            Assert.Equal(layout, second.RecordingFormatVersion);
        }

        // catches (mutation 7): an append path stamping the appended data's number (the transient
        // capture is stamped current) on the recording it appends into (4.3).
        [Theory]
        [InlineData(1, 2)]
        [InlineData(2, 1)]
        public void AppendCapturedData_LeavesTheTargetsLayout(int targetLayout, int captureLayout)
        {
            Recording target = BuildRecording("append-target", targetLayout);
            Recording capture = BuildRecording("append-capture", captureLayout, startUT: 1100.0);

            ParsekFlight.AppendCapturedDataToRecording(target, capture, 1110.0);

            Assert.Equal(targetLayout, target.RecordingFormatVersion);
            Assert.Equal(12, target.Points.Count);
        }

        [Theory]
        [InlineData(1, 2)]
        [InlineData(2, 1)]
        public void FlushRecorderToTreeRecording_LeavesTheTargetsLayout(int targetLayout, int captureLayout)
        {
            Recording treeRec = BuildRecording("flush-target", targetLayout);
            var tree = new RecordingTree { Id = "tree-flush", TreeName = "Flush", RootRecordingId = treeRec.RecordingId };
            tree.Recordings[treeRec.RecordingId] = treeRec;
            tree.ActiveRecordingId = treeRec.RecordingId;

            var recorder = new FlightRecorder();
            recorder.Recording.Add(new TrajectoryPoint { ut = 1100.0, bodyName = "Kerbin" });
            recorder.Recording.Add(new TrajectoryPoint { ut = 1102.0, bodyName = "Kerbin" });
            Recording capture = BuildRecording("flush-capture", captureLayout, startUT: 1100.0);
            typeof(FlightRecorder).GetProperty("CaptureAtStop", BindingFlags.Public | BindingFlags.Instance)
                .SetValue(recorder, capture);
            Assert.Same(capture, recorder.CaptureAtStop);

            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            host.FlushRecorderToTreeRecording(recorder, tree);

            Assert.Equal(targetLayout, treeRec.RecordingFormatVersion);
            Assert.Equal(8, treeRec.Points.Count);
        }

        // ---- the recorder log lines print the target's own number ----

        [Fact]
        public void RecorderLogVersion_IsTheTargetRecordingsOwnNumber()
        {
            Recording treeRec = BuildRecording("logv", 2);
            var tree = new RecordingTree { Id = "tree-logv" };
            tree.Recordings[treeRec.RecordingId] = treeRec;
            Assert.Equal(2, FlightRecorder.ResolveTargetRecordingFormatVersion(tree, treeRec.RecordingId));
            Assert.Equal(RecordingStore.CurrentRecordingFormatVersion,
                FlightRecorder.ResolveTargetRecordingFormatVersion(tree, "absent"));
            Assert.Equal(RecordingStore.CurrentRecordingFormatVersion,
                FlightRecorder.ResolveTargetRecordingFormatVersion(null, treeRec.RecordingId));
        }

        // ---- the save gate's verified stamp keys on the recording's own layout ----

        private static (string prec, string vessel, string ghost) Paths(Recording rec)
        {
            return (PrecPath(rec),
                RecordingPaths.ResolveSaveScopedPath(RecordingPaths.BuildVesselSnapshotRelativePath(rec.RecordingId)),
                RecordingPaths.ResolveSaveScopedPath(RecordingPaths.BuildGhostSnapshotRelativePath(rec.RecordingId)));
        }

        private static void Age((string prec, string vessel, string ghost) p)
        {
            DateTime old = DateTime.UtcNow.AddHours(-1);
            foreach (string f in new[] { p.prec, p.vessel, p.ghost })
                if (File.Exists(f))
                    File.SetLastWriteTimeUtc(f, old);
        }

        private static bool Check(Recording rec, (string prec, string vessel, string ghost) p,
            out string reason, out bool fromStamp)
        {
            return RecordingSidecarStore.AreRecordingFilesCurrentAtPathsStamped(
                rec, p.prec, p.vessel, p.ghost, out reason, out fromStamp);
        }

        // catches: the stamp keyed on the build's current number, so a v1 file's "verified"
        // answers for the same recording after its merge lifted it to 2 (its v1 file would then
        // never be rewritten), or a v2 recording's stamp never being accepted.
        [Fact]
        public void VerifiedStamp_MissesOnceTheRecordingsLayoutMoves()
        {
            Recording rec = BuildRecording("stamp-lift", 1);
            Assert.True(RecordingSidecarStore.SaveRecordingFiles(rec));
            var p = Paths(rec);
            Age(p);
            Assert.True(Check(rec, p, out string reason, out bool fromStamp), reason);
            Assert.False(fromStamp);
            Assert.True(Check(rec, p, out reason, out fromStamp), reason);
            Assert.True(fromStamp);

            rec.RecordingFormatVersion = 2;
            long deep = SidecarVerifiedStamps.DeepChecks;
            Assert.False(Check(rec, p, out reason, out fromStamp));
            Assert.False(fromStamp);
            Assert.Equal("trajectory-layout-mismatch", reason);
            Assert.Equal(1, SidecarVerifiedStamps.DeepChecks - deep);
        }

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        public void VerifiedStamp_OnALayoutTwoBuild_IsAcceptedForEachRecordingsOwnLayout(int layout)
        {
            RequireLayoutTwoBuild();
            Recording rec = BuildRecording("stamp" + layout, layout);
            Assert.True(RecordingSidecarStore.SaveRecordingFiles(rec));
            var p = Paths(rec);
            Age(p);
            Assert.True(Check(rec, p, out string reason, out bool fromStamp), reason);
            Assert.False(fromStamp);

            long deep = SidecarVerifiedStamps.DeepChecks;
            Assert.True(Check(rec, p, out reason, out fromStamp), reason);
            Assert.True(fromStamp);
            Assert.Equal(0, SidecarVerifiedStamps.DeepChecks - deep);
        }

        [Fact]
        public void VerifiedStamp_TheAcceptedFormatIsPartOfTheMatch()
        {
            SidecarVerifiedStamps.Stamp a = SidecarVerifiedStamps.Describe(
                "id", 1, 1, RecordingStore.CurrentRecordingSchemaGeneration, 0, false, false, "p", null, null);
            SidecarVerifiedStamps.Stamp b = SidecarVerifiedStamps.Describe(
                "id", 1, 2, RecordingStore.CurrentRecordingSchemaGeneration, 0, false, false, "p", null, null);
            Assert.True(a.Matches(a));
            Assert.False(a.Matches(b));
        }

        // ---- the stamp agreement and the probe contract ----

        [Fact]
        public void StampAgreement_RequiresTheSameLayout()
        {
            int gen = RecordingStore.CurrentRecordingSchemaGeneration;
            Assert.True(RecordingSidecarStore.SidecarStampsAgreeWithMetadata(1, gen, 1, gen));
            Assert.True(RecordingSidecarStore.SidecarStampsAgreeWithMetadata(2, gen, 2, gen));
            RequireLayoutTwoBuild();
            Assert.False(RecordingSidecarStore.SidecarStampsAgreeWithMetadata(1, gen, 2, gen));
            Assert.False(RecordingSidecarStore.SidecarStampsAgreeWithMetadata(2, gen, 1, gen));
            Assert.True(RecordingSidecarStore.SidecarStampsAgreeWithMetadata(1, gen, 1, gen));
        }

        [Fact]
        public void ProbeContract_OnALayoutTwoBuild_AcceptsEachSupportedLayoutUnderItsOwnRecording()
        {
            RequireLayoutTwoBuild();
            Assert.True(RecordingSidecarStore.IsAcceptableSidecarVersionLag(1, 1));
            Assert.True(RecordingSidecarStore.IsAcceptableSidecarVersionLag(2, 2));
            Assert.False(RecordingSidecarStore.IsAcceptableSidecarVersionLag(1, 2));
            Assert.False(RecordingSidecarStore.IsAcceptableSidecarVersionLag(2, 1));
            Assert.False(RecordingSidecarStore.IsAcceptableSidecarVersionLag(3, 3));
        }
    }
}
