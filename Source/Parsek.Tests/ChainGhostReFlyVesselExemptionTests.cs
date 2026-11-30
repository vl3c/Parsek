using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// todo REFLY-ACTIVE-VESSEL-DESPAWNED-BY-GHOSTER: a ghost chain whose committed claim lies far
    /// in the future must not despawn the vessel a live Re-Fly session flies. Shape of the WL-5S
    /// reading: bdock-recorded re-flown at rp0 (UT 382.7) with the station (pid 3620499050)
    /// selected, claimed by the later docking tree at UT 8949.3. Every other claimed vessel, the
    /// active one included, is still ghosted (GC-2's "a flight load ghosts it as usual"; todo
    /// CHAIN-GHOSTS-ACTIVE-VESSEL-OUTSIDE-REFLY).
    /// </summary>
    [Collection("Sequential")]
    public class ChainGhostReFlyVesselExemptionTests : IDisposable
    {
        private const uint Station = 3620499050u;
        private const uint Depot = 2307686926u;
        private const string StationRecId = "rec_station_refly";

        private readonly List<string> logLines = new List<string>();

        public ChainGhostReFlyVesselExemptionTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.ResetRateLimitsForTesting();
            RecordingStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            SessionSuppressionState.ResetForTesting();
            VesselGhoster.ResolveClaimedVesselForTesting = null;
        }

        public void Dispose()
        {
            VesselGhoster.ResolveClaimedVesselForTesting = null;
            GhostPlaybackLogic.SetIsGhostedOverride(null);
            SessionSuppressionState.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            RecordingStore.ResetForTesting();
            ParsekLog.ResetRateLimitsForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ---------------------------------------------------------------- builders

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

        /// <summary>The WL-5S chain as the flight feed sees it: keyed by the station, no
        /// folded claims and no tip to look up, so the feed's only live reads are the
        /// claimed-vessel seam and the Re-Fly marker.</summary>
        private static Dictionary<uint, GhostChain> FeedChains()
        {
            var chain = new GhostChain { OriginalVesselPid = Station, SpawnUT = 8951.5 };
            chain.Links.Add(new ChainLink { ut = 8949.268, interactionType = "MERGE", treeId = "8c677bba" });
            return new Dictionary<uint, GhostChain> { { Station, chain } };
        }

        private static ParsekFlight Flight(VesselGhoster ghoster, RecordingTree activeTree)
        {
            var flight = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            SetField(flight, "vesselGhoster", ghoster);
            SetField(flight, "activeTree", activeTree);
            return flight;
        }

        private static void SetField(object target, string name, object value)
        {
            FieldInfo f = target.GetType().GetField(name,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            Assert.NotNull(f);
            f.SetValue(target, value);
        }

        private static RecordingTree StationTree()
        {
            var tree = new RecordingTree { Id = "tree_station", TreeName = "Station" };
            var rec = new Recording { RecordingId = StationRecId, TreeId = tree.Id, VesselPersistentId = Station };
            tree.Recordings[rec.RecordingId] = rec;
            tree.RootRecordingId = rec.RecordingId;
            tree.ActiveRecordingId = rec.RecordingId;
            return tree;
        }

        private static void InstallReFlyMarker(string recordingId)
        {
            ParsekScenario.SetInstanceForTesting(new ParsekScenario
            {
                ActiveReFlySessionMarker = new ReFlySessionMarker
                {
                    SessionId = "sess_test",
                    ActiveReFlyRecordingId = recordingId,
                    OriginChildRecordingId = recordingId,
                },
            });
        }

        private sealed class FakeClaimedVessel : IClaimedVesselRemovalTarget
        {
            internal readonly List<string> Calls = new List<string>();
            public uint PersistentId { get { return Station; } }
            public string VesselName { get { return "Kerbal X"; } }
            public List<string> DetachCrew() { Calls.Add("detach"); return new List<string>(); }
            public void Destroy() { Calls.Add("destroy"); }
            public bool ReleaseCrew(string name) { return false; }
            public int ReattachCrew() { Calls.Add("reattach"); return 0; }
        }

        private static FakeClaimedVessel SeamStationInScene()
        {
            var station = new FakeClaimedVessel();
            VesselGhoster.ResolveClaimedVesselForTesting = pid => pid == Station
                ? new VesselGhoster.ClaimedVesselForGhosting
                {
                    Name = "Kerbal X",
                    Snapshot = new ConfigNode("VESSEL"),
                    Target = station,
                }
                : null;
            return station;
        }

        // ---------------------------------------------------------------- pure exemption

        [Fact]
        public void Exemption_ReFlyVessel_IsKeptLive()
        {
            Assert.Equal(VesselGhoster.ExemptReFlyVessel,
                VesselGhoster.ResolveChainGhostExemption(Station, Station));
        }

        [Fact]
        public void Exemption_OtherVessel_MayBeGhosted()
        {
            Assert.Null(VesselGhoster.ResolveChainGhostExemption(Station, Depot));
        }

        [Fact]
        public void Exemption_ZeroPids_MatchNothing()
        {
            Assert.Null(VesselGhoster.ResolveChainGhostExemption(0u, 0u));
            Assert.Null(VesselGhoster.ResolveChainGhostExemption(Station, 0u));
            Assert.Null(VesselGhoster.ResolveChainGhostExemption(0u, Station));
        }

        [Fact]
        public void RemoveExemptions_ReFlyOfTheClaimedStation_LeavesOnlyTheOtherClaim()
        {
            int exempt = 0;
            List<uint> kept = VesselGhoster.RemoveChainGhostExemptions(
                new List<uint> { Station, Depot }, Station, StationChain(), Station, ref exempt);

            Assert.Equal(new List<uint> { Depot }, kept);
            Assert.Equal(1, exempt);
            Assert.Contains(logLines, l => l.Contains("[Ghoster]")
                && l.Contains("Chain vessel pid=3620499050 kept live: refly-vessel")
                && l.Contains("chain=3620499050")
                && l.Contains("firstClaimUT=8949.3")
                && l.Contains("spawnUT=8951.5"));
        }

        [Fact]
        public void RemoveExemptions_NoReFlyVesselClaimed_GhostsEveryClaim()
        {
            // CI-2's shape: the Re-Fly flies another slot, so the claimed station is ghosted.
            int exempt = 0;
            List<uint> kept = VesselGhoster.RemoveChainGhostExemptions(
                new List<uint> { Station, Depot }, Station, StationChain(), 1234u, ref exempt);

            Assert.Equal(new List<uint> { Station, Depot }, kept);
            Assert.Equal(0, exempt);
            Assert.DoesNotContain(logLines, l => l.Contains("kept live"));
        }

        [Fact]
        public void RemoveExemptions_NullList_ReturnsEmpty()
        {
            int exempt = 0;
            Assert.Empty(VesselGhoster.RemoveChainGhostExemptions(null, Station, null, Station, ref exempt));
            Assert.Equal(0, exempt);
        }

        // ---------------------------------------------------------------- the Re-Fly pid source

        [Fact]
        public void ReFlyVesselPidFrom_ReadsTheSessionRecording_LiveTreeFirst()
        {
            var marker = new ReFlySessionMarker { ActiveReFlyRecordingId = StationRecId };
            Assert.Equal(Station, ParsekFlightSpawnHost.ReFlyVesselPidFrom(marker, StationTree(), null));

            var committed = new List<Recording>
            {
                new Recording { RecordingId = "other", VesselPersistentId = Depot },
                new Recording { RecordingId = StationRecId, VesselPersistentId = Station },
            };
            Assert.Equal(Station, ParsekFlightSpawnHost.ReFlyVesselPidFrom(marker, null, committed));
        }

        [Fact]
        public void ReFlyVesselPidFrom_NoSessionOrUnknownRecording_IsZero()
        {
            Assert.Equal(0u, ParsekFlightSpawnHost.ReFlyVesselPidFrom(null, StationTree(), null));
            Assert.Equal(0u, ParsekFlightSpawnHost.ReFlyVesselPidFrom(
                new ReFlySessionMarker { ActiveReFlyRecordingId = "missing" }, StationTree(),
                new List<Recording>()));
        }

        // ---------------------------------------------------------------- the backstop

        [Fact]
        public void GhostVessel_RefusesTheReFlyVessel_AndLeavesItInPlace()
        {
            FakeClaimedVessel station = SeamStationInScene();
            var ghoster = new VesselGhoster();

            Assert.False(ghoster.GhostVessel(Station, Station));
            Assert.False(ghoster.IsGhosted(Station));
            Assert.Empty(station.Calls);
            Assert.Contains(logLines, l => l.Contains("GhostVessel refused: pid=3620499050")
                && l.Contains("live Re-Fly session's vessel"));

            Assert.True(ghoster.GhostVessel(Station, Depot));
            Assert.Equal(new List<string> { "detach", "destroy" }, station.Calls);
        }

        // ---------------------------------------------------------------- the flight chain feed

        // catches: the WL-5S despawn. The feed must read the live session's vessel and keep it.
        [Fact]
        public void FilterAndGhostChains_ReFlyOfTheClaimedStation_KeepsItLive()
        {
            FakeClaimedVessel station = SeamStationInScene();
            InstallReFlyMarker(StationRecId);
            var ghoster = new VesselGhoster();
            ParsekFlight flight = Flight(ghoster, StationTree());

            int ghosted = flight.SpawnHost.FilterAndGhostChains(
                FeedChains(), 383.0, out Dictionary<uint, GhostChain> active, out int exempt);

            Assert.Equal(0, ghosted);
            Assert.Equal(1, exempt);
            Assert.True(active.ContainsKey(Station));
            Assert.False(ghoster.IsGhosted(Station));
            Assert.Empty(station.Calls);
            Assert.Contains(logLines, l => l.Contains("Chain vessel pid=3620499050 kept live: refly-vessel"));
            Assert.DoesNotContain(logLines, l => l.Contains("Ghosting vessel: pid=3620499050"));
        }

        // The same chain with no live session (an F9 or a fresh flight load onto the station):
        // the claimed vessel is ghosted as before, GC-2's design.
        [Fact]
        public void FilterAndGhostChains_NoReFlySession_GhostsTheClaimedStation()
        {
            FakeClaimedVessel station = SeamStationInScene();
            var ghoster = new VesselGhoster();
            ParsekFlight flight = Flight(ghoster, StationTree());

            int ghosted = flight.SpawnHost.FilterAndGhostChains(
                FeedChains(), 383.0, out Dictionary<uint, GhostChain> active, out int exempt);

            Assert.Equal(1, ghosted);
            Assert.Equal(0, exempt);
            Assert.True(ghoster.IsGhosted(Station));
            Assert.Equal(new List<string> { "detach", "destroy" }, station.Calls);
        }

        // A Re-Fly of ANOTHER vessel (CI-2's slot 1): the claimed station is still ghosted.
        [Fact]
        public void FilterAndGhostChains_ReFlyOfAnotherVessel_GhostsTheClaimedStation()
        {
            FakeClaimedVessel station = SeamStationInScene();
            InstallReFlyMarker("rec_stage");
            var tree = StationTree();
            var stage = new Recording { RecordingId = "rec_stage", TreeId = tree.Id, VesselPersistentId = Depot };
            tree.Recordings[stage.RecordingId] = stage;
            var ghoster = new VesselGhoster();
            ParsekFlight flight = Flight(ghoster, tree);

            int ghosted = flight.SpawnHost.FilterAndGhostChains(
                FeedChains(), 383.0, out Dictionary<uint, GhostChain> active, out int exempt);

            Assert.Equal(1, ghosted);
            Assert.Equal(0, exempt);
            Assert.True(ghoster.IsGhosted(Station));
        }

        // ---------------------------------------------------------------- log volume

        [Fact]
        public void ExternalVesselGhost_ChainGhostedLine_IsRateLimitedPerPid()
        {
            ParsekLog.ClockOverrideForTesting = () => 1000.0;
            GhostPlaybackLogic.SetIsGhostedOverride(pid => pid == Station);
            for (int i = 0; i < 50; i++)
                Assert.False(GhostPlaybackLogic.ShouldSkipExternalVesselGhost("tree", Station, false));

            int lines = 0;
            foreach (string l in logLines)
                if (l.Contains("ShouldSkipExternalVesselGhost: vessel pid=3620499050 is ghosted by chain"))
                    lines++;
            Assert.Equal(1, lines);
        }
    }
}
