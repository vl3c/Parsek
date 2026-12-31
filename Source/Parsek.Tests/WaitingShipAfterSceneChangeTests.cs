using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A replayed ship waits for its next flight, and no ghost of it reached its end in this scene, or that ghost had no
    /// model there (todo WAITING-SHIP-GONE-AFTER-A-SCENE-CHANGE): the wait starts without a model, which is built when
    /// the player comes near. Driven through the engine's real completion tail and the policy's real per-frame update.
    /// </summary>
    [Collection("Sequential")]
    public class WaitingShipAfterSceneChangeTests : IDisposable
    {
        private const string Guid = "cccccccc-0000-0000-0000-00000000000c";
        private readonly List<string> logLines = new List<string>();
        private readonly List<string> calls = new List<string>();
        private readonly ChainPauseCoastTests.StandingWorld world = new ChainPauseCoastTests.StandingWorld();
        private readonly List<int> built = new List<int>();
        private double ut;
        private bool laterDrawn;

        public WaitingShipAfterSceneChangeTests()
        {
            Reset();
            GhostPlaybackLogic.SetVesselExistsOverrideForTesting(pid => false);
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose() => Reset();

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            GhostPlaybackLogic.ResetVesselExistsOverride();
            RewindContext.ResetForTesting();
            ParsekScenario.SetInstanceForTesting(null);
            EffectiveState.ResetCachesForTesting();
            GhostMapPresence.ClearFlightMapPresenceState();
        }

        private static int IndexOf(Recording rec) => RecordingStore.CommittedRecordings.ToList().IndexOf(rec);

        private static TrajectoryPlaybackFlags Flags(Recording rec)
            => new TrajectoryPlaybackFlags { recordingId = rec.RecordingId, needsSpawn = false, chainEndUT = rec.EndUT };

        // The engine and policy of a scene that has just begun: no ghost anywhere.
        private GhostPlaybackEngine NewScene(out ParsekPlaybackPolicy policy)
        {
            var engine = new GhostPlaybackEngine(world)
            {
                DestroyGhostResourcesOverrideForTesting = state => { },
                ResolvePlaybackDistanceOverride = (i, traj, state, at) => world.Distance,
                ResolvePlaybackActiveVesselDistanceOverride = (i, traj, state, at) => world.Distance,
                SetStandingGhostVisibleOverrideForTesting = (state, visible) => { calls.Add("shown=" + visible); return true; },
                LoadKeptGhostOverrideForTesting = (i, state) =>
                {
                    built.Add(i);
                    state.ghost = ChainPauseCoastTests.FakeLoadedGhost();
                },
            };
            policy = ContinuationCoastSwitchChildTests.MakePolicy(
                engine, () => ut, () => 10f, () => -1, calls, () => laterDrawn);
            policy.CoastDistanceOverrideForTesting = (coast, at) => world.Distance;
            return engine;
        }

        // One frame past the end of the first flight.
        private void Frame(GhostPlaybackEngine engine, ParsekPlaybackPolicy policy, Recording first,
            TrajectoryPlaybackFlags flags, double at, bool completes = false)
        {
            ut = at;
            calls.Clear();
            engine.RunPastEndFrameTailForTesting(IndexOf(first), first, flags, ut, queueCompletion: completes);
            policy.UpdateContinuationCoasts();
        }

        [Theory]
        [InlineData(TerminalState.Landed)]
        [InlineData(TerminalState.Splashed)]
        public void SceneEnteredDuringTheWait_ShipIsBuiltWhenNear_AndHandedOver(TerminalState ending)
        {
            LandedShipBetweenFlightsTests.TwoFlights(true, ending, out Recording first, out Recording later);
            int fi = IndexOf(first);
            GhostPlaybackEngine engine = NewScene(out ParsekPlaybackPolicy policy);
            world.Distance = 500000;

            Frame(engine, policy, first, Flags(first), 1000, completes: true);
            Assert.True(policy.continuationCoasts["first"].Stands);
            Assert.Equal(5000.0, policy.continuationCoasts["first"].TakeoverUT);
            Assert.True(engine.StandsPastItsEnd(fi, first, ut));    // the flight map marks it at its end
            Assert.Empty(built);
            Assert.Empty(calls);
            Assert.Empty(GhostMapPresence.flightPendingMapVessels);

            world.Distance = 300;
            Frame(engine, policy, first, Flags(first), 1001);
            Frame(engine, policy, first, Flags(first), 1002);
            Assert.Equal(new[] { fi }, built);
            Assert.Contains("shown=True", calls);
            Assert.Contains(logLines, l => l.Contains("[Engine]") && l.Contains("Kept ghost built near the player: #" + fi)
                && l.Contains("id=first endUT=200.0 distance=300m"));

            laterDrawn = true;
            Frame(engine, policy, first, Flags(first), 5000.1);
            Assert.False(engine.HasGhost(fi));
            Assert.Empty(policy.continuationCoasts);
        }

        [Fact]
        public void GhostUnloadedByDistanceAtItsEnd_IsBuiltWhenThePlayerComesNear()
        {
            LandedShipBetweenFlightsTests.TwoFlights(true, TerminalState.Landed, out Recording first, out _);
            int fi = IndexOf(first);
            GhostPlaybackEngine engine = NewScene(out ParsekPlaybackPolicy policy);
            var unloaded = new GhostPlaybackState { vesselName = first.VesselName };
            engine.ghostStates[fi] = unloaded;
            world.Distance = 500000;
            Frame(engine, policy, first, Flags(first), 200.5, completes: true);
            Assert.Same(unloaded, policy.continuationCoasts["first"].State);
            Assert.Empty(built);
            world.Distance = 300;
            Frame(engine, policy, first, Flags(first), 201);
            Assert.Equal(new[] { fi }, built);
        }

        // catches: the ship seen twice, a hidden replay that comes back, and a ship that waits for a flight already under way.
        [Theory]
        [InlineData("later flight began", null)]
        [InlineData("skipped", "its replay is not shown")]
        [InlineData("hidden", "its replay is not shown")]
        [InlineData("real vessel", "a real vessel of it is already there")]
        [InlineData("held", "the stand-in ghost of the held ship draws it")]
        [InlineData("held, not drawn", "")]
        [InlineData("another ship held", "")]
        public void NothingWaits_WhenTheShipIsElseThereOrGone(string why, string logged)
        {
            LandedShipBetweenFlightsTests.TwoFlights(true, TerminalState.Landed, out Recording first, out _);
            GhostPlaybackEngine engine = NewScene(out ParsekPlaybackPolicy policy);
            TrajectoryPlaybackFlags flags = Flags(first);
            flags.skipGhost = why == "skipped";
            first.PlaybackEnabled = why != "hidden";
            if (why == "real vessel")
                GhostPlaybackLogic.SetVesselExistsOverrideForTesting(pid => pid == first.VesselPersistentId);
            if (why.Contains("held"))
                Hold(policy, why == "another ship held" ? 4243u : first.VesselPersistentId, buildFailed: why == "held, not drawn");

            Frame(engine, policy, first, flags, why == "later flight began" ? 5001 : 1000, completes: true);

            bool waits = logged == "";
            Assert.Equal(waits, policy.continuationCoasts.ContainsKey("first"));
            Assert.Equal(waits, engine.HasGhost(IndexOf(first)));
            Assert.Equal(!waits && logged != null, logLines.Any(l => l.Contains("Ship not kept waiting where no ghost ended")));
            if (!string.IsNullOrEmpty(logged))
                Assert.Contains(logLines, l => l.Contains("id=first until=5000.0: " + logged));
            Assert.DoesNotContain(logLines, l => l.Contains("No continuation coast for"));
        }

        private static void Hold(ParsekPlaybackPolicy policy, uint pid, bool buildFailed = false)
            => policy.host.PlaybackHost.claimedVesselHoldGhosts[pid] =
                new ParsekFlight.ClaimedVesselHoldGhostState { pid = pid, buildFailed = buildFailed };

        [Fact]
        public void StandInGhostThatComesDuringTheWait_KeepsTheModelUnbuilt()
        {
            LandedShipBetweenFlightsTests.TwoFlights(true, TerminalState.Landed, out Recording first, out _);
            GhostPlaybackEngine engine = NewScene(out ParsekPlaybackPolicy policy);
            world.Distance = 500000;
            Frame(engine, policy, first, Flags(first), 1000, completes: true);
            Hold(policy, first.VesselPersistentId);
            world.Distance = 300;
            Frame(engine, policy, first, Flags(first), 1001);
            Assert.Empty(built);
            // The stand-in keeps drawing until the ghost has a model, the flight map counts the ghost's marker at once.
            Assert.False(policy.DrawsShipPastItsEnd(first.VesselPersistentId, Guid, ut));
            Assert.True(policy.DrawsShipPastItsEnd(first.VesselPersistentId, Guid, ut, onMap: true));
        }

        [Fact]
        public void ShipInOrbit_CoastsWithItsMapVessel_AndIsBuiltWhenNear_NotAtWarp()
        {
            LandedShipBetweenFlightsTests.TwoFlights(true, TerminalState.Orbiting, out Recording first, out _);
            int fi = IndexOf(first);
            GhostPlaybackEngine engine = NewScene(out ParsekPlaybackPolicy policy);
            policy.PositionContinuationCoastOverrideForTesting = null;
            engine.LoadKeptGhostOverrideForTesting = (i, state) => built.Add(i);    // no model, so nothing is placed
            world.Distance = 500000;
            Frame(engine, policy, first, Flags(first), 1000, completes: true);
            Assert.False(policy.continuationCoasts["first"].Stands);
            Assert.Equal(new[] { fi }, GhostMapPresence.flightPendingMapVessels.Keys);
            Assert.Single(logLines.Where(l => l.Contains("Coasting ghost has no loaded visuals")));

            world.Distance = 300;
            engine.lastFrameWarpRate = 1000f;
            Frame(engine, policy, first, Flags(first), 1001);
            Assert.Empty(built);
            engine.lastFrameWarpRate = 1f;
            Frame(engine, policy, first, Flags(first), 1002);
            Assert.Equal(new[] { fi }, built);
        }

        // catches: a waiting ship with no model yet counted as 0 m away, so Watch took it for near: it left the player's
        // ship behind with no far watch and no check that the ship is safe.
        [Theory]
        [InlineData(TerminalState.Landed, false)]
        [InlineData(TerminalState.Landed, true)]
        [InlineData(TerminalState.Orbiting, false)]
        [InlineData(TerminalState.Orbiting, true)]
        public void WaitingShipWithoutAModel_IsAsFarForTheWatchAsItIs(TerminalState ending, bool heldLater)
        {
            LandedShipBetweenFlightsTests.TwoFlights(true, ending, out Recording first, out _);
            int fi = IndexOf(first);
            GhostPlaybackEngine engine = NewScene(out ParsekPlaybackPolicy policy);
            policy.PositionContinuationCoastOverrideForTesting = null;
            Assert.True(FarWatchDecisions.IsUnknownDistance(engine.KeepGhostWithoutModel(fi, first, Flags(first)).lastDistance));
            engine.ghostStates.Remove(fi);

            world.Distance = 500000;
            Frame(engine, policy, first, Flags(first), 1000, completes: true);
            GhostPlaybackState state = engine.ghostStates[fi];
            Assert.Equal(500000.0, state.lastDistance);
            Assert.False(WatchModeController.IsWithinWatchEntryRange(state.lastDistance));

            if (heldLater)
                Hold(policy, first.VesselPersistentId);
            world.Distance = 150000;
            Frame(engine, policy, first, Flags(first), 1001);
            Assert.Equal(150000.0, state.lastDistance);
            Assert.True(WatchModeController.IsWithinWatchEntryRange(state.lastDistance));
            Assert.Empty(built);
        }

        [Fact]
        public void ChainPauseInOrbit_SceneEnteredDuringIt_ShipCoasts()
        {
            Recording Piece(string id, double start, double end, int at)
            {
                Recording rec = ContinuationCoastSwitchChildTests.Ended(id, start, end, Guid);
                rec.ChainId = "chain";
                rec.ChainIndex = at;
                RecordingStore.AddRecordingWithTreeForTesting(rec);
                return rec;
            }
            Recording first = Piece("a", 100, 200, 0), next = Piece("b", 430, 500, 1);
            GhostPlaybackEngine engine = NewScene(out ParsekPlaybackPolicy policy);
            TrajectoryPlaybackFlags flags = Flags(first);
            flags.isMidChain = true;
            flags.chainEndUT = next.EndUT;
            Frame(engine, policy, first, flags, 300, completes: true);
            Assert.Equal(430.0, policy.continuationCoasts["a"].TakeoverUT);
        }

        // Two pieces of one flight, the first ended on the ground, the flight goes on at next.
        private static TrajectoryPlaybackFlags GroundPause(double nextStart, out Recording first, out Recording next)
        {
            Recording Piece(string id, double start, double end, int at)
            {
                Recording rec = LandedShipBetweenFlightsTests.Flight(id, start, end, TerminalState.Landed);
                rec.TerminalOrbitBody = null;
                rec.ChainId = "chain";
                rec.ChainIndex = at;
                RecordingStore.AddRecordingWithTreeForTesting(rec);
                return rec;
            }
            first = Piece("a", 100, 200, 0);
            next = Piece("b", nextStart, nextStart + 100, 1);
            TrajectoryPlaybackFlags flags = Flags(first);
            flags.isMidChain = true;
            flags.chainEndUT = next.EndUT;
            flags.seamUntilUT = nextStart;
            return flags;
        }

        // catches: nothing on the ground until the next piece begins, when the scene begins inside the pause.
        [Theory]
        [InlineData(430.0, 300.0)]
        [InlineData(204.0, 202.0)]
        public void ChainPauseOnTheGround_SceneEnteredDuringIt_ShipStands_AndHandsOver(double nextStart, double at)
        {
            TrajectoryPlaybackFlags flags = GroundPause(nextStart, out Recording first, out _);
            int fi = IndexOf(first);
            GhostPlaybackEngine engine = NewScene(out ParsekPlaybackPolicy policy);
            world.Distance = 500000;
            Frame(engine, policy, first, flags, at, completes: true);
            Assert.True(policy.continuationCoasts["a"].Stands);
            Assert.Equal(nextStart, policy.continuationCoasts["a"].TakeoverUT);
            Assert.True(engine.StandsPastItsEnd(fi, first, ut));    // the flight map marks it
            Assert.Empty(built);

            world.Distance = 300;
            Frame(engine, policy, first, flags, at + 0.5);
            Frame(engine, policy, first, flags, at + 1.0);
            Assert.Equal(new[] { fi }, built);
            Assert.Contains("shown=True", calls);

            laterDrawn = true;
            Frame(engine, policy, first, flags, nextStart + 0.1);
            Assert.False(engine.HasGhost(fi));
            Assert.Empty(policy.continuationCoasts);
        }

        // catches: the ship seen twice in the pause, or one that comes back though its replay is hidden or its flight goes on.
        [Theory]
        [InlineData("next piece began")]
        [InlineData("skipped")]
        [InlineData("hidden")]
        [InlineData("real vessel")]
        [InlineData("held")]
        [InlineData("no pause known")]
        public void ChainPauseOnTheGround_NothingStands_WhenTheShipIsElseThereOrGone(string why)
        {
            TrajectoryPlaybackFlags flags = GroundPause(430.0, out Recording first, out _);
            GhostPlaybackEngine engine = NewScene(out ParsekPlaybackPolicy policy);
            flags.skipGhost = why == "skipped";
            first.PlaybackEnabled = why != "hidden";
            if (why == "no pause known") flags.seamUntilUT = 0.0;
            if (why == "real vessel")
                GhostPlaybackLogic.SetVesselExistsOverrideForTesting(pid => pid == first.VesselPersistentId);
            if (why == "held")
                Hold(policy, first.VesselPersistentId);
            Frame(engine, policy, first, flags, why == "next piece began" ? 431 : 300, completes: true);
            Assert.Empty(policy.continuationCoasts);
            Assert.False(engine.HasGhost(IndexOf(first)));
        }

        // catches: a model built long after the end that is turned by what the planet, or the orbit, has turned since.
        [Theory]
        [InlineData(false, true)]
        [InlineData(true, false)]
        public void EndPose_IsOfTheEnd_AndTurnsWithTheGroundUnlessItWasDrawnOnAnOrbit(bool endsOnOrbitSegment, bool turns)
        {
            Recording rec = LandedShipBetweenFlightsTests.Flight("first", 100, 200, TerminalState.Orbiting);
            if (endsOnOrbitSegment)
            {
                rec.OrbitSegments.Add(new OrbitSegment
                {
                    startUT = 150, endUT = 200, bodyName = "Mun", semiMajorAxis = 250000, eccentricity = 0.01,
                });
                rec.Points.RemoveAt(1);
                rec.ExplicitEndUT = 200;
            }
            CoastEndPose pose = ParsekPlaybackPolicy.EndPoseOf(rec);
            Assert.True(pose.Known);
            Assert.Equal(200.0, pose.UT);
            Assert.Equal(turns, pose.TurnsWithBody);
            Assert.False(ParsekPlaybackPolicy.EndPoseOf(null).Known);
        }

        [Fact]
        public void SourceGate_TheEndAttitudeIsReadAtTheEnd()
        {
            string body = FarWatchMunFixTests.Read("Controllers/ParsekFlightGhostPositioner.Orbit.cs");
            Assert.Contains("double poseUT = endPose.Known ? endPose.UT : ut;", body);
            Assert.Contains("TryResolveTailPlanetTurn(body, endPose.UT - ut,", body);
            Assert.Contains("endPose: EndPoseOf(", FarWatchMunFixTests.Read("Controllers/ParsekPlaybackPolicy.ContinuationCoast.cs"));
        }
    }
}
