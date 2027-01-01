using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// todo CHAIN-GHOSTS-ACTIVE-VESSEL-OUTSIDE-REFLY, the fresh-launch half: after a rewind the
    /// claimed station (pid P) is out of the world, the player launches the station's craft again
    /// from the editor, KSP keeps the craft-baked pid P (no live collision), and the flight load
    /// must not ghost the brand-new ship. The chain is told apart from the fresh launch by launch
    /// identity (the claim's launch guid against the live <c>Vessel.id</c>) and, for a guid-less
    /// claim, by the scene's fresh-rollout pid. A live vessel of the SAME launch, or one whose
    /// guid is unknown and that did not roll out fresh in this scene, is still ghosted.
    /// </summary>
    [Collection("Sequential")]
    public class ChainGhostFreshLaunchTests : IDisposable
    {
        private const uint Station = 3620499050u;
        private const uint Depot = 2307686926u;
        private const string StationGuid = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        private const string FreshGuid = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

        private readonly List<string> logLines = new List<string>();
        private readonly Func<string, string, bool> savedLinkRule;

        public ChainGhostFreshLaunchTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.ResetRateLimitsForTesting();
            RecordingStore.ResetForTesting();
            RewindVesselHold.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            SessionSuppressionState.ResetForTesting();
            VesselGhoster.ResolveClaimedVesselForTesting = null;
            savedLinkRule = VesselLaunchIdentity.GuidLinkRule;
            VesselLaunchIdentity.GuidLinkRule = null;
        }

        public void Dispose()
        {
            VesselLaunchIdentity.GuidLinkRule = savedLinkRule;
            VesselGhoster.ResolveClaimedVesselForTesting = null;
            GhostPlaybackLogic.SetIsGhostedOverride(null);
            SceneEntryVesselScope.SceneEntryFreshRolloutVesselPid = 0;
            SessionSuppressionState.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            RecordingStore.ResetForTesting();
            RewindVesselHold.ResetForTesting();
            ParsekLog.ResetRateLimitsForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ---------------------------------------------------------------- builders

        private static GhostChain StationChain(string launchGuid)
        {
            var chain = new GhostChain
            {
                OriginalVesselPid = Station,
                LaunchGuid = launchGuid,
                SpawnUT = 8951.5,
                GhostStartUT = 8949.268,
            };
            chain.Links.Add(new ChainLink { ut = 8949.268, interactionType = "MERGE", treeId = "8c677bba" });
            chain.AddClaimedVessel(Station, launchGuid, 8949.268);
            return chain;
        }

        private static Dictionary<uint, GhostChain> Feed(string launchGuid)
        {
            return new Dictionary<uint, GhostChain> { { Station, StationChain(launchGuid) } };
        }

        private sealed class FakeVessel : IClaimedVesselRemovalTarget
        {
            internal readonly List<string> Calls = new List<string>();
            public uint PersistentId { get { return Station; } }
            public string VesselName { get { return "Kerbal X"; } }
            public List<string> DetachCrew() { Calls.Add("detach"); return new List<string>(); }
            public void Destroy() { Calls.Add("destroy"); }
            public bool ReleaseCrew(string name) { return false; }
            public int ReattachCrew() { Calls.Add("reattach"); return 0; }
        }

        private static FakeVessel LiveOnStationPid(string liveGuid)
        {
            var vessel = new FakeVessel();
            VesselGhoster.ResolveClaimedVesselForTesting = pid => pid == Station
                ? new VesselGhoster.ClaimedVesselForGhosting
                {
                    Name = "Kerbal X",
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

        // ---------------------------------------------------------------- the pure reason

        [Fact]
        public void NotHeldReason_FreshRollout_EvenWithNoGuids()
        {
            Assert.Equal(ParsekFlight.ChainClaimNotHeldFreshRollout,
                ParsekFlight.ResolveChainClaimNotHeldReason(Station, null, null, Station));
        }

        [Fact]
        public void NotHeldReason_DifferentKnownGuids_IsAnotherLaunch()
        {
            Assert.Equal(ParsekFlight.ChainClaimNotHeldOtherLaunch,
                ParsekFlight.ResolveChainClaimNotHeldReason(Station, StationGuid, FreshGuid, 0u));
        }

        [Fact]
        public void NotHeldReason_SameLaunchOrUnknownGuid_StaysHeld()
        {
            Assert.Null(ParsekFlight.ResolveChainClaimNotHeldReason(Station, StationGuid, StationGuid, 0u));
            Assert.Null(ParsekFlight.ResolveChainClaimNotHeldReason(Station, null, FreshGuid, 0u));
            Assert.Null(ParsekFlight.ResolveChainClaimNotHeldReason(Station, StationGuid, null, 0u));
            // Another scene's fresh rollout is not this vessel.
            Assert.Null(ParsekFlight.ResolveChainClaimNotHeldReason(Station, null, FreshGuid, Depot));
            Assert.Null(ParsekFlight.ResolveChainClaimNotHeldReason(0u, StationGuid, FreshGuid, 0u));
        }

        [Fact]
        public void NotHeldReason_GuidsJoinedByALinkRow_StayHeld()
        {
            // A Parsek spawn re-keys the vessel (a fresh Vessel.id linked to the recorded one):
            // still the claimed vessel, so it stays held.
            VesselLaunchIdentity.GuidLinkRule = (live, recorded) => live == FreshGuid && recorded == StationGuid;
            Assert.Null(ParsekFlight.ResolveChainClaimNotHeldReason(Station, StationGuid, FreshGuid, 0u));
        }

        // ---------------------------------------------------------------- the selection

        [Fact]
        public void Select_KeyOfAnotherLaunch_IsLeftOutWithItsReason()
        {
            var notHeld = new List<KeyValuePair<uint, string>>();
            List<uint> pids = ParsekFlight.SelectChainPidsToGhost(
                Station, StationChain(StationGuid), pid => FreshGuid, 0u, notHeld);

            Assert.Empty(pids);
            Assert.Single(notHeld);
            Assert.Equal(Station, notHeld[0].Key);
            Assert.Equal(ParsekFlight.ChainClaimNotHeldOtherLaunch, notHeld[0].Value);
            Assert.Contains(logLines, l => l.Contains("[Ghoster]")
                && l.Contains("Chain claim not held back: pid=3620499050")
                && l.Contains("reason=other-launch"));
        }

        [Fact]
        public void Select_KeySameLaunchOrUnknown_IsHeld()
        {
            Assert.Equal(new List<uint> { Station },
                ParsekFlight.SelectChainPidsToGhost(Station, StationChain(StationGuid), pid => StationGuid));
            Assert.Equal(new List<uint> { Station },
                ParsekFlight.SelectChainPidsToGhost(Station, StationChain(StationGuid), pid => null));
            Assert.Equal(new List<uint> { Station },
                ParsekFlight.SelectChainPidsToGhost(Station, StationChain(null), pid => FreshGuid));
        }

        [Fact]
        public void Select_GuidLessKeyOnTheFreshRollout_IsLeftOut()
        {
            var notHeld = new List<KeyValuePair<uint, string>>();
            List<uint> pids = ParsekFlight.SelectChainPidsToGhost(
                Station, StationChain(null), pid => FreshGuid, Station, notHeld);

            Assert.Empty(pids);
            Assert.Equal(ParsekFlight.ChainClaimNotHeldFreshRollout, notHeld[0].Value);
        }

        [Fact]
        public void Select_FoldedClaimStillJudgedOnItsOwnLaunch()
        {
            GhostChain chain = StationChain(StationGuid);
            chain.AddClaimedVessel(Depot, "cccccccccccccccccccccccccccccccc", 8000.0);

            List<uint> pids = ParsekFlight.SelectChainPidsToGhost(
                Station, chain, pid => pid == Depot ? FreshGuid : StationGuid);

            Assert.Equal(new List<uint> { Station }, pids);
        }

        // ---------------------------------------------------------------- the GC-2 gate follows

        [Fact]
        public void DisposalGate_AnotherLaunchOnTheClaimedPid_IsNotHeld()
        {
            GhostChain claiming;
            Assert.False(ClaimedVesselDisposalGate.IsHeldByCommittedFuture(
                Feed(StationGuid), Station, 400.0, pid => FreshGuid, out claiming));
            Assert.Null(claiming);
            Assert.True(ClaimedVesselDisposalGate.IsHeldByCommittedFuture(
                Feed(StationGuid), Station, 400.0, pid => StationGuid, out claiming));
            Assert.NotNull(claiming);
        }

        // ---------------------------------------------------------------- the rewind hold

        [Fact]
        public void RewindChainHolds_AnotherLaunchOnTheKey_IsNotHeld()
        {
            Assert.Empty(RewindVesselHold.CollectChainHolds(Feed(StationGuid), 400.0, pid => FreshGuid));
            List<ReFlyHoldEntry> held = RewindVesselHold.CollectChainHolds(Feed(StationGuid), 400.0, pid => StationGuid);
            Assert.Single(held);
            Assert.Equal(Station, held[0].Pid);
        }

        [Fact]
        public void HoldReload_TheFreshRolloutIsAnotherLaunch_EvenGuidLess()
        {
            var entry = new ReFlyHoldEntry { Pid = Station, LaunchGuid = null, FirstClaimUT = 8949.268 };
            Assert.Equal("other-launch", ReFlyInvokeHold.DecideReloadAction(
                entry, 400.0, alreadyGhosted: false, live: true, liveGuid: FreshGuid,
                hasRewindSaveCopy: true, liveIsFreshRollout: true));
            Assert.Equal("hold-live", ReFlyInvokeHold.DecideReloadAction(
                entry, 400.0, alreadyGhosted: false, live: true, liveGuid: FreshGuid,
                hasRewindSaveCopy: true, liveIsFreshRollout: false));
        }

        // ---------------------------------------------------------------- the flight chain feed

        // catches: the fresh launch ghosted at its own flight load (empty camera).
        [Fact]
        public void Feed_FreshLaunchOfTheClaimedCraft_StaysLive_ChainStaysActive()
        {
            FakeVessel fresh = LiveOnStationPid(FreshGuid);
            var ghoster = new VesselGhoster();

            int ghosted = Flight(ghoster).SpawnHost.FilterAndGhostChains(
                Feed(StationGuid), 400.0, out Dictionary<uint, GhostChain> active, out int exempt);

            Assert.Equal(0, ghosted);
            Assert.Equal(1, exempt);
            Assert.True(active.ContainsKey(Station));
            Assert.False(ghoster.IsGhosted(Station));
            Assert.Empty(fresh.Calls);
            Assert.Contains(logLines, l => l.Contains("[Ghoster]")
                && l.Contains("Chain vessel pid=3620499050 kept live: other-launch")
                && l.Contains("chainLaunch=" + StationGuid)
                && l.Contains("liveLaunch=" + FreshGuid));
            Assert.DoesNotContain(logLines, l => l.Contains("Ghosting vessel: pid=3620499050"));
        }

        [Fact]
        public void Feed_GuidLessClaim_FreshRolloutOfThisScene_StaysLive()
        {
            FakeVessel fresh = LiveOnStationPid(FreshGuid);
            SceneEntryVesselScope.SceneEntryFreshRolloutVesselPid = Station;
            var ghoster = new VesselGhoster();

            int ghosted = Flight(ghoster).SpawnHost.FilterAndGhostChains(
                Feed(null), 400.0, out Dictionary<uint, GhostChain> active, out int exempt);

            Assert.Equal(0, ghosted);
            Assert.False(ghoster.IsGhosted(Station));
            Assert.Empty(fresh.Calls);
            Assert.Contains(logLines, l => l.Contains("Chain vessel pid=3620499050 kept live: fresh-rollout"));
        }

        // Every doubt seals for the same launch: a guid-less claim and a vessel that did not
        // roll out fresh in this scene is ghosted, as is the claimed launch itself.
        [Fact]
        public void Feed_GuidLessClaim_NotAFreshRollout_IsGhosted()
        {
            FakeVessel live = LiveOnStationPid(FreshGuid);
            var ghoster = new VesselGhoster();

            int ghosted = Flight(ghoster).SpawnHost.FilterAndGhostChains(
                Feed(null), 400.0, out Dictionary<uint, GhostChain> active, out int exempt);

            Assert.Equal(1, ghosted);
            Assert.Equal(0, exempt);
            Assert.True(ghoster.IsGhosted(Station));
            Assert.Equal(new List<string> { "detach", "destroy" }, live.Calls);
        }

        [Fact]
        public void Feed_TheClaimedLaunchItself_IsGhosted()
        {
            FakeVessel station = LiveOnStationPid(StationGuid);
            var ghoster = new VesselGhoster();

            int ghosted = Flight(ghoster).SpawnHost.FilterAndGhostChains(
                Feed(StationGuid), 400.0, out Dictionary<uint, GhostChain> active, out int exempt);

            Assert.Equal(1, ghosted);
            Assert.True(ghoster.IsGhosted(Station));
            Assert.Equal(new List<string> { "detach", "destroy" }, station.Calls);
        }
    }
}
