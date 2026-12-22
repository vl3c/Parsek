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
    /// ROUTES-FINISH-1-0-6 item A7, <c>docs/dev/plans/plan-route-repeated-docking.md</c>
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
        private const uint TransportPart = 5001;
        private const uint DepotARoot = 9002;
        private const uint DepotAPart = 9003;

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
        // withPids stamps the vessel pids and the re-dock's target as CreateMergeBranch does.
        private static RecordingTree BuildRedockAtMiddleStopTree(bool withPids)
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
                redock.TargetVesselPersistentId = RouteTrimTests.DepotAPid;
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
        [Fact]
        public void Build_TwoDocksAtTheMiddleDepot_TwoStopsAndOneRedockBetween()
        {
            RecordingTree tree = BuildRedockAtMiddleStopTree(withPids: true);
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet);
            Assert.True(analysis.IsEligible, analysis.Status.ToString());
            Assert.Equal(3, analysis.Stops.Count);
            Assert.Equal("w-a", analysis.Stops[1].ConnectionWindow.WindowId);
            Assert.Equal(2, analysis.Stops[1].MemberWindows.Count);

            RouteBuilder.RouteBuildOutcome outcome = RouteBuilder.BuildRoute(
                analysis, tree, RouteTrimTests.Inputs(100000.0), Game.Modes.SANDBOX);
            Assert.True(outcome.Route != null, "reject " + outcome.RejectReason);
            List<double> stopDocks = outcome.Route.Stops.Select(s => s.RecordedDockUT).ToList();
            Assert.DoesNotContain(RedockUT, stopDocks);

            List<double> redocks = RouteBackingMission.CollectVisitRedockUTs(tree, outcome.Route.Stops);
            Assert.Equal(new List<double> { RedockUT }, redocks);
        }

        // catches: the transporter's line following both parents of the re-dock (D3), so
        // depot A's leg between the undock and the re-dock reads as the transport's and is
        // drawn on top of the real depot; and the re-dock's own docked stretch and the
        // depot's second leg not rendered as a middle stop.
        [Fact]
        public void Render_RedockAtAMiddleStop_DepotLegsAreTheStations()
        {
            RecordingTree tree = BuildRedockAtMiddleStopTree(withPids: true);
            List<RouteStop> stops = StopsAtAAndC();

            List<double> redocks = RouteBackingMission.CollectVisitRedockUTs(tree, stops);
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
                && l.Contains("non-stop docks between the stops count=1 dockUTs=[3100]"));
            Assert.Contains(logLines, l => l.Contains("IntermediateStopRender: route=r-visit")
                && l.Contains("unresolvedMerges=0"));
        }

        // Without the re-dock's target pid the transport's parent cannot be told apart: both
        // parents stay on the line (counted), the depot's first leg is left as drawn before,
        // and the transport's continuation is never taken for the station's.
        [Fact]
        public void Render_RedockWithoutTargetPid_UnresolvedNeverHidesTheTransport()
        {
            RecordingTree tree = BuildRedockAtMiddleStopTree(withPids: false);
            List<RouteStop> stops = StopsAtAAndC();

            RouteIntermediateStopRender render = RouteBackingMission.ComputeIntermediateStopRender(
                tree, stops, "r-visit", RouteBackingMission.CollectVisitRedockUTs(tree, stops));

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
            Assert.Empty(RouteBackingMission.CollectVisitRedockUTs(tree, stops));
            Assert.DoesNotContain(logLines, l => l.Contains("non-stop docks between the stops"));
        }

        [Fact]
        public void CollectVisitRedockUTs_OneStopOrNoDockUT_IsEmpty()
        {
            RecordingTree tree = BuildRedockAtMiddleStopTree(withPids: true);
            Assert.Empty(RouteBackingMission.CollectVisitRedockUTs(tree,
                new List<RouteStop> { new RouteStop { RecordedDockUT = RouteTrimTests.ThirdDockUT } }));
            Assert.Empty(RouteBackingMission.CollectVisitRedockUTs(tree, new List<RouteStop>
            {
                new RouteStop { RecordedDockUT = -1.0 },
                new RouteStop { RecordedDockUT = RouteTrimTests.ThirdDockUT }
            }));
            Assert.Empty(RouteBackingMission.CollectVisitRedockUTs(tree, null));
        }
    }
}
