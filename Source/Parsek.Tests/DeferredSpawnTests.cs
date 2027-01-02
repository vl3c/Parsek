using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    [Collection("Sequential")]
    public class DeferredSpawnTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public DeferredSpawnTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            RecordingStore.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            RewindContext.ResetForTesting();
            ParsekScenario.SetInstanceForTesting(null);
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            RewindContext.ResetForTesting();
            ParsekScenario.SetInstanceForTesting(null);
        }

        #region ShouldFlushDeferredSpawns

        [Fact]
        public void ShouldFlush_PendingAndWarpInactive_ReturnsTrue()
        {
            Assert.True(GhostPlaybackLogic.ShouldFlushDeferredSpawns(3, false));
        }

        [Fact]
        public void ShouldFlush_PendingAndWarpActive_ReturnsFalse()
        {
            Assert.False(GhostPlaybackLogic.ShouldFlushDeferredSpawns(3, true));
        }

        [Fact]
        public void ShouldFlush_EmptyAndWarpInactive_ReturnsFalse()
        {
            Assert.False(GhostPlaybackLogic.ShouldFlushDeferredSpawns(0, false));
        }

        [Fact]
        public void ShouldFlush_EmptyAndWarpActive_ReturnsFalse()
        {
            Assert.False(GhostPlaybackLogic.ShouldFlushDeferredSpawns(0, true));
        }

        #endregion

        #region ShouldSkipDeferredSpawn

        [Fact]
        public void ShouldSkip_AlreadySpawned_ReturnsTrue()
        {
            Assert.True(GhostPlaybackLogic.ShouldSkipDeferredSpawn(true, true));
        }

        [Fact]
        public void ShouldSkip_NoSnapshot_ReturnsTrue()
        {
            Assert.True(GhostPlaybackLogic.ShouldSkipDeferredSpawn(false, false));
        }

        [Fact]
        public void ShouldSkip_SpawnedAndNoSnapshot_ReturnsTrue()
        {
            Assert.True(GhostPlaybackLogic.ShouldSkipDeferredSpawn(true, false));
        }

        [Fact]
        public void ShouldSkip_NotSpawnedWithSnapshot_ReturnsFalse()
        {
            Assert.False(GhostPlaybackLogic.ShouldSkipDeferredSpawn(false, true));
        }

        #endregion

        #region ShouldRestoreWatchMode

        [Fact]
        public void ShouldRestoreWatch_MatchingIdWithPid_ReturnsTrue()
        {
            Assert.True(GhostPlaybackLogic.ShouldRestoreWatchMode("rec-123", "rec-123", 42000));
        }

        [Fact]
        public void ShouldRestoreWatch_MatchingIdZeroPid_ReturnsFalse()
        {
            Assert.False(GhostPlaybackLogic.ShouldRestoreWatchMode("rec-123", "rec-123", 0));
        }

        [Fact]
        public void ShouldRestoreWatch_DifferentId_ReturnsFalse()
        {
            Assert.False(GhostPlaybackLogic.ShouldRestoreWatchMode("rec-123", "rec-456", 42000));
        }

        [Fact]
        public void ShouldRestoreWatch_NullPendingId_ReturnsFalse()
        {
            Assert.False(GhostPlaybackLogic.ShouldRestoreWatchMode(null, "rec-123", 42000));
        }

        [Fact]
        public void ShouldRestoreWatch_BothNull_ReturnsFalse()
        {
            // null == null is true in C#, but pid must be non-zero
            Assert.False(GhostPlaybackLogic.ShouldRestoreWatchMode(null, null, 0));
        }

        [Fact]
        public void ShouldRestoreWatch_BothNullWithPid_ReturnsFalse()
        {
            // Defensive: null pendingWatchId means no watch was active
            Assert.False(GhostPlaybackLogic.ShouldRestoreWatchMode(null, null, 42000));
        }

        [Fact]
        public void SpawnFlagVesselsUpToUT_SkipsExistingFlags_AndStopsAtFutureBoundary()
        {
            var rec = new Recording
            {
                RecordingId = "rec-flags",
                VesselName = "Flag Carrier",
                FlagEvents = new List<FlagEvent>
                {
                    new FlagEvent { ut = 100.0, flagSiteName = "existing" },
                    new FlagEvent { ut = 110.0, flagSiteName = "missing" },
                    new FlagEvent { ut = 130.0, flagSiteName = "future" }
                }
            };
            var spawnedFlags = new List<string>();

            GhostPlaybackLogic.SetFlagExistsOverrideForTesting(evt => evt.flagSiteName == "existing");
            GhostPlaybackLogic.SetSpawnFlagOverrideForTesting(evt =>
            {
                spawnedFlags.Add(evt.flagSiteName);
                return true;
            });

            var result = GhostPlaybackLogic.SpawnFlagVesselsUpToUT(rec, 120.0);

            Assert.Equal(2, result.eligibleCount);
            Assert.Equal(1, result.spawnedCount);
            Assert.Equal(1, result.alreadyPresentCount);
            Assert.Equal(0, result.failedCount);
            Assert.Equal(new[] { "missing" }, spawnedFlags);
        }

        [Fact]
        public void FlushDeferredSpawns_SpawnsEligibleFlagEvents_ForSpawnedRecording()
        {
            var rec = new Recording
            {
                RecordingId = "rec-deferred-flags",
                VesselName = "Bob Kerman",
                VesselSnapshot = new ConfigNode("VESSEL"),
                FlagEvents = new List<FlagEvent>
                {
                    new FlagEvent { ut = 119.0, flagSiteName = "a" },
                    new FlagEvent { ut = 130.0, flagSiteName = "future" }
                }
            };
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            var flushedFlags = new List<string>();
            GhostPlaybackLogic.SetFlagExistsOverrideForTesting(_ => false);
            GhostPlaybackLogic.SetSpawnFlagOverrideForTesting(evt =>
            {
                flushedFlags.Add(evt.flagSiteName);
                return true;
            });

            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            var engine = new GhostPlaybackEngine(null);
            var policy = new ParsekPlaybackPolicy(engine, host)
            {
                IsWarpActiveOverrideForTesting = () => false,
                CurrentUTOverrideForTesting = () => 120.0,
                SpawnVesselOrChainTipOverrideForTesting = (recording, index) =>
                {
                    recording.VesselSpawned = true;
                    recording.SpawnedVesselPersistentId = 4242;
                }
            };
            policy.pendingSpawnRecordingIds.Add(rec.RecordingId);

            policy.FlushDeferredSpawns();

            Assert.Equal(new[] { "a" }, flushedFlags);
            Assert.DoesNotContain(rec.RecordingId, policy.pendingSpawnRecordingIds);
            Assert.Contains(logLines, line =>
                line.Contains("[Policy]") &&
                line.Contains("Deferred flag flush") &&
                line.Contains("Bob Kerman") &&
                line.Contains("spawned 1/1 flag(s)") &&
                line.Contains("failed=0"));
        }

        [Fact]
        public void FlushDeferredSpawns_FailedFlagReplay_StaysQueuedUntilRetrySucceeds()
        {
            var rec = new Recording
            {
                RecordingId = "rec-deferred-flags-retry",
                VesselName = "Retry Kerbal",
                VesselSnapshot = new ConfigNode("VESSEL"),
                FlagEvents = new List<FlagEvent>
                {
                    new FlagEvent { ut = 119.0, flagSiteName = "retry-flag" }
                }
            };
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            int spawnAttempts = 0;
            GhostPlaybackLogic.SetFlagExistsOverrideForTesting(_ => false);
            GhostPlaybackLogic.SetSpawnFlagOverrideForTesting(evt =>
            {
                spawnAttempts++;
                return spawnAttempts >= 4;
            });

            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            var engine = new GhostPlaybackEngine(null);
            var policy = new ParsekPlaybackPolicy(engine, host)
            {
                IsWarpActiveOverrideForTesting = () => false,
                CurrentUTOverrideForTesting = () => 120.0,
                SpawnVesselOrChainTipOverrideForTesting = (recording, index) =>
                {
                    recording.VesselSpawned = true;
                    recording.SpawnedVesselPersistentId = 5150;
                }
            };
            policy.pendingSpawnRecordingIds.Add(rec.RecordingId);

            policy.FlushDeferredSpawns();
            Assert.Contains(rec.RecordingId, policy.pendingFlagReplayRecordingIds);
            Assert.DoesNotContain(rec.RecordingId, policy.pendingSpawnRecordingIds);
            Assert.DoesNotContain(logLines, line => line.Contains("Deferred flag replay still failing"));

            policy.FlushDeferredSpawns();
            Assert.Contains(rec.RecordingId, policy.pendingFlagReplayRecordingIds);

            policy.FlushDeferredSpawns();
            Assert.Contains(rec.RecordingId, policy.pendingFlagReplayRecordingIds);
            Assert.Contains(logLines, line =>
                line.Contains("[Policy]") &&
                line.Contains("Deferred flag replay still failing after 3 flush attempt(s)") &&
                line.Contains("Retry Kerbal"));

            policy.FlushDeferredSpawns();
            Assert.DoesNotContain(rec.RecordingId, policy.pendingFlagReplayRecordingIds);
            Assert.Equal(4, spawnAttempts);
        }

        [Fact]
        public void FlushDeferredSpawns_SpawnsQueuedSplashedSurvivorAfterWarpEnds()
        {
            var rec = new Recording
            {
                RecordingId = "rec-splashed-after-warp",
                VesselName = "Returned Capsule",
                VesselSnapshot = new ConfigNode("VESSEL"),
                TerminalStateValue = TerminalState.Splashed
            };
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            int spawnCalls = 0;
            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            var engine = new GhostPlaybackEngine(null);
            var policy = new ParsekPlaybackPolicy(engine, host)
            {
                IsWarpActiveOverrideForTesting = () => false,
                CurrentUTOverrideForTesting = () => 200.0,
                SpawnVesselOrChainTipOverrideForTesting = (recording, index) =>
                {
                    spawnCalls++;
                    recording.VesselSpawned = true;
                    recording.SpawnedVesselPersistentId = 9898;
                }
            };
            policy.pendingSpawnRecordingIds.Add(rec.RecordingId);

            policy.FlushDeferredSpawns();

            Assert.Equal(1, spawnCalls);
            Assert.True(rec.VesselSpawned);
            Assert.DoesNotContain(rec.RecordingId, policy.pendingSpawnRecordingIds);
            Assert.Contains(logLines, line =>
                line.Contains("[Policy]")
                && line.Contains("Deferred spawn executing")
                && line.Contains("Returned Capsule"));
        }

        [Fact]
        public void FlushDeferredSpawns_WatchedRecordingSpawnedByHeldRetryDuringWarp_StillFollowsSpawnedVessel()
        {
            // Watched landed ghost ends under warp: watch exits and the spawn is deferred,
            // but the held-ghost retry materializes the vessel before warp ends. The flush
            // at warp end must still hand the camera to the spawned vessel.
            var rec = new Recording
            {
                RecordingId = "rec-watched-spawned-during-warp",
                VesselName = "Mining Rover RC",
                VesselSnapshot = new ConfigNode("VESSEL"),
                TerminalStateValue = TerminalState.Landed,
                VesselSpawned = true,
                SpawnedVesselPersistentId = 110406740
            };
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            int spawnCalls = 0;
            var activated = new List<uint>();
            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            var engine = new GhostPlaybackEngine(null);
            var policy = new ParsekPlaybackPolicy(engine, host)
            {
                IsWarpActiveOverrideForTesting = () => false,
                CurrentUTOverrideForTesting = () => 200.0,
                SpawnVesselOrChainTipOverrideForTesting = (recording, index) => spawnCalls++,
                DeferredActivateVesselOverrideForTesting = pid => activated.Add(pid)
            };
            policy.pendingSpawnRecordingIds.Add(rec.RecordingId);
            policy.pendingWatchRecordingId = rec.RecordingId;

            policy.FlushDeferredSpawns();

            Assert.Equal(0, spawnCalls);
            Assert.Equal(new List<uint> { 110406740u }, activated);
            Assert.DoesNotContain(rec.RecordingId, policy.pendingSpawnRecordingIds);
            Assert.Null(policy.pendingWatchRecordingId);
            Assert.Contains(logLines, line =>
                line.Contains("[Policy]")
                && line.Contains("Deferred watch: the watched ghost spawned pid=110406740")
                && line.Contains("spawned by held-ghost retry during warp"));
        }

        [Fact]
        public void FlushDeferredSpawns_UnwatchedRecordingSpawnedDuringWarp_DoesNotActivate()
        {
            var rec = new Recording
            {
                RecordingId = "rec-unwatched-spawned-during-warp",
                VesselName = "Other Rover",
                VesselSnapshot = new ConfigNode("VESSEL"),
                TerminalStateValue = TerminalState.Landed,
                VesselSpawned = true,
                SpawnedVesselPersistentId = 4242
            };
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            var activated = new List<uint>();
            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            var engine = new GhostPlaybackEngine(null);
            var policy = new ParsekPlaybackPolicy(engine, host)
            {
                IsWarpActiveOverrideForTesting = () => false,
                CurrentUTOverrideForTesting = () => 200.0,
                SpawnVesselOrChainTipOverrideForTesting = (recording, index) => { },
                DeferredActivateVesselOverrideForTesting = pid => activated.Add(pid)
            };
            policy.pendingSpawnRecordingIds.Add(rec.RecordingId);
            policy.pendingWatchRecordingId = "some-other-recording";

            policy.FlushDeferredSpawns();

            Assert.Empty(activated);
            Assert.DoesNotContain(rec.RecordingId, policy.pendingSpawnRecordingIds);
        }

        [Fact]
        public void FlushDeferredSpawns_TerminalSafetyDeferred_KeepsPendingWithoutSpawn()
        {
            var rec = new Recording
            {
                RecordingId = "rec-terminal-deferred",
                VesselName = "Unsafe Terminal Probe",
                VesselSnapshot = new ConfigNode("VESSEL"),
                TerminalStateValue = TerminalState.Orbiting,
                TerminalOrbitBody = "Kerbin",
                TerminalOrbitSemiMajorAxis = 700000.0,
                TerminalSpawnSafetyDeferred = true,
                TerminalSpawnNextAttemptUT = 1000.0,
                TerminalSpawnSafetyReasonCode = TerminalOrbitSpawnSafety.ReasonCurrentAltitudeBelowSafeAltitude
            };
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            int spawnCalls = 0;
            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            var engine = new GhostPlaybackEngine(null);
            var policy = new ParsekPlaybackPolicy(engine, host)
            {
                IsWarpActiveOverrideForTesting = () => false,
                CurrentUTOverrideForTesting = () => 500.0,
                SpawnVesselOrChainTipOverrideForTesting = (recording, index) => spawnCalls++
            };
            policy.pendingSpawnRecordingIds.Add(rec.RecordingId);

            policy.FlushDeferredSpawns();

            Assert.Equal(0, spawnCalls);
            Assert.False(rec.VesselSpawned);
            Assert.Contains(rec.RecordingId, policy.pendingSpawnRecordingIds);
        }

        [Fact]
        public void RetryHeldGhostSpawns_TerminalSafetyDeferredBeforeNextUt_DoesNotRetryOrDestroy()
        {
            var rec = new Recording
            {
                RecordingId = "rec-held-terminal-deferred",
                VesselName = "Held Unsafe Probe",
                VesselSnapshot = new ConfigNode("VESSEL"),
                TerminalStateValue = TerminalState.Orbiting,
                TerminalOrbitBody = "Kerbin",
                TerminalOrbitSemiMajorAxis = 700000.0,
                TerminalSpawnSafetyDeferred = true,
                TerminalSpawnNextAttemptUT = 1000.0,
                TerminalSpawnSafetyReasonCode = TerminalOrbitSpawnSafety.ReasonCurrentAltitudeBelowSafeAltitude
            };
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            float now = 20f;
            int spawnCalls = 0;
            int destroyCalls = 0;
            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            var engine = new GhostPlaybackEngine(null);
            var policy = new ParsekPlaybackPolicy(engine, host)
            {
                CurrentRealTimeOverrideForTesting = () => now,
                CurrentUTOverrideForTesting = () => 500.0,
                SpawnVesselOrChainTipOverrideForTesting = (recording, index) => spawnCalls++,
                DestroyGhostOverrideForTesting = (index, reason) => destroyCalls++
            };
            policy.heldGhosts[0] = new HeldGhostInfo
            {
                holdStartTime = 0f,
                lastRetryTime = -100f,
                recordingId = rec.RecordingId,
                vesselName = rec.VesselName
            };

            policy.RetryHeldGhostSpawns();
            now = 21f;
            policy.RetryHeldGhostSpawns();

            Assert.Equal(0, spawnCalls);
            Assert.Equal(0, destroyCalls);
            Assert.True(policy.heldGhosts.ContainsKey(0));
        }

        [Fact]
        public void ShouldRetainMapPresenceForTerminalRealSpawn_PendingOrDeferred_ReturnsTrue()
        {
            var rec = new Recording
            {
                RecordingId = "rec-map-retained",
                VesselName = "Map Probe",
                VesselSnapshot = new ConfigNode("VESSEL"),
                TerminalStateValue = TerminalState.Orbiting,
                TerminalOrbitBody = "Kerbin",
                TerminalOrbitSemiMajorAxis = 700000.0
            };
            rec.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 100.0,
                endUT = 200.0,
                bodyName = "Kerbin",
                semiMajorAxis = 700000.0,
                eccentricity = 0.0
            });

            Assert.True(ParsekPlaybackPolicy.ShouldRetainMapPresenceForTerminalRealSpawn(
                rec,
                hasFutureSegment: false));

            rec.VesselSpawned = true;
            Assert.False(ParsekPlaybackPolicy.ShouldRetainMapPresenceForTerminalRealSpawn(
                rec,
                hasFutureSegment: false));
        }

        [Fact]
        public void FlushDeferredSpawns_PurgesSupersededRelationQueues()
        {
            var oldRec = new Recording
            {
                RecordingId = "rec-old-superseded",
                VesselName = "Old Booster",
                VesselSnapshot = new ConfigNode("VESSEL")
            };
            var newRec = new Recording
            {
                RecordingId = "rec-new-superseding",
                VesselName = "New Booster"
            };
            RecordingStore.AddRecordingWithTreeForTesting(oldRec);
            RecordingStore.AddRecordingWithTreeForTesting(newRec);
            var scenario = new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation>
                {
                    new RecordingSupersedeRelation
                    {
                        RelationId = "rsr_deferred",
                        OldRecordingId = oldRec.RecordingId,
                        NewRecordingId = newRec.RecordingId
                    }
                }
            };
            ParsekScenario.SetInstanceForTesting(scenario);
            try
            {
                int spawnCalls = 0;
                var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
                var engine = new GhostPlaybackEngine(null);
                var policy = new ParsekPlaybackPolicy(engine, host)
                {
                    IsWarpActiveOverrideForTesting = () => false,
                    CurrentUTOverrideForTesting = () => 200.0,
                    SpawnVesselOrChainTipOverrideForTesting = (recording, index) => spawnCalls++
                };
                policy.pendingSpawnRecordingIds.Add(oldRec.RecordingId);
                policy.pendingFlagReplayRecordingIds.Add(oldRec.RecordingId);
                policy.pendingWatchRecordingId = oldRec.RecordingId;

                policy.FlushDeferredSpawns();

                Assert.Equal(0, spawnCalls);
                Assert.Empty(policy.pendingSpawnRecordingIds);
                Assert.Empty(policy.pendingFlagReplayRecordingIds);
                Assert.Null(policy.pendingWatchRecordingId);
                Assert.Contains(logLines, line =>
                    line.Contains("[Policy]")
                    && line.Contains("Purged 1 deferred spawn/flag replay id(s)")
                    && line.Contains("clearedWatch=True"));
            }
            finally
            {
                ParsekScenario.SetInstanceForTesting(null);
            }
        }

        [Fact]
        public void FlushDeferredSpawns_PurgesRewindRetiredQueues()
        {
            var retired = new Recording
            {
                RecordingId = "rec-retired-fork",
                VesselName = "Retired Fork",
                VesselSnapshot = new ConfigNode("VESSEL")
            };
            var restored = new Recording
            {
                RecordingId = "rec-restored-origin",
                VesselName = "Restored Origin"
            };
            RecordingStore.AddRecordingWithTreeForTesting(retired);
            RecordingStore.AddRecordingWithTreeForTesting(restored);
            var scenario = new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation>(),
                RecordingRewindRetirements = new List<RecordingRewindRetirement>
                {
                    new RecordingRewindRetirement
                    {
                        RetirementId = "rrt_deferred",
                        RecordingId = retired.RecordingId,
                        RestoredRecordingId = restored.RecordingId,
                        Reason = RecordingRewindRetirement.DefaultReason
                    }
                }
            };
            ParsekScenario.SetInstanceForTesting(scenario);
            try
            {
                int spawnCalls = 0;
                var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
                var engine = new GhostPlaybackEngine(null);
                var policy = new ParsekPlaybackPolicy(engine, host)
                {
                    IsWarpActiveOverrideForTesting = () => false,
                    CurrentUTOverrideForTesting = () => 200.0,
                    SpawnVesselOrChainTipOverrideForTesting = (recording, index) => spawnCalls++
                };
                policy.pendingSpawnRecordingIds.Add(retired.RecordingId);
                policy.pendingFlagReplayRecordingIds.Add(retired.RecordingId);
                policy.pendingWatchRecordingId = retired.RecordingId;

                policy.FlushDeferredSpawns();

                Assert.Equal(0, spawnCalls);
                Assert.Empty(policy.pendingSpawnRecordingIds);
                Assert.Empty(policy.pendingFlagReplayRecordingIds);
                Assert.Null(policy.pendingWatchRecordingId);
                Assert.Contains(logLines, line =>
                    line.Contains("[Policy]")
                    && line.Contains("timelineInactive")
                    && line.Contains("clearedWatch=True"));
            }
            finally
            {
                ParsekScenario.SetInstanceForTesting(null);
            }
        }

        [Fact]
        public void RetryHeldGhostSpawns_ReleasesSupersededRelationWithoutRetry()
        {
            var oldRec = new Recording
            {
                RecordingId = "rec-held-old",
                VesselName = "Held Old Booster",
                VesselSnapshot = new ConfigNode("VESSEL")
            };
            var newRec = new Recording
            {
                RecordingId = "rec-held-new",
                VesselName = "Held New Booster"
            };
            RecordingStore.AddRecordingWithTreeForTesting(oldRec);
            RecordingStore.AddRecordingWithTreeForTesting(newRec);

            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            var engine = new GhostPlaybackEngine(null);
            int spawnCalls = 0;
            int destroyCalls = 0;
            string destroyReason = null;
            var policy = new ParsekPlaybackPolicy(engine, host)
            {
                CurrentRealTimeOverrideForTesting = () => 1f,
                TimelineInactiveIdsOverrideForTesting = committed =>
                    new Dictionary<string, TimelineInactiveReason>
                    {
                        { oldRec.RecordingId, TimelineInactiveReason.SupersededByRelation }
                    },
                SpawnVesselOrChainTipOverrideForTesting = (recording, index) => spawnCalls++,
                DestroyGhostOverrideForTesting = (index, reason) =>
                {
                    destroyCalls++;
                    destroyReason = reason;
                }
            };
            policy.heldGhosts[0] = new HeldGhostInfo
            {
                holdStartTime = 0f,
                lastRetryTime = -100f,
                recordingId = oldRec.RecordingId,
                vesselName = oldRec.VesselName
            };

            using (ParsekLog.SuppressScope())
            {
                policy.RetryHeldGhostSpawns();
            }

            Assert.Equal(0, spawnCalls);
            Assert.Equal(1, destroyCalls);
            Assert.Equal("held-superseded-by-relation", destroyReason);
            Assert.Empty(policy.heldGhosts);
            Assert.False(oldRec.VesselSpawned);
            Assert.Equal(0u, oldRec.SpawnedVesselPersistentId);
        }

        [Fact]
        public void RetryHeldGhostSpawns_ReleasesRewindRetiredWithoutRetry()
        {
            var retired = new Recording
            {
                RecordingId = "rec-held-retired",
                VesselName = "Held Retired Booster",
                VesselSnapshot = new ConfigNode("VESSEL")
            };
            var restored = new Recording
            {
                RecordingId = "rec-held-restored",
                VesselName = "Held Restored Booster"
            };
            RecordingStore.AddRecordingWithTreeForTesting(retired);
            RecordingStore.AddRecordingWithTreeForTesting(restored);
            ParsekScenario.SetInstanceForTesting(new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation>(),
                RecordingRewindRetirements = new List<RecordingRewindRetirement>
                {
                    new RecordingRewindRetirement
                    {
                        RetirementId = "rrt_held",
                        RecordingId = retired.RecordingId,
                        RestoredRecordingId = restored.RecordingId,
                        Reason = RecordingRewindRetirement.DefaultReason
                    }
                }
            });

            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            var engine = new GhostPlaybackEngine(null);
            int spawnCalls = 0;
            int destroyCalls = 0;
            string destroyReason = null;
            var policy = new ParsekPlaybackPolicy(engine, host)
            {
                CurrentRealTimeOverrideForTesting = () => 1f,
                SpawnVesselOrChainTipOverrideForTesting = (recording, index) => spawnCalls++,
                DestroyGhostOverrideForTesting = (index, reason) =>
                {
                    destroyCalls++;
                    destroyReason = reason;
                }
            };
            policy.heldGhosts[0] = new HeldGhostInfo
            {
                holdStartTime = 0f,
                lastRetryTime = -100f,
                recordingId = retired.RecordingId,
                vesselName = retired.VesselName
            };

            using (ParsekLog.SuppressScope())
            {
                policy.RetryHeldGhostSpawns();
            }

            Assert.Equal(0, spawnCalls);
            Assert.Equal(1, destroyCalls);
            Assert.Equal("held-rewind-retired", destroyReason);
            Assert.Empty(policy.heldGhosts);
            Assert.False(retired.VesselSpawned);
            Assert.Equal(0u, retired.SpawnedVesselPersistentId);
        }

        [Fact]
        public void HandleAllGhostsDestroying_ClearsPendingFlagReplayQueue()
        {
            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            var engine = new GhostPlaybackEngine(null);
            var policy = new ParsekPlaybackPolicy(engine, host);
            policy.pendingSpawnRecordingIds.Add("spawn");
            policy.pendingFlagReplayRecordingIds.Add("flag");

            var method = typeof(ParsekPlaybackPolicy).GetMethod(
                "HandleAllGhostsDestroying",
                BindingFlags.Instance | BindingFlags.NonPublic);

            Assert.NotNull(method);
            method.Invoke(policy, null);

            Assert.Empty(policy.pendingSpawnRecordingIds);
            Assert.Empty(policy.pendingFlagReplayRecordingIds);
        }

        #endregion

        #region ShouldCheckForSpawnDeath

        [Fact]
        public void ShouldCheckForSpawnDeath_SpawnedWithPid_ReturnsTrue()
        {
            Assert.True(GhostPlaybackLogic.ShouldCheckForSpawnDeath(true, 42000, false));
        }

        [Fact]
        public void ShouldCheckForSpawnDeath_NotSpawned_ReturnsFalse()
        {
            Assert.False(GhostPlaybackLogic.ShouldCheckForSpawnDeath(false, 42000, false));
        }

        [Fact]
        public void ShouldCheckForSpawnDeath_ZeroPid_ReturnsFalse()
        {
            Assert.False(GhostPlaybackLogic.ShouldCheckForSpawnDeath(true, 0, false));
        }

        [Fact]
        public void ShouldCheckForSpawnDeath_Abandoned_ReturnsFalse()
        {
            Assert.False(GhostPlaybackLogic.ShouldCheckForSpawnDeath(true, 42000, true));
        }

        [Fact]
        public void ShouldCheckForSpawnDeath_NotSpawnedZeroPidAbandoned_ReturnsFalse()
        {
            Assert.False(GhostPlaybackLogic.ShouldCheckForSpawnDeath(false, 0, true));
        }

        #endregion

        #region RunSpawnDeathChecks — re-fly session guard

        /// <summary>
        /// Regression: <see cref="PostLoadStripper.Strip"/> kills sibling
        /// vessels at re-fly invocation as part of the §6.4 setup. Without a
        /// session guard, <see cref="ParsekPlaybackPolicy.RunSpawnDeathChecks"/>
        /// interpreted those kills as "spawned vessel died, please re-spawn"
        /// and reset <see cref="Recording.VesselSpawned"/> to false — arming a
        /// duplicate materialization of the upper stage right next to the
        /// player's re-fly vessel (10:47 playtest, recording 307dc35b).
        /// </summary>
        [Fact]
        public void RunSpawnDeathChecks_SkippedWhileReFlySessionMarkerActive()
        {
            const uint kStrippedPid = 2708531065u; // matches the playtest
            var rec = new Recording
            {
                RecordingId = "rec-policy-marker-skip",
                VesselName = "Kerbal X",
                VesselSpawned = true,
                SpawnedVesselPersistentId = kStrippedPid,
                SpawnAbandoned = false,
                SpawnDeathCount = 0,
            };
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            var scenario = new ParsekScenario
            {
                ActiveReFlySessionMarker = new ReFlySessionMarker
                {
                    SessionId = "sess_test_marker_skip",
                    OriginChildRecordingId = rec.RecordingId,
                    ActiveReFlyRecordingId = rec.RecordingId,
                    RewindPointId = "rp_test",
                    TreeId = rec.TreeId,
                },
            };
            ParsekScenario.SetInstanceForTesting(scenario);
            try
            {
                var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
                var engine = new GhostPlaybackEngine(null);
                var policy = new ParsekPlaybackPolicy(engine, host);

                policy.RunSpawnDeathChecks();

                // Spawn-tracking state untouched: the recording must not get
                // VesselSpawned cleared, otherwise the next spawn-evaluation
                // pass would arm a duplicate materialization.
                Assert.True(rec.VesselSpawned);
                Assert.Equal(kStrippedPid, rec.SpawnedVesselPersistentId);
                Assert.Equal(0, rec.SpawnDeathCount);
                Assert.False(rec.SpawnAbandoned);
                Assert.Contains(logLines, l =>
                    l.Contains("[Policy]")
                    && l.Contains("RunSpawnDeathChecks: skipped during active re-fly session")
                    && l.Contains("sess_test_marker_skip"));
            }
            finally
            {
                ParsekScenario.SetInstanceForTesting(null);
            }
        }

        /// <summary>
        /// Discriminator: when no re-fly session is active, the spawn-death
        /// path runs normally. Without this assertion the previous test could
        /// trivially pass by no-op'ing the whole method.
        /// </summary>
        [Fact]
        public void RunSpawnDeathChecks_RunsWhenNoReFlySession()
        {
            var rec = new Recording
            {
                RecordingId = "rec-policy-no-marker",
                VesselName = "Healthy Spawned",
                VesselSpawned = true,
                SpawnedVesselPersistentId = 99999u,
                SpawnAbandoned = false,
                SpawnDeathCount = 0,
            };
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            var scenario = new ParsekScenario { ActiveReFlySessionMarker = null };
            ParsekScenario.SetInstanceForTesting(scenario);
            try
            {
                var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
                var engine = new GhostPlaybackEngine(null);
                var policy = new ParsekPlaybackPolicy(engine, host);

                // No "skipped during active re-fly session" log. The vessel
                // also looks "dead" to FindVesselByPid (no FlightGlobals in a
                // unit test), so the death path runs and resets state.
                policy.RunSpawnDeathChecks();

                Assert.False(rec.VesselSpawned);
                Assert.Equal(0u, rec.SpawnedVesselPersistentId);
                Assert.Equal(1, rec.SpawnDeathCount);
                Assert.DoesNotContain(logLines, l =>
                    l.Contains("RunSpawnDeathChecks: skipped during active re-fly session"));
                Assert.Contains(logLines, l =>
                    l.Contains("[Policy]")
                    && l.Contains("Spawn-death detected")
                    && l.Contains("Healthy Spawned"));
            }
            finally
            {
                ParsekScenario.SetInstanceForTesting(null);
            }
        }

        [Fact]
        public void RunSpawnDeathChecks_TerminalOrbitDeath_MarksCannotSpawnAndDoesNotArmRetryLoop()
        {
            var rec = new Recording
            {
                RecordingId = "rec-terminal-death",
                VesselName = "Terminal Death Probe",
                VesselSpawned = true,
                SpawnedVesselPersistentId = 77777u,
                SpawnAbandoned = false,
                SpawnAttempts = 2,
                SpawnDeathCount = 0,
                TerminalStateValue = TerminalState.Orbiting,
                TerminalOrbitBody = "Kerbin",
                TerminalOrbitSemiMajorAxis = 700000.0,
                TerminalSpawnSafetyAltitude = 16909.4,
                TerminalSpawnSafetySafeAltitude = 75000.0,
                TerminalSpawnSafetyPeriapsisAltitude = 48000.0,
                TerminalSpawnSafetyApoapsisAltitude = 125000.0
            };
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            var scenario = new ParsekScenario { ActiveReFlySessionMarker = null };
            ParsekScenario.SetInstanceForTesting(scenario);
            try
            {
                var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
                var engine = new GhostPlaybackEngine(null);
                var policy = new ParsekPlaybackPolicy(engine, host);

                policy.RunSpawnDeathChecks();

                Assert.False(rec.VesselSpawned);
                Assert.Equal(0u, rec.SpawnedVesselPersistentId);
                Assert.Equal(2, rec.SpawnAttempts);
                Assert.Equal(1, rec.SpawnDeathCount);
                Assert.False(rec.SpawnAbandoned);
                Assert.True(rec.TerminalSpawnCannotSpawnSafely);
                Assert.Equal(TerminalOrbitSpawnSafety.ReasonSpawnedVesselDied,
                    rec.TerminalSpawnSafetyReasonCode);
                Assert.Contains(logLines, l =>
                    l.Contains("[Policy]")
                    && l.Contains("Spawn-death detected for terminal orbit")
                    && l.Contains("will not be retried"));
            }
            finally
            {
                ParsekScenario.SetInstanceForTesting(null);
            }
        }

        [Fact]
        public void RunSpawnDeathChecks_NonTerminalDeathAtLimit_UsesExistingAbandonPath()
        {
            var rec = new Recording
            {
                RecordingId = "rec-non-terminal-death-limit",
                VesselName = "Non Terminal Death Probe",
                VesselSpawned = true,
                SpawnedVesselPersistentId = 12345u,
                SpawnAbandoned = false,
                SpawnDeathCount = VesselSpawner.MaxSpawnDeathCycles - 1,
                TerminalStateValue = TerminalState.Landed
            };
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            var scenario = new ParsekScenario { ActiveReFlySessionMarker = null };
            ParsekScenario.SetInstanceForTesting(scenario);
            try
            {
                var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
                var engine = new GhostPlaybackEngine(null);
                var policy = new ParsekPlaybackPolicy(engine, host);

                policy.RunSpawnDeathChecks();

                Assert.True(rec.SpawnAbandoned);
                Assert.True(rec.VesselSpawned);
                Assert.Equal(12345u, rec.SpawnedVesselPersistentId);
                Assert.Equal(VesselSpawner.MaxSpawnDeathCycles, rec.SpawnDeathCount);
                Assert.False(rec.TerminalSpawnCannotSpawnSafely);
                Assert.Contains(logLines, l =>
                    l.Contains("[Policy]")
                    && l.Contains("Spawn-death loop abandoned")
                    && l.Contains("Non Terminal Death Probe"));
            }
            finally
            {
                ParsekScenario.SetInstanceForTesting(null);
            }
        }

        [Fact]
        public void RunSpawnDeathChecks_SkipsSupersededRelationRecording()
        {
            var oldRec = new Recording
            {
                RecordingId = "rec-policy-old",
                VesselName = "Superseded Spawned",
                VesselSpawned = true,
                SpawnedVesselPersistentId = 123456u,
                SpawnAbandoned = false,
                SpawnDeathCount = 0,
            };
            var newRec = new Recording
            {
                RecordingId = "rec-policy-new",
                VesselName = "Superseding Spawned",
            };
            RecordingStore.AddRecordingWithTreeForTesting(oldRec);
            RecordingStore.AddRecordingWithTreeForTesting(newRec);

            var scenario = new ParsekScenario
            {
                ActiveReFlySessionMarker = null,
                RecordingSupersedes = new List<RecordingSupersedeRelation>
                {
                    new RecordingSupersedeRelation
                    {
                        RelationId = "rsr_spawn_death",
                        OldRecordingId = oldRec.RecordingId,
                        NewRecordingId = newRec.RecordingId
                    }
                }
            };
            ParsekScenario.SetInstanceForTesting(scenario);
            try
            {
                var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
                var engine = new GhostPlaybackEngine(null);
                var policy = new ParsekPlaybackPolicy(engine, host);

                policy.RunSpawnDeathChecks();

                Assert.True(oldRec.VesselSpawned);
                Assert.Equal(123456u, oldRec.SpawnedVesselPersistentId);
                Assert.Equal(0, oldRec.SpawnDeathCount);
                Assert.Contains(logLines, l =>
                    l.Contains("[Policy]")
                    && l.Contains("RunSpawnDeathChecks: skipped 1 timeline-inactive recording"));
            }
            finally
            {
                ParsekScenario.SetInstanceForTesting(null);
            }
        }

        /// <summary>
        /// Defense-in-depth for the re-fly-style strip-kill contract: while
        /// <see cref="RewindContext.IsRewinding"/> is true (between
        /// <see cref="RewindContext.BeginRewind"/> and
        /// <see cref="RewindContext.EndRewind"/>), <see cref="ParsekPlaybackPolicy.RunSpawnDeathChecks"/>
        /// must short-circuit so any synthetic post-strip "vessel-gone" signal
        /// does not flip <c>VesselSpawned</c> back to false.
        /// <para>
        /// This is NOT the production-sequence fix for #573 — see the bug doc
        /// for the real mechanism (<see cref="Recording.SpawnSuppressedByRewind"/>).
        /// In production the rewind path drops <see cref="RewindContext.IsRewinding"/>
        /// inside <see cref="ParsekScenario.HandleRewindOnLoad"/> before any
        /// FLIGHT update fires, so this guard never trips on the production
        /// duplicate-spawn path; the test injects an artificial state to lock
        /// the guard in place against future refactors.
        /// </para>
        /// </summary>
        [Fact]
        public void RunSpawnDeathChecks_SkippedWhileRewindContextIsRewinding()
        {
            const uint kStrippedPid = 2708531065u;
            var rec = new Recording
            {
                RecordingId = "rec-policy-rewind-skip",
                VesselName = "Kerbal X (rewound)",
                VesselSpawned = true,
                SpawnedVesselPersistentId = kStrippedPid,
                SpawnAbandoned = false,
                SpawnDeathCount = 0,
            };
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            // No re-fly marker on this rewind — it's a plain Rewind-to-Launch
            // R-button click. Without the new guard the spawn-death detector
            // would reset VesselSpawned post-strip.
            var scenario = new ParsekScenario { ActiveReFlySessionMarker = null };
            ParsekScenario.SetInstanceForTesting(scenario);
            RewindContext.BeginRewind(
                ut: 1442.0,
                reserved: default(BudgetSummary),
                baselineFunds: 0,
                baselineScience: 0,
                baselineRep: 0);
            try
            {
                var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
                var engine = new GhostPlaybackEngine(null);
                var policy = new ParsekPlaybackPolicy(engine, host);

                policy.RunSpawnDeathChecks();

                Assert.True(rec.VesselSpawned);
                Assert.Equal(kStrippedPid, rec.SpawnedVesselPersistentId);
                Assert.Equal(0, rec.SpawnDeathCount);
                Assert.False(rec.SpawnAbandoned);
                Assert.Contains(logLines, l =>
                    l.Contains("[Policy]")
                    && l.Contains("RunSpawnDeathChecks: defense-in-depth skip during active rewind"));
                Assert.DoesNotContain(logLines, l =>
                    l.Contains("Spawn-death detected"));
            }
            finally
            {
                ParsekScenario.SetInstanceForTesting(null);
                RewindContext.ResetForTesting();
            }
        }

        /// <summary>
        /// Discriminator: once <see cref="RewindContext.EndRewind"/> fires the
        /// guard releases. A spawned vessel that vanishes from
        /// <see cref="FlightGlobals.Vessels"/> after the rewind window closes
        /// is detected normally and reset for re-spawn (or abandoned). This
        /// test exists so a future "always skip rewinds" rewrite cannot pass
        /// the regression above by trivially short-circuiting the whole
        /// method.
        /// </summary>
        [Fact]
        public void RunSpawnDeathChecks_RunsAfterRewindContextCleared()
        {
            var rec = new Recording
            {
                RecordingId = "rec-policy-rewind-cleared",
                VesselName = "Healthy Post-Rewind",
                VesselSpawned = true,
                SpawnedVesselPersistentId = 88888u,
                SpawnAbandoned = false,
                SpawnDeathCount = 0,
            };
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            var scenario = new ParsekScenario { ActiveReFlySessionMarker = null };
            ParsekScenario.SetInstanceForTesting(scenario);
            RewindContext.BeginRewind(
                ut: 1442.0,
                reserved: default(BudgetSummary),
                baselineFunds: 0,
                baselineScience: 0,
                baselineRep: 0);
            RewindContext.EndRewind();
            try
            {
                var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
                var engine = new GhostPlaybackEngine(null);
                var policy = new ParsekPlaybackPolicy(engine, host);

                policy.RunSpawnDeathChecks();

                Assert.False(rec.VesselSpawned);
                Assert.Equal(0u, rec.SpawnedVesselPersistentId);
                Assert.Equal(1, rec.SpawnDeathCount);
                Assert.DoesNotContain(logLines, l =>
                    l.Contains("RunSpawnDeathChecks: defense-in-depth skip during active rewind"));
                Assert.Contains(logLines, l =>
                    l.Contains("[Policy]")
                    && l.Contains("Spawn-death detected")
                    && l.Contains("Healthy Post-Rewind"));
            }
            finally
            {
                ParsekScenario.SetInstanceForTesting(null);
            }
        }

        #endregion

        #region Spawn retry with no ghost (a completion that had no ghost to hold)

        private static Recording LandedEndRecording(string id)
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("name", "Retry Rover");
            snapshot.AddValue("sit", "LANDED");
            return new Recording
            {
                RecordingId = id,
                VesselName = "Retry Rover",
                VesselPersistentId = 5151,
                ExplicitStartUT = 1000,
                ExplicitEndUT = 2000,
                VesselSnapshot = snapshot,
                TerminalStateValue = TerminalState.Landed,
                PlaybackEnabled = true,
                Points = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 1000, bodyName = "Kerbin", latitude = -0.09, longitude = -74.4, altitude = 70 },
                    new TrajectoryPoint { ut = 2000, bodyName = "Kerbin", latitude = -0.09, longitude = -74.4, altitude = 70 }
                }
            };
        }

        private static int CommittedIndexOf(Recording rec)
        {
            var committed = RecordingStore.CommittedRecordings;
            for (int k = 0; k < committed.Count; k++)
                if (ReferenceEquals(committed[k], rec)) return k;
            return -1;
        }

        private ParsekPlaybackPolicy NoGhostPolicy(
            GhostPlaybackEngine engine, Recording rec, Func<float> clock, Action<Recording> spawn)
        {
            return new ParsekPlaybackPolicy(engine,
                (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight)))
            {
                IsWarpActiveOverrideForTesting = () => false,
                CurrentRealTimeOverrideForTesting = clock,
                CurrentUTOverrideForTesting = () => rec.EndUT + 1.0,
                TimelineInactiveIdsOverrideForTesting = c => new Dictionary<string, TimelineInactiveReason>(),
                WatchedRecordingIndexOverrideForTesting = () => -1,
                SpawnVesselOrChainTipOverrideForTesting = (r, i) => spawn(r),
            };
        }

        // The completion fired with no ghost (the scene was entered past the recording's end)
        // and its spawn failed: the spawn is retried every second, and given up after the
        // held-ghost timeout, never left for the rest of the scene and never unbounded.
        [Fact]
        public void NoGhostCompletion_FailedSpawn_IsRetriedThenGivenUpAfterTheTimeout()
        {
            var rec = LandedEndRecording("rec-noghost-retry");
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            int index = CommittedIndexOf(rec);
            int spawnCalls = 0;
            float now = 10f;
            var engine = new GhostPlaybackEngine(null) { DestroyGhostResourcesOverrideForTesting = st => { } };
            var policy = NoGhostPolicy(engine, rec, () => now, r => spawnCalls++);
            var flags = new TrajectoryPlaybackFlags
            {
                recordingId = rec.RecordingId, needsSpawn = true, chainEndUT = rec.EndUT,
            };

            engine.RunPastEndFrameTailForTesting(index, rec, flags, rec.EndUT + 1.0, queueCompletion: true);
            Assert.Equal(1, spawnCalls);
            Assert.True(policy.ghostlessSpawnRetries.ContainsKey(rec.RecordingId));
            Assert.False(policy.heldGhosts.ContainsKey(index));

            for (int k = 0; k < 12; k++)
            {
                now += 0.6f;
                policy.RetryHeldGhostSpawns();
            }

            Assert.InRange(spawnCalls, 3, 1 + (int)(ParsekPlaybackPolicy.HeldGhostTimeoutSeconds
                / ParsekPlaybackPolicy.HeldGhostRetryIntervalSeconds));
            Assert.Empty(policy.ghostlessSpawnRetries);
            Assert.Contains(logLines, l => l.Contains("[Policy]")
                && l.Contains("Spawn retry armed with no ghost") && l.Contains("source=completion"));
            Assert.Contains(logLines, l => l.Contains("[Policy]")
                && l.Contains("Spawn retry with no ghost gave up"));

            int callsAtGiveUp = spawnCalls;
            now += 10f;
            policy.RetryHeldGhostSpawns();
            Assert.Equal(callsAtGiveUp, spawnCalls);
        }

        // catches: the ship at the end of a chain given up after 5 s because something stood in its place and no
        // ghost of it was drawn: it then stayed away until the next scene load (design 13.5, ruling 2026-10-01).
        [Fact]
        public void NoGhostRetry_OfABlockedChainTip_NeverGivesUp_AndSpawnsWhenThePlaceIsFree()
        {
            var rec = LandedEndRecording("rec-noghost-blocked");
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            int index = CommittedIndexOf(rec);
            bool placeTaken = true;
            int spawnCalls = 0, vessels = 9;
            float now = 10f;
            var engine = new GhostPlaybackEngine(null) { DestroyGhostResourcesOverrideForTesting = st => { } };
            SpawnPlaceWait.RealTimeOverrideForTesting = () => now;
            SpawnPlaceWait.VesselCountOverrideForTesting = () => vessels;
            var chain = new GhostChain { OriginalVesselPid = 1, TipRecordingId = rec.RecordingId };
            var policy = NoGhostPolicy(engine, rec, () => now, r =>
            {
                spawnCalls++;
                if (placeTaken) VesselGhoster.MarkSpawnBlocked(chain, rec.EndUT, 0f);
                r.VesselSpawned = !placeTaken;
            });
            policy.IsSpawnBlockedChainTipOverrideForTesting = r => placeTaken && ReferenceEquals(r, rec);
            var flags = new TrajectoryPlaybackFlags
            {
                recordingId = rec.RecordingId, needsSpawn = true, chainEndUT = rec.EndUT,
            };

            try
            {
                engine.RunPastEndFrameTailForTesting(index, rec, flags, rec.EndUT + 1.0, queueCompletion: true);
                for (int k = 0; k < 600; k++)
                {
                    now += 0.1f;
                    policy.RetryHeldGhostSpawns();
                }
                Assert.InRange(spawnCalls, 11, 13);   // every 5 s, as any other ship whose place is taken
                Assert.True(policy.ghostlessSpawnRetries.ContainsKey(rec.RecordingId));
                Assert.DoesNotContain(logLines, l => l.Contains("Spawn retry with no ghost gave up"));

                placeTaken = false;
                vessels--;
                policy.IsSpawnBlockedChainTipOverrideForTesting = r => true;
                now += 1.1f;
                policy.RetryHeldGhostSpawns();
                Assert.True(rec.VesselSpawned);
                Assert.Empty(policy.ghostlessSpawnRetries);
            }
            finally { SpawnPlaceWait.ResetForTesting(); }
        }

        // catches: any other ship whose place is taken given up after 5 s, or asked about every frame (owner
        // ruling 2027-01-02: it waits for as long as it takes).
        [Fact]
        public void NoGhostRetry_OfAShipWhosePlaceIsTaken_AsksEveryFiveSeconds_AndNeverGivesUp()
        {
            var rec = LandedEndRecording("rec-noghost-waits");
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            int index = CommittedIndexOf(rec), spawnCalls = 0, vessels = 9;
            bool placeTaken = true;
            float now = 10f;
            var engine = new GhostPlaybackEngine(null) { DestroyGhostResourcesOverrideForTesting = st => { } };
            var policy = NoGhostPolicy(engine, rec, () => now, r =>
            {
                spawnCalls++;
                if (placeTaken) VesselSpawner.WaitForItsPlace(r, index, "Base", "no clear spot");
                else r.VesselSpawned = true;
            });
            policy.IsSpawnBlockedChainTipOverrideForTesting = r => false;
            SpawnPlaceWait.RealTimeOverrideForTesting = () => now;
            SpawnPlaceWait.VesselCountOverrideForTesting = () => vessels;
            try
            {
                var flags = new TrajectoryPlaybackFlags
                {
                    recordingId = rec.RecordingId, needsSpawn = true, chainEndUT = rec.EndUT,
                };
                engine.RunPastEndFrameTailForTesting(index, rec, flags, rec.EndUT + 1.0, queueCompletion: true);
                for (int k = 0; k < 600; k++)
                {
                    now += 0.1f;
                    policy.RetryHeldGhostSpawns();
                }
                Assert.InRange(spawnCalls, 11, 13);
                Assert.True(policy.ghostlessSpawnRetries.ContainsKey(rec.RecordingId));
                Assert.DoesNotContain(logLines, l => l.Contains("Spawn retry with no ghost gave up"));
                Assert.False(rec.SpawnAbandoned);

                placeTaken = false;
                vessels--;
                now += 1.1f;
                policy.RetryHeldGhostSpawns();
                Assert.True(rec.VesselSpawned);
                Assert.Empty(policy.ghostlessSpawnRetries);
            }
            finally { SpawnPlaceWait.ResetForTesting(); }
        }

        // catches: the ship a rewatch's camera is leaving given up after the timeout, so its real
        // vessel never comes (design-mission-rewatch.md 14.1 rule 3).
        [Fact]
        public void NoGhostRetry_WhileTheRewatchLeavesTheShip_WaitsWithoutATimeout_ThenSpawns()
        {
            var rec = LandedEndRecording("rec-noghost-left");
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            int spawnCalls = 0;
            float now = 10f;
            var engine = new GhostPlaybackEngine(null) { DestroyGhostResourcesOverrideForTesting = st => { } };
            var policy = NoGhostPolicy(engine, rec, () => now, r => { spawnCalls++; r.VesselSpawned = true; });
            policy.ghostlessSpawnRetries[rec.RecordingId] = new HeldGhostInfo
            {
                holdStartTime = now, recordingId = rec.RecordingId, vesselName = rec.VesselName,
            };
            Func<string, bool> before = RewatchHooks.HoldsRealSpawnOf;
            try
            {
                RewatchHooks.HoldsRealSpawnOf = id => id == rec.RecordingId;
                now += ParsekPlaybackPolicy.HeldGhostTimeoutSeconds + 3f;
                policy.RetryHeldGhostSpawns();
                Assert.Equal(0, spawnCalls);
                Assert.Equal(now, policy.ghostlessSpawnRetries[rec.RecordingId].holdStartTime);
                RewatchHooks.HoldsRealSpawnOf = id => false;
                now += 0.02f;
                policy.RetryHeldGhostSpawns();
                Assert.Equal(1, spawnCalls);
            }
            finally
            {
                RewatchHooks.HoldsRealSpawnOf = before;
            }
        }

        // A retry that succeeds stops the retries: one vessel, no second spawn.
        [Fact]
        public void NoGhostCompletion_RetrySucceeds_SpawnsOnce()
        {
            var rec = LandedEndRecording("rec-noghost-once");
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            int index = CommittedIndexOf(rec);
            int spawnCalls = 0;
            float now = 10f;
            var engine = new GhostPlaybackEngine(null) { DestroyGhostResourcesOverrideForTesting = st => { } };
            var policy = NoGhostPolicy(engine, rec, () => now, r =>
            {
                spawnCalls++;
                if (spawnCalls >= 2)
                {
                    r.VesselSpawned = true;
                    r.SpawnedVesselPersistentId = 777u;
                }
            });
            var flags = new TrajectoryPlaybackFlags
            {
                recordingId = rec.RecordingId, needsSpawn = true, chainEndUT = rec.EndUT,
            };

            engine.RunPastEndFrameTailForTesting(index, rec, flags, rec.EndUT + 1.0, queueCompletion: true);
            for (int k = 0; k < 10; k++)
            {
                now += 1.1f;
                policy.RetryHeldGhostSpawns();
                policy.FlushDeferredSpawns();
            }

            Assert.Equal(2, spawnCalls);
            Assert.True(rec.VesselSpawned);
            Assert.Empty(policy.ghostlessSpawnRetries);
            Assert.Contains(logLines, l => l.Contains("Spawn retry with no ghost succeeded"));
        }

        // A warp-deferred spawn with no held ghost that fails at warp end gets the same retries.
        [Fact]
        public void WarpFlush_FailedSpawnWithNoHeldGhost_ArmsTheRetry()
        {
            var rec = LandedEndRecording("rec-noghost-flush");
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            float now = 10f;
            var engine = new GhostPlaybackEngine(null) { DestroyGhostResourcesOverrideForTesting = st => { } };
            var policy = NoGhostPolicy(engine, rec, () => now, r => { });
            policy.pendingSpawnRecordingIds.Add(rec.RecordingId);

            policy.FlushDeferredSpawns();

            Assert.DoesNotContain(rec.RecordingId, policy.pendingSpawnRecordingIds);
            Assert.True(policy.ghostlessSpawnRetries.ContainsKey(rec.RecordingId));
            Assert.Contains(logLines, l => l.Contains("Spawn retry armed with no ghost") && l.Contains("source=warp-flush"));
        }

        #endregion
    }
}
