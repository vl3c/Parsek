using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo CHAIN-HEAD-MERGE-LOSES-END-SNAPSHOT (filed from the PR #3047 review): the optimizer
    /// merge reads the absorbed recording's vessel snapshot from memory only and then deletes the
    /// absorbed recording's files. A committed chain tail whose in-memory snapshot the load-time
    /// crew auto-unreserve dropped (file intact), merged into a head whose own file the split or
    /// the chain head repair already deleted, left the merged recording with no end snapshot in
    /// memory or on disk. The pass now reads the absorbed snapshot back before the merge.
    /// </summary>
    [Collection("Sequential")]
    public class ChainHeadMergeEndSnapshotTests : IDisposable
    {
        private const string VesselName = "Mun 6 - Lander";
        private const uint SourcePid = 4200u;

        private readonly List<string> logLines = new List<string>();
        private readonly string saveRoot;
        private readonly GameScenes originalScene;
        private readonly bool priorStoreSuppress;

        public ChainHeadMergeEndSnapshotTests()
        {
            originalScene = HighLogic.LoadedScene;
            priorStoreSuppress = RecordingStore.SuppressLogging;
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            ParsekScenario.SetInstanceForTesting(null);
            RecordingSidecarStore.SkipSidecarCurrencyCheckForTesting = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            saveRoot = Path.Combine(Path.GetTempPath(), "parsek-merge-end-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(saveRoot);
            RecordingPaths.SaveRootOverrideForTesting = saveRoot;
        }

        public void Dispose()
        {
            HighLogic.LoadedScene = originalScene;
            RecordingPaths.SaveRootOverrideForTesting = null;
            RecordingSidecarStore.SkipSidecarCurrencyCheckForTesting = false;
            try
            {
                if (Directory.Exists(saveRoot))
                    Directory.Delete(saveRoot, true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            ParsekScenario.SetInstanceForTesting(null);
            RecordingStore.SuppressLogging = priorStoreSuppress;
            ParsekLog.SuppressLogging = true;
        }

        private static ConfigNode EndSnapshot()
        {
            var node = new ConfigNode("VESSEL");
            node.AddValue("name", VesselName);
            node.AddValue("sit", "LANDED");
            node.AddValue("persistentId", SourcePid.ToString());
            node.AddValue("endMarker", "lander-end-state");
            return node;
        }

        private static Recording TwoEnvironmentRecording(string id)
        {
            var rec = new Recording
            {
                RecordingId = id,
                RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion,
                RecordingSchemaGeneration = RecordingStore.CurrentRecordingSchemaGeneration,
                VesselName = VesselName,
                VesselPersistentId = SourcePid,
            };
            foreach (var p in new[] { (17000.0, 80000.0), (17029.0, 40000.0), (17030.0, 30000.0), (17060.0, 100.0) })
            {
                rec.Points.Add(new TrajectoryPoint
                {
                    ut = p.Item1,
                    altitude = p.Item2,
                    bodyName = "Kerbin",
                    rotation = new Quaternion(0, 0, 0, 1),
                    velocity = new Vector3(0, 100, 0),
                });
            }
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                startUT = 17000, endUT = 17030, frames = new List<TrajectoryPoint>(),
            });
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric,
                startUT = 17030, endUT = 17060, frames = new List<TrajectoryPoint>(),
            });
            rec.VesselSnapshot = EndSnapshot();
            return rec;
        }

        private static string VesselPath(string id)
        {
            return RecordingPaths.ResolveSaveScopedPath(RecordingPaths.BuildVesselSnapshotRelativePath(id));
        }

        private static Recording ColdLoad(Recording saved)
        {
            var sfs = new ConfigNode("RECORDING");
            RecordingTree.SaveRecordingInto(sfs, saved);
            var rec = new Recording();
            RecordingTree.LoadRecordingFrom(sfs, rec);
            Assert.True(RecordingSidecarStore.LoadRecordingFiles(rec),
                "cold load failed: " + (rec.SidecarLoadFailureReason ?? "<none>"));
            return rec;
        }

        private static Recording Saved(Recording rec)
        {
            Assert.True(RecordingSidecarStore.SaveRecordingFiles(rec, incrementEpoch: true));
            return rec;
        }

        /// <summary>
        /// The reviewed shape end to end through the real pass: a committed recording split by
        /// the optimizer (the head gives its snapshot away and the next sidecar write deletes
        /// the head file), the tail's in-memory snapshot dropped by the real load-time crew
        /// auto-unreserve (its file intact), the pair then merged by the pass. The merged
        /// recording must still end with the tail's snapshot, and so must the chain the same
        /// pass re-cuts, in memory and after a sidecar write and a cold load.
        /// </summary>
        [Fact]
        public void Pass_MergesTailWithDroppedSnapshotIntoHeadWithDeletedFile_KeepsTheEndSnapshot()
        {
            var rec = Saved(TwoEnvironmentRecording("mergeend0"));
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            var list = RecordingStore.CommittedRecordings;

            CommittedListOptimizer.RunOptimizationPass();
            Assert.Equal(2, list.Count);
            Recording head = list[0];
            Recording tail = list[1];
            Assert.Null(head.VesselSnapshot);
            Assert.NotNull(tail.VesselSnapshot);
            Saved(head);
            Saved(tail);
            Assert.False(File.Exists(VesselPath(head.RecordingId)));
            Assert.True(File.Exists(VesselPath(tail.RecordingId)));

            // A later cold load outside the Space Center: the tail is past its end, never
            // spawned, not in replay scope, so the crew pass drops its in-memory snapshot.
            HighLogic.LoadedScene = GameScenes.TRACKSTATION;
            ParsekScenario.OnLoadPhaseAutoUnreserveCrewPastEndUT(list, currentUT: 20000.0);
            Assert.Null(tail.VesselSnapshot);
            Assert.True(tail.VesselSpawned);
            Assert.True(File.Exists(VesselPath(tail.RecordingId)));

            // A pair the merge rules accept (same phase and body), as in
            // TombstoneReloadMigrationTests' merge-back cell.
            tail.SegmentPhase = head.SegmentPhase;
            tail.SegmentBodyName = head.SegmentBodyName;
            Assert.True(RecordingOptimizer.CanAutoMerge(head, tail));
            string absorbedId = tail.RecordingId;

            logLines.Clear();
            CommittedListOptimizer.RunOptimizationPass();

            Assert.Contains(logLines, l => l.Contains("Optimization pass: merged 1 segment pair(s)"));
            Assert.False(File.Exists(VesselPath(absorbedId)));

            // The same pass cut the merged recording again: the end snapshot sits on the
            // chain's last piece, read back from the absorbed file before it was deleted.
            Assert.Equal(2, list.Count);
            Recording endPiece = list[list.Count - 1];
            Assert.NotNull(endPiece.VesselSnapshot);
            Assert.Contains(logLines, l => l.Contains("[RecordingStore]")
                && l.Contains("'" + absorbedId + "'") && l.Contains("absorbed end snapshot=Hydrated"));
            Assert.Equal("lander-end-state", endPiece.VesselSnapshot.GetValue("endMarker"));
            foreach (Recording r in list)
                Saved(r);
            Recording reloaded = ColdLoad(endPiece);
            Assert.NotNull(reloaded.VesselSnapshot);
            Assert.Equal("lander-end-state", reloaded.VesselSnapshot.GetValue("endMarker"));
        }

        [Fact]
        public void Hydrate_DroppedSnapshotWithFile_ReadsItBack()
        {
            var absorbed = Saved(TwoEnvironmentRecording("mergeendhyd"));
            absorbed.VesselSnapshot = null;
            var target = new Recording { RecordingId = "mergeendtgt" };

            var outcome = CommittedListOptimizer.HydrateAbsorbedEndSnapshotForMerge(target, absorbed);

            Assert.Equal(CommittedListOptimizer.AbsorbedSnapshotHydration.Hydrated, outcome);
            Assert.NotNull(absorbed.VesselSnapshot);
            Assert.Equal("lander-end-state", absorbed.VesselSnapshot.GetValue("endMarker"));
            RecordingOptimizer.MergeInto(target, absorbed);
            Assert.NotNull(target.VesselSnapshot);
            Assert.False(target.VesselSnapshotGivenAway);
        }

        [Fact]
        public void Hydrate_GivenAwaySnapshot_NeverReadsTheStaleFile()
        {
            var absorbed = Saved(TwoEnvironmentRecording("mergeendgiven"));
            absorbed.VesselSnapshot = null;
            absorbed.VesselSnapshotGivenAway = true;
            var target = new Recording { RecordingId = "mergeendtgt2" };

            var outcome = CommittedListOptimizer.HydrateAbsorbedEndSnapshotForMerge(target, absorbed);

            Assert.Equal(CommittedListOptimizer.AbsorbedSnapshotHydration.GivenAway, outcome);
            Assert.Null(absorbed.VesselSnapshot);
            RecordingOptimizer.MergeInto(target, absorbed);
            Assert.Null(target.VesselSnapshot);
            Assert.True(target.VesselSnapshotGivenAway);
        }

        [Fact]
        public void Hydrate_NoFile_AndDebrisWithGhost_NeverTakesTheGhostSnapshot()
        {
            // The debris ghost-snapshot fallback is a spawn-time read; the merged recording
            // would persist it as a _vessel.craft, so the merge never takes it.
            var absorbed = new Recording
            {
                RecordingId = "mergeendnofile",
                IsDebris = true,
                GhostVisualSnapshot = EndSnapshot(),
                TerminalStateValue = TerminalState.Orbiting,
                TerminalOrbitBody = "Kerbin",
                TerminalOrbitSemiMajorAxis = 700000.0,
            };
            var target = new Recording { RecordingId = "mergeendtgt3" };

            var outcome = CommittedListOptimizer.HydrateAbsorbedEndSnapshotForMerge(target, absorbed);

            Assert.Equal(CommittedListOptimizer.AbsorbedSnapshotHydration.None, outcome);
            Assert.Null(absorbed.VesselSnapshot);
            Assert.Contains(logLines, l => l.Contains("absorbed end snapshot=None"));
        }

        [Fact]
        public void Hydrate_InMemorySnapshot_IsLeftAloneAndLogsNothing()
        {
            var absorbed = TwoEnvironmentRecording("mergeendmem");
            ConfigNode before = absorbed.VesselSnapshot;

            var outcome = CommittedListOptimizer.HydrateAbsorbedEndSnapshotForMerge(
                new Recording { RecordingId = "mergeendtgt4" }, absorbed);

            Assert.Equal(CommittedListOptimizer.AbsorbedSnapshotHydration.InMemory, outcome);
            Assert.Same(before, absorbed.VesselSnapshot);
            Assert.DoesNotContain(logLines, l => l.Contains("absorbed end snapshot="));
        }
    }
}
