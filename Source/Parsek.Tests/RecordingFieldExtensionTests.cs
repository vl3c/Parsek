using System;
using System.Collections.Generic;
using System.Globalization;
using Xunit;

namespace Parsek.Tests
{
    [Collection("Sequential")]
    public class RecordingFieldExtensionTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public RecordingFieldExtensionTests()
        {
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            GameStateStore.SuppressLogging = true;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
        }

        // --- ControllerInfo ToString ---

        [Fact]
        public void ControllerInfo_ToString_ReturnsReadableOutput()
        {
            var ctrl = new ControllerInfo
            {
                type = "CrewedPod",
                partName = "mk1pod.v2",
                partPersistentId = 100000
            };

            string result = ctrl.ToString();

            Assert.Contains("CrewedPod", result);
            Assert.Contains("mk1pod.v2", result);
            Assert.Contains("100000", result);
            Assert.Contains("type=", result);
            Assert.Contains("part=", result);
            Assert.Contains("pid=", result);
        }

        // --- Round-trip via RecordingTree: controllers ---

        [Fact]
        public void Controllers_TwoControllers_RoundTripViaSaveLoad()
        {
            var rec = new Recording();
            rec.RecordingId = "test_ctrl_roundtrip";
            rec.Controllers = new List<ControllerInfo>
            {
                new ControllerInfo { type = "CrewedPod", partName = "mk1pod.v2", partPersistentId = 100000 },
                new ControllerInfo { type = "ProbeCore", partName = "probeCoreCube", partPersistentId = 101111 }
            };

            var node = new ConfigNode("RECORDING");
            RecordingTree.SaveRecordingInto(node, rec);

            var restored = new Recording();
            RecordingTree.LoadRecordingFrom(node, restored);

            Assert.NotNull(restored.Controllers);
            Assert.Equal(2, restored.Controllers.Count);

            Assert.Equal("CrewedPod", restored.Controllers[0].type);
            Assert.Equal("mk1pod.v2", restored.Controllers[0].partName);
            Assert.Equal(100000u, restored.Controllers[0].partPersistentId);

            Assert.Equal("ProbeCore", restored.Controllers[1].type);
            Assert.Equal("probeCoreCube", restored.Controllers[1].partName);
            Assert.Equal(101111u, restored.Controllers[1].partPersistentId);
        }

        // --- Round-trip: IsDebris ---

        [Fact]
        public void IsDebris_True_SavesAndLoadsCorrectly()
        {
            var rec = new Recording();
            rec.RecordingId = "test_debris_true";
            rec.IsDebris = true;

            var node = new ConfigNode("RECORDING");
            RecordingTree.SaveRecordingInto(node, rec);

            var restored = new Recording();
            RecordingTree.LoadRecordingFrom(node, restored);

            Assert.True(restored.IsDebris);
        }

        [Fact]
        public void IsDebris_FalseDefault_NotWrittenToConfigNode()
        {
            var rec = new Recording();
            rec.RecordingId = "test_debris_false";
            rec.IsDebris = false; // default

            var node = new ConfigNode("RECORDING");
            RecordingTree.SaveRecordingInto(node, rec);

            // isDebris should NOT be written when false (sparse serialization)
            Assert.Null(node.GetValue("isDebris"));
        }

        // --- UndockedHalf: saved when set, and carried by every copy of a recording ---

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void UndockedHalf_RoundTrips_AndIsWrittenOnlyWhenTrue(bool half)
        {
            var rec = new Recording { RecordingId = "half", IsDebris = true, UndockedHalf = half };
            var node = new ConfigNode("RECORDING");
            RecordingTree.SaveRecordingInto(node, rec);

            var restored = new Recording();
            RecordingTree.LoadRecordingFrom(node, restored);

            Assert.Equal(half ? "True" : null, node.GetValue("undockedHalf"));
            Assert.Equal(half, restored.UndockedHalf);
        }

        [Fact]
        public void UndockedHalf_IsCarriedByCloneMergeAndArtifactCopy()
        {
            var rec = new Recording { RecordingId = "half", TreeId = "t", IsDebris = true, UndockedHalf = true };
            rec.Points.Add(new TrajectoryPoint { ut = 10, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = 20, bodyName = "Kerbin" });
            var tree = new RecordingTree { Id = "t", RootRecordingId = "half" };
            tree.AddOrReplaceRecording(rec);
            var copy = new Recording();
            copy.ApplyPersistenceArtifactsFrom(rec);

            Assert.True(copy.UndockedHalf);
            Assert.True(RecordingTree.DeepClone(tree).Recordings["half"].UndockedHalf);
            Assert.True(SessionMerger.MergeTree(tree)["half"].UndockedHalf);
        }

        // --- Round-trip: ParentAnchorRecordingId (PR 3a, format v12) ---

        [Fact]
        public void ParentAnchorRecordingId_Set_RoundTripsViaSaveLoad()
        {
            var rec = new Recording();
            rec.RecordingId = "test_debris_parent_set";
            rec.IsDebris = true;
            rec.ParentAnchorRecordingId = "parent-id";

            var node = new ConfigNode("RECORDING");
            RecordingTree.SaveRecordingInto(node, rec);

            Assert.Equal("parent-id", node.GetValue("parentAnchorRecordingId"));

            var restored = new Recording();
            RecordingTree.LoadRecordingFrom(node, restored);

            Assert.True(restored.IsDebris);
            Assert.Equal("parent-id", restored.ParentAnchorRecordingId);
        }

        [Fact]
        public void ParentAnchorRecordingId_NullOnNonDebris_NotWrittenToConfigNode()
        {
            // Non-debris v12 recording: byte-identical-on-disk requirement —
            // no parentAnchorRecordingId line should appear.
            var rec = new Recording();
            rec.RecordingId = "test_non_debris_v12";
            rec.IsDebris = false;
            rec.ParentAnchorRecordingId = null; // default

            var node = new ConfigNode("RECORDING");
            RecordingTree.SaveRecordingInto(node, rec);

            Assert.Null(node.GetValue("parentAnchorRecordingId"));
        }

        [Fact]
        public void ParentAnchorRecordingId_NullOnDebris_NotWrittenToConfigNode()
        {
            // Debris recording with no parent (e.g. legacy v11 path before PR 3b
            // populates the field): sparse serialization keeps the line absent.
            var rec = new Recording();
            rec.RecordingId = "test_debris_no_parent";
            rec.IsDebris = true;
            rec.ParentAnchorRecordingId = null;

            var node = new ConfigNode("RECORDING");
            RecordingTree.SaveRecordingInto(node, rec);

            Assert.Null(node.GetValue("parentAnchorRecordingId"));
        }

        [Fact]
        public void BackwardCompat_LegacyV11Debris_IsRejected()
        {
            // Simulate a legacy v11 RECORDING node that has isDebris=True but
            // no parentAnchorRecordingId key. Field defaults to null and PR 3c's
            // playback gate fires for these legacy recordings.
            var node = new ConfigNode("RECORDING");
            node.AddValue("recordingId", "legacy_v11_debris");
            node.AddValue("vesselName", "LegacyDebris");
            node.AddValue("isDebris", "True");

            var rec = new Recording();
            RecordingTree.LoadRecordingFrom(node, rec);

            Assert.Equal(-1, rec.RecordingFormatVersion);
        }

        [Fact]
        public void ParentAnchorRecordingId_ExposedViaInterfaceBridge()
        {
            // C# fields cannot satisfy interface properties, so Recording uses
            // an explicit-interface bridge for ParentAnchorRecordingId. Verify
            // the bridge returns the field value.
            var rec = new Recording
            {
                RecordingId = "test_iface_bridge",
                IsDebris = true,
                ParentAnchorRecordingId = "parent-via-iface"
            };

            IPlaybackTrajectory traj = rec;
            Assert.Equal("parent-via-iface", traj.ParentAnchorRecordingId);

            rec.ParentAnchorRecordingId = null;
            Assert.Null(traj.ParentAnchorRecordingId);
        }

        // --- Backward compat: no CONTROLLER nodes ---

        [Fact]
        public void BackwardCompat_NoControllerNodes_ControllersIsNull()
        {
            // A current-schema RECORDING node with no CONTROLLER sub-nodes. The node is
            // stamped so LoadRecordingFrom passes the schema gate and actually reaches the
            // controller loader; an unstamped node is rejected before it.
            var node = new ConfigNode("RECORDING");
            node.AddValue("recordingId", "legacy_rec");
            node.AddValue("recordingFormatVersion", RecordingStore.CurrentRecordingFormatVersion.ToString(System.Globalization.CultureInfo.InvariantCulture));
            node.AddValue("recordingSchemaGeneration", RecordingStore.CurrentRecordingSchemaGeneration.ToString(System.Globalization.CultureInfo.InvariantCulture));
            node.AddValue("vesselName", "LegacyVessel");

            var rec = new Recording();
            RecordingTree.LoadRecordingFrom(node, rec);

            // The gate passed, so the null is the loader's no-CONTROLLER branch.
            Assert.NotEqual(-1, rec.RecordingFormatVersion);
            Assert.Null(rec.Controllers);
        }

        // --- Backward compat: no isDebris ---

        [Fact]
        public void BackwardCompat_NoIsDebris_DefaultsFalse()
        {
            // Stamped with the current format/generation so the schema gate passes and the
            // missing-key parse in LoadRecordingResourceAndState is what supplies the false.
            var node = new ConfigNode("RECORDING");
            node.AddValue("recordingId", "legacy_no_debris");
            node.AddValue("recordingFormatVersion", RecordingStore.CurrentRecordingFormatVersion.ToString(System.Globalization.CultureInfo.InvariantCulture));
            node.AddValue("recordingSchemaGeneration", RecordingStore.CurrentRecordingSchemaGeneration.ToString(System.Globalization.CultureInfo.InvariantCulture));
            node.AddValue("vesselName", "OldVessel");

            var rec = new Recording();
            RecordingTree.LoadRecordingFrom(node, rec);

            Assert.NotEqual(-1, rec.RecordingFormatVersion);
            Assert.False(rec.IsDebris);
        }

        // --- ApplyPersistenceArtifactsFrom ---

        [Fact]
        public void ApplyPersistenceArtifactsFrom_CopiesControllersIsDebrisSegmentEventsTracks()
        {
            var source = new Recording();
            source.Controllers = new List<ControllerInfo>
            {
                new ControllerInfo { type = "KerbalEVA", partName = "kerbalEVA", partPersistentId = 55555 }
            };
            source.IsDebris = true;
            source.SegmentEvents = new List<SegmentEvent>
            {
                new SegmentEvent { ut = 100.0, type = SegmentEventType.ControllerChange, details = "NewName" }
            };
            source.TrackSections = new List<TrackSection>
            {
                new TrackSection { startUT = 0, endUT = 10, environment = SegmentEnvironment.Atmospheric, referenceFrame = ReferenceFrame.Absolute }
            };

            var target = new Recording();
            target.ApplyPersistenceArtifactsFrom(source);

            // Controllers copied
            Assert.NotNull(target.Controllers);
            Assert.Single(target.Controllers);
            Assert.Equal("KerbalEVA", target.Controllers[0].type);
            Assert.Equal(55555u, target.Controllers[0].partPersistentId);

            // IsDebris copied
            Assert.True(target.IsDebris);

            // SegmentEvents copied
            Assert.Single(target.SegmentEvents);
            Assert.Equal(SegmentEventType.ControllerChange, target.SegmentEvents[0].type);
            Assert.Equal("NewName", target.SegmentEvents[0].details);

            // TrackSections copied
            Assert.Single(target.TrackSections);
            Assert.Equal(SegmentEnvironment.Atmospheric, target.TrackSections[0].environment);
            Assert.Equal(ReferenceFrame.Absolute, target.TrackSections[0].referenceFrame);
        }

        [Fact]
        public void ApplyPersistenceArtifactsFrom_NullControllers_TargetStaysNull()
        {
            var source = new Recording();
            source.Controllers = null;
            source.IsDebris = false;

            var target = new Recording();
            target.ApplyPersistenceArtifactsFrom(source);

            Assert.Null(target.Controllers);
            Assert.False(target.IsDebris);
        }

        [Fact]
        public void GhostSnapshotMode_IdenticalSnapshots_SaveLoad_AsAliasVessel()
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("name", "Alias Test");
            var rec = new Recording
            {
                RecordingId = "test_ghost_alias",
                VesselSnapshot = snapshot.CreateCopy(),
                GhostVisualSnapshot = snapshot.CreateCopy()
            };

            var node = new ConfigNode("RECORDING");
            RecordingTree.SaveRecordingInto(node, rec);

            Assert.Equal("AliasVessel", node.GetValue("ghostSnapshotMode"));

            var restored = new Recording();
            RecordingTree.LoadRecordingFrom(node, restored);

            Assert.Equal(GhostSnapshotMode.AliasVessel, restored.GhostSnapshotMode);
        }

        [Fact]
        public void GhostSnapshotMode_DifferentSnapshots_SaveLoad_AsSeparate()
        {
            var rec = new Recording
            {
                RecordingId = "test_ghost_separate",
                VesselSnapshot = new ConfigNode("VESSEL"),
                GhostVisualSnapshot = new ConfigNode("VESSEL")
            };
            rec.VesselSnapshot.AddValue("name", "Vessel");
            rec.GhostVisualSnapshot.AddValue("name", "Ghost");

            var node = new ConfigNode("RECORDING");
            RecordingTree.SaveRecordingInto(node, rec);

            Assert.Equal("Separate", node.GetValue("ghostSnapshotMode"));

            var restored = new Recording();
            RecordingTree.LoadRecordingFrom(node, restored);

            Assert.Equal(GhostSnapshotMode.Separate, restored.GhostSnapshotMode);
        }

        [Fact]
        public void GhostSnapshotMode_PersistsLastSidecarMode_WhenSnapshotsDriftInMemory()
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("name", "Alias Test");
            var rec = new Recording
            {
                RecordingId = "test_ghost_mode_drift",
                VesselSnapshot = snapshot.CreateCopy(),
                GhostVisualSnapshot = snapshot.CreateCopy(),
                GhostSnapshotMode = GhostSnapshotMode.AliasVessel
            };

            rec.GhostVisualSnapshot = new ConfigNode("VESSEL");
            rec.GhostVisualSnapshot.AddValue("name", "Ghost Drifted");

            var node = new ConfigNode("RECORDING");
            RecordingTree.SaveRecordingInto(node, rec);

            Assert.Equal("AliasVessel", node.GetValue("ghostSnapshotMode"));
        }

        [Fact]
        public void GhostSnapshotMode_InvalidMetadata_DefaultsToUnspecifiedAndLogsWarning()
        {
            var node = new ConfigNode("RECORDING");
            node.AddValue("recordingId", "bad_ghost_mode");
            node.AddValue("recordingFormatVersion", RecordingStore.CurrentRecordingFormatVersion.ToString(System.Globalization.CultureInfo.InvariantCulture));
            node.AddValue("recordingSchemaGeneration", RecordingStore.CurrentRecordingSchemaGeneration.ToString(System.Globalization.CultureInfo.InvariantCulture));
            node.AddValue("ghostSnapshotMode", "BogusValue");

            try
            {
                RecordingStore.SuppressLogging = false;
                var restored = new Recording();
                RecordingTree.LoadRecordingFrom(node, restored);

                Assert.Equal(GhostSnapshotMode.Unspecified, restored.GhostSnapshotMode);
                Assert.Contains(logLines, l =>
                    l.Contains("[WARN]") &&
                    l.Contains("[RecordingStore]") &&
                    l.Contains("invalid ghostSnapshotMode"));
            }
            finally
            {
                RecordingStore.SuppressLogging = true;
            }
        }

        // --- Empty controllers list ---

        [Fact]
        public void EmptyControllersList_NoControllerNodesWritten()
        {
            var rec = new Recording();
            rec.RecordingId = "test_empty_ctrl";
            rec.Controllers = new List<ControllerInfo>(); // empty, not null

            var node = new ConfigNode("RECORDING");
            RecordingTree.SaveRecordingInto(node, rec);

            // Empty list should write zero CONTROLLER nodes
            ConfigNode[] ctrlNodes = node.GetNodes("CONTROLLER");
            Assert.Empty(ctrlNodes);
        }

        // --- Log assertion: saving controllers logs the count ---

        [Fact]
        public void SaveControllers_LogsCount()
        {
            var rec = new Recording();
            rec.RecordingId = "test_ctrl_log";
            rec.Controllers = new List<ControllerInfo>
            {
                new ControllerInfo { type = "CrewedPod", partName = "mk1pod.v2", partPersistentId = 100000 },
                new ControllerInfo { type = "ProbeCore", partName = "probeCoreCube", partPersistentId = 101111 }
            };

            var node = new ConfigNode("RECORDING");
            RecordingTree.SaveRecordingInto(node, rec);

            Assert.Contains(logLines, l =>
                l.Contains("[RecordingTree]") &&
                l.Contains("2 controller(s)") &&
                l.Contains("test_ctrl_log"));
        }

        // --- Round-trip: MaxDistanceFromLaunch (#302) ---

        [Fact]
        public void MaxDistanceFromLaunch_RoundTrip_PreservedAcrossReload()
        {
            var rec = new Recording();
            rec.RecordingId = "test_maxdist";
            rec.MaxDistanceFromLaunch = 12345.6;

            var node = new ConfigNode("RECORDING");
            RecordingTree.SaveRecordingInto(node, rec);

            var restored = new Recording();
            RecordingTree.LoadRecordingFrom(node, restored);

            Assert.Equal(12345.6, restored.MaxDistanceFromLaunch, 1);
        }

        [Fact]
        public void MaxDistanceFromLaunch_Zero_NotWrittenToConfigNode()
        {
            var rec = new Recording();
            rec.RecordingId = "test_maxdist_zero";
            rec.MaxDistanceFromLaunch = 0.0;

            var node = new ConfigNode("RECORDING");
            RecordingTree.SaveRecordingInto(node, rec);

            Assert.Null(node.GetValue("maxDist"));
        }

        [Fact]
        public void BackwardCompat_NoMaxDist_DefaultsToZero()
        {
            // Stamped so the schema gate passes: the zero comes from the loader default,
            // not from the field initializer of a rejected recording.
            var node = new ConfigNode("RECORDING");
            node.AddValue("recordingId", "legacy_no_maxdist");
            node.AddValue("recordingFormatVersion", RecordingStore.CurrentRecordingFormatVersion.ToString(System.Globalization.CultureInfo.InvariantCulture));
            node.AddValue("recordingSchemaGeneration", RecordingStore.CurrentRecordingSchemaGeneration.ToString(System.Globalization.CultureInfo.InvariantCulture));
            node.AddValue("vesselName", "OldVessel");

            var rec = new Recording();
            RecordingTree.LoadRecordingFrom(node, rec);

            Assert.NotEqual(-1, rec.RecordingFormatVersion);
            Assert.Equal(0.0, rec.MaxDistanceFromLaunch);
        }

        // --- Log assertion: loading controllers logs the count ---

        [Fact]
        public void LoadControllers_LogsCount()
        {
            // First save a recording with controllers
            var rec = new Recording();
            rec.RecordingId = "test_ctrl_load_log";
            rec.Controllers = new List<ControllerInfo>
            {
                new ControllerInfo { type = "ExternalSeat", partName = "externalSeat", partPersistentId = 200000 }
            };

            var node = new ConfigNode("RECORDING");
            RecordingTree.SaveRecordingInto(node, rec);

            // Clear log lines, then load
            logLines.Clear();

            var restored = new Recording();
            RecordingTree.LoadRecordingFrom(node, restored);

            Assert.Contains(logLines, l =>
                l.Contains("[RecordingTree]") &&
                l.Contains("1 controller(s)") &&
                l.Contains("test_ctrl_load_log"));
        }
    }
}
