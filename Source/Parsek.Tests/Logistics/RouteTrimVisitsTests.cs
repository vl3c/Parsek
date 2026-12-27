using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// Repeated docks at one stop on the trim paths and in the Trim window rows (todo
    /// ROUTES-FINISH-1-0-6 item A7, <c>docs/dev/done/plans/plan-route-repeated-docking.md</c>
    /// PR 3): a start, an end and a row name a stop of several docks by any of them. The
    /// fixture is <see cref="RouteTrimTests.BuildKscShuttleTree"/> with production-shaped
    /// windows at depot B (root part id and part sets), docked to twice.
    /// </summary>
    [Collection("Sequential")]
    public class RouteTrimVisitsTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public RouteTrimVisitsTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ResourceTransferability.ResetForTesting();
            RouteStore.ResetForTesting();
            RouteEventLog.ResetForTesting();
            MissionStore.ResetForTesting();
        }

        public void Dispose()
        {
            MissionStore.ResetForTesting();
            RouteEventLog.ResetForTesting();
            RouteStore.ResetForTesting();
            ResourceTransferability.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private const uint TransportPart = 5001;
        private const uint DepotBRoot = 7770;
        private const uint DepotBPart = 7771;
        private const uint DepotARoot = 9002;
        private const uint DepotAPart = 9003;

        private static RouteConnectionWindow AtB(RouteConnectionWindow w)
        {
            w.EndpointRootPartUId = DepotBRoot;
            w.TransportPartPersistentIds = new List<uint> { TransportPart };
            w.EndpointPartPersistentIds = new List<uint> { DepotBPart };
            return w;
        }

        private static RouteConnectionWindow AtA(RouteConnectionWindow w)
        {
            w.EndpointRootPartUId = DepotARoot;
            w.TransportPartPersistentIds = new List<uint> { TransportPart };
            w.EndpointPartPersistentIds = new List<uint> { DepotAPart };
            return w;
        }

        // Depot B docked twice: w-b loads Ore 40 (1000..1500), the transport undocks and
        // docks again (1800..1900, on the transit leg) and w-b-again loads Ore 20 more (or,
        // with giveBack, gives the 40 back). Depot A (2700..3000) gets Ore 55, LF 50.
        private static RecordingTree TwiceAtB(bool giveBack = false)
        {
            RecordingTree tree = RouteTrimTests.BuildKscShuttleTree(
                startWindow: AtB(RouteTrimTests.LoadAtB()),
                deliveryWindow: AtA(RouteTrimTests.DeliverAtA(dockUT: 2700.0, undockUT: 3000.0)));
            RouteConnectionWindow again = AtB(RouteTrimTests.LoadAtB(dockUT: 1800.0, undockUT: 1900.0));
            again.WindowId = "w-b-again";
            again.DockTransportResources = RouteTrimTests.R(("Ore", 40.0), ("LiquidFuel", 80.0));
            if (giveBack)
            {
                again.UndockTransportResources = RouteTrimTests.R(("Ore", 0.0), ("LiquidFuel", 80.0));
                again.DockEndpointResources = RouteTrimTests.R(("Ore", 0.0));
                again.UndockEndpointResources = RouteTrimTests.R(("Ore", 40.0));
            }
            else
            {
                again.UndockTransportResources = RouteTrimTests.R(("Ore", 60.0), ("LiquidFuel", 80.0));
                again.DockEndpointResources = RouteTrimTests.R(("Ore", 20.0));
                again.UndockEndpointResources = RouteTrimTests.R(("Ore", 0.0));
            }
            tree.Recordings["transit"].RouteConnectionWindows = new List<RouteConnectionWindow> { again };
            RouteConnectionWindow a = tree.Recordings["dockedA"].RouteConnectionWindows[0];
            a.DockTransportResources = RouteTrimTests.R(("Ore", 60.0), ("LiquidFuel", 80.0));
            a.UndockTransportResources = RouteTrimTests.R(("Ore", 5.0), ("LiquidFuel", 30.0));
            a.UndockEndpointResources = RouteTrimTests.R(("Ore", 55.0), ("LiquidFuel", 50.0));
            return tree;
        }

        // Depot A docked twice before depot C: w-a (2500..3000) and w-a2 (3100..3200, on
        // the survivor leg) delivering LF 10 more.
        private static RecordingTree TwiceAtAThenC()
        {
            RecordingTree tree = RouteTrimTests.BuildKscShuttleTree(
                deliveryWindow: AtA(RouteTrimTests.DeliverAtA()), thirdStop: true);
            RouteConnectionWindow a2 = AtA(RouteTrimTests.DeliverAtA("w-a2", dockUT: 3100.0, undockUT: 3200.0));
            a2.DockTransportResources = RouteTrimTests.R(("LiquidFuel", 30.0));
            a2.UndockTransportResources = RouteTrimTests.R(("LiquidFuel", 20.0));
            a2.DockEndpointResources = RouteTrimTests.R(("LiquidFuel", 50.0));
            a2.UndockEndpointResources = RouteTrimTests.R(("LiquidFuel", 60.0));
            tree.Recordings["survivor"].RouteConnectionWindows = new List<RouteConnectionWindow> { a2 };
            return tree;
        }

        private static RouteTrimChoice DefaultEndingAt(string endWindowId)
        {
            return new RouteTrimChoice
            {
                Start = new RouteStartChoice { Kind = RouteStartKind.Default },
                EndWindowId = endWindowId
            };
        }

        [Fact]
        public void Default_TwoDocksAtTheStartDepot_OneLoadingStop()
        {
            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeTree(TwiceAtB(), RouteAnalysisLogMode.Diagnostic);

            Assert.True(result.IsEligible, $"got {result.Status}");
            Assert.Equal(2, result.Stops.Count);
            Assert.Equal("w-b", result.Stops[0].ConnectionWindow.WindowId);
            Assert.Equal(60.0, result.Stops[0].ResourceLoadManifest["Ore"], 6);
            Assert.Equal(new[] { "w-b", "w-b-again" }, result.Stops[0].MemberWindows.Select(w => w.WindowId).ToArray());
            Assert.Equal(55.0, result.Stops[1].ResourceDeliveryManifest["Ore"], 6);
        }

        // Plan PR 3: the second loading dock at the start depot is part of the start's load
        // (the production-shaped mirror of RouteTrimTests'
        // Analyze_StopStart_LaterPickupAtTheSameDepot_StaysAPickupStop, whose pid-only
        // windows keep two stops).
        [Fact]
        public void StopStart_RedockAtTheStartDepot_IsTheStartsLoad()
        {
            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeTree(
                TwiceAtB(), RouteAnalysisLogMode.Diagnostic, RouteTrimTests.StopAt("w-b"));

            Assert.True(result.IsEligible, $"got {result.Status} {result.TrimRefusalReason}");
            RouteAnalysisStop stop = Assert.Single(result.Stops);
            Assert.Equal("w-a", stop.ConnectionWindow.WindowId);
            Assert.Equal(55.0, stop.ResourceDeliveryManifest["Ore"], 6);
            Assert.Equal("w-b-again", result.OriginConnectionWindow.WindowId);
            Assert.Equal(1900.0, result.OriginConnectionWindow.UndockUT);
            Assert.Equal(new[] { "w-b", "w-b-again" }, result.OriginVisitWindows.Select(w => w.WindowId).ToArray());
            Assert.Equal("w-b", result.StartWindowId);
            Assert.Equal(55.0, result.OriginDrawManifest["Ore"], 6);
            Assert.Contains(logLines, l => l.Contains("RouteAnalysis trim eligible") && l.Contains("originDocks=2"));
        }

        // Any dock of the start stop names it; the analysis echoes the id it was asked.
        [Fact]
        public void StopStart_AtTheLaterDock_IsTheSameStart()
        {
            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeTree(
                TwiceAtB(), RouteAnalysisLogMode.Quiet, RouteTrimTests.StopAt("w-b-again"));

            Assert.True(result.IsEligible, $"got {result.Status} {result.TrimRefusalReason}");
            RouteAnalysisStop stop = Assert.Single(result.Stops);
            Assert.Equal("w-a", stop.ConnectionWindow.WindowId);
            Assert.Equal("w-b-again", result.StartWindowId);
            Assert.Equal("w-b-again", result.OriginConnectionWindow.WindowId);
        }

        // Plan 5.1: a start visit that nets to nothing loaded (load 40, give 40 back) has no
        // load, so the start is refused.
        [Fact]
        public void StopStart_VisitNettingToNoLoad_Refused()
        {
            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeTree(
                TwiceAtB(giveBack: true), RouteAnalysisLogMode.Quiet, RouteTrimTests.StopAt("w-b"));

            Assert.False(result.IsEligible);
            Assert.Equal(RouteAnalysisEngine.TrimRefusal.StartWindowNoLoad, result.TrimRefusalReason);
        }

        [Fact]
        public void StopStart_EndInsideTheStartStop_EndNotAfterStart()
        {
            var choice = RouteTrimTests.StopAt("w-b");
            choice.EndWindowId = "w-b-again";

            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeTree(TwiceAtB(), RouteAnalysisLogMode.Quiet, choice);

            Assert.False(result.IsEligible);
            Assert.Equal(RouteAnalysisEngine.TrimRefusal.EndNotAfterStart, result.TrimRefusalReason);
        }

        // An end names a stop: every dock of it stays in the loop, whichever dock is named.
        [Theory]
        [InlineData("w-a")]
        [InlineData("w-a2")]
        public void DefaultEnd_AtAStopOfTwoDocks_KeepsBothDocks(string endWindowId)
        {
            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeTree(
                TwiceAtAThenC(), RouteAnalysisLogMode.Quiet, DefaultEndingAt(endWindowId));

            Assert.True(result.IsEligible, $"got {result.Status} {result.TrimRefusalReason}");
            Assert.Equal(2, result.Stops.Count);
            RouteAnalysisStop atA = result.Stops[1];
            Assert.Equal("w-a", atA.ConnectionWindow.WindowId);
            Assert.Equal(60.0, atA.ResourceDeliveryManifest["LiquidFuel"], 6);
            Assert.Equal(2, atA.MemberWindows.Count);
            Assert.Equal(endWindowId, result.EndWindowId);
            Assert.False(result.EndWindowDerived);
        }

        [Fact]
        public void Sections_AStopOfTwoDocks_IsOneDockedRowFromFirstDockToLastUndock()
        {
            RecordingTree tree = TwiceAtB();
            RouteTrimSectionSet set = RouteTrimService.BuildSections(
                tree, RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet), null);

            Assert.Null(set.Refusal);
            Assert.Equal(new[] { "w-b", "w-a" }, set.CargoWindowIds.ToArray());
            RouteTrimSection docked = set.Rows.Single(r => r.Kind == RouteTrimSectionKind.DockedStop);
            Assert.Equal("w-b", docked.WindowId);
            Assert.Equal(1000.0, docked.StartUT);
            Assert.Equal(900.0, docked.DurationSeconds, 6);
            Assert.Equal(60.0, docked.Load["Ore"], 6);
            RouteTrimSection flight = set.Rows.Single(r => r.Kind == RouteTrimSectionKind.Flight);
            Assert.Equal("w-b", flight.FromWindowId);
            Assert.Equal("w-a", flight.WindowId);
            Assert.Equal(1900.0, flight.StartUT);
            Assert.Equal(800.0, flight.DurationSeconds, 6);
        }

        // A stored trim naming a later dock of a stop ticks the row of that stop.
        [Fact]
        public void Sections_StoredTrimNamingTheLaterDock_TicksTheStopsRow()
        {
            RecordingTree tree = TwiceAtB();
            RouteTrimSectionSet set = RouteTrimService.BuildSections(
                tree, RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet),
                RouteTrimTests.StopAt("w-b-again"));

            RouteTrimSection flight = set.Rows.Single(r => r.Kind == RouteTrimSectionKind.Flight);
            Assert.True(flight.Ticked);
            Assert.DoesNotContain(set.Rows, r => r.Kind == RouteTrimSectionKind.LaunchLeg && r.Ticked);
            Assert.DoesNotContain(logLines, l => l.Contains("current trim not found in the rows"));
        }
    }
}
