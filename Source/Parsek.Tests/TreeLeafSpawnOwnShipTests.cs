using System;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo TREE-LEAF-SPAWN-RECOVERS-OWN-SHIP: a commit's tree-leaf spawn pass must leave a leaf
    /// that already holds its own live ship alone, instead of recovering that ship as a "timeline
    /// spawn of the same vessel" and re-adopting the dying vessel.
    /// </summary>
    [Collection("Sequential")]
    public class TreeLeafSpawnOwnShipTests : IDisposable
    {
        public TreeLeafSpawnOwnShipTests() { VesselNameStore.ResetForTesting(); }

        public void Dispose() { VesselNameStore.ResetForTesting(); }

        private const uint SourcePid = 747171445u;
        private const string GuidA = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        private const string GuidB = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

        private static Recording Leaf(bool spawned, uint spawnPid, string guid = GuidA) =>
            new Recording
            {
                RecordingId = "leaf",
                VesselName = "LABX Orbital Lab Probe",
                VesselPersistentId = SourcePid,
                RecordedVesselGuid = guid,
                VesselSpawned = spawned,
                SpawnedVesselPersistentId = spawnPid,
            };

        [Fact]
        public void AdoptedLeaf_ItsOwnLiveShip_IsKept()
        {
            // The first commit adopted the real ship: the stamp is the source pid.
            Assert.True(ParsekFlightSpawnHost.ShouldKeepLeafsOwnLiveVessel(
                Leaf(true, SourcePid), SourcePid, GuidA));
        }

        [Fact]
        public void SpawnedLeaf_ItsOwnLiveShip_IsKept()
        {
            // A Parsek spawn carries a fresh KSP-unique pid and its own guid.
            const uint spawnPid = 123456789u;
            Assert.True(ParsekFlightSpawnHost.ShouldKeepLeafsOwnLiveVessel(
                Leaf(true, spawnPid), spawnPid, GuidB));
        }

        [Fact]
        public void AdoptedLeaf_AnotherLaunchWithTheSamePid_IsNotKept()
        {
            // The craft-baked pid on a different launch is not the leaf's ship.
            Assert.False(ParsekFlightSpawnHost.ShouldKeepLeafsOwnLiveVessel(
                Leaf(true, SourcePid), SourcePid, GuidB));
        }

        [Fact]
        public void ResumedSpawnLinkedToTheLeaf_IsKept()
        {
            // A resumed spawned ship: the stamp reads as an adoption while the live ship carries
            // the spawn's own guid, linked to the leaf's launch.
            Assert.True(VesselNameStore.AddLink(GuidB, GuidA, VesselIdentityLinkKind.Resume, "test"));
            Assert.True(ParsekFlightSpawnHost.ShouldKeepLeafsOwnLiveVessel(
                Leaf(true, SourcePid), SourcePid, GuidB));
        }

        [Theory]
        [InlineData(false, SourcePid, SourcePid)]   // not marked spawned
        [InlineData(true, 0u, SourcePid)]           // no stamp
        [InlineData(true, SourcePid, 0u)]           // no live vessel
        [InlineData(true, SourcePid, 42u)]          // the live vessel is another one
        public void LeafWithoutItsOwnLiveShip_IsNotKept(bool spawned, uint stampPid, uint livePid)
        {
            Assert.False(ParsekFlightSpawnHost.ShouldKeepLeafsOwnLiveVessel(
                Leaf(spawned, stampPid), livePid, GuidA));
        }

        [Fact]
        public void NullLeaf_IsNotKept()
        {
            Assert.False(ParsekFlightSpawnHost.ShouldKeepLeafsOwnLiveVessel(null, SourcePid, GuidA));
        }

        [Fact]
        public void SpawnTreeLeaves_ChecksTheLeafsOwnShip_BeforeTheSameVesselRecovery()
        {
            string src = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "ParsekFlightSpawnHost.cs"));
            string body = FarWatchSource.Body(src,
                "internal void SpawnTreeLeaves(RecordingTree tree, string activeRecordingId)");
            int adopt = body.IndexOf("VesselSpawner.TryAdoptExistingSourceVesselForSpawn(", StringComparison.Ordinal);
            int keep = body.IndexOf("if (LeafHoldsItsOwnLiveVessel(leaf))", StringComparison.Ordinal);
            int recover = body.IndexOf("RecoverTimelineSpawnedVessel(leaf);", StringComparison.Ordinal);
            int spawn = body.IndexOf("VesselSpawner.SpawnOrRecoverIfTooClose(leaf, -1);", StringComparison.Ordinal);
            Assert.True(adopt >= 0 && keep > adopt, "the own-ship check follows the first adoption");
            Assert.True(recover > keep && spawn > keep, "the own-ship check precedes the recovery and the spawn");
            int skip = body.IndexOf("continue;", keep, StringComparison.Ordinal);
            Assert.True(skip > keep && skip < recover, "a leaf that holds its own ship skips the recovery");
        }
    }
}
