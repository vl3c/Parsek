using System;
using System.Collections.Generic;
using System.Linq;
using Parsek;
using Parsek.Logistics;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// The mining-site start of plan-route-loop-start-choice.md (Step C): the
    /// contributing-window closure (C8 to C12), T across the pieces of an
    /// optimizer-cut tree, the harvest-origin build from a KSC-rooted tree, the
    /// span floor (codec, member clip, auto-exclude), the Trim window's Mining
    /// row and the seam's <c>start=mining</c>.
    /// </summary>
    [Collection("Sequential")]
    public class RouteHarvestStartTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public RouteHarvestStartTests()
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

        // -----------------------------------------------------------------
        // Fixture: a KSC launch that lands on the Mun and mines, then flies to
        // depot A and delivers.
        //
        // root [0..1000] launches from the pad (a fuel cell window at ascent,
        // 100..200, makes only ElectricCharge); xfer [800..60000] is a transfer
        // stage left in orbit; mine [1000..2500] continues root's chain (the
        // landing, the mining and the flight to the depot); dockedA [2500..3000]
        // delivers at depot A (pid 9001); undock@3000: survivor [3000..3600]
        // continues, depotA [3000..3300] peels.
        // -----------------------------------------------------------------

        private const double DockUT = 2500.0;
        private const uint DepotPid = 9001;

        private static Dictionary<string, ResourceAmount> R(params (string name, double amount)[] entries)
        {
            var d = new Dictionary<string, ResourceAmount>();
            foreach (var e in entries)
                d[e.name] = new ResourceAmount { amount = e.amount, maxAmount = 1000.0 };
            return d;
        }

        private static RouteHarvestWindow HW(string id, double start, double end,
            Dictionary<string, ResourceAmount> before, Dictionary<string, ResourceAmount> after,
            Dictionary<string, double> rates = null)
        {
            return new RouteHarvestWindow
            {
                WindowId = id,
                StartUT = start,
                EndUT = end,
                StartTransportResources = before,
                EndTransportResources = after,
                BodyName = "Mun",
                Latitude = 4.0,
                Longitude = 5.0,
                Altitude = 6.0,
                SituationAtOpen = 1,
                PlausibleRates = rates
            };
        }

        private static RouteHarvestWindow FuelCell()
        {
            return HW("h-cell", 100.0, 200.0,
                R(("LiquidFuel", 100.0), ("Oxidizer", 120.0), ("ElectricCharge", 10.0)),
                R(("LiquidFuel", 90.0), ("Oxidizer", 108.0), ("ElectricCharge", 50.0)));
        }

        // A drill: Ore 0 -> 60, ElectricCharge drawn.
        private static RouteHarvestWindow Drill(double start = 1200.0, double end = 1800.0,
            double oreFrom = 0.0, double oreTo = 60.0)
        {
            return HW("h-drill", start, end,
                R(("Ore", oreFrom), ("ElectricCharge", 50.0)),
                R(("Ore", oreTo), ("ElectricCharge", 20.0)));
        }

        // A refinery: Ore 60 -> 20, LiquidFuel 80 -> 120.
        private static RouteHarvestWindow Refinery(double start = 1900.0, double end = 2100.0)
        {
            return HW("h-refine", start, end,
                R(("Ore", 60.0), ("LiquidFuel", 80.0), ("ElectricCharge", 50.0)),
                R(("Ore", 20.0), ("LiquidFuel", 120.0), ("ElectricCharge", 10.0)));
        }

        private static RouteConnectionWindow Delivery(
            (string name, double dock, double undock)[] cargo)
        {
            var dockT = new Dictionary<string, ResourceAmount>();
            var undockT = new Dictionary<string, ResourceAmount>();
            var dockE = new Dictionary<string, ResourceAmount>();
            var undockE = new Dictionary<string, ResourceAmount>();
            foreach (var c in cargo)
            {
                dockT[c.name] = new ResourceAmount { amount = c.dock, maxAmount = 1000.0 };
                undockT[c.name] = new ResourceAmount { amount = c.undock, maxAmount = 1000.0 };
                dockE[c.name] = new ResourceAmount { amount = 0.0, maxAmount = 1000.0 };
                undockE[c.name] = new ResourceAmount { amount = c.dock - c.undock, maxAmount = 1000.0 };
            }
            return new RouteConnectionWindow
            {
                WindowId = "w-a",
                DockUT = DockUT,
                UndockUT = 3000.0,
                TransferTargetVesselPid = DepotPid,
                TransferKind = RouteConnectionKind.DockingPort,
                DockTransportResources = dockT,
                UndockTransportResources = undockT,
                DockEndpointResources = dockE,
                UndockEndpointResources = undockE,
                EndpointAtDock = RouteTrimTests.Depot(DepotPid),
                TransferEndpointSituation = 4
            };
        }

        // Delivers Ore 30 (60 -> 30) and LiquidFuel 50 (80 -> 30).
        private static RouteConnectionWindow OreAndFuel()
        {
            return Delivery(new[] { ("Ore", 60.0, 30.0), ("LiquidFuel", 80.0, 30.0) });
        }

        /// <summary>The mining tree of a drill that made 60 Ore, delivering 30 of it and 50 of
        /// the launch LiquidFuel at depot A.</summary>
        internal static RecordingTree BuildMinedDeliveryTree()
            => BuildMiningTree(OreAndFuel(), new List<RouteHarvestWindow> { Drill() });

        /// <summary>
        /// Builds the mining tree. <paramref name="cutAtUT"/> &gt; 0 cuts the mine leg
        /// into two chain pieces there (the optimizer shape: no run manifest on
        /// either half, each harvest window on the half its StartUT falls in).
        /// </summary>
        private static RecordingTree BuildMiningTree(
            RouteConnectionWindow delivery,
            List<RouteHarvestWindow> mineWindows,
            List<RouteHarvestWindow> rootWindows = null,
            double cutAtUT = -1.0)
        {
            Recording root = RouteTrimTests.Leg("root", 0, "C0", 0, 0.0, 1000.0);
            root.StartBodyName = "Kerbin";
            root.LaunchSiteName = "LaunchPad";
            root.RouteHarvestWindows = rootWindows;

            var tree = new RecordingTree { Id = "tree-trim", RootRecordingId = "root" };
            tree.AddOrReplaceRecording(root);
            string arrivingLeg;
            if (cutAtUT > 0.0)
            {
                Recording mineA = RouteTrimTests.Leg("mineA", 1, "C0", 1, 1000.0, cutAtUT);
                Recording mineB = RouteTrimTests.Leg("mineB", 2, "C0", 2, cutAtUT, DockUT);
                mineA.RouteHarvestWindows = new List<RouteHarvestWindow>();
                mineB.RouteHarvestWindows = new List<RouteHarvestWindow>();
                foreach (RouteHarvestWindow w in mineWindows ?? new List<RouteHarvestWindow>())
                    (w.StartUT < cutAtUT ? mineA : mineB).RouteHarvestWindows.Add(w);
                tree.AddOrReplaceRecording(mineA);
                tree.AddOrReplaceRecording(mineB);
                arrivingLeg = "mineB";
            }
            else
            {
                Recording mine = RouteTrimTests.Leg("mine", 1, "C0", 1, 1000.0, DockUT);
                mine.RouteHarvestWindows = mineWindows;
                tree.AddOrReplaceRecording(mine);
                arrivingLeg = "mine";
            }

            Recording dockedA = RouteTrimTests.Leg("dockedA", 4, "C0", 9, DockUT, 3000.0);
            dockedA.RouteConnectionWindows = new List<RouteConnectionWindow> { delivery };
            tree.AddOrReplaceRecording(dockedA);
            tree.AddOrReplaceRecording(RouteTrimTests.Leg("survivor", 5, "C0", 10, 3000.0, 3600.0));
            tree.AddOrReplaceRecording(RouteTrimTests.Leg("depotA", 6, "C2", 0, 3000.0, 3300.0));
            tree.AddOrReplaceRecording(RouteTrimTests.Leg("xfer", 8, "C4", 0, 800.0, 60000.0));

            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "xfer-bp",
                Type = BranchPointType.JointBreak,
                UT = 800.0,
                SplitCause = "DECOUPLE",
                ParentRecordingIds = new List<string> { "root" },
                ChildRecordingIds = new List<string> { "xfer" }
            });
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "dockA-bp",
                Type = BranchPointType.Dock,
                UT = DockUT,
                ParentRecordingIds = new List<string> { arrivingLeg },
                ChildRecordingIds = new List<string> { "dockedA" }
            });
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "undockA-bp",
                Type = BranchPointType.Undock,
                UT = 3000.0,
                SplitCause = "UNDOCK",
                ParentRecordingIds = new List<string> { "dockedA" },
                ChildRecordingIds = new List<string> { "survivor", "depotA" }
            });
            return tree;
        }

        private static RouteTrimChoice Mining()
        {
            return new RouteTrimChoice { Start = new RouteStartChoice { Kind = RouteStartKind.Harvest } };
        }

        private static RouteAnalysisResult AnalyzeMining(RecordingTree tree)
        {
            return RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Diagnostic, Mining());
        }

        // -----------------------------------------------------------------
        // The closure (C8 to C12)
        // -----------------------------------------------------------------

        // catches (C8, C12): a single drill whose Ore is delivered raw not setting T,
        // the Kerbin LiquidFuel aboard being delivered, or the result not being a
        // harvest-origin route.
        [Fact]
        public void Analyze_SingleDrill_OreDeliveredRaw_StartsAtTheDrill()
        {
            RecordingTree tree = BuildMiningTree(OreAndFuel(), new List<RouteHarvestWindow> { Drill() });

            RouteAnalysisResult result = AnalyzeMining(tree);

            Assert.True(result.IsEligible, $"got {result.Status} {result.TrimRefusalReason}");
            Assert.Equal(RouteStartKind.Harvest, result.StartKind);
            Assert.Equal(1200.0, result.HarvestStartUT);
            Assert.True(result.IsHarvestOrigin);
            Assert.False(result.IsMidTreeDockedOrigin);
            Assert.Equal("h-drill", result.FirstHarvestWindow.WindowId);
            RouteAnalysisStop stop = Assert.Single(result.Stops);
            Assert.Single(stop.ResourceDeliveryManifest);
            Assert.Equal(30.0, stop.ResourceDeliveryManifest["Ore"], 6);
            Assert.Equal(60.0, result.PlausibleHarvestedManifest["Ore"], 6);
            Assert.Empty(result.HarvestCaps);
            Assert.Contains(logLines, l => l.Contains("[Route]")
                && l.Contains("RouteAnalysis trim eligible harvestStart window=h-drill")
                && l.Contains("spanStartUT=1200") && l.Contains("needed=[LiquidFuel,Ore]"));
        }

        // catches (C9): a drill and a refinery on one vessel, both delivered, not
        // starting at the drill, or the refinery's LiquidFuel not delivered.
        [Fact]
        public void Analyze_MinerAndRefinerOnOneVessel_StartsAtTheFirst()
        {
            RouteConnectionWindow delivery = Delivery(new[] { ("Ore", 20.0, 0.0), ("LiquidFuel", 120.0, 80.0) });
            RecordingTree tree = BuildMiningTree(delivery,
                new List<RouteHarvestWindow> { Drill(), Refinery() });

            RouteAnalysisResult result = AnalyzeMining(tree);

            Assert.True(result.IsEligible, $"got {result.Status} {result.TrimRefusalReason}");
            Assert.Equal(1200.0, result.HarvestStartUT);
            RouteAnalysisStop stop = Assert.Single(result.Stops);
            Assert.Equal(20.0, stop.ResourceDeliveryManifest["Ore"], 6);
            Assert.Equal(40.0, stop.ResourceDeliveryManifest["LiquidFuel"], 6);
        }

        // catches (C10): a converter fed from ore mined earlier not pulling the drill
        // into the closure - only LiquidFuel is delivered, so only the input chain
        // reaches the drill.
        [Fact]
        public void Analyze_ConverterFedFromEarlierOre_DrillPulledIn()
        {
            RouteConnectionWindow delivery = Delivery(new[] { ("LiquidFuel", 120.0, 80.0) });
            RecordingTree tree = BuildMiningTree(delivery,
                new List<RouteHarvestWindow> { Drill(1100.0, 1500.0), Refinery() });

            RouteAnalysisResult result = AnalyzeMining(tree);

            Assert.True(result.IsEligible, $"got {result.Status} {result.TrimRefusalReason}");
            Assert.Equal(1100.0, result.HarvestStartUT);
            Assert.Equal(40.0, Assert.Single(result.Stops).ResourceDeliveryManifest["LiquidFuel"], 6);
        }

        // catches (C11): a fuel cell at ascent (it makes only ElectricCharge and burns
        // LiquidFuel) moving T to the launch, even though LiquidFuel is delivered.
        [Fact]
        public void Analyze_FuelCellAtAscent_DoesNotMoveTheStart()
        {
            RecordingTree tree = BuildMiningTree(OreAndFuel(),
                new List<RouteHarvestWindow> { Drill() },
                rootWindows: new List<RouteHarvestWindow> { FuelCell() });

            RouteAnalysisResult result = AnalyzeMining(tree);

            Assert.True(result.IsEligible, $"got {result.Status} {result.TrimRefusalReason}");
            Assert.Equal(1200.0, result.HarvestStartUT);
        }

        // catches: the pure closure treating ElectricCharge as needed (a drill's
        // draw would then pull a fuel cell in), crediting a cheat window, or a
        // window opened while docked.
        [Fact]
        public void Closure_IgnoresElectricChargeCheatAndDockedWindows()
        {
            RouteHarvestWindow cheat = Drill(1000.0, 1100.0);
            cheat.FreeInputsCheat = true;
            RouteHarvestWindow docked = Drill(2600.0, 2700.0);
            var kept = new List<RouteConnectionWindow> { new RouteConnectionWindow { DockUT = 2550.0, UndockUT = 2800.0 } };

            RouteAnalysisEngine.HarvestStartClosure closure = RouteAnalysisEngine.ComputeHarvestStartClosure(
                new List<RouteHarvestWindow> { FuelCell(), cheat, Drill(), docked },
                new[] { "Ore", "ElectricCharge" }, kept, 3000.0);

            Assert.Equal(1200.0, closure.StartUT);
            Assert.Single(closure.Contributing);
            Assert.DoesNotContain("ElectricCharge", closure.Needed);
            Assert.Equal(1, closure.FreeInputsCheatSkipped);
            Assert.Equal(1, closure.OpenedWhileDockedSkipped);
        }

        // catches: a mining start offered when nothing mined is delivered.
        [Fact]
        public void Analyze_MinedResourceNotDelivered_Refused()
        {
            RouteConnectionWindow delivery = Delivery(new[] { ("LiquidFuel", 80.0, 30.0) });
            RecordingTree tree = BuildMiningTree(delivery, new List<RouteHarvestWindow> { Drill() });

            RouteAnalysisResult result = AnalyzeMining(tree);

            Assert.False(result.IsEligible);
            Assert.Equal(RouteAnalysisEngine.TrimRefusal.NoContributingHarvest, result.TrimRefusalReason);
        }

        // catches: the plausibility bound not capping the mined credit, or the cap not
        // being reported (the drill could make at most 1 Ore/s over 30 s).
        [Fact]
        public void Analyze_ImplausibleBurst_CappedAndReported()
        {
            RouteHarvestWindow burst = Drill(1200.0, 1230.0);
            burst.PlausibleRates = new Dictionary<string, double> { { "Ore", 0.5 } };
            RecordingTree tree = BuildMiningTree(OreAndFuel(), new List<RouteHarvestWindow> { burst });

            RouteAnalysisResult result = AnalyzeMining(tree);

            Assert.True(result.IsEligible, $"got {result.Status} {result.TrimRefusalReason}");
            double cap = RouteHarvestCapture.ComputePlausibleLimit(burst.PlausibleRates, "Ore", 30.0);
            Assert.True(cap < 30.0);
            Assert.Equal(cap, Assert.Single(result.Stops).ResourceDeliveryManifest["Ore"], 6);
            HarvestCapEntry entry = Assert.Single(result.HarvestCaps);
            Assert.Equal("Ore", entry.Resource);
            Assert.Equal(30.0, entry.Recorded, 6);
        }

        // catches: T on a cut tree reading only one chain piece, or needing a run
        // manifest the cut pieces do not carry; the second piece's later window
        // still adds to the pool.
        [Fact]
        public void Analyze_CutTree_StartIsTheEarliestWindowAcrossPieces()
        {
            RouteConnectionWindow delivery = Delivery(new[] { ("Ore", 80.0, 0.0) });
            RecordingTree tree = BuildMiningTree(delivery,
                new List<RouteHarvestWindow> { Drill(1200.0, 1500.0, 0.0, 40.0), Drill(1800.0, 2000.0, 40.0, 80.0) },
                cutAtUT: 1700.0);
            Assert.Null(tree.Recordings["mineA"].RouteRunManifest);

            RouteAnalysisResult result = AnalyzeMining(tree);

            Assert.True(result.IsEligible, $"got {result.Status} {result.TrimRefusalReason}");
            Assert.Equal(1200.0, result.HarvestStartUT);
            Assert.Equal(80.0, Assert.Single(result.Stops).ResourceDeliveryManifest["Ore"], 6);

            RecordingTree secondOnly = BuildMiningTree(Delivery(new[] { ("Ore", 40.0, 0.0) }),
                new List<RouteHarvestWindow> { Drill(1800.0, 2000.0, 0.0, 40.0) }, cutAtUT: 1700.0);
            Assert.Equal(1800.0, AnalyzeMining(secondOnly).HarvestStartUT);
        }

        // catches: a D5 bridged gain across a chain seam not being credited when both
        // pieces carry a same-scope run manifest and a window is open at the seam.
        [Fact]
        public void Analyze_BridgedSeam_GainCredited()
        {
            RouteHarvestWindow first = Drill(1200.0, 1700.0, 0.0, 30.0);
            first.ClosedAtRecordingStop = true;
            RouteHarvestWindow second = Drill(1710.0, 2000.0, 40.0, 70.0);
            second.OpenedAtRecordingStart = true;
            RecordingTree tree = BuildMiningTree(Delivery(new[] { ("Ore", 70.0, 0.0) }),
                new List<RouteHarvestWindow> { first, second }, cutAtUT: 1705.0);
            tree.Recordings["mineA"].RouteRunManifest = new RouteRunCargoManifest
            {
                TransportPartPersistentIds = new List<uint> { 1, 2 },
                EndTransportResources = R(("Ore", 30.0)),
                EndCaptured = true
            };
            tree.Recordings["mineB"].RouteRunManifest = new RouteRunCargoManifest
            {
                TransportPartPersistentIds = new List<uint> { 1, 2 },
                StartTransportResources = R(("Ore", 40.0))
            };

            RouteAnalysisResult result = AnalyzeMining(tree);

            Assert.True(result.IsEligible, $"got {result.Status} {result.TrimRefusalReason}");
            Assert.Equal(70.0, Assert.Single(result.Stops).ResourceDeliveryManifest["Ore"], 6);
            Assert.Contains(logLines, l => l.Contains("RouteAnalysis trim eligible harvestStart") && l.Contains("bridges=1"));
        }

        // The ship mines, the player flies another ship far away for a while and comes back (a
        // switch continuation leg), the ship mines on and delivers: the start at the mine counts
        // what the drill made meanwhile, as the start at the launch does.
        // catches: the mining start bridging chain seams only, which cut the delivery to the two
        // stretches the player watched (60 of 70).
        [Theory]
        [InlineData(true, false, 70.0)]   // the earlier leg's tanks were read at its end
        [InlineData(false, false, 60.0)]  // they were not: nothing says what was made, nothing is added
        [InlineData(true, true, 60.0)]    // the gap lies inside a dock of the flight
        public void Analyze_FlewAnotherShipWhileMining_CountsWhatWasMadeMeanwhile(
            bool endRead, bool docked, double delivered)
        {
            RecordingTree tree = BuildAwayTree(oreAtReturn: 40.0, rate: 1.0);
            tree.Recordings["mineA"].RouteRunManifest.EndCaptured = endRead;
            if (!endRead)
                tree.Recordings["mineA"].RouteRunManifest.EndTransportResources = null;
            if (docked)
            {
                RouteConnectionWindow nothingMoved = Delivery(new[] { ("Ore", 30.0, 30.0) });
                nothingMoved.WindowId = "w-mine";
                nothingMoved.DockUT = 1690.0;
                nothingMoved.UndockUT = 1720.0;
                tree.Recordings["mineA"].RouteConnectionWindows = new List<RouteConnectionWindow> { nothingMoved };
            }

            RouteAnalysisResult result = AnalyzeMining(tree);

            Assert.True(result.IsEligible, $"got {result.Status} {result.TrimRefusalReason}");
            Assert.Equal(1200.0, result.HarvestStartUT);
            Assert.Equal(delivered, Assert.Single(result.Stops).ResourceDeliveryManifest["Ore"], 6);
            Assert.Contains(logLines, l => l.Contains("RouteAnalysis trim eligible harvestStart")
                && l.Contains(delivered > 60.0 ? "bridges=1" : "bridges=0"));
        }

        // Stock lets the drill catch up in the first frames after the ship loads, so what it made
        // meanwhile can land inside the window that opens at the return; never more than the
        // drill's rate over the time away.
        // catches: the catch-up cut off by that window's own rate limit.
        [Theory]
        [InlineData(1.0, 70.0)]    // all of it fits the rate over the 20 s away
        [InlineData(0.2, 66.0)]    // 30 before, then 0.2/s x 1.5: 30 in the window's 100 s, 6 in the 20 s away
        public void Analyze_FlewAnotherShipWhileMining_CatchUpAfterTheReturn(double rate, double delivered)
        {
            RecordingTree tree = BuildAwayTree(oreAtReturn: 30.0, rate: rate, secondEnd: 1820.0);

            RouteAnalysisResult result = AnalyzeMining(tree);

            Assert.True(result.IsEligible, $"got {result.Status} {result.TrimRefusalReason}");
            Assert.Equal(delivered, Assert.Single(result.Stops).ResourceDeliveryManifest["Ore"], 6);
        }

        // catches: the seconds between two windows of ONE recording lost at a mining start (the
        // player looked at a ship near by, or went back to a save, while the drill ran).
        [Theory]
        [InlineData(true, 70.0)]
        [InlineData(false, 60.0)]  // the second window opened by itself: the drill stood still
        public void Analyze_TwoWindowsOfOneRecording_TheSecondsBetweenCount(bool resumed, double delivered)
        {
            RouteHarvestWindow first = Drill(1200.0, 1700.0, 0.0, 30.0);
            first.ClosedAtRecordingStop = true;
            RouteHarvestWindow second = Drill(1710.0, 2000.0, 40.0, 70.0);
            second.OpenedAtRecordingStart = resumed;
            RecordingTree tree = BuildMiningTree(Delivery(new[] { ("Ore", 70.0, 0.0) }),
                new List<RouteHarvestWindow> { first, second });

            RouteAnalysisResult result = AnalyzeMining(tree);

            Assert.True(result.IsEligible, $"got {result.Status} {result.TrimRefusalReason}");
            Assert.Equal(delivered, Assert.Single(result.Stops).ResourceDeliveryManifest["Ore"], 6);
        }

        // mineA 1000-1700 drills 0 -> 30, the player is away until 1720, mineB drills on to 70.
        private static RecordingTree BuildAwayTree(double oreAtReturn, double rate, double secondEnd = 2000.0)
        {
            var rates = new Dictionary<string, double> { ["Ore"] = rate };
            RouteHarvestWindow first = Drill(1200.0, 1700.0, 0.0, 30.0);
            first.ClosedAtRecordingStop = true;
            first.PlausibleRates = rates;
            RouteHarvestWindow second = Drill(1720.0, secondEnd, oreAtReturn, 70.0);
            second.OpenedAtRecordingStart = true;
            second.PlausibleRates = rates;
            RecordingTree tree = BuildMiningTree(Delivery(new[] { ("Ore", 70.0, 0.0) }),
                new List<RouteHarvestWindow> { first, second }, cutAtUT: 1700.0);
            Recording mineA = tree.Recordings["mineA"];
            Recording mineB = tree.Recordings["mineB"];
            // A leg flown after a switch is a chain of its own.
            mineB.ChainId = "C-away";
            mineB.ChainIndex = 0;
            tree.Recordings["dockedA"].ChainId = "C-away";
            tree.Recordings["survivor"].ChainId = "C-away";
            mineB.ExplicitStartUT = 1720.0;
            mineB.ParentBranchPointId = "switch-bp";
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "switch-bp",
                Type = BranchPointType.VesselSwitchContinuation,
                UT = 1700.0,
                ParentRecordingIds = new List<string> { "mineA" },
                ChildRecordingIds = new List<string> { "mineB" }
            });
            mineA.RouteRunManifest = new RouteRunCargoManifest
            {
                TransportPartPersistentIds = new List<uint> { 1, 2, 777 }, // a stage dropped later
                StartTransportResources = R(("Ore", 0.0)),
                EndTransportResources = R(("Ore", 30.0)),
                EndCaptured = true
            };
            mineB.RouteRunManifest = new RouteRunCargoManifest
            {
                TransportPartPersistentIds = new List<uint> { 1, 2 },
                StartTransportResources = R(("Ore", oreAtReturn))
            };
            return tree;
        }

        // catches: a Stop start not crediting Ore mined after its start undock (the
        // owner ruling: cargo mined after the start is the route's).
        [Fact]
        public void Analyze_StopStart_CreditsOreMinedAfterTheStart()
        {
            RecordingTree tree = RouteTrimTests.BuildKscShuttleTree(
                deliveryWindow: Delivery(new[] { ("Ore", 70.0, 0.0) }));
            tree.Recordings["transit"].RouteHarvestWindows = new List<RouteHarvestWindow>
            {
                Drill(1600.0, 2000.0, 40.0, 70.0)
            };

            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeTree(
                tree, RouteAnalysisLogMode.Diagnostic, RouteTrimTests.StopAt("w-b"));

            Assert.True(result.IsEligible, $"got {result.Status} {result.TrimRefusalReason}");
            Assert.Equal(70.0, Assert.Single(result.Stops).ResourceDeliveryManifest["Ore"], 6);
            // The depot pays for its own 40 only; the mined 30 is free.
            Assert.Equal(40.0, result.OriginDrawManifest["Ore"], 6);
        }

        // -----------------------------------------------------------------
        // The carrier line (PR 3193 review): only the transport's own mining
        // counts (plan R2), and a dropped stop stays a dock
        // -----------------------------------------------------------------

        // catches: a Stop start crediting the start depot's own refinery (its leg
        // after the undock is another vessel), which let the Kerbin LiquidFuel 50
        // through the clamp as if the transport had refined it.
        [Fact]
        public void Analyze_StopStart_StartDepotsOwnRefinery_NotCredited()
        {
            RecordingTree tree = RouteTrimTests.BuildKscShuttleTree();
            tree.Recordings["depotB"].RouteHarvestWindows = new List<RouteHarvestWindow>
            {
                HW("h-depot", 1600.0, 2400.0, R(("Ore", 0.0), ("LiquidFuel", 0.0)),
                    R(("Ore", 0.0), ("LiquidFuel", 60.0)))
            };

            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeTree(
                tree, RouteAnalysisLogMode.Diagnostic, RouteTrimTests.StopAt("w-b"));

            Assert.True(result.IsEligible, $"got {result.Status} {result.TrimRefusalReason}");
            Dictionary<string, double> delivery = Assert.Single(result.Stops).ResourceDeliveryManifest;
            Assert.Single(delivery);
            Assert.Equal(30.0, delivery["Ore"], 6);
            Assert.False(delivery.ContainsKey("LiquidFuel"));
            Assert.Contains(logLines, l => l.Contains("[Route]") && l.Contains("RouteAnalysis trim carrier line")
                && l.Contains("[dockedA,dockedB,root,transit]"));
        }

        // catches: a mining start crediting a vessel other than the transport (the
        // parked transfer stage's converter), which set T on its window and
        // delivered the transport's Kerbin LiquidFuel.
        [Fact]
        public void Analyze_HarvestStart_OtherVesselsMining_Refused()
        {
            RecordingTree tree = RouteTrimTests.BuildKscShuttleTree();
            tree.Recordings["xfer"].RouteHarvestWindows = new List<RouteHarvestWindow>
            {
                HW("h-xfer", 1600.0, 2400.0, R(("LiquidFuel", 0.0)), R(("LiquidFuel", 60.0)))
            };

            RouteAnalysisResult result = AnalyzeMining(tree);

            Assert.False(result.IsEligible);
            Assert.Equal(RouteAnalysisEngine.TrimRefusal.NoContributingHarvest, result.TrimRefusalReason);
        }

        // catches: the closure round loop re-admitting a window opened while docked
        // at a stop that dropped out of the kept set (stop B, once T passed it),
        // moving T back into the docked stretch and crediting the depot's transfer
        // (LiquidFuel 20 -> 80) as mining.
        [Fact]
        public void Analyze_HarvestStart_WindowOpenedWhileDockedAtDroppedStop_NotReadmitted()
        {
            RecordingTree tree = RouteTrimTests.BuildKscShuttleTree();
            tree.Recordings["dockedB"].RouteHarvestWindows = new List<RouteHarvestWindow>
            {
                HW("h-docked", 1200.0, 1400.0, R(("LiquidFuel", 20.0)), R(("LiquidFuel", 80.0)))
            };
            tree.Recordings["transit"].RouteHarvestWindows = new List<RouteHarvestWindow>
            {
                HW("h-drill", 1600.0, 2000.0, R(("Ore", 40.0)), R(("Ore", 70.0)))
            };

            RouteAnalysisResult result = AnalyzeMining(tree);

            Assert.True(result.IsEligible, $"got {result.Status} {result.TrimRefusalReason}");
            Assert.Equal(1600.0, result.HarvestStartUT);
            Dictionary<string, double> delivery = Assert.Single(result.Stops).ResourceDeliveryManifest;
            Assert.Single(delivery);
            Assert.Equal(30.0, delivery["Ore"], 6);
            Assert.Contains(logLines, l => l.Contains("RouteAnalysis trim eligible harvestStart")
                && l.Contains("dockedSkipped=1"));
        }

        // The merge shape: transport t0 and an in-tree station s0 dock into m0
        // (named by no ParentBranchPointId and no chain, found by its branch
        // point's child list); a separated stage peels off t0 earlier.
        private static RecordingTree BuildMergeTree(bool withManifests)
        {
            var tree = new RecordingTree { Id = "tree-merge", RootRecordingId = "t0" };
            Recording t0 = RouteTrimTests.Leg("t0", 0, "T", 0, 0.0, 1000.0);
            Recording s0 = RouteTrimTests.Leg("s0", 1, "S", 0, 0.0, 1000.0);
            Recording m0 = RouteTrimTests.Leg("m0", 2, null, 0, 1000.0, 2000.0);
            Recording stage = RouteTrimTests.Leg("stage", 3, "X", 0, 300.0, 900.0);
            if (withManifests)
            {
                t0.RouteRunManifest = new RouteRunCargoManifest { TransportPartPersistentIds = new List<uint> { 1, 2 } };
                s0.RouteRunManifest = new RouteRunCargoManifest { TransportPartPersistentIds = new List<uint> { 9 } };
            }
            foreach (Recording rec in new[] { t0, s0, m0, stage })
                tree.AddOrReplaceRecording(rec);
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "stage-bp", Type = BranchPointType.JointBreak, UT = 300.0, SplitCause = "DECOUPLE",
                ParentRecordingIds = new List<string> { "t0" }, ChildRecordingIds = new List<string> { "stage" }
            });
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "merge-bp", Type = BranchPointType.Dock, UT = 1000.0,
                ParentRecordingIds = new List<string> { "s0", "t0" }, ChildRecordingIds = new List<string> { "m0" }
            });
            return tree;
        }

        // catches: the carrier line taking every merge parent (the station's own
        // mining would count), a separated stage, or guessing at a merge where neither parent's
        // parts are recorded instead of stopping there (fails closed).
        [Fact]
        public void CarrierLine_MergeParentByScope_StopsAtAnAmbiguousMerge()
        {
            RecordingTree resolved = BuildMergeTree(withManifests: true);
            HashSet<string> line = RouteHarvestAnalysis.CollectCarrierLineIds(
                resolved, resolved.Recordings["m0"], new HashSet<uint> { 1, 2 }, out string stop);
            Assert.Equal(new[] { "m0", "t0" }, line.OrderBy(x => x, StringComparer.Ordinal));
            Assert.Null(stop);

            RecordingTree cut = BuildMergeTree(withManifests: false);
            HashSet<string> partial = RouteHarvestAnalysis.CollectCarrierLineIds(
                cut, cut.Recordings["m0"], new HashSet<uint> { 1, 2 }, out string stopCut);
            Assert.Equal(new[] { "m0" }, partial);
            Assert.Equal("ambiguous-merge-parents bp=merge-bp overlapping=0 byParts=0 unknownParts=2", stopCut);
        }

        // catches: a D5 bridge crediting a chain seam of a vessel off the carrier
        // line (one side alone on it used to be enough).
        [Fact]
        public void Bridges_SeamOffTheCarrierLine_NotCredited()
        {
            RouteHarvestWindow first = Drill(1200.0, 1700.0, 0.0, 30.0);
            first.ClosedAtRecordingStop = true;
            RouteHarvestWindow second = Drill(1710.0, 2000.0, 40.0, 70.0);
            second.OpenedAtRecordingStart = true;
            RecordingTree tree = BuildMiningTree(Delivery(new[] { ("Ore", 70.0, 0.0) }),
                new List<RouteHarvestWindow> { first, second }, cutAtUT: 1705.0);
            tree.Recordings["mineA"].RouteRunManifest = new RouteRunCargoManifest
            {
                TransportPartPersistentIds = new List<uint> { 1, 2 },
                EndTransportResources = R(("Ore", 30.0)),
                EndCaptured = true
            };
            tree.Recordings["mineB"].RouteRunManifest = new RouteRunCargoManifest
            {
                TransportPartPersistentIds = new List<uint> { 1, 2 },
                StartTransportResources = R(("Ore", 40.0))
            };

            Assert.Single(RouteHarvestAnalysis.CollectBridgedHarvestGains(
                tree, new HashSet<string> { "mineA", "mineB" }, 1000.0));
            Assert.Empty(RouteHarvestAnalysis.CollectBridgedHarvestGains(
                tree, new HashSet<string> { "mineB" }, 1000.0));
        }

        // -----------------------------------------------------------------
        // Build
        // -----------------------------------------------------------------

        private static RouteBuilder.RouteBuildOutcome BuildMining(RecordingTree tree)
        {
            RouteAnalysisResult analysis = AnalyzeMining(tree);
            Assert.True(analysis.IsEligible, $"got {analysis.Status} {analysis.TrimRefusalReason}");
            return RouteBuilder.BuildRoute(analysis, tree, RouteTrimTests.Inputs(100000.0), Game.Modes.SANDBOX, trim: Mining());
        }

        // catches: a mining start on a KSC-rooted tree building a KSC route, charging
        // a cost, spanning from the launch, or drawing the parked transfer stage.
        [Fact]
        public void Build_HarvestStart_FromKscTree_IsAHarvestOriginRouteFromT()
        {
            RecordingTree tree = BuildMiningTree(OreAndFuel(), new List<RouteHarvestWindow> { Drill() });

            RouteBuilder.RouteBuildOutcome outcome = BuildMining(tree);

            Route route = outcome.Route;
            Assert.True(route != null, "reject " + outcome.RejectReason);
            Assert.Equal(RouteStartKind.Harvest, route.StartKind);
            Assert.True(route.IsHarvestOrigin);
            Assert.False(route.IsKscOrigin);
            Assert.Equal(1200.0, route.SpanStartFloorUT);
            Assert.Equal(-1.0, route.RecordedOriginUndockUT);
            Assert.Equal(DockUT - 1200.0, route.TransitDuration, 6);
            Assert.Equal(1200.0, route.DispatchWindowEpochUT, 6);
            Assert.Empty(route.CostManifest);
            Assert.Equal("Mun", route.Origin.BodyName);
            Assert.Equal(0u, route.Origin.VesselPersistentId);
            Assert.Contains("xfer", route.ExcludedIntervalKeys);
            Assert.Contains(logLines, l => l.Contains("Built route loop start") && l.Contains("startKind=Harvest")
                && l.Contains("spanStartUT=1200"));
        }

        // catches: the Default route of a mining tree moving because the tree carries
        // harvest windows or because a mining start exists (byte-identical pin).
        [Fact]
        public void Build_Default_OnMiningTree_Unchanged()
        {
            RecordingTree mining = BuildMiningTree(OreAndFuel(), new List<RouteHarvestWindow> { Drill() });
            RecordingTree plain = BuildMiningTree(OreAndFuel(), null);

            Route a = RouteBuilder.BuildRoute(RouteAnalysisEngine.AnalyzeTree(mining), mining,
                RouteTrimTests.Inputs(100000.0), Game.Modes.SANDBOX, idFactory: () => "id").Route;
            Route b = RouteBuilder.BuildRoute(RouteAnalysisEngine.AnalyzeTree(plain), plain,
                RouteTrimTests.Inputs(100000.0), Game.Modes.SANDBOX, idFactory: () => "id").Route;

            Assert.NotNull(a);
            Assert.True(a.IsKscOrigin);
            Assert.Equal(RouteStartKind.Default, a.StartKind);
            Assert.Equal(-1.0, a.SpanStartFloorUT);
            a.CreatedUT = b.CreatedUT = 0.0;
            var na = new ConfigNode("ROUTE");
            var nb = new ConfigNode("ROUTE");
            RouteCodec.SerializeInto(a, na);
            RouteCodec.SerializeInto(b, nb);
            Assert.Equal(nb.ToString(), na.ToString());
            Assert.False(na.HasValue("spanStartFloorUT"));
        }

        // catches: the span floor not round-tripping, or being written when unset.
        [Fact]
        public void Codec_SpanStartFloor_SparseRoundTrip()
        {
            RecordingTree tree = BuildMiningTree(OreAndFuel(), new List<RouteHarvestWindow> { Drill() });
            Route route = BuildMining(tree).Route;
            Assert.NotNull(route);
            var node = new ConfigNode("ROUTE");
            RouteCodec.SerializeInto(route, node);
            Assert.Equal("1200", node.GetValue("spanStartFloorUT"));
            Route back = RouteCodec.DeserializeFrom(node);
            Assert.NotNull(back);
            Assert.Equal(1200.0, back.SpanStartFloorUT);
            Assert.Equal(RouteStartKind.Harvest, back.StartKind);

            RecordingTree plainTree = BuildMiningTree(OreAndFuel(), null);
            Route plain = RouteBuilder.BuildRoute(RouteAnalysisEngine.AnalyzeTree(plainTree), plainTree,
                RouteTrimTests.Inputs(100000.0), Game.Modes.SANDBOX).Route;
            Assert.NotNull(plain);
            var plainNode = new ConfigNode("ROUTE");
            RouteCodec.SerializeInto(plain, plainNode);
            Assert.False(plainNode.HasValue("spanStartFloorUT"));
            Route plainBack = RouteCodec.DeserializeFrom(plainNode);
            Assert.NotNull(plainBack);
            Assert.Equal(-1.0, plainBack.SpanStartFloorUT);
        }

        // catches (review finding 4): Apply not copying the span floor or the start
        // kind of a mining start onto the stored route (the loop would replay from the
        // landing, or the stored choice would read as a Default route).
        [Fact]
        public void Apply_HarvestStart_StoresTheFloorAndTheKind()
        {
            RecordingTree tree = BuildMiningTree(OreAndFuel(), new List<RouteHarvestWindow> { Drill() });
            RouteBuilder.RouteBuildOutcome built = RouteBuilder.BuildRoute(RouteAnalysisEngine.AnalyzeTree(tree), tree,
                RouteTrimTests.Inputs(100000.0), Game.Modes.SANDBOX, idFactory: () => "route-mine",
                initialStatus: RouteStatus.Paused, allowIntervalBelowTransit: true);
            Route route = built.Route;
            Assert.True(route != null, "reject " + built.RejectReason);
            Assert.Equal(-1.0, route.SpanStartFloorUT);
            RouteStore.ResetForTesting();
            RouteEventLog.ResetForTesting();
            try
            {
                RouteTrimApplyOutcome outcome = RouteTrimService.Apply(route, Mining(), new RouteTrimApplyContext
                {
                    Tree = tree,
                    CurrentUT = 5000.0,
                    EndpointName = e => "Depot " + e.VesselPersistentId,
                    EventEmitter = ev => { }
                });

                Assert.True(outcome.Applied, outcome.Refusal + " " + outcome.RefusalDetail);
                Assert.Equal(RouteStartKind.Harvest, route.StartKind);
                Assert.Equal(1200.0, route.SpanStartFloorUT);
                Assert.True(route.IsHarvestOrigin);
                Assert.Equal(RouteStartKind.Harvest, RouteTrimChoice.StartKindOf(RouteTrimService.CurrentChoice(route)));
            }
            finally
            {
                RouteEventLog.ResetForTesting();
                RouteStore.ResetForTesting();
            }
        }

        // catches: the member clip missing (the mining leg would replay from the
        // landing, the launch from the pad) or clipping a mission without a floor.
        [Fact]
        public void MemberWindows_ClipAtTheFloor()
        {
            RecordingTree tree = BuildMiningTree(OreAndFuel(), new List<RouteHarvestWindow> { Drill() });
            var committed = new List<Recording>
            {
                tree.Recordings["root"],
                tree.Recordings["mine"],
                tree.Recordings["xfer"],
            };
            var structure = MissionStructureBuilder.Build(tree);
            var view = MissionThroughLineBuilder.Build(structure);
            var compRoots = MissionCompositionBuilder.Build(structure);

            var full = MissionMemberWindows.ComputeTrimmedMemberWindows(
                view, compRoots, committed, new HashSet<string>(), null, out _, out _);
            Assert.Equal(0.0, full[0].StartUT);
            Assert.Equal(1000.0, full[1].StartUT);

            var clipped = MissionMemberWindows.ComputeTrimmedMemberWindows(
                view, compRoots, committed, new HashSet<string>(), null, out _, out _, 1200.0);
            Assert.False(clipped.ContainsKey(0)); // root ends at 1000, before the floor
            Assert.Equal(1200.0, clipped[1].StartUT);
            Assert.Equal(DockUT, clipped[1].EndUT);
            Assert.Equal(1200.0, clipped[2].StartUT);
        }

        // catches (review finding 6): the route Watch picking a member the mining
        // start's loop never draws (the launch, which ends before the floor).
        [Fact]
        public void RouteWatchMembers_ClipAtTheBackingMissionsFloor()
        {
            RecordingTree tree = BuildMiningTree(OreAndFuel(), new List<RouteHarvestWindow> { Drill() });
            var committed = new List<Recording> { tree.Recordings["root"], tree.Recordings["mine"] };
            var structure = MissionStructureBuilder.Build(tree);
            var view = MissionThroughLineBuilder.Build(structure);
            var compRoots = MissionCompositionBuilder.Build(structure);
            var backing = new Mission("m-route", tree.Id, "Route") { SpanStartFloorUT = 1200.0 };

            var windows = MissionsWindowUI.ComputeRouteWatchMemberWindows(backing, view, compRoots, committed, null);

            Assert.False(windows.ContainsKey(0), "the launch ends before the floor");
            Assert.Equal(1200.0, windows[1].StartUT);
            backing.SpanStartFloorUT = -1.0;
            Assert.True(MissionsWindowUI.ComputeRouteWatchMemberWindows(backing, view, compRoots, committed, null)
                .ContainsKey(0));
        }

        // catches: the M-MIS-9 freeze not re-deriving the mining start's trim (a
        // re-keyed pre-start interval would then draw), or a Default route taking it.
        [Fact]
        public void AutoExclude_HarvestRoute_RederivesTheStartTrim()
        {
            RecordingTree tree = BuildMiningTree(OreAndFuel(), new List<RouteHarvestWindow> { Drill() });
            Route route = BuildMining(tree).Route;
            Assert.NotNull(route);
            route.ExcludedIntervalKeys.Remove("xfer");

            Assert.Contains("xfer", RouteBackingMission.ComputeAutoExcludedNewIntervalKeys(tree, route));

            route.StartKind = RouteStartKind.Default;
            Assert.DoesNotContain("xfer", RouteBackingMission.ComputeAutoExcludedNewIntervalKeys(tree, route));
        }

        // -----------------------------------------------------------------
        // Trim window rows and the seam
        // -----------------------------------------------------------------

        // catches: the Mining row missing, placed wrong, not starting a Harvest route,
        // or the flight after it starting one.
        [Fact]
        public void Sections_MiningRow_CutFromTheLaunchLeg()
        {
            RecordingTree tree = BuildMiningTree(OreAndFuel(), new List<RouteHarvestWindow> { Drill() });

            RouteTrimSectionSet set = RouteTrimService.BuildSections(tree, RouteAnalysisEngine.AnalyzeTree(tree), null);

            Assert.Null(set.Refusal);
            Assert.Equal(new[]
            {
                RouteTrimSectionKind.LaunchLeg, RouteTrimSectionKind.Mining, RouteTrimSectionKind.Flight,
                RouteTrimSectionKind.Tail
            }, set.Rows.Select(r => r.Kind).ToArray());
            RouteTrimSection launch = set.Rows[0];
            RouteTrimSection mining = set.Rows[1];
            RouteTrimSection flight = set.Rows[2];
            Assert.Equal(1200.0, launch.DurationSeconds);
            Assert.Null(launch.WindowId);
            Assert.Null(launch.Delivery);
            Assert.Null(launch.Load);
            Assert.Equal(1200.0, mining.StartUT);
            Assert.Equal(600.0, mining.DurationSeconds);
            Assert.Equal("Mun", mining.BodyName);
            Assert.Equal(60.0, mining.Load["Ore"], 6);
            Assert.True(mining.CanStartHere);
            Assert.Equal(1800.0, flight.StartUT);
            Assert.Equal("w-a", flight.WindowId);
            Assert.False(flight.CanStartHere);
            Assert.NotNull(flight.Delivery);
            Assert.Equal(new[] { true, true, true, false }, RouteTrimService.TicksOf(set.Rows));

            RouteTrimSelection harvest = RouteTrimService.SelectionToChoice(set.Rows,
                new[] { false, true, true, false });
            Assert.True(harvest.Ok, harvest.Refusal);
            Assert.Equal(RouteStartKind.Harvest, harvest.Choice.Start.Kind);
            Assert.Null(harvest.Choice.EndWindowId);

            Assert.True(RouteTrimService.SelectionToChoice(set.Rows, new[] { true, true, true, false }).Ok);
            Assert.Equal(RouteTrimRefusals.DepartsMining,
                RouteTrimService.SelectionToChoice(set.Rows, new[] { false, false, true, false }).Refusal);
            Assert.Equal(RouteTrimRefusals.EndsAtMining,
                RouteTrimService.SelectionToChoice(set.Rows, new[] { false, true, false, false }).Refusal);

            // A Harvest route ticks from the Mining row.
            RouteTrimSectionSet trimmed = RouteTrimService.BuildSections(tree, RouteAnalysisEngine.AnalyzeTree(tree), Mining());
            Assert.Equal(new[] { false, true, true, false }, RouteTrimService.TicksOf(trimmed.Rows));
        }

        // catches (todo ROUTES-FINISH-1-0-6 T4.1b, review D-2): no Mining row when the
        // flight's last stop only loads, because the mining probe ended at that stop
        // (end-stop-delivers-nothing) while a mining route ending at the delivering
        // stop before it analyses and builds.
        [Fact]
        public void Sections_MiningRow_LastStopOnlyLoads_OfferedWithAnEarlierEnd()
        {
            RecordingTree tree = RouteTrimTests.BuildKscShuttleTree(
                deliveryWindow: Delivery(new[] { ("Ore", 70.0, 0.0) }),
                thirdStop: true, thirdWindow: RouteTrimTests.PickupOnlyAtC());
            tree.Recordings["transit"].RouteHarvestWindows = new List<RouteHarvestWindow>
            {
                Drill(1600.0, 2000.0, 40.0, 70.0)
            };
            RouteAnalysisResult openEnd = AnalyzeMining(tree);
            Assert.False(openEnd.IsEligible);
            Assert.Equal(RouteAnalysisEngine.TrimRefusal.EndStopDeliversNothing, openEnd.TrimRefusalReason);
            var endAtA = new RouteTrimChoice
            {
                Start = new RouteStartChoice { Kind = RouteStartKind.Harvest },
                EndWindowId = "w-a"
            };
            Assert.True(RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet, endAtA).IsEligible);

            RouteTrimSectionSet set = RouteTrimService.BuildSections(tree, RouteAnalysisEngine.AnalyzeTree(tree), null);

            Assert.Null(set.Refusal);
            int miningIndex = set.Rows.FindIndex(r => r.Kind == RouteTrimSectionKind.Mining);
            Assert.True(miningIndex > 0, "no mining row");
            Assert.Equal(1600.0, set.Rows[miningIndex].StartUT);
            Assert.Equal("w-a", set.Rows[miningIndex + 1].WindowId);
            bool[] ticks = new bool[set.Rows.Count];
            ticks[miningIndex] = true;
            ticks[miningIndex + 1] = true;
            RouteTrimSelection sel = RouteTrimService.SelectionToChoice(set.Rows, ticks);
            Assert.True(sel.Ok, sel.Refusal);
            Assert.Equal("start=Harvest end=w-a", RouteTrimChoice.Describe(sel.Choice));
            RouteTrimPreview preview = RouteTrimService.Preview(tree, sel.Choice);
            Assert.True(preview.Eligible, preview.Refusal + " " + preview.RefusalDetail);
        }

        // catches: the Preview of a mining start not reading eligible with the span
        // from T, or the seam not mapping start=mining to it and back.
        [Fact]
        public void PreviewAndSeam_MiningStart()
        {
            RecordingTree tree = BuildMiningTree(OreAndFuel(), new List<RouteHarvestWindow> { Drill() });

            RouteTrimPreview preview = RouteTrimService.Preview(tree, Mining());
            Assert.True(preview.Eligible, preview.Refusal + " " + preview.RefusalDetail);
            Assert.Equal(DockUT - 1200.0, preview.TransitSeconds, 6);

            Assert.True(TestCommandRouteCommand.TryParseTrimArgs("mining", null, true,
                out TestCommandRouteCommand.RouteTrimArgs args));
            Assert.True(TestCommandRouteCommand.TryResolveTrimChoice(args, new List<string> { "w-a" },
                out RouteTrimChoice choice));
            Assert.Equal(RouteStartKind.Harvest, RouteTrimChoice.StartKindOf(choice));
            Assert.Equal("mining", TestCommandRouteCommand.FormatStartArg(choice, new List<string> { "w-a" }));
        }
    }
}
