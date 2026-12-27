using System.Collections.Generic;
using System.Linq;
using Xunit;
using static Parsek.Tests.CrossTreeDockFixture;

namespace Parsek.Tests
{
    /// <summary>
    /// Which vessels of a tree came with the flight (<see cref="OwnShips"/>): a loop never waits for one of those, and always
    /// for a station or a ship of another flight. The ship is A, its lander L, its kerbal K; station B and ship R are not its own.
    /// </summary>
    [Collection("Sequential")]
    public class OwnShipsTests
    {
        private const uint PidL = 400, PidK = 500, PidR = 600;
        private const string GuidL = "ffffffffffffffffffffffffffffffff", GuidK = "dddddddddddddddddddddddddddddddd",
            GuidR = "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee", Other = "99999999999999999999999999999999";

        private static Recording From(string situation, Recording rec)
        {
            rec.StartSituation = situation;
            return rec;
        }

        private static BranchPoint Dock(string id, double ut, uint pid, string guid, string[] parents, string child)
        {
            BranchPoint bp = BP(id, BranchPointType.Dock, ut, parents, new[] { child }, targetPid: pid, mergeCause: "DOCK");
            bp.TargetVesselGuid = guid;
            return bp;
        }

        // A leaves the ground, lets its lander go and docks with it again.
        private static RecordingTree WithLander(string startSituation = "Prelaunch") => Tree("t", new[]
        {
            From(startSituation, Rec("A0", PidA, GuidA, null, 0, 0, 100, childBp: "undock")),
            Rec("A1", PidA, GuidA, null, 0, 100, 200, parentBp: "undock", childBp: "dock"),
            Rec("L1", PidL, GuidL, null, 0, 100, 200, parentBp: "undock", childBp: "dock"),
            Rec("A2", PidA, GuidA, null, 0, 200, 300, parentBp: "dock"),
        }, new[]
        {
            BP("undock", BranchPointType.Undock, 100, new[] { "A0" }, new[] { "A1", "L1" }),
            Dock("dock", 200, PidL, GuidL, new[] { "A1", "L1" }, "A2"),
        });

        // A docks with station B, whose own recording lies in the tree too, and leaves it.
        private static RecordingTree WithStation() => Tree("t", new[]
        {
            From("Prelaunch", Rec("A0", PidA, GuidA, null, 0, 0, 100, childBp: "dock")),
            Rec("B0", PidB, GuidB, null, 0, 50, 100, childBp: "dock"),
            Rec("AB", PidB, GuidB, null, 0, 100, 200, parentBp: "dock", childBp: "undock"),
            Rec("A1", PidA, GuidA, null, 0, 200, 300, parentBp: "undock"),
            Rec("B1", PidB, GuidB, null, 0, 200, 300, parentBp: "undock"),
        }, new[]
        {
            Dock("dock", 100, PidB, GuidB, new[] { "A0", "B0" }, "AB"),
            BP("undock", BranchPointType.Undock, 200, new[] { "AB" }, new[] { "A1", "B1" }),
        });

        // A's kerbal walks over to ship R, which came to fetch it, and flies it on.
        private static RecordingTree WithRescue(TerminalState? end)
        {
            Recording kerbal = Rec("K", PidK, GuidK, null, 0, 100, 200, parentBp: "eva", childBp: "board");
            kerbal.EvaCrewName = "Jeb";
            Recording rescue = Rec("R1", PidR, GuidR, null, 0, 200, 300, parentBp: "board");
            rescue.TerminalStateValue = end;
            BranchPoint board = BP("board", BranchPointType.Board, 200, new[] { "K" }, new[] { "R1" }, targetPid: PidR, mergeCause: "BOARD");
            board.TargetVesselGuid = GuidR;
            return Tree("t", new[]
            {
                From("Prelaunch", Rec("A0", PidA, GuidA, null, 0, 0, 100, childBp: "eva")),
                Rec("A1", PidA, GuidA, null, 0, 100, 300, parentBp: "eva"), kerbal, rescue,
            }, new[] { BP("eva", BranchPointType.EVA, 100, new[] { "A0" }, new[] { "A1", "K" }), board });
        }

        [Fact]
        public void TheLanderTheFlightBrought_IsItsOwn()
        {
            OwnShips own = MissionTripReader.ReadOwnShips(WithLander());
            Assert.All(new[] { "A0", "A1", "L1", "A2" }, id => Assert.True(own.Has(id, 0, null), id));
            Assert.True(own.Has(null, PidL, GuidL));
            // catches: another launch of the same craft file taken for the lander, both bear the same pid.
            Assert.False(own.Has(null, PidL, Other));
            Assert.False(own.Has("elsewhere", PidB, GuidB));
        }

        // catches: a station taken for the flight's own because its recording lies in the flight's tree.
        [Fact]
        public void AStationWithARecordingInTheTree_IsNotItsOwn()
        {
            OwnShips own = MissionTripReader.ReadOwnShips(WithStation());
            Assert.All(new[] { "A0", "A1" }, id => Assert.True(own.Has(id, PidA, GuidA), id));
            Assert.All(new[] { "B0", "AB", "B1" }, id => Assert.False(own.Has(id, PidB, GuidB), id));
            Assert.False(own.Has(null, PidB, GuidB));
        }

        // catches: a real ship of the flight a ghost is drawn beside, or a real station it is no longer drawn beside.
        [Fact]
        public void TheVesselsAlwaysDrawnAsRecorded_AreTheShipsOfTheFlight()
        {
            Assert.Equal(new[] { PidA, PidL }, MissionTripReader.ReadOwnShips(WithLander()).Pids().OrderBy(p => p));
            Assert.Equal(new[] { PidA }, MissionTripReader.ReadOwnShips(WithStation()).Pids());
            // One pid, two launches: a ghost is bound by the pid, so it is left to the station.
            RecordingTree same = WithStation();
            foreach (string id in new[] { "B0", "AB", "B1" })
                same.Recordings[id].VesselPersistentId = PidA;
            Assert.Empty(MissionTripReader.ReadOwnShips(same).Pids());
        }

        // catches: the station a recording began docked to cleared as a lander: nothing says which the undocked half is.
        [Fact]
        public void AHalfThatMayBeAStation_IsNotItsOwn()
        {
            OwnShips own = MissionTripReader.ReadOwnShips(WithLander("Orbiting"));
            Assert.False(own.Has("L1", PidL, GuidL));
            Assert.False(own.Has(null, PidL, GuidL));
            // catches: the station's half told as own by the pid it shares with the docked pair the flight began as.
            Assert.All(new[] { "A0", "A1", "A2" }, id => Assert.False(own.Has(id, PidA, GuidA), id));
            Assert.False(own.Has(null, PidA, GuidA));
            Assert.False(own.HasNot(null, PidA, GuidA));
            Assert.Empty(own.Pids());
        }

        // The recorded flight without its rows before the dock, as when the player flew the docked pair on and undocked.
        // catches: the station's place drifting 244 m with every launch, because its half was taken for the flight's own ship
        // and the loop was timed by the orbit of the other half.
        [Fact]
        public void AFlightThatBeganDocked_IsTimedByTheStationItLeft()
        {
            LoopRules.LoopFlight.ResetProduct();
            using (LoopRules.LoopWorld world = LoopRules.LoopWorld.Stock())
                try
                {
                    LoopRules.LoopFlight f = LoopRules.LoopFlight.Fixture(world, "bdock-recorded");
                    BranchPoint dock = f.Tree.BranchPoints.Where(b => b.Type == BranchPointType.Dock).OrderBy(b => b.UT).First();
                    Recording pair = f.Tree.Recordings[dock.ChildRecordingIds[0]];
                    foreach (string id in f.Tree.Recordings.Values.Where(r => r.EndUT <= dock.UT + 1.0 && r != pair).Select(r => r.RecordingId).ToList())
                        f.Tree.Recordings.Remove(id);
                    f.Tree.BranchPoints.RemoveAll(b => b.UT <= dock.UT + 1e-6);
                    pair.ParentBranchPointId = pair.ChainId = null;
                    pair.StartSituation = "Orbiting";
                    f.Tree.RootRecordingId = pair.RecordingId;
                    f.Committed = f.Committed.Where(r => r.TreeId != f.Tree.Id || f.Tree.Recordings.ContainsKey(r.RecordingId)).ToList();
                    uint station = dock.TargetVesselPersistentId;
                    Assert.Equal(station, pair.VesselPersistentId);

                    f.Loop();
                    Assert.True(f.Refusal == null, f.Refusal);
                    Assert.DoesNotContain(station, f.Unit.StationsAsRecorded ?? new uint[0]);
                    double lap = 1998.8673;
                    List<LoopRules.LaunchTable.Launch> launches = LoopRules.LaunchTable.First(f.Unit, 5);
                    double laps = (launches[4].UT - launches[0].UT) / lap;
                    Assert.InRange((laps - System.Math.Round(laps)) * lap, -0.01, 0.01);
                }
                finally
                {
                    LoopRules.LoopFlight.ResetProduct();
                }
        }

        // A ship that came to fetch the crew is another flight's while it stays up, and has no place in the sky to wait for
        // once the crew brought it down (rules file, the table of clocks). The kerbal is always the flight's own.
        [Theory]
        [InlineData(TerminalState.Orbiting, false)]
        [InlineData(null, false)]
        [InlineData(TerminalState.Landed, true)]
        [InlineData(TerminalState.Splashed, true)]
        [InlineData(TerminalState.Recovered, true)]
        public void AShipThatFetchedTheCrew_CountsOnlyWhereItCanBeMetAgain(TerminalState? end, bool isOwn)
        {
            OwnShips own = MissionTripReader.ReadOwnShips(WithRescue(end));
            Assert.True(own.Has("K", PidK, GuidK));
            Assert.Equal(isOwn, own.Has("R1", PidR, GuidR));
            Assert.Equal(isOwn, own.Has(null, PidR, GuidR));
        }

        // catches: "not its own" read as "of another flight" for a vessel that cannot be told.
        [Fact]
        public void AVesselOfAnotherFlight_IsKnownAsOne()
        {
            OwnShips own = MissionTripReader.ReadOwnShips(WithStation());
            Assert.True(own.HasNot("B1", PidB, GuidB));
            Assert.True(own.HasNot(null, PidB, GuidB));
            Assert.False(own.HasNot("A1", PidA, GuidA));
            Assert.False(own.HasNot(null, PidR, GuidR));
            Assert.False(MissionTripReader.ReadOwnShips(WithLander("Orbiting")).HasNot("L1", PidL, GuidL));
        }

        // What the launch rules read: the vessels the flight was recorded beside, whichever of the two carries the section.
        private static ConstraintExtraction Extract(RecordingTree tree, string owner, uint anchorPid, string anchorId, bool reads = true, double from = -1.0)
        {
            Recording at = tree.Recordings[owner];
            at.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic, referenceFrame = ReferenceFrame.Relative, source = TrackSectionSource.Active,
                startUT = at.StartUT + 10, endUT = at.EndUT - 10, anchorVesselId = anchorPid, anchorRecordingId = anchorId,
                frames = new List<TrajectoryPoint>(), checkpoints = new List<OrbitSegment>(),
            });
            foreach (Recording r in tree.Recordings.Values)
            {
                r.StartBodyName = r.SegmentBodyName = "Kerbin";
                r.OrbitSegments.Add(new OrbitSegment { startUT = r.StartUT, endUT = r.EndUT, bodyName = "Kerbin", semiMajorAxis = 700000 });
            }
            var structure = MissionStructureBuilder.Build(tree);
            using (LoopRules.LoopWorld world = LoopRules.LoopWorld.Stock())
                return MissionLoopUnitBuilder.ExtractPeriodicityConstraints(
                    MissionThroughLineBuilder.Build(structure), MissionCompositionBuilder.Build(structure), tree.Recordings.Values.ToList(),
                    new HashSet<string>(), world.Bodies, from, ownShips: reads ? MissionTripReader.ReadOwnShips(tree) : null);
        }

        // catches: a loop refused its launch rule, or timed to a station, because its own lander flew beside it.
        [Theory]
        [InlineData("A1", 0u, "L1")]
        [InlineData("A1", PidL, null)]
        [InlineData("L1", 0u, "A1")]
        [InlineData("L1", PidA, null)]
        public void FlyingBesideTheFlightsOwnShip_AsksForNothing(string owner, uint pid, string recording)
        {
            Assert.NotEqual(Support.UnsupportedRendezvous, Extract(WithLander(), owner, pid, recording).Support);
        }

        // catches: a loop that begins at a station no longer waiting for it: the station's own recording is then the earliest one.
        [Theory]
        [InlineData("A1", 0u, "B1")]
        [InlineData("B1", 0u, "A1")]
        public void AStationTheLoopBeginsAt_IsStillAskedFor(string owner, uint pid, string recording)
        {
            ConstraintExtraction read = Extract(WithStation(), owner, pid, recording, from: 190);
            Assert.Equal(Support.UnsupportedRendezvous, read.Support); // named, and gone
            Assert.Contains("pid=" + PidB, read.UnsupportedReason);
        }

        // catches: the mirror: a real station no longer waited for, seen from the ship or from the station.
        [Theory]
        [InlineData("AB", PidA, "A0")]
        [InlineData("A1", 0u, "B1")]
        [InlineData("B1", 0u, "A1")]
        public void FlyingBesideAStation_StillAsksForIt(string owner, uint pid, string recording)
        {
            ConstraintExtraction read = Extract(WithStation(), owner, pid, recording);
            Assert.Equal(Support.UnsupportedRendezvous, read.Support); // the station is gone, so the loop cannot meet it
            Assert.Equal(Extract(WithStation(), owner, pid, recording, reads: false).UnsupportedReason, read.UnsupportedReason);
        }
    }
}
