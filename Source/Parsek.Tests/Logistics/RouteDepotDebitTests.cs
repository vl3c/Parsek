using System.Collections.Generic;
using Parsek;
using Parsek.Logistics;
using Xunit;
using F = Parsek.Tests.Logistics.RouteTrimTests;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// The origin debit of a Default-start route whose origin is a depot (todo
    /// ROUTE-DEPOT-DEBIT-FIRST-STOP-ONLY, plan-route-repeated-docking.md D2):
    /// the depot pays, every run, for the cargo the stations receive from it at
    /// EVERY stop, not only the first one. Built through the real analysis and
    /// builder on the trim fixture tree, whose stops are distinct vessels
    /// (depot B 777, depot A 9001, depot C 9100). Conservation per run: what
    /// the depot and the pickup stops give is at least what the stops receive.
    /// </summary>
    [Collection("Sequential")]
    public class RouteDepotDebitTests : System.IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public RouteDepotDebitTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static Route BuildDefault(RecordingTree tree, out RouteAnalysisResult analysis)
        {
            analysis = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Diagnostic);
            Assert.True(analysis.IsEligible,
                $"default analysis must be eligible, got {analysis.Status} detail={analysis.RejectDetail}");
            RouteBuilder.RouteBuildOutcome outcome = RouteBuilder.BuildRoute(
                analysis, tree, F.Inputs(5000.0), Game.Modes.SANDBOX);
            Assert.True(outcome.Route != null, $"build rejected: {outcome.RejectReason}");
            return outcome.Route;
        }

        private static double Amount(Dictionary<string, double> manifest, string name)
        {
            return manifest != null && manifest.TryGetValue(name, out double v) ? v : 0.0;
        }

        // Per resource: what every stop receives, and what the pickups at stops give.
        private static double Delivered(Route route, string name)
        {
            double sum = 0.0;
            foreach (RouteStop stop in route.Stops)
                sum += Amount(stop.DeliveryManifest, name);
            return sum;
        }

        private static double PickedUp(Route route, string name)
        {
            double sum = 0.0;
            foreach (RouteStop stop in route.Stops)
                sum += Amount(stop.PickupManifest, name);
            return sum;
        }

        private static void AssertNoFreeCargo(Route route, params string[] names)
        {
            foreach (string name in names)
            {
                double given = Amount(route.CostManifest, name) + PickedUp(route, name);
                Assert.True(given >= Delivered(route, name) - 1e-6,
                    $"{name}: depot {Amount(route.CostManifest, name)} + pickups {PickedUp(route, name)} " +
                    $"< delivered {Delivered(route, name)}");
            }
        }

        // catches: a mid-tree depot origin (first window lifted as the origin,
        // the tree root proves neither KSC nor a docked start) with two
        // delivering stops paying only for the first one. A gets Ore 30 +
        // LiquidFuel 50, C gets Ore 10 + LiquidFuel 30; the transport left depot
        // B with Ore 40 + LiquidFuel 80 aboard, all of it delivered.
        [Fact]
        public void Default_MidTreeDepotOrigin_TwoDeliveringStops_DepotPaysForBoth()
        {
            Route route = BuildDefault(
                F.BuildKscShuttleTree(kscRoot: false, withStages: false, thirdStop: true),
                out RouteAnalysisResult analysis);

            Assert.True(analysis.IsMidTreeDockedOrigin);
            Assert.False(route.IsKscOrigin);
            Assert.Equal(F.DepotBPid, route.Origin.VesselPersistentId);
            Assert.Equal(2, route.Stops.Count);
            Assert.Equal(F.DepotAPid, route.Stops[0].Endpoint.VesselPersistentId);
            Assert.Equal(F.DepotCPid, route.Stops[1].Endpoint.VesselPersistentId);
            Assert.Equal(40.0, Delivered(route, "Ore"), 6);
            Assert.Equal(80.0, Delivered(route, "LiquidFuel"), 6);

            Assert.Equal(40.0, Amount(route.CostManifest, "Ore"), 6);
            Assert.Equal(80.0, Amount(route.CostManifest, "LiquidFuel"), 6);
            AssertNoFreeCargo(route, "Ore", "LiquidFuel");
            Assert.Contains(logLines, l => l.Contains("[Route]")
                && l.Contains("Default depot draw") && l.Contains("stops=2")
                && l.Contains("draw=[LiquidFuel:80,Ore:40]"));
        }

        // catches (the worst case of D2): the first stop is a second loading
        // dock at the origin depot itself, with no delivery, so the first-stop
        // debit was EMPTY. Load 40 at B, re-dock at B and load 20 more, deliver
        // Ore 55 + LiquidFuel 50 at A. The pickup at B debits its 20 at the
        // stop; the depot must pay the rest of what A receives.
        [Fact]
        public void Default_MidTreeDepotOrigin_FirstStopIsAPickupAtTheOrigin_DepotPaysTheRest()
        {
            RecordingTree tree = F.BuildKscShuttleTree(kscRoot: false, withStages: false);
            RouteConnectionWindow again = F.LoadAtB(dockUT: 1800.0, undockUT: 1900.0);
            again.WindowId = "w-b-again";
            again.DockTransportResources = F.R(("Ore", 40.0), ("LiquidFuel", 80.0));
            again.UndockTransportResources = F.R(("Ore", 60.0), ("LiquidFuel", 80.0));
            again.DockEndpointResources = F.R(("Ore", 20.0));
            again.UndockEndpointResources = F.R(("Ore", 0.0));
            tree.Recordings["transit"].RouteConnectionWindows = new List<RouteConnectionWindow> { again };
            RouteConnectionWindow a = tree.Recordings["dockedA"].RouteConnectionWindows[0];
            a.DockTransportResources = F.R(("Ore", 60.0), ("LiquidFuel", 80.0));
            a.UndockTransportResources = F.R(("Ore", 5.0), ("LiquidFuel", 30.0));
            a.UndockEndpointResources = F.R(("Ore", 55.0), ("LiquidFuel", 50.0));

            Route route = BuildDefault(tree, out RouteAnalysisResult analysis);

            Assert.True(analysis.IsMidTreeDockedOrigin);
            Assert.Equal(2, route.Stops.Count);
            Assert.Equal(F.DepotBPid, route.Stops[0].Endpoint.VesselPersistentId);
            Assert.Equal(20.0, Amount(route.Stops[0].PickupManifest, "Ore"), 6);
            Assert.Equal(0.0, Amount(route.Stops[0].DeliveryManifest, "Ore"), 6);
            Assert.Equal(55.0, Amount(route.Stops[1].DeliveryManifest, "Ore"), 6);

            // The 40 aboard on the way back to B is the depot's; the 15 more A
            // receives came from the pickup at B.
            Assert.Equal(40.0, Amount(route.CostManifest, "Ore"), 6);
            Assert.Equal(50.0, Amount(route.CostManifest, "LiquidFuel"), 6);
            AssertNoFreeCargo(route, "Ore", "LiquidFuel");
        }

        // catches: the same short debit on a start-docked (M1 proof) origin. The
        // recording starts docked at depot B (proof bound), so every window is
        // a stop: B loads Ore 40 (a pickup at the origin itself), A and C
        // deliver. The LiquidFuel 80 aboard from the start is the depot's.
        [Fact]
        public void Default_StartDockedDepotOrigin_PickupThenTwoDeliveries_DepotPaysForAll()
        {
            RecordingTree tree = F.BuildKscShuttleTree(kscRoot: false, withStages: false, thirdStop: true);
            tree.Recordings["root"].RouteOriginProof = RouteBuilderTests.BoundDockedOriginProof(F.DepotBPid);

            Route route = BuildDefault(tree, out RouteAnalysisResult analysis);

            Assert.False(analysis.IsMidTreeDockedOrigin);
            Assert.False(route.IsKscOrigin);
            Assert.Equal(3, route.Stops.Count);
            Assert.Equal(40.0, Amount(route.Stops[0].PickupManifest, "Ore"), 6);

            // Ore: all 40 delivered came from the pickup at B (debited there).
            Assert.Equal(0.0, Amount(route.CostManifest, "Ore"), 6);
            Assert.Equal(80.0, Amount(route.CostManifest, "LiquidFuel"), 6);
            AssertNoFreeCargo(route, "Ore", "LiquidFuel");
        }

        // catches: the fix moving a single-stop depot route; it keeps the
        // delivery of its one stop as the debit.
        [Fact]
        public void Default_MidTreeDepotOrigin_SingleStop_Unchanged()
        {
            Route route = BuildDefault(
                F.BuildKscShuttleTree(kscRoot: false, withStages: false), out _);

            RouteStop stop = Assert.Single(route.Stops);
            Assert.Equal(2, route.CostManifest.Count);
            Assert.Equal(30.0, route.CostManifest["Ore"], 6);
            Assert.Equal(50.0, route.CostManifest["LiquidFuel"], 6);
            Assert.Equal(stop.DeliveryManifest["Ore"], route.CostManifest["Ore"], 6);
            Assert.DoesNotContain(logLines, l => l.Contains("Default depot draw"));
        }

        // catches: the fix reaching a KSC origin, which is free (no depot):
        // its cost manifest stays the first stop's delivery as before.
        [Fact]
        public void Default_KscOrigin_MultiStop_CostUnchanged()
        {
            Route route = BuildDefault(
                F.BuildKscShuttleTree(kscRoot: true, withStages: false, thirdStop: true), out _);

            Assert.True(route.IsKscOrigin);
            Assert.Equal(3, route.Stops.Count);
            // The first stop is the pickup at B (no delivery): the anchor rule.
            Assert.Empty(route.CostManifest);
            Assert.DoesNotContain(logLines, l => l.Contains("Default depot draw"));
        }
        // catches: stored parts taking the same first-stop-only debit. B loads
        // two jetpacks, A and C receive one each; the depot pays for both.
        [Fact]
        public void Default_MidTreeDepotOrigin_TwoStopsOfStoredParts_DepotPaysForBoth()
        {
            RouteConnectionWindow b = F.LoadAtB();
            b.DockEndpointInventory = new List<InventoryPayloadItem> { F.Part("jetpack", 2, 2) };
            b.UndockTransportInventory = new List<InventoryPayloadItem> { F.Part("jetpack", 2, 2) };
            RouteConnectionWindow a = F.DeliverAtA();
            a.DockTransportInventory = new List<InventoryPayloadItem> { F.Part("jetpack", 2, 2) };
            a.UndockTransportInventory = new List<InventoryPayloadItem> { F.Part("jetpack", 1, 1) };
            a.UndockEndpointInventory = new List<InventoryPayloadItem> { F.Part("jetpack", 1, 1) };
            RouteConnectionWindow c = F.DeliverAtC();
            c.DockTransportInventory = new List<InventoryPayloadItem> { F.Part("jetpack", 1, 1) };
            c.UndockEndpointInventory = new List<InventoryPayloadItem> { F.Part("jetpack", 1, 1) };

            Route route = BuildDefault(F.BuildKscShuttleTree(kscRoot: false, withStages: false,
                startWindow: b, deliveryWindow: a, thirdStop: true, thirdWindow: c), out _);

            Assert.Equal(2, route.Stops.Count);
            Assert.Equal(1, Assert.Single(route.Stops[0].InventoryDeliveryManifest).Quantity);
            Assert.Equal(1, Assert.Single(route.Stops[1].InventoryDeliveryManifest).Quantity);
            InventoryPayloadItem paid = Assert.Single(route.InventoryCostManifest);
            Assert.Equal("jetpack", paid.IdentityHash);
            Assert.Equal(2, paid.Quantity);
        }

        // catches: the depot pool counting harvest gained before the first
        // stop as the depot's, or going negative when the harvest is larger.
        [Fact]
        public void DepotPoolAtFirstStop_SubtractsHarvestAndFloorsAtZero()
        {
            Dictionary<string, double> pool = RouteAnalysisEngine.DepotPoolAtFirstStop(
                new Dictionary<string, double> { { "Ore", 100.0 }, { "LiquidFuel", 80.0 }, { "Ablator", 0.0 } },
                new Dictionary<string, double> { { "Ore", 30.0 }, { "LiquidFuel", 90.0 } });

            Assert.Single(pool);
            Assert.Equal(70.0, pool["Ore"], 6);
            Assert.Empty(RouteAnalysisEngine.DepotPoolAtFirstStop(null, null));
            Assert.Equal(80.0, RouteAnalysisEngine.DepotPoolAtFirstStop(
                new Dictionary<string, double> { { "LiquidFuel", 80.0 } }, null)["LiquidFuel"], 6);
        }
    }
}
