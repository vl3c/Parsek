using Xunit;

namespace Parsek.Tests
{
    // todo SPAWN-DEATH-ON-SUPERSEDED-CLAIM: a recording whose terminal spawn a later recording
    // superseded hands its gone vessel on; RunSpawnDeathChecks clears the claim without a death.
    public class SupersededSpawnClaimTests
    {
        // catches: a superseded row's gone vessel counted as a spawn death and reset for re-spawn.
        [Fact]
        public void Superseded_ClearsTheClaim_AndLeavesTheDeathBookkeeping()
        {
            var rec = new Recording
            {
                RecordingId = "ctr-tip-rec",
                VesselSpawned = true,
                SpawnedVesselPersistentId = 1344998135u,
                TerminalSpawnSupersededByRecordingId = "b42403ff-1112-462a-912f-844829a61745",
                SpawnDeathCount = 1,
                SpawnAttempts = 2,
            };

            Assert.True(ParsekPlaybackPolicy.TryClearSupersededSpawnClaim(rec, out uint oldPid));

            Assert.Equal(1344998135u, oldPid);
            Assert.False(rec.VesselSpawned);
            Assert.Equal(0u, rec.SpawnedVesselPersistentId);
            Assert.Equal(1, rec.SpawnDeathCount);
            Assert.Equal(2, rec.SpawnAttempts);
            Assert.False(rec.SpawnAbandoned);
        }

        // catches: the clear firing on a recording that still owns its ending.
        [Fact]
        public void NotSuperseded_TouchesNothing()
        {
            var rec = new Recording
            {
                RecordingId = "tip",
                VesselSpawned = true,
                SpawnedVesselPersistentId = 77u,
            };

            Assert.False(ParsekPlaybackPolicy.TryClearSupersededSpawnClaim(rec, out uint oldPid));
            Assert.Equal(77u, oldPid);
            Assert.True(rec.VesselSpawned);
            Assert.Equal(77u, rec.SpawnedVesselPersistentId);
            Assert.False(ParsekPlaybackPolicy.TryClearSupersededSpawnClaim(null, out uint nullPid));
            Assert.Equal(0u, nullPid);
        }
    }
}
