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
            AssertConserved(depotDraw, deliveries, pickups, null, names);
        }

        /// <summary>
        /// <see cref="AssertConserved(Route, string[])"/> with harvest: a stop's
        /// <paramref name="harvests"/> entry is the PLAUSIBLE harvest gained
        /// before its dock, a paying source like a pickup (the route credits it
        /// every run, design 19.4 M2). Per resource: depot draw + pickups +
        /// harvest == delivered + carried home. A delivery above the pickups and
        /// plausible harvest is the depot's to pay (the D8 rule), so a draw that
        /// leaves it out creates cargo.
        /// </summary>
        private static void AssertConserved(
            Dictionary<string, double> depotDraw,
            List<Dictionary<string, double>> deliveries,
            List<Dictionary<string, double>> pickups,
            List<Dictionary<string, double>> harvests,
            params string[] names)
        {
            foreach (string name in names)
            {
                double carried = 0.0;
                double depotOwes = 0.0;
                double picked = 0.0;
                double harvested = 0.0;
                double delivered = 0.0;
                for (int i = 0; i < deliveries.Count; i++)
                {
                    double pickup = Amount(pickups[i], name);
                    double mined = harvests != null ? Amount(harvests[i], name) : 0.0;
                    double wanted = Amount(deliveries[i], name);
                    picked += pickup;
                    harvested += mined;
                    delivered += wanted;
                    carried += pickup + mined;
                    double fromCarried = System.Math.Min(wanted, carried);
                    carried -= fromCarried;
                    depotOwes += wanted - fromCarried;
                }
                double draw = Amount(depotDraw, name);
                string detail = $"{name}: depot draw {draw} + pickups {picked} + harvest {harvested} " +
                    $"vs delivered {delivered} + carried home {carried} (the depot owes {depotOwes})";
                Assert.True(System.Math.Abs(draw - depotOwes) <= 1e-6, detail);
                Assert.True(System.Math.Abs(draw + picked + harvested - (delivered + carried)) <= 1e-6, detail);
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
        // docks it paid Ore 60 against the 100 the stations gain. The docked
        // recordings keep the ship's identity or the depot's. With flippedRedocks the player
        // flew both re-docks from the station's half (owner ruling 2026-12-20 "Same station
        // stop"): the same stops, and the depot pays the same in both directions (the origin's
        // load and the stop's take-back).
        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public void Default_MidTreeDepotOrigin_RepeatedDocks_DrawReadsVisits(
            bool dockedKeepsDepotIdentity, bool flippedRedocks)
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

            if (flippedRedocks)
            {
                F.FlownFromTheStation(b2, 7770, 5000);
                F.FlownFromTheStation(a2, 7770, 5000);
            }

            RecordingTree tree = BuildRepeatedDockTree(b1, b2, a1, a2, c, d);
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Diagnostic);

            Assert.True(analysis.IsEligible, $"got {analysis.Status} detail={analysis.RejectDetail}");
            Assert.True(analysis.IsMidTreeDockedOrigin);
            Assert.Equal(F.DepotBPid, analysis.OriginConnectionWindow.TransferTargetVesselPid);
            Assert.Equal(2, analysis.OriginVisitWindows.Count);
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

            // The re-dock merges the depot's own leg, whose composition line then runs past
            // the origin's last undock. With no vessel ids at the re-dock the two sides
            // cannot be told apart, so the build is refused.
            Assert.Equal("origin-span-mismatch", RouteBuilder.BuildRoute(
                analysis, tree, F.Inputs(5000.0), Game.Modes.SANDBOX).RejectReason);

            // With the ids a recorded dock carries that line is cut. Catches (todo
            // ROUTE-VISIT-ORIGIN-REDOCK-SPAN) it left in the loop, which refused this build too.
            foreach (string id in new[] { "root", "transit1", "transit2", "transit3", "transit4", "transit5" })
                tree.Recordings[id].VesselPersistentId = 7770;
            foreach (string id in new[] { "depotB1", "depotB2" })
                tree.Recordings[id].VesselPersistentId = F.DepotBPid;
            foreach (string id in new[] { "depotA1", "depotA2" })
                tree.Recordings[id].VesselPersistentId = F.DepotAPid;
            foreach (string id in new[] { "dockedB1", "dockedB2" })
                tree.Recordings[id].VesselPersistentId = dockedKeepsDepotIdentity ? F.DepotBPid : 7770u;
            foreach (string id in new[] { "dockedA1", "dockedA2" })
                tree.Recordings[id].VesselPersistentId = dockedKeepsDepotIdentity ? F.DepotAPid : 7770u;
            foreach (BranchPoint bp in tree.BranchPoints)
            {
                if (bp.Id == "dockB2-bp") bp.TargetVesselPersistentId = flippedRedocks ? 7770u : F.DepotBPid;
                if (bp.Id == "dockA2-bp") bp.TargetVesselPersistentId = flippedRedocks ? 7770u : F.DepotAPid;
            }
            RouteBuilder.RouteBuildOutcome outcome = RouteBuilder.BuildRoute(
                analysis, tree, F.Inputs(5000.0), Game.Modes.SANDBOX);
            Assert.True(outcome.Route != null, $"rejected {outcome.RejectReason}");
            Route route = outcome.Route;
            Assert.Equal(100.0, route.CostManifest["Ore"], 6);

            // Catches the origin recording's window naming the ship as its target read as "this
            // recording is a depot's leg", which would let the endpoint search pick the ship.
            foreach (string id in new[] { "root", "transit1", "transit2", "transit3", "transit4", "transit5" })
                tree.Recordings[id].RecordedVesselGuid = "11111111111111111111111111111111";
            if (!dockedKeepsDepotIdentity)
                foreach (string id in new[] { "dockedB1", "dockedB2", "dockedA1", "dockedA2" })
                    tree.Recordings[id].RecordedVesselGuid = "11111111111111111111111111111111";
            Assert.Contains(RouteEndpointTransfer.CollectTransportIdentities(route,
                id => tree.Recordings.TryGetValue(id, out Recording r) ? r : null, out _,
                RouteAnalysisEngine.CollectFlippedWindowIds(tree)), t => t.Pid == 7770u);
            Assert.True(RouteBackingMission.TryComputeSelectionSpan(
                tree, route.ExcludedIntervalKeys, out double startUT, out double endUT));
            Assert.Equal(1900.0, startUT, 3);
            Assert.Equal(4000.0, endUT, 3);

            // No depot is drawn: what stays is the transport's own line from the last undock.
            var kept = new List<string>();
            var walk = new Stack<MissionCompositionNode>(
                MissionCompositionBuilder.Build(MissionStructureBuilder.Build(tree)));
            while (walk.Count > 0)
            {
                MissionCompositionNode node = walk.Pop();
                foreach (MissionCompositionNode child in node.Children) walk.Push(child);
                if (node.IsSelectable && !string.IsNullOrEmpty(node.HeadLegId)
                    && !route.ExcludedIntervalKeys.Contains(node.HeadLegId))
                    kept.Add(node.HeadLegId);
            }
            Assert.NotEmpty(kept);
            Assert.DoesNotContain(kept, k => k.StartsWith("depot"));

            // The saved route keeps its loop: the re-derivation adds nothing to it.
            Assert.Empty(RouteBackingMission.ComputeAutoExcludedNewIntervalKeys(tree, route));
        }

        private static Dictionary<string, ResourceAmount> OreMetal(double ore, double metal)
        {
            return F.R(("Ore", ore), ("Metal", metal));
        }

        private static RouteConnectionWindow OreMetalWindow(string id, double dockUT, double undockUT,
            uint pid, uint root, uint part, (double ore, double metal) transportAtDock,
            (double ore, double metal) transportAtUndock, (double ore, double metal) endpointAtDock,
            (double ore, double metal) endpointAtUndock)
        {
            return At(new RouteConnectionWindow
            {
                WindowId = id,
                DockUT = dockUT,
                UndockUT = undockUT,
                TransferTargetVesselPid = pid,
                TransferKind = RouteConnectionKind.DockingPort,
                DockTransportResources = OreMetal(transportAtDock.ore, transportAtDock.metal),
                UndockTransportResources = OreMetal(transportAtUndock.ore, transportAtUndock.metal),
                DockEndpointResources = OreMetal(endpointAtDock.ore, endpointAtDock.metal),
                UndockEndpointResources = OreMetal(endpointAtUndock.ore, endpointAtUndock.metal),
                EndpointAtDock = F.Depot(pid),
                TransferEndpointSituation = 4
            }, root, part);
        }

        private static RouteRunCargoManifest RunManifest(
            (double ore, double metal) start, (double ore, double metal) end, params uint[] scope)
        {
            return new RouteRunCargoManifest
            {
                TransportPartPersistentIds = new List<uint>(scope),
                StartTransportResources = OreMetal(start.ore, start.metal),
                EndTransportResources = OreMetal(end.ore, end.metal),
                EndCaptured = true
            };
        }

        // A start-docked (M1 proof) depot origin with complete run manifests:
        // the transport leaves depot B with Metal 50, gives it to station A
        // (9001), drills Ore 0 -> 50 in UT 520-580 from drills that make
        // 0.1 Ore/s (plausible 0.1 x 60 x 1.5 = 9: a catch-up burst), and gives
        // the Ore 50 to station C (9101).
        private static RecordingTree BuildBurstAfterFirstStopTree()
        {
            const uint transportPart = 5001;
            var tree = new RecordingTree { Id = "tree-trim", RootRecordingId = "root" };
            int order = 0;
            Recording Add(string id, string chain, int index, double start, double end)
            {
                Recording rec = F.Leg(id, order++, chain, index, start, end);
                tree.AddOrReplaceRecording(rec);
                return rec;
            }

            Recording root = Add("root", "C0", 0, 0.0, 400.0);
            root.RouteOriginProof = RouteBuilderTests.BoundDockedOriginProof(F.DepotBPid);
            root.RouteRunManifest = RunManifest((0.0, 50.0), (0.0, 50.0), transportPart);
            Recording dockedA = Add("dockedA", "C0", 1, 400.0, 500.0);
            dockedA.RouteRunManifest = RunManifest((0.0, 50.0), (0.0, 0.0), transportPart, 9003);
            dockedA.RouteConnectionWindows = new List<RouteConnectionWindow>
            {
                OreMetalWindow("w-a", 400.0, 500.0, F.DepotAPid, 9002, 9003,
                    (0.0, 50.0), (0.0, 0.0), (0.0, 0.0), (0.0, 50.0))
            };
            Recording transit = Add("transit", "C0", 2, 500.0, 600.0);
            transit.RouteRunManifest = RunManifest((0.0, 0.0), (50.0, 0.0), transportPart);
            transit.RouteHarvestWindows = new List<RouteHarvestWindow>
            {
                new RouteHarvestWindow
                {
                    WindowId = "drill",
                    StartUT = 520.0,
                    EndUT = 580.0,
                    StartTransportResources = OreMetal(0.0, 0.0),
                    EndTransportResources = OreMetal(50.0, 0.0),
                    PlausibleRates = new Dictionary<string, double> { ["Ore"] = 0.1 },
                    BodyName = "Mun",
                    SituationAtOpen = 1
                }
            };
            Add("depotA", "C2", 0, 500.0, 550.0);
            Recording dockedC = Add("dockedC", "C0", 3, 600.0, 700.0);
            dockedC.RouteRunManifest = RunManifest((50.0, 0.0), (0.0, 0.0), transportPart, 9103);
            dockedC.RouteConnectionWindows = new List<RouteConnectionWindow>
            {
                OreMetalWindow("w-c", 600.0, 700.0, 9101, 9102, 9103,
                    (50.0, 0.0), (0.0, 0.0), (0.0, 0.0), (50.0, 0.0))
            };
            Recording final = Add("final", "C0", 4, 700.0, 800.0);
            final.RouteRunManifest = RunManifest((0.0, 0.0), (0.0, 0.0), transportPart);
            Add("depotC", "C3", 0, 700.0, 750.0);

            Dock(tree, "dockA-bp", 400.0, "dockedA", "root");
            Undock(tree, "undockA-bp", 500.0, "dockedA", "transit", "depotA");
            Dock(tree, "dockC-bp", 600.0, "dockedC", "transit");
            Undock(tree, "undockC-bp", 700.0, "dockedC", "final", "depotC");
            return tree;
        }

        // catches (follow-up review of PR 3296): ore mined after the first stop
        // above the plausible rate (a catch-up burst) delivered free. The depot
        // pool is fixed at the first stop's dock, so the Ore was never in it; the
        // clamp covered only the plausible 9 and left the other 41 out of the
        // draw while station C still received the recorded 50: 41 Ore created
        // per run. The depot pays the remainder, as the single-stop D8 rule
        // charges a depot the delivery less the plausible harvest (owner ruling
        // HARVEST-ROUTE-PLAUSIBILITY-CAP: only a harvest origin has its delivery
        // cut), and the delivery stays what was flown.
        [Fact]
        public void Default_StartDockedDepotOrigin_HarvestBurstAfterFirstStop_DepotPaysTheExcess()
        {
            RecordingTree tree = BuildBurstAfterFirstStopTree();
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Diagnostic);

            Assert.True(analysis.IsEligible, $"got {analysis.Status} detail={analysis.RejectDetail}");
            Assert.False(analysis.IsMidTreeDockedOrigin);
            Assert.False(analysis.IsHarvestOrigin);
            Assert.Equal(2, analysis.Stops.Count);
            Assert.Equal(50.0, Amount(analysis.Stops[0].ResourceDeliveryManifest, "Metal"), 6);
            Assert.Equal(50.0, Amount(analysis.Stops[1].ResourceDeliveryManifest, "Ore"), 6);

            Assert.Equal(50.0, Amount(analysis.DefaultDepotDrawManifest, "Metal"), 6);
            Assert.Equal(41.0, Amount(analysis.DefaultDepotDrawManifest, "Ore"), 6);
            var deliveries = new List<Dictionary<string, double>>();
            var pickups = new List<Dictionary<string, double>>();
            foreach (RouteAnalysisStop stop in analysis.Stops)
            {
                deliveries.Add(stop.ResourceDeliveryManifest);
                pickups.Add(stop.ResourceLoadManifest);
            }
            var harvests = new List<Dictionary<string, double>>
            {
                null,
                new Dictionary<string, double> { ["Ore"] = 9.0 }
            };
            AssertConserved(analysis.DefaultDepotDrawManifest, deliveries, pickups, harvests, "Ore", "Metal");
            Assert.Contains(logLines, l => l.Contains("[Route]")
                && l.Contains("depot draw over stops") && l.Contains("fromPool=[Metal:50]")
                && l.Contains("uncovered=[Ore:41]") && l.Contains("draw=[Metal:50,Ore:41]"));

            RouteBuilder.RouteBuildOutcome outcome = RouteBuilder.BuildRoute(
                analysis, tree, F.Inputs(5000.0), Game.Modes.SANDBOX);
            Assert.True(outcome.Route != null, $"build rejected: {outcome.RejectReason}");
            Route route = outcome.Route;
            Assert.Equal(50.0, Delivered(route, "Ore"), 6);
            Assert.Equal(50.0, Delivered(route, "Metal"), 6);
            Assert.Equal(41.0, Amount(route.CostManifest, "Ore"), 6);
            Assert.Equal(50.0, Amount(route.CostManifest, "Metal"), 6);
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
