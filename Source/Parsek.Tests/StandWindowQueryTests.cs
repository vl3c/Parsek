using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// What a finished flight left in the world and until when (multiplayer R3E-14; design 7.7, addition
    /// A2): the lander or station a rival sees after the flight, and nothing that is not there any more.
    /// </summary>
    [Collection("Sequential")]
    public class StandWindowQueryTests : IDisposable
    {
        private const string Ship = "11111111111111111111111111111111";
        private const string Other = "22222222222222222222222222222222";
        private const string PutBack = "33333333333333333333333333333333";

        private readonly List<Recording> ers = new List<Recording>();
        private readonly List<RecordingTree> trees = new List<RecordingTree>();
        private readonly List<GameAction> els = new List<GameAction>();

        public StandWindowQueryTests()
        {
            Reset();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose()
        {
            Reset();
        }

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            VesselNameStore.ResetForTesting();
            StandWindowQuery.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            Ledger.ResetForTesting();
        }

        private Recording Flight(string id, double start, double end, TerminalState? ending = TerminalState.Landed,
            uint pid = 7, string guid = Ship, string type = "Lander")
        {
            var rec = new Recording
            {
                RecordingId = id, VesselPersistentId = pid, RecordedVesselGuid = guid, TerminalStateValue = ending,
                ExplicitStartUT = start, ExplicitEndUT = end, VesselSnapshot = Snapshot(type, "LANDED"),
            };
            ers.Add(rec);
            return rec;
        }

        private static ConfigNode Snapshot(string type, string situation)
        {
            var node = new ConfigNode("VESSEL");
            if (type != null)
                node.AddValue("type", type);
            if (situation != null)
                node.AddValue("sit", situation);
            return node;
        }

        private RecordingTree Tree(params Recording[] flights)
        {
            var tree = new RecordingTree { Id = "t" + trees.Count, RootRecordingId = flights[0].RecordingId };
            foreach (Recording rec in flights)
            {
                rec.TreeId = tree.Id;
                tree.AddOrReplaceRecording(rec);
            }
            trees.Add(tree);
            return tree;
        }

        private static void Branch(RecordingTree tree, BranchPointType type, double ut, Recording parent, params Recording[] children)
        {
            var point = new BranchPoint
            {
                Id = "bp" + tree.BranchPoints.Count, UT = ut, Type = type,
                ParentRecordingIds = new List<string> { parent.RecordingId },
                ChildRecordingIds = children.Select(c => c.RecordingId).ToList(),
            };
            parent.ChildBranchPointId = point.Id;
            foreach (Recording child in children)
                child.ParentBranchPointId = point.Id;
            tree.BranchPoints.Add(point);
        }

        private void Row(GameActionType type, string flight, double ut)
        {
            els.Add(new GameAction { ActionId = type + flight + ut, Type = type, RecordingId = flight, UT = ut });
        }

        private string Stands()
        {
            return string.Join(", ", StandWindowQuery.Compute(ers, trees, els).Select(w => w.Flight.RecordingId + " "
                + w.FromUT.ToString(CultureInfo.InvariantCulture)
                + (double.IsNaN(w.UntilUT) ? "-" : "-" + w.UntilUT.ToString(CultureInfo.InvariantCulture))));
        }

        // ------------------------------------------------------------------ what is left

        [Theory]
        [InlineData(TerminalState.Landed, "a 100-")]
        [InlineData(TerminalState.Splashed, "a 100-")]
        [InlineData(TerminalState.Orbiting, "a 100-")]
        [InlineData(TerminalState.SubOrbital, "")]
        [InlineData(TerminalState.Destroyed, "")]
        [InlineData(TerminalState.Recovered, "")]
        [InlineData(TerminalState.Docked, "")]
        [InlineData(TerminalState.Boarded, "")]
        [InlineData(TerminalState.Disassembled, "")]
        public void AVesselStays_WhenItsFlightEndedOnTheGroundOrInOrbit(TerminalState ending, string stands)
        {
            Flight("a", 10, 100, ending);
            Assert.Equal(stands, Stands());
        }

        [Theory]
        [InlineData("Station", "a 100-")]
        [InlineData("Rover", "a 100-")]
        [InlineData("Unknown", "a 100-")]
        [InlineData(null, "a 100-")]
        [InlineData("Debris", "")]
        [InlineData("Flag", "")]
        [InlineData("EVA", "")]
        [InlineData("SpaceObject", "")]
        [InlineData("DeployedGroundPart", "")]
        [InlineData("DeployedScienceController", "")]
        public void OnlyWhatAPlayerFlies(string type, string stands)
        {
            Flight("a", 10, 100, type: type);
            Assert.Equal(stands, Stands());
        }

        [Fact]
        public void NoDebris_NoKerbal_NoSideBranch()
        {
            Flight("debris", 10, 100).IsDebris = true;
            Flight("kerbal", 10, 100, pid: 8, guid: Other).EvaCrewName = "Jeb Kerman";
            Flight("outside", 10, 100, pid: 9, guid: PutBack, type: null).StartSituation = "EVA";
            Flight("branch", 10, 100, pid: 10, guid: null).ChainBranch = 1;
            Assert.Equal("", Stands());
        }

        /// <summary>A flight committed without its ending is read from its last snapshot, as its spawn is.</summary>
        [Theory]
        [InlineData("ORBITING", "a 100-")]
        [InlineData("PRELAUNCH", "a 100-")]
        [InlineData("FLYING", "")]
        [InlineData(null, "")]
        public void WithoutAnEnding_TheSnapshotSays(string situation, string stands)
        {
            Flight("a", 10, 100, null).VesselSnapshot = Snapshot("Ship", situation);
            Assert.Equal(stands, Stands());
        }

        // ------------------------------------------------------------------ until when

        [Theory]
        [InlineData(GameActionType.VesselRecovered)]
        [InlineData(GameActionType.VesselTerminated)]
        [InlineData(GameActionType.VesselEnded)]
        public void UntilItWasRecoveredDeletedOrLost(GameActionType type)
        {
            Flight("a", 10, 100);
            Row(type, "a", 700);
            Row(type, "a", 500);
            // Of a stage the flight dropped on its way.
            Row(GameActionType.VesselRecovered, "a", 50);
            Row(type, "b", 200);
            Assert.Equal("a 100-500", Stands());
        }

        /// <summary>A stage under parachutes ends at a touchdown Parsek predicted. It can go before that.</summary>
        [Theory]
        [InlineData(GameActionType.VesselTerminated, 300, "")]
        [InlineData(GameActionType.VesselRecovered, 300, "")]
        [InlineData(GameActionType.VesselEnded, 300, "")]
        [InlineData(GameActionType.VesselTerminated, 700, "a 500-700")]
        [InlineData(GameActionType.VesselRecovered, 50, "a 500-")]
        public void AStageThatWentOnItsWayDown_NeverStood(GameActionType type, double ut, string stands)
        {
            Recording stage = Flight("a", 10, 500);
            stage.TerminalPredicted = true;
            stage.TrackSections.Add(new TrackSection { source = TrackSectionSource.Predicted, startUT = 100, endUT = 500 });
            Row(type, "a", ut);
            Assert.Equal(stands, Stands());
        }

        /// <summary>The same, when it was flown on before it was down.</summary>
        [Fact]
        public void AStageFlownOnOnItsWayDown_StandsWhereThatFlightEnds()
        {
            Recording stage = Flight("a", 10, 500);
            stage.TerminalPredicted = true;
            stage.TrackSections.Add(new TrackSection { source = TrackSectionSource.Predicted, startUT = 100, endUT = 500 });
            Tree(stage);
            Tree(Flight("b", 300, 600));
            Assert.Equal("b 600-", Stands());
        }

        /// <summary>The row names the flight that hit it; what was lost stands beside it.</summary>
        [Fact]
        public void UntilAnotherFlightDestroyedIt()
        {
            Flight("a", 10, 100);
            Flight("rammer", 200, 300, TerminalState.Destroyed, 8, Other);
            els.Add(new GameAction { ActionId = "x", Type = GameActionType.VesselDestroyed, RecordingId = "rammer", LostRecordingId = "a", UT = 290 });
            Assert.Equal("a 100-290", Stands());
            ers.RemoveAt(1);
            Assert.Equal("a 100-", Stands());
        }

        [Fact]
        public void UntilItIsFlownAgain_AndFromThatFlightsEnd()
        {
            Flight("a", 10, 100);
            Flight("b", 400, 450);
            Assert.Equal("a 100-400, b 450-", Stands());
        }

        /// <summary>A craft file's vessels share one number on every launch; only the launch tells them apart.</summary>
        [Fact]
        public void AnotherLaunchOfTheSameCraft_EndsNothing()
        {
            Flight("a", 10, 100);
            Flight("b", 400, 450, guid: Other);
            Assert.Equal("a 100-, b 450-", Stands());
        }

        [Fact]
        public void AShipParsekPutBack_IsTheSameShip()
        {
            Flight("a", 10, 100);
            Flight("b", 400, 450, pid: 99, guid: PutBack);
            Assert.True(VesselNameStore.AddLink(PutBack, Ship, VesselIdentityLinkKind.Spawn, "test"));
            Assert.Equal("a 100-400, b 450-", Stands());
        }

        /// <summary>The same in one mission, where the first flight has the second as its child.</summary>
        [Fact]
        public void FlownOnInItsOwnMission_ItStoodInBetween()
        {
            Recording a = Flight("a", 10, 100), b = Flight("b", 400, 450);
            Branch(Tree(a, b), BranchPointType.VesselSwitchContinuation, 400, a, b);
            Assert.Equal("a 100-400, b 450-", Stands());
        }

        /// <summary>
        /// A drive that the mod BonVoyage made is stored between two visits without an ending. Only a vessel snapshot
        /// says that the rover stood at its end until the next visit.
        /// </summary>
        [Theory]
        [InlineData(true, "drive 100-400, visit 450-")]
        [InlineData(false, "visit 450-")]
        public void APieceWithoutAnEnding_FlownOnMuchLater_StandsByItsSnapshotOnly(bool hasSnapshot, string stands)
        {
            Recording drive = Flight("drive", 10, 100, null), visit = Flight("visit", 400, 450);
            if (!hasSnapshot)
                drive.VesselSnapshot = null;
            Branch(Tree(drive, visit), BranchPointType.VesselSwitchContinuation, 400, drive, visit);
            Assert.Equal(stands, Stands());
        }

        /// <summary>
        /// A recorded flight whose link names the first piece as the parent of the flight 3,349,028 s later. The last
        /// piece ended in orbit of Duna, and the ship is there in between.
        /// </summary>
        [Fact]
        public void ARecordedShipFlownOnMuchLater_IsThereInBetween()
        {
            string save = System.IO.Path.Combine(FixtureCorpus.HarnessSavesRoot(), "interbody-route-recorded");
            foreach (ConfigNode node in FixtureCorpus.ScenarioNode(save).GetNodes("RECORDING_TREE"))
                trees.Add(RecordingTree.Load(node));
            ers.AddRange(trees.SelectMany(t => t.Recordings.Values));
            List<StandWindow> windows = StandWindowQuery.Compute(ers, trees, els);
            Assert.DoesNotContain(windows, w => w.Flight.RecordingId == "ffffab0a00b743a89ae829aa3c83cc92");
            StandWindow window = Assert.Single(windows, w => w.Flight.RecordingId == "cc8ec5e4c95a42c697120751599de426");
            Assert.Equal(49217513.67, window.FromUT, 1);
            Assert.Equal(52566541.37, window.UntilUT, 1);
        }

        /// <summary>The pieces of one flight follow each other at once; a flight added later does not.</summary>
        [Fact]
        public void PiecesOfAFlight_LeaveNothing_ButTheLastPieceOfAnEarlierFlightDoes()
        {
            Recording[] pieces = { Flight("a", 10, 60, null), Flight("b", 60, 100), Flight("c", 400, 450) };
            for (int i = 0; i < pieces.Length; i++)
            {
                pieces[i].ChainId = "chain";
                pieces[i].ChainIndex = i;
            }
            // The later flight's ship has a new launch and no link row.
            pieces[2].VesselPersistentId = 99;
            pieces[2].RecordedVesselGuid = PutBack;
            Tree(pieces);
            Assert.Equal("b 100-400, c 450-", Stands());
        }

        /// <summary>
        /// A merged Re-Fly keeps the flight up to the rewind, without an ending of its own, and replaces the rest. After
        /// a load that first piece has a snapshot again.
        /// </summary>
        // catches: a share after a load that shows rivals a ship left standing until the Re-Fly's first sample.
        [Fact]
        public void AFlightCutByAReFly_LeavesNothingAtTheRewind()
        {
            Recording head = Flight("head", 10, 60, null), rest = Flight("rest", 60, 100);
            head.ChainId = rest.ChainId = "chain";
            head.ChainIndex = 0;
            rest.ChainIndex = 1;
            Tree(head, rest, Flight("again", 61.4, 120));
            ers.Remove(rest);
            Assert.Equal("again 120-", Stands());
            head.VesselSnapshot = null;
            Assert.Equal("again 120-", Stands());
        }

        [Fact]
        public void AFlightThatSplits_GoesOnInItsPieces()
        {
            Recording whole = Flight("whole", 10, 100, TerminalState.Orbiting), station = Flight("station", 100, 150),
                lander = Flight("lander", 100, 300, pid: 8, guid: Other);
            Branch(Tree(whole, station, lander), BranchPointType.Undock, 100, whole, station, lander);
            Assert.Equal("station 150-, lander 300-", Stands());
        }

        /// <summary>The flight that docked records the two as one from there on, by its own number.</summary>
        [Theory]
        [InlineData(Ship, "station 100-500")]
        [InlineData(null, "station 100-500")]
        [InlineData(PutBack, "station 100-")]
        public void UntilAnotherFlightDocksWithIt(string claimed, string stands)
        {
            Flight("station", 10, 100, TerminalState.Orbiting, type: "Station");
            Recording visitor = Flight("visitor", 300, 500, TerminalState.Docked, 8, Other), both = Flight("both", 500, 600, TerminalState.Destroyed, 8, Other);
            RecordingTree tree = Tree(visitor, both);
            Branch(tree, BranchPointType.Dock, 500, visitor, both);
            tree.BranchPoints[0].TargetVesselPersistentId = 7;
            tree.BranchPoints[0].TargetVesselGuid = claimed;
            Assert.Equal(stands, Stands());
            // Replaced by a Re-Fly: that dock is no longer on the timeline.
            ers.Remove(visitor);
            ers.Remove(both);
            Assert.Equal("station 100-", Stands());
        }

        /// <summary>A recovery filed in the frame before the last sample, or a flight on at once, leaves nothing to see.</summary>
        [Theory]
        [InlineData(99.98)]
        [InlineData(100)]
        [InlineData(100.5)]
        public void GoneAtOnce_IsNotLeftBehind(double ut)
        {
            Flight("a", 10, 100);
            Row(GameActionType.VesselRecovered, "a", ut);
            Assert.Equal("", Stands());
        }

        [Fact]
        public void TheOwnModel_IsAskedAnewOnlyWhenItChanged()
        {
            Recording a = Flight("a", 10, 100);
            a.MergeState = MergeState.Immutable;
            RecordingStore.AddCommittedInternal(a);
            RecordingStore.AddCommittedTreeInternal(Tree(a));
            IReadOnlyList<StandWindow> first = StandWindowQuery.Live();
            Assert.Equal("a", Assert.Single(first).Flight.RecordingId);
            Assert.Same(first, StandWindowQuery.Live());
            Ledger.AddAction(new GameAction { ActionId = "r", Type = GameActionType.VesselTerminated, RecordingId = "a", UT = 300 });
            Assert.Equal(300, Assert.Single(StandWindowQuery.Live()).UntilUT);
        }
    }
}
