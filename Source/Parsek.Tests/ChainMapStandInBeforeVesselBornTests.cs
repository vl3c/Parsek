using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// todo CHAIN-MAP-GHOST-BEFORE-VESSEL-BORN: a rewind (or a Mission Rewatch) to a time before
    /// an in-mission undock built the undocked lander's chain map stand-in on its final orbit from
    /// the first second, long before the lander existed. The flight chain feed now defers the
    /// stand-in until the clock reaches the chain's GhostStartUT, unless a claimed vessel is in
    /// the scene, and the per-frame playback builds it once that moment comes.
    /// </summary>
    [Collection("Sequential")]
    public class ChainMapStandInBeforeVesselBornTests : IDisposable
    {
        private const uint Lander = 2747893727u;
        private const string TipId = "d53dae04d26a4c449459699b45124e2b";
        private const double UndockUT = 111948398.8;
        private const double SpawnUT = 111948409.3;
        private const double VisitStartUT = 85487711.0;

        private readonly List<string> logLines = new List<string>();
        private readonly List<string> created = new List<string>();

        public ChainMapStandInBeforeVesselBornTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.ResetRateLimitsForTesting();
            RecordingStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            SessionSuppressionState.ResetForTesting();
            VesselGhoster.ResolveClaimedVesselForTesting = null;
            ParsekFlightSpawnHost.CreateChainMapStandInForTesting =
                (chain, tip) => created.Add(chain.OriginalVesselPid + "|" + (tip != null ? tip.RecordingId : "null"));
        }

        public void Dispose()
        {
            ParsekFlightSpawnHost.CreateChainMapStandInForTesting = null;
            VesselGhoster.ResolveClaimedVesselForTesting = null;
            GhostPlaybackLogic.SetIsGhostedOverride(null);
            SceneEntryVesselScope.SceneEntryFreshRolloutVesselPid = 0;
            SessionSuppressionState.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            RecordingStore.ResetForTesting();
            ParsekLog.ResetRateLimitsForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ---------------------------------------------------------------- builders

        private static GhostChain LanderChain()
        {
            var chain = new GhostChain
            {
                OriginalVesselPid = Lander,
                LaunchGuid = "0ca84f8005b34d658a54cb879e2fbfac",
                GhostStartUT = UndockUT,
                SpawnUT = SpawnUT,
                TipRecordingId = TipId,
                TipTreeId = "f1cb151f66f548f0aeb3717cecce59c9",
            };
            chain.Links.Add(new ChainLink
            {
                recordingId = TipId,
                treeId = "f1cb151f66f548f0aeb3717cecce59c9",
                ut = UndockUT,
                interactionType = "BACKGROUND_EVENT",
            });
            chain.AddClaimedVessel(Lander, chain.LaunchGuid, UndockUT);
            return chain;
        }

        private static void CommitOrbitingTip(TerminalState terminal = TerminalState.Orbiting)
        {
            RecordingStore.AddCommittedInternal(new Recording
            {
                RecordingId = TipId,
                VesselName = "Duna 4 - CL Test 1 Lander",
                VesselPersistentId = Lander,
                TerminalStateValue = terminal,
            });
        }

        private sealed class FakeVessel : IClaimedVesselRemovalTarget
        {
            internal readonly List<string> Calls = new List<string>();
            public uint PersistentId { get { return Lander; } }
            public string VesselName { get { return "Duna 4 - CL Test 1 Lander"; } }
            public List<string> DetachCrew() { Calls.Add("detach"); return new List<string>(); }
            public void Destroy() { Calls.Add("destroy"); }
            public bool ReleaseCrew(string name) { return false; }
            public int ReattachCrew() { Calls.Add("reattach"); return 0; }
        }

        private static FakeVessel LanderInScene(string liveGuid)
        {
            var vessel = new FakeVessel();
            VesselGhoster.ResolveClaimedVesselForTesting = pid => pid == Lander
                ? new VesselGhoster.ClaimedVesselForGhosting
                {
                    Name = vessel.VesselName,
                    Snapshot = new ConfigNode("VESSEL"),
                    Target = vessel,
                    LaunchGuid = liveGuid,
                }
                : null;
            return vessel;
        }

        private static ParsekFlight Flight(VesselGhoster ghoster)
        {
            var flight = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            FieldInfo f = typeof(ParsekFlight).GetField("vesselGhoster",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            Assert.NotNull(f);
            f.SetValue(flight, ghoster);
            return flight;
        }

        private static Dictionary<uint, GhostChain> Feed()
        {
            return new Dictionary<uint, GhostChain> { { Lander, LanderChain() } };
        }

        // ---------------------------------------------------------------- the pure decision

        [Fact]
        public void Decide_BeforeBirth_NoClaimedVesselInScene_Defers()
        {
            Assert.Equal(ParsekFlightSpawnHost.ChainMapStandInBeforeVesselBorn,
                ParsekFlightSpawnHost.ResolveChainMapStandInDeferReason(LanderChain(), VisitStartUT, false));
        }

        [Fact]
        public void Decide_ClaimedVesselInScene_BuildsBeforeTheClaim()
        {
            Assert.Null(ParsekFlightSpawnHost.ResolveChainMapStandInDeferReason(LanderChain(), VisitStartUT, true));
        }

        [Fact]
        public void Decide_AtAndAfterBirth_Builds()
        {
            Assert.Null(ParsekFlightSpawnHost.ResolveChainMapStandInDeferReason(LanderChain(), UndockUT, false));
            Assert.Null(ParsekFlightSpawnHost.ResolveChainMapStandInDeferReason(LanderChain(), UndockUT + 5.0, false));
            Assert.Null(ParsekFlightSpawnHost.ResolveChainMapStandInDeferReason(null, VisitStartUT, false));
        }

        // ---------------------------------------------------------------- the flight feed

        // catches: the lander's stand-in built on its final orbit at a visit that starts
        // before the undock (the owner's second Duna rewatch).
        [Fact]
        public void Feed_BeforeBirth_NoVesselInScene_DefersStandIn_ChainStaysActive()
        {
            CommitOrbitingTip();
            var ghoster = new VesselGhoster();
            ParsekFlight flight = Flight(ghoster);

            int ghosted = flight.SpawnHost.FilterAndGhostChains(
                Feed(), VisitStartUT, out Dictionary<uint, GhostChain> active, out int exempt);

            Assert.Equal(0, ghosted);
            Assert.True(active.ContainsKey(Lander));
            Assert.Empty(created);
            Assert.Equal(1, flight.SpawnHost.DeferredChainMapStandInCount);
            Assert.Contains(logLines, l => l.Contains("[Ghoster]")
                && l.Contains("Chain map stand-in deferred: chain=2747893727")
                && l.Contains("reason=before-vessel-born")
                && l.Contains("ghostStartUT=111948398.8")
                && l.Contains("spawnUT=111948409.3"));
        }

        // The mirror: the stand-in appears once the clock reaches the vessel's birth, once.
        [Fact]
        public void PerFrame_BuildsDeferredStandInAtGhostStartUT_Once()
        {
            CommitOrbitingTip();
            var ghoster = new VesselGhoster();
            ParsekFlight flight = Flight(ghoster);
            flight.SpawnHost.FilterAndGhostChains(
                Feed(), VisitStartUT, out Dictionary<uint, GhostChain> active, out int _);
            flight.activeGhostChains = active;

            flight.SpawnHost.CreateDueChainMapStandIns(UndockUT - 1.0);
            Assert.Empty(created);

            flight.SpawnHost.CreateDueChainMapStandIns(UndockUT);
            Assert.Equal(new List<string> { Lander + "|" + TipId }, created);
            Assert.Equal(0, flight.SpawnHost.DeferredChainMapStandInCount);
            Assert.Contains(logLines, l => l.Contains("[Ghoster]")
                && l.Contains("Chain map stand-in due: chain=2747893727")
                && l.Contains("ut=111948398.8"));

            flight.SpawnHost.CreateDueChainMapStandIns(UndockUT + 1.0);
            Assert.Single(created);
        }

        [Fact]
        public void PerFrame_JumpPastSpawnUT_DropsWithoutBuilding()
        {
            CommitOrbitingTip();
            ParsekFlight flight = Flight(new VesselGhoster());
            flight.SpawnHost.FilterAndGhostChains(
                Feed(), VisitStartUT, out Dictionary<uint, GhostChain> active, out int _);
            flight.activeGhostChains = active;

            flight.SpawnHost.CreateDueChainMapStandIns(SpawnUT + 1.0);

            Assert.Empty(created);
            Assert.Equal(0, flight.SpawnHost.DeferredChainMapStandInCount);
            Assert.Contains(logLines, l => l.Contains("Chain map stand-in dropped: chain=2747893727")
                && l.Contains("reason=past-spawn"));
        }

        [Fact]
        public void PerFrame_ChainGoneFromActiveSet_Drops()
        {
            CommitOrbitingTip();
            ParsekFlight flight = Flight(new VesselGhoster());
            flight.SpawnHost.FilterAndGhostChains(
                Feed(), VisitStartUT, out Dictionary<uint, GhostChain> active, out int _);
            flight.activeGhostChains = new Dictionary<uint, GhostChain>();

            flight.SpawnHost.CreateDueChainMapStandIns(UndockUT + 1.0);

            Assert.Empty(created);
            Assert.Equal(0, flight.SpawnHost.DeferredChainMapStandInCount);
            Assert.Contains(logLines, l => l.Contains("Chain map stand-in dropped: chain=2747893727")
                && l.Contains("reason=chain-inactive"));
        }

        // The usual pad / orbit case: the claimed vessel is in the scene before its first claim,
        // is despawned by the feed, and the stand-in stands in for it from the load on.
        [Fact]
        public void Feed_ClaimedVesselInScene_BuildsStandInAtOnce_AndGhostsIt()
        {
            CommitOrbitingTip();
            FakeVessel live = LanderInScene("0ca84f8005b34d658a54cb879e2fbfac");
            var ghoster = new VesselGhoster();
            ParsekFlight flight = Flight(ghoster);

            int ghosted = flight.SpawnHost.FilterAndGhostChains(
                Feed(), VisitStartUT, out Dictionary<uint, GhostChain> active, out int _);

            Assert.Equal(1, ghosted);
            Assert.Equal(new List<string> { Lander + "|" + TipId }, created);
            Assert.Equal(0, flight.SpawnHost.DeferredChainMapStandInCount);
            Assert.Equal(new List<string> { "detach", "destroy" }, live.Calls);
            Assert.DoesNotContain(logLines, l => l.Contains("Chain map stand-in deferred"));
        }

        // Another launch of the craft on the claimed pid is not the claimed vessel: it does not
        // make the claimed one exist, so the stand-in still waits.
        [Fact]
        public void Feed_OnlyAnotherLaunchInScene_StillDefers()
        {
            CommitOrbitingTip();
            FakeVessel other = LanderInScene("bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb");
            ParsekFlight flight = Flight(new VesselGhoster());

            flight.SpawnHost.FilterAndGhostChains(
                Feed(), VisitStartUT, out Dictionary<uint, GhostChain> _, out int exempt);

            Assert.Equal(1, exempt);
            Assert.Empty(created);
            Assert.Empty(other.Calls);
            Assert.Equal(1, flight.SpawnHost.DeferredChainMapStandInCount);
        }

        // A visit that starts after the undock builds it at once, as before.
        [Fact]
        public void Feed_AfterBirth_BuildsAtOnce()
        {
            CommitOrbitingTip();
            ParsekFlight flight = Flight(new VesselGhoster());

            flight.SpawnHost.FilterAndGhostChains(
                Feed(), UndockUT + 2.0, out Dictionary<uint, GhostChain> _, out int _);

            Assert.Single(created);
            Assert.Equal(0, flight.SpawnHost.DeferredChainMapStandInCount);
        }

        // A tip with no orbit to carry the vessel never gets a stand-in, deferred or not.
        [Fact]
        public void Feed_LandedTip_NeitherBuildsNorDefers()
        {
            CommitOrbitingTip(TerminalState.Landed);
            ParsekFlight flight = Flight(new VesselGhoster());

            flight.SpawnHost.FilterAndGhostChains(
                Feed(), VisitStartUT, out Dictionary<uint, GhostChain> _, out int _);

            Assert.Empty(created);
            Assert.Equal(0, flight.SpawnHost.DeferredChainMapStandInCount);
        }

        // The wiring: the per-frame playback asks for due stand-ins every frame.
        [Fact]
        public void TimelinePlayback_CallsCreateDueChainMapStandIns()
        {
            string root = System.IO.Path.GetFullPath(System.IO.Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string src = ParsekFlightSourceFiles.ReadAll(System.IO.Path.Combine(root, "Source", "Parsek"));
            int at = src.IndexOf("internal void UpdateTimelinePlaybackViaEngine()", StringComparison.Ordinal);
            Assert.True(at >= 0, "UpdateTimelinePlaybackViaEngine not found");
            int next = src.IndexOf("host.policy.RunSpawnDeathChecks();", at, StringComparison.Ordinal);
            Assert.True(next > at, "RunSpawnDeathChecks not found after UpdateTimelinePlaybackViaEngine");
            string body = src.Substring(at, next - at);
            Assert.Contains("host.SpawnHost.CreateDueChainMapStandIns(currentUT);", body);
        }
    }
}
