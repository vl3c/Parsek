using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Both hydration repairs that copy a committed recording's data over a loaded one carry
    /// <c>VesselSnapshotGivenAway</c>, as <c>Recording.DeepClone</c> does (SCN-3 of
    /// PROJECT-REVIEW-2026-12-22). The flag says the end snapshot went to a later split piece, so the
    /// <c>_vessel.craft</c> on disk is stale; without it the next write would keep that file.
    /// </summary>
    [Collection("Sequential")]
    public class HydrationRepairGivenAwayFlagTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly string saveRoot;
        private readonly GameScenes originalScene;
        private readonly bool priorStoreSuppress;

        public HydrationRepairGivenAwayFlagTests()
        {
            originalScene = HighLogic.LoadedScene;
            priorStoreSuppress = RecordingStore.SuppressLogging;
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            RewindContext.ResetForTesting();
            ParsekScenario.SetInstanceForTesting(null);
            RecordingSidecarStore.SkipSidecarCurrencyCheckForTesting = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            HighLogic.LoadedScene = GameScenes.SPACECENTER;
            saveRoot = Path.Combine(Path.GetTempPath(), "parsek-givenaway-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(saveRoot);
            RecordingPaths.SaveRootOverrideForTesting = saveRoot;
        }

        public void Dispose()
        {
            HighLogic.LoadedScene = originalScene;
            RecordingPaths.SaveRootOverrideForTesting = null;
            try { Directory.Delete(saveRoot, true); } catch { }
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            RewindContext.ResetForTesting();
            ParsekScenario.SetInstanceForTesting(null);
            RecordingStore.SuppressLogging = priorStoreSuppress;
            ParsekLog.SuppressLogging = true;
        }

        private static Recording Rec(string id, string name, uint pid, int points = 4)
        {
            var rec = new Recording
            {
                RecordingId = id,
                RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion,
                RecordingSchemaGeneration = RecordingStore.CurrentRecordingSchemaGeneration,
                VesselName = name,
                VesselPersistentId = pid,
                TreeId = "tree_givenaway",
            };
            for (int i = 0; i < points; i++)
                rec.Points.Add(new TrajectoryPoint
                {
                    ut = 100.0 + 10 * i, altitude = 1000.0 * i, bodyName = "Kerbin",
                    rotation = new UnityEngine.Quaternion(0, 0, 0, 1),
                });
            rec.MarkFilesDirty();
            return rec;
        }

        // One flight: the rocket plus two pieces of debris.
        private static RecordingTree Flight(int rocketPoints = 4)
        {
            var tree = new RecordingTree
            {
                Id = "tree_givenaway", TreeName = "Mun Flight",
                RootRecordingId = "rec_rocket", ActiveRecordingId = "rec_rocket",
            };
            tree.AddOrReplaceRecording(Rec("rec_rocket", "Mun Rocket", 11u, rocketPoints));
            tree.AddOrReplaceRecording(Rec("rec_booster", "Booster Debris", 12u));
            tree.AddOrReplaceRecording(Rec("rec_fairing", "Fairing Debris", 13u));
            return tree;
        }

        // RestoreHydrationFailedRecordingsFromCommittedTree ->
        // RestoreCommittedSidecarPayloadIntoActiveTreeRecording.
        [Fact]
        public void RepairOfAFailedLoadFromTheCommittedCopy_CarriesTheGivenAwayFlag()
        {
            RecordingTree committed = Flight();
            committed.Recordings["rec_rocket"].VesselSnapshotGivenAway = true;
            RecordingStore.AddCommittedTreeForTesting(committed);

            RecordingTree active = Flight();
            active.ActiveRecordingId = "rec_booster";
            Recording target = active.Recordings["rec_rocket"];
            target.Points.Clear();
            target.SidecarLoadFailed = true;
            target.SidecarLoadFailureReason = "trajectory-missing";
            Assert.Equal(1, ParsekScenario.RestoreHydrationFailedRecordingsFromCommittedTree(active));

            Assert.True(target.VesselSnapshotGivenAway);
            Assert.Equal(4, target.Points.Count);
        }

        // Control: a committed copy that still owns its end snapshot repairs to "not given away".
        [Fact]
        public void RepairOfAFailedLoadFromTheCommittedCopy_KeepsAnOwnedSnapshotOwned()
        {
            RecordingStore.AddCommittedTreeForTesting(Flight());

            RecordingTree active = Flight();
            active.ActiveRecordingId = "rec_booster";
            Recording target = active.Recordings["rec_rocket"];
            target.Points.Clear();
            target.VesselSnapshotGivenAway = true;
            target.SidecarLoadFailed = true;
            target.SidecarLoadFailureReason = "trajectory-missing";
            Assert.Equal(1, ParsekScenario.RestoreHydrationFailedRecordingsFromCommittedTree(active));

            Assert.False(target.VesselSnapshotGivenAway);
        }

        // SpliceMissingCommittedRecordingsIntoLoadedTree -> RefreshLoadedRecordingFromCommittedSplit
        // -> CopyCommittedPayloadIntoLoadedRecording, in both its full and its
        // recorder-state-preserving mode.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void RefreshOfASplitRecordingFromTheCommittedCopy_CarriesTheGivenAwayFlag(bool targetIsActive)
        {
            // The committed rocket was cut by the optimizer: it has fewer points than the loaded
            // copy, and it handed its end snapshot to the later half.
            RecordingTree committed = Flight(rocketPoints: 2);
            committed.Recordings["rec_rocket"].VesselSnapshotGivenAway = true;
            RecordingStore.AddCommittedTreeForTesting(committed);

            RecordingTree loaded = Flight(rocketPoints: 4);
            Recording target = loaded.Recordings["rec_rocket"];
            Assert.False(target.VesselSnapshotGivenAway);

            ParsekScenario.SpliceMissingCommittedRecordingsIntoLoadedTree(
                loaded, activeRecordingId: targetIsActive ? "rec_rocket" : "rec_booster");

            Assert.Equal(2, target.Points.Count);
            Assert.True(target.VesselSnapshotGivenAway);
            Assert.Contains(logLines, l => l.Contains("[Scenario]")
                && l.Contains("SpliceMissingCommittedRecordings") && l.Contains("refreshedRecordings=1"));
        }
    }
}
