using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    [Collection("Sequential")]
    public class RewindTests : IDisposable
    {
        public RewindTests()
        {
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        [Fact]
        public void ResetAllPlaybackState_ResetsRecordings()
        {
            var rec = new Recording
            {
                VesselSpawned = true,
                SpawnAttempts = 3,
                SpawnedVesselPersistentId = 42,
                LastAppliedResourceIndex = 5,

                SceneExitSituation = 4
            };
            rec.Points.Add(new TrajectoryPoint { ut = 100 });
            rec.Points.Add(new TrajectoryPoint { ut = 200 });
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            var (recordingCount, treeCount) = RewindLauncher.ResetAllPlaybackState();

            Assert.Equal(1, recordingCount);
            Assert.Equal(1, treeCount);
            Assert.False(rec.VesselSpawned);
            Assert.Equal(0, rec.SpawnAttempts);
            Assert.Equal(0u, rec.SpawnedVesselPersistentId);
            Assert.Equal(-1, rec.LastAppliedResourceIndex);

            Assert.Equal(-1, rec.SceneExitSituation);
        }

        [Fact]
        public void CountFutureRecordings_CountsCorrectly()
        {
            var rec1 = new Recording();
            rec1.Points.Add(new TrajectoryPoint { ut = 100 });
            rec1.Points.Add(new TrajectoryPoint { ut = 200 });

            var rec2 = new Recording();
            rec2.Points.Add(new TrajectoryPoint { ut = 300 });
            rec2.Points.Add(new TrajectoryPoint { ut = 400 });

            var rec3 = new Recording();
            rec3.Points.Add(new TrajectoryPoint { ut = 500 });
            rec3.Points.Add(new TrajectoryPoint { ut = 600 });

            RecordingStore.AddRecordingWithTreeForTesting(rec1);
            RecordingStore.AddRecordingWithTreeForTesting(rec2);
            RecordingStore.AddRecordingWithTreeForTesting(rec3);

            Assert.Equal(2, RecordingStore.CountFutureRecordings(200));
            Assert.Equal(1, RecordingStore.CountFutureRecordings(400));
            Assert.Equal(0, RecordingStore.CountFutureRecordings(600));
            Assert.Equal(3, RecordingStore.CountFutureRecordings(0));
        }

        // catches: the rewind question promising "the later ones" when all that comes after the
        // launch are the flight's own stages and legs.
        [Fact]
        public void CountRecordingsWithLaterFlights_OwnPiecesAreNoLaterFlight()
        {
            Recording Row(string id, string treeId, double ut)
            {
                var rec = new Recording { RecordingId = id, TreeId = treeId };
                rec.Points.Add(new TrajectoryPoint { ut = ut });
                rec.Points.Add(new TrajectoryPoint { ut = ut + 40 });
                RecordingStore.AddCommittedInternal(rec);
                return rec;
            }
            Row("earlier", "t0", 50);
            Recording launch = Row("root", "t1", 100);
            Row("stage", "t1", 150);
            Assert.Equal(0, RecordingStore.CountRecordingsWithLaterFlights(launch));

            Row("next", "t2", 300);
            Assert.Equal(2, RecordingStore.CountRecordingsWithLaterFlights(launch));
        }

        [Fact]
        public void RewindFields_InRecording_DefaultToEmpty()
        {
            var rec = new Recording();
            Assert.Null(rec.RewindSaveFileName);
            Assert.Equal(0.0, rec.RewindReservedFunds);
            Assert.Equal(0.0, rec.RewindReservedScience);
            Assert.Equal(0f, rec.RewindReservedRep);
        }

        [Fact]
        public void ResetForTesting_ClearsRewindFlags()
        {
            RewindContext.BeginRewind(12345.0, new BudgetSummary
            {
                reservedFunds = 100, reservedScience = 10, reservedReputation = 5
            }, 0, 0, 0);

            RecordingStore.ResetForTesting();

            Assert.False(RewindContext.IsRewinding);
            Assert.Equal(0.0, RewindContext.RewindUT);
            Assert.Equal(0.0, RewindContext.RewindReserved.reservedFunds);
        }

        [Fact]
        public void ResetAllPlaybackState_KeepsRecordedRecoveredTerminalState_OnSpawnedRecording()
        {
            var rec = new Recording
            {
                VesselName = "TestVessel",
                VesselSpawned = true,
                SpawnedVesselPersistentId = 100,
                TerminalStateValue = TerminalState.Recovered
            };
            rec.Points.Add(new TrajectoryPoint { ut = 100 });
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            RewindLauncher.ResetAllPlaybackState();

            // A committed verdict is recorded content (REVERT-BLANKET-CLEARS-PRE-FLIGHT-TERMINAL,
            // ruling 2026-09-26): the spawn fields reset, the verdict stays.
            Assert.Equal(TerminalState.Recovered, rec.TerminalStateValue);
            Assert.False(rec.VesselSpawned);
        }

        [Fact]
        public void ResetAllPlaybackState_KeepsRecordedDestroyedTerminalState_OnSpawnedRecording()
        {
            var rec = new Recording
            {
                VesselName = "TestVessel",
                VesselSpawned = true,
                SpawnedVesselPersistentId = 200,
                TerminalStateValue = TerminalState.Destroyed
            };
            rec.Points.Add(new TrajectoryPoint { ut = 100 });
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            RewindLauncher.ResetAllPlaybackState();

            Assert.Equal(TerminalState.Destroyed, rec.TerminalStateValue);
            Assert.Equal(0u, rec.SpawnedVesselPersistentId);
        }

        [Fact]
        public void ResetAllPlaybackState_PreservesRecordingTimeTerminalState()
        {
            // Recording committed as ghost-only (destroyed during recording, never spawned)
            var rec = new Recording
            {
                VesselName = "TestVessel",
                VesselSpawned = false,
                TerminalStateValue = TerminalState.Destroyed
            };
            rec.Points.Add(new TrajectoryPoint { ut = 100 });
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            RewindLauncher.ResetAllPlaybackState();

            // Terminal state should persist — it was set during recording, not post-spawn
            Assert.Equal(TerminalState.Destroyed, rec.TerminalStateValue);
        }

        [Fact]
        public void ResetAllPlaybackState_PreservesSituationBasedTerminalState()
        {
            // Spawned recording with Landed terminal state (set at commit, not suppressing)
            var rec = new Recording
            {
                VesselName = "TestVessel",
                VesselSpawned = true,
                TerminalStateValue = TerminalState.Landed
            };
            rec.Points.Add(new TrajectoryPoint { ut = 100 });
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            RewindLauncher.ResetAllPlaybackState();

            // Every recorded verdict is preserved, situation-based ones included
            Assert.Equal(TerminalState.Landed, rec.TerminalStateValue);
        }

        [Fact]
        public void CollectSpawnedVesselInfo_NoSpawnedRecordings_ReturnsEmpty()
        {
            var rec = new Recording { VesselName = "Rocket", SpawnedVesselPersistentId = 0 };
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            var (pids, names) = RewindLauncher.CollectSpawnedVesselInfo();

            Assert.Empty(pids);
            Assert.Empty(names);
        }

        [Fact]
        public void CollectSpawnedVesselInfo_ReturnsNonZeroPidsAndNames()
        {
            RecordingStore.AddRecordingWithTreeForTesting(new Recording
                { VesselName = "Rocket", SpawnedVesselPersistentId = 42 });
            RecordingStore.AddRecordingWithTreeForTesting(new Recording
                { VesselName = "Shuttle", SpawnedVesselPersistentId = 99 });

            var (pids, names) = RewindLauncher.CollectSpawnedVesselInfo();

            Assert.Equal(2, pids.Count);
            Assert.Contains(42u, pids);
            Assert.Contains(99u, pids);
            Assert.Equal(2, names.Count);
            Assert.Contains("Rocket", names);
            Assert.Contains("Shuttle", names);
        }

        [Fact]
        public void CollectSpawnedVesselInfo_SkipsZeroPids()
        {
            RecordingStore.AddRecordingWithTreeForTesting(new Recording
                { VesselName = "Rocket", SpawnedVesselPersistentId = 42 });
            RecordingStore.AddRecordingWithTreeForTesting(new Recording
                { VesselName = "Shuttle", SpawnedVesselPersistentId = 0 });

            var (pids, names) = RewindLauncher.CollectSpawnedVesselInfo();

            Assert.Single(pids);
            Assert.Contains(42u, pids);
            Assert.Single(names);
            Assert.Contains("Rocket", names);
        }

        [Fact]
        public void CollectSpawnedVesselInfo_DeduplicatesSameName()
        {
            RecordingStore.AddRecordingWithTreeForTesting(new Recording
                { VesselName = "Rocket", SpawnedVesselPersistentId = 42 });
            RecordingStore.AddRecordingWithTreeForTesting(new Recording
                { VesselName = "Rocket", SpawnedVesselPersistentId = 99 });

            var (pids, names) = RewindLauncher.CollectSpawnedVesselInfo();

            Assert.Equal(2, pids.Count);
            Assert.Single(names); // "Rocket" deduplicated
        }
    }
}
