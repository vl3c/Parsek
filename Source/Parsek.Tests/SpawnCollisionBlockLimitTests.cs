using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Tests for the collision block limit (bug #110 fix):
    /// - <see cref="VesselSpawner.ShouldAbandonCollisionBlockedSpawn"/> pure method
    /// - <see cref="SpawnWarningUI.FormatChainStatus"/> walkback-exhausted variant
    /// - <see cref="SpawnWarningUI.ComputeGhostLabelText"/> walkback-exhausted variant
    /// </summary>
    [Collection("Sequential")]
    public class SpawnCollisionBlockLimitTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public SpawnCollisionBlockLimitTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ────────────────────────────────────────────────────────────
        //  ShouldAbandonCollisionBlockedSpawn
        // ────────────────────────────────────────────────────────────

        [Fact]
        public void ShouldAbandonCollisionBlockedSpawn_AtMax_ReturnsTrue()
        {
            Assert.True(VesselSpawner.ShouldAbandonCollisionBlockedSpawn(150, 150));
        }

        [Fact]
        public void ShouldAbandonCollisionBlockedSpawn_AboveMax_ReturnsTrue()
        {
            Assert.True(VesselSpawner.ShouldAbandonCollisionBlockedSpawn(200, 150));
        }

        [Fact]
        public void ShouldAbandonCollisionBlockedSpawn_BelowMax_ReturnsFalse()
        {
            Assert.False(VesselSpawner.ShouldAbandonCollisionBlockedSpawn(149, 150));
        }

        [Fact]
        public void ShouldAbandonCollisionBlockedSpawn_Zero_ReturnsFalse()
        {
            Assert.False(VesselSpawner.ShouldAbandonCollisionBlockedSpawn(0, 150));
        }

        [Fact]
        public void ShouldAbandonCollisionBlockedSpawn_ZeroMax_ZeroCount_ReturnsTrue()
        {
            // Edge case: max=0 means abandon immediately
            Assert.True(VesselSpawner.ShouldAbandonCollisionBlockedSpawn(0, 0));
        }

        [Fact]
        public void MaxCollisionBlocks_ConstantValue()
        {
            // Verify the constant is set to 150 (~2.5s at 60fps)
            Assert.Equal(150, VesselSpawner.MaxCollisionBlocks);
        }

        // ────────────────────────────────────────────────────────────
        //  FormatChainStatus — walkback exhausted
        // ────────────────────────────────────────────────────────────

        [Fact]
        public void FormatChainStatus_BlockedAndWalkbackExhausted_SaysItAppearsWhenTheSpotClears()
        {
            var chain = new GhostChain
            {
                OriginalVesselPid = 100,
                SpawnUT = 18500.0,
                TipRecordingId = "rec-1",
                IsTerminated = false,
                SpawnBlocked = true,
                WalkbackExhausted = true
            };

            string status = SpawnWarningUI.FormatChainStatus(chain, "TestVessel");

            // Operator ruling 2026-10-01: an exhausted chain-tip walkback keeps retrying.
            Assert.Equal("Spawn blocked: something stands on its spot. It appears when the spot is clear.", status);
            Assert.DoesNotContain("manual placement", status);
            Assert.Contains(logLines, l => l.Contains("[SpawnWarning]") && l.Contains("FormatChainStatus")
                && l.Contains("walkbackExhausted=True"));
        }

        [Fact]
        public void FormatChainStatus_BlockedNotExhausted_ShowsWaitingMessage()
        {
            var chain = new GhostChain
            {
                OriginalVesselPid = 100,
                SpawnUT = 18500.0,
                TipRecordingId = "rec-1",
                IsTerminated = false,
                SpawnBlocked = true,
                WalkbackExhausted = false
            };

            string status = SpawnWarningUI.FormatChainStatus(chain, "TestVessel");

            Assert.Equal(SpawnWarningUI.StatusSpawnBlocked, status);
            Assert.DoesNotContain("walkback exhausted", status);
        }

        [Fact]
        public void FormatChainStatus_WalkbackExhaustedButNotBlocked_ShowsNormalStatus()
        {
            // WalkbackExhausted without SpawnBlocked should show normal status
            var chain = new GhostChain
            {
                OriginalVesselPid = 100,
                SpawnUT = 18500.0,
                TipRecordingId = "rec-1",
                IsTerminated = false,
                SpawnBlocked = false,
                WalkbackExhausted = true
            };

            string status = SpawnWarningUI.FormatChainStatus(chain, "TestVessel");

            Assert.Contains("spawns at UT=18500", status);
            Assert.DoesNotContain("walkback exhausted", status);
        }

        // ────────────────────────────────────────────────────────────
        //  ComputeGhostLabelText — walkback exhausted
        // ────────────────────────────────────────────────────────────

        [Fact]
        public void ComputeGhostLabelText_BlockedAndWalkbackExhausted_ShowsBlockedNotAbandoned()
        {
            string label = SpawnWarningUI.ComputeGhostLabelText(
                "TestVessel", 18500.0, false, true, true);

            // Operator ruling 2026-10-01: the spawn is still retrying, nothing is abandoned.
            Assert.Equal("TestVessel\nGhost -- spawn blocked", label);
            Assert.DoesNotContain("abandoned", label);
            Assert.Contains(logLines, l => l.Contains("[SpawnWarning]")
                && l.Contains("ComputeGhostLabelText")
                && l.Contains("walkbackExhausted=True"));
        }

        [Fact]
        public void ComputeGhostLabelText_BlockedNotExhausted_ShowsBlocked()
        {
            string label = SpawnWarningUI.ComputeGhostLabelText(
                "TestVessel", 18500.0, false, true, false);

            Assert.Contains("spawn blocked", label);
            Assert.DoesNotContain("abandoned", label);
        }

        [Fact]
        public void ComputeGhostLabelText_DefaultParam_BackwardCompatible()
        {
            // Existing callers without the isWalkbackExhausted param should still work
            string label = SpawnWarningUI.ComputeGhostLabelText(
                "TestVessel", 18500.0, false, true);

            Assert.Contains("spawn blocked", label);
            Assert.DoesNotContain("abandoned", label);
        }

        // ────────────────────────────────────────────────────────────
        //  GhostChain.WalkbackExhausted field
        // ────────────────────────────────────────────────────────────

        [Fact]
        public void GhostChain_WalkbackExhausted_DefaultsFalse()
        {
            var chain = new GhostChain();
            Assert.False(chain.WalkbackExhausted);
        }

        // ────────────────────────────────────────────────────────────
        //  Recording.CollisionBlockCount field
        // ────────────────────────────────────────────────────────────

        [Fact]
        public void Recording_CollisionBlockCount_DefaultsZero()
        {
            var rec = new Recording();
            Assert.Equal(0, rec.CollisionBlockCount);
        }

        // ────────────────────────────────────────────────────────────
        //  Recording.SpawnAbandoned field
        // ────────────────────────────────────────────────────────────

        [Fact]
        public void Recording_SpawnAbandoned_DefaultsFalse()
        {
            var rec = new Recording();
            Assert.False(rec.SpawnAbandoned);
        }

        // The vessel-gone (spawn-death) check's abandon guard is the pure
        // GhostPlaybackLogic.ShouldCheckForSpawnDeath, pinned per arm in
        // DeferredSpawnTests (ShouldCheckForSpawnDeath_*). Drive that method; a copy of
        // its expression typed into a test cannot see the production guard change.

        // ────────────────────────────────────────────────────────────
        //  ShouldAbandonSpawnDeathLoop
        // ────────────────────────────────────────────────────────────

        [Fact]
        public void ShouldAbandonSpawnDeathLoop_AtMax_ReturnsTrue()
        {
            Assert.True(VesselSpawner.ShouldAbandonSpawnDeathLoop(3, 3));
        }

        [Fact]
        public void ShouldAbandonSpawnDeathLoop_AboveMax_ReturnsTrue()
        {
            Assert.True(VesselSpawner.ShouldAbandonSpawnDeathLoop(5, 3));
        }

        [Fact]
        public void ShouldAbandonSpawnDeathLoop_BelowMax_ReturnsFalse()
        {
            Assert.False(VesselSpawner.ShouldAbandonSpawnDeathLoop(2, 3));
        }

        [Fact]
        public void ShouldAbandonSpawnDeathLoop_Zero_ReturnsFalse()
        {
            Assert.False(VesselSpawner.ShouldAbandonSpawnDeathLoop(0, 3));
        }

        [Fact]
        public void MaxSpawnDeathCycles_ConstantValue()
        {
            Assert.Equal(3, VesselSpawner.MaxSpawnDeathCycles);
        }

        [Fact]
        public void Recording_SpawnDeathCount_DefaultsZero()
        {
            var rec = new Recording();
            Assert.Equal(0, rec.SpawnDeathCount);
        }

        [Fact]
        public void SpawnDeathLoop_AtMax_AbandonsSpawn()
        {
            var rec = new Recording
            {
                VesselSpawned = true,
                SpawnedVesselPersistentId = 42,
                SpawnDeathCount = 2 // will become 3 after increment
            };

            // The vessel-gone check increments, then hands the recording to the
            // production disposition - the same call RunSpawnDeathChecks makes.
            rec.SpawnDeathCount++;
            ParsekPlaybackPolicy.SpawnDeathDisposition disposition =
                ParsekPlaybackPolicy.ApplySpawnDeathDisposition(rec, out uint priorPid);

            Assert.Equal(ParsekPlaybackPolicy.SpawnDeathDisposition.Abandon, disposition);
            Assert.Equal(42u, priorPid);
            // Abandon marks the recording and leaves the spawn bookkeeping alone
            // (the vessel identity is kept for the log line and for diagnostics).
            Assert.True(rec.SpawnAbandoned);
            Assert.True(rec.VesselSpawned);
            Assert.Equal(42u, rec.SpawnedVesselPersistentId);
            Assert.Equal(3, rec.SpawnDeathCount);
        }

        [Fact]
        public void SpawnDeathLoop_BelowMax_ResetsSpawnState()
        {
            var rec = new Recording
            {
                VesselSpawned = true,
                SpawnedVesselPersistentId = 42,
                SpawnAttempts = 2,
                SpawnDeathCount = 0
            };

            // First death: the vessel-gone check increments, then hands the
            // recording to the production disposition RunSpawnDeathChecks calls.
            rec.SpawnDeathCount++;
            ParsekPlaybackPolicy.SpawnDeathDisposition disposition =
                ParsekPlaybackPolicy.ApplySpawnDeathDisposition(rec, out uint priorPid);

            Assert.Equal(ParsekPlaybackPolicy.SpawnDeathDisposition.ResetForRespawn, disposition);
            Assert.Equal(42u, priorPid);
            Assert.False(rec.SpawnAbandoned);
            Assert.False(rec.VesselSpawned);
            Assert.Equal(0u, rec.SpawnedVesselPersistentId);
            Assert.Equal(0, rec.SpawnAttempts);
            Assert.Equal(1, rec.SpawnDeathCount); // count preserved across reset
        }
    }
}
