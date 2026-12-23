using System.Collections.Generic;
using System.Linq;
using Xunit;
using static Parsek.Tests.CrossTreeDockFixture;
using MemberWindow = Parsek.GhostPlaybackLogic.LoopUnit.MemberWindow;

namespace Parsek.Tests
{
    /// <summary>
    /// The trip reader on built trees: which half of an undock is the station, what counts as the
    /// mission's own, and what a trimmed start or end leaves in the trip. The ship is A, station B.
    /// </summary>
    public class MissionTripReaderTests
    {
        private const uint PidNew = 900;
        private const string GuidNew = "cccccccccccccccccccccccccccccccc";

        // A launch [0..100], docked to B [100..200] under the given identity, then apart: ship and
        // station [200..300].
        private static RecordingTree OneStop(
            uint stackPid, string stackGuid, uint shipPid, string shipGuid, uint stationPid, string stationGuid)
        {
            return Tree("t", new[]
            {
                Ground(Rec("A0", PidA, GuidA, null, 0, 0, 100, childBp: "dock")),
                Rec("AB", stackPid, stackGuid, null, 0, 100, 200, parentBp: "dock", childBp: "undock"),
                Rec("A1", shipPid, shipGuid, null, 0, 200, 300, parentBp: "undock"),
                Rec("B1", stationPid, stationGuid, null, 0, 200, 300, parentBp: "undock"),
            }, new[]
            {
                Dock("dock", 100, PidB, GuidB, new[] { "A0" }, "AB"),
                BP("undock", BranchPointType.Undock, 200, new[] { "AB" }, new[] { "A1", "B1" }),
            });
        }

        [Fact]
        public void Undock_StationKeepsItsIdentity_ShipGetsANewOne()
        {
            MissionTrip trip = Read(OneStop(PidB, GuidB, PidNew, GuidNew, PidB, GuidB));

            Assert.Equal(MissionTripStart.Ground, trip.Start);
            AssertStop(Assert.Single(trip.Stops), PidB, 100, 200, 1);
            Assert.Equal(0, trip.DestinationIndex);
            Assert.Null(trip.Problem);
        }

        [Fact]
        public void Undock_StackKeptTheShipsIdentity_StationGetsANewOne_AndIsStillTheSameStation()
        {
            RecordingTree tree = OneStop(PidA, GuidA, PidA, GuidA, PidNew, GuidNew);
            // The ship docks a second time, with the station under its new identity.
            tree.Recordings["A1"].ChildBranchPointId = "dock2";
            Add(tree, Rec("AB2", PidA, GuidA, null, 0, 300, 400, parentBp: "dock2"));
            tree.BranchPoints.Add(Dock("dock2", 300, PidNew, GuidNew, new[] { "A1" }, "AB2"));

            MissionTrip trip = Read(tree);

            MissionTripStop stop = Assert.Single(trip.Stops);
            AssertStop(stop, PidB, 100, double.NaN, 2);
            Assert.True(stop.Station.Is(PidNew, GuidNew));
            Assert.False(stop.Station.Is(PidA, GuidA));
            Assert.Null(trip.Problem);
        }

        [Fact]
        public void Undock_NeitherHalfIsKnown_IsAProblem()
        {
            MissionTrip trip = Read(OneStop(PidB, GuidB, PidNew, GuidNew, PidNew + 1, "dddddddddddddddddddddddddddddddd"));

            Assert.Equal(MissionTripReader.ProblemUndockSides, trip.Problem);
        }

        [Fact]
        public void OwnLander_UndockedAndDockedAgain_IsNoStop()
        {
            RecordingTree tree = Tree("t", new[]
            {
                Ground(Rec("A0", PidA, GuidA, null, 0, 0, 100, childBp: "undock")),
                Rec("A1", PidA, GuidA, null, 0, 100, 200, parentBp: "undock", childBp: "dock"),
                Rec("L1", PidNew, GuidNew, null, 0, 100, 200, parentBp: "undock", childBp: "dock"),
                Rec("A2", PidA, GuidA, null, 0, 200, 300, parentBp: "dock"),
            }, new[]
            {
                BP("undock", BranchPointType.Undock, 100, new[] { "A0" }, new[] { "A1", "L1" }),
                Dock("dock", 200, PidNew, GuidNew, new[] { "A1", "L1" }, "A2"),
            });

            MissionTrip trip = Read(tree);

            Assert.Empty(trip.Stops);
            Assert.Equal(-1, trip.DestinationIndex);
            Assert.Null(trip.Problem);
        }

        [Fact]
        public void Dock_WithAStationTheTreeRecorded_IsAStop()
        {
            RecordingTree tree = Tree("t", new[]
            {
                Ground(Rec("A0", PidA, GuidA, null, 0, 0, 100, childBp: "dock")),
                Rec("B0", PidB, GuidB, null, 0, 50, 100, childBp: "dock"),
                Rec("AB", PidB, GuidB, null, 0, 100, 200, parentBp: "dock"),
            }, new[] { Dock("dock", 100, PidB, GuidB, new[] { "A0", "B0" }, "AB") });

            AssertStop(Assert.Single(Read(tree).Stops), PidB, 100, double.NaN, 1);
        }

        [Fact]
        public void SameCraftOfAnotherLaunch_IsAStation()
        {
            // The station was launched from the ship's own craft file: one pid, two launches.
            RecordingTree tree = Tree("t", new[]
            {
                Ground(Rec("A0", PidA, GuidA, null, 0, 0, 100, childBp: "dock")),
                Rec("AB", PidA, GuidB, null, 0, 100, 200, parentBp: "dock"),
            }, new[] { Dock("dock", 100, PidA, GuidB, new[] { "A0" }, "AB") });

            MissionTrip trip = Read(tree);

            Assert.Single(trip.Stops);
            Assert.Null(trip.Problem);
        }

        [Fact]
        public void Dock_ThatNamesNoVessel_IsAProblem()
        {
            RecordingTree tree = OneStop(PidB, GuidB, PidNew, GuidNew, PidB, GuidB);
            tree.BranchPoints[0].TargetVesselPersistentId = 0;

            Assert.Equal(MissionTripReader.ProblemDockPartner, Read(tree).Problem);
        }

        [Fact]
        public void Dock_WithOwnDebris_IsAProblemAndNoStop()
        {
            RecordingTree tree = OneStop(PidB, GuidB, PidNew, GuidNew, PidB, GuidB);
            Add(tree, Rec("D0", PidB, GuidB, null, 0, 20, 60, debris: true));

            MissionTrip trip = Read(tree);

            Assert.Empty(trip.Stops);
            Assert.Equal(MissionTripReader.ProblemOwnDebrisDock, trip.Problem);
        }

        [Fact]
        public void FlightThatStartsInSpaceAndUndocksWithNoRecordedDock_IsAProblem()
        {
            RecordingTree tree = Tree("t", new[]
            {
                Rec("A0", PidA, GuidA, null, 0, 0, 100, childBp: "undock"),
                Rec("A1", PidA, GuidA, null, 0, 100, 200, parentBp: "undock"),
                Rec("B1", PidNew, GuidNew, null, 0, 100, 200, parentBp: "undock"),
            }, new[] { BP("undock", BranchPointType.Undock, 100, new[] { "A0" }, new[] { "A1", "B1" }) });
            tree.Recordings["A0"].StartSituation = "Orbiting";

            Assert.Equal(MissionTripReader.ProblemUndockNoDock, Read(tree).Problem);
        }

        [Fact]
        public void DrawnFromTheUndock_StartsAtTheStation()
        {
            RecordingTree tree = OneStop(PidB, GuidB, PidNew, GuidNew, PidB, GuidB);

            MissionTrip trip = Read(tree, ("A1", 200, 300));

            Assert.Equal(MissionTripStart.Station, trip.Start);
            Assert.Equal(PidB, trip.StartStationPid);
            Assert.Equal(200, trip.StartUndockUT);
            Assert.Empty(trip.Stops);
        }

        [Fact]
        public void DrawnFromTheDockedTime_StartsAtTheStation_AndTheUndockIsRead()
        {
            RecordingTree tree = OneStop(PidB, GuidB, PidNew, GuidNew, PidB, GuidB);

            MissionTrip trip = Read(tree, ("AB", 150, 200), ("A1", 200, 300));

            Assert.Equal(MissionTripStart.Station, trip.Start);
            Assert.Equal(200, trip.StartUndockUT);
            Assert.Empty(trip.Stops);
        }

        [Fact]
        public void DrawnFromLongAfterTheUndock_StartsInSpace()
        {
            RecordingTree tree = OneStop(PidB, GuidB, PidNew, GuidNew, PidB, GuidB);

            MissionTrip trip = Read(tree, ("A1", 250, 300));

            Assert.Equal(MissionTripStart.Space, trip.Start);
            Assert.Null(trip.StartStation);
        }

        [Fact]
        public void DrawnUntilBeforeTheDock_HasNoStop()
        {
            RecordingTree tree = OneStop(PidB, GuidB, PidNew, GuidNew, PidB, GuidB);

            Assert.Empty(Read(tree, ("A0", 0, 90)).Stops);
        }

        [Fact]
        public void OnlyTheStationDrawn_IsNoTrip()
        {
            RecordingTree tree = OneStop(PidB, GuidB, PidNew, GuidNew, PidB, GuidB);

            Assert.Null(Read(tree, ("B1", 200, 300)));
            Assert.Null(MissionTripReader.Read(null, null, null));
        }

        [Fact]
        public void BackAtTheStartStation_IsTheReturnDock_NotANextStation()
        {
            // From B to C and back to B.
            const uint pidC = 300;
            const string guidC = "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee";
            RecordingTree tree = OneStop(PidB, GuidB, PidNew, GuidNew, PidB, GuidB);
            tree.Recordings["A1"].ChildBranchPointId = "dock2";
            Add(tree, Rec("AC", pidC, guidC, null, 0, 300, 400, parentBp: "dock2", childBp: "undock2"));
            Add(tree, Rec("A2", PidNew, GuidNew, null, 0, 400, 500, parentBp: "undock2", childBp: "dock3"));
            Add(tree, Rec("C1", pidC, guidC, null, 0, 400, 500, parentBp: "undock2"));
            Add(tree, Rec("AB3", PidB, GuidB, null, 0, 500, 600, parentBp: "dock3"));
            tree.BranchPoints.Add(Dock("dock2", 300, pidC, guidC, new[] { "A1" }, "AC"));
            tree.BranchPoints.Add(BP("undock2", BranchPointType.Undock, 400, new[] { "AC" }, new[] { "A2", "C1" }));
            tree.BranchPoints.Add(Dock("dock3", 500, PidB, GuidB, new[] { "A2" }, "AB3"));

            MissionTrip trip = Read(tree, ("A1", 200, 300), ("AC", 300, 400), ("A2", 400, 500), ("AB3", 500, 600));

            Assert.Equal(2, trip.Stops.Count);
            Assert.Equal(0, trip.DestinationIndex);
            Assert.Equal(-1, trip.NextStationIndex);
            Assert.Equal(500, trip.ReturnDockUT);
            Assert.Null(trip.Problem);
        }

        [Fact]
        public void LineOfARouteWhoseStationsDiffer_SaysWhat()
        {
            MissionTrip trip = Read(OneStop(PidB, GuidB, PidNew, GuidNew, PidB, GuidB));
            var loop = new Mission("loop", "t", "Loop");
            var route = new Mission("r" + StationLoopCancel.RouteBackingIdSuffix, "t", "Route")
            {
                RouteDestinationStationPid = PidB,
                RouteDestinationStationGuid = GuidB,
                RouteDestinationDockUT = 100,
            };

            Assert.EndsWith("problem=none", MissionTrip.FormatLine(loop, trip));
            Assert.EndsWith("route=same", MissionTrip.FormatLine(route, trip));
            route.RouteDestinationDockUT = 150;
            Assert.EndsWith("route=differs: destination route=200@150.00", MissionTrip.FormatLine(route, trip));
            Assert.EndsWith(" none", MissionTrip.FormatLine(route, null));
        }

        private static void AssertStop(MissionTripStop stop, uint pid, double dockUT, double undockUT, int docks)
        {
            Assert.Equal(pid, stop.StationPid);
            Assert.Equal(dockUT, stop.DockUT);
            Assert.Equal(undockUT, stop.UndockUT);
            Assert.Equal(docks, stop.Docks);
        }

        private static Recording Ground(Recording rec)
        {
            rec.StartSituation = "Prelaunch";
            return rec;
        }

        private static BranchPoint Dock(string id, double ut, uint pid, string guid, string[] parents, string child)
        {
            BranchPoint bp = BP(id, BranchPointType.Dock, ut, parents, new[] { child }, targetPid: pid, mergeCause: "DOCK");
            bp.TargetVesselGuid = guid;
            return bp;
        }

        private static void Add(RecordingTree tree, Recording rec)
        {
            rec.TreeId = tree.Id;
            tree.Recordings[rec.RecordingId] = rec;
        }

        // The whole tree without windows given, else only the named recordings between their times.
        private static MissionTrip Read(RecordingTree tree, params (string Id, double Start, double End)[] drawn)
        {
            List<Recording> committed = tree.Recordings.Values.ToList();
            var windows = new Dictionary<int, MemberWindow>();
            for (int i = 0; i < committed.Count; i++)
            {
                Recording rec = committed[i];
                if (drawn.Length == 0)
                    windows[i] = new MemberWindow(rec.StartUT, rec.EndUT);
                foreach (var d in drawn)
                    if (d.Id == rec.RecordingId)
                        windows[i] = new MemberWindow(d.Start, d.End);
            }
            return MissionTripReader.Read(tree, windows, committed);
        }
    }
}
