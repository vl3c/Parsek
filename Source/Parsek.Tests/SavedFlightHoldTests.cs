using System;
using System.Collections.Generic;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// "Is this ship held back for a saved flight, and until when?" (<see cref="SavedFlightHold"/>,
    /// todo DESIGN-REVIEW-2026-12-23 X1-G1), driven through the question a route asks
    /// (<see cref="RouteEndpointChainHold.IsEndpointHeldLive"/>) over committed trees.
    /// </summary>
    [Collection("Sequential")]
    public class SavedFlightHoldTests : IDisposable
    {
        private const uint StationPid = 4242u;
        private const string StationGuid = "aaaaaaaabbbbccccddddeeeeeeeeeeee";
        private const string OtherLaunch = "11111111222233334444555555555555";
        private const string RespawnGuid = "99999999888877776666555555555555";
        private const uint RootUid = 5000u;
        private const uint TugPid = 77u;
        private const string TugGuid = "77777777222233334444555555555555";

        private readonly List<string> logLines = new List<string>();

        public SavedFlightHoldTests()
        {
            Reset();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            Reset();
        }

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            RewindVesselHold.ResetForTesting();
            VesselNameStore.ResetForTesting();
            PlaybackScopeTracker.Reset();
            SavedFlightHold.ResetForTesting();
            GhostPlaybackLogic.ResetLiveVesselsOverrideForTesting();
        }

        private static ConfigNode Snapshot(uint rootUid = RootUid)
        {
            var node = new ConfigNode("VESSEL");
            node.AddValue("sit", "ORBITING");
            node.AddValue("type", "Station");
            ConfigNode part = node.AddNode("PART");
            part.AddValue("name", "probeCoreOcto");
            part.AddValue("uid", rootUid.ToString());
            return node;
        }

        private static Recording Rec(string id, uint pid, string guid, double startUT, double endUT, TerminalState terminal)
        {
            return new Recording
            {
                RecordingId = id, VesselName = id, VesselPersistentId = pid, RecordedVesselGuid = guid,
                ExplicitStartUT = startUT, ExplicitEndUT = endUT, TerminalStateValue = terminal,
                VesselSnapshot = Snapshot(),
            };
        }

        // Commits the station's own saved flight and puts it in replay, as a rewind to before it does.
        private static Recording CommitStationFlight(
            double startUT = 1100.0, double endUT = 2000.0, TerminalState terminal = TerminalState.Orbiting,
            bool replays = true)
        {
            Recording rec = Rec("station-flight", StationPid, StationGuid, startUT, endUT, terminal);
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            if (replays)
                PlaybackScopeTracker.NotePlayhead(rec.RecordingId, startUT - 100.0, startUT);
            return rec;
        }

        private static RouteEndpoint Station(string guid = StationGuid, uint pid = StationPid, uint rootUid = RootUid)
            => new RouteEndpoint { VesselPersistentId = pid, LaunchGuid = guid, RootPartUId = rootUid, BodyName = "Kerbin" };

        private static bool Held(RouteEndpoint endpoint, double nowUT, out SavedFlightHold.Answer answer)
            => RouteEndpointChainHold.IsEndpointHeldLive(endpoint, nowUT, out answer);

        // catches X1-G1: a station a saved flight of its own still flies (no later dock claims it,
        // so no ghost chain does either) reading as lost after a rewind.
        [Fact]
        public void ShipASavedFlightStillFlies_IsHeldUntilThatFlightEnds()
        {
            Recording rec = CommitStationFlight();

            Assert.True(Held(Station(), 1200.0, out SavedFlightHold.Answer answer));
            Assert.Equal(2000.0, answer.UntilUT);
            Assert.Equal(SavedFlightHold.Source.Recording, answer.Source);
            Assert.Equal(rec.RecordingId, answer.RecordingId);
            // Before the saved flight begins the ship is out of the world too.
            Assert.True(Held(Station(), 1050.0, out _));
            Assert.Contains(logLines, l => l.Contains("[SavedFlightHold]")
                && l.Contains("Saved flights that use the ship: pid=4242") && l.Contains("claims=1[Recording@2000.0/station-flight]"));
        }

        // The return is due and has not happened (a blocked or warp-deferred spawn): still held,
        // with no date. Once the end spawned the ship, a ship that is missing again is lost.
        [Fact]
        public void PastTheSavedFlightsEnd_HeldOnlyWhileTheShipIsStillDue()
        {
            Recording rec = CommitStationFlight();
            Assert.True(Held(Station(), 2500.0, out SavedFlightHold.Answer due));
            Assert.True(double.IsNaN(due.UntilUT));

            rec.VesselSpawned = true;
            Assert.False(Held(Station(), 2500.0, out _));
        }

        // catches: a ship whose own flight the player rewound reading as lost. The rewind marks that
        // recording so its ship is never there twice, and the end spawn lifts the mark while the
        // ship is out of the world, so the ship does come back (flight IR-15 2026-12-23_0846).
        [Fact]
        public void ShipWhoseOwnFlightWasRewound_IsHeldWhileItIsOutOfTheWorld()
        {
            Recording rec = CommitStationFlight();
            rec.SpawnSuppressedByRewind = true;
            rec.SpawnSuppressedByRewindReason = ParsekScenario.RewindSpawnSuppressionReasonSameRecording;
            var live = new List<(uint pid, string guid)>();
            GhostPlaybackLogic.SetLiveVesselsOverrideForTesting(() => live);

            Assert.True(Held(Station(), 1200.0, out SavedFlightHold.Answer answer));
            Assert.Equal(2000.0, answer.UntilUT);
            // A relaunch of the same craft file is another ship.
            live.Add((StationPid, OtherLaunch));
            Assert.True(Held(Station(), 1200.0, out _));
            // Mirror: the ship itself is in the world, so its flight's end brings no second one.
            live.Add((StationPid, StationGuid));
            Assert.False(Held(Station(), 1200.0, out _));
        }

        // Mirror: the saved timeline does not bring these ships back, so they are lost.
        [Theory]
        [InlineData(TerminalState.Destroyed)]
        [InlineData(TerminalState.Recovered)]
        public void ShipTheSavedFlightDestroysOrRecovers_IsNotHeld(TerminalState terminal)
        {
            CommitStationFlight(terminal: terminal);
            Assert.False(Held(Station(), 1200.0, out _));
        }

        // Mirror: the player recovered the ship after its saved flight, so no end spawn brings it back.
        [Fact]
        public void ShipRecoveredAfterItsSavedFlight_IsNotHeld()
        {
            Recording rec = CommitStationFlight();
            Ledger.AddAction(new GameAction
            {
                UT = 2600.0, Type = GameActionType.FundsEarning, RecordingId = rec.RecordingId,
                FundsSource = FundsEarningSource.Recovery, FundsAwarded = 1000f,
            });
            Assert.False(Held(Station(), 1200.0, out _));
        }

        // catches a route that waits without end: the ship's end spawn failed its last try, or its
        // orbit was latched as unsafe, so nothing brings it back until the next load.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ShipWhoseEndSpawnWasGivenUp_IsNotHeld(bool unsafeOrbit)
        {
            Recording rec = CommitStationFlight();
            if (unsafeOrbit) rec.TerminalSpawnCannotSpawnSafely = true;
            else rec.SpawnAttempts = VesselSpawner.MaxSpawnAttempts;
            Assert.False(Held(Station(), 2500.0, out _));

            SavedFlightHold.ResetForTesting();
            rec.TerminalSpawnCannotSpawnSafely = false;
            rec.SpawnAttempts = VesselSpawner.MaxSpawnAttempts - 1;
            Assert.True(Held(Station(), 2500.0, out _));
        }

        // Mirror: another flight destroyed the ship later (the row names the ship's recording), so
        // no end spawn brings it back and the route's end is lost, not held.
        [Fact]
        public void ShipAnotherFlightDestroyedLater_IsNotHeld()
        {
            Recording rec = CommitStationFlight();
            Assert.True(Held(Station(), 1200.0, out _));

            Ledger.AddAction(new GameAction
            {
                UT = 2600.0, Type = GameActionType.VesselDestroyed, RecordingId = "tug-flight",
                LostRecordingId = rec.RecordingId, LostVesselGuid = StationGuid,
            });
            SavedFlightHold.ResetForTesting();
            Assert.False(Held(Station(), 1200.0, out _));
        }

        // Mirror: plain forward play. An orbital flight's end can lie ahead of the present, but a
        // flight that does not replay brings nothing back, so a station lost in play is lost.
        [Fact]
        public void ForwardPlay_TheFlightDoesNotReplay_IsNotHeld()
        {
            CommitStationFlight(startUT: 100.0, endUT: 5000.0, replays: false);
            Assert.False(Held(Station(), 1200.0, out _));
        }

        // A persistentId is craft-baked: another launch of the same craft is another ship; an
        // unknown guid on either side is no evidence and keeps the hold.
        [Fact]
        public void LaunchIdentityDecidesWhichShipItIs()
        {
            CommitStationFlight();
            Assert.False(Held(Station(guid: OtherLaunch), 1200.0, out _));
            Assert.True(Held(Station(guid: null), 1200.0, out _));
            Assert.False(Held(Station(pid: 0u, guid: null, rootUid: 0u), 1200.0, out _));

            // An endpoint that named the ship under the identity an earlier return gave it.
            RouteEndpoint respawned = Station(guid: RespawnGuid, pid: 9001u, rootUid: 6000u);
            Assert.False(Held(respawned, 1200.0, out _));
            Assert.True(VesselNameStore.AddLink(RespawnGuid, StationGuid, VesselIdentityLinkKind.Spawn, "test"));
            Assert.True(Held(respawned, 1200.0, out _));
        }

        // The station's own flight ended long ago; a tug of another saved flight docks to it at
        // 1500 and brings it to its new place at 3000.
        private static RecordingTree CommitTugFlight(TerminalState terminal)
        {
            var tree = new RecordingTree { Id = "tree-tug", TreeName = "Tug" };
            Recording tug = Rec("tug", TugPid, TugGuid, 1300.0, 1500.0, TerminalState.Docked);
            tug.TreeId = tree.Id;
            tree.RootRecordingId = tug.RecordingId;
            var (bp, stack) = ParsekFlight.BuildMergeBranchData(
                new List<string> { "tug" }, tree.Id, 1500.0, BranchPointType.Dock, TugPid, "Tug stack",
                branchPartnerPid: StationPid, branchPartnerGuid: StationGuid);
            tug.ChildBranchPointId = bp.Id;
            tree.BranchPoints.Add(bp);
            stack.TreeId = tree.Id;
            stack.RecordedVesselGuid = TugGuid;
            stack.ExplicitEndUT = 3000.0;
            stack.TerminalStateValue = terminal;
            stack.VesselSnapshot = Snapshot();
            tree.Recordings[tug.RecordingId] = tug;
            tree.Recordings[stack.RecordingId] = stack;
            RecordingStore.AddCommittedInternal(tug);
            RecordingStore.AddCommittedInternal(stack);
            RecordingStore.AddCommittedTreeForTesting(tree);
            return tree;
        }

        // The ghost chain's hold (ROUTE-ENDPOINT-CHAIN-GHOST-PROXIMITY-REBIND) answers first: the
        // station's own flight ends at 2000, but the tug's holds it until 3000.
        [Fact]
        public void ShipALaterFlightDocksWith_IsHeldUntilThatFlightEnds()
        {
            CommitStationFlight(endUT: 1200.0);
            CommitTugFlight(TerminalState.Orbiting);

            Assert.True(Held(Station(), 1250.0, out SavedFlightHold.Answer answer));
            Assert.Equal(3000.0, answer.UntilUT);
            Assert.Equal(SavedFlightHold.Source.Chain, answer.Source);
        }

        // Mirror: a later flight takes the station down, and part of that flight survives, so its
        // chain holds the station's own end spawn back for good: the station never returns.
        [Fact]
        public void ShipALaterFlightTakesDown_IsNotHeld()
        {
            CommitStationFlight(endUT: 1200.0);
            RecordingTree tree = CommitTugFlight(TerminalState.Destroyed);
            Recording survivor = Rec("tug-probe", 88u, OtherLaunch, 1300.0, 1400.0, TerminalState.Orbiting);
            survivor.TreeId = tree.Id;
            tree.Recordings[survivor.RecordingId] = survivor;
            RecordingStore.AddCommittedInternal(survivor);
            Assert.False(Held(Station(), 1150.0, out _));
        }

        // A flight of which nothing survives makes no chain (GhostChainWalker.IsTreeFullyTerminated),
        // so the station's own flight still puts it back at its end.
        [Fact]
        public void ShipALaterFlightOfWhichNothingSurvivesDocksWith_IsHeldUntilItsOwnFlightEnds()
        {
            CommitStationFlight(endUT: 1200.0);
            CommitTugFlight(TerminalState.Destroyed);
            Assert.True(Held(Station(), 1150.0, out SavedFlightHold.Answer answer));
            Assert.Equal(1200.0, answer.UntilUT);
            Assert.Equal(SavedFlightHold.Source.Recording, answer.Source);
        }

        // A derelict held back for a rescue comes back at the pickup.
        [Fact]
        public void DerelictHeldForARescue_IsHeldUntilThePickup()
        {
            Hold(StationPid, StationGuid, ReFlyInvokeHold.EvidenceRescue, 1800.0, Snapshot());
            Assert.True(Held(Station(), 1200.0, out SavedFlightHold.Answer answer));
            Assert.Equal(1800.0, answer.UntilUT);
            Assert.Equal(SavedFlightHold.Source.Rescue, answer.Source);
            // Still listed past the pickup: its release is due.
            Assert.True(Held(Station(), 1900.0, out answer));
            Assert.True(double.IsNaN(answer.UntilUT));
        }

        // An end that was docked inside the held stack, or a start-docked origin whose pid was
        // never known, is found by its root part in the stack's saved copy.
        [Fact]
        public void EndDockedInsideAHeldStack_IsFoundByItsRootPart()
        {
            Recording stack = Rec("stack-flight", TugPid, TugGuid, 1100.0, 2400.0, TerminalState.Orbiting);
            RecordingStore.AddRecordingWithTreeForTesting(stack);
            PlaybackScopeTracker.NotePlayhead(stack.RecordingId, 1000.0, 1100.0);
            RouteEndpoint origin = Station(pid: 0u, guid: null);
            Assert.False(Held(origin, 1200.0, out _));

            Hold(TugPid, TugGuid, ReFlyInvokeHold.EvidenceFlies, 1100.0, Snapshot(RootUid));
            Assert.True(Held(origin, 1200.0, out SavedFlightHold.Answer answer));
            Assert.Equal(2400.0, answer.UntilUT);
        }

        private static void Hold(uint pid, string guid, string evidence, double firstClaimUT, ConfigNode snapshot)
        {
            RewindVesselHold.Replace(new List<RewindVesselHold.Hold>
            {
                new RewindVesselHold.Hold
                {
                    Entry = new ReFlyHoldEntry { Pid = pid, LaunchGuid = guid, Evidence = evidence, FirstClaimUT = firstClaimUT, RecordingId = "r" },
                    VesselName = "held", Snapshot = snapshot,
                },
            }, "test");
        }

        // ---------- the decision ----------

        private static SavedFlightHold.Claim Claim(
            SavedFlightHold.Source source, double returnUT, bool comesBack = true, bool pending = false)
            => new SavedFlightHold.Claim
            {
                Source = source, ReturnUT = returnUT, ComesBack = comesBack, Pending = pending, RecordingId = "r" + returnUT,
            };

        [Fact]
        public void Decide_OrderOfTheClaims()
        {
            const SavedFlightHold.Source chain = SavedFlightHold.Source.Chain;
            const SavedFlightHold.Source recording = SavedFlightHold.Source.Recording;
            double Until(params SavedFlightHold.Claim[] claims)
                => SavedFlightHold.Decide(claims, 1000.0, out SavedFlightHold.Answer a) ? a.UntilUT : -1.0;

            Assert.Equal(-1.0, Until());
            Assert.False(SavedFlightHold.Decide(null, 1000.0, out _));
            Assert.Equal(3000.0, Until(Claim(recording, 2000.0), Claim(chain, 3000.0)));
            Assert.Equal(2000.0, Until(Claim(recording, 2500.0), Claim(recording, 2000.0)));
            // A chain that ends the ship and is still ahead: the ship never comes back.
            Assert.Equal(-1.0, Until(Claim(recording, 2000.0), Claim(chain, 3000.0, comesBack: false)));
            Assert.Equal(2000.0, Until(Claim(recording, 2000.0), Claim(chain, 900.0, comesBack: false)));
            // A date ahead beats a return that is due; a claim behind that is not due holds nothing.
            Assert.Equal(2000.0, Until(Claim(recording, 900.0, pending: true), Claim(recording, 2000.0)));
            Assert.True(double.IsNaN(Until(Claim(chain, 900.0, pending: true))));
            Assert.Equal(-1.0, Until(Claim(chain, 1000.0)));
        }
    }
}
