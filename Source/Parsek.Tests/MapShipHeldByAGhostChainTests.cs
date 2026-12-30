using System;
using Xunit;

namespace Parsek.Tests
{
    // A ship left in orbit or on the ground whose next flight is a docking recorded in another mission: neither a mark nor
    // a link names that flight, only the ghost chain that refuses the end spawn (todo
    // MAP-VESSEL-STAYS-WHEN-ONLY-A-GHOST-CHAIN-HOLDS-THE-END).
    [Collection("Sequential")]
    public class MapShipHeldByAGhostChainTests : IDisposable
    {
        private const double End = 200, Dock = 1060;

        public MapShipHeldByAGhostChainTests() => Reset();

        public void Dispose() => Reset();

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            ParsekScenario.SetInstanceForTesting(null);
            EffectiveState.ResetCachesForTesting();
        }

        private static Recording Flight(string id, uint pid, double start, double end, TerminalState ending)
        {
            var rec = new Recording
            {
                RecordingId = id, VesselName = id, VesselPersistentId = pid, ExplicitStartUT = start, ExplicitEndUT = end,
                VesselSnapshot = new ConfigNode("VESSEL"), TerminalStateValue = ending, TerminalOrbitBody = "Kerbin",
                TerminalOrbitSemiMajorAxis = 700000, TerminalOrbitEccentricity = 0.01, TerminalOrbitEpoch = start,
            };
            rec.Points.Add(new TrajectoryPoint { ut = start, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = end, bodyName = "Kerbin" });
            return rec;
        }

        private static Recording Depot(TerminalState ending)
        {
            Recording depot = Flight("depot", 555, 100, End, ending);
            RecordingStore.AddRecordingWithTreeForTesting(depot);
            return depot;
        }

        // A tug of another mission docks with the depot, and the joined ship flies on as the tug.
        private static void DockATug(uint target, TerminalState joinedEnds = TerminalState.Orbiting)
        {
            Recording tug = Flight("tug", 777, 1000, Dock, TerminalState.Docked);
            Recording joined = Flight("joined", 777, Dock, 1200, joinedEnds);
            RecordingStore.AddRecordingWithTreeForTesting(tug);
            RecordingTree tree = RecordingStore.CommittedTrees.Find(t => t.Id == tug.TreeId);
            tug.ChildBranchPointId = joined.ParentBranchPointId = "bp";
            joined.TreeId = tree.Id;
            var dock = new BranchPoint { Id = "bp", Type = BranchPointType.Dock, UT = Dock, TargetVesselPersistentId = target };
            dock.ParentRecordingIds.Add("tug");
            dock.ChildRecordingIds.Add("joined");
            tree.BranchPoints.Add(dock);
            tree.AddOrReplaceRecording(joined);
            RecordingStore.AddCommittedInternal(joined);
        }

        // catches: the depot on the ground leaving the Tracking Station at the end of its flight, days before the docking.
        [Fact]
        public void ALandedDepot_StaysListed_UntilTheDocking()
        {
            Recording depot = Depot(TerminalState.Landed);
            Assert.False(GhostMapPresence.WaitsWhereItLanded(depot, 500, out _));
            DockATug(555);
            Assert.True(GhostMapPresence.WaitsWhereItLanded(depot, 500, out _));
            Assert.False(GhostMapPresence.WaitsWhereItLanded(depot, End, out _));
            // The log names the flight that takes it over as the reason it leaves the list.
            Assert.False(GhostMapPresence.WaitsWhereItLanded(depot, Dock, out string over));
            Assert.Equal(GhostMapPresence.TrackingStationGhostSkipChainContinued, over);
        }

        private static bool Gone(Recording rec, double ut, out string reason)
            => GhostMapPresence.TryDecideVesselGonePastEnd(rec, ut, out reason, out string _);

        // catches: the first flight's icon staying for good beside the joined ship's in the Tracking Station, and one that goes
        // before the docking, when the ship really is there.
        [Theory]
        [InlineData(TerminalState.Orbiting)]
        [InlineData(TerminalState.Landed)]
        public void TheIconEndsWhenTheDockingTakesTheShip(TerminalState ending)
        {
            Recording depot = Depot(ending);
            Assert.False(Gone(depot, 5000, out _));
            Assert.True(ParsekPlaybackPolicy.ShouldRetainMapPresenceForTerminalRealSpawn(depot, false));

            // Asked before: the kept answer has to go when the docking is committed.
            DockATug(555);
            Assert.False(Gone(depot, End - 1, out _));
            Assert.False(Gone(depot, End, out _));
            Assert.False(Gone(depot, Dock - 1, out _));
            Assert.True(Gone(depot, Dock, out string reason));
            Assert.Equal(GhostMapPresence.TrackingStationGhostSkipChainContinued, reason);
            Assert.True(Gone(depot, 5000, out _));
            Assert.False(Gone(RecordingStore.CommittedTrees[1].Recordings["joined"], 5000, out _));
        }

        // The flight map: no real ship is to come, so nothing is kept for one; in orbit the icon waits for the docking instead.
        [Theory]
        [InlineData(TerminalState.Orbiting, true)]
        [InlineData(TerminalState.Landed, false)]    // stands as its ghost, which the map marks
        public void InFlight_TheIconWaitsForTheDocking_NotForARealShip(TerminalState ending, bool waitsOnItsOrbit)
        {
            Recording depot = Depot(ending);
            DockATug(555);
            Assert.False(ParsekPlaybackPolicy.ShouldRetainMapPresenceForTerminalRealSpawn(depot, false));
            bool Holds(double ut) => ParsekPlaybackPolicy.ShouldRetainMapPresenceForContinuationHold(
                depot, false, false, ut, RecordingStore.CommittedRecordings, out _, out _);
            Assert.Equal(waitsOnItsOrbit, Holds(End + 1));
            Assert.Equal(waitsOnItsOrbit, Holds(Dock - 1));
            Assert.False(Holds(Dock));
        }

        // catches: the map giving up on the real ship, or keeping the replay's icon beside it, where the flight scene spawns
        // it because the joined ship was lost later.
        [Fact]
        public void InFlight_AJoinedShipThatIsLost_LeavesTheRealShipToCome()
        {
            Recording depot = Depot(TerminalState.Orbiting);
            DockATug(555, TerminalState.Destroyed);
            // A probe of that mission is still in orbit, else the walk leaves the whole mission out.
            RecordingTree mission = RecordingStore.CommittedTrees[1];
            Recording probe = Flight("probe", 888, 1000, 1200, TerminalState.Orbiting);
            probe.TreeId = mission.Id;
            mission.AddOrReplaceRecording(probe);
            RecordingStore.AddCommittedInternal(probe);
            Assert.True(GhostChainWalker.LiveChainHoldingTheEndOf(depot).IsTerminated);
            depot.TerminalStateValue = TerminalState.Landed;
            Assert.False(GhostMapPresence.WaitsWhereItLanded(depot, 500, out _));
            depot.TerminalStateValue = TerminalState.Orbiting;
            Assert.True(ParsekPlaybackPolicy.ShouldRetainMapPresenceForTerminalRealSpawn(depot, false));
            Assert.False(ParsekPlaybackPolicy.ShouldRetainMapPresenceForContinuationHold(
                depot, false, false, End + 1, RecordingStore.CommittedRecordings, out _, out _));
        }

        [Fact]
        public void ADockingWithAnotherShip_ChangesNothing()
        {
            Recording depot = Depot(TerminalState.Orbiting);
            DockATug(556);
            Assert.False(Gone(depot, 5000, out _));
            Assert.True(ParsekPlaybackPolicy.ShouldRetainMapPresenceForTerminalRealSpawn(depot, false));
        }
    }
}
