using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    // Two launches of one craft file share its vessel number. When both wait for a saved flight, or one waits while the
    // player flies a new launch of the craft, each is drawn, is on the map and relays (flight recorder design 14.1, todo
    // SECOND-REWIND-LOSES-HELD-SHIPS).
    [Collection("Sequential")]
    public class TwoLaunchesOfOneCraftWaitTests : IDisposable
    {
        private const uint Craft = 2710523400u;
        private const string LaunchA = "aaaaaaaa00000000000000000000000a", LaunchB = "bbbbbbbb00000000000000000000000b",
            LaunchC = "cccccccc00000000000000000000000c";

        private readonly List<string> logLines = new List<string>();

        public TwoLaunchesOfOneCraftWaitTests()
        {
            Reset();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            GhostPlaybackLogic.SetVesselExistsOverrideForTesting(pid => false);
        }

        public void Dispose() => Reset();

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            RewindVesselHold.ResetForTesting();
            VesselNameStore.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            GhostPlaybackLogic.ResetVesselExistsOverride();
            ParsekScenario.ResetInstanceForTesting();
            EffectiveState.ResetCachesForTesting();
            GhostMapPresence.ResetForTesting();
        }

        private static ConfigNode Copy(string launch)
        {
            var node = new ConfigNode("VESSEL");
            node.AddValue("pid", launch);
            node.AddValue("name", "Relay " + launch[0]);
            return node;
        }

        private static RewindVesselHold.Hold Hold(string launch, double firstUse) => new RewindVesselHold.Hold
        {
            Entry = new ReFlyHoldEntry { Pid = Craft, LaunchGuid = launch, FirstClaimUT = firstUse },
            VesselName = "Relay " + launch[0], Snapshot = Copy(launch),
        };

        // A flight scene that holds launch A back under the craft's number, as the load of a flight does for the first hold.
        private static ParsekFlight SceneHolding(string launch, params RewindVesselHold.Hold[] holds)
        {
            RewindVesselHold.Replace(holds.ToList(), "test");
            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            host.activeGhostChains = new Dictionary<uint, GhostChain>();
            typeof(ParsekFlight).GetField("reFlyInvokeHolds", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(host, new Dictionary<uint, ChainClaimedVessel>());
            host.vesselGhoster = new VesselGhoster();
            if (launch != null)
            {
                RewindVesselHold.Hold first = holds.First(h => h.Entry.LaunchGuid == launch);
                Assert.True(host.vesselGhoster.TrackHeldVesselWithoutLiveVessel(Craft, first.VesselName, first.Snapshot));
                host.reFlyInvokeHolds[Craft] = first.Entry.ToClaim();
            }
            return host;
        }

        private static string[] Siblings(ParsekFlight host, double ut)
        {
            var wanted = new Dictionary<string, RewindVesselHold.Hold>();
            host.PlaybackHost.CollectSiblingHolds(ut, wanted);
            return wanted.Values.Select(h => h.Entry.LaunchGuid).ToArray();
        }

        // catches: only the first of the two drawn, for the whole flight scene.
        [Fact]
        public void TheSecondWaitingLaunch_IsDrawnBesideTheFirst_UntilItsOwnFirstUse()
        {
            ParsekFlight host = SceneHolding(LaunchA, Hold(LaunchA, 900), Hold(LaunchB, 500));
            Assert.Equal(new[] { LaunchB }, Siblings(host, 100));
            Assert.Equal(new[] { LaunchB }, Siblings(host, 499));
            Assert.Empty(Siblings(host, 500));
        }

        [Fact]
        public void OneWaitingLaunch_IsLeftToTheOldPath()
        {
            Assert.Empty(Siblings(SceneHolding(LaunchA, Hold(LaunchA, 900)), 100));
            Assert.Empty(Siblings(SceneHolding(null, Hold(LaunchA, 900)), 100));
        }

        // catches: the ship drawn twice, by its stand-in and by a replay of its own flight.
        [Fact]
        public void TheSecondLaunch_IsLeftToARecordingThatDrawsIt()
        {
            ParsekFlight host = SceneHolding(LaunchA, Hold(LaunchA, 900), Hold(LaunchB, 500));
            var rec = new Recording
            {
                RecordingId = "b", VesselName = "Relay b", VesselPersistentId = Craft, RecordedVesselGuid = LaunchB,
                ExplicitStartUT = 200, ExplicitEndUT = 300,
            };
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            Assert.Empty(Siblings(host, 250));
            rec.RecordedVesselGuid = LaunchC;
            EffectiveState.ResetCachesForTesting();
            Assert.Equal(new[] { LaunchB }, Siblings(host, 250));
        }

        // The number is taken by a real ship: a launch of the same craft the player flies now.
        [Theory]
        [InlineData(false, null, true, LaunchB, false, true)]
        [InlineData(false, null, true, null, true, true)]     // fresh from the editor: always a launch of its own
        [InlineData(false, null, true, LaunchA, false, false)]
        [InlineData(false, null, true, null, false, false)]   // unknown launch: the same ship, as everywhere
        [InlineData(false, null, false, null, false, false)]
        [InlineData(true, LaunchB, false, null, false, true)]
        [InlineData(true, LaunchA, true, LaunchB, true, false)] // held under the number itself
        [InlineData(true, null, false, null, false, false)]
        public void WhoHasTheNumber(bool held, string heldGuid, bool live, string liveGuid, bool fresh, bool another)
            => Assert.Equal(another, ParsekFlightPlaybackHost.AnotherLaunchHasTheNumber(
                Hold(LaunchA, 900).Entry, held, heldGuid, live, liveGuid, fresh));

        // The whole pass: the ghost, its place on the map and its relay come and go together, and one that is drawn stays
        // when the launch that had the number is gone. The copy here has no place to stand at, so no model is built.
        [Fact]
        public void ThePass_KeepsOneStandInPerLaunch()
        {
            ParsekFlight host = SceneHolding(LaunchA, Hold(LaunchB, 500), Hold(LaunchA, 50));
            host.PlaybackHost.UpdateClaimedVesselHoldGhosts(100);    // A's own first use is over
            ParsekFlight.ClaimedVesselHoldGhostState b = Assert.Single(host.PlaybackHost.siblingHoldGhosts).Value;
            Assert.Equal(LaunchB, b.mapHold.Entry.LaunchGuid);
            Assert.Equal("Relay b", b.vesselName);
            Assert.Contains(logLines, l => l.Contains("Waiting ship drawn beside another launch of its craft: pid=2710523400 launch=" + LaunchB));

            b.buildFailed = false;
            Recording Flight(uint pid, string launch) => new Recording { VesselPersistentId = pid, RecordedVesselGuid = launch };
            Assert.True(host.PlaybackHost.HoldGhostDraws(Flight(Craft, LaunchB)));
            Assert.False(host.PlaybackHost.HoldGhostDraws(Flight(Craft, LaunchC)));
            // The stand-in is the ship Parsek put back for launch C's flight, which has another number.
            Assert.False(host.PlaybackHost.HoldGhostDraws(Flight(77u, LaunchC)));
            Assert.True(VesselNameStore.AddLink(LaunchB, LaunchC, VesselIdentityLinkKind.Spawn, "test"));
            Assert.True(host.PlaybackHost.HoldGhostDraws(Flight(77u, LaunchC)));
            Assert.True(host.PlaybackHost.ShowsHeldShipOfChainOnMap(
                new GhostChain { OriginalVesselPid = Craft, LaunchGuid = LaunchB, GhostStartUT = 500 }, 100));

            host.vesselGhoster.ReleaseHeldVessel(Craft);
            host.reFlyInvokeHolds.Clear();
            host.PlaybackHost.UpdateClaimedVesselHoldGhosts(200);
            Assert.Same(b, Assert.Single(host.PlaybackHost.siblingHoldGhosts).Value);
            host.PlaybackHost.UpdateClaimedVesselHoldGhosts(500);
            Assert.Empty(host.PlaybackHost.siblingHoldGhosts);
        }

        // catches: a docking of launch B drawn with the copy the scene keeps of launch A.
        [Fact]
        public void AChainOfTheOtherLaunch_DoesNotBorrowTheHeldCopy()
        {
            ParsekFlight host = SceneHolding(LaunchA, Hold(LaunchA, 900));
            var chain = new GhostChain { OriginalVesselPid = 5150u, LaunchGuid = LaunchC, GhostStartUT = 800, SpawnUT = 2000 };
            chain.AddClaimedVessel(Craft, LaunchB, 800);
            host.activeGhostChains[5150u] = chain;
            var offered = new List<GhostCommNetCandidate>();
            host.PlaybackHost.OfferHeldShipsToCommNet(offered, 100);
            Assert.Equal(LaunchA, Assert.Single(offered).LaunchGuid);
        }

        // catches: one relay for two waiting satellites of one craft, in the Tracking Station too.
        [Fact]
        public void BothLaunchesRelay_EachOnce()
        {
            var holds = new List<RewindVesselHold.Hold> { Hold(LaunchA, 900), Hold(LaunchB, 500), Hold(LaunchC, 700), Hold(LaunchB, 500) };
            var offered = new List<GhostCommNetCandidate>();
            GhostCommNetDerivation.AddRewindHolds(offered, holds, (pid, guid) => false, 100);
            Assert.Equal(new[] { LaunchA, LaunchB, LaunchC }, offered.Select(c => c.LaunchGuid));
            Assert.Equal(3, offered.Select(c => c.Key).Distinct().Count());
            Assert.Equal(GhostCommNetMath.ChainKey(Craft), offered[0].Key);
        }

        // The map keeps one vessel per key; the second launch gets a key of its own and finds it again.
        [Fact]
        public void TheMapKey_IsTheCraftsNumber_OrAFreeOneBesideAnotherLaunch()
        {
            var listed = new Dictionary<uint, ReFlyHoldEntry>();
            var taken = new Dictionary<uint, string>();
            uint Key(string launch) => GhostMapPresence.HeldShipKeyFor(
                Hold(launch, 900).Entry, listed, k => taken.ContainsKey(k), k => taken[k]);

            Assert.Equal(Craft, Key(LaunchA));
            listed[Craft] = Hold(LaunchA, 900).Entry;
            taken[Craft] = LaunchA;
            Assert.Equal(Craft, Key(LaunchA));

            uint second = Key(LaunchB);
            Assert.NotEqual(Craft, second);
            Assert.NotEqual(0u, second);
            listed[second] = Hold(LaunchB, 900).Entry;
            taken[second] = LaunchB;
            Assert.Equal(second, Key(LaunchB));
            uint third = Key(LaunchC);
            Assert.DoesNotContain(third, listed.Keys);

            // The first one goes; the second keeps its vessel.
            listed.Remove(Craft);
            taken.Remove(Craft);
            Assert.Equal(second, Key(LaunchB));
            Assert.Equal(Craft, Key(LaunchC));
        }

        // catches: the target marker of the one launch put on the hull of the other, or on none at all
        // (the drawn stand-in was matched to its map vessel by the craft's number alone).
        [Fact]
        public void ADrawnStandIn_FindsTheMapVesselOfItsOwnLaunch()
        {
            var listed = new Dictionary<uint, ReFlyHoldEntry>();
            string chainLaunch = null;
            uint Shown(string launch) => GhostMapPresence.ShownKeyOf(Craft, launch, listed, k => chainLaunch);

            // Only a ghost chain's: the same launch's, or one nobody knows.
            Assert.Equal(Craft, Shown(LaunchA));
            chainLaunch = LaunchB;
            Assert.Equal(0u, Shown(LaunchA));
            Assert.Equal(Craft, Shown(LaunchB));

            listed[Craft] = Hold(LaunchA, 900).Entry;
            listed[uint.MaxValue] = Hold(LaunchB, 900).Entry;
            Assert.Equal(Craft, Shown(LaunchA));
            Assert.Equal(uint.MaxValue, Shown(LaunchB));
            Assert.Equal(0u, Shown(LaunchC));
        }

        // catches: the pass fed with one of the two lists of waiting ships only.
        [Fact]
        public void TheMarkerPass_GetsBothListsOfWaitingShips()
        {
            string body = FarWatchSource.Body(
                FarWatchSource.Strip(FarWatchSource.Read("Controllers", "ParsekFlight.cs")), "void LateUpdate()");
            int at = body.IndexOf("GhostHullMarkerPass.Run(", StringComparison.Ordinal);
            string call = body.Substring(at, body.IndexOf(");", at, StringComparison.Ordinal) - at);
            Assert.Contains("PlaybackHost.claimedVesselHoldGhosts", call);
            Assert.Contains("PlaybackHost.siblingHoldGhosts", call);
        }

        // A ghost chain's stand-in under the number: the same ship's shows it, another launch's says nothing.
        [Theory]
        [InlineData(LaunchA, true)]
        [InlineData(null, true)]
        [InlineData(LaunchB, false)]
        public void TheMapKey_BesideAGhostChainsStandIn(string standInLaunch, bool waitsForIt)
        {
            uint key = GhostMapPresence.HeldShipKeyFor(Hold(LaunchA, 900).Entry,
                new Dictionary<uint, ReFlyHoldEntry>(), k => k == Craft, k => standInLaunch);
            Assert.Equal(waitsForIt, key == 0u);
            Assert.NotEqual(Craft, key);
        }
    }
}
