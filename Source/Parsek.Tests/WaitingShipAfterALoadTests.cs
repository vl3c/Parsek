using System;
using System.Collections.Generic;
using System.Reflection;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A save loaded into flight between the end of a ship's flight and the docking that takes it (todo
    /// WAITING-SHIP-REAL-AFTER-A-LOAD; lane WSH-7, run 2026-12-31_0038): the playback pass of the first frames runs
    /// before OnFlightReady has walked the ghost chains, saw no later flight and spawned the real station.
    /// </summary>
    [Collection("Sequential")]
    public class WaitingShipAfterALoadTests : IDisposable
    {
        private const string Station = "b8f3ad341e6b4215883cdc4fdaa356ae", Joined = "e3fd53782ce249c7ae2239ffd3425780";
        private const uint StationPid = 2710523000u;
        private const double AfterItsFlightUT = 373.93, AfterTheDockingUT = 425.0;

        private readonly List<string> logLines = new List<string>();

        public WaitingShipAfterALoadTests()
        {
            Reset();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            foreach (RecordingTree tree in StructureListBdockFixtureTests.LoadFixtureTrees("dkn-dock-rewound", -1))
            {
                RecordingStore.AddCommittedTreeForTesting(tree);
                foreach (Recording rec in tree.Recordings.Values)
                {
                    rec.VesselSnapshot = new ConfigNode("VESSEL");
                    rec.VesselSnapshot.AddNode("PART").AddValue("name", "probeCoreOcto.v2");
                    RecordingStore.AddCommittedInternal(rec);
                }
            }
            FlightRecorder.FrameCountProviderForTesting = () => 321;
            GhostPlaybackLogic.SetVesselExistsOverrideForTesting(pid => false);
            GhostPlaybackLogic.SetLiveVesselsOverrideForTesting(Array.Empty<(uint, string)>);
            StockDebrisSettings.MaxPersistentDebrisForTesting = StockDebrisSettings.UnlimitedBudget;
        }

        public void Dispose() => Reset();

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            RewindVesselHold.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            EffectiveState.ResetCachesForTesting();
            PlaybackScopeTracker.ResetForTesting();
            FlightRecorder.FrameCountProviderForTesting = null;
            GhostPlaybackLogic.ResetVesselCacheForTesting();
            GhostPlaybackLogic.ResetVesselExistsOverride();
            GhostPlaybackLogic.ResetLiveVesselsOverrideForTesting();
            StockDebrisSettings.MaxPersistentDebrisForTesting = null;
        }

        // What the scene has before its first OnFlightReady: no chain set and no evaluation counted.
        private static ParsekFlight HostBeforeFlightReady()
        {
            ParsekFlight host = FlightPlaybackExplainabilityTests.CreateFlightHostForPlaybackFlagTests();
            host.activeGhostChains = null;
            host.ghostChainEvaluationCount = 0;
            return host;
        }

        private static TrajectoryPlaybackFlags FlagsOf(ParsekFlight host, string id, double ut)
        {
            IReadOnlyList<Recording> committed = RecordingStore.CommittedRecordings;
            // The rewind landed before these flights, so they replay.
            PlaybackScopeTracker.NotePlayheadSweep(committed, 358.0);
            var flags = (TrajectoryPlaybackFlags[])typeof(ParsekFlightPlaybackHost)
                .GetMethod("ComputePlaybackFlags", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(host.PlaybackHost, new object[] { committed, ut, null });
            for (int i = 0; i < committed.Count; i++)
                if (committed[i].RecordingId == id)
                    return flags[i];
            throw new InvalidOperationException("no recording " + id);
        }

        [Fact]
        public void FirstFrames_LeaveTheStationToItsLaterDocking()
        {
            TrajectoryPlaybackFlags flags = FlagsOf(HostBeforeFlightReady(), Station, AfterItsFlightUT);

            Assert.False(flags.needsSpawn);
            Assert.True(flags.endSpawnLeftToGhostChain);
            Assert.Contains(logLines, l => l.Contains("[Ghoster]")
                && l.Contains("Ghost chains read before flight ready: 1 ahead of ut=373.9"));
        }

        // The mirror: a ship nothing takes later is spawned in the first frames as before.
        [Fact]
        public void FirstFrames_StillSpawnTheJoinedShip_OnceItsFlightIsOver()
        {
            TrajectoryPlaybackFlags flags = FlagsOf(HostBeforeFlightReady(), Joined, AfterTheDockingUT);

            Assert.True(flags.needsSpawn, string.Join("\n", logLines));
            Assert.False(flags.endSpawnLeftToGhostChain);
        }

        [Fact]
        public void ChainsBeforeFlightReady_AreWalkedOncePerStoreState_AndTheEvaluatedSetWins()
        {
            ParsekFlight host = HostBeforeFlightReady();
            Dictionary<uint, GhostChain> first = host.SpawnHost.ChainsForEndDecisions(AfterItsFlightUT);
            Assert.True(first.ContainsKey(StationPid));
            Assert.Same(first, host.SpawnHost.ChainsForEndDecisions(AfterItsFlightUT + 0.02));
            Assert.Null(host.activeGhostChains);

            // Evaluated to an empty set: nothing is ahead, and the early walk no longer answers.
            host.ghostChainEvaluationCount = 1;
            Assert.Null(host.SpawnHost.ChainsForEndDecisions(AfterItsFlightUT));
            var active = new Dictionary<uint, GhostChain>();
            host.activeGhostChains = active;
            Assert.Same(active, host.SpawnHost.ChainsForEndDecisions(AfterItsFlightUT));
        }

        [Fact]
        public void ChainsAhead_LeaveOutTheEndedTheTerminatedAndTheResolved()
        {
            GhostChain Chain(uint pid, double spawnUT, bool terminated = false)
                => new GhostChain { OriginalVesselPid = pid, SpawnUT = spawnUT, IsTerminated = terminated };
            var chains = new Dictionary<uint, GhostChain>
            {
                { 1u, Chain(1u, 500.0) }, { 2u, Chain(2u, 300.0) }, { 3u, Chain(3u, 500.0, terminated: true) }, { 4u, Chain(4u, 500.0) },
            };

            Assert.Equal(new[] { 1u }, ParsekFlightSpawnHost.SelectChainsAhead(chains, 400.0, (pid, c) => pid == 4u).Keys);
            Assert.Null(ParsekFlightSpawnHost.SelectChainsAhead(chains, 600.0, (pid, c) => false));
            Assert.Null(ParsekFlightSpawnHost.SelectChainsAhead(null, 400.0, (pid, c) => false));
        }
    }
}
