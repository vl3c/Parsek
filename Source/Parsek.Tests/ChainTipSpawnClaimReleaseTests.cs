using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A Re-Fly keeps a chain tip's spawn stamp when the stamped vessel survives the strip as the
    /// same launch (RC-1 cycle 2, rewind to the Interceptor separation on bdock-recorded). The
    /// chain then ghosts that vessel, and the tip must be free to spawn again at its UT.
    /// </summary>
    [Collection("Sequential")]
    public class ChainTipSpawnClaimReleaseTests : IDisposable
    {
        private const uint StationPid = 3620499050;
        private const string StationGuid = "97813bb6fd9b462288d98258fcff0bbd";
        private readonly List<string> logLines = new List<string>();

        public ChainTipSpawnClaimReleaseTests()
        {
            RecordingStore.SuppressLogging = false;
            RecordingStore.ResetForTesting();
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
        }

        private static Recording StationTip(uint spawnedPid)
        {
            return new Recording
            {
                RecordingId = "37d0dc074351408ba0374230793abb1c",
                VesselName = "Kerbal X",
                VesselPersistentId = StationPid,
                SpawnedVesselPersistentId = spawnedPid,
                RecordedVesselGuid = StationGuid,
                VesselSpawned = spawnedPid != 0,
                SpawnAttempts = 2,
                TerminalStateValue = TerminalState.Orbiting,
            };
        }

        [Fact]
        public void ReFlyKeptTipStamp_ReleasedWhenChainGhostsThatVessel_TipSpawnGateOpens()
        {
            Recording tip = StationTip(StationPid);

            // The Re-Fly reconcile keeps the stamp: the Station survived the strip as the same launch.
            int reset = RewindInvoker.ReconcilePostStripSpawnState(
                new List<(uint pid, string guid)> { (StationPid, StationGuid) },
                new List<uint>(),
                new List<Recording> { tip });
            Assert.Equal(0, reset);
            Assert.Equal("already spawned (VesselSpawned=true)",
                GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(tip, false).reason);

            bool released = VesselGhoster.ReleaseTipSpawnClaimOnGhostedVessel(
                tip, StationPid, "chain=3620499050");

            Assert.True(released);
            Assert.False(tip.VesselSpawned);
            Assert.Equal(0u, tip.SpawnedVesselPersistentId);
            Assert.Equal(0, tip.SpawnAttempts);
            Assert.NotEqual("already spawned (VesselSpawned=true)",
                GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(tip, false).reason);
            Assert.Contains(logLines, l => l.Contains("[Ghoster]")
                && l.Contains("Chain tip spawn claim released")
                && l.Contains("rec=37d0dc074351408ba0374230793abb1c")
                && l.Contains("pid=3620499050")
                && l.Contains("chain=3620499050"));
        }

        [Fact]
        public void GhostedPidIsNotTheStamp_LeavesClaimAlone()
        {
            Recording tip = StationTip(2000000001);

            bool released = VesselGhoster.ReleaseTipSpawnClaimOnGhostedVessel(
                tip, StationPid, "chain=3620499050");

            Assert.False(released);
            Assert.True(tip.VesselSpawned);
            Assert.Equal(2000000001u, tip.SpawnedVesselPersistentId);
            Assert.Equal(2, tip.SpawnAttempts);
            Assert.DoesNotContain(logLines, l => l.Contains("Chain tip spawn claim released"));
            Assert.Contains(logLines, l => l.Contains("Chain tip spawn claim kept")
                && l.Contains("spawnedPid=2000000001") && l.Contains("ghostedPid=3620499050"));
        }

        [Fact]
        public void UnstampedTipOrNoTip_NoOp()
        {
            Recording tip = StationTip(0);

            Assert.False(VesselGhoster.ReleaseTipSpawnClaimOnGhostedVessel(tip, StationPid, "chain=1"));
            Assert.False(VesselGhoster.ReleaseTipSpawnClaimOnGhostedVessel(null, StationPid, "chain=1"));
            Assert.False(VesselGhoster.ReleaseTipSpawnClaimOnGhostedVessel(StationTip(StationPid), 0, "chain=1"));
            Assert.False(tip.VesselSpawned);
            Assert.DoesNotContain(logLines, l => l.Contains("Chain tip spawn claim released"));
        }

        // ---- the session tree's own copy (todo REFLY-MERGE-LOSES-A-SHIP) ----

        private static RecordingTree TreeWith(Recording rec)
        {
            var tree = new RecordingTree { Id = "tree-1" };
            tree.Recordings[rec.RecordingId] = rec;
            return tree;
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SessionTreeCopy_ReleasedWithTheRow_SoTheCommitDoesNotBringTheClaimBack(bool inActiveTree)
        {
            Recording row = StationTip(StationPid);
            Recording copy = Recording.DeepClone(row);
            RecordingTree tree = TreeWith(copy);
            VesselGhoster.ReleaseTipSpawnClaimOnGhostedVessel(row, StationPid, "refly-invoke-hold");

            int released = VesselGhoster.ReleaseSpawnClaimOnSessionTreeCopies(
                row.RecordingId, row, StationPid, "refly-invoke-hold",
                inActiveTree ? null : tree, inActiveTree ? tree : null);

            Assert.Equal(1, released);
            // The commit puts the copy in the row's place, with its own claim or none.
            int preserved = 0;
            TreeCommitService.PreserveSpawnClaimOnReplace(
                row, copy, new HashSet<uint> { 1u }, null, ref preserved);
            Assert.False(copy.VesselSpawned);
            Assert.Equal(0u, copy.SpawnedVesselPersistentId);
            Assert.Contains(logLines, l => l.Contains("Chain tip spawn claim released")
                && l.Contains("(refly-invoke-hold session-tree-copy)"));
        }

        [Fact]
        public void SessionTreeCopy_OfAnotherVesselOrTheRowItself_LeftAlone()
        {
            Recording row = StationTip(StationPid);
            Recording otherVessel = StationTip(2000000001);

            // The tree holds the row itself: nothing more to release here.
            Assert.Equal(0, VesselGhoster.ReleaseSpawnClaimOnSessionTreeCopies(
                row.RecordingId, row, StationPid, "chain=1", TreeWith(row), TreeWith(row)));
            Assert.True(row.VesselSpawned);

            // The copy's claim names a vessel that is still there.
            Assert.Equal(0, VesselGhoster.ReleaseSpawnClaimOnSessionTreeCopies(
                row.RecordingId, row, StationPid, "chain=1", TreeWith(otherVessel), null));
            Assert.True(otherVessel.VesselSpawned);

            // Another recording of the tree that carries the same stamp is not the tip.
            Assert.Equal(0, VesselGhoster.ReleaseSpawnClaimOnSessionTreeCopies(
                "another-id", null, StationPid, "chain=1", TreeWith(StationTip(StationPid)), null));
            Assert.Equal(0, VesselGhoster.ReleaseSpawnClaimOnSessionTreeCopies(
                null, null, StationPid, "chain=1", null, null));
        }

        [Fact]
        public void EveryFlightReleaseAndTheStrip_AlsoSettleTheSessionTree()
        {
            // catches: a flight-scene release, or the post-strip reconcile, that settles the
            // committed row alone while a session's tree is live.
            string dir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "Controllers"));
            foreach (string file in new[] { "ParsekFlightPlaybackHost.cs", "ParsekFlightSpawnHost.cs" })
            {
                string code = SourceScanText.ReadCode(Path.Combine(dir, file));
                Assert.Matches(
                    @"ReleaseTipSpawnClaimOnGhostedVessel\([^;]*\);\s*" +
                    @"VesselGhoster\.ReleaseSpawnClaimOnSessionTreeCopies\([^;]*" +
                    @"PendingTreeSlot\.PendingTree,\s*host\.activeTree\);", code);
                Assert.Single(Regex.Matches(code, @"ReleaseTipSpawnClaimOnGhostedVessel\("));
            }

            string strip = SourceScanText.ReadCode(Path.Combine(
                dir, "..", "Rewind", "RewindInvoker.StripActivate.cs"));
            Assert.Matches(
                @"ReconcilePostStripSpawnState\([^;]*CollectSessionTreeCopies\(\s*committed,\s*" +
                @"PendingTreeSlot\.PendingTree,\s*" +
                @"ParsekFlight\.Instance\?\.ActiveTreeForSerialization\)\);", strip);
        }

        [Fact]
        public void SessionTreeCopy_SameInstanceInBothTrees_CountsOnce()
        {
            Recording row = StationTip(StationPid);
            RecordingTree tree = TreeWith(Recording.DeepClone(row));

            Assert.Equal(1, VesselGhoster.ReleaseSpawnClaimOnSessionTreeCopies(
                row.RecordingId, row, StationPid, "chain=1", tree, tree));
        }
    }
}
