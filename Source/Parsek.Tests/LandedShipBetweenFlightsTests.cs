using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A ship that landed and that a later flight picks up (todo LANDED-SHIP-GONE-UNTIL-ITS-NEXT-FLIGHT): its end spawn
    /// belongs to the later flight, so until that one starts its ghost stands where it ended, as a ship in orbit
    /// coasts. Driven through the engine's real completion tail and the policy's real per-frame update.
    /// </summary>
    [Collection("Sequential")]
    public class LandedShipBetweenFlightsTests : IDisposable
    {
        private const string Guid = "cccccccc-0000-0000-0000-00000000000c";
        private readonly List<string> logLines = new List<string>();
        private readonly List<string> calls = new List<string>();

        public LandedShipBetweenFlightsTests()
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
        }

        private static int IndexOf(Recording rec) => RecordingStore.CommittedRecordings.ToList().IndexOf(rec);

        private static Recording Flight(string id, double start, double end, TerminalState ending)
        {
            Recording rec = ContinuationCoastSwitchChildTests.Ended(id, start, end, Guid);
            rec.TerminalStateValue = ending;
            if (ending != TerminalState.Orbiting)
                rec.TerminalOrbitBody = null;
            rec.Points.Add(new TrajectoryPoint { ut = start, bodyName = "Mun" });
            rec.Points.Add(new TrajectoryPoint { ut = end, bodyName = "Mun" });
            return rec;
        }

        // The later flight as a recording linked under the first one (a Tracking Station Fly), or in a tree of its own.
        private static void TwoFlights(bool linked, TerminalState ending, out Recording first, out Recording later,
            bool marked = true)
        {
            first = Flight("first", 100, 200, ending);
            later = Flight("later", 5000, 5500, TerminalState.Landed);
            RecordingStore.AddRecordingWithTreeForTesting(first);
            if (marked)
                first.TerminalSpawnSupersededByRecordingId = later.RecordingId;
            if (linked)
            {
                string treeId = first.TreeId;
                RecordingTree tree = RecordingStore.CommittedTrees.First(t => t.Id == treeId);
                first.ChildBranchPointId = later.ParentBranchPointId = "bp-switch";
                later.TreeId = treeId;
                tree.AddOrReplaceRecording(later);
                tree.BranchPoints.Add(new BranchPoint
                {
                    Id = "bp-switch", Type = BranchPointType.VesselSwitchContinuation, UT = 5000,
                    ParentRecordingIds = new List<string> { "first" }, ChildRecordingIds = new List<string> { "later" },
                });
            }
            RecordingStore.AddRecordingWithTreeForTesting(later);
        }

        private static TrajectoryPlaybackFlags Flags(Recording rec)
            => new TrajectoryPlaybackFlags { recordingId = rec.RecordingId, needsSpawn = false, chainEndUT = rec.EndUT };

        private static GhostPlaybackEngine Engine(ChainPauseCoastTests.StandingWorld world, Recording first)
        {
            var engine = new GhostPlaybackEngine(world)
            {
                DestroyGhostResourcesOverrideForTesting = state => { },
                ResolvePlaybackDistanceOverride = (i, traj, state, ut) => world.Distance,
                ResolvePlaybackActiveVesselDistanceOverride = (i, traj, state, ut) => world.Distance,
            };
            engine.ghostStates[IndexOf(first)] = new GhostPlaybackState
            {
                vesselName = first.VesselName, ghost = ChainPauseCoastTests.FakeLoadedGhost(),
            };
            return engine;
        }

        [Theory]
        [InlineData(true, TerminalState.Landed, false, true)]
        [InlineData(true, TerminalState.Landed, true, true)]
        [InlineData(false, TerminalState.Landed, false, true)]
        [InlineData(false, TerminalState.Splashed, false, true)]
        [InlineData(true, TerminalState.Landed, false, false)]
        [InlineData(true, TerminalState.Landed, true, false)]
        [InlineData(true, TerminalState.Splashed, false, false)]
        public void LandedShip_StandsUntilItsNextFlight_WhichThenTakesItOver(
            bool linked, TerminalState ending, bool watched, bool marked)
        {
            TwoFlights(linked, ending, out Recording first, out Recording later, marked);
            int fi = IndexOf(first), li = IndexOf(later);
            var world = new ChainPauseCoastTests.StandingWorld();
            GhostPlaybackEngine engine = Engine(world, first);
            bool? shown = null;
            engine.SetStandingGhostVisibleOverrideForTesting = (state, visible) => { shown = visible; return true; };
            double ut = 200.5;
            bool laterDrawn = false;
            ParsekPlaybackPolicy policy = ContinuationCoastSwitchChildTests.MakePolicy(
                engine, () => ut, () => 10f, () => watched ? fi : -1, calls, () => laterDrawn);
            bool? ShownAt(double at, float warp = 1f)
            {
                ut = at;
                shown = null;
                engine.lastFrameWarpRate = warp;
                engine.RunPastEndFrameTailForTesting(fi, first, Flags(first), ut, queueCompletion: at < 201);
                policy.UpdateContinuationCoasts();
                Assert.True(engine.HasGhost(fi), "gone at " + at.ToString(CultureInfo.InvariantCulture));
                return shown;
            }

            Assert.True(ShownAt(200.5));
            string line = logLines.Single(l => l.Contains("stands where it ended for the later recording"));
            Assert.Matches("#" + fi + " .* id=first endUT=200\\.0 until=5000\\.0 takeover=#" + li + " id=later orbit=none:" + ending, line);
            Assert.Equal(watched, line.Contains("Watch hold extended: the watched ghost "));
            Assert.True(ShownAt(1000, warp: 1000f));    // it does not move: a warp hides it no more than a parked ship
            Assert.True(engine.StandsPastItsEnd(fi, first, 1000));
            Assert.True(ShownAt(2000));
            world.Distance = 500000;
            Assert.False(ShownAt(2001));
            world.Distance = 300;
            Assert.True(ShownAt(4999));
            // The stand-in ghost of a ship held for a later flight yields to the standing one.
            Assert.True(policy.DrawsShipPastItsEnd(4242, Guid, 4999));
            Assert.False(policy.DrawsShipPastItsEnd(4242, "dddddddd-0000-0000-0000-00000000000d", 4999));
            Assert.False(policy.DrawsShipPastItsEnd(4243, Guid, 4999));
            // Nothing puts a standing ship on an orbit, and a watch stays on it.
            Assert.DoesNotContain(calls, c => c.StartsWith("position:") || c.StartsWith("endhold:")
                || c.StartsWith("transfer:") || c == "exit-watch");

            ut = 5000.1;
            laterDrawn = true;
            policy.UpdateContinuationCoasts();
            Assert.False(engine.HasGhost(fi));
            Assert.Empty(policy.continuationCoasts);
            Assert.False(policy.DrawsShipPastItsEnd(4242, Guid, 5000.1));
            Assert.False(engine.StandsPastItsEnd(fi, first, 5000.1));
            Assert.Equal(watched ? new[] { "transfer:" + li } : new string[0], calls.Where(c => c.StartsWith("transfer:")));
        }

        // One end of a ship whose recording does not name the later flight; does it stand on, and until when?
        private double? StandsUntil(Recording first, Recording later, bool leftToChain, Dictionary<uint, GhostChain> chains)
        {
            int fi = IndexOf(first);
            GhostPlaybackEngine engine = Engine(new ChainPauseCoastTests.StandingWorld(), first);
            ParsekPlaybackPolicy policy = ContinuationCoastSwitchChildTests.MakePolicy(
                engine, () => 200.5, () => 10f, () => -1, calls, () => false, chains: chains);
            TrajectoryPlaybackFlags flags = Flags(first);
            flags.endSpawnLeftToGhostChain = leftToChain;
            engine.RunPastEndFrameTailForTesting(fi, first, flags, 200.5, queueCompletion: true);
            if (!policy.continuationCoasts.TryGetValue(first.RecordingId, out ContinuationCoast held))
                return null;
            Assert.True(held.Stands);
            Assert.Equal(later.RecordingId, held.TakeoverRecordingId);
            return held.TakeoverUT;
        }

        [Fact]
        public void UnmarkedShip_ThatParsekPutBackForItsNextFlight_Stands()
        {
            TwoFlights(true, TerminalState.Landed, out Recording first, out Recording later, marked: false);
            later.VesselPersistentId = 777;
            later.RecordedVesselGuid = "dddddddd-0000-0000-0000-00000000000d";
            later.SwitchSegmentSessionId = "switch-1";
            Assert.Equal(5000.0, StandsUntil(first, later, false, null));
        }

        [Fact]
        public void UnmarkedShip_WithARealVesselThere_DoesNotStand()
        {
            TwoFlights(true, TerminalState.Landed, out Recording first, out Recording later, marked: false);
            GhostPlaybackLogic.SetVesselExistsOverrideForTesting(pid => pid == first.VesselPersistentId);
            Assert.Null(StandsUntil(first, later, false, null));
            Assert.Contains(logLines, l => l.Contains("No continuation coast for") && l.Contains("a real vessel of it is already there"));
        }

        // The next flight is a docking recorded in another mission: neither mark nor link, and the ghost chain refuses the
        // end spawn. The docking's own recording starts at the time of the claim.
        [Theory]
        [InlineData(true, 5000.0, true)]
        [InlineData(true, 3000.0, false)]    // another vessel's recording carries it first
        [InlineData(false, 5000.0, false)]   // the end spawn was refused for another reason
        public void UnmarkedShip_ClaimedByAnotherMission_StandsUntilThatFlight(bool leftToChain, double claimUT, bool stands)
        {
            TwoFlights(false, TerminalState.Landed, out Recording first, out Recording later, marked: false);
            var chain = new GhostChain
            {
                OriginalVesselPid = first.VesselPersistentId, LaunchGuid = Guid, SpawnUT = 5500, TipRecordingId = "later",
            };
            chain.Links.Add(new ChainLink { recordingId = "later", ut = claimUT, interactionType = "MERGE" });
            double? until = StandsUntil(first, later, leftToChain,
                new Dictionary<uint, GhostChain> { { first.VesselPersistentId, chain } });
            Assert.Equal(stands ? 5000.0 : (double?)null, until);
        }

        // The same docking, and the joined ship flies on as the OTHER one: only the docking says who it is. Builds
        // before 1.0.6 left the mark out for some of these.
        [Theory]
        [InlineData("MERGE", "bp-dock", true, true)]
        [InlineData("MERGE", "bp-dock", false, false)]    // the joined ship is not drawn: nobody to wait for
        [InlineData("MERGE", "bp-other", true, false)]
        [InlineData("SPLIT", "bp-dock", true, false)]
        public void UnmarkedShip_JoinedToAnother_StandsUntilTheJoinedShipFlies(string claim, string startsAt, bool drawn, bool stands)
        {
            TwoFlights(false, TerminalState.Landed, out Recording first, out Recording later, marked: false);
            later.VesselPersistentId = 777;
            later.RecordedVesselGuid = "dddddddd-0000-0000-0000-00000000000d";
            later.ParentBranchPointId = startsAt;
            later.PlaybackEnabled = drawn;
            var chain = new GhostChain
            {
                OriginalVesselPid = first.VesselPersistentId, LaunchGuid = Guid, SpawnUT = 5500, TipRecordingId = "later",
            };
            chain.Links.Add(new ChainLink { recordingId = "approach", branchPointId = "bp-dock", ut = 5000, interactionType = claim });
            double? until = StandsUntil(first, later, true,
                new Dictionary<uint, GhostChain> { { first.VesselPersistentId, chain } });
            Assert.Equal(stands ? 5000.0 : (double?)null, until);
        }

        // catches: the map showing the ship twice, where it stands and on the orbit of its last flight.
        [Fact]
        public void StandingShip_ItsMapStandInYields()
        {
            TwoFlights(true, TerminalState.Landed, out Recording first, out Recording later, marked: false);
            GhostPlaybackEngine engine = Engine(new ChainPauseCoastTests.StandingWorld(), first);
            var flight = (ParsekFlight)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            flight.policy = ContinuationCoastSwitchChildTests.MakePolicy(
                engine, () => 1000, () => 10f, () => -1, calls, () => false);
            string ShownBy(uint pid) => flight.SpawnHost.ResolveChainShipShown(
                new GhostChain { OriginalVesselPid = pid, LaunchGuid = Guid }, null,
                RecordingStore.CommittedRecordings, 1000, null, out _);
            Assert.NotNull(ShownBy(first.VesselPersistentId));
            Assert.Null(ShownBy(4243));
            engine.ghostStates.Clear();
            Assert.Null(ShownBy(first.VesselPersistentId));
        }

        [Fact]
        public void SourceGate_TheFlightHostTellsThePolicyThatAGhostChainRefusedTheEndSpawn()
        {
            string host = FarWatchMunFixTests.Read("Controllers/ParsekFlightPlaybackHost.cs");
            Assert.Contains("bool endSpawnLeftToGhostChain = spawnResult.needsSpawn && chainSuppressed.suppressed;", host);
            Assert.Contains("endSpawnLeftToGhostChain = endSpawnLeftToGhostChain,", host);
        }

        [Fact]
        public void LandedShip_NoLaterFlight_EndsAsBefore()
        {
            Recording first = Flight("first", 100, 200, TerminalState.Landed);
            RecordingStore.AddRecordingWithTreeForTesting(first);
            int fi = IndexOf(first);
            GhostPlaybackEngine engine = Engine(new ChainPauseCoastTests.StandingWorld(), first);
            ParsekPlaybackPolicy policy = ContinuationCoastSwitchChildTests.MakePolicy(
                engine, () => 200.5, () => 10f, () => -1, calls, () => false);

            // In the frame of the end the ghost is still up when the stand-in ghosts are decided.
            Assert.True(policy.DrawsShipPastItsEnd(4242, Guid, 200.5));
            Assert.False(policy.DrawsShipPastItsEnd(4242, Guid, 199));
            first.LoopPlayback = true;
            Assert.False(policy.DrawsShipPastItsEnd(4242, Guid, 200.5));
            first.LoopPlayback = false;
            engine.RunPastEndFrameTailForTesting(fi, first, Flags(first), 200.5, queueCompletion: true);

            Assert.False(engine.HasGhost(fi));
            Assert.Empty(policy.continuationCoasts);
            Assert.False(policy.DrawsShipPastItsEnd(4242, Guid, 200.6));
        }

        // Recorded: a rover driven to its place, and 164 s later another one docks with it.
        [Fact]
        public void RecordedRover_StandsUntilTheOtherRoverDocksWithIt()
        {
            OptimizerRepeatPassSweepTests.LoadFixture(
                System.IO.Path.Combine(FixtureCorpus.HarnessSavesRoot(), "rover-relay-recorded"));
            Recording rover = RecordingStore.CommittedRecordings.First(r => r.RecordingId == "073a1ed6fdbc411da694dfcc59bdbc9f");
            rover.VesselSpawned = false;
            rover.SpawnedVesselPersistentId = 0;
            int ri = IndexOf(rover);
            GhostPlaybackEngine engine = ContinuationCoastSwitchChildTests.MakeEngine();
            engine.ghostStates[ri] = new GhostPlaybackState { vesselName = rover.VesselName };
            ParsekPlaybackPolicy policy = ContinuationCoastSwitchChildTests.MakePolicy(
                engine, () => 53.8, () => 10f, () => -1, calls, () => false);

            engine.RunPastEndFrameTailForTesting(ri, rover, Flags(rover), 53.8, queueCompletion: true);

            Assert.True(engine.HasGhost(ri));
            ContinuationCoast held = policy.continuationCoasts[rover.RecordingId];
            Assert.Equal("e175776c7c614e0a893a15f5bf84ff2c", held.TakeoverRecordingId);
            Assert.InRange(held.TakeoverUT, 218.2, 218.3);
            Assert.True(held.Stands);
        }
    }
}
