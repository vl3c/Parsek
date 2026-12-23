using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using Xunit;
using static Parsek.Tests.BackgroundRecorderCharacterizationSupport;

namespace Parsek.Tests
{
    /// <summary>
    /// todo REWATCH-LOG-SCAN-2026-12-12 item e: a trajectory point older than the one before it.
    /// A save must not let the recorder put one into the tree recording, and a file that already
    /// holds one is repaired on load without a warning per recording.
    /// </summary>
    [Collection("Sequential")]
    public class BackwardPointRepairTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly Planetarium savedPlanetarium;
        private readonly string dir;

        public BackwardPointRepairTests()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            RecordingStore.SuppressLogging = false;
            savedPlanetarium = InstallPlanetarium(200.0);
            dir = Path.Combine(Path.GetTempPath(), "parsek-backward-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
        }

        public void Dispose()
        {
            Planetarium.fetch = savedPlanetarium;
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            Directory.Delete(dir, true);
        }

        private static TrajectoryPoint Pt(double ut) => new TrajectoryPoint { ut = ut, bodyName = "Kerbin" };

        private static double[] Uts(Recording rec) => rec.Points.Select(p => p.ut).ToArray();

        private static void Set(object target, string name, object value)
        {
            FieldInfo f = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            Assert.True(f != null, "field not found: " + name);
            f.SetValue(target, value);
        }

        private static ParsekFlight Flight(RecordingTree tree, FlightRecorder live)
        {
            var flight = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            Set(flight, "activeTree", tree);
            Set(flight, "recorder", live);
            return flight;
        }

        private static RecordingTree Tree(out Recording rec)
        {
            rec = new Recording { RecordingId = "rec_live", VesselPersistentId = 42 };
            var tree = new RecordingTree { Id = "t1", ActiveRecordingId = rec.RecordingId };
            tree.Recordings[rec.RecordingId] = rec;
            return tree;
        }

        // The same samples, the last-but-one 0.44 s stale, with and without a save just before it.
        // Fails if: the save, which empties the recorder's buffer, lets the stale sample in.
        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void AStaleSampleAfterASave_IsLeftOutLikeWithoutOne(bool saveBefore, bool endWithASave)
        {
            RecordingTree tree = Tree(out Recording rec);
            var live = new FlightRecorder { ActiveTree = tree };
            ParsekFlight flight = Flight(tree, live);

            live.CommitRecordedPointForTesting(Pt(150.0));
            live.CommitRecordedPointForTesting(Pt(151.37));
            if (saveBefore)
                flight.FlushRecorderIntoActiveTreeForSerialization();
            live.CommitRecordedPointForTesting(Pt(150.93));
            live.CommitRecordedPointForTesting(Pt(151.9));
            if (endWithASave)
                flight.FlushRecorderIntoActiveTreeForSerialization();
            else
                flight.FlushRecorderToTreeRecording(live, tree);

            Assert.Equal(new[] { 150.0, 151.37, 151.9 }, Uts(rec));
            Assert.Equal(saveBefore, logLines.Any(l => l.Contains("[Flight]") && l.Contains("left out 1 point(s) older than")));
        }

        // The split path stops the recorder and appends its capture instead of flushing it.
        [Fact]
        public void AStaleSampleAfterASave_IsLeftOutOfASplitsParent_AndOfTheParkedOverlay()
        {
            var parent = new Recording { RecordingId = "rec_parent" };
            parent.Points.Add(Pt(151.37));
            var parked = new List<TrajectoryPoint> { Pt(150.93), Pt(151.9) };

            ParkedSplitSaveOverlay overlay = ParkedSplitSaveOverlay.Apply(
                parent, parked, null, null, null, null, null, null);
            Assert.Equal(new[] { 151.37, 151.9 }, Uts(parent));
            overlay.Restore();
            Assert.Equal(new[] { 151.37 }, Uts(parent));

            var captured = new Recording { RecordingId = "captured" };
            captured.Points.AddRange(parked);
            ParsekFlight.AppendCapturedDataToRecording(parent, captured, 152.0);
            Assert.Equal(new[] { 151.37, 151.9 }, Uts(parent));
        }

        [Fact]
        public void PointsInOrder_AndAtTheSameUT_AreAllKept()
        {
            var target = new List<TrajectoryPoint> { Pt(100.0), Pt(101.0) };
            Assert.Equal(2, FlightRecorder.AppendPointsInTimeOrder(target, new[] { Pt(101.0), Pt(102.0) }, "r", "test"));
            Assert.Equal(new[] { 100.0, 101.0, 101.0, 102.0 }, target.Select(p => p.ut).ToArray());

            var empty = new List<TrajectoryPoint>();
            Assert.Equal(1, FlightRecorder.AppendPointsInTimeOrder(empty, new[] { Pt(5.0) }, "r", "test"));
            Assert.Empty(logLines);
        }

        // A clock that went back by more than the recorder's threshold is a rewind, not a stale
        // sample: a whole new stretch of flight must not vanish because the old tail is newer.
        [Fact]
        public void AStretchBehindARewoundTail_IsKept_AndWarned()
        {
            var target = new List<TrajectoryPoint> { Pt(100.0), Pt(500.0) };
            var flown = new[] { Pt(200.0), Pt(201.0), Pt(202.0) };

            Assert.Equal(3, FlightRecorder.AppendPointsInTimeOrder(target, flown, "r", "test"));
            Assert.Equal(5, target.Count);
            Assert.Contains(logLines, l => l.Contains("[WARN]") && l.Contains("appended as they are"));
        }

        private Recording SaveAndLoad(string id, params double[] uts)
        {
            var rec = new Recording { RecordingId = id, VesselName = id };
            rec.Points.AddRange(uts.Select(Pt));
            string prec = Path.Combine(dir, id + ".prec");
            string vessel = Path.Combine(dir, id + "_vessel.craft");
            string ghost = Path.Combine(dir, id + "_ghost.craft");
            Assert.True(RecordingSidecarStore.SaveRecordingFilesToPathsForTesting(rec, prec, vessel, ghost));

            var read = new Recording
            {
                RecordingId = id,
                RecordingFormatVersion = rec.RecordingFormatVersion,
                RecordingSchemaGeneration = rec.RecordingSchemaGeneration,
                SidecarEpoch = rec.SidecarEpoch,
            };
            Assert.True(RecordingSidecarStore.LoadTrajectorySidecarForTesting(prec, read));
            return read;
        }

        // Fails if: every load warns once per recording for a repair that always succeeds, or the
        // load says nothing at all.
        [Fact]
        public void FilesHoldingOneBackwardPoint_LoadWithOneInfoLine_AndNoWarning()
        {
            Assert.Equal(new[] { 60.89, 61.37, 62.0 }, Uts(SaveAndLoad("rec_a", 60.89, 61.37, 60.93, 62.0)));
            Assert.Equal(new[] { 70.0, 71.0 }, Uts(SaveAndLoad("rec_b", 70.0, 71.0, 70.5)));
            SaveAndLoad("rec_clean", 1.0, 2.0);

            ParsekScenario.LoadRecordingTrees(new ConfigNode("PARSEK"), new List<Recording>());

            Assert.DoesNotContain(logLines, l => l.Contains("[WARN]") && l.Contains("non-monotonic"));
            Assert.Contains(logLines, l => l.Contains("[INFO]") && l.Contains("[RecordingStore]")
                && l.Contains("dropped 2 non-monotonic flat trajectory point(s) in 2 recording(s)"));

            logLines.Clear();
            ParsekScenario.LoadRecordingTrees(new ConfigNode("PARSEK"), new List<Recording>());
            Assert.DoesNotContain(logLines, l => l.Contains("non-monotonic"));
        }

        [Fact]
        public void AFileHoldingManyBackwardPoints_StillWarnsByItself()
        {
            Recording read = SaveAndLoad("rec_bad", 10.0, 20.0, 11.0, 12.0, 13.0, 14.0, 21.0);

            Assert.Equal(new[] { 10.0, 20.0, 21.0 }, Uts(read));
            Assert.Contains(logLines, l => l.Contains("[WARN]") && l.Contains("recording=rec_bad dropped 4 non-monotonic"));
        }
    }
}
