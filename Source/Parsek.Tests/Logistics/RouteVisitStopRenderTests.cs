using System;
using System.Collections.Generic;
using System.Linq;
using Parsek;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// The middle-stop render of a stop made of several docks at one vessel (todo
    /// ROUTES-FINISH-1-0-6 item A7, <c>docs/dev/done/plans/plan-route-repeated-docking.md</c>
    /// PR 4, defect D3). The transport docks at depot A, undocks, docks back into depot A
    /// (a two-parent Dock [transport, depot leg]) and undocks again before flying on to
    /// depot C. The depot's leg between the undock and the re-dock, and its leg after the
    /// second undock, are the station's and are not drawn over the real depot; the
    /// transport's own legs stay in the loop.
    /// </summary>
    [Collection("Sequential")]
    public class RouteVisitStopRenderTests : IDisposable
    {
        private const double RedockUT = 3100.0;
        private const double SecondUndockUT = 3200.0;
        private const uint TransportPid = 4242;
        private const uint TransportRoot = 5000;
        private const uint TransportPart = 5001;
        private const uint DepotARoot = 9002;
        private const uint DepotAPart = 9003;
        private const uint DepotBPart = 9004;

        private readonly List<string> logLines = new List<string>();

        public RouteVisitStopRenderTests()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
        }

        private static RouteConnectionWindow AtA(RouteConnectionWindow w)
        {
            w.EndpointRootPartUId = DepotARoot;
            w.TransportPartPersistentIds = new List<uint> { TransportPart };
            w.EndpointPartPersistentIds = new List<uint> { DepotAPart };
            return w;
        }

        // RouteTrimTests' KSC shuttle with a third stop, the survivor leg docking back into
        // depot A at 3100 (window w-a2, Ore 5 more) and undocking at 3200 into "back" (the
        // transport, which docks at C at 3500) and "depotA2" (the depot's own leg).
        // withPids stamps the vessel pids and the re-dock's target as CreateMergeBranch does;
        // flippedRedock: the re-dock was flown from depot A's half.
        private static RecordingTree BuildRedockAtMiddleStopTree(bool withPids, bool flippedRedock = false)
        {
            RecordingTree tree = RouteTrimTests.BuildKscShuttleTree(
                withStages: false,
                deliveryWindow: AtA(RouteTrimTests.DeliverAtA()),
                thirdStop: true);
            tree.Recordings["survivor"].ExplicitEndUT = RedockUT;
            tree.Recordings["depotA"].ExplicitEndUT = RedockUT;

            RouteConnectionWindow a2 = AtA(RouteTrimTests.DeliverAtA("w-a2", dockUT: RedockUT, undockUT: SecondUndockUT));
            a2.DockTransportResources = RouteTrimTests.R(("Ore", 10.0), ("LiquidFuel", 30.0));
            a2.UndockTransportResources = RouteTrimTests.R(("Ore", 5.0), ("LiquidFuel", 30.0));
            a2.DockEndpointResources = RouteTrimTests.R(("Ore", 30.0), ("LiquidFuel", 50.0));
            a2.UndockEndpointResources = RouteTrimTests.R(("Ore", 35.0), ("LiquidFuel", 50.0));
            if (flippedRedock)
                RouteTrimTests.FlownFromTheStation(a2, TransportPid, TransportRoot);
            Recording dockedA2 = RouteTrimTests.Leg("dockedA2", 12, "C0", 5, RedockUT, SecondUndockUT);
            dockedA2.RouteConnectionWindows = new List<RouteConnectionWindow> { a2 };
            tree.AddOrReplaceRecording(dockedA2);
            tree.AddOrReplaceRecording(RouteTrimTests.Leg("back", 13, "C0", 6, SecondUndockUT, RouteTrimTests.ThirdDockUT));
            tree.AddOrReplaceRecording(RouteTrimTests.Leg("depotA2", 14, "C6", 0, SecondUndockUT, 3400.0));
            // The transport's chain continues through the re-dock: dockedC and final follow it.
            tree.Recordings["dockedC"].ChainIndex = 7;
            tree.Recordings["final"].ChainIndex = 8;

            RouteConnectionWindow c = tree.Recordings["dockedC"].RouteConnectionWindows[0];
            c.DockTransportResources = RouteTrimTests.R(("Ore", 5.0), ("LiquidFuel", 30.0));
            c.UndockEndpointResources = RouteTrimTests.R(("Ore", 5.0), ("LiquidFuel", 30.0));

            var redock = new BranchPoint
            {
                Id = "redockA-bp",
                Type = BranchPointType.Dock,
                UT = RedockUT,
                ParentRecordingIds = new List<string> { "survivor", "depotA" },
                ChildRecordingIds = new List<string> { "dockedA2" }
            };
            tree.BranchPoints.Add(redock);
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "undockA2-bp",
                Type = BranchPointType.Undock,
                UT = SecondUndockUT,
                SplitCause = "UNDOCK",
                ParentRecordingIds = new List<string> { "dockedA2" },
                ChildRecordingIds = new List<string> { "back", "depotA2" }
            });
            tree.BranchPoints.First(bp => bp.Id == "dockC-bp").ParentRecordingIds = new List<string> { "back" };

            if (withPids)
            {
                foreach (string id in new[] { "root", "dockedB", "transit", "dockedA", "survivor", "dockedA2", "back", "dockedC", "final" })
                    tree.Recordings[id].VesselPersistentId = TransportPid;
                tree.Recordings["depotA"].VesselPersistentId = RouteTrimTests.DepotAPid;
                tree.Recordings["depotA2"].VesselPersistentId = RouteTrimTests.DepotAPid;
                redock.TargetVesselPersistentId = flippedRedock ? TransportPid : RouteTrimTests.DepotAPid;
            }
            return tree;
        }

        private static List<RouteStop> StopsAtAAndC()
        {
            return new List<RouteStop>
            {
                new RouteStop { RecordedDockUT = RouteTrimTests.DeliveryDockUT },
                new RouteStop { RecordedDockUT = RouteTrimTests.ThirdDockUT }
            };
        }

        private static readonly string[] TransportLegs =
            { "root", "dockedB", "transit", "dockedA", "survivor", "dockedA2", "back", "dockedC", "final" };

        // The analysis reads the two docks at depot A as one stop, so the built route has
        // two stops (A at its first dock, C) and the re-dock is a non-stop dock between them.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Build_TwoDocksAtTheMiddleDepot_TwoStopsAndOneRedockBetween(bool flippedRedock)
        {
            RecordingTree tree = BuildRedockAtMiddleStopTree(withPids: true, flippedRedock);
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet);
            Assert.True(analysis.IsEligible, analysis.Status.ToString());
            Assert.Equal(3, analysis.Stops.Count);
            Assert.Equal("w-a", analysis.Stops[1].ConnectionWindow.WindowId);
            Assert.Equal(2, analysis.Stops[1].MemberWindows.Count);
            Assert.Equal(35.0, analysis.Stops[1].ResourceDeliveryManifest["Ore"], 6);

            RouteBuilder.RouteBuildOutcome outcome = RouteBuilder.BuildRoute(
                analysis, tree, RouteTrimTests.Inputs(100000.0), Game.Modes.SANDBOX);
            Assert.True(outcome.Route != null, "reject " + outcome.RejectReason);
            List<double> stopDocks = outcome.Route.Stops.Select(s => s.RecordedDockUT).ToList();
            Assert.DoesNotContain(RedockUT, stopDocks);

            List<double> redocks = RouteBackingMission.CollectVisitRedockUTs(tree, outcome.Route.Stops, 0.0);
            Assert.Equal(new List<double> { RedockUT }, redocks);
        }

        // catches: the transporter's line following both parents of the re-dock (D3), so
        // depot A's leg between the undock and the re-dock reads as the transport's and is
        // drawn on top of the real depot; and the re-dock's own docked stretch and the
        // depot's second leg not rendered as a middle stop. The same for a re-dock flown from
        // the depot's half, whose dock and window name the transport as their target: read as
        // recorded, the transport's parts would be hidden and its legs cut.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Render_RedockAtAMiddleStop_DepotLegsAreTheStations(bool flippedRedock)
        {
            RecordingTree tree = BuildRedockAtMiddleStopTree(withPids: true, flippedRedock);
            List<RouteStop> stops = StopsAtAAndC();

            List<double> redocks = RouteBackingMission.CollectVisitRedockUTs(tree, stops, RouteTrimTests.StartUndockUT);
            Assert.Equal(new List<double> { RedockUT }, redocks);
            RouteIntermediateStopRender render =
                RouteBackingMission.ComputeIntermediateStopRender(tree, stops, "r-visit", redocks);

            Assert.Contains("depotA", render.StationLegRecordingIds);
            Assert.Contains("depotA2", render.StationLegRecordingIds);
            foreach (string id in TransportLegs)
                Assert.DoesNotContain(id, render.StationLegRecordingIds);
            Assert.True(render.HiddenPartPidsByRecordingId.ContainsKey("dockedA"));
            Assert.True(render.HiddenPartPidsByRecordingId.ContainsKey("dockedA2"));
            Assert.Contains(DepotAPart, render.HiddenPartPidsByRecordingId["dockedA2"]);
            Assert.DoesNotContain(TransportPart, render.HiddenPartPidsByRecordingId["dockedA2"]);

            Assert.Contains(logLines, l => l.Contains("[Route]")
                && l.Contains("non-stop docks in the loop count=1 dockUTs=[3100]"));
            Assert.Contains(logLines, l => l.Contains("IntermediateStopRender: route=r-visit")
                && l.Contains("unresolvedMerges=0"));
        }

        // Mining between the two docks makes two visits only when it is the ship's (owner decision
        // 2). catches: the carrier read off a last dock flown from the depot's half as recorded,
        // which walks the depot's line, so the depot's drill split the stop and the ship's did not.
        [Theory]
        [InlineData("depotA", false, 1)]
        [InlineData("survivor", false, 2)]
        [InlineData("depotA", true, 1)]
        [InlineData("survivor", true, 2)]
        public void Visits_LastDockFlownFromTheStation_ReadTheShipsMining(
            string minedBy, bool flippedRedock, int visitsAtA)
        {
            RecordingTree tree = BuildLastDockIsTheRedockTree(flippedRedock);
            tree.Recordings[minedBy].RouteHarvestWindows = new List<RouteHarvestWindow>
            {
                new RouteHarvestWindow
                {
                    WindowId = "h-between",
                    StartUT = 3020.0,
                    EndUT = 3060.0,
                    StartTransportResources = RouteTrimTests.R(("Ore", 0.0)),
                    EndTransportResources = RouteTrimTests.R(("Ore", 5.0)),
                    BodyName = "Mun"
                }
            };

            RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Diagnostic);

            Assert.Equal(visitsAtA == 1, logLines.Any(l => l.Contains("Route visits: one stop for windows=w-a,w-a2 ")));
            Assert.Equal(visitsAtA == 2, logLines.Any(l =>
                l.Contains("Route visits: not folded window=w-a2 after=w-a reason=mining")));
        }

        // catches: the same misread in the line a mining start's cut keeps.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void HarvestCarrierLine_LastDockFlownFromTheStation_IsTheShips(bool flippedRedock)
        {
            HashSet<string> line = RouteBackingMission.CollectHarvestCarrierLine(
                BuildLastDockIsTheRedockTree(flippedRedock), new List<string> { "dockedA2" }, RedockUT);
            Assert.Contains("survivor", line);
            Assert.DoesNotContain("depotA", line);
        }

        // The flight whose last cargo dock is the re-dock at depot A, each leg naming its craft.
        private static RecordingTree BuildLastDockIsTheRedockTree(bool flippedRedock)
        {
            RecordingTree tree = BuildRedockAtMiddleStopTree(withPids: true, flippedRedock);
            tree.Recordings["dockedC"].RouteConnectionWindows = null;
            // As a recorded dock: the merged recording names its dock, so the walk picks a parent.
            tree.Recordings["dockedA2"].ParentBranchPointId = "redockA-bp";
            foreach (string id in new[] { "root", "transit", "survivor", "back" })
                tree.Recordings[id].RouteRunManifest = Scope(TransportPart);
            foreach (string id in new[] { "depotA", "depotA2" })
                tree.Recordings[id].RouteRunManifest = Scope(DepotAPart);
            return tree;
        }

        private static RouteRunCargoManifest Scope(uint part) =>
            new RouteRunCargoManifest { TransportPartPersistentIds = new List<uint> { part } };

        // Without the re-dock's target pid the transport's parent cannot be told apart: both
        // parents stay on the line (counted), the depot's first leg is left as drawn before,
        // and the transport's continuation is never taken for the station's.
        [Fact]
        public void Render_RedockWithoutTargetPid_UnresolvedNeverHidesTheTransport()
        {
            RecordingTree tree = BuildRedockAtMiddleStopTree(withPids: false);
            List<RouteStop> stops = StopsAtAAndC();

            RouteIntermediateStopRender render = RouteBackingMission.ComputeIntermediateStopRender(
                tree, stops, "r-visit", RouteBackingMission.CollectVisitRedockUTs(tree, stops, RouteTrimTests.StartUndockUT));

            foreach (string id in TransportLegs)
                Assert.DoesNotContain(id, render.StationLegRecordingIds);
            Assert.DoesNotContain("depotA", render.StationLegRecordingIds);
            Assert.Contains("depotA2", render.StationLegRecordingIds);
            Assert.Contains(logLines, l => l.Contains("IntermediateStopRender: route=r-visit")
                && l.Contains("unresolvedMerges=1"));
        }

        // A route stored before A7 has every dock as a stop: no non-stop dock lies between
        // its stops, so its render is unchanged.
        [Fact]
        public void CollectVisitRedockUTs_EveryDockAStop_IsEmpty()
        {
            RecordingTree tree = BuildRedockAtMiddleStopTree(withPids: true);
            var stops = new List<RouteStop>
            {
                new RouteStop { RecordedDockUT = RouteTrimTests.DeliveryDockUT },
                new RouteStop { RecordedDockUT = RedockUT },
                new RouteStop { RecordedDockUT = RouteTrimTests.ThirdDockUT }
            };
            Assert.Empty(RouteBackingMission.CollectVisitRedockUTs(tree, stops, RouteTrimTests.StartUndockUT));
            Assert.DoesNotContain(logLines, l => l.Contains("non-stop docks in the loop"));
        }

        // The docks before a route's first stop count too, from the loop start on; a dock at or
        // before that start (a docked origin's own) never does.
        [Fact]
        public void CollectVisitRedockUTs_ReadsFromTheLoopStart()
        {
            RecordingTree tree = BuildRedockAtMiddleStopTree(withPids: true);
            var lastOnly = new List<RouteStop> { new RouteStop { RecordedDockUT = RouteTrimTests.ThirdDockUT } };
            Assert.Equal(new List<double> { 1000.0, RouteTrimTests.DeliveryDockUT, RedockUT },
                RouteBackingMission.CollectVisitRedockUTs(tree, lastOnly, 0.0));
            Assert.Equal(new List<double> { RouteTrimTests.DeliveryDockUT, RedockUT },
                RouteBackingMission.CollectVisitRedockUTs(tree, lastOnly, RouteTrimTests.StartUndockUT));
            Assert.Empty(RouteBackingMission.CollectVisitRedockUTs(tree, new List<RouteStop>
            {
                new RouteStop { RecordedDockUT = -1.0 },
                new RouteStop { RecordedDockUT = RouteTrimTests.ThirdDockUT }
            }, 0.0));
            Assert.Empty(RouteBackingMission.CollectVisitRedockUTs(tree, null, 0.0));
        }

        // ---- A skipped dock before the first stop ------------------------------------------

        private const string BFirstStack = "191b0849fc54442691d5d79e13b1d535";  // 633.95 .. 640.41, tug + Station B
        private const string BLegBetween = "1533a138346e44d7b71a15a7277efb82";  // 640.41 .. 958.55, Station B alone
        private const string TugBetween = "7377d37224ef4c5c8e2ccf53568d9649";   // 640.41 .. 958.55, the tug
        private const double SecondBDockUT = 958.55153320249622;

        // The committed flight bdock-redock-transfer-recorded (the tug loads at Station A, docks
        // at Station B at 633.95 and again at 958.55) with its cargo moved to the second B dock:
        // the first visit moves nothing, a converter on the tug runs between the two (so they are
        // two visits, and the empty one is no stop), and the second takes the 75 Ore.
        private static RecordingTree FixtureDeliveringAtTheSecondVisit()
        {
            RecordingTree tree = Assert.Single(
                StructureListBdockFixtureTests.LoadFixtureTrees("bdock-redock-transfer-recorded", -1));
            RouteConnectionWindow first = tree.Recordings[BFirstStack].RouteConnectionWindows.Single();
            first.UndockTransportResources = first.DockTransportResources;
            first.UndockEndpointResources = first.DockEndpointResources;
            RouteConnectionWindow second = tree.Recordings.Values
                .SelectMany(r => r.RouteConnectionWindows ?? new List<RouteConnectionWindow>())
                .Single(w => Math.Abs(w.DockUT - SecondBDockUT) < 1e-3);
            second.DockTransportResources = RouteTrimTests.R(("Ore", 75.0));
            second.UndockTransportResources = RouteTrimTests.R(("Ore", 0.0));
            second.DockEndpointResources = RouteTrimTests.R(("Ore", 0.0));
            second.UndockEndpointResources = RouteTrimTests.R(("Ore", 75.0));
            // The converter's leg is read as the tug's past the two-parent re-dock by its run
            // manifest, which the fixture's leg does not carry.
            tree.Recordings[TugBetween].RouteRunManifest = new RouteRunCargoManifest
            {
                TransportPartPersistentIds = new List<uint>(second.TransportPartPersistentIds)
            };
            tree.Recordings[TugBetween].RouteHarvestWindows = new List<RouteHarvestWindow>
            {
                new RouteHarvestWindow
                {
                    WindowId = "h-convert",
                    StartUT = 700.0,
                    EndUT = 750.0,
                    StartTransportResources = RouteTrimTests.R(("LiquidFuel", 0.0)),
                    EndTransportResources = RouteTrimTests.R(("LiquidFuel", 5.0)),
                    BodyName = "Kerbin"
                }
            };
            return tree;
        }

        // catches (todo ROUTE-SECOND-VISIT-DESTINATION-STATION-GHOST): a route timed to the
        // second visit at a station, whose skipped first visit was not rendered like a middle
        // stop, so the ghost of the first docked stretch drew the station's parts beside the real
        // station. The tug itself stays drawn between the visits, so hiding every member between
        // the two docks would be wrong. The station's own leg between them is cut on this
        // depot-start route by the start trim already.
        [Fact]
        public void Unit_DestinationIsTheSecondVisit_FirstVisitDrawsNoStation()
        {
            RecordingTree tree = FixtureDeliveringAtTheSecondVisit();
            Mission mission = BuildCommittedMission(tree, out Route route, out List<string> members);
            Assert.Single(route.Stops);
            RouteBackingMission.RouteDestinationStation destination =
                RouteBackingMission.ResolveDestinationStation(route);
            Assert.True(destination.Found);
            Assert.Equal(SecondBDockUT, destination.DockUT, 6);

            Assert.Contains(BFirstStack, members);
            Assert.Contains(TugBetween, members);
            Assert.DoesNotContain(BLegBetween, members);
            Assert.NotNull(mission.RouteHiddenPartPidsByRecordingId);
            HashSet<uint> hidden = mission.RouteHiddenPartPidsByRecordingId[BFirstStack];
            RouteConnectionWindow firstVisit = tree.Recordings[BFirstStack].RouteConnectionWindows.Single();
            Assert.Equal(firstVisit.EndpointPartPersistentIds.OrderBy(x => x), hidden.OrderBy(x => x));
            Assert.Empty(hidden.Intersect(firstVisit.TransportPartPersistentIds));
        }

        // catches (todo ROUTE-VISIT-EARLY-DOCK-RENDER): a launched route whose first dock moved
        // nothing at depot B before its only stop at A, with B's parts drawn in the docked
        // stretch and B's own leg after the undock drawn over the real depot.
        [Fact]
        public void Unit_EmptyDockBeforeTheOnlyStop_DrawsNoDepot()
        {
            RouteConnectionWindow empty = RouteTrimTests.LoadAtB();
            empty.UndockTransportResources = empty.DockTransportResources;
            empty.UndockEndpointResources = empty.DockEndpointResources;
            empty.TransportPartPersistentIds = new List<uint> { TransportPart };
            empty.EndpointPartPersistentIds = new List<uint> { DepotBPart };
            RouteConnectionWindow delivery = RouteTrimTests.DeliverAtA();
            delivery.DockTransportResources = RouteTrimTests.R(("LiquidFuel", 80.0));
            delivery.UndockTransportResources = RouteTrimTests.R(("LiquidFuel", 30.0));
            delivery.DockEndpointResources = RouteTrimTests.R(("LiquidFuel", 0.0));
            delivery.UndockEndpointResources = RouteTrimTests.R(("LiquidFuel", 50.0));
            RecordingTree tree = RouteTrimTests.BuildKscShuttleTree(
                withStages: false, startWindow: empty, deliveryWindow: delivery);
            Mission mission = BuildCommittedMission(tree, out Route route, out List<string> members);

            Assert.Single(route.Stops);
            Assert.Equal(RouteTrimTests.DeliveryDockUT, route.RecordedDockUT, 6);
            Assert.Contains("dockedB", members);
            Assert.Contains("transit", members);
            Assert.DoesNotContain("depotB", members);
            Assert.NotNull(mission.RouteHiddenPartPidsByRecordingId);
            Assert.Equal(new[] { DepotBPart }, mission.RouteHiddenPartPidsByRecordingId["dockedB"].ToArray());
        }

        // The untrimmed route of a committed tree, its backing mission and its loop's members.
        private static Mission BuildCommittedMission(RecordingTree tree, out Route route, out List<string> members)
        {
            RecordingStore.AddCommittedTreeForTesting(tree);
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet);
            Assert.True(analysis.IsEligible, analysis.Status.ToString());
            RouteBuilder.RouteBuildOutcome built = RouteBuilder.BuildRoute(
                analysis, tree, RouteTrimTests.Inputs(100000.0), Game.Modes.SANDBOX);
            route = built.Route;
            Assert.True(route != null, "reject " + built.RejectReason);
            Mission mission = RouteBackingMission.BuildMission(route, 0.0);
            var committed = tree.Recordings.Values.ToList();
            Assert.True(MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(
                mission, new List<RecordingTree> { tree }, committed, 30.0, null,
                ParsekSettings.LandingBodyAlignmentMode, false, out GhostPlaybackLogic.LoopUnit unit));
            members = unit.MemberIndices.Select(i => committed[i].RecordingId).ToList();
            return mission;
        }
    }
}
