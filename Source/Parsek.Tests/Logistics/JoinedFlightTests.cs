using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// <see cref="JoinedFlight"/>: when two saved missions are one flight, and what the player is offered
    /// then (todo MINER-ROUTE-NOT-OFFERED). The flight: a miner launches and lands on the Mun (mission A,
    /// 0 to 900), is looked away from, and docks with a depot in the next mission (B, 1000 to 1160).
    /// How such a route flies is in <see cref="LoopRules.JoinedFlightReplayTests"/>.
    /// </summary>
    [Collection("Sequential")]
    public class JoinedFlightTests : IDisposable
    {
        private const uint MinerPid = 700, DepotPid = 9001;
        private const string Launch = "630a0309b6ae43f39f05d4485eaad4da", OtherLaunch = "11112222333344445555666677778888";
        private static readonly List<RecordingSupersedeRelation> None = new List<RecordingSupersedeRelation>();

        private readonly List<string> logLines = new List<string>();

        public JoinedFlightTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RouteStore.ResetForTesting();
            RecordingStore.ResetForTesting();
        }

        public void Dispose()
        {
            RouteStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ----------------------------------------------------------------- the flight

        private static Dictionary<string, ResourceAmount> Fuel(double amount) => new Dictionary<string, ResourceAmount>
        {
            ["LiquidFuel"] = new ResourceAmount { amount = amount, maxAmount = 100.0 },
        };

        private static Recording Row(string id, double start, double end) => new Recording
        {
            RecordingId = id, VesselName = "Miner", VesselPersistentId = MinerPid, RecordedVesselGuid = Launch,
            ExplicitStartUT = start, ExplicitEndUT = end, MergeState = MergeState.Immutable,
        };

        private static RecordingTree MissionA()
        {
            var tree = new RecordingTree { Id = "A", TreeName = "Miner", RootRecordingId = "a-launch", ActiveRecordingId = "a-mine" };
            Recording launch = Row("a-launch", 0.0, 400.0);
            launch.StartBodyName = "Kerbin";
            launch.LaunchSiteName = "Launch Pad";
            launch.StartSituation = "Prelaunch";
            launch.ChainId = "chain";
            launch.ChainIndex = 0;
            Recording mine = Row("a-mine", 400.0, 900.0);
            mine.ChainId = "chain";
            mine.ChainIndex = 1;
            mine.TerminalStateValue = TerminalState.Landed;
            mine.EndResources = Fuel(80.0);
            tree.AddOrReplaceRecording(launch);
            tree.AddOrReplaceRecording(mine);
            foreach (Recording rec in tree.Recordings.Values)
                rec.TreeId = "A";
            return tree;
        }

        private static RecordingTree MissionB(string id = "B")
        {
            var tree = new RecordingTree { Id = id, TreeName = "Miner #2", RootRecordingId = id + "-root" };
            tree.BranchPoints = new List<BranchPoint>
            {
                new BranchPoint
                {
                    Id = id + "-dock", UT = 1100.0, Type = BranchPointType.Dock, ParentRecordingIds = new List<string> { id + "-root" },
                    ChildRecordingIds = new List<string> { id + "-docked" },
                },
                new BranchPoint
                {
                    Id = id + "-undock", UT = 1160.0, Type = BranchPointType.Undock, ParentRecordingIds = new List<string> { id + "-docked" },
                    ChildRecordingIds = new List<string> { id + "-post" },
                },
            };
            Recording root = Row(id + "-root", 1000.0, 1100.0);
            root.StartBodyName = "Mun";
            root.StartSituation = "Landed";
            root.StartResources = Fuel(80.0);
            root.ChildBranchPointId = id + "-dock";
            Recording docked = Row(id + "-docked", 1100.0, 1160.0);
            docked.ParentBranchPointId = id + "-dock";
            docked.ChildBranchPointId = id + "-undock";
            docked.RouteConnectionWindows = new List<RouteConnectionWindow>
            {
                new RouteConnectionWindow
                {
                    WindowId = "w", DockUT = 1100.0, UndockUT = 1160.0, TransferTargetVesselPid = DepotPid,
                    TransferKind = RouteConnectionKind.DockingPort,
                    DockTransportResources = Fuel(80.0), UndockTransportResources = Fuel(30.0),
                    DockEndpointResources = Fuel(0.0), UndockEndpointResources = Fuel(50.0),
                    EndpointAtDock = new RouteEndpoint { VesselPersistentId = DepotPid, BodyName = "Mun", Latitude = 1.0, Longitude = 2.0, Altitude = 3.0, IsSurface = true },
                    TransferEndpointSituation = 1,
                },
            };
            Recording post = Row(id + "-post", 1160.0, 1200.0);
            post.ParentBranchPointId = id + "-undock";
            post.TerminalStateValue = TerminalState.Landed;
            tree.AddOrReplaceRecording(root);
            tree.AddOrReplaceRecording(docked);
            tree.AddOrReplaceRecording(post);
            foreach (Recording rec in tree.Recordings.Values)
                rec.TreeId = id;
            return tree;
        }

        private static string Refusal(RecordingTree a, RecordingTree b, IReadOnlyList<RecordingSupersedeRelation> supersedes = null)
        {
            Assert.Null(JoinedFlight.WholeFlightOf(b, new List<RecordingTree> { a, b }, supersedes ?? None, out string why));
            Assert.Empty(RouteCandidateFinder.DeriveCandidates(new List<RecordingTree> { a, b }, new List<Route>()));
            return why;
        }

        /// <summary>A plain mission between the two: the ship on the ground, looked at again.</summary>
        private static RecordingTree MissionBetween()
        {
            var tree = new RecordingTree { Id = "M", TreeName = "Miner #2", RootRecordingId = "m-root" };
            Recording root = Row("m-root", 920.0, 980.0);
            root.TreeId = "M";
            root.StartSituation = "Landed";
            root.StartResources = Fuel(80.0);
            root.EndResources = Fuel(80.0);
            root.TerminalStateValue = TerminalState.Landed;
            tree.AddOrReplaceRecording(root);
            return tree;
        }

        // ----------------------------------------------------------------- the rule

        [Fact]
        public void TheLaterMissionOfALaunch_ReadsAsOneFlightWithTheEarlierOne()
        {
            RecordingTree a = MissionA(), b = MissionB();
            RecordingTree whole = JoinedFlight.WholeFlightOf(b, new List<RecordingTree> { b, a }, None, out string why);

            Assert.Null(why);
            Assert.Equal("A+B", whole.Id);
            Assert.Equal("Miner", whole.TreeName);
            Assert.Equal("a-launch", whole.RootRecordingId);
            Assert.Equal(5, whole.Recordings.Count);
            BranchPoint seam = whole.BranchPoints.Single(p => p.Type == BranchPointType.VesselSwitchContinuation);
            Assert.Equal(1000.0, seam.UT);
            Assert.Equal(seam.Id, whole.Recordings["a-mine"].ChildBranchPointId);
            Assert.Equal(seam.Id, whole.Recordings["B-root"].ParentBranchPointId);
            Assert.Equal("B-dock", whole.Recordings["B-root"].ChildBranchPointId);
            Assert.Same(b.Recordings["B-docked"], whole.Recordings["B-docked"]);
            Assert.Contains(logLines, l => l.Contains("[JoinedFlight]") && l.Contains("joined=A+B recordings=5"));
        }

        [Fact]
        public void TheCommittedMissionsStayAsTheyAre()
        {
            RecordingTree a = MissionA(), b = MissionB();
            ConfigNode Saved(RecordingTree t)
            {
                var node = new ConfigNode("RECORDING_TREE");
                t.Save(node);
                return node;
            }
            string before = Saved(a).ToString() + Saved(b);
            Assert.NotNull(JoinedFlight.WholeFlightOf(b, new List<RecordingTree> { a, b }, None, out string _));
            Assert.Null(a.Recordings["a-mine"].ChildBranchPointId);
            Assert.Null(b.Recordings["B-root"].ParentBranchPointId);
            Assert.Equal(before, Saved(a).ToString() + Saved(b));
        }

        [Fact]
        public void ThreeMissionsOfOneFlight_AreJoinedInOrder()
        {
            RecordingTree a = MissionA(), c = MissionB("C");
            var b = new RecordingTree { Id = "B", RootRecordingId = "b" };
            Recording middle = Row("b", 920.0, 980.0);
            middle.StartSituation = "Landed";
            middle.StartResources = Fuel(80.0);
            middle.EndResources = Fuel(80.0);
            middle.TerminalStateValue = TerminalState.Landed;
            b.AddOrReplaceRecording(middle);

            RecordingTree whole = JoinedFlight.WholeFlightOf(c, new List<RecordingTree> { c, b, a }, None, out string _);
            Assert.Equal("A+B+C", whole.Id);
            Assert.Equal(2, whole.BranchPoints.Count(p => p.Type == BranchPointType.VesselSwitchContinuation));
            // The middle one has a seam at each end.
            Assert.Equal("joined-b", whole.Recordings["b"].ParentBranchPointId);
            Assert.Equal("joined-C-root", whole.Recordings["b"].ChildBranchPointId);
        }

        [Fact]
        public void AShipThatGainedCargoBetweenTheMissions_IsNotJoined()
        {
            RecordingTree a = MissionA();
            a.Recordings["a-mine"].EndResources = Fuel(79.0);
            Assert.Equal(JoinedFlight.CargoGained, Refusal(a, MissionB()));

            a = MissionA();
            a.Recordings["a-mine"].EndResources = Fuel(81.0); // burned a little in between
            Assert.NotNull(JoinedFlight.WholeFlightOf(MissionB(), new List<RecordingTree> { a }, None, out string _));
        }

        [Fact]
        public void AShipThatGainedAStoredPart_IsNotJoined()
        {
            RecordingTree a = MissionA(), b = MissionB();
            b.Recordings["B-root"].StartInventory = new Dictionary<string, InventoryItem> { ["evaRepairKit"] = new InventoryItem { count = 2 } };
            a.Recordings["a-mine"].EndInventory = new Dictionary<string, InventoryItem> { ["evaRepairKit"] = new InventoryItem { count = 1 } };
            Assert.Equal(JoinedFlight.CargoGained, Refusal(a, b));

            a.Recordings["a-mine"].EndInventory["evaRepairKit"] = new InventoryItem { count = 2 };
            RecordingStore.BumpStateVersion();
            Assert.NotNull(JoinedFlight.WholeFlightOf(b, new List<RecordingTree> { a, b }, None, out string _));
        }

        [Fact]
        public void WithoutAManifest_TheShipAsItEndedSaysWhatWasAboard()
        {
            RecordingTree a = MissionA(), b = MissionB();
            Recording mine = a.Recordings["a-mine"];
            mine.EndResources = null;
            Assert.Equal(JoinedFlight.CargoUnknown, Refusal(a, b));

            mine.VesselSnapshot = ShipWithFuel("80"); // an unknown is asked again, never remembered
            Assert.NotNull(JoinedFlight.WholeFlightOf(b, new List<RecordingTree> { a, b }, None, out string _));
        }

        // A ship with no tank and no battery: both recordings store no manifest (lane MRW-35's tug).
        [Fact]
        public void AShipThatCarriesNothing_IsJoined_AndOneThatCarriedNothingBeforeIsNot()
        {
            RecordingTree a = MissionA(), b = MissionB();
            Recording mine = a.Recordings["a-mine"], root = b.Recordings["B-root"];
            var empty = new ConfigNode("VESSEL");
            empty.AddNode("PART");
            mine.EndResources = null;
            root.StartResources = null;
            root.GhostVisualSnapshot = empty;
            Assert.NotNull(JoinedFlight.WholeFlightOf(b, new List<RecordingTree> { a, b }, None, out string _));

            // Nobody can read the later ship: not taken for an empty one.
            root.GhostVisualSnapshot = null;
            RecordingStore.BumpStateVersion();
            Assert.Equal(JoinedFlight.CargoUnknown, Refusal(a, b));

            // It had nothing and starts with fuel.
            mine.VesselSnapshot = empty;
            root.StartResources = Fuel(80.0);
            Assert.Equal(JoinedFlight.CargoGained, Refusal(a, b));
        }

        private static ConfigNode ShipWithFuel(string amount)
        {
            var ship = new ConfigNode("VESSEL");
            ConfigNode tank = ship.AddNode("PART").AddNode("RESOURCE");
            tank.AddValue("name", "LiquidFuel");
            tank.AddValue("amount", amount);
            tank.AddValue("maxAmount", "100");
            return ship;
        }

        // A load past the recording's end drops the ended ship from memory; the file keeps it.
        [Fact]
        public void ALoadThatDroppedTheEndedShip_ReadsItFromItsFile_AndDoesNotKeepIt()
        {
            string root = Path.Combine(Path.GetTempPath(), "parsek-joined-" + Guid.NewGuid().ToString("N"));
            RecordingPaths.SaveRootOverrideForTesting = root;
            try
            {
                RecordingTree a = MissionA(), b = MissionB();
                Recording mine = a.Recordings["a-mine"];
                mine.EndResources = null;
                string file = RecordingPaths.ResolveSaveScopedPath(RecordingPaths.BuildVesselSnapshotRelativePath("a-mine"));
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                SnapshotSidecarCodec.Write(file, ShipWithFuel("80"));
                Assert.NotNull(JoinedFlight.WholeFlightOf(b, new List<RecordingTree> { a, b }, None, out string _));
                Assert.Null(mine.VesselSnapshot);
            }
            finally
            {
                RecordingPaths.SaveRootOverrideForTesting = null;
                if (Directory.Exists(root))
                    Directory.Delete(root, true);
            }
        }

        [Fact]
        public void AnotherLaunchOfTheSameCraft_IsNotJoined()
        {
            RecordingTree a = MissionA();
            foreach (Recording rec in a.Recordings.Values)
                rec.RecordedVesselGuid = OtherLaunch;
            Assert.Equal(JoinedFlight.NoEarlierMission, Refusal(a, MissionB()));
            foreach (Recording rec in a.Recordings.Values)
                rec.RecordedVesselGuid = null;
            Assert.Equal(JoinedFlight.NoEarlierMission, Refusal(a, MissionB()));
        }

        [Theory]
        [InlineData(TerminalState.Docked)]
        [InlineData(TerminalState.Destroyed)]
        [InlineData(TerminalState.Recovered)]
        [InlineData(null)]
        public void AShipThatDidNotEndFlying_IsNotJoined(TerminalState? end)
        {
            RecordingTree a = MissionA();
            a.Recordings["a-mine"].TerminalStateValue = end;
            Assert.Equal(JoinedFlight.EarlierMissionEnded, Refusal(a, MissionB()));
        }

        [Fact]
        public void AShipThatFliesOnInTheEarlierMission_IsNotJoined()
        {
            RecordingTree a = MissionA();
            a.Recordings["a-mine"].ExplicitEndUT = 1050.0;
            Assert.Equal(JoinedFlight.EarlierMissionEnded, Refusal(a, MissionB()));
            a = MissionA();
            a.Recordings["a-mine"].ChildBranchPointId = "undock";
            Assert.Equal(JoinedFlight.EarlierMissionEnded, Refusal(a, MissionB()));
        }

        [Fact]
        public void AReplacedEnd_IsNotJoined()
        {
            var replaced = new List<RecordingSupersedeRelation>
            {
                new RecordingSupersedeRelation { OldRecordingId = "a-mine", NewRecordingId = "a-again" },
            };
            RecordingTree a = MissionA(), b = MissionB();
            Assert.Null(JoinedFlight.WholeFlightOf(b, new List<RecordingTree> { a, b }, replaced, out string why));
            Assert.Equal(JoinedFlight.EarlierMissionReplaced, why);
        }

        [Fact]
        public void AMissionThatStartsWithALaunch_ContinuesNothing()
        {
            RecordingTree b = MissionB();
            b.Recordings["B-root"].StartSituation = "Prelaunch";
            Assert.Null(JoinedFlight.WholeFlightOf(b, new List<RecordingTree> { MissionA(), b }, None, out string why));
            Assert.Equal(JoinedFlight.NotAContinuation, why);
        }

        // ----------------------------------------------------------------- what is offered

        [Fact]
        public void TheWholeFlightIsOffered_UnderTheLaunchMissionsName()
        {
            var trees = new List<RecordingTree> { MissionA(), MissionB() };
            Assert.Equal(RouteAnalysisStatus.UndockedStartOrigin, RouteAnalysisEngine.AnalyzeTree(trees[1]).Status);

            List<RouteCandidate> offered = RouteCandidateFinder.DeriveCandidates(trees, new List<Route>());
            RouteCandidate one = Assert.Single(offered);
            Assert.Equal("A+B", one.Tree.Id);
            Assert.Equal("B-docked", one.Analysis.SourceRecording.RecordingId);
            Assert.Contains(logLines, l => l.Contains("[Route]") && l.Contains("DeriveCandidates:") && l.Contains("joined=1"));

            // The mission that ends before the dock is a part of it, not a flight that fell short.
            RouteCandidateFinder.DeriveCandidatesAndNearMisses(trees, new List<Route>(), null, out _, out List<RouteNearMiss> misses);
            Assert.Empty(misses);
        }

        [Fact]
        public void WithoutTheEarlierMission_TheRefusalStands()
        {
            RouteCandidateFinder.DeriveCandidatesAndNearMisses(new List<RecordingTree> { MissionB() }, new List<Route>(), null,
                out List<RouteCandidate> offered, out List<RouteNearMiss> misses);
            Assert.Empty(offered);
            Assert.Equal(RouteAnalysisStatus.UndockedStartOrigin, Assert.Single(misses).Status);
        }

        private static Route Create(RecordingTree tree)
        {
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(tree);
            return RouteBuilder.BuildRoute(analysis, tree,
                new RouteBuilder.RouteCreationInputs { Name = "r", DispatchIntervalSeconds = 1.0 },
                Game.Modes.SANDBOX, () => "route", RouteStatus.Paused, allowIntervalBelowTransit: true).Route;
        }

        [Fact]
        public void TheRouteStartsAtTheLaunch_AndHoldsBothMissions()
        {
            RecordingTree a = MissionA(), b = MissionB();
            RecordingTree whole = JoinedFlight.WholeFlightOf(b, new List<RecordingTree> { a, b }, None, out string _);
            Route route = Create(whole);

            Assert.True(route.IsKscOrigin);
            Assert.Equal(1100.0, route.TransitDuration);
            Assert.Equal(50.0, route.Stops[0].DeliveryManifest["LiquidFuel"], 6);
            Assert.Equal("A+B", route.BackingMissionTreeId);
            Assert.Equal(new[] { "A", "B" }, route.SourceRefs.Select(r => r.TreeId).Distinct());

            // One flight backs one route, also when that route repeats one of its missions alone.
            var trees = new List<RecordingTree> { a, b };
            Assert.Empty(RouteCandidateFinder.DeriveCandidates(trees, new List<Route> { route }));
            route.BackingMissionTreeId = "B";
            route.SourceRefs.RemoveAll(r => r.TreeId == "A");
            Assert.Empty(RouteCandidateFinder.DeriveCandidates(trees, new List<Route> { route }));
        }

        [Fact]
        public void ADismissedFlight_StaysDismissed()
        {
            RecordingTree a = MissionA(), b = MissionB();
            RouteStore.DismissCandidateTree("A+B", "Miner");
            Assert.True(RouteStore.IsCandidateDismissed("B"));
            Assert.Empty(RouteCandidateFinder.DeriveCandidates(new List<RecordingTree> { a, b }, new List<Route>(), RouteStore.DismissedCandidateTreeIds));
        }

        [Fact]
        public void AStoredId_FindsTheSameView_AndNothingWhenAMissionIsGone()
        {
            RecordingTree a = MissionA(), b = MissionB();
            var trees = new List<RecordingTree> { a, b };
            RecordingTree view = JoinedFlight.Find(trees, "A+B");
            Assert.Equal(5, view.Recordings.Count);
            Assert.Same(view, JoinedFlight.Find(trees, "A+B"));
            Assert.Same(a, JoinedFlight.Find(trees, "A"));
            Assert.Null(JoinedFlight.Find(new List<RecordingTree> { b }, "A+B"));

            RecordingStore.BumpStateVersion();
            a.Recordings["a-mine"].ChildBranchPointId = "undock";
            Assert.Null(JoinedFlight.Find(trees, "A+B"));
            Assert.Contains(logLines, l => l.Contains("[WARN][JoinedFlight]") && l.Contains("no longer continues"));
        }

        [Fact]
        public void Ids_NameTheirMissionsInOrder()
        {
            Assert.Equal("A", JoinedTreeId.FirstTreeId("A+B+C"));
            Assert.Equal("C", JoinedTreeId.LastTreeId("A+B+C"));
            Assert.Equal(1, JoinedTreeId.PartIndex("A+B+C", "B"));
            Assert.Equal("A", JoinedTreeId.LastTreeId("A"));
            Assert.True(JoinedTreeId.HasPart("A", "A"));
            Assert.False(JoinedTreeId.HasPart("A+B", "A+B"));
            Assert.False(JoinedTreeId.HasPart("AB+C", "B"));
        }

        // catches: a middle mission with no source of its own, whose Loop button stays live beside the route.
        [Fact]
        public void ARouteOfThreeMissions_HoldsTheMiddleOneToo()
        {
            RecordingTree b = MissionB();
            Route route = Create(JoinedFlight.WholeFlightOf(
                b, new List<RecordingTree> { b, MissionBetween(), MissionA() }, None, out string _));
            Assert.Equal("A+M+B", route.BackingMissionTreeId);
            Assert.Equal(new[] { "A", "M", "B" }, route.SourceRefs.Select(r => r.TreeId).Distinct());

            route.Status = RouteStatus.Active;
            RouteStore.AddRoute(route);
            Assert.All(new[] { "A", "M", "B" }, id => Assert.True(RouteTreeGuard.IsTreeBoundToActiveRoute(id), id));
        }

        // The ship was flown somewhere else between the two missions and nobody recorded it: a route would
        // leave that flight out.
        [Theory]
        [InlineData(TerminalState.Orbiting, "Landed", null, 0.0, 0.0, true)]
        [InlineData(TerminalState.Landed, "Orbiting", null, 0.0, 0.0, true)]
        [InlineData(TerminalState.Landed, "Landed", "Mun", 0.1, 20.0, false)]
        [InlineData(TerminalState.Landed, "Sub-orbital", "Mun", 0.1, 400.0, false)]
        [InlineData(TerminalState.Landed, "Landed", "Mun", 2.0, 20.0, true)]
        [InlineData(TerminalState.Landed, "Landed", "Mun", 0.0, 5000.0, true)]
        [InlineData(TerminalState.Landed, "Landed", "Minmus", 0.0, 20.0, true)]
        public void AShipThatStartsElsewhere_IsNotJoined(
            TerminalState left, string starts, string body, double degrees, double meters, bool refused)
        {
            RecordingTree a = MissionA(), b = MissionB();
            Recording tip = a.Recordings["a-mine"], root = b.Recordings["B-root"];
            tip.TerminalStateValue = left;
            root.StartSituation = starts;
            if (body != null)
            {
                tip.TerminalPosition = new SurfacePosition { body = "Mun", latitude = 10.0, longitude = 179.95, altitude = 600.0 };
                root.Points.Add(new TrajectoryPoint
                {
                    ut = 1000.0, bodyName = body, latitude = 10.0, longitude = -180.05 + degrees, altitude = 600.0 + meters,
                });
            }
            RecordingTree whole = JoinedFlight.WholeFlightOf(b, new List<RecordingTree> { a, b }, None, out string why);
            Assert.Equal(refused ? JoinedFlight.ShipElsewhere : null, why);
            Assert.Equal(refused, whole == null);
        }

        // catches: the two recordings at a seam, which are copies, under the ship's old name until the next change.
        [Fact]
        public void ARename_ReachesTheJoinedFlight()
        {
            RecordingTree a = MissionA(), m = MissionBetween(), b = MissionB();
            var trees = new List<RecordingTree> { a, m, b };
            Assert.NotNull(JoinedFlight.Find(trees, "A+M+B"));
            foreach (Recording rec in trees.SelectMany(t => t.Recordings.Values))
                rec.VesselName = "Digger";
            a.TreeName = "Dig";

            RecordingTree view = JoinedFlight.Find(trees, "A+M+B");
            Assert.Equal("Dig", view.TreeName);
            Assert.All(view.Recordings.Values, rec => Assert.Equal("Digger", rec.VesselName));
        }
    }
}
