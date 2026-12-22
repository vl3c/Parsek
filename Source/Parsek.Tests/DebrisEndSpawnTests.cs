using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Debris left in the world comes back as a real vessel at the end of its recording
    /// (owner ruling 2026-12-01, todo REPLAY-ORBITING-DEBRIS-NOT-RESTORED): the spawn gate,
    /// the player's stock Max Persistent Debris setting, the Re-Fly hold, the merge default
    /// and the gone-stays-gone settle of a spawned piece.
    /// </summary>
    [Collection("Sequential")]
    public class DebrisEndSpawnTests : IDisposable
    {
        public DebrisEndSpawnTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            EffectiveState.ResetRecoveredIndexForTesting();
            StockDebrisSettings.MaxPersistentDebrisForTesting = null;
        }

        public void Dispose()
        {
            StockDebrisSettings.MaxPersistentDebrisForTesting = null;
            EffectiveState.ResetRecoveredIndexForTesting();
            EffectiveState.ResetCachesForTesting();
            Ledger.ResetForTesting();
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static ConfigNode Snapshot(string sit)
        {
            var node = new ConfigNode("VESSEL");
            node.AddValue("sit", sit);
            node.AddValue("type", "Debris");
            return node;
        }

        /// <summary>The save 5 shape: a spent stage whose recording ends in orbit.</summary>
        private static Recording Debris(TerminalState terminal, string sit = "SUB_ORBITAL")
        {
            return new Recording
            {
                RecordingId = "debris-stage",
                VesselName = "Minmus I - SPO Debris",
                VesselPersistentId = 2244984839u,
                IsDebris = true,
                ParentAnchorRecordingId = "minmus-i",
                TerminalStateValue = terminal,
                // The snapshot is the separation-time one; the terminal decides.
                VesselSnapshot = Snapshot(sit),
            };
        }

        [Theory]
        [InlineData(TerminalState.Orbiting)]
        [InlineData(TerminalState.Landed)]
        [InlineData(TerminalState.Splashed)]
        public void SurvivingDebris_SpawnsAtItsEnd(TerminalState terminal)
        {
            var (needsSpawn, reason) = GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(
                Debris(terminal), isActiveChainMember: false);

            Assert.True(needsSpawn);
            Assert.Equal("", reason);
        }

        [Theory]
        [InlineData(TerminalState.SubOrbital)]
        [InlineData(TerminalState.Destroyed)]
        [InlineData(TerminalState.Recovered)]
        public void FallingOrGoneDebris_DoesNotSpawn(TerminalState terminal)
        {
            var (needsSpawn, reason) = GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(
                Debris(terminal), isActiveChainMember: false);

            Assert.False(needsSpawn);
            Assert.Equal("terminal state " + terminal, reason);
        }

        [Fact]
        public void AlreadySpawnedDebris_DoesNotSpawnAgain()
        {
            var rec = Debris(TerminalState.Orbiting);
            rec.SpawnedVesselPersistentId = 777u;

            Assert.Equal((false, "already spawned (pid=777)"),
                GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(rec, isActiveChainMember: false));
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(25)]
        [InlineData(250)]
        public void StockDebrisSetting_AnyKeptValue_Spawns(int maxPersistentDebris)
        {
            StockDebrisSettings.MaxPersistentDebrisForTesting = maxPersistentDebris;

            Assert.Equal((true, ""), GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(
                Debris(TerminalState.Orbiting), isActiveChainMember: false));
        }

        [Fact]
        public void StockDebrisSetting_Zero_RefusesDebrisOnly()
        {
            StockDebrisSettings.MaxPersistentDebrisForTesting = 0;

            Assert.Equal((false, GhostPlaybackLogic.DebrisNotKeptByStockSettingReason),
                GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(
                    Debris(TerminalState.Orbiting), isActiveChainMember: false));

            var ship = Debris(TerminalState.Orbiting);
            ship.IsDebris = false;
            Assert.Equal((true, ""), GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(
                ship, isActiveChainMember: false));
        }

        [Fact]
        public void TryRejectDebrisSpawnForStockSetting_IsPure()
        {
            Assert.False(GhostPlaybackLogic.TryRejectDebrisSpawnForStockSetting(null, 0, out _));
            var ship = Debris(TerminalState.Orbiting);
            ship.IsDebris = false;
            Assert.False(GhostPlaybackLogic.TryRejectDebrisSpawnForStockSetting(ship, 0, out _));
            Assert.False(GhostPlaybackLogic.TryRejectDebrisSpawnForStockSetting(
                Debris(TerminalState.Orbiting), StockDebrisSettings.UnlimitedBudget, out string pass));
            Assert.Equal("", pass);
            Assert.True(GhostPlaybackLogic.TryRejectDebrisSpawnForStockSetting(
                Debris(TerminalState.Orbiting), 0, out string why));
            Assert.Equal(GhostPlaybackLogic.DebrisNotKeptByStockSettingReason, why);
        }

        [Fact]
        public void StockDebrisSettings_UnreadableSetting_KeepsDebris()
        {
            // No game loaded and no override: the reader must not throw, and its answer
            // must not read as "keeps no debris".
            int value = StockDebrisSettings.MaxPersistentDebris();
            Assert.False(StockDebrisSettings.KeepsNoDebris(value));
            Assert.True(StockDebrisSettings.KeepsNoDebris(0));
            Assert.False(StockDebrisSettings.KeepsNoDebris(-1));
            Assert.False(StockDebrisSettings.KeepsNoDebris(250));
        }

        [Fact]
        public void DebrisInTree_LeafSpawns_NonLeafDoesNot()
        {
            var tree = new RecordingTree { Id = "tree-d", TreeName = "Minmus I" };
            var stage = Debris(TerminalState.Orbiting);
            stage.TreeId = tree.Id;
            stage.ChildBranchPointId = "bp-breakup";
            var piece = Debris(TerminalState.Orbiting);
            piece.RecordingId = "debris-piece";
            piece.VesselPersistentId = 99u;
            piece.TreeId = tree.Id;
            piece.ParentBranchPointId = "bp-breakup";
            var bp = new BranchPoint { Id = "bp-breakup", Type = BranchPointType.Breakup, UT = 10.0 };
            bp.ParentRecordingIds.Add(stage.RecordingId);
            bp.ChildRecordingIds.Add(piece.RecordingId);
            tree.Recordings[stage.RecordingId] = stage;
            tree.Recordings[piece.RecordingId] = piece;
            tree.BranchPoints.Add(bp);

            // The stage continued past the breakup as its own leaf (no child shares its pid).
            Assert.Equal((true, ""), GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(
                stage, false, tree));
            Assert.Equal((true, ""), GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(
                piece, false, tree));

            // A child that shares the stage's pid carries the vessel on: the stage is not a leaf.
            piece.VesselPersistentId = stage.VesselPersistentId;
            Assert.Equal((false, "non-leaf tree recording"),
                GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(stage, false, tree));
        }

        [Fact]
        public void MergeDefaults_KeepTheSurvivingDebrisSnapshot()
        {
            var tree = new RecordingTree { Id = "tree-m", TreeName = "Minmus I" };
            var stage = Debris(TerminalState.Orbiting);
            var falling = Debris(TerminalState.SubOrbital);
            falling.RecordingId = "debris-falling";
            tree.Recordings[stage.RecordingId] = stage;
            tree.Recordings[falling.RecordingId] = falling;

            Dictionary<string, bool> decisions = MergeDialog.BuildDefaultVesselDecisions(tree);
            Assert.True(decisions[stage.RecordingId]);
            Assert.False(decisions[falling.RecordingId]);

            MergeDialog.ApplyVesselDecisions(tree, decisions);
            Assert.NotNull(stage.VesselSnapshot);
            Assert.Null(falling.VesselSnapshot);
            Assert.NotNull(falling.GhostVisualSnapshot);
        }

        [Fact]
        public void FlightCompose_ReFlySuppressedDebris_NeverSpawns()
        {
            Assert.True(GhostPlaybackLogic.ComposeFlightFinalNeedsSpawn(
                true, false, false, false, false, false));
            Assert.True(GhostPlaybackLogic.ComposeFlightFinalNeedsSpawn(
                true, false, false, false, false, false, reFlySuppressedDebris: false));
            Assert.False(GhostPlaybackLogic.ComposeFlightFinalNeedsSpawn(
                true, false, false, false, false, false, reFlySuppressedDebris: true));
        }

        [Fact]
        public void GoneSpawnedDebris_IsSettledWithNoVessel_NoRespawn()
        {
            var rec = Debris(TerminalState.Landed);
            rec.VesselSpawned = true;
            rec.SpawnedVesselPersistentId = 31337u;

            Assert.True(ParsekPlaybackPolicy.TrySettleGoneSpawnedDebris(rec, out uint prior));

            Assert.Equal(31337u, prior);
            Assert.True(rec.VesselSpawned);
            Assert.True(rec.SpawnAbandoned);
            Assert.Equal(0u, rec.SpawnedVesselPersistentId);
            Assert.Equal(0, rec.SpawnDeathCount);
            Assert.True(rec.SpawnedDebrisGone);
            // The death check no longer watches it, and the gate refuses a second spawn.
            Assert.False(GhostPlaybackLogic.ShouldCheckForSpawnDeath(
                rec.VesselSpawned, rec.SpawnedVesselPersistentId, rec.SpawnAbandoned));
            Assert.Equal((false, GhostPlaybackLogic.SpawnedDebrisGoneReason),
                GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(rec, false));

            // A rewind resets the spawn state, so the next replay spawns it again.
            RewindLauncher.ClearSpawnState(rec);
            Assert.False(rec.SpawnedDebrisGone);
            Assert.True(GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(rec, false).needsSpawn);
        }

        [Fact]
        public void GoneSpawnedDebris_StaysGoneAcrossColdLoad()
        {
            var rec = Debris(TerminalState.Orbiting);
            rec.VesselSpawned = true;
            rec.SpawnedVesselPersistentId = 31337u;
            Assert.True(ParsekPlaybackPolicy.TrySettleGoneSpawnedDebris(rec, out _));

            var node = new ConfigNode("RECORDING");
            RecordingTreeRecordCodec.SaveRecordingResourceAndState(node, rec);
            Assert.Equal("True", node.GetValue("spawnedDebrisGone"));
            Assert.Null(node.GetValue("spawnedPid"));

            var loaded = Debris(TerminalState.Orbiting);
            RecordingTreeRecordCodec.LoadRecordingResourceAndState(node, loaded);
            Assert.True(loaded.SpawnedDebrisGone);
            Assert.Equal((false, GhostPlaybackLogic.SpawnedDebrisGoneReason),
                GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(loaded, false));

            // A save from before the piece went has no key: it spawns.
            var fresh = Debris(TerminalState.Orbiting);
            RecordingTreeRecordCodec.LoadRecordingResourceAndState(new ConfigNode("RECORDING"), fresh);
            Assert.False(fresh.SpawnedDebrisGone);
            Assert.True(GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(fresh, false).needsSpawn);
        }

        [Fact]
        public void GoneSpawnedDebris_StaysGoneAcrossInSessionLoad()
        {
            var rec = Debris(TerminalState.Landed);
            rec.TreeId = "tree-gone";
            rec.VesselSpawned = true;
            rec.SpawnedVesselPersistentId = 31337u;
            Assert.True(ParsekPlaybackPolicy.TrySettleGoneSpawnedDebris(rec, out _));
            var saved = new ConfigNode("RECORDING");
            RecordingTreeRecordCodec.SaveRecordingResourceAndState(saved, rec);

            // The in-session load resets the spawn state, then restores the saved subset.
            ParsekScenario.ResetTreeRecordingMutableStateForLoad(new List<Recording> { rec });
            Assert.False(rec.SpawnedDebrisGone);
            ParsekScenario.RestorePersistedSpawnedDebrisGone(rec, saved);

            Assert.True(rec.SpawnedDebrisGone);
            Assert.False(GhostPlaybackLogic.ShouldCheckForSpawnDeath(
                rec.VesselSpawned, rec.SpawnedVesselPersistentId, rec.SpawnAbandoned));
            Assert.Equal((false, GhostPlaybackLogic.SpawnedDebrisGoneReason),
                GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(rec, false));

            // A quickload to a save from before the piece went brings it back.
            ParsekScenario.ResetTreeRecordingMutableStateForLoad(new List<Recording> { rec });
            ParsekScenario.RestorePersistedSpawnedDebrisGone(rec, new ConfigNode("RECORDING"));
            Assert.True(GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(rec, false).needsSpawn);
        }

        [Fact]
        public void DebrisCommittedGhostOnly_SpawnsFromItsGhostSnapshot()
        {
            // The save 5 shape: committed by an older build, spawn snapshot dropped at
            // commit and no _vessel.craft, only the ghost snapshot.
            var rec = Debris(TerminalState.Orbiting);
            rec.TerminalOrbitBody = "Kerbin";
            rec.TerminalOrbitSemiMajorAxis = 809000.0;
            rec.GhostVisualSnapshot = rec.VesselSnapshot;
            rec.VesselSnapshot = null;

            // Not before the sidecar read has failed: a present sidecar always wins.
            Assert.False(RecordingSidecarStore.TryUseGhostSnapshotForDebrisSpawn(rec));
            Assert.Null(rec.VesselSnapshot);

            rec.VesselSnapshotHydrationFailed = true;
            Assert.Equal((true, ""), GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(rec, false));
            Assert.NotNull(rec.VesselSnapshot);
            Assert.NotSame(rec.GhostVisualSnapshot, rec.VesselSnapshot);
        }

        [Fact]
        public void DebrisCommittedGhostOnly_LandedOrNoOrbit_DoesNotSpawnFromItsGhostSnapshot()
        {
            // The ghost snapshot is the separation-time vessel: a surface ending would be
            // placed where the piece separated, so only a recorded orbit places it.
            var landed = Debris(TerminalState.Landed);
            landed.GhostVisualSnapshot = landed.VesselSnapshot;
            landed.VesselSnapshot = null;
            landed.VesselSnapshotHydrationFailed = true;
            Assert.False(RecordingSidecarStore.TryUseGhostSnapshotForDebrisSpawn(landed));
            Assert.Equal((false, "no vessel snapshot"),
                GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(landed, false));

            var orbitUnknown = Debris(TerminalState.Orbiting);
            orbitUnknown.GhostVisualSnapshot = orbitUnknown.VesselSnapshot;
            orbitUnknown.VesselSnapshot = null;
            orbitUnknown.VesselSnapshotHydrationFailed = true;
            Assert.False(RecordingSidecarStore.TryUseGhostSnapshotForDebrisSpawn(orbitUnknown));
        }

        [Fact]
        public void GhostOnlyShip_DoesNotSpawnFromItsGhostSnapshot()
        {
            var ship = Debris(TerminalState.Orbiting);
            ship.IsDebris = false;
            ship.GhostVisualSnapshot = ship.VesselSnapshot;
            ship.VesselSnapshot = null;
            ship.VesselSnapshotHydrationFailed = true;

            Assert.False(RecordingSidecarStore.TryUseGhostSnapshotForDebrisSpawn(ship));
            Assert.Equal((false, "no vessel snapshot"),
                GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(ship, false));
        }

        [Fact]
        public void GoneSpawnedShip_IsNotTouchedByTheDebrisSettle()
        {
            var ship = Debris(TerminalState.Landed);
            ship.IsDebris = false;
            ship.VesselSpawned = true;
            ship.SpawnedVesselPersistentId = 4242u;

            Assert.False(ParsekPlaybackPolicy.TrySettleGoneSpawnedDebris(ship, out uint prior));

            Assert.Equal(4242u, prior);
            Assert.True(ship.VesselSpawned);
            Assert.False(ship.SpawnAbandoned);
            Assert.Equal(4242u, ship.SpawnedVesselPersistentId);
            Assert.False(ParsekPlaybackPolicy.TrySettleGoneSpawnedDebris(null, out prior));
            Assert.Equal(0u, prior);
        }

        [Theory]
        // Save 5's stage: 55 x 363 km Kerbin orbit, periapsis inside the 70 km atmosphere.
        [InlineData("ORBITING", 0.19027, 54800.9, 1.0627e6, 8.4e7, true, 70000.0, "SUB_ORBITAL")]
        // Periapsis above the atmosphere: stays ORBITING.
        [InlineData("ORBITING", 0.01, 80000.0, 7.0e5, 8.4e7, true, 70000.0, "ORBITING")]
        // Airless body: the floor is the surface.
        [InlineData("ORBITING", 0.1, 5000.0, 3.0e5, 2.4e6, false, 0.0, "ORBITING")]
        [InlineData("ORBITING", 0.1, -100.0, 3.0e5, 2.4e6, false, 0.0, "SUB_ORBITAL")]
        // Open or SOI-leaving conics are not demoted.
        [InlineData("ORBITING", 1.2, 50000.0, double.NaN, 8.4e7, true, 70000.0, "ORBITING")]
        [InlineData("ORBITING", 0.9, 50000.0, 9.0e7, 8.4e7, true, 70000.0, "ORBITING")]
        // Only ORBITING is ever changed.
        [InlineData("LANDED", 0.9, 50000.0, 7.0e5, 8.4e7, true, 70000.0, "LANDED")]
        [InlineData("FLYING", 0.1, 50000.0, 7.0e5, 8.4e7, true, 70000.0, "FLYING")]
        public void SpawnSituation_FollowsStocksOrbitRule(
            string sit, double ecc, double peA, double apR, double soi,
            bool atmosphere, double atmosphereDepth, string expected)
        {
            Assert.Equal(expected, VesselSnapshotOps.ClassifyStockOrbitalSituation(
                sit, ecc, peA, apR, soi, atmosphere, atmosphereDepth));
        }
    }
}
