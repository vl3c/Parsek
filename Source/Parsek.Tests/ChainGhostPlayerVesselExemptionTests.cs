using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// todo REFLY-ACTIVE-VESSEL-DESPAWNED-BY-GHOSTER: a ghost chain whose committed claim lies far
    /// in the future must not despawn the vessel the player flies (the active vessel, or the
    /// vessel of a live Re-Fly session). Shape of the WL-5S reading: bdock-recorded re-flown at
    /// rp0 (UT 382.7) with the station (pid 3620499050) selected, claimed by the later docking
    /// tree at UT 8949.3.
    /// </summary>
    [Collection("Sequential")]
    public class ChainGhostPlayerVesselExemptionTests : IDisposable
    {
        private const uint Station = 3620499050u;
        private const uint Depot = 2307686926u;

        private readonly List<string> logLines = new List<string>();

        public ChainGhostPlayerVesselExemptionTests()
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

        private static GhostChain StationChain()
        {
            var chain = new GhostChain
            {
                OriginalVesselPid = Station,
                SpawnUT = 8951.5,
                TipRecordingId = "37d0dc07",
            };
            chain.Links.Add(new ChainLink { ut = 8949.268, interactionType = "MERGE", treeId = "8c677bba" });
            chain.AddClaimedVessel(Station, "stationguid", 8949.268);
            chain.AddClaimedVessel(Depot, "depotguid", 8000.0);
            return chain;
        }

        [Fact]
        public void Exemption_PlayerShip_IsKeptLive()
        {
            Assert.Equal(VesselGhoster.ExemptPlayerShip,
                VesselGhoster.ResolveChainGhostExemption(Station, Station, 0u));
        }

        [Fact]
        public void Exemption_ReFlyVessel_IsKeptLive()
        {
            Assert.Equal(VesselGhoster.ExemptReFlyVessel,
                VesselGhoster.ResolveChainGhostExemption(Station, 0u, Station));
        }

        [Fact]
        public void Exemption_OtherVessel_MayBeGhosted()
        {
            Assert.Null(VesselGhoster.ResolveChainGhostExemption(Station, Depot, Depot));
        }

        [Fact]
        public void Exemption_ZeroPids_MatchNothing()
        {
            Assert.Null(VesselGhoster.ResolveChainGhostExemption(0u, 0u, 0u));
            Assert.Null(VesselGhoster.ResolveChainGhostExemption(Station, 0u, 0u));
        }

        [Fact]
        public void RemoveExemptions_ReFlyOfTheClaimedStation_LeavesOnlyTheOtherClaim()
        {
            int exempt = 0;
            List<uint> kept = VesselGhoster.RemoveChainGhostExemptions(
                new List<uint> { Station, Depot }, Station, StationChain(),
                playerShipPid: Station, reFlyVesselPid: Station, exemptCount: ref exempt);

            Assert.Equal(new List<uint> { Depot }, kept);
            Assert.Equal(1, exempt);
            Assert.Contains(logLines, l => l.Contains("[Ghoster]")
                && l.Contains("Chain vessel pid=3620499050 kept live: player-ship")
                && l.Contains("chain=3620499050")
                && l.Contains("firstClaimUT=8949.3")
                && l.Contains("spawnUT=8951.5"));
        }

        [Fact]
        public void RemoveExemptions_ReFlyVesselNotActive_StillKeptLive()
        {
            int exempt = 0;
            List<uint> kept = VesselGhoster.RemoveChainGhostExemptions(
                new List<uint> { Station }, Station, StationChain(),
                playerShipPid: Depot, reFlyVesselPid: Station, exemptCount: ref exempt);

            Assert.Empty(kept);
            Assert.Equal(1, exempt);
            Assert.Contains(logLines, l => l.Contains("kept live: refly-vessel"));
        }

        [Fact]
        public void RemoveExemptions_NoPlayerVesselClaimed_GhostsEveryClaim()
        {
            // CI-2's shape: the Re-Fly flies another slot, so the claimed station is ghosted.
            int exempt = 0;
            List<uint> kept = VesselGhoster.RemoveChainGhostExemptions(
                new List<uint> { Station, Depot }, Station, StationChain(),
                playerShipPid: 1234u, reFlyVesselPid: 1234u, exemptCount: ref exempt);

            Assert.Equal(new List<uint> { Station, Depot }, kept);
            Assert.Equal(0, exempt);
            Assert.DoesNotContain(logLines, l => l.Contains("kept live"));
        }

        [Fact]
        public void RemoveExemptions_NullList_ReturnsEmpty()
        {
            int exempt = 0;
            Assert.Empty(VesselGhoster.RemoveChainGhostExemptions(
                null, Station, null, Station, 0u, ref exempt));
            Assert.Equal(0, exempt);
        }

        [Fact]
        public void ExternalVesselGhost_ChainGhostedLine_IsRateLimitedPerPid()
        {
            ParsekLog.ClockOverrideForTesting = () => 1000.0;
            GhostPlaybackLogic.SetIsGhostedOverride(pid => pid == Station);
            try
            {
                for (int i = 0; i < 50; i++)
                    Assert.False(GhostPlaybackLogic.ShouldSkipExternalVesselGhost("tree", Station, false));
            }
            finally
            {
                GhostPlaybackLogic.SetIsGhostedOverride(null);
            }

            int lines = 0;
            foreach (string l in logLines)
                if (l.Contains("ShouldSkipExternalVesselGhost: vessel pid=3620499050 is ghosted by chain"))
                    lines++;
            Assert.Equal(1, lines);
        }

        [Fact]
        public void FlightChainFeed_RoutesClaimsThroughTheExemption()
        {
            string src = File.ReadAllText(Path.Combine(RepoRoot(), "Source", "Parsek",
                "Controllers", "ParsekFlightSpawnHost.cs"));
            Assert.Contains("VesselGhoster.RemoveChainGhostExemptions(", src);
            Assert.Contains("FarWatchPlayerVessel.Resolve()", src);
        }

        private static string RepoRoot()
        {
            return Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
        }
    }
}
