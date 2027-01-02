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

        private static Recording Saved(string id, double start, double end, bool shown = true,
            TerminalState ends = TerminalState.Orbiting, string launch = LaunchA)
        {
            var rec = new Recording
            {
                RecordingId = id, VesselName = "Relay a", VesselPersistentId = Craft, RecordedVesselGuid = launch,
                ExplicitStartUT = start, ExplicitEndUT = end, TerminalStateValue = ends, PlaybackEnabled = shown,
            };
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            EffectiveState.ResetCachesForTesting();
            return rec;
        }

        private static string HideReason(RewindVesselHold.Hold hold, double ut) => GhostMapPresence.DecideHeldShipHideReason(
            hold, ut, (pid, guid) => false,
            (pid, guid) => ClaimedVesselHoldGhost.CoveredByRecording(pid, guid, EffectiveState.ComputeERS(), ut));

        // The player hides the flight the ship waits for (todo HIDDEN-FLIGHT-HIDES-THE-WAITING-SHIP). The Tracking Station
        // and the Space Center view ask the same question.
        // catches: the ship gone from the hidden flight's start to the next drawn one.
        [Fact]
        public void TheFirstUseIsAHiddenFlight_TheShipStandsUntilItsNextDrawnOne()
        {
            RewindVesselHold.Hold hold = Hold(LaunchA, 500);
            Recording hidden = Saved("hidden", 500, 600, shown: false);
            Saved("of another launch", 700, 750, launch: LaunchC);
            Assert.Equal("claimed", HideReason(hold, 500));       // no drawn flight of this ship follows
            Saved("next", 900, 1000);
            foreach (double ut in new double[] { 100, 500, 550, 700, 899 })
                Assert.Null(HideReason(hold, ut));
            Assert.Equal("claimed", HideReason(hold, 900));
            Assert.Contains(logLines, l => l.Contains("Held ship looks past a hidden flight: pid=2710523400 \"Relay a\" firstUseUT=500.0 hidden id=hidden next drawn id=next startUT=900.0"));

            // Inside another ship from there on, which may be drawn with this one in it.
            hidden.TerminalStateValue = TerminalState.Docked;
            Assert.Equal("claimed", HideReason(hold, 550));
            hidden.TerminalStateValue = TerminalState.Orbiting;
            hold.Entry.Evidence = ReFlyInvokeHold.EvidenceRescue;
            Assert.Equal("claimed", HideReason(hold, 550));
            hold.Entry.Evidence = null;
            // Shown again, it takes the ship over.
            hidden.PlaybackEnabled = true;
            Assert.Equal("claimed", HideReason(hold, 550));
        }

        // The ship Parsek put back flies on under a number of its own; only the hidden flight's mark names that flight.
        [Fact]
        public void TheNextDrawnFlight_MayBeThePutBackShips()
        {
            Saved("hidden", 500, 600, shown: false).TerminalSpawnSupersededByRecordingId = "next";
            Saved("next", 900, 1000, launch: LaunchC).VesselPersistentId = 77u;
            EffectiveState.ResetCachesForTesting();
            Assert.Null(HideReason(Hold(LaunchA, 500), 899));
            Assert.Equal("claimed", HideReason(Hold(LaunchA, 500), 900));
        }

        // In the flight scene: the same ghost all the way, in a scene that began before the hidden flight and in one that
        // began during it. Its relay ends at the hidden flight, which relays where it really flew (design 15.6).
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void InFlight_TheStandInStaysThroughTheHiddenFlight(bool sceneBeganBefore)
        {
            Saved("hidden", 500, 600, shown: false);
            Saved("next", 900, 1000);
            ParsekFlight host = SceneHolding(sceneBeganBefore ? LaunchA : null, Hold(LaunchA, 500));
            ParsekFlight.ClaimedVesselHoldGhostState[] Shown(double ut)
            {
                host.PlaybackHost.UpdateClaimedVesselHoldGhosts(ut);
                return host.PlaybackHost.claimedVesselHoldGhosts.Values.Concat(host.PlaybackHost.siblingHoldGhosts.Values).ToArray();
            }
            int Relays(double ut)
            {
                var offered = new List<GhostCommNetCandidate>();
                host.PlaybackHost.OfferHeldShipsToCommNet(offered, ut);
                return offered.Count(c => c.Eligibility.Eligible);
            }

            ParsekFlight.ClaimedVesselHoldGhostState ghost = Assert.Single(Shown(sceneBeganBefore ? 499 : 550));
            if (sceneBeganBefore)
                Assert.Equal(1, Relays(499));
            foreach (double ut in new double[] { 551, 700, 899 })
            {
                Assert.Same(ghost, Assert.Single(Shown(ut)));
                Assert.Equal(900, ghost.mapHold.Entry.FirstClaimUT);
                Assert.Equal("next", ghost.mapHold.Entry.RecordingId);
                Assert.Equal(0, Relays(ut));
            }
            Assert.Empty(Shown(900));
            Assert.Equal(!sceneBeganBefore, logLines.Any(l => l.Contains("Waiting ship drawn past its hidden flight: pid=2710523400")));
        }

        // A docking the ghost chain claims comes before the next drawn flight: the joined ship has this one in it.
        [Theory]
        [InlineData(700, 700)]
        [InlineData(950, 900)]
        [InlineData(500, 900)]
        public void AClaimOfItsOwn_EndsTheWaitToo(double ownUse, double until)
        {
            Saved("hidden", 500, 600, shown: false);
            Saved("next", 900, 1000);
            SceneHolding(null, Hold(LaunchA, 500));
            var claim = new ChainClaimedVessel { Pid = Craft, LaunchGuid = LaunchA, FirstClaimUT = 500 };
            Assert.Equal(until, ParsekFlightPlaybackHost.LookPastHiddenFlights(claim, 550, ownUse).FirstClaimUT);
            Assert.Equal(until == 900 ? "next" : "dock",
                ParsekFlightPlaybackHost.LookPastHiddenFlights(claim, 550, ownUse, "dock").RecordingId);
            Assert.Equal(500, ParsekFlightPlaybackHost.LookPastHiddenFlights(claim, 499, ownUse).FirstClaimUT);
            claim.LaunchGuid = LaunchB;
            Assert.Equal(500, ParsekFlightPlaybackHost.LookPastHiddenFlights(claim, 550, ownUse).FirstClaimUT);
        }

        // B hidden, maybe D hidden after it, then the drawn Tug docks at 700 and the joined ship J flies on as the Tug; the
        // relay leaves it at 900. The docking is named by the last flight's mark, or by the branch point alone.
        private static void DockAfterHiddenFlights(bool second, bool byBranchPoint)
        {
            Recording last = Saved("B", 500, 600, shown: false);
            if (second)
            {
                last.TerminalSpawnSupersededByRecordingId = "D";
                last = Saved("D", 650, 680, shown: false);
            }
            if (!byBranchPoint)
                last.TerminalSpawnSupersededByRecordingId = "J";
            Recording joined = Saved("J", 700, 900, launch: LaunchC);
            joined.VesselPersistentId = 77u;
            joined.ParentBranchPointId = "dock";
            if (byBranchPoint)
                RecordingStore.CommittedTrees.First(t => t.Id == joined.TreeId).BranchPoints.Add(new BranchPoint
                {
                    Id = "dock", UT = 700, Type = BranchPointType.Dock, ChildRecordingIds = new List<string> { "J" },
                    TargetVesselPersistentId = Craft, TargetVesselGuid = LaunchA,
                });
            Saved("after undock", 900, 1000);
            EffectiveState.ResetCachesForTesting();
        }

        // catches: the stand-in on its old orbit beside the joined ship that has it inside, until its next own flight.
        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public void ADockingAfterTheHiddenFlight_EndsTheWaitInEveryView(bool second, bool byBranchPoint)
        {
            DockAfterHiddenFlights(second, byBranchPoint);
            Assert.Null(HideReason(Hold(LaunchA, 500), 699));
            Assert.Equal("claimed", HideReason(Hold(LaunchA, 500), 750));
            foreach (string held in new[] { LaunchA, null })
            {
                ParsekFlight host = SceneHolding(held, Hold(LaunchA, 500));
                int Shown(double ut)
                {
                    host.PlaybackHost.UpdateClaimedVesselHoldGhosts(ut);
                    return host.PlaybackHost.claimedVesselHoldGhosts.Count + host.PlaybackHost.siblingHoldGhosts.Count;
                }
                Assert.Equal(1, Shown(699));
                Assert.Equal(0, Shown(750));
            }
        }

        // catches: the stand-in beside the ship's own drawn flight, when Parsek put the ship back under another number two
        // hidden flights later and a docking follows that flight.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ADrawnFlightOfThePutBackShip_EndsTheWaitBeforeItsDocking(bool docksLater)
        {
            Saved("B", 500, 600, shown: false).TerminalSpawnSupersededByRecordingId = "C";
            Recording c = Saved("C", 610, 630, shown: false);
            c.TerminalSpawnSupersededByRecordingId = "D";
            c.ChildBranchPointId = "switch";
            Recording d = Saved("D", 650, 680, launch: LaunchB);
            d.VesselPersistentId = 88u;
            d.ParentBranchPointId = "switch";
            d.SwitchSegmentSessionId = "session";
            if (docksLater)
            {
                d.TerminalSpawnSupersededByRecordingId = "J";
                Recording joined = Saved("J", 700, 900, launch: LaunchC);
                joined.VesselPersistentId = 77u;
                joined.ParentBranchPointId = "dock";
            }
            Saved("another ship", 1000, 1100, launch: LaunchC).VesselPersistentId = 99u;
            EffectiveState.ResetCachesForTesting();
            Assert.Null(HideReason(Hold(LaunchA, 500), 649));
            Assert.Equal("claimed", HideReason(Hold(LaunchA, 500), 660));
            Assert.Equal("claimed", HideReason(Hold(LaunchA, 500), 690));
            Assert.Equal("claimed", HideReason(Hold(LaunchA, 500), 750));
        }

        // A docking of another launch of the craft says nothing about this one.
        [Fact]
        public void ADockingOfAnotherLaunch_LeavesTheWait()
        {
            DockAfterHiddenFlights(second: false, byBranchPoint: true);
            RecordingStore.CommittedTrees.SelectMany(t => t.BranchPoints).Single().TargetVesselGuid = LaunchB;
            Assert.Null(HideReason(Hold(LaunchA, 500), 750));
            Assert.Equal("claimed", HideReason(Hold(LaunchA, 500), 900));
        }

        // catches: the icon of the docking of one launch not drawn while the other waits under their number.
        [Fact]
        public void AChainOfTheOtherLaunch_GetsTheNumberOnTheMap()
        {
            Vessel MapVessel(uint ghostPid)
            {
                var vessel = (Vessel)FormatterServices.GetUninitializedObject(typeof(Vessel));
                vessel.persistentId = ghostPid;
                return vessel;
            }
            T Store<T>(string name) => (T)typeof(GhostMapPresence)
                .GetField(name, BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            var byKey = Store<Dictionary<uint, Vessel>>("vesselsByChainPid");
            var listed = Store<Dictionary<uint, ReFlyHoldEntry>>("heldShipPids");
            ReFlyHoldEntry waiting = Hold(LaunchB, 900).Entry;
            Vessel held = MapVessel(4343u);
            byKey[Craft] = held;
            listed[Craft] = waiting;
            Store<Dictionary<uint, ReFlyHoldEntry>>("heldShipByGhostPid")[4343u] = waiting;

            // Its own chain, or one of an unknown launch: the held ship shows it.
            Assert.False(GhostMapPresence.GiveChainItsNumber(new GhostChain { OriginalVesselPid = Craft, LaunchGuid = LaunchB }));
            Assert.False(GhostMapPresence.GiveChainItsNumber(new GhostChain { OriginalVesselPid = Craft }));
            Assert.False(GhostMapPresence.GiveChainItsNumber(new GhostChain { OriginalVesselPid = 77u, LaunchGuid = LaunchA }));
            Assert.Same(held, byKey[Craft]);

            Assert.True(GhostMapPresence.GiveChainItsNumber(new GhostChain { OriginalVesselPid = Craft, LaunchGuid = LaunchA }));
            Assert.False(byKey.ContainsKey(Craft));
            uint key = Assert.Single(listed).Key;
            Assert.Same(held, byKey[key]);
            Assert.True(GhostMapPresence.IsHeldShipListed(key));
            GhostMapPresence.TrackChainStandInForTesting(Craft, LaunchA, MapVessel(4444u));
            Assert.False(GhostMapPresence.IsHeldShipListed(Craft));
            Assert.Equal(key, GhostMapPresence.HeldShipKeyFor(waiting, listed, k => byKey.ContainsKey(k), k => LaunchA));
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
