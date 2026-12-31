using System.Collections.Generic;
using System.Globalization;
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
        private const uint PidC = 300;
        private const string GuidC = "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee";
        private const uint PidL = 400;
        private const string GuidL = "ffffffffffffffffffffffffffffffff";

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
            // catches: a joint of the ship's own parts taken for one at a station (todo LOOP-PROBE-LEFT-AT-KERBIN-STOPS-THE-TURNS).
            Assert.All(tree.BranchPoints, bp => Assert.True(trip.IsBetweenOwnShips(bp), bp.Id));
            // catches: the part let go taken for the station the loop is timed by, and one that leaves later cleared too early.
            Assert.True(trip.PartsFromOwnShip(tree, PidNew, 100.0));
            Assert.False(trip.PartsFromOwnShip(tree, PidNew, 99.0));
            Assert.False(trip.PartsFromOwnShip(tree, PidB, 300.0));
        }

        // catches: a dock with a station, or the undock from it, read as one between the mission's own ships.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AStationsDockAndUndock_AreNotBetweenOwnShips(bool stationIsRecorded)
        {
            RecordingTree tree = OneStop(PidB, GuidB, PidNew, GuidNew, PidB, GuidB);
            if (stationIsRecorded)
            {
                Add(tree, Rec("B0", PidB, GuidB, null, 0, 50, 100, childBp: "dock"));
                tree.BranchPoints[0].ParentRecordingIds.Add("B0");
            }
            MissionTrip trip = Read(tree);

            Assert.Null(trip.Problem);
            Assert.All(tree.BranchPoints, bp => Assert.False(trip.IsBetweenOwnShips(bp), bp.Id));
            Assert.All(new[] { PidB, PidNew }, pid => Assert.False(trip.PartsFromOwnShip(tree, pid, double.MaxValue)));
        }

        // catches: an undock let through on a flight that may have begun docked to a station.
        [Fact]
        public void ATripThatIsNotReadWhole_SaysNothingOfItsJoints()
        {
            RecordingTree tree = Tree("t", new[]
            {
                Rec("A0", PidA, GuidA, null, 0, 0, 100, childBp: "undock"),
                Rec("A1", PidA, GuidA, null, 0, 100, 200, parentBp: "undock"),
                Rec("L1", PidNew, GuidNew, null, 0, 100, 200, parentBp: "undock"),
            }, new[] { BP("undock", BranchPointType.Undock, 100, new[] { "A0" }, new[] { "A1", "L1" }) });
            tree.Recordings["A0"].StartSituation = "Orbiting";

            MissionTrip trip = Read(tree);

            Assert.NotNull(trip.Problem);
            Assert.False(trip.IsBetweenOwnShips(tree.BranchPoints[0]));
            Assert.False(trip.PartsFromOwnShip(tree, PidNew, 300.0));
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

        // The mirror: a half with no command part the flight let go and docks with again was a ship of its
        // own in between, so it is the station it was before that half got a recording.
        [Fact]
        public void Dock_WithAHalfThatUndocked_IsAStop()
        {
            RecordingTree tree = OneStop(PidB, GuidB, PidNew, GuidNew, PidB, GuidB);
            Recording half = Rec("D0", PidB, GuidB, null, 0, 20, 60, debris: true);
            half.UndockedHalf = true;
            Add(tree, half);

            MissionTrip trip = Read(tree);

            Assert.Single(trip.Stops);
            Assert.NotEqual(MissionTripReader.ProblemOwnDebrisDock, trip.Problem);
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

        // A flight that begins in space and docks with a station in orbit first starts there for a loop's
        // timing. A dock back there later is then a way back, not a stop at another station.
        [Fact]
        public void FromItsFirstStation_IsOnlyForAFlightThatBeginsInSpaceAndLeavesOneInOrbit()
        {
            MissionTrip Trip(MissionTripStart start, bool onGround = false, double undockUT = 200)
            {
                var trip = new MissionTrip { Start = start, Problem = "p" };
                trip.AddStop(1u, null, 100, onGround);
                trip.AddStop(2u, null, 300, false);
                trip.AddStop(1u, null, 500, false);
                trip.Stops[0].UndockUT = undockUT;
                return trip;
            }
            MissionTrip read = Trip(MissionTripStart.Space), from = read.FromFirstStation();
            Assert.Equal(MissionTripStart.Station, from.Start);
            Assert.Equal((1u, 100.0, 200.0), (from.StartFocus.StationPid, from.StartDockFocus.DockUT, from.StartFocus.DockUT));
            Assert.Equal((2u, 500.0), (from.DestinationFocus.StationPid, from.ReturnDockUT));
            Assert.Equal((-1, "p"), (from.NextStationIndex, from.Problem));
            Assert.Same(from, from.FromFirstStation());
            Assert.Equal(3, read.Stops.Count);
            foreach (MissionTrip same in new[]
            {
                Trip(MissionTripStart.Ground), Trip(MissionTripStart.Unknown), Trip(MissionTripStart.Space, onGround: true),
                Trip(MissionTripStart.Space, undockUT: double.NaN), new MissionTrip { Start = MissionTripStart.Space },
            })
                Assert.Same(same, same.FromFirstStation());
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
            RecordingTree tree = OneStop(PidB, GuidB, PidNew, GuidNew, PidB, GuidB);
            tree.Recordings["A1"].ChildBranchPointId = "dock2";
            Add(tree, Rec("AC", PidC, GuidC, null, 0, 300, 400, parentBp: "dock2", childBp: "undock2"));
            Add(tree, Rec("A2", PidNew, GuidNew, null, 0, 400, 500, parentBp: "undock2", childBp: "dock3"));
            Add(tree, Rec("C1", PidC, GuidC, null, 0, 400, 500, parentBp: "undock2"));
            Add(tree, Rec("AB3", PidB, GuidB, null, 0, 500, 600, parentBp: "dock3"));
            tree.BranchPoints.Add(Dock("dock2", 300, PidC, GuidC, new[] { "A1" }, "AC"));
            tree.BranchPoints.Add(BP("undock2", BranchPointType.Undock, 400, new[] { "AC" }, new[] { "A2", "C1" }));
            tree.BranchPoints.Add(Dock("dock3", 500, PidB, GuidB, new[] { "A2" }, "AB3"));

            MissionTrip trip = Read(tree, ("A1", 200, 300), ("AC", 300, 400), ("A2", 400, 500), ("AB3", 500, 600));

            Assert.Equal(2, trip.Stops.Count);
            Assert.Equal(0, trip.DestinationIndex);
            Assert.Equal(-1, trip.NextStationIndex);
            Assert.Equal(500, trip.ReturnDockUT);
            Assert.Null(trip.Problem);
        }

        // A docks to B, the craft L leaves the stack first, then the ship leaves and docks to C.
        private static RecordingTree OtherCraftLeavesFirst(uint stackPid, string stackGuid,
            uint shipPid, string shipGuid, uint stationPid, string stationGuid)
        {
            return Tree("t", new[]
            {
                Ground(Rec("A0", PidA, GuidA, null, 0, 0, 100, childBp: "dock")),
                Rec("AB", stackPid, stackGuid, null, 0, 100, 200, parentBp: "dock", childBp: "u1"),
                Rec("L1", PidL, GuidL, null, 0, 200, 250, parentBp: "u1"),
                Rec("AB2", stackPid, stackGuid, null, 0, 200, 300, parentBp: "u1", childBp: "u2"),
                Rec("A1", shipPid, shipGuid, null, 0, 300, 400, parentBp: "u2", childBp: "dock2"),
                Rec("B1", stationPid, stationGuid, null, 0, 300, 400, parentBp: "u2"),
                Rec("AC", PidC, GuidC, null, 0, 400, 500, parentBp: "dock2"),
            }, new[]
            {
                Dock("dock", 100, PidB, GuidB, new[] { "A0" }, "AB"),
                BP("u1", BranchPointType.Undock, 200, new[] { "AB" }, new[] { "AB2", "L1" }),
                BP("u2", BranchPointType.Undock, 300, new[] { "AB2" }, new[] { "A1", "B1" }),
                Dock("dock2", 400, PidC, GuidC, new[] { "A1" }, "AC"),
            });
        }

        [Theory]
        [InlineData(true, false)]
        [InlineData(true, true)]
        [InlineData(false, false)]
        [InlineData(false, true)]
        public void CraftLeavesWhileTheShipStaysDocked_IsReadByParts(bool stationKeptTheStack, bool craftIsTheShips)
        {
            RecordingTree tree = stationKeptTheStack
                ? OtherCraftLeavesFirst(PidB, GuidB, PidNew, GuidNew, PidB, GuidB)
                : OtherCraftLeavesFirst(PidA, GuidA, PidA, GuidA, PidNew, GuidNew);

            // Without parts the reader cannot tell the craft from the ship or the station, and says so.
            Assert.Equal(MissionTripReader.ProblemUndockSides, Read(tree).Problem);

            uint craft = craftIsTheShips ? 3u : 13u;
            Parts(tree, "A0", 1, 2, 3);
            Parts(tree, "AB", 1, 2, 3, 11, 12, 13);
            Parts(tree, "L1", craft);
            Parts(tree, "AB2", 1, 2, craftIsTheShips ? 13u : 3u, 11, 12);
            Parts(tree, "A1", craftIsTheShips ? new uint[] { 1, 2 } : new uint[] { 1, 2, 3 });
            Parts(tree, "B1", craftIsTheShips ? new uint[] { 11, 12, 13 } : new uint[] { 11, 12 });

            MissionTrip trip = Read(tree);

            Assert.Null(trip.Problem);
            Assert.Equal(2, trip.Stops.Count);
            AssertStop(trip.Stops[0], PidB, 100, 300, 1);
            AssertStop(trip.Stops[1], PidC, 400, double.NaN, 1);

            // Up to the craft's undock the ship has not left the station.
            foreach (string id in new[] { "A1", "B1", "AC" })
                tree.Recordings.Remove(id);
            tree.BranchPoints.RemoveRange(2, 2);
            AssertStop(Assert.Single(Read(tree).Stops), PidB, 100, double.NaN, 1);
        }

        [Fact]
        public void CraftThatLeftTheStation_IsAnotherVessel()
        {
            RecordingTree tree = OtherCraftLeavesFirst(PidB, GuidB, PidNew, GuidNew, PidB, GuidB);
            tree.BranchPoints[3].TargetVesselPersistentId = PidL;
            tree.BranchPoints[3].TargetVesselGuid = GuidL;
            Parts(tree, "A0", 1, 2);
            Parts(tree, "AB", 1, 2, 11, 12, 13);
            Parts(tree, "L1", 13);
            Parts(tree, "AB2", 1, 2, 11, 12);
            Parts(tree, "A1", 1, 2);
            Parts(tree, "B1", 11, 12);

            MissionTrip trip = Read(tree);

            Assert.Null(trip.Problem);
            AssertStop(trip.Stops[1], PidL, 400, double.NaN, 1);
        }

        [Fact]
        public void TwoStationsInOneStack_IsAProblem()
        {
            // The ship carries B to C and leaves both there.
            RecordingTree tree = OneStop(PidB, GuidB, PidNew, GuidNew, PidB, GuidB);
            tree.BranchPoints.RemoveAt(1);
            tree.Recordings.Remove("A1");
            tree.Recordings.Remove("B1");
            tree.Recordings["AB"].ChildBranchPointId = "dock2";
            Add(tree, Rec("ABC", PidC, GuidC, null, 0, 200, 300, parentBp: "dock2", childBp: "u"));
            Add(tree, Rec("A1", PidNew, GuidNew, null, 0, 300, 400, parentBp: "u"));
            Add(tree, Rec("C1", PidC, GuidC, null, 0, 300, 400, parentBp: "u"));
            tree.BranchPoints.Add(Dock("dock2", 200, PidC, GuidC, new[] { "AB" }, "ABC"));
            tree.BranchPoints.Add(BP("u", BranchPointType.Undock, 300, new[] { "ABC" }, new[] { "A1", "C1" }));

            Assert.Equal(new[] { PidB, PidC }, Read(tree).Stops.Select(s => s.StationPid));
            Assert.Equal(MissionTripReader.ProblemUndockSides, Read(tree).Problem);

            Parts(tree, "A0", 1);
            Parts(tree, "AB", 1, 11);
            Parts(tree, "ABC", 1, 11, 21);
            Parts(tree, "A1", 1);
            Parts(tree, "C1", 11, 21);
            Assert.Equal(MissionTripReader.ProblemUndockSides, Read(tree).Problem);

            // A trip that starts in that stack has no one station it leaves.
            tree.Recordings.Remove("A1");
            tree.Recordings.Remove("C1");
            tree.BranchPoints.RemoveAt(2);
            Assert.Null(Read(tree).Problem);
            Assert.Equal(MissionTripReader.ProblemSeveralStations, Read(tree, ("ABC", 250, 300)).Problem);
        }

        [Fact]
        public void KerbalOfTheShipBoardedTheStation_TheDockIsStillAStop()
        {
            RecordingTree tree = Tree("t", new[]
            {
                Ground(Rec("A0", PidA, GuidA, null, 0, 0, 100, childBp: "eva")),
                Rec("A1", PidA, GuidA, null, 0, 100, 300, parentBp: "eva", childBp: "dock"),
                Rec("K", PidL, GuidL, null, 0, 100, 200, parentBp: "eva", childBp: "board"),
                Rec("B1", PidB, GuidB, null, 0, 200, 300, parentBp: "board", childBp: "dock"),
                Rec("AB", PidB, GuidB, null, 0, 300, 400, parentBp: "dock"),
            }, new[]
            {
                BP("eva", BranchPointType.EVA, 100, new[] { "A0" }, new[] { "A1", "K" }),
                BP("board", BranchPointType.Board, 200, new[] { "K" }, new[] { "B1" }, targetPid: PidB, mergeCause: "BOARD"),
                Dock("dock", 300, PidB, GuidB, new[] { "A1", "B1" }, "AB"),
            });
            tree.BranchPoints[1].TargetVesselGuid = GuidB;

            AssertStop(Assert.Single(Read(tree).Stops), PidB, 300, double.NaN, 1);
        }

        [Fact]
        public void OwnLanderDockedToTheStationFirst_TheShipsDockIsAStop()
        {
            RecordingTree tree = Tree("t", new[]
            {
                Ground(Rec("A0", PidA, GuidA, null, 0, 0, 100, childBp: "u")),
                Rec("A1", PidA, GuidA, null, 0, 100, 300, parentBp: "u", childBp: "dock2"),
                Rec("L1", PidL, GuidL, null, 0, 100, 200, parentBp: "u", childBp: "dock"),
                Rec("LB", PidB, GuidB, null, 0, 200, 300, parentBp: "dock", childBp: "dock2"),
                Rec("ALB", PidB, GuidB, null, 0, 300, 400, parentBp: "dock2"),
            }, new[]
            {
                BP("u", BranchPointType.Undock, 100, new[] { "A0" }, new[] { "A1", "L1" }),
                Dock("dock", 200, PidB, GuidB, new[] { "L1" }, "LB"),
                Dock("dock2", 300, PidB, GuidB, new[] { "A1", "LB" }, "ALB"),
            });

            AssertStop(Assert.Single(Read(tree).Stops), PidB, 200, double.NaN, 2);
            AssertStop(Assert.Single(Read(tree, ("A0", 0, 100), ("A1", 100, 300), ("ALB", 300, 400)).Stops),
                PidB, 300, double.NaN, 1);
            AssertStop(Assert.Single(Read(tree, ("L1", 100, 200), ("LB", 200, 300), ("ALB", 300, 400)).Stops),
                PidB, 200, double.NaN, 1);
        }

        [Fact]
        public void ReFlyOfAStationWithANewIdentity_IsTheStation()
        {
            RecordingTree tree = OneStop(PidA, GuidA, PidA, GuidA, PidNew, GuidNew);
            Add(tree, Rec("B0fork", PidNew, GuidNew, null, 0, 200, 300, parentBp: "undock", childBp: "dock2"));
            tree.Recordings["A1"].ChildBranchPointId = "dock2";
            Add(tree, Rec("AB2", PidA, GuidA, null, 0, 300, 400, parentBp: "dock2"));
            tree.BranchPoints.Add(Dock("dock2", 300, PidNew, GuidNew, new[] { "A1", "B0fork" }, "AB2"));
            Parts(tree, "A0", 1);
            Parts(tree, "AB", 1, 11);
            Parts(tree, "A1", 1);
            Parts(tree, "B1", 11);
            Parts(tree, "B0fork", 11);

            AssertStop(Assert.Single(Read(tree).Stops), PidB, 100, double.NaN, 2);

            // The undock lists only the half the Re-Fly replaced.
            tree.Recordings.Remove("B1");
            MissionTrip trip = Read(tree);
            Assert.Null(trip.Problem);
            AssertStop(Assert.Single(trip.Stops), PidB, 100, double.NaN, 2);
        }

        [Fact]
        public void HalfWithoutASnapshot_IsToldByWhoItIs()
        {
            RecordingTree tree = OneStop(PidB, GuidB, PidNew, GuidNew, PidB, GuidB);
            Parts(tree, "A0", 1);
            Parts(tree, "AB", 1, 11);
            Parts(tree, "B1", 11);

            Assert.Null(Read(tree, ("A1", 200, 300)).Problem);
            AssertStop(Assert.Single(Read(tree).Stops), PidB, 100, 200, 1);
        }

        [Fact]
        public void TripThatStartsAtALaterVisit_LeavesAtThatVisitsUndock()
        {
            RecordingTree tree = OneStop(PidB, GuidB, PidNew, GuidNew, PidB, GuidB);
            tree.Recordings["A1"].ChildBranchPointId = "dock2";
            tree.Recordings["B1"].ChildBranchPointId = "dock2";
            Add(tree, Rec("AB2", PidB, GuidB, null, 0, 300, 400, parentBp: "dock2", childBp: "undock2"));
            Add(tree, Rec("A2", PidNew, GuidNew, null, 0, 400, 500, parentBp: "undock2"));
            Add(tree, Rec("B2", PidB, GuidB, null, 0, 400, 500, parentBp: "undock2"));
            tree.BranchPoints.Add(Dock("dock2", 300, PidB, GuidB, new[] { "A1", "B1" }, "AB2"));
            tree.BranchPoints.Add(BP("undock2", BranchPointType.Undock, 400, new[] { "AB2" }, new[] { "A2", "B2" }));

            MissionTrip trip = Read(tree, ("AB2", 350, 400), ("A2", 400, 500));

            Assert.Equal(PidB, trip.StartStationPid);
            Assert.Equal(400, trip.StartUndockUT);
            Assert.Empty(trip.Stops);
        }

        [Fact]
        public void TugThatVisitsTheStationLater_IsNotTheMissionsShip()
        {
            // The station was last recorded docked to the ship; the ship's undock was not recorded.
            RecordingTree tree = OneStop(PidB, GuidB, PidNew, GuidNew, PidB, GuidB);
            tree.Recordings.Remove("A1");
            tree.Recordings.Remove("B1");
            tree.Recordings["AB"].ChildBranchPointId = null;
            tree.BranchPoints.RemoveAt(1);
            Add(tree, Rec("T", PidC, GuidC, null, 0, 200, 300, childBp: "dock2"));
            Add(tree, Rec("TB", PidB, GuidB, null, 0, 300, 400, parentBp: "dock2"));
            tree.BranchPoints.Add(Dock("dock2", 300, PidB, GuidB, new[] { "T" }, "TB"));

            Assert.Null(Read(tree, ("T", 200, 300), ("TB", 300, 400)));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ReFlyOfTheStationHalf_IsTheStation(bool parts)
        {
            // The Re-Fly's recording names the undock, the undock does not list it.
            RecordingTree tree = OneStop(PidB, GuidB, PidNew, GuidNew, PidB, GuidB);
            Add(tree, Rec("B1fork", PidB, GuidB, null, 0, 200, 300, parentBp: "undock", childBp: "dock2"));
            tree.Recordings["A1"].ChildBranchPointId = "dock2";
            Add(tree, Rec("AB2", PidB, GuidB, null, 0, 300, 400, parentBp: "dock2"));
            tree.BranchPoints.Add(Dock("dock2", 300, PidB, GuidB, new[] { "A1", "B1fork" }, "AB2"));
            if (parts)
            {
                Parts(tree, "A0", 1);
                Parts(tree, "AB", 1, 11);
                Parts(tree, "A1", 1);
                Parts(tree, "B1", 11);
                Parts(tree, "B1fork", 11);
            }

            MissionTrip trip = Read(tree);

            Assert.Null(trip.Problem);
            AssertStop(Assert.Single(trip.Stops), PidB, 100, double.NaN, 2);
            Assert.Null(Read(tree, ("B1fork", 200, 300)));
        }

        // The ship docked C, the Re-Fly that replaced that flight did not, and was resumed later.
        private static RecordingTree ReplacedFlight()
        {
            RecordingTree tree = OneStop(PidB, GuidB, PidNew, GuidNew, PidB, GuidB);
            tree.Recordings["A1"].ChildBranchPointId = "dock2";
            Add(tree, Rec("AC", PidNew, GuidNew, null, 0, 300, 400, parentBp: "dock2"));
            tree.BranchPoints.Add(Dock("dock2", 300, PidC, GuidC, new[] { "A1" }, "AC"));
            Add(tree, Rec("A1fork", PidNew, GuidNew, null, 0, 200, 500, parentBp: "undock", childBp: "resume"));
            return tree;
        }

        [Fact]
        public void ResumedShip_GoesOnFromTheRecordingItsBranchPointNames()
        {
            RecordingTree tree = ReplacedFlight();
            Add(tree, Rec("A3", PidNew, GuidNew, null, 0, 600, 700, parentBp: "resume"));
            tree.BranchPoints.Add(BP("resume", BranchPointType.VesselSwitchContinuation, 600, new[] { "A1fork" }, new[] { "A3" }));

            MissionTrip trip = Read(tree, ("A3", 600, 700));

            Assert.Null(trip.StartStation);
            Assert.Null(trip.Problem);
        }

        [Fact]
        public void ResumedShip_WithNothingToTellTheTwoFlightsApart_IsAProblem()
        {
            RecordingTree tree = ReplacedFlight();
            Add(tree, Rec("A3", PidNew, GuidNew, null, 0, 600, 700));

            Assert.Equal(MissionTripReader.ProblemTwoFlights, Read(tree, ("A3", 600, 700)).Problem);
        }

        [Fact]
        public void LaterPieceOfAChain_HoldsWhatThePieceBeforeItHeld()
        {
            RecordingTree tree = OneStop(PidB, GuidB, PidNew, GuidNew, PidB, GuidB);
            tree.Recordings["A1"].ChainId = "ship";
            // Neither its pid nor its guid names the ship.
            Add(tree, Rec("A2", PidL, GuidL, "ship", 1, 300, 400));

            MissionTrip trip = Read(tree, ("A2", 300, 400));

            Assert.NotNull(trip);
            Assert.Null(trip.StartStation);
        }

        [Theory]
        [InlineData(BranchPointType.EVA, PidB, GuidB)]
        [InlineData(BranchPointType.JointBreak, PidB, GuidB)]
        [InlineData(BranchPointType.Breakup, PidB, GuidB)]
        [InlineData(BranchPointType.EVA, PidA, GuidA)]
        [InlineData(BranchPointType.Breakup, PidA, GuidA)]
        public void PartLostOrKerbalOutWhileDocked_TheShipStaysDocked(BranchPointType type, uint stackPid, string stackGuid)
        {
            RecordingTree tree = Tree("t", new[]
            {
                Ground(Rec("A0", PidA, GuidA, null, 0, 0, 100, childBp: "dock")),
                Rec("AB", stackPid, stackGuid, null, 0, 100, 150, parentBp: "dock", childBp: "split"),
                Rec("AB2", stackPid, stackGuid, null, 0, 150, 200, parentBp: "split", childBp: "undock"),
                Rec("K", PidL, GuidL, null, 0, 150, 200, parentBp: "split"),
                Rec("A1", PidNew, GuidNew, null, 0, 200, 300, parentBp: "undock"),
                Rec("B1", PidB, GuidB, null, 0, 200, 300, parentBp: "undock"),
            }, new[]
            {
                Dock("dock", 100, PidB, GuidB, new[] { "A0" }, "AB"),
                BP("split", type, 150, new[] { "AB" }, new[] { "AB2", "K" }),
                BP("undock", BranchPointType.Undock, 200, new[] { "AB2" }, new[] { "A1", "B1" }),
            });

            MissionTrip trip = Read(tree);

            AssertStop(Assert.Single(trip.Stops), PidB, 100, 200, 1);
            Assert.Null(trip.Problem);
            Assert.Null(Read(tree, ("K", 150, 200)).StartStation);
        }

        [Fact]
        public void RecordingsThatNameEachOther_AreAProblem()
        {
            RecordingTree tree = Tree("t", new[]
            {
                Ground(Rec("A0", PidA, GuidA, null, 0, 0, 100, parentBp: "u2", childBp: "u1")),
                Rec("A1", PidA, GuidA, null, 0, 100, 200, parentBp: "u1", childBp: "u2"),
            }, new[]
            {
                BP("u1", BranchPointType.EVA, 100, new[] { "A0" }, new[] { "A1" }),
                BP("u2", BranchPointType.EVA, 200, new[] { "A1" }, new[] { "A0" }),
            });
            Add(tree, Ground(Rec("R", PidC, GuidC, null, 0, 0, 100)));
            tree.RootRecordingId = "R";

            Assert.Equal(MissionTripReader.ProblemCycle, Read(tree, ("R", 0, 100)).Problem);
        }

        [Fact]
        public void LineOfARouteWhoseStationsDiffer_SaysWhat()
        {
            MissionTrip trip = Read(OneStop(PidB, GuidB, PidNew, GuidNew, PidB, GuidB));
            var loop = new Mission("loop", "t", "Loop");
            var route = new Mission("r" + StationLoopCancel.RouteBackingIdSuffix, "t", "Route")
            {
                KnownTrip = MissionTripTestSupport.Trip(0u, double.NaN, (PidB, 100)),
            };

            Assert.EndsWith("problem=none", TripTiming.FormatLine(loop, trip, out string verdict));
            Assert.Null(verdict);
            Assert.EndsWith("route=same", TripTiming.FormatLine(route, trip, out _));
            route.KnownTrip.Stops[0].DockUT = 150;
            Assert.EndsWith("route=used: destination route=200@150.00", TripTiming.FormatLine(route, trip, out _));
            route.KnownTrip = null;
            Assert.EndsWith("route=used: destination route=none", TripTiming.FormatLine(route, trip, out _));
            Assert.EndsWith(" none", TripTiming.FormatLine(loop, null, out _));
            Assert.EndsWith(" none route=used", TripTiming.FormatLine(route, null, out _));
            trip.Problem = MissionTripReader.ProblemUndockSides;
            Assert.EndsWith("route=used", TripTiming.FormatLine(route, trip, out _));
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

        private static void Parts(RecordingTree tree, string id, params uint[] pids)
        {
            var snapshot = new ConfigNode("VESSEL");
            foreach (uint pid in pids)
                snapshot.AddNode("PART").AddValue("persistentId", pid.ToString(CultureInfo.InvariantCulture));
            tree.Recordings[id].GhostVisualSnapshot = snapshot;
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
