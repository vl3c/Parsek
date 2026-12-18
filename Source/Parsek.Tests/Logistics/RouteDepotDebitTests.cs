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
    /// (depot B 777, depot A 9001, depot C 9100). Conservation per run is
    /// exact (owner rule: never create, never destroy): see
    /// <see cref="AssertConserved"/>.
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

        // Per resource: what every stop receives.
        private static double Delivered(Route route, string name)
        {
            double sum = 0.0;
            foreach (RouteStop stop in route.Stops)
                sum += Amount(stop.DeliveryManifest, name);
            return sum;
        }

        /// <summary>
        /// Exact conservation per run and per resource, for routes with no
        /// harvest (none of these fixtures mines): depot draw + pickups ==
        /// delivered + carried home, where "carried home" is the pickup cargo no
        /// later stop received. Walking the stops in order, each stop's pickup
        /// comes aboard first and each delivery takes what earlier pickups (and
        /// its own) brought before the depot pays; the depot must pay exactly
        /// the rest. A larger draw destroys cargo (paid twice: at the stop it was
        /// picked up from and by the depot), a smaller one creates it.
        /// </summary>
        private static void AssertConserved(Route route, params string[] names)
        {
            var deliveries = new List<Dictionary<string, double>>();
            var pickups = new List<Dictionary<string, double>>();
            foreach (RouteStop stop in route.Stops)
            {
                deliveries.Add(stop.DeliveryManifest);
                pickups.Add(stop.PickupManifest);
            }
            AssertConserved(route.CostManifest, deliveries, pickups, names);
        }

        private static void AssertConserved(
            Dictionary<string, double> depotDraw,
            List<Dictionary<string, double>> deliveries,
            List<Dictionary<string, double>> pickups,
            params string[] names)
        {
            foreach (string name in names)
            {
                double carried = 0.0;
                double depotOwes = 0.0;
                double picked = 0.0;
                double delivered = 0.0;
                for (int i = 0; i < deliveries.Count; i++)
                {
                    double pickup = Amount(pickups[i], name);
                    double wanted = Amount(deliveries[i], name);
                    picked += pickup;
                    delivered += wanted;
                    carried += pickup;
                    double fromPickups = System.Math.Min(wanted, carried);
                    carried -= fromPickups;
                    depotOwes += wanted - fromPickups;
                }
                double draw = Amount(depotDraw, name);
                string detail = $"{name}: depot draw {draw} + pickups {picked} vs delivered {delivered} " +
                    $"+ carried home {carried} (the depot owes {depotOwes})";
                Assert.True(System.Math.Abs(draw - depotOwes) <= 1e-6, detail);
                Assert.True(System.Math.Abs(draw + picked - (delivered + carried)) <= 1e-6, detail);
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
            AssertConserved(route, "Ore", "LiquidFuel");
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

            // The pickup at B (debited there) covers 20 of the 55 A receives;
            // the depot pays the other 35, and 5 of its 40 stay aboard unpaid.
            Assert.Equal(35.0, Amount(route.CostManifest, "Ore"), 6);
            Assert.Equal(50.0, Amount(route.CostManifest, "LiquidFuel"), 6);
            AssertConserved(route, "Ore", "LiquidFuel");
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
            AssertConserved(route, "Ore", "LiquidFuel");
        }

        // catches (review of PR 3296, blocking): cargo a middle stop loads and a
        // later stop receives charged to the depot as well, because the depot
        // pool (everything aboard at the first stop) also holds the transport's
        // own fuel. Depot B loads Ore 40 onto a transport carrying LiquidFuel 500
        // of its own; refinery A receives the Ore and gives LiquidFuel 200;
        // station C receives that LiquidFuel 200. The depot pays the Ore only:
        // paying LiquidFuel 200 too destroyed 200 per run, and held the route
        // forever at a depot with no LiquidFuel.
        [Fact]
        public void Default_MidTreeDepotOrigin_RefineryRelay_DepotPaysNoRelayedCargo()
        {
            RouteConnectionWindow b = F.LoadAtB();
            b.DockTransportResources = F.R(("Ore", 0.0), ("LiquidFuel", 500.0));
            b.UndockTransportResources = F.R(("Ore", 40.0), ("LiquidFuel", 500.0));
            RouteConnectionWindow a = F.DeliverAtA();
            a.DockTransportResources = F.R(("Ore", 40.0), ("LiquidFuel", 500.0));
            a.UndockTransportResources = F.R(("Ore", 0.0), ("LiquidFuel", 700.0));
            a.DockEndpointResources = F.R(("Ore", 0.0), ("LiquidFuel", 200.0));
            a.UndockEndpointResources = F.R(("Ore", 40.0), ("LiquidFuel", 0.0));
            RouteConnectionWindow c = F.DeliverAtC();
            c.DockTransportResources = F.R(("Ore", 0.0), ("LiquidFuel", 700.0));
            c.UndockTransportResources = F.R(("Ore", 0.0), ("LiquidFuel", 500.0));
            c.DockEndpointResources = F.R(("LiquidFuel", 0.0));
            c.UndockEndpointResources = F.R(("LiquidFuel", 200.0));

            Route route = BuildDefault(F.BuildKscShuttleTree(kscRoot: false, withStages: false,
                startWindow: b, deliveryWindow: a, thirdStop: true, thirdWindow: c),
                out RouteAnalysisResult analysis);

            Assert.True(analysis.IsMidTreeDockedOrigin);
            Assert.Equal(2, route.Stops.Count);
            Assert.Equal(40.0, Amount(route.Stops[0].DeliveryManifest, "Ore"), 6);
            Assert.Equal(200.0, Amount(route.Stops[0].PickupManifest, "LiquidFuel"), 6);
            Assert.Equal(200.0, Amount(route.Stops[1].DeliveryManifest, "LiquidFuel"), 6);

            Assert.Equal(40.0, Amount(route.CostManifest, "Ore"), 6);
            Assert.False(route.CostManifest.ContainsKey("LiquidFuel"),
                $"the depot must not pay for the relayed LiquidFuel: {Amount(route.CostManifest, "LiquidFuel")}");
            AssertConserved(route, "Ore", "LiquidFuel");
            Assert.Contains(logLines, l => l.Contains("[Route]")
                && l.Contains("depot draw over stops") && l.Contains("order=origin-last")
                && l.Contains("draw=[Ore:40]"));
        }

        // Production-shaped endpoint identity, so repeated docks at one vessel
        // fold into one visit (todo A7).
        private static RouteConnectionWindow At(RouteConnectionWindow w, uint root, uint part)
        {
            w.EndpointRootPartUId = root;
            w.TransportPartPersistentIds = new List<uint> { 5001 };
            w.EndpointPartPersistentIds = new List<uint> { part };
            return w;
        }

        private static RouteConnectionWindow Window(string id, double dockUT, double undockUT, uint pid,
            (double ore, double lf) transportAtDock, (double ore, double lf) transportAtUndock,
            double endpointOreAtDock, double endpointOreAtUndock,
            double endpointFuelAtDock = 0.0, double endpointFuelAtUndock = 0.0)
        {
            return new RouteConnectionWindow
            {
                WindowId = id,
                DockUT = dockUT,
                UndockUT = undockUT,
                TransferTargetVesselPid = pid,
                TransferKind = RouteConnectionKind.DockingPort,
                DockTransportResources = F.R(("Ore", transportAtDock.ore), ("LiquidFuel", transportAtDock.lf)),
                UndockTransportResources = F.R(("Ore", transportAtUndock.ore), ("LiquidFuel", transportAtUndock.lf)),
                DockEndpointResources = F.R(("Ore", endpointOreAtDock), ("LiquidFuel", endpointFuelAtDock)),
                UndockEndpointResources = F.R(("Ore", endpointOreAtUndock), ("LiquidFuel", endpointFuelAtUndock)),
                EndpointAtDock = F.Depot(pid),
                TransferEndpointSituation = 4
            };
        }

        private static void Dock(RecordingTree tree, string id, double ut, string child, params string[] parents)
        {
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = id,
                Type = BranchPointType.Dock,
                UT = ut,
                ParentRecordingIds = new List<string>(parents),
                ChildRecordingIds = new List<string> { child }
            });
        }

        private static void Undock(RecordingTree tree, string id, double ut, string parent, string transport, string depot)
        {
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = id,
                Type = BranchPointType.Undock,
                UT = ut,
                SplitCause = "UNDOCK",
                ParentRecordingIds = new List<string> { parent },
                ChildRecordingIds = new List<string> { transport, depot }
            });
        }

        // The tree of a flight with repeated docks, every dock and undock a branch
        // point as the recorder writes them: the transport (chain C0) docks at
        // depot B twice, at depot A twice, once at depot C and once at depot D;
        // each undock peels the depot's own leg, and a re-dock at a depot merges
        // the transport and that depot leg.
        private static RecordingTree BuildRepeatedDockTree(
            RouteConnectionWindow b1, RouteConnectionWindow b2, RouteConnectionWindow a1,
            RouteConnectionWindow a2, RouteConnectionWindow c, RouteConnectionWindow d)
        {
            var tree = new RecordingTree { Id = "tree-trim", RootRecordingId = "root" };
            int order = 0;
            Recording Add(string id, string chain, int index, double start, double end,
                RouteConnectionWindow window = null)
            {
                Recording rec = F.Leg(id, order++, chain, index, start, end);
                if (window != null)
                    rec.RouteConnectionWindows = new List<RouteConnectionWindow> { window };
                tree.AddOrReplaceRecording(rec);
                return rec;
            }

            Add("root", "C0", 0, 0.0, 1000.0);
            Add("dockedB1", "C0", 1, 1000.0, 1500.0, b1);
            Add("transit1", "C0", 2, 1500.0, 1800.0);
            Add("depotB1", "C1", 0, 1500.0, 1800.0);
            Add("dockedB2", "C0", 3, 1800.0, 1900.0, b2);
            Add("transit2", "C0", 4, 1900.0, 2500.0);
            Add("depotB2", "C1", 1, 1900.0, 2600.0);
            Add("dockedA1", "C0", 5, 2500.0, 3000.0, a1);
            Add("transit3", "C0", 6, 3000.0, 3100.0);
            Add("depotA1", "C2", 0, 3000.0, 3100.0);
            Add("dockedA2", "C0", 7, 3100.0, 3200.0, a2);
            Add("transit4", "C0", 8, 3200.0, 3500.0);
            Add("depotA2", "C2", 1, 3200.0, 3300.0);
            Add("dockedC", "C0", 9, 3500.0, 3800.0, c);
            Add("transit5", "C0", 10, 3800.0, 4000.0);
            Add("depotC", "C3", 0, 3800.0, 3900.0);
            Add("dockedD", "C0", 11, 4000.0, 4100.0, d);
            Add("final", "C0", 12, 4100.0, 4300.0);
            Add("depotD", "C4", 0, 4100.0, 4200.0);

            Dock(tree, "dockB1-bp", 1000.0, "dockedB1", "root");
            Undock(tree, "undockB1-bp", 1500.0, "dockedB1", "transit1", "depotB1");
            Dock(tree, "dockB2-bp", 1800.0, "dockedB2", "transit1", "depotB1");
            Undock(tree, "undockB2-bp", 1900.0, "dockedB2", "transit2", "depotB2");
            Dock(tree, "dockA1-bp", 2500.0, "dockedA1", "transit2");
            Undock(tree, "undockA1-bp", 3000.0, "dockedA1", "transit3", "depotA1");
            Dock(tree, "dockA2-bp", 3100.0, "dockedA2", "transit3", "depotA1");
            Undock(tree, "undockA2-bp", 3200.0, "dockedA2", "transit4", "depotA2");
            Dock(tree, "dockC-bp", 3500.0, "dockedC", "transit4");
            Undock(tree, "undockC-bp", 3800.0, "dockedC", "transit5", "depotC");
            Dock(tree, "dockD-bp", 4000.0, "dockedD", "transit5");
            Undock(tree, "undockD-bp", 4100.0, "dockedD", "final", "depotD");
            return tree;
        }

        // catches (review of PR 3296 after the merge of PR 3297): the depot draw
        // reading the physical docks with indexes counted in visits, which gave
        // free cargo. Depot B (origin) loads Ore 60, the transport re-docks and
        // loads Ore 40 more (one origin visit, Ore 100 aboard); at depot A it
        // delivers Ore 100 and LiquidFuel 50, re-docks and takes Ore 30 back
        // (one stop, net Ore 70); it docks at depot C and moves nothing (not a
        // stop); depot D receives the Ore 30. Over the visits the depot pays
        // Ore 100 (all it loaded, all delivered) and LiquidFuel 50; over the raw
        // docks it paid Ore 60 against the 100 the stations gain.
        [Fact]
        public void Default_MidTreeDepotOrigin_RepeatedDocks_DrawReadsVisits()
        {
            const uint depotDPid = 9200;
            RouteConnectionWindow b1 = At(Window("w-b", 1000.0, 1500.0, F.DepotBPid,
                (0.0, 80.0), (60.0, 80.0), 100.0, 40.0), 7770, 7771);
            RouteConnectionWindow b2 = At(Window("w-b-again", 1800.0, 1900.0, F.DepotBPid,
                (60.0, 80.0), (100.0, 80.0), 40.0, 0.0), 7770, 7771);
            RouteConnectionWindow a1 = At(Window("w-a", 2500.0, 3000.0, F.DepotAPid,
                (100.0, 80.0), (0.0, 30.0), 0.0, 100.0, 0.0, 50.0), 9002, 9003);
            RouteConnectionWindow a2 = At(Window("w-a2", 3100.0, 3200.0, F.DepotAPid,
                (0.0, 30.0), (30.0, 30.0), 100.0, 70.0, 50.0, 50.0), 9002, 9003);
            RouteConnectionWindow c = At(Window("w-c", 3500.0, 3800.0, F.DepotCPid,
                (30.0, 30.0), (30.0, 30.0), 5.0, 5.0), 9101, 9102);
            RouteConnectionWindow d = At(Window("w-d", 4000.0, 4100.0, depotDPid,
                (30.0, 30.0), (0.0, 30.0), 0.0, 30.0), 9201, 9202);

            RecordingTree tree = BuildRepeatedDockTree(b1, b2, a1, a2, c, d);
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Diagnostic);

            Assert.True(analysis.IsEligible, $"got {analysis.Status} detail={analysis.RejectDetail}");
            Assert.True(analysis.IsMidTreeDockedOrigin);
            Assert.Equal(2, analysis.Stops.Count);
            Assert.Equal("w-a", analysis.Stops[0].ConnectionWindow.WindowId);
            Assert.Equal("w-d", analysis.Stops[1].ConnectionWindow.WindowId);
            Assert.Equal(70.0, Amount(analysis.Stops[0].ResourceDeliveryManifest, "Ore"), 6);
            Assert.Equal(0.0, Amount(analysis.Stops[0].ResourceLoadManifest, "Ore"), 6);
            Assert.Equal(50.0, Amount(analysis.Stops[0].ResourceDeliveryManifest, "LiquidFuel"), 6);
            Assert.Equal(30.0, Amount(analysis.Stops[1].ResourceDeliveryManifest, "Ore"), 6);

            Assert.Equal(100.0, Amount(analysis.DefaultDepotDrawManifest, "Ore"), 6);
            Assert.Equal(50.0, Amount(analysis.DefaultDepotDrawManifest, "LiquidFuel"), 6);
            var deliveries = new List<Dictionary<string, double>>();
            var pickups = new List<Dictionary<string, double>>();
            foreach (RouteAnalysisStop stop in analysis.Stops)
            {
                deliveries.Add(stop.ResourceDeliveryManifest);
                pickups.Add(stop.ResourceLoadManifest);
            }
            AssertConserved(analysis.DefaultDepotDrawManifest, deliveries, pickups, "Ore", "LiquidFuel");
            Assert.Contains(logLines, l => l.Contains("[Route]")
                && l.Contains("depot draw over stops") && l.Contains("firstStopWindow=w-a ")
                && l.Contains("firstStopDocks=2"));

            // The build of this shape is refused today (fail closed, no route): the
            // re-dock merges the depot's own leg, whose composition line then runs
            // past the origin's last undock (todo ROUTE-VISIT-ORIGIN-REDOCK-SPAN).
            RouteBuilder.RouteBuildOutcome outcome = RouteBuilder.BuildRoute(
                analysis, tree, F.Inputs(5000.0), Game.Modes.SANDBOX);
            Assert.Null(outcome.Route);
            Assert.Equal("origin-span-mismatch", outcome.RejectReason);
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
