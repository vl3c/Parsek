using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo BG-SECTIONS-NOT-SAVED-AT-ONSAVE: a save wrote a loaded background vessel's recording
    /// without the sections its recorder still held (the closed ones and the open one), so a load
    /// of that save left the stretch outside every section. The save's background checkpoint
    /// (<c>BackgroundRecorder.CheckpointLoadedTrackSectionsForSerialization</c>, run by
    /// <c>ParsekScenario.SaveActiveTreeIfAny</c>) now moves them into the recording and reopens a
    /// continuation section, the background mirror of the active recorder's #327 checkpoint.
    /// </summary>
    [Collection("Sequential")]
    public class BackgroundSectionsSaveCheckpointTests : IDisposable
    {
        private const uint Pid = 7310u;
        private const string RecId = "rec_bg_placed_part";
        private const string AnchorRecId = "rec_station";

        private readonly List<string> logLines = new List<string>();
        private readonly RecordingTree tree;
        private readonly BackgroundRecorder bg;

        public BackgroundSectionsSaveCheckpointTests()
        {
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            tree = new RecordingTree
            {
                Id = "tree_bg_save_checkpoint",
                TreeName = "BG Save Checkpoint Tree",
                RootRecordingId = "rec_active",
                ActiveRecordingId = "rec_active",
            };
            tree.Recordings["rec_active"] = new Recording { RecordingId = "rec_active", VesselName = "Kerbal" };
            tree.Recordings[AnchorRecId] = new Recording { RecordingId = AnchorRecId, VesselName = "Station" };
            tree.Recordings[RecId] = new Recording
            {
                RecordingId = RecId,
                VesselName = "Seismometer",
                VesselPersistentId = Pid,
                RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion,
            };
            tree.BackgroundMap[Pid] = RecId;
            bg = new BackgroundRecorder(tree);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.ResetForTesting();
        }

        private Recording Rec => tree.Recordings[RecId];

        private static TrajectoryPoint Pt(double ut, double lat = -0.1, double lon = 22.5, double alt = 1210.0)
        {
            return new TrajectoryPoint
            {
                ut = ut,
                latitude = lat,
                longitude = lon,
                altitude = alt,
                rotation = new Quaternion(0f, 0f, 0f, 1f),
                velocity = Vector3.zero,
                bodyName = "Minmus",
                recordedGroundClearance = double.NaN,
            };
        }

        private void StartStationaryWithSamples(double startUT, double lastUT)
        {
            bg.InjectLoadedStateWithEnvironmentForTesting(
                Pid, RecId, SegmentEnvironment.SurfaceStationary, startUT, Pt(startUT));
            for (double ut = startUT + 1.0; ut <= lastUT + 1e-9; ut += 1.0)
                bg.AppendLoadedSampleForTesting(Pid, Pt(ut));
        }

        private static Recording RoundTripThroughSidecar(Recording rec)
        {
            string path = Path.Combine(
                Path.GetTempPath(),
                "parsek-bg-save-checkpoint-" + Guid.NewGuid().ToString("N") + ".prec");
            try
            {
                TrajectorySidecarBinary.Write(path, rec, sidecarEpoch: 1);
                Assert.True(TrajectorySidecarBinary.TryProbe(path, out TrajectorySidecarProbe probe));
                var restored = new Recording { RecordingId = rec.RecordingId };
                TrajectorySidecarBinary.Read(path, restored, probe);
                return restored;
            }
            finally
            {
                if (File.Exists(path))
                {
                    try { File.Delete(path); } catch { }
                }
            }
        }

        [Fact]
        public void Save_MovesTheOpenSectionIntoTheRecording_AndReopensItAtTheSave()
        {
            StartStationaryWithSamples(100.0, 110.0);
            Assert.Empty(Rec.TrackSections);
            Assert.Equal(11, Rec.Points.Count);

            int flushed = bg.CheckpointLoadedTrackSectionsForSerialization(110.5, tree);

            Assert.Equal(1, flushed);
            Assert.Single(Rec.TrackSections);
            TrackSection saved = Rec.TrackSections[0];
            Assert.Equal(100.0, saved.startUT);
            Assert.Equal(110.5, saved.endUT);
            Assert.Equal(SegmentEnvironment.SurfaceStationary, saved.environment);
            Assert.Equal(ReferenceFrame.Absolute, saved.referenceFrame);
            Assert.Equal(TrackSectionSource.Background, saved.source);
            Assert.Equal(11, saved.frames.Count);
            Assert.Equal(11, Rec.Points.Count);

            // The live recorder goes on in a continuation section from the save UT, seeded with
            // the saved section's last frame (#283).
            Assert.True(bg.GetTrackSectionActiveForTesting(Pid));
            TrackSection? open = bg.GetCurrentTrackSectionForTesting(Pid);
            Assert.True(open.HasValue);
            Assert.Equal(110.5, open.Value.startUT);
            Assert.Equal(SegmentEnvironment.SurfaceStationary, open.Value.environment);
            Assert.Equal(ReferenceFrame.Absolute, open.Value.referenceFrame);
            Assert.Single(open.Value.frames);
            Assert.Equal(110.0, open.Value.frames[0].ut);
            Assert.Empty(bg.GetTrackSectionsForTesting(Pid));

            Assert.Contains(logLines, l => l.Contains("[BgRecorder]")
                && l.Contains("Serialization checkpoint: loaded=1 flushed=1 sectionsMoved=1 reopened=1"));
        }

        [Fact]
        public void Save_TheWrittenSidecarCarriesTheSection_SoALoadKeepsThePlacementStart()
        {
            // The logged case: a part placed on EVA, saved before any on-rails transition, split
            // or commit moved its sections. Before the fix the sidecar had points and no section.
            StartStationaryWithSamples(100.0, 250.0);

            Recording before = RoundTripThroughSidecar(Rec);
            Assert.Empty(before.TrackSections);

            bg.CheckpointLoadedTrackSectionsForSerialization(250.5, tree);
            Recording loaded = RoundTripThroughSidecar(Rec);

            Assert.Single(loaded.TrackSections);
            Assert.Equal(100.0, loaded.TrackSections[0].startUT);
            Assert.Equal(250.5, loaded.TrackSections[0].endUT);
            Assert.Equal(151, loaded.TrackSections[0].frames.Count);
            Assert.Equal(151, loaded.Points.Count);
            Assert.Equal(100.0, loaded.Points[0].ut);
        }

        [Fact]
        public void TwoSaves_InOneSession_LeaveContiguousSections_AndNoDuplicatePoints()
        {
            StartStationaryWithSamples(100.0, 110.0);
            bg.CheckpointLoadedTrackSectionsForSerialization(110.5, tree);
            for (double ut = 111.0; ut <= 120.0 + 1e-9; ut += 1.0)
                bg.AppendLoadedSampleForTesting(Pid, Pt(ut));

            bg.CheckpointLoadedTrackSectionsForSerialization(120.5, tree);

            Assert.Equal(2, Rec.TrackSections.Count);
            Assert.Equal(Rec.TrackSections[0].endUT, Rec.TrackSections[1].startUT);
            Assert.Equal(120.5, Rec.TrackSections[1].endUT);
            Assert.Equal(Rec.TrackSections[0].environment, Rec.TrackSections[1].environment);
            Assert.Equal(21, Rec.Points.Count);
            for (int i = 1; i < Rec.Points.Count; i++)
                Assert.True(Rec.Points[i].ut > Rec.Points[i - 1].ut, $"point {i} not after point {i - 1}");
        }

        [Fact]
        public void Save_RelativeSection_KeepsItsAnchor_OnTheSavedAndTheReopenedSection()
        {
            // A ship near a station records anchor-local offsets; the flat list alone cannot say
            // what frame those numbers are in, so this stretch was lost without its section.
            bg.InjectLoadedStateWithEnvironmentForTesting(
                Pid, RecId, SegmentEnvironment.ExoBallistic, 300.0,
                initialPoint: Pt(300.0, lat: 12.0, lon: -4.0, alt: 3.0),
                initialReferenceFrame: ReferenceFrame.Relative,
                anchorRecordingId: AnchorRecId,
                bodyFixedInitialPoint: Pt(300.0));
            for (double ut = 301.0; ut <= 305.0 + 1e-9; ut += 1.0)
                bg.AppendLoadedSampleForTesting(Pid, Pt(ut, lat: 12.0 + ut - 300.0, lon: -4.0, alt: 3.0));

            bg.CheckpointLoadedTrackSectionsForSerialization(305.5, tree);

            Assert.Single(Rec.TrackSections);
            TrackSection saved = Rec.TrackSections[0];
            Assert.Equal(ReferenceFrame.Relative, saved.referenceFrame);
            Assert.Equal(AnchorRecId, saved.anchorRecordingId);
            Assert.Equal(6, saved.frames.Count);

            TrackSection? open = bg.GetCurrentTrackSectionForTesting(Pid);
            Assert.True(open.HasValue);
            Assert.Equal(ReferenceFrame.Relative, open.Value.referenceFrame);
            Assert.Equal(AnchorRecId, open.Value.anchorRecordingId);
            Assert.Equal(305.5, open.Value.startUT);
            Assert.Single(open.Value.frames);
            Assert.Equal(305.0, open.Value.frames[0].ut);
            // The body-fixed surface is seeded with the closed section's last body-fixed frame.
            Assert.NotNull(open.Value.bodyFixedFrames);
            Assert.Single(open.Value.bodyFixedFrames);
            Assert.Equal(300.0, open.Value.bodyFixedFrames[0].ut);

            Recording loaded = RoundTripThroughSidecar(Rec);
            Assert.Single(loaded.TrackSections);
            Assert.Equal(ReferenceFrame.Relative, loaded.TrackSections[0].referenceFrame);
            Assert.Equal(AnchorRecId, loaded.TrackSections[0].anchorRecordingId);
        }

        [Fact]
        public void Save_HeldClosedSection_WithNoOpenSection_IsMoved_AndNothingIsReopened()
        {
            StartStationaryWithSamples(100.0, 105.0);
            bg.CloseCurrentTrackSectionForTesting(Pid, 105.0);
            Assert.False(bg.GetTrackSectionActiveForTesting(Pid));
            Assert.Single(bg.GetTrackSectionsForTesting(Pid));

            bg.CheckpointLoadedTrackSectionsForSerialization(106.0, tree);

            Assert.Single(Rec.TrackSections);
            Assert.Equal(105.0, Rec.TrackSections[0].endUT);
            Assert.False(bg.GetTrackSectionActiveForTesting(Pid));
            Assert.Contains(logLines, l => l.Contains("Serialization checkpoint: loaded=1 flushed=1 sectionsMoved=1 reopened=0"));
        }

        [Fact]
        public void Save_SectionOpenedAtTheSaveUT_StaysOpen_AndWritesNothing()
        {
            bg.InjectLoadedStateWithEnvironmentForTesting(
                Pid, RecId, SegmentEnvironment.SurfaceStationary, 100.0, Pt(100.0));

            int flushed = bg.CheckpointLoadedTrackSectionsForSerialization(100.0, tree);

            Assert.Equal(0, flushed);
            Assert.Empty(Rec.TrackSections);
            Assert.True(bg.GetTrackSectionActiveForTesting(Pid));
            Assert.Equal(100.0, bg.GetCurrentTrackSectionForTesting(Pid).Value.startUT);
            Assert.Contains(logLines, l => l.Contains("open section kept (no span before the save)"));
            Assert.Contains(logLines, l => l.Contains("keptOpenNoSpan=1"));
        }

        [Fact]
        public void Save_DestroyedRecording_IsSkipped()
        {
            StartStationaryWithSamples(100.0, 105.0);
            Rec.VesselDestroyed = true;

            int flushed = bg.CheckpointLoadedTrackSectionsForSerialization(106.0, tree);

            Assert.Equal(0, flushed);
            Assert.Empty(Rec.TrackSections);
            Assert.Equal(100.0, bg.GetCurrentTrackSectionForTesting(Pid).Value.startUT);
            Assert.Contains(logLines, l => l.Contains("skippedDestroyed=1"));
        }

        [Fact]
        public void Save_RecorderOfAnotherTree_IsSkippedWithAWarning()
        {
            StartStationaryWithSamples(100.0, 105.0);
            var other = new RecordingTree { Id = "tree_other" };

            int flushed = bg.CheckpointLoadedTrackSectionsForSerialization(106.0, other);

            Assert.Equal(0, flushed);
            Assert.Empty(Rec.TrackSections);
            Assert.Contains(logLines, l => l.Contains("[WARN]") && l.Contains("background recorder belongs to another tree"));
        }

        [Theory]
        [InlineData(100.0, 110.0, true)]
        [InlineData(100.0, 100.0, false)]
        [InlineData(100.0, 100.0000005, false)]
        [InlineData(100.0, 99.0, false)]
        [InlineData(100.0, double.NaN, false)]
        [InlineData(double.NaN, 110.0, false)]
        [InlineData(100.0, double.PositiveInfinity, false)]
        public void ShouldCloseOpenSectionForSerialization_OnlyWithASpanBeforeTheSave(
            double sectionStartUT, double ut, bool expected)
        {
            Assert.Equal(expected, BackgroundRecorder.ShouldCloseOpenSectionForSerialization(sectionStartUT, ut));
        }

        [Fact]
        public void SaveActiveTreeIfAny_RunsTheBackgroundCheckpoint_AfterTheSplitFlush_BeforeTheWrite()
        {
            string dir = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek", "Controllers"));
            string save = SourceScanText.StripCSharpComments(SourceScanText.ReadSourceText(Path.Combine(dir, "ParsekScenario.Save.cs")));
            int start = save.IndexOf("private static void SaveActiveTreeIfAny(", StringComparison.Ordinal);
            Assert.True(start >= 0, "SaveActiveTreeIfAny not found");
            int end = save.IndexOf("private static void WriteActiveTreeNode(", start, StringComparison.Ordinal);
            Assert.True(end > start, "WriteActiveTreeNode not found after SaveActiveTreeIfAny");
            string body = save.Substring(start, end - start);

            int splitFlush = body.IndexOf("flight.FlushPendingSplitsForSave();", StringComparison.Ordinal);
            int bgCheckpoint = body.IndexOf("flight.CheckpointBackgroundSectionsForSave();", StringComparison.Ordinal);
            int firstWrite = body.IndexOf("WriteActiveTreeNode(", StringComparison.Ordinal);
            Assert.True(splitFlush >= 0, "split flush call missing");
            Assert.True(bgCheckpoint > splitFlush, "background checkpoint must follow the split flush");
            Assert.True(firstWrite > bgCheckpoint, "background checkpoint must precede every tree write");

            string flight = SourceScanText.StripCSharpComments(SourceScanText.ReadSourceText(Path.Combine(dir, "ParsekFlight.cs")));
            int method = flight.IndexOf("internal void CheckpointBackgroundSectionsForSave()", StringComparison.Ordinal);
            Assert.True(method >= 0, "CheckpointBackgroundSectionsForSave missing");
            Assert.Contains("CheckpointLoadedTrackSectionsForSerialization(",
                flight.Substring(method, Math.Min(1200, flight.Length - method)));
        }
    }
}
