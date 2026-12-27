using System.Collections.Generic;
using Parsek;
using Parsek.Logistics;
using Xunit;
using F = Parsek.Tests.Logistics.RouteTrimTests;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// A route whose transport carries a converter (an ISRU refinery turning Ore
    /// into LiquidFuel on the way) pays for the INPUT the converter used (owner
    /// ruling 2026-12-19, card "Charge the converted input"; plan
    /// plan-routes-1-0-6.md T4.1a): the converter's output is credited as harvest,
    /// so before this rule the input it was made from was charged to no one and
    /// the converted cargo was delivered free every run. The input is charged to
    /// the route's source the way every other route cargo is (a depot origin, the
    /// start depot of a stop start); input mined on the same run pays for itself;
    /// a route with no source to charge (a harvest origin, a mining-site start)
    /// is refused when its converter used cargo that was not mined on the run.
    /// </summary>
    [Collection("Sequential")]
    public class RouteConverterInputChargeTests : System.IDisposable
    {
        private const uint TransportPart = 5001;
        private const uint StationCPid = 9101;

        private readonly List<string> logLines = new List<string>();

        public RouteConverterInputChargeTests()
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

        // ---------------------------------------------------------------
        // helpers
        // ---------------------------------------------------------------

        private static double Amount(Dictionary<string, double> manifest, string name)
        {
            return manifest != null && manifest.TryGetValue(name, out double v) ? v : 0.0;
        }

        private static Dictionary<string, ResourceAmount> Cargo(double ore, double fuel, double metal = 0.0)
        {
            return F.R(("Ore", ore), ("LiquidFuel", fuel), ("Metal", metal));
        }

        // The converted-input names the recorder captures
        // (RouteHarvestCapture.AddConverterInputNames): a refinery's Ore and
        // ElectricCharge; a drill's ElectricCharge; none for a fuel cell, whose only
        // output (ElectricCharge) is not route cargo.
        private static readonly List<string> RefineryInputs = new List<string> { "ElectricCharge", "Ore" };
        private static readonly List<string> DrillInputs = new List<string> { "ElectricCharge" };

        private static RouteHarvestWindow Converter(string id, double start, double end,
            Dictionary<string, ResourceAmount> before, Dictionary<string, ResourceAmount> after,
            Dictionary<string, double> rates, List<string> inputs)
        {
            return new RouteHarvestWindow
            {
                WindowId = id,
                StartUT = start,
                EndUT = end,
                StartTransportResources = before,
                EndTransportResources = after,
                PlausibleRates = rates,
                ConverterInputs = inputs != null ? new List<string>(inputs) : null,
                BodyName = "Mun",
                Latitude = 4.0,
                Longitude = 5.0,
                Altitude = 6.0,
                SituationAtOpen = 1
            };
        }

        // An ISRU refinery: Ore 100 -> 0, LiquidFuel 0 -> 50, at up to 1 LiquidFuel/s.
        private static RouteHarvestWindow Refinery(double start, double end,
            double fuelBefore = 0.0, double metal = 0.0)
        {
            return Converter("isru", start, end,
                Cargo(100.0, fuelBefore, metal), Cargo(0.0, fuelBefore + 50.0, metal),
                new Dictionary<string, double> { ["LiquidFuel"] = 1.0 }, RefineryInputs);
        }

        private static RouteRunCargoManifest RunManifest(
            Dictionary<string, ResourceAmount> start, Dictionary<string, ResourceAmount> end, params uint[] scope)
        {
            return new RouteRunCargoManifest
            {
                TransportPartPersistentIds = new List<uint>(scope),
                StartTransportResources = start,
                EndTransportResources = end,
                EndCaptured = true
            };
        }

        private static RouteConnectionWindow Window(string id, double dockUT, double undockUT,
            uint pid, uint root, uint part,
            Dictionary<string, ResourceAmount> transportAtDock, Dictionary<string, ResourceAmount> transportAtUndock,
            Dictionary<string, ResourceAmount> endpointAtDock, Dictionary<string, ResourceAmount> endpointAtUndock)
        {
            return new RouteConnectionWindow
            {
                WindowId = id,
                DockUT = dockUT,
                UndockUT = undockUT,
                TransferTargetVesselPid = pid,
                TransferKind = RouteConnectionKind.DockingPort,
                DockTransportResources = transportAtDock,
                UndockTransportResources = transportAtUndock,
                DockEndpointResources = endpointAtDock,
                UndockEndpointResources = endpointAtUndock,
                EndpointAtDock = F.Depot(pid),
                TransferEndpointSituation = 4,
                EndpointRootPartUId = root,
                TransportPartPersistentIds = new List<uint> { TransportPart },
                EndpointPartPersistentIds = new List<uint> { part }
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

        /// <summary>
        /// One stop: the transport starts at <paramref name="root"/>'s origin with
        /// <paramref name="startCargo"/>, its own converters run in
        /// <paramref name="windows"/> on the way, and it gives station C
        /// <paramref name="delivered"/> LiquidFuel (it arrives with
        /// <paramref name="arrival"/>).
        /// </summary>
        private static RecordingTree BuildOneStopTree(
            Dictionary<string, ResourceAmount> startCargo,
            Dictionary<string, ResourceAmount> arrival,
            Dictionary<string, ResourceAmount> afterDelivery,
            Dictionary<string, ResourceAmount> stationGets,
            bool startDockedDepot,
            params RouteHarvestWindow[] windows)
        {
            var tree = new RecordingTree { Id = "tree-trim", RootRecordingId = "root" };
            Recording root = F.Leg("root", 0, "C0", 0, 0.0, 400.0);
            if (startDockedDepot)
                root.RouteOriginProof = RouteBuilderTests.BoundDockedOriginProof(F.DepotBPid);
            root.RouteRunManifest = RunManifest(startCargo, arrival, TransportPart);
            root.RouteHarvestWindows = new List<RouteHarvestWindow>(windows);
            tree.AddOrReplaceRecording(root);

            Recording dockedC = F.Leg("dockedC", 1, "C0", 1, 400.0, 500.0);
            dockedC.RouteRunManifest = RunManifest(arrival, afterDelivery, TransportPart, 9103);
            var empty = new Dictionary<string, ResourceAmount>();
            foreach (KeyValuePair<string, ResourceAmount> kvp in stationGets)
                empty[kvp.Key] = new ResourceAmount { amount = 0.0, maxAmount = 1000.0 };
            dockedC.RouteConnectionWindows = new List<RouteConnectionWindow>
            {
                Window("w-c", 400.0, 500.0, StationCPid, 9102, 9103, arrival, afterDelivery, empty, stationGets)
            };
            tree.AddOrReplaceRecording(dockedC);

            Recording final = F.Leg("final", 2, "C0", 2, 500.0, 600.0);
            final.RouteRunManifest = RunManifest(afterDelivery, afterDelivery, TransportPart);
            tree.AddOrReplaceRecording(final);
            tree.AddOrReplaceRecording(F.Leg("depotC", 3, "C3", 0, 500.0, 550.0));

            Dock(tree, "dockC-bp", 400.0, "dockedC", "root");
            Undock(tree, "undockC-bp", 500.0, "dockedC", "final", "depotC");
            return tree;
        }

        private static Route Build(RecordingTree tree, RouteAnalysisResult analysis)
        {
            RouteBuilder.RouteBuildOutcome outcome = RouteBuilder.BuildRoute(
                analysis, tree, F.Inputs(5000.0), Game.Modes.SANDBOX);
            Assert.True(outcome.Route != null, $"build rejected: {outcome.RejectReason}");
            return outcome.Route;
        }

        // ---------------------------------------------------------------
        // the depot origin, one stop (the D8 debit)
        // ---------------------------------------------------------------

        // catches (review of the trim build, T4.1a): the transport leaves depot B
        // with Ore 100, its refinery turns it into LiquidFuel 50 on the way and
        // station C gets the LiquidFuel. The refinery's output is credited as
        // harvest, so the D8 debit (delivery less plausible harvest) was empty:
        // depot B paid nothing and LiquidFuel 50 appeared every run. The depot
        // pays the Ore the refinery used.
        [Fact]
        public void Default_StartDockedDepot_OneStop_RefineryOnTheWay_DepotPaysTheOre()
        {
            RecordingTree tree = BuildOneStopTree(
                startCargo: Cargo(100.0, 0.0), arrival: Cargo(0.0, 50.0),
                afterDelivery: Cargo(0.0, 0.0), stationGets: F.R(("LiquidFuel", 50.0)),
                startDockedDepot: true, Refinery(100.0, 200.0));

            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Diagnostic);
            Assert.True(analysis.IsEligible, $"got {analysis.Status} detail={analysis.RejectDetail}");
            Assert.False(analysis.IsHarvestOrigin);
            Assert.Equal(50.0, Amount(analysis.ResourceDeliveryManifest, "LiquidFuel"), 6);
            Assert.Equal(100.0, Amount(analysis.ConvertedInputManifest, "Ore"), 6);

            Route route = Build(tree, analysis);
            Assert.Equal(50.0, Amount(Assert.Single(route.Stops).DeliveryManifest, "LiquidFuel"), 6);
            Assert.Equal(100.0, Amount(route.CostManifest, "Ore"), 6);
            Assert.Equal(0.0, Amount(route.CostManifest, "LiquidFuel"), 6);
            Assert.Contains(logLines, l => l.Contains("[Route]")
                && l.Contains("costManifestChargedConvertedInput=[Ore:100]"));
        }

        // catches: the input charge reaching ore the same run mined. A drill
        // fills the tanks with Ore 100, the refinery turns it into LiquidFuel 50,
        // and the depot gave nothing: the route is paid for by its own mining.
        [Fact]
        public void Default_StartDockedDepot_OneStop_InputMinedOnTheRun_DepotPaysNothing()
        {
            RouteHarvestWindow drill = Converter("drill", 50.0, 100.0,
                Cargo(0.0, 0.0), Cargo(100.0, 0.0), new Dictionary<string, double> { ["Ore"] = 3.0 }, DrillInputs);
            RecordingTree tree = BuildOneStopTree(
                startCargo: Cargo(0.0, 0.0), arrival: Cargo(0.0, 50.0),
                afterDelivery: Cargo(0.0, 0.0), stationGets: F.R(("LiquidFuel", 50.0)),
                startDockedDepot: true, drill, Refinery(150.0, 250.0));

            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Diagnostic);
            Assert.True(analysis.IsEligible, $"got {analysis.Status} detail={analysis.RejectDetail}");

            Route route = Build(tree, analysis);
            Assert.Empty(route.CostManifest);
        }

        // catches: a converter that makes no route cargo (a fuel cell burning
        // LiquidFuel for ElectricCharge) being charged as a conversion. Its fuel
        // is the transport's own running cost, free like transit fuel: the depot
        // pays the delivery only.
        [Fact]
        public void Default_StartDockedDepot_OneStop_FuelCell_DepotPaysTheDeliveryOnly()
        {
            RouteHarvestWindow fuelCell = Converter("cell", 100.0, 200.0,
                F.R(("LiquidFuel", 100.0), ("ElectricCharge", 10.0)),
                F.R(("LiquidFuel", 80.0), ("ElectricCharge", 50.0)),
                new Dictionary<string, double>(), new List<string>());
            RecordingTree tree = BuildOneStopTree(
                startCargo: F.R(("LiquidFuel", 100.0)), arrival: F.R(("LiquidFuel", 80.0)),
                afterDelivery: F.R(("LiquidFuel", 0.0)), stationGets: F.R(("LiquidFuel", 80.0)),
                startDockedDepot: true, fuelCell);

            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Diagnostic);
            Assert.True(analysis.IsEligible, $"got {analysis.Status} detail={analysis.RejectDetail}");
            Assert.True(analysis.ConvertedInputManifest == null || analysis.ConvertedInputManifest.Count == 0);

            Route route = Build(tree, analysis);
            Assert.Single(route.CostManifest);
            Assert.Equal(80.0, Amount(route.CostManifest, "LiquidFuel"), 6);
        }

        // ---------------------------------------------------------------
        // the frame a harvest window misses at its edge
        // (ROUTE-REFINED-CARGO-FRAME-RESIDUE)
        // ---------------------------------------------------------------

        // One 0.02 s frame of the 1 LiquidFuel/s refinery, made before the window's
        // start manifest was read. The slack is 1 x 1.5 x 0.08 s x 2 edges = 0.24.
        private const double MissedFrameFuel = 0.02;

        // catches: a depot asked for the sliver of refined LiquidFuel no window saw.
        // The run starts with none, makes 50.02 and delivers it all; the window shows
        // 50. The debit kept LiquidFuel 0.02 beside the Ore, and the origin gate is all
        // or nothing, so a depot with ore and no fuel held the route for ever.
        [Fact]
        public void Default_StartDockedDepot_OneStop_WindowMissedOneFrame_DepotPaysOnlyTheOre()
        {
            const double made = 50.0 + MissedFrameFuel;
            RecordingTree tree = BuildOneStopTree(
                startCargo: Cargo(100.0, 0.0), arrival: Cargo(0.0, made),
                afterDelivery: Cargo(0.0, 0.0), stationGets: F.R(("LiquidFuel", made)),
                startDockedDepot: true, Refinery(100.0, 200.0, fuelBefore: MissedFrameFuel));

            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Diagnostic);
            Assert.True(analysis.IsEligible, $"got {analysis.Status} detail={analysis.RejectDetail}");

            Route route = Build(tree, analysis);
            Assert.Equal(made, Amount(Assert.Single(route.Stops).DeliveryManifest, "LiquidFuel"), 6);
            Assert.Equal(100.0, Amount(route.CostManifest, "Ore"), 6);
            Assert.False(route.CostManifest.ContainsKey("LiquidFuel"));
            Assert.True(RouteOriginCargoCheck.HasRequired(route.CostManifest,
                name => name == "Ore" ? 100.0 : 0.0, out string lacking, out _), "held for " + lacking);
            Assert.Contains(logLines, l => l.Contains("[Route]")
                && l.Contains("costManifestDroppedEdgeResidue=[LiquidFuel:"));
        }

        // The flight lane MINE-18 flies: a rover already on the ground docks to depot B,
        // loads Ore 75, refines some of it on the way and gives the fuel to station A. The
        // depot is a mid-tree origin with no fuel of its own: it pays the Ore used and
        // nothing else, and the ore carried home is not charged.
        [Fact]
        public void Default_MidTreeDepot_RefineryOnTheWay_DepotPaysOnlyTheOreUsed()
        {
            const double made = 1.5 + 0.001;
            Dictionary<string, ResourceAmount> loaded = Cargo(75.0, 0.0), refined = Cargo(67.5, made),
                emptied = Cargo(67.5, 0.0), nothing = Cargo(0.0, 0.0);
            RouteConnectionWindow load = Window("w-b", 1000.0, F.StartUndockUT, F.DepotBPid, 9202, 9203,
                nothing, loaded, Cargo(150.0, 0.0), Cargo(75.0, 0.0));
            RouteConnectionWindow deliver = Window("w-a", F.DeliveryDockUT, 3000.0, F.DepotAPid, 9002, 9003,
                refined, emptied, nothing, Cargo(0.0, made));
            RecordingTree tree = F.BuildKscShuttleTree(
                kscRoot: false, withStages: false, startWindow: load, deliveryWindow: deliver);
            tree.Recordings["root"].RouteRunManifest = RunManifest(nothing, nothing, TransportPart);
            tree.Recordings["dockedB"].RouteRunManifest = RunManifest(nothing, loaded, TransportPart, 9203);
            tree.Recordings["transit"].RouteRunManifest = RunManifest(loaded, refined, TransportPart);
            tree.Recordings["dockedA"].RouteRunManifest = RunManifest(refined, emptied, TransportPart, 9003);
            // One 0.02 s frame at 0.05 LiquidFuel/s ran before the window's start was read.
            tree.Recordings["transit"].RouteHarvestWindows = new List<RouteHarvestWindow>
            {
                Converter("isru", 1700.0, 1730.0, Cargo(74.995, 0.001), refined,
                    new Dictionary<string, double> { ["LiquidFuel"] = 0.05 }, RefineryInputs)
            };

            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Diagnostic);
            Assert.True(analysis.IsEligible, $"got {analysis.Status} detail={analysis.RejectDetail}");
            Assert.True(analysis.IsMidTreeDockedOrigin);
            Assert.False(analysis.IsHarvestOrigin);
            Assert.True(analysis.HarvestedManifest != null, "the gain check did not engage");

            Route route = Build(tree, analysis);
            Assert.Equal(made, Amount(Assert.Single(route.Stops).DeliveryManifest, "LiquidFuel"), 6);
            Assert.Equal(new[] { "Ore" }, new List<string>(route.CostManifest.Keys));
            Assert.Equal(7.495, Amount(route.CostManifest, "Ore"), 6);
        }

        // The other direction: fuel the depot really gave is more than a missed frame
        // and stays on its bill.
        [Fact]
        public void Default_StartDockedDepot_OneStop_DepotFuelBesideTheRefined_StaysCharged()
        {
            RecordingTree tree = BuildOneStopTree(
                startCargo: Cargo(100.0, 5.0), arrival: Cargo(0.0, 55.0),
                afterDelivery: Cargo(0.0, 0.0), stationGets: F.R(("LiquidFuel", 55.0)),
                startDockedDepot: true, Refinery(100.0, 200.0, fuelBefore: 5.0));

            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Diagnostic);
            Assert.True(analysis.IsEligible, $"got {analysis.Status} detail={analysis.RejectDetail}");

            Route route = Build(tree, analysis);
            Assert.Equal(100.0, Amount(route.CostManifest, "Ore"), 6);
            Assert.Equal(5.0, Amount(route.CostManifest, "LiquidFuel"), 6);
            Assert.DoesNotContain(logLines, l => l.Contains("costManifestDroppedEdgeResidue"));
        }

        // A small debit of a resource the run did not harvest is not a missed frame.
        [Fact]
        public void DropHarvestEdgeResidue_LooksOnlyAtHarvestedResources()
        {
            var cost = new Dictionary<string, double> { ["Metal"] = 0.01, ["LiquidFuel"] = 0.01 };
            RouteBuilder.DropHarvestEdgeResidue(cost, new RouteAnalysisResult
            {
                PlausibleHarvestedManifest = new Dictionary<string, double> { ["LiquidFuel"] = 50.0 },
                HarvestEdgeSlack = new Dictionary<string, double> { ["LiquidFuel"] = 0.24, ["Metal"] = 0.24 }
            }, System.Globalization.CultureInfo.InvariantCulture);
            Assert.Equal(new[] { "Metal" }, new List<string>(cost.Keys));
        }

        // ---------------------------------------------------------------
        // the depot origin, two stops (the Default depot draw)
        // ---------------------------------------------------------------

        // The transport leaves depot B with Metal 50 and Ore 100, gives the Metal
        // to station A (9001), refines the Ore into LiquidFuel 50 in UT 520-580
        // and gives the LiquidFuel to station C (9101).
        // missedFuel: what the refinery made before its window's start was read.
        private static RecordingTree BuildTwoStopRefineryTree(double missedFuel = 0.0)
        {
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
            root.RouteRunManifest = RunManifest(Cargo(100.0, 0.0, 50.0), Cargo(100.0, 0.0, 50.0), TransportPart);
            Recording dockedA = Add("dockedA", "C0", 1, 400.0, 500.0);
            dockedA.RouteRunManifest = RunManifest(Cargo(100.0, 0.0, 50.0), Cargo(100.0, 0.0, 0.0),
                TransportPart, 9003);
            dockedA.RouteConnectionWindows = new List<RouteConnectionWindow>
            {
                Window("w-a", 400.0, 500.0, F.DepotAPid, 9002, 9003,
                    Cargo(100.0, 0.0, 50.0), Cargo(100.0, 0.0, 0.0), Cargo(0.0, 0.0, 0.0), Cargo(0.0, 0.0, 50.0))
            };
            Recording transit = Add("transit", "C0", 2, 500.0, 600.0);
            transit.RouteRunManifest = RunManifest(Cargo(100.0, 0.0), Cargo(0.0, 50.0 + missedFuel), TransportPart);
            transit.RouteHarvestWindows = new List<RouteHarvestWindow> { Refinery(520.0, 580.0, missedFuel) };
            Add("depotA", "C2", 0, 500.0, 550.0);
            Recording dockedC = Add("dockedC", "C0", 3, 600.0, 700.0);
            dockedC.RouteRunManifest = RunManifest(Cargo(0.0, 50.0 + missedFuel), Cargo(0.0, 0.0), TransportPart, 9103);
            dockedC.RouteConnectionWindows = new List<RouteConnectionWindow>
            {
                Window("w-c", 600.0, 700.0, StationCPid, 9102, 9103,
                    Cargo(0.0, 50.0 + missedFuel), Cargo(0.0, 0.0), Cargo(0.0, 0.0), Cargo(0.0, 50.0 + missedFuel))
            };
            Recording final = Add("final", "C0", 4, 700.0, 800.0);
            final.RouteRunManifest = RunManifest(Cargo(0.0, 0.0), Cargo(0.0, 0.0), TransportPart);
            Add("depotC", "C3", 0, 700.0, 750.0);

            Dock(tree, "dockA-bp", 400.0, "dockedA", "root");
            Undock(tree, "undockA-bp", 500.0, "dockedA", "transit", "depotA");
            Dock(tree, "dockC-bp", 600.0, "dockedC", "transit");
            Undock(tree, "undockC-bp", 700.0, "dockedC", "final", "depotC");
            return tree;
        }

        // catches: the same free delivery on a depot route with two stops. The
        // depot pool is the cargo aboard at the first stop; the LiquidFuel made
        // after it is harvest, so the draw was Metal 50 alone and the Ore the
        // refinery used was never charged. The depot pays Metal 50 and Ore 100.
        [Fact]
        public void Default_StartDockedDepot_TwoStops_RefineryAfterFirstStop_DepotPaysTheOre()
        {
            RecordingTree tree = BuildTwoStopRefineryTree();
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Diagnostic);

            Assert.True(analysis.IsEligible, $"got {analysis.Status} detail={analysis.RejectDetail}");
            Assert.Equal(2, analysis.Stops.Count);
            Assert.Equal(50.0, Amount(analysis.Stops[0].ResourceDeliveryManifest, "Metal"), 6);
            Assert.Equal(50.0, Amount(analysis.Stops[1].ResourceDeliveryManifest, "LiquidFuel"), 6);
            Assert.Equal(50.0, Amount(analysis.DefaultDepotDrawManifest, "Metal"), 6);
            Assert.Equal(100.0, Amount(analysis.DefaultDepotDrawManifest, "Ore"), 6);
            Assert.Equal(0.0, Amount(analysis.DefaultDepotDrawManifest, "LiquidFuel"), 6);

            Route route = Build(tree, analysis);
            Assert.Equal(50.0, Amount(route.CostManifest, "Metal"), 6);
            Assert.Equal(100.0, Amount(route.CostManifest, "Ore"), 6);
            Assert.Equal(0.0, Amount(route.CostManifest, "LiquidFuel"), 6);
        }

        // catches: the missed frame charged on the two-stop path, where the depot pays
        // every delivered unit no harvest covered.
        [Fact]
        public void Default_StartDockedDepot_TwoStops_WindowMissedOneFrame_DepotPaysOnlyTheOre()
        {
            RecordingTree tree = BuildTwoStopRefineryTree(MissedFrameFuel);
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Diagnostic);
            Assert.True(analysis.IsEligible, $"got {analysis.Status} detail={analysis.RejectDetail}");
            Assert.Equal(MissedFrameFuel, Amount(analysis.DefaultDepotDrawManifest, "LiquidFuel"), 6);

            Route route = Build(tree, analysis);
            Assert.Equal(50.0, Amount(route.CostManifest, "Metal"), 6);
            Assert.Equal(100.0, Amount(route.CostManifest, "Ore"), 6);
            Assert.False(route.CostManifest.ContainsKey("LiquidFuel"));
        }

        // ---------------------------------------------------------------
        // a stop start (the start depot's draw)
        // ---------------------------------------------------------------

        // The KSC shuttle tree: the transport loads Ore 100 at depot B (w-b),
        // refines it into LiquidFuel 50 on the way and gives station A the
        // LiquidFuel (it keeps the Kerbin LiquidFuel 80 it launched with).
        private static RecordingTree BuildStopStartRefineryTree()
        {
            var loadAtB = new RouteConnectionWindow
            {
                WindowId = "w-b",
                DockUT = 1000.0,
                UndockUT = F.StartUndockUT,
                TransferTargetVesselPid = F.DepotBPid,
                TransferKind = RouteConnectionKind.DockingPort,
                DockTransportResources = F.R(("Ore", 0.0), ("LiquidFuel", 80.0)),
                UndockTransportResources = F.R(("Ore", 100.0), ("LiquidFuel", 80.0)),
                DockEndpointResources = F.R(("Ore", 100.0)),
                UndockEndpointResources = F.R(("Ore", 0.0)),
                EndpointAtDock = F.Depot(F.DepotBPid),
                TransferEndpointSituation = 4
            };
            var deliverAtA = new RouteConnectionWindow
            {
                WindowId = "w-a",
                DockUT = F.DeliveryDockUT,
                UndockUT = 3000.0,
                TransferTargetVesselPid = F.DepotAPid,
                TransferKind = RouteConnectionKind.DockingPort,
                DockTransportResources = F.R(("Ore", 0.0), ("LiquidFuel", 130.0)),
                UndockTransportResources = F.R(("Ore", 0.0), ("LiquidFuel", 80.0)),
                DockEndpointResources = F.R(("LiquidFuel", 0.0)),
                UndockEndpointResources = F.R(("LiquidFuel", 50.0)),
                EndpointAtDock = F.Depot(F.DepotAPid),
                TransferEndpointSituation = 4
            };
            RecordingTree tree = F.BuildKscShuttleTree(
                kscRoot: true, withStages: false, startWindow: loadAtB, deliveryWindow: deliverAtA);
            tree.Recordings["transit"].RouteHarvestWindows = new List<RouteHarvestWindow>
            {
                Converter("isru", 1700.0, 1800.0,
                    F.R(("Ore", 100.0), ("LiquidFuel", 80.0)), F.R(("Ore", 0.0), ("LiquidFuel", 130.0)),
                    new Dictionary<string, double> { ["LiquidFuel"] = 1.0 }, RefineryInputs)
            };
            return tree;
        }

        // catches: a stop start at the depot that loads Ore 100, whose refinery
        // turns it into the LiquidFuel 50 the next stop gets. The clamp covered
        // the LiquidFuel from the harvest and drew nothing from the start depot's
        // load, so the depot gave its Ore for nothing on every run. The start
        // depot pays the Ore the refinery used.
        [Fact]
        public void StopStart_RefineryOnTheWay_StartDepotPaysTheOre()
        {
            RecordingTree tree = BuildStopStartRefineryTree();
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(
                tree, RouteAnalysisLogMode.Diagnostic, F.StopAt("w-b"));

            Assert.True(analysis.IsEligible, $"got {analysis.Status} detail={analysis.RejectDetail} " +
                $"trim={analysis.TrimRefusalReason}");
            Assert.Equal(RouteStartKind.Stop, analysis.StartKind);
            Assert.Equal(50.0, Amount(Assert.Single(analysis.Stops).ResourceDeliveryManifest, "LiquidFuel"), 6);
            Assert.Equal(100.0, Amount(analysis.OriginDrawManifest, "Ore"), 6);
            Assert.Equal(0.0, Amount(analysis.OriginDrawManifest, "LiquidFuel"), 6);

            Route route = Build(tree, analysis);
            Assert.Equal(100.0, Amount(route.CostManifest, "Ore"), 6);
        }

        // ---------------------------------------------------------------
        // no source to charge: a harvest origin and a mining-site start
        // ---------------------------------------------------------------

        // A rover already on the Mun (no launch, no depot) with Ore 100 aboard
        // from an earlier flight refines it into LiquidFuel 50 and gives it to
        // station C.
        private static RecordingTree BuildRoverFromCargoAboardTree()
        {
            return BuildOneStopTree(
                startCargo: Cargo(100.0, 0.0), arrival: Cargo(0.0, 50.0),
                afterDelivery: Cargo(0.0, 0.0), stationGets: F.R(("LiquidFuel", 50.0)),
                startDockedDepot: false, Refinery(100.0, 200.0));
        }

        // catches: the harvest origin delivering refined cargo made from Ore
        // nobody mined: the LiquidFuel counted as harvest, so the rover's Ore,
        // never replaced, became LiquidFuel 50 every run with no source paying.
        // With no depot to charge the input, the flight is not a harvest route.
        [Fact]
        public void HarvestOrigin_RefineryFedFromCargoAboard_Refused()
        {
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(
                BuildRoverFromCargoAboardTree(), RouteAnalysisLogMode.Diagnostic);

            Assert.False(analysis.IsEligible);
            Assert.Equal(RouteAnalysisStatus.UndockedStartOrigin, analysis.Status);
            Assert.Contains(logLines, l => l.Contains("[Route]")
                && l.Contains("converted-input-not-harvested resource=Ore"));
        }

        // catches: the same rover's mining-site start (the loop starts when the
        // refinery switches on): its Ore was aboard before the start, so the
        // route would deliver LiquidFuel made from nothing every run.
        [Fact]
        public void MiningStart_RefineryFedFromCargoAboard_Refused()
        {
            RecordingTree tree = BuildRoverFromCargoAboardTree();
            var trim = new RouteTrimChoice { Start = new RouteStartChoice { Kind = RouteStartKind.Harvest } };
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(
                tree, RouteAnalysisLogMode.Diagnostic, trim);

            Assert.False(analysis.IsEligible);
            Assert.Equal(RouteAnalysisEngine.TrimRefusal.ConvertedInputNotMined, analysis.TrimRefusalReason);
            Assert.NotEqual(RouteTrimRefusals.UnknownSentence,
                RouteTrimRefusals.Sentence(RouteAnalysisEngine.TrimRefusal.ConvertedInputNotMined));
        }

        // A rover on the Mun with no depot: a drill powered by a fuel cell (both
        // BaseConverters, so one harvest window) mines Ore 500 while the fuel cell
        // burns LiquidFuel 10 and Oxidizer 12 for ElectricCharge, and station C
        // gets the Ore.
        private static RecordingTree BuildFuelCellDrillTree(bool startDockedDepot = false)
        {
            RouteHarvestWindow drillAndCell = Converter("drill+cell", 100.0, 200.0,
                F.R(("Ore", 0.0), ("LiquidFuel", 90.0), ("Oxidizer", 110.0)),
                F.R(("Ore", 500.0), ("LiquidFuel", 80.0), ("Oxidizer", 98.0)),
                new Dictionary<string, double> { ["Ore"] = 10.0, ["ElectricCharge"] = 1.0 }, DrillInputs);
            return BuildOneStopTree(
                startCargo: F.R(("Ore", 0.0), ("LiquidFuel", 90.0), ("Oxidizer", 110.0)),
                arrival: F.R(("Ore", 500.0), ("LiquidFuel", 80.0), ("Oxidizer", 98.0)),
                afterDelivery: F.R(("Ore", 0.0), ("LiquidFuel", 80.0), ("Oxidizer", 98.0)),
                stationGets: F.R(("Ore", 500.0)),
                startDockedDepot: startDockedDepot, drillAndCell);
        }

        // catches (review of T4.1a): a fuel cell running beside a drill opens the
        // same harvest window, and its LiquidFuel and Oxidizer were read as input
        // converted into the Ore, so a plain mining rover was refused as a harvest
        // origin ("converted-input-not-harvested resource=LiquidFuel").
        [Fact]
        public void HarvestOrigin_DrillPoweredByFuelCell_IsAHarvestRoute()
        {
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(
                BuildFuelCellDrillTree(), RouteAnalysisLogMode.Diagnostic);

            Assert.True(analysis.IsEligible, $"got {analysis.Status} detail={analysis.RejectDetail}");
            Assert.True(analysis.IsHarvestOrigin);
            Assert.Equal(500.0, Amount(analysis.ResourceDeliveryManifest, "Ore"), 6);
            Assert.True(analysis.ConvertedInputManifest == null || analysis.ConvertedInputManifest.Count == 0);
            Assert.DoesNotContain(logLines, l => l.Contains("converted-input-not-harvested"));
        }

        // catches: the same fuel cell refusing the rover's mining-site start
        // ("converted-input-not-mined").
        [Fact]
        public void MiningStart_DrillPoweredByFuelCell_NotRefusedForTheFuelCellsFuel()
        {
            var trim = new RouteTrimChoice { Start = new RouteStartChoice { Kind = RouteStartKind.Harvest } };
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(
                BuildFuelCellDrillTree(), RouteAnalysisLogMode.Diagnostic, trim);

            Assert.NotEqual(RouteAnalysisEngine.TrimRefusal.ConvertedInputNotMined, analysis.TrimRefusalReason);
            Assert.True(analysis.IsEligible, $"got {analysis.Status} detail={analysis.RejectDetail} " +
                $"trim={analysis.TrimRefusalReason}");
            Assert.Equal(RouteStartKind.Harvest, analysis.StartKind);
        }

        // catches: the depot twin of the fuel-cell drill: depot B was charged the
        // fuel cell's LiquidFuel 10 and Oxidizer 12 on every run as "converted
        // input", though the route delivers only Ore its own drill mined.
        [Fact]
        public void Default_StartDockedDepot_DrillPoweredByFuelCell_DepotPaysNoFuel()
        {
            RecordingTree tree = BuildFuelCellDrillTree(startDockedDepot: true);
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Diagnostic);
            Assert.True(analysis.IsEligible, $"got {analysis.Status} detail={analysis.RejectDetail}");
            Assert.True(analysis.ConvertedInputManifest == null || analysis.ConvertedInputManifest.Count == 0);

            Route route = Build(tree, analysis);
            Assert.Equal(0.0, Amount(route.CostManifest, "LiquidFuel"), 6);
            Assert.Equal(0.0, Amount(route.CostManifest, "Oxidizer"), 6);
        }

        // A refinery window recorded before the converter input list existed: its
        // inputs are unknown, so nothing is charged (the reading before the ruling)
        // and the analysis says so.
        [Fact]
        public void Default_StartDockedDepot_RefineryWindowWithoutInputList_ChargesNothingAndSaysSo()
        {
            RouteHarvestWindow legacy = Refinery(100.0, 200.0);
            legacy.ConverterInputs = null;
            RecordingTree tree = BuildOneStopTree(
                startCargo: Cargo(100.0, 0.0), arrival: Cargo(0.0, 50.0),
                afterDelivery: Cargo(0.0, 0.0), stationGets: F.R(("LiquidFuel", 50.0)),
                startDockedDepot: true, legacy);

            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Diagnostic);
            Assert.True(analysis.IsEligible, $"got {analysis.Status} detail={analysis.RejectDetail}");
            Assert.Equal(0.0, Amount(analysis.ConvertedInputManifest, "Ore"), 6);
            Assert.Contains(logLines, l => l.Contains("RouteAnalysis harvest:")
                && l.Contains("made route cargo with no converter input list"));

            Route route = Build(tree, analysis);
            Assert.Equal(0.0, Amount(route.CostManifest, "Ore"), 6);
        }

        // ---------------------------------------------------------------
        // the per-window input (pure)
        // ---------------------------------------------------------------

        // catches: the input a converter used read wrong: it is what a window
        // that made route cargo ended with less of (ElectricCharge never counts),
        // scaled to the window's plausible share of its output (a catch-up burst
        // whose output is not credited does not charge its input either).
        [Fact]
        public void ComputeWindowConvertedInputs_ReadsLossesOfAProducingWindow()
        {
            RouteHarvestWindow refinery = Converter("isru", 0.0, 100.0,
                F.R(("Ore", 100.0), ("LiquidFuel", 0.0), ("ElectricCharge", 50.0)),
                F.R(("Ore", 0.0), ("LiquidFuel", 50.0), ("ElectricCharge", 10.0)),
                new Dictionary<string, double> { ["LiquidFuel"] = 1.0 }, RefineryInputs);
            Dictionary<string, double> witnessed = RouteHarvestCapture.ComputeWindowConvertedInputs(refinery, plausible: false);
            Assert.Single(witnessed);
            Assert.Equal(100.0, witnessed["Ore"], 6);
            Assert.Equal(100.0, RouteHarvestCapture.ComputeWindowConvertedInputs(refinery, plausible: true)["Ore"], 6);

            // A burst: 10 s at 1 LiquidFuel/s is plausibly 15 of the 50 made.
            RouteHarvestWindow burst = Converter("isru", 0.0, 10.0,
                F.R(("Ore", 100.0), ("LiquidFuel", 0.0)), F.R(("Ore", 0.0), ("LiquidFuel", 50.0)),
                new Dictionary<string, double> { ["LiquidFuel"] = 1.0 }, RefineryInputs);
            Assert.Equal(100.0, RouteHarvestCapture.ComputeWindowConvertedInputs(burst, plausible: false)["Ore"], 6);
            Assert.Equal(30.0, RouteHarvestCapture.ComputeWindowConvertedInputs(burst, plausible: true)["Ore"], 6);

            // A fuel cell makes only ElectricCharge: nothing is converted into cargo.
            RouteHarvestWindow fuelCell = Converter("cell", 0.0, 100.0,
                F.R(("LiquidFuel", 100.0), ("ElectricCharge", 10.0)),
                F.R(("LiquidFuel", 80.0), ("ElectricCharge", 50.0)), null, new List<string>());
            Assert.Empty(RouteHarvestCapture.ComputeWindowConvertedInputs(fuelCell, plausible: false));

            // A drill beside a fuel cell: the window made Ore, but only the drill's
            // input (ElectricCharge) is a converter input, so the fuel cell's
            // LiquidFuel and Oxidizer are not converted into the Ore.
            RouteHarvestWindow drillAndCell = Converter("drill+cell", 0.0, 100.0,
                F.R(("Ore", 0.0), ("LiquidFuel", 90.0), ("Oxidizer", 110.0)),
                F.R(("Ore", 500.0), ("LiquidFuel", 80.0), ("Oxidizer", 98.0)),
                new Dictionary<string, double> { ["Ore"] = 10.0, ["ElectricCharge"] = 1.0 }, DrillInputs);
            Assert.Empty(RouteHarvestCapture.ComputeWindowConvertedInputs(drillAndCell, plausible: false));
            Assert.False(RouteHarvestCapture.IsConvertedInputUnknown(drillAndCell));

            // A window recorded before the input list existed charges nothing and says so.
            RouteHarvestWindow legacy = Converter("isru", 0.0, 100.0,
                F.R(("Ore", 100.0), ("LiquidFuel", 0.0)), F.R(("Ore", 0.0), ("LiquidFuel", 50.0)),
                new Dictionary<string, double> { ["LiquidFuel"] = 1.0 }, null);
            Assert.Empty(RouteHarvestCapture.ComputeWindowConvertedInputs(legacy, plausible: false));
            Assert.True(RouteHarvestCapture.IsConvertedInputUnknown(legacy));

            // An open window has no end yet.
            refinery.EndTransportResources = null;
            Assert.Empty(RouteHarvestCapture.ComputeWindowConvertedInputs(refinery, plausible: false));
        }
    }
}
