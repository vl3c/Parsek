using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// <see cref="RivalSeams"/> (multiplayer, todo MP-RIVAL-SEAM-BLANK): where a rival's ship goes on in another recording, the
    /// engine is told what it is told of the player's own (<see cref="SeamCarry.BuildLinks"/>).
    /// </summary>
    [Collection("Sequential")]
    public class RivalSeamsTests : IDisposable
    {
        public RivalSeamsTests()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => { };
        }

        public void Dispose()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static Recording Rec(string id, double start, double end, string chain = null, int index = -1, int branch = 0,
            string from = null, string to = null)
            => new Recording
            {
                RecordingId = id, VesselName = id, TreeId = "tree", ChainId = chain, ChainIndex = index, ChainBranch = branch,
                ParentBranchPointId = from, ChildBranchPointId = to,
                Points = new List<TrajectoryPoint> { Point(start), Point(end) },
            };

        private static TrajectoryPoint Point(double ut) => new TrajectoryPoint
        {
            ut = ut, bodyName = "Kerbin", rotation = new UnityEngine.Quaternion(0f, 0f, 0f, 1f), recordedGroundClearance = double.NaN,
        };

        private static ConfigNode Craft(string part = "mk1pod", string mark = "1")
        {
            var node = new ConfigNode("VESSEL");
            ConfigNode there = node.AddNode("PART");
            there.AddValue("name", part);
            there.AddValue("mark", mark);
            return node;
        }

        private static RivalFlight Flight(Recording rec, string player = "ana", bool opened = true, ConfigNode craft = null)
        {
            RivalFlightHeader header = RivalFlightFlattenTests.HeaderOf(rec);
            header.PlayerId = player;
            header.TerminalStateValue = rec.TerminalStateValue;
            header.ChainId = rec.ChainId;
            header.ChainIndex = rec.ChainIndex;
            header.ChainBranch = rec.ChainBranch;
            header.ParentBranchPointId = rec.ParentBranchPointId;
            header.ChildBranchPointId = rec.ChildBranchPointId;
            var flight = new RivalFlight(header);
            if (opened)
                Assert.True(flight.AttachPayload(new RivalFlightPayload { Points = rec.Points.ToList(), GhostVisualSnapshot = craft ?? Craft() },
                    RivalFlightFlattenTests.Body, out string reason), reason);
            return flight;
        }

        private static TrajectoryPlaybackFlags[] Stamped(double ut, IReadOnlyList<RivalFlight> flights, Func<int, bool> hasGhost = null,
            Func<int, int> shipOf = null, int skipped = -1)
        {
            var flags = new TrajectoryPlaybackFlags[flights.Count];
            if (skipped >= 0)
                flags[skipped].skipGhost = true;
            new RivalSeams(flights, shipOf ?? (i => -1), RecordingSidecarStore.ConfigNodesEquivalent).Stamp(ut, flags, hasGhost ?? (i => true));
            return flags;
        }

        private static RivalFlight[] Flights(params Recording[] of) => of.Select(r => Flight(r)).ToArray();

        /// <summary>The same missions as the player's own and as a rival's: at every end the same is said of it.</summary>
        [Fact]
        public void ARivalsSeams_AreThoseOfTheOwnRecordings()
        {
            Recording debris = Rec("debris", 200.04, 300, from: "undock");
            debris.IsDebris = true;
            Recording wreck = Rec("wreck", 100, 200, to: "crash");
            wreck.TerminalStateValue = TerminalState.Destroyed;
            Recording elsewhere = Rec("elsewhere", 200.04, 300, from: "undock");
            elsewhere.TreeId = "other";
            var own = new List<Recording>
            {
                Rec("stack", 100, 200, to: "undock"), Rec("ship", 200.04, 300, from: "undock", to: "dock"),
                Rec("station", 200.06, 300.1, from: "undock", to: "dock"), debris, elsewhere, Rec("again", 300.12, 400, from: "dock", to: "late"),
                Rec("late", 401, 500, from: "late"), wreck, Rec("after", 200.04, 300, from: "crash"), Rec("gone", 200.04, 200.1, from: "crash"),
                Rec("c", 700.3, 800, "chain", 5), Rec("a", 500, 600, "chain", 0), Rec("side", 600.1, 700, "chain", 1, branch: 1),
                Rec("b", 600.2, 700, "chain", 3), Rec("x", 10, 20, "far", 0), Rec("y", 20.7, 30, "far", 1),
            };
            RivalFlight[] rivals = Flights(own.ToArray());
            List<SeamCarryLink> links = SeamCarry.BuildLinks(own);
            int seen = 0;
            for (int i = 0; i < own.Count; i++)
            {
                TrajectoryPlaybackFlags flags = Stamped(own[i].EndUT + 0.02, rivals)[i];
                SeamCarryLink link = links.SingleOrDefault(l => l.From == i && l.Successors != null);
                Assert.Equal(link.Successors, flags.seamSuccessors);
                if (link.Successors == null)
                    continue;
                seen++;
                Assert.Equal(link.UntilUT, flags.seamUntilUT, 6);
                Assert.Equal(link.WaitsForBuild, flags.seamWaitsForBuild);
            }
            Assert.Equal(6, seen);
        }

        [Fact]
        public void AShipThatBrokeUp_GoesOnInNoKerbalAndNoDebris()
        {
            Recording wreck = Rec("wreck", 100, 200, to: "crash"), after = Rec("after", 200.04, 300, from: "crash");
            wreck.TerminalStateValue = TerminalState.Destroyed;
            Assert.Equal(new[] { 1 }, Stamped(200.02, new[] { Flight(wreck), Flight(after) })[0].seamSuccessors);
            Assert.Null(Stamped(200.02, new[] { Flight(wreck), Flight(after, craft: Craft("kerbalEVA")) })[0].seamSuccessors);
            Assert.Null(Stamped(200.02, new[] { Flight(wreck), Flight(after, opened: false) })[0].seamSuccessors);
            after.IsDebris = true;
            Assert.Null(Stamped(200.02, new[] { Flight(wreck), Flight(after) })[0].seamSuccessors);
        }

        [Fact]
        public void APieceTakesOver_FromItsStartOn_WhereTheOneBeforeWasDrawn()
        {
            RivalFlight[] flights = Flights(Rec("a", 100, 200, "chain", 0), Rec("b", 200, 300, "chain", 1));
            Assert.False(Stamped(199.98, flights)[1].isChainSeamSuccessor);
            Assert.True(Stamped(200.0, flights)[1].isChainSeamSuccessor);
            Assert.Null(Stamped(200.0, flights)[0].seamSuccessors);
            // A fast clock.
            Assert.True(Stamped(230.0, flights)[1].isChainSeamSuccessor);
            Assert.False(Stamped(200.0, flights, i => i != 0)[1].isChainSeamSuccessor);
            Assert.False(Stamped(200.0, flights, skipped: 0)[1].isChainSeamSuccessor);
        }

        [Fact]
        public void TwoPlayersWithOneMission_AndTwoShipsOfOneLoop_EachGoOnInTheirOwn()
        {
            Recording a = Rec("a", 100, 200, to: "p"), b = Rec("b", 200.04, 300, from: "p");
            RivalFlight[] two = { Flight(a, "ana"), Flight(b, "ana"), Flight(a, "bob"), Flight(b, "bob") };
            TrajectoryPlaybackFlags[] flags = Stamped(200.02, two);
            Assert.Equal(new[] { 1 }, flags[0].seamSuccessors);
            Assert.Equal(new[] { 3 }, flags[2].seamSuccessors);
            // The flight itself, then ship 0 and ship 1 of it.
            RivalFlight[] ships = Flights(a, b, a, b, a, b);
            flags = Stamped(200.02, ships, shipOf: i => i / 2 - 1);
            Assert.Equal(new[] { 1, 3, 5 }, new[] { 0, 2, 4 }.Select(i => flags[i].seamSuccessors.Single()));
        }

        /// <summary>A loop has no place for the recording of the docked ships; its ship is drawn through the stay instead.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AShipThatLeavesItsStation_GoesOnPastTheRecordingOfTheStay(bool stayWasCut)
        {
            Recording ship = Rec("ship", 100, 300, to: "dock"), after = Rec("after", 300.04, 400, from: "undock");
            Recording[] stay = stayWasCut
                ? new[] { Rec("stay", 200, 250, "chain", 0, from: "dock"), Rec("stay2", 250, 300, "chain", 1, to: "undock") }
                : new[] { Rec("stay", 200, 300, from: "dock", to: "undock") };
            RivalFlight[] flights = Flights(stay.Concat(new[] { ship, after, ship, after }).ToArray());
            int n = stay.Length;
            TrajectoryPlaybackFlags[] flags = Stamped(300.02, flights, shipOf: i => i < n + 2 ? -1 : 0);
            Assert.Equal(new[] { n + 3 }, flags[n + 2].seamSuccessors);
            // The flight itself has the recording of the stay.
            Assert.Null(flags[n].seamSuccessors);
            // So has a loop that has a place for it.
            flights = flights.Concat(Flights(stay)).ToArray();
            Assert.Null(Stamped(300.02, flights, shipOf: i => i < n + 2 ? -1 : 0)[n + 2].seamSuccessors);
        }

        [Fact]
        public void BranchPointsThatLeadInACircle_AreFollowedOnce()
        {
            Recording a = Rec("a", 100, 200, from: "p", to: "p"), b = Rec("b", 100, 200, from: "p", to: "q"), c = Rec("c", 100, 200, from: "q", to: "p");
            RivalFlight[] flights = Flights(a, b, c, Rec("ship", 100, 200, to: "p"));
            Assert.Null(Stamped(200.02, flights, shipOf: i => i < 3 ? -1 : 0)[3].seamSuccessors);
        }

        /// <summary>The place of the ship has the next launch already, or still the one before.</summary>
        [Fact]
        public void AnotherLaunchInThePlace_IsNotWhereTheShipGoesOn()
        {
            RivalFlight a = Flight(Rec("a", 100, 200, to: "p")), b = Flight(Rec("b", 200.04, 300, from: "p"));
            var places = new List<RivalFlight> { a, b };
            var seams = new RivalSeams(places, i => 0, RecordingSidecarStore.ConfigNodesEquivalent);
            var flags = new TrajectoryPlaybackFlags[2];
            seams.Stamp(200.02, flags, i => true);
            Assert.Equal(new[] { 1 }, flags[0].seamSuccessors);
            int[] first = flags[0].seamSuccessors;
            places[1] = b.MovedCopy(new RivalMove { Seconds = 5000, ShownFromUT = double.NegativeInfinity, ShownUntilUT = double.PositiveInfinity },
                RivalFlightFlattenTests.Body);
            flags = new TrajectoryPlaybackFlags[2];
            seams.Stamp(200.02, flags, i => true);
            Assert.Null(flags[0].seamSuccessors);
            places[0] = a.MovedCopy(new RivalMove { Seconds = 5000, ShownFromUT = double.NegativeInfinity, ShownUntilUT = double.PositiveInfinity },
                RivalFlightFlattenTests.Body);
            flags = new TrajectoryPlaybackFlags[2];
            seams.Stamp(5200.02, flags, i => true);
            Assert.Same(first, flags[0].seamSuccessors);
            Assert.Equal(5200.04, flags[0].seamUntilUT, 6);
        }

        [Fact]
        public void AStationLeftInOrbit_IsDrawnOnUntilTheDockedShipIs()
        {
            RivalFlightHeader header = RivalFlightFlattenTests.HeaderOf(Rec("station", 100, 200));
            header.ChildBranchPointId = "dock";
            header.LeftoverUntilUT = 900;
            var station = new RivalFlight(header);
            Assert.True(station.AttachPayload(new RivalFlightPayload { Points = new List<TrajectoryPoint> { Point(100), Point(200) } },
                RivalFlightFlattenTests.Body, out string reason), reason);
            var flights = new[] { station, Flight(Rec("stack", 900.02, 1000, from: "dock")) };
            Assert.Null(Stamped(200.02, flights)[0].seamSuccessors);
            Assert.Equal(new[] { 1 }, Stamped(900.01, flights)[0].seamSuccessors);
        }

        [Fact]
        public void AFlightWithoutItsFiles_HasNoSeam()
        {
            Recording a = Rec("a", 100, 200, to: "p"), b = Rec("b", 200.04, 300, from: "p");
            Assert.Null(Stamped(200.02, new[] { Flight(a, opened: false), Flight(b) })[0].seamSuccessors);
        }

        [Fact]
        public void TheGhostIsHandedOn_BetweenPiecesOfOneShip()
        {
            string Refusal(Action<Recording, Recording> how = null, ConfigNode now = null, double start = 200)
            {
                Recording a = Rec("a", 100, 200, "chain", 0), b = Rec("b", start, 300, "chain", 1);
                how?.Invoke(a, b);
                RivalFlight[] flights = { Flight(a), Flight(b, craft: now) };
                GhostSeamPair pair = new RivalSeams(flights, i => -1, RecordingSidecarStore.ConfigNodesEquivalent).PairOf(1);
                if (pair.refusal == GhostSeamRefusal.None)
                {
                    Assert.Equal(0, pair.predecessorIndex);
                    Assert.Same(flights[0].GhostVisualSnapshot, pair.predecessorSnapshot);
                }
                return GhostSeamHandover.Token(pair.refusal);
            }
            Assert.Equal("none", Refusal());
            Assert.Equal("snapshot-differs", Refusal(now: Craft(mark: "2")));
            Assert.Equal("eva-kerbal", Refusal(now: Craft("kerbalEVA")));
            Assert.Equal("time-gap", Refusal(start: 200.2));
            Assert.Equal("seat-dismount", Refusal((a, b) => a.ChildBranchPointId = "p"));
            Assert.Equal("predecessor-has-ending", Refusal((a, b) => a.TerminalStateValue = TerminalState.Landed));
            Assert.Equal("side-branch", Refusal((a, b) => a.ChainBranch = b.ChainBranch = 1));
            Assert.Equal("no-direct-predecessor", Refusal((a, b) => b.ChainId = "other"));
        }
    }
}
