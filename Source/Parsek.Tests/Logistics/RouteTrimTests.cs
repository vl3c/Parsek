using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Parsek;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// The trim core of plan-route-loop-start-choice.md (Step B, analysis and
    /// builder): a Stop start on a launch-rooted tree, its refusals, its build
    /// (the mirror of the <c>Build_MidTree*</c> cells in
    /// <see cref="RouteBuilderTests"/>), and the backing-mission freeze for a
    /// stop-start route.
    /// </summary>
    [Collection("Sequential")]
    public class RouteTrimTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly CultureInfo originalCulture;

        public RouteTrimTests()
        {
            originalCulture = Thread.CurrentThread.CurrentCulture;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            Thread.CurrentThread.CurrentCulture = originalCulture;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // -----------------------------------------------------------------
        // Fixture: the KSC shuttle shape (launch, load at depot B, deliver at
        // depot A) with a dropped stage and a parked transfer stage.
        //
        // root [0..1000] launches from the pad; stage [200..300] drops and
        // crashes; xfer [800..60000] is a transfer stage left in orbit;
        // dockedB [1000..1500] (window w-b: Ore 40 loaded from depot B, pid 777);
        // origin undock@1500: transit [1500..2500] continues, depotB [1500..2600]
        // peels; dockedA [2500..3000] (window w-a: Ore 30 and LiquidFuel 50 from
        // Kerbin delivered to depot A, pid 9001); undock@3000: survivor
        // [3000..3600] continues, depotA [3000..3300] peels.
        // -----------------------------------------------------------------

        internal const double StartUndockUT = 1500.0;
        internal const double DeliveryDockUT = 2500.0;
        internal const uint DepotBPid = 777;
        internal const uint DepotAPid = 9001;

        internal static Recording Leg(string id, int order, string chainId, int chainIndex,
            double startUT, double endUT)
        {
            return new Recording
            {
                RecordingId = id,
                TreeId = "tree-trim",
                TreeOrder = order,
                ChainId = chainId,
                ChainIndex = chainIndex,
                StartBodyName = "Mun",
                LaunchSiteName = null,
                RouteOriginProof = null
            }.WithUtSpan(startUT, endUT);
        }

        internal static RouteEndpoint Depot(uint pid)
        {
            return new RouteEndpoint
            {
                VesselPersistentId = pid,
                BodyName = "Mun",
                Latitude = 1.0,
                Longitude = 2.0,
                Altitude = 3.0,
                IsSurface = true
            };
        }

        internal static Dictionary<string, ResourceAmount> R(params (string name, double amount)[] entries)
        {
            var d = new Dictionary<string, ResourceAmount>();
            foreach (var e in entries)
                d[e.name] = new ResourceAmount { amount = e.amount, maxAmount = 1000.0 };
            return d;
        }

        internal static InventoryPayloadItem Part(string kind, int quantity, int slots)
        {
            ConfigNode storedPart = new ConfigNode("STOREDPART");
            storedPart.AddValue("partName", kind);
            storedPart.AddValue("quantity", quantity.ToString(CultureInfo.InvariantCulture));
            return new InventoryPayloadItem
            {
                IdentityHash = kind,
                PartName = kind,
                Quantity = quantity,
                SlotsTaken = slots,
                StoredPartSnapshot = storedPart
            };
        }

        // Depot B: the transport arrives with LiquidFuel 80 from Kerbin and loads
        // Ore 40 (depot 40 -> 0, transport 0 -> 40).
        internal static RouteConnectionWindow LoadAtB(double dockUT = 1000.0, double undockUT = StartUndockUT)
        {
            return new RouteConnectionWindow
            {
                WindowId = "w-b",
                DockUT = dockUT,
                UndockUT = undockUT,
                TransferTargetVesselPid = DepotBPid,
                TransferKind = RouteConnectionKind.DockingPort,
                DockTransportResources = R(("Ore", 0.0), ("LiquidFuel", 80.0)),
                UndockTransportResources = R(("Ore", 40.0), ("LiquidFuel", 80.0)),
                DockEndpointResources = R(("Ore", 40.0)),
                UndockEndpointResources = R(("Ore", 0.0)),
                EndpointAtDock = Depot(DepotBPid),
                TransferEndpointSituation = 4
            };
        }

        // Depot A: delivers Ore 30 (40 -> 10) and the Kerbin LiquidFuel 50 (80 -> 30).
        internal static RouteConnectionWindow DeliverAtA(string id = "w-a",
            double dockUT = DeliveryDockUT, double undockUT = 3000.0, uint pid = DepotAPid)
        {
            return new RouteConnectionWindow
            {
                WindowId = id,
                DockUT = dockUT,
                UndockUT = undockUT,
                TransferTargetVesselPid = pid,
                TransferKind = RouteConnectionKind.DockingPort,
                DockTransportResources = R(("Ore", 40.0), ("LiquidFuel", 80.0)),
                UndockTransportResources = R(("Ore", 10.0), ("LiquidFuel", 30.0)),
                DockEndpointResources = R(("Ore", 0.0), ("LiquidFuel", 0.0)),
                UndockEndpointResources = R(("Ore", 30.0), ("LiquidFuel", 50.0)),
                EndpointAtDock = Depot(pid),
                TransferEndpointSituation = 4
            };
        }

        // The same dock as recorded when the player flew the station onto the ship: the station
        // is the transport and the ship the endpoint. Changes the window in place.
        internal static RouteConnectionWindow FlownFromTheStation(
            RouteConnectionWindow w, uint shipPid, uint shipRootPartUId)
        {
            (w.TransportPartPersistentIds, w.EndpointPartPersistentIds) =
                (w.EndpointPartPersistentIds, w.TransportPartPersistentIds);
            (w.DockTransportResources, w.DockEndpointResources) = (w.DockEndpointResources, w.DockTransportResources);
            (w.UndockTransportResources, w.UndockEndpointResources) =
                (w.UndockEndpointResources, w.UndockTransportResources);
            w.TransferTargetVesselPid = shipPid;
            w.EndpointRootPartUId = shipRootPartUId;
            w.EndpointAtDock = Depot(shipPid);
            return w;
        }

        internal const double ThirdDockUT = 3500.0;
        internal const uint DepotCPid = 9100;

        // Depot C: delivers what is left, Ore 10 (10 -> 0) and LiquidFuel 30 (30 -> 0).
        internal static RouteConnectionWindow DeliverAtC()
        {
            return new RouteConnectionWindow
            {
                WindowId = "w-c",
                DockUT = ThirdDockUT,
                UndockUT = 3800.0,
                TransferTargetVesselPid = DepotCPid,
                TransferKind = RouteConnectionKind.DockingPort,
                DockTransportResources = R(("Ore", 10.0), ("LiquidFuel", 30.0)),
                UndockTransportResources = R(("Ore", 0.0), ("LiquidFuel", 0.0)),
                DockEndpointResources = R(("Ore", 0.0), ("LiquidFuel", 0.0)),
                UndockEndpointResources = R(("Ore", 10.0), ("LiquidFuel", 30.0)),
                EndpointAtDock = Depot(DepotCPid),
                TransferEndpointSituation = 4
            };
        }

        // Depot A that receives only the Kerbin LiquidFuel 50 (80 -> 30): Ore 40 stays
        // aboard, so a stop start at w-b clamps this stop away.
        internal static RouteConnectionWindow KerbinFuelOnlyAtA()
        {
            RouteConnectionWindow w = DeliverAtA();
            w.UndockTransportResources = R(("Ore", 40.0), ("LiquidFuel", 30.0));
            w.UndockEndpointResources = R(("Ore", 0.0), ("LiquidFuel", 50.0));
            return w;
        }

        // Depot C, after a Kerbin-fuel-only stop at A: delivers the Ore 40 (40 -> 0).
        internal static RouteConnectionWindow OreAtC()
        {
            RouteConnectionWindow w = DeliverAtC();
            w.DockTransportResources = R(("Ore", 40.0), ("LiquidFuel", 30.0));
            w.UndockTransportResources = R(("Ore", 0.0), ("LiquidFuel", 30.0));
            w.DockEndpointResources = R(("Ore", 0.0));
            w.UndockEndpointResources = R(("Ore", 40.0));
            return w;
        }

        // Depot C picks nothing up and receives only the Kerbin LiquidFuel 30 (30 -> 0).
        internal static RouteConnectionWindow KerbinFuelOnlyAtC()
        {
            RouteConnectionWindow w = DeliverAtC();
            w.UndockTransportResources = R(("Ore", 10.0), ("LiquidFuel", 0.0));
            w.UndockEndpointResources = R(("Ore", 0.0), ("LiquidFuel", 30.0));
            return w;
        }

        // Depot C only gives: Ore 10 loaded (depot 10 -> 0, transport 10 -> 20).
        internal static RouteConnectionWindow PickupOnlyAtC()
        {
            RouteConnectionWindow w = DeliverAtC();
            w.UndockTransportResources = R(("Ore", 20.0), ("LiquidFuel", 30.0));
            w.DockEndpointResources = R(("Ore", 10.0));
            w.UndockEndpointResources = R(("Ore", 0.0));
            return w;
        }

        internal static RecordingTree BuildKscShuttleTree(
            bool kscRoot = true, bool withStages = true,
            RouteConnectionWindow startWindow = null, RouteConnectionWindow deliveryWindow = null,
            bool thirdStop = false, RouteConnectionWindow thirdWindow = null)
        {
            Recording root = Leg("root", 0, "C0", 0, 0.0, 1000.0);
            if (kscRoot)
            {
                root.StartBodyName = "Kerbin";
                root.LaunchSiteName = "LaunchPad";
            }
            Recording dockedB = Leg("dockedB", 1, "C0", 1, 1000.0, StartUndockUT);
            Recording transit = Leg("transit", 2, "C0", 2, StartUndockUT, DeliveryDockUT);
            Recording depotB = Leg("depotB", 3, "C1", 0, StartUndockUT, 2600.0);
            Recording dockedA = Leg("dockedA", 4, "C0", 3, DeliveryDockUT, 3000.0);
            Recording survivor = Leg("survivor", 5, "C0", 4, 3000.0, thirdStop ? ThirdDockUT : 3600.0);
            Recording depotA = Leg("depotA", 6, "C2", 0, 3000.0, 3300.0);

            dockedB.RouteConnectionWindows = new List<RouteConnectionWindow> { startWindow ?? LoadAtB() };
            dockedA.RouteConnectionWindows = new List<RouteConnectionWindow> { deliveryWindow ?? DeliverAtA() };

            var tree = new RecordingTree { Id = "tree-trim", RootRecordingId = "root" };
            foreach (Recording rec in new[] { root, dockedB, transit, depotB, dockedA, survivor, depotA })
                tree.AddOrReplaceRecording(rec);

            if (withStages)
            {
                tree.AddOrReplaceRecording(Leg("stage", 7, "C3", 0, 200.0, 300.0));
                tree.AddOrReplaceRecording(Leg("xfer", 8, "C4", 0, 800.0, 60000.0));
                tree.BranchPoints.Add(new BranchPoint
                {
                    Id = "stage-bp",
                    Type = BranchPointType.JointBreak,
                    UT = 200.0,
                    SplitCause = "DECOUPLE",
                    ParentRecordingIds = new List<string> { "root" },
                    ChildRecordingIds = new List<string> { "stage" }
                });
                tree.BranchPoints.Add(new BranchPoint
                {
                    Id = "xfer-bp",
                    Type = BranchPointType.JointBreak,
                    UT = 800.0,
                    SplitCause = "DECOUPLE",
                    ParentRecordingIds = new List<string> { "root" },
                    ChildRecordingIds = new List<string> { "xfer" }
                });
            }

            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "dockB-bp",
                Type = BranchPointType.Dock,
                UT = 1000.0,
                ParentRecordingIds = new List<string> { "root" },
                ChildRecordingIds = new List<string> { "dockedB" }
            });
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "undockB-bp",
                Type = BranchPointType.Undock,
                UT = StartUndockUT,
                SplitCause = "UNDOCK",
                ParentRecordingIds = new List<string> { "dockedB" },
                ChildRecordingIds = new List<string> { "transit", "depotB" }
            });
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "dockA-bp",
                Type = BranchPointType.Dock,
                UT = DeliveryDockUT,
                ParentRecordingIds = new List<string> { "transit" },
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

            if (thirdStop)
            {
                // survivor docks at depot C at 3500 (window w-c: the last Ore 10
                // and LiquidFuel 30 delivered); undock@3800: final continues,
                // depotC peels.
                Recording dockedC = Leg("dockedC", 9, "C0", 5, ThirdDockUT, 3800.0);
                dockedC.RouteConnectionWindows = new List<RouteConnectionWindow> { thirdWindow ?? DeliverAtC() };
                tree.AddOrReplaceRecording(dockedC);
                tree.AddOrReplaceRecording(Leg("final", 10, "C0", 6, 3800.0, 4200.0));
                tree.AddOrReplaceRecording(Leg("depotC", 11, "C5", 0, 3800.0, 4000.0));
                tree.BranchPoints.Add(new BranchPoint
                {
                    Id = "dockC-bp",
                    Type = BranchPointType.Dock,
                    UT = ThirdDockUT,
                    ParentRecordingIds = new List<string> { "survivor" },
                    ChildRecordingIds = new List<string> { "dockedC" }
                });
                tree.BranchPoints.Add(new BranchPoint
                {
                    Id = "undockC-bp",
                    Type = BranchPointType.Undock,
                    UT = 3800.0,
                    SplitCause = "UNDOCK",
                    ParentRecordingIds = new List<string> { "dockedC" },
                    ChildRecordingIds = new List<string> { "final", "depotC" }
                });
            }
            return tree;
        }

        internal static RouteTrimChoice StopAt(string windowId)
        {
            return new RouteTrimChoice
            {
                Start = new RouteStartChoice { Kind = RouteStartKind.Stop, WindowId = windowId }
            };
        }

        internal static RouteBuilder.RouteCreationInputs Inputs(double interval = 1000.0)
        {
            return new RouteBuilder.RouteCreationInputs
            {
                Name = "Trim Route",
                DispatchIntervalSeconds = interval
            };
        }

        internal static RouteBuilder.RouteBuildOutcome BuildStop(RecordingTree tree, string windowId = "w-b",
            double interval = 1000.0)
        {
            RouteTrimChoice choice = StopAt(windowId);
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(
                tree, RouteAnalysisLogMode.Diagnostic, choice);
            Assert.True(analysis.IsEligible,
                $"stop-start analysis must be eligible, got {analysis.Status} reason={analysis.TrimRefusalReason}");
            return RouteBuilder.BuildRoute(analysis, tree, Inputs(interval), Game.Modes.SANDBOX,
                trim: choice);
        }

        // -----------------------------------------------------------------
        // Analysis
        // -----------------------------------------------------------------

        // catches: a Stop start on a KSC-launched tree not taking depot B as the
        // origin, delivering the cargo that came from Kerbin, or debiting the
        // depot more than it delivered (C1, C2).
        [Fact]
        public void Analyze_StopStart_KscShuttle_OriginIsTheDepotAndCargoIsClamped()
        {
            RecordingTree tree = BuildKscShuttleTree();

            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeTree(
                tree, RouteAnalysisLogMode.Diagnostic, StopAt("w-b"));

            Assert.True(result.IsEligible, $"got {result.Status} {result.TrimRefusalReason}");
            Assert.Equal(RouteStartKind.Stop, result.StartKind);
            Assert.Equal("w-b", result.StartWindowId);
            Assert.True(result.IsMidTreeDockedOrigin);
            Assert.Equal("w-b", result.OriginConnectionWindow.WindowId);
            Assert.Equal("dockedB", result.OriginSourceRecording.RecordingId);
            RouteAnalysisStop stop = Assert.Single(result.Stops);
            Assert.Equal(DeliveryDockUT, stop.DockUT);
            Assert.Equal(DepotAPid, stop.EndpointAtDock.VesselPersistentId);
            // C1: only the depot's Ore is delivered; the Kerbin LiquidFuel is not.
            Assert.Single(stop.ResourceDeliveryManifest);
            Assert.Equal(30.0, stop.ResourceDeliveryManifest["Ore"], 6);
            Assert.Same(stop.ResourceDeliveryManifest, result.ResourceDeliveryManifest);
            // C2: the depot pays what is delivered (30), not what it loaded (40).
            Assert.Single(result.OriginDrawManifest);
            Assert.Equal(30.0, result.OriginDrawManifest["Ore"], 6);
            Assert.Null(result.TrimRefusalReason);
            Assert.Contains(logLines, l => l.Contains("[Route]")
                && l.Contains("RouteAnalysis trim eligible") && l.Contains("start=Stop:w-b")
                && l.Contains("spanStartUT=1500") && l.Contains("originDraw=[Ore:30]"));
        }

        // catches: the Default analysis of the same tree moving when a trim path
        // exists - null and an explicit Default choice must agree field for field.
        [Fact]
        public void Analyze_ExplicitDefaultChoice_SameAsNoChoice()
        {
            RecordingTree tree = BuildKscShuttleTree();

            RouteAnalysisResult none = RouteAnalysisEngine.AnalyzeTree(tree);
            int linesNone = logLines.Count;
            RouteAnalysisResult explicitDefault = RouteAnalysisEngine.AnalyzeTree(
                tree, RouteAnalysisLogMode.Diagnostic,
                new RouteTrimChoice { Start = new RouteStartChoice { Kind = RouteStartKind.Default } });

            Assert.True(none.IsEligible);
            Assert.Equal(none.Status, explicitDefault.Status);
            Assert.Equal(RouteStartKind.Default, explicitDefault.StartKind);
            Assert.False(explicitDefault.IsMidTreeDockedOrigin);
            Assert.Null(explicitDefault.OriginDrawManifest);
            Assert.Equal(2, explicitDefault.Stops.Count);
            Assert.Equal(none.Stops.Count, explicitDefault.Stops.Count);
            Assert.Equal(none.Stops[1].ResourceDeliveryManifest, explicitDefault.Stops[1].ResourceDeliveryManifest);
            // The Kerbin LiquidFuel is still delivered on the untrimmed route.
            Assert.Equal(50.0, explicitDefault.Stops[1].ResourceDeliveryManifest["LiquidFuel"], 6);
            Assert.Equal(logLines.GetRange(0, linesNone), logLines.GetRange(linesNone, logLines.Count - linesNone));
        }

        // catches (C3): a mixed start window delivering as well as loading - its
        // delivery side is dropped, only its load counts.
        [Fact]
        public void Analyze_StopStart_MixedStartWindow_DeliverySideDropped()
        {
            RouteConnectionWindow mixed = LoadAtB();
            mixed.DockTransportResources = R(("Ore", 0.0), ("LiquidFuel", 80.0));
            mixed.UndockTransportResources = R(("Ore", 40.0), ("LiquidFuel", 60.0));
            mixed.DockEndpointResources = R(("Ore", 40.0), ("LiquidFuel", 0.0));
            mixed.UndockEndpointResources = R(("Ore", 0.0), ("LiquidFuel", 20.0));
            RecordingTree tree = BuildKscShuttleTree(startWindow: mixed);

            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeTree(
                tree, RouteAnalysisLogMode.Diagnostic, StopAt("w-b"));

            Assert.True(result.IsEligible);
            RouteAnalysisStop stop = Assert.Single(result.Stops);
            Assert.Equal("w-a", stop.ConnectionWindow.WindowId);
            Assert.False(stop.ResourceDeliveryManifest.ContainsKey("LiquidFuel"));
            Assert.Equal(30.0, stop.ResourceDeliveryManifest["Ore"], 6);
        }

        // catches (C5): a later pickup at the start depot itself stays a pickup
        // stop with its own witnessed load, and its cargo is deliverable.
        [Fact]
        public void Analyze_StopStart_LaterPickupAtTheSameDepot_StaysAPickupStop()
        {
            RecordingTree tree = BuildKscShuttleTree(deliveryWindow: DeliverAtA(dockUT: 2700.0, undockUT: 3000.0));
            RouteConnectionWindow again = LoadAtB(dockUT: 1800.0, undockUT: 1900.0);
            again.WindowId = "w-b-again";
            again.DockTransportResources = R(("Ore", 40.0), ("LiquidFuel", 80.0));
            again.UndockTransportResources = R(("Ore", 60.0), ("LiquidFuel", 80.0));
            again.DockEndpointResources = R(("Ore", 20.0));
            again.UndockEndpointResources = R(("Ore", 0.0));
            tree.Recordings["transit"].RouteConnectionWindows = new List<RouteConnectionWindow> { again };
            RouteConnectionWindow a = tree.Recordings["dockedA"].RouteConnectionWindows[0];
            a.DockTransportResources = R(("Ore", 60.0), ("LiquidFuel", 80.0));
            a.UndockTransportResources = R(("Ore", 5.0), ("LiquidFuel", 30.0));
            a.UndockEndpointResources = R(("Ore", 55.0), ("LiquidFuel", 50.0));

            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeTree(
                tree, RouteAnalysisLogMode.Diagnostic, StopAt("w-b"));

            Assert.True(result.IsEligible, $"got {result.Status} {result.TrimRefusalReason}");
            Assert.Equal(2, result.Stops.Count);
            Assert.Equal(DepotBPid, result.Stops[0].EndpointAtDock.VesselPersistentId);
            Assert.Equal(20.0, result.Stops[0].ResourceLoadManifest["Ore"], 6);
            Assert.Null(result.Stops[0].ResourceDeliveryManifest);
            Assert.Equal(55.0, result.Stops[1].ResourceDeliveryManifest["Ore"], 6);
            Assert.Equal(40.0, result.OriginDrawManifest["Ore"], 6);
        }

        // catches (C6): a run whose every stop is the start depot itself (load,
        // undock, redock, unload) is not a route.
        [Fact]
        public void Analyze_StopStart_EveryStopIsTheOrigin_Refused()
        {
            RecordingTree tree = BuildKscShuttleTree(deliveryWindow: DeliverAtA(pid: DepotBPid));

            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeTree(
                tree, RouteAnalysisLogMode.Diagnostic, StopAt("w-b"));

            Assert.False(result.IsEligible);
            Assert.Equal(RouteAnalysisStatus.NoDeliveryManifest, result.Status);
            Assert.Equal(RouteAnalysisEngine.TrimRefusal.EveryStopIsOrigin, result.TrimRefusalReason);
        }

        // catches (plan 2.2 rule 1): a grapple window offered as a start.
        [Fact]
        public void Analyze_StopStart_GrappleWindow_Refused()
        {
            RouteConnectionWindow grapple = LoadAtB();
            grapple.TransferKind = RouteConnectionKind.Grapple;
            RecordingTree tree = BuildKscShuttleTree(startWindow: grapple);

            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeTree(
                tree, RouteAnalysisLogMode.Diagnostic, StopAt("w-b"));

            Assert.False(result.IsEligible);
            Assert.Equal(RouteAnalysisStatus.MidRecordingStartTrimUnsupported, result.Status);
            Assert.Equal(RouteAnalysisEngine.TrimRefusal.StartWindowNotDockingPort, result.TrimRefusalReason);
            Assert.Equal(RouteStartKind.Stop, result.StartKind);
            Assert.Contains(logLines, l => l.Contains("RouteAnalysis trim refused")
                && l.Contains("reason=start-window-not-docking-port") && l.Contains("start=Stop:w-b"));
        }

        // catches (plan 2.2 rule 2): a start window that loaded nothing.
        [Fact]
        public void Analyze_StopStart_NoLoad_Refused()
        {
            RouteConnectionWindow parked = LoadAtB();
            parked.UndockTransportResources = R(("Ore", 0.0), ("LiquidFuel", 80.0));
            parked.UndockEndpointResources = R(("Ore", 40.0));
            RecordingTree tree = BuildKscShuttleTree(startWindow: parked);

            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeTree(
                tree, RouteAnalysisLogMode.Diagnostic, StopAt("w-b"));

            Assert.False(result.IsEligible);
            Assert.Equal(RouteAnalysisStatus.NoDeliveryManifest, result.Status);
            Assert.Equal(RouteAnalysisEngine.TrimRefusal.StartWindowNoLoad, result.TrimRefusalReason);
        }

        // catches (plan 2.2 rule 3): no later window keeps a delivery after the
        // clamp - here the last window is the start itself, and separately a
        // later window that delivers only Kerbin cargo.
        [Fact]
        public void Analyze_StopStart_NoLaterDelivery_Refused()
        {
            RecordingTree last = BuildKscShuttleTree();
            RouteAnalysisResult atLast = RouteAnalysisEngine.AnalyzeTree(
                last, RouteAnalysisLogMode.Diagnostic, StopAt("w-a"));
            Assert.Equal(RouteAnalysisEngine.TrimRefusal.NoLaterWindow, atLast.TrimRefusalReason);

            RouteConnectionWindow onlyKerbinFuel = DeliverAtA();
            onlyKerbinFuel.UndockTransportResources = R(("Ore", 40.0), ("LiquidFuel", 30.0));
            onlyKerbinFuel.UndockEndpointResources = R(("Ore", 0.0), ("LiquidFuel", 50.0));
            RecordingTree tree = BuildKscShuttleTree(deliveryWindow: onlyKerbinFuel);

            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeTree(
                tree, RouteAnalysisLogMode.Diagnostic, StopAt("w-b"));

            Assert.False(result.IsEligible);
            Assert.Equal(RouteAnalysisStatus.NoDeliveryManifest, result.Status);
            Assert.Equal(RouteAnalysisEngine.TrimRefusal.NoDeliveryAfterClamp, result.TrimRefusalReason);
        }

        // catches: a start window id that is not on the source path, and a start
        // whose undock overlaps the next dock.
        [Fact]
        public void Analyze_StopStart_UnknownOrOverlappingWindow_Refused()
        {
            RecordingTree tree = BuildKscShuttleTree();
            RouteAnalysisResult unknown = RouteAnalysisEngine.AnalyzeTree(
                tree, RouteAnalysisLogMode.Diagnostic, StopAt("w-nope"));
            Assert.Equal(RouteAnalysisStatus.MidRecordingStartTrimUnsupported, unknown.Status);
            Assert.Equal(RouteAnalysisEngine.TrimRefusal.StartWindowNotFound, unknown.TrimRefusalReason);

            RecordingTree overlap = BuildKscShuttleTree(startWindow: LoadAtB(undockUT: 2600.0));
            RouteAnalysisResult overlapping = RouteAnalysisEngine.AnalyzeTree(
                overlap, RouteAnalysisLogMode.Diagnostic, StopAt("w-b"));
            Assert.Equal(RouteAnalysisEngine.TrimRefusal.StartOverlapsNextDock, overlapping.TrimRefusalReason);
        }

        // catches (plan 2.2 rule 4): on a non-KSC tree the first window is already
        // the Default origin, so it is no separate start option.
        [Fact]
        public void Analyze_StopStart_IsTheDefaultOrigin_Refused()
        {
            RecordingTree tree = BuildKscShuttleTree(kscRoot: false);

            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeTree(
                tree, RouteAnalysisLogMode.Diagnostic, StopAt("w-b"));

            Assert.False(result.IsEligible);
            Assert.Equal(RouteAnalysisEngine.TrimRefusal.StartIsDefaultOrigin, result.TrimRefusalReason);
        }

        // catches: a mining start offered on a flight that mined nothing.
        [Fact]
        public void Analyze_HarvestStart_NothingMined_Refused()
        {
            RecordingTree tree = BuildKscShuttleTree();

            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeTree(
                tree, RouteAnalysisLogMode.Quiet,
                new RouteTrimChoice { Start = new RouteStartChoice { Kind = RouteStartKind.Harvest } });

            Assert.False(result.IsEligible);
            Assert.Equal(RouteAnalysisEngine.TrimRefusal.NoContributingHarvest, result.TrimRefusalReason);
            // A Quiet caller still gets the verdict line (rate-limited).
            Assert.Contains(logLines, l => l.Contains("RouteAnalysis trim refused")
                && l.Contains("reason=no-contributing-harvest"));
        }

        // catches (C7 through the analysis): stored parts follow the same clamp.
        [Fact]
        public void Analyze_StopStart_Inventory_ClampedPerKind()
        {
            RouteConnectionWindow b = LoadAtB();
            b.DockEndpointInventory = new List<InventoryPayloadItem> { Part("jetpack", 2, 2) };
            b.UndockTransportInventory = new List<InventoryPayloadItem> { Part("jetpack", 2, 2) };
            RouteConnectionWindow a = DeliverAtA();
            a.DockTransportInventory = new List<InventoryPayloadItem>
                { Part("jetpack", 2, 2), Part("drill", 1, 1) };
            a.UndockEndpointInventory = new List<InventoryPayloadItem>
                { Part("jetpack", 2, 2), Part("drill", 1, 1) };
            RecordingTree tree = BuildKscShuttleTree(startWindow: b, deliveryWindow: a);

            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeTree(
                tree, RouteAnalysisLogMode.Diagnostic, StopAt("w-b"));

            Assert.True(result.IsEligible, $"got {result.Status} {result.TrimRefusalReason}");
            InventoryPayloadItem delivered = Assert.Single(result.Stops[0].InventoryDeliveryManifest);
            Assert.Equal("jetpack", delivered.IdentityHash);
            Assert.Equal(2, delivered.Quantity);
            InventoryPayloadItem drawn = Assert.Single(result.OriginDrawInventory);
            Assert.Equal(2, drawn.Quantity);
        }

        // -----------------------------------------------------------------
        // Build (mirror of the Build_MidTree* cells on a launch-rooted tree with
        // a dropped stage and a parked transfer stage)
        // -----------------------------------------------------------------

        // catches: the span still rooting at the launch on a stop-start build.
        [Fact]
        public void Build_StopStart_SpanIsStartUndockToDock()
        {
            RouteBuilder.RouteBuildOutcome outcome = BuildStop(BuildKscShuttleTree());

            Assert.Null(outcome.RejectReason);
            Route route = outcome.Route;
            Assert.Equal(1000.0, route.TransitDuration);
            Assert.Equal(1000.0, route.DispatchInterval);
            Assert.Equal(1, route.CadenceMultiplier);
            Assert.Equal(StartUndockUT, route.DispatchWindowEpochUT);
            Assert.Equal(StartUndockUT + 1000.0, route.NextDispatchUT);
            Assert.Equal(StartUndockUT, route.LoopAnchorUT);
            Assert.Equal(StartUndockUT, route.RecordedOriginUndockUT);
            Assert.Equal(DeliveryDockUT, route.RecordedDockUT);
            Assert.Equal("dockedA", route.DockMemberRecordingId);
            Assert.Equal(RouteStartKind.Stop, route.StartKind);
            Assert.Equal("w-b", route.StartWindowId);
        }

        // catches: a KSC-rooted stop start keeping the KSC origin or the free
        // KSC cost; its origin is depot B and it pays the clamped draw.
        [Fact]
        public void Build_StopStart_OriginEndpointFromStartWindow()
        {
            RouteBuilder.RouteBuildOutcome outcome = BuildStop(BuildKscShuttleTree());

            Route route = outcome.Route;
            Assert.NotNull(route);
            Assert.False(route.IsKscOrigin);
            Assert.False(route.IsHarvestOrigin);
            Assert.Equal(DepotBPid, route.Origin.VesselPersistentId);
            Assert.Equal("Mun", route.Origin.BodyName);
            Assert.Single(route.CostManifest);
            Assert.Equal(30.0, route.CostManifest["Ore"], 6);
            RouteStop stop = Assert.Single(route.Stops);
            Assert.Equal(30.0, stop.DeliveryManifest["Ore"], 6);
            Assert.False(stop.DeliveryManifest.ContainsKey("LiquidFuel"));
            Assert.Contains(logLines, l => l.Contains("Built route") && l.Contains("origin=stop:pid=777"));
            Assert.Contains(logLines, l => l.Contains("Built route loop start")
                && l.Contains("startKind=Stop") && l.Contains("startWindow=w-b")
                && l.Contains("spanStartUT=1500") && l.Contains("cost=[Ore:30]"));
        }

        // catches: the pre-start stretch, the depot-B offshoot, the dropped stage
        // or the parked transfer stage leaking into the rendered selection.
        [Fact]
        public void Build_StopStart_ExcludedKeysDropEverythingBeforeTheStart()
        {
            RecordingTree tree = BuildKscShuttleTree();
            RouteBuilder.RouteBuildOutcome outcome = BuildStop(tree);

            Assert.NotNull(outcome.Route);
            HashSet<string> excluded = outcome.Route.ExcludedIntervalKeys;
            Assert.Contains("depotB", excluded);
            Assert.Contains("depotA", excluded);
            Assert.Contains("stage", excluded);
            Assert.Contains("xfer", excluded);
            Assert.True(RouteBackingMission.TryComputeSelectionSpan(
                tree, excluded, out double start, out double end));
            Assert.Equal(StartUndockUT, start, 3);
            Assert.Equal(DeliveryDockUT, end, 3);
        }

        // catches: the start window's carrier missing from SourceRefs; the
        // launch-to-dock path stays a source too (L4).
        [Fact]
        public void Build_StopStart_SourceRefsIncludeStartCarrier()
        {
            RouteBuilder.RouteBuildOutcome outcome = BuildStop(BuildKscShuttleTree());

            Assert.NotNull(outcome.Route);
            Assert.Contains("dockedB", outcome.Route.RecordingIds);
            Assert.Contains("dockedA", outcome.Route.RecordingIds);
            Assert.Contains(outcome.Route.SourceRefs, s => s.RecordingId == "dockedB");
        }

        // catches: a selection whose span disagrees with [start undock .. dock]
        // being built - a probe released in transit and recorded past the dock
        // stretches the span; the build fails closed.
        [Fact]
        public void Build_StopStart_SpanMismatch_Rejected()
        {
            RecordingTree tree = BuildKscShuttleTree();
            tree.AddOrReplaceRecording(Leg("probe", 9, "C5", 0, 2000.0, 9000.0));
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "probe-bp",
                Type = BranchPointType.JointBreak,
                UT = 2000.0,
                SplitCause = "DECOUPLE",
                ParentRecordingIds = new List<string> { "transit" },
                ChildRecordingIds = new List<string> { "probe" }
            });

            RouteBuilder.RouteBuildOutcome outcome = BuildStop(tree);

            Assert.Null(outcome.Route);
            Assert.Equal("origin-span-mismatch", outcome.RejectReason);
        }

        // catches: the depot-B offshoot starting a frame after the start undock
        // (its first background sample) refusing the route.
        [Fact]
        public void Build_StopStart_OffshootStartsAFrameLate_Builds()
        {
            RecordingTree tree = BuildKscShuttleTree();
            tree.Recordings["depotB"].ExplicitStartUT = StartUndockUT + 0.02;

            RouteBuilder.RouteBuildOutcome outcome = BuildStop(tree);

            Assert.NotNull(outcome.Route);
            Assert.Contains("depotB", outcome.Route.ExcludedIntervalKeys);
            Assert.Equal(StartUndockUT, outcome.Route.RecordedOriginUndockUT);
        }

        // catches: a stop-start build with no tree falling back to a launch span.
        [Fact]
        public void Build_StopStart_NullTree_Rejected()
        {
            RecordingTree tree = BuildKscShuttleTree();
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(
                tree, RouteAnalysisLogMode.Diagnostic, StopAt("w-b"));

            RouteBuilder.RouteBuildOutcome outcome = RouteBuilder.BuildRoute(
                analysis, null, Inputs(), Game.Modes.SANDBOX);

            Assert.Null(outcome.Route);
            Assert.Equal("origin-window-unresolvable", outcome.RejectReason);
        }

        // catches: a choice that disagrees with the analysis it is built from.
        [Fact]
        public void Build_StopStart_ChoiceMismatch_Rejected()
        {
            RecordingTree tree = BuildKscShuttleTree();
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(
                tree, RouteAnalysisLogMode.Diagnostic, StopAt("w-b"));

            RouteBuilder.RouteBuildOutcome outcome = RouteBuilder.BuildRoute(
                analysis, tree, Inputs(), Game.Modes.SANDBOX,
                trim: new RouteTrimChoice { Start = new RouteStartChoice { Kind = RouteStartKind.Default } });

            Assert.Null(outcome.Route);
            Assert.Equal("trim-choice-mismatch", outcome.RejectReason);
        }

        // catches: an explicit Default choice changing a Default build (the KSC
        // shuttle stays launch-rooted, KSC-free and unclamped).
        [Fact]
        public void Build_ExplicitDefaultChoice_SameAsNoChoice()
        {
            RecordingTree tree = BuildKscShuttleTree(withStages: false);
            var defaultChoice = new RouteTrimChoice
                { Start = new RouteStartChoice { Kind = RouteStartKind.Default } };
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(
                tree, RouteAnalysisLogMode.Diagnostic, defaultChoice);

            RouteBuilder.RouteBuildOutcome plain = RouteBuilder.BuildRoute(
                analysis, tree, Inputs(3000.0), Game.Modes.SANDBOX, idFactory: () => "fixed");
            RouteBuilder.RouteBuildOutcome withChoice = RouteBuilder.BuildRoute(
                analysis, tree, Inputs(3000.0), Game.Modes.SANDBOX, idFactory: () => "fixed",
                trim: defaultChoice);

            Assert.NotNull(plain.Route);
            Assert.True(plain.Route.IsKscOrigin);
            Assert.Equal(RouteStartKind.Default, plain.Route.StartKind);
            Assert.Equal(-1.0, plain.Route.RecordedOriginUndockUT);
            var a = new ConfigNode("ROUTE");
            var b = new ConfigNode("ROUTE");
            plain.Route.SerializeInto(a);
            withChoice.Route.SerializeInto(b);
            Assert.Equal(a.ToString(), b.ToString());
            Assert.False(a.HasValue("startKind"));
            Assert.DoesNotContain(logLines, l => l.Contains("Built route loop start"));
        }

        // -----------------------------------------------------------------
        // Backing mission
        // -----------------------------------------------------------------

        // catches: the M-MIS-9 freeze not re-deriving the stop-start exclusions -
        // a renumbered key of the parked transfer stage must come back excluded.
        [Fact]
        public void AutoExclude_StopStartRoute_RederivesPreStartSeparations()
        {
            RecordingTree tree = BuildKscShuttleTree();
            Route route = BuildStop(tree).Route;
            Assert.NotNull(route);
            route.ExcludedIntervalKeys.Remove("xfer");

            HashSet<string> auto = RouteBackingMission.ComputeAutoExcludedNewIntervalKeys(tree, route);

            Assert.Contains("xfer", auto);
        }

        // catches: the stop-start exclusions reaching a Default route.
        [Fact]
        public void AutoExclude_DefaultRoute_NoStopStartProng()
        {
            RecordingTree tree = BuildKscShuttleTree();
            Route route = BuildStop(tree).Route;
            Assert.NotNull(route);
            route.ExcludedIntervalKeys.Remove("xfer");
            route.StartKind = RouteStartKind.Default;

            HashSet<string> auto = RouteBackingMission.ComputeAutoExcludedNewIntervalKeys(tree, route);

            Assert.DoesNotContain("xfer", auto);
        }

        // catches: the intermediate-stop depot offshoot of a multi-stop stop start
        // staying drawn (it would stretch the span past the last dock); the undocks
        // are read from the tree between the start and the loop's last dock.
        [Fact]
        public void StopStartExclusion_IntermediateDepotOffshoot_Excluded()
        {
            RecordingTree tree = BuildKscShuttleTree(thirdStop: true);

            HashSet<string> toA = RouteBackingMission.ComputeStopStartExcludedIntervalKeys(
                tree, StartUndockUT, DeliveryDockUT, out _);
            HashSet<string> toC = RouteBackingMission.ComputeStopStartExcludedIntervalKeys(
                tree, StartUndockUT, ThirdDockUT, out _);

            Assert.DoesNotContain("depotA", toA);
            Assert.Contains("depotA", toC);
            Assert.Contains("xfer", toC);
            Assert.Contains("stage", toC);
            Assert.DoesNotContain(toC, k => k.StartsWith("transit", StringComparison.Ordinal));
            Assert.DoesNotContain(toC, k => k.StartsWith("survivor", StringComparison.Ordinal));
            Assert.DoesNotContain("depotC", toC);
        }

        // The finding-2 tree: three stops, depot A receives only Kerbin fuel (a stop
        // start at w-b clamps it away, though the transport still docks there in the
        // recording), depot C receives the Ore, and depot A's own leg lives on long
        // after the undock (a real depot is recorded to the end of the mission).
        internal static RecordingTree BuildDroppedMiddleStopTree()
        {
            RecordingTree tree = BuildKscShuttleTree(deliveryWindow: KerbinFuelOnlyAtA(),
                thirdStop: true, thirdWindow: OreAtC());
            tree.Recordings["depotA"].ExplicitEndUT = 60000.0;
            return tree;
        }

        // catches (review finding 2): a stop the clamp drops leaving its depot
        // offshoot drawn, so the build refused a start the analysis offered
        // (origin-span-mismatch, span end 60000 vs the dock at 3500).
        [Fact]
        public void Build_StopStart_ClampDropsTheMiddleStop_DepotOffshootExcludedAndBuilds()
        {
            RecordingTree tree = BuildDroppedMiddleStopTree();
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(
                tree, RouteAnalysisLogMode.Diagnostic, StopAt("w-b"));
            Assert.True(analysis.IsEligible, $"got {analysis.Status} {analysis.TrimRefusalReason}");
            RouteAnalysisStop only = Assert.Single(analysis.Stops);
            Assert.Equal("w-c", only.ConnectionWindow.WindowId);
            Assert.Null(analysis.EndWindowId);

            RouteBuilder.RouteBuildOutcome outcome = BuildStop(tree, interval: 3000.0);

            Assert.True(outcome.Route != null, "reject " + outcome.RejectReason);
            Route route = outcome.Route;
            Assert.Equal(ThirdDockUT, route.RecordedDockUT);
            Assert.Equal(ThirdDockUT - StartUndockUT, route.TransitDuration);
            Assert.Contains("depotA", route.ExcludedIntervalKeys);
            Assert.Null(route.EndWindowId);
            Assert.True(RouteBackingMission.TryComputeSelectionSpan(
                tree, route.ExcludedIntervalKeys, out double start, out double end));
            Assert.Equal(StartUndockUT, start, 3);
            Assert.Equal(ThirdDockUT, end, 3);
        }

        // catches (review finding 2, M-MIS-9 freeze): the auto-exclude prong reading
        // the kept stops, so a dropped stop's depot offshoot would draw again.
        [Fact]
        public void AutoExclude_StopStart_ClampDroppedMiddleStop_RederivesItsDepotOffshoot()
        {
            RecordingTree tree = BuildDroppedMiddleStopTree();
            Route route = BuildStop(tree, interval: 3000.0).Route;
            Assert.NotNull(route);
            Assert.Single(route.Stops);
            route.ExcludedIntervalKeys.Remove("depotA");

            HashSet<string> auto = RouteBackingMission.ComputeAutoExcludedNewIntervalKeys(tree, route);

            Assert.Contains("depotA", auto);
        }

        // catches (review finding 2, mining start): the harvest-start exclusions not
        // cutting an intermediate depot's offshoot the route never visits.
        [Fact]
        public void HarvestStartExclusion_IntermediateDepotOffshoot_ReadFromTheTree()
        {
            RecordingTree tree = BuildDroppedMiddleStopTree();

            HashSet<string> keys = RouteBackingMission.ComputeHarvestStartExcludedIntervalKeys(
                tree, 2000.0, new List<string> { "dockedC" }, ThirdDockUT);

            Assert.Contains("depotA", keys);
            Assert.Contains("depotB", keys);
            Assert.DoesNotContain(keys, k => k.StartsWith("transit", StringComparison.Ordinal));
            Assert.DoesNotContain(keys, k => k.StartsWith("survivor", StringComparison.Ordinal));
        }

        // The PR #3177 shape at an intermediate stop: the docked recording keeps the
        // STATION's identity (the undock lists the station first, the continuing
        // vessel), so the transport's line follows the station out of the undock (the
        // station's leg is a /segN interval of the carrier line) and the transport's
        // continuation heads a new line. At the start stop the transport keeps its
        // identity, so the carrier line is found as usual. No chain ids, branch points
        // by id.
        //   launchC  C [111..155]    -> dock0 (the start: loads)
        //   dockedB  C [155..212]    -> undock0: stationB (B, peels), transC (C)
        //   transC   C [212..274]    -> dock1 (the intermediate stop)
        //   dockedA  A [274..335]    -> undock1: stationA (A, lives on), transD (C)
        //   transD   C [335..400]    -> dock2 (the last stop)
        //   dockedD  C [400..450]    -> undock2: tailC (C), stationD (D)
        private static RecordingTree BuildStationIdentityThreeDockTree()
        {
            Recording Rec(string id, string vessel, uint pid, double start, double end,
                string parentBp, string childBp)
            {
                return new Recording
                {
                    RecordingId = id, TreeId = "tree-dominant", VesselName = vessel, VesselPersistentId = pid,
                    StartBodyName = "Mun", ExplicitStartUT = start, ExplicitEndUT = end,
                    ParentBranchPointId = parentBp, ChildBranchPointId = childBp
                };
            }
            BranchPoint Bp(string id, BranchPointType type, string parent, string[] children, double ut)
            {
                return new BranchPoint
                {
                    Id = id, Type = type, UT = ut,
                    SplitCause = type == BranchPointType.Undock ? "UNDOCK" : null,
                    ParentRecordingIds = new List<string> { parent },
                    ChildRecordingIds = new List<string>(children)
                };
            }
            var tree = new RecordingTree { Id = "tree-dominant", RootRecordingId = "launchC" };
            foreach (Recording r in new[]
            {
                Rec("launchC", "C", 1, 111, 155, null, "bp-dock0"),
                Rec("dockedB", "C", 1, 155, 212, "bp-dock0", "bp-undock0"),
                Rec("stationB", "B", 2, 212.5, 227, "bp-undock0", null),
                Rec("transC", "C", 1, 212, 274, "bp-undock0", "bp-dock1"),
                Rec("dockedA", "A", 3, 274, 335, "bp-dock1", "bp-undock1"),
                Rec("stationA", "A", 3, 335.5, 60000, "bp-undock1", null),
                Rec("transD", "C", 1, 335, 400, "bp-undock1", "bp-dock2"),
                Rec("dockedD", "C", 1, 400, 450, "bp-dock2", "bp-undock2"),
                Rec("tailC", "C", 1, 450, 470, "bp-undock2", null),
                Rec("stationD", "D", 4, 450.5, 460, "bp-undock2", null)
            })
                tree.Recordings[r.RecordingId] = r;
            tree.BranchPoints.Add(Bp("bp-dock0", BranchPointType.Dock, "launchC", new[] { "dockedB" }, 155));
            tree.BranchPoints.Add(Bp("bp-undock0", BranchPointType.Undock, "dockedB", new[] { "transC", "stationB" }, 212));
            tree.BranchPoints.Add(Bp("bp-dock1", BranchPointType.Dock, "transC", new[] { "dockedA" }, 274));
            tree.BranchPoints.Add(Bp("bp-undock1", BranchPointType.Undock, "dockedA", new[] { "stationA", "transD" }, 335));
            tree.BranchPoints.Add(Bp("bp-dock2", BranchPointType.Dock, "transD", new[] { "dockedD" }, 400));
            tree.BranchPoints.Add(Bp("bp-undock2", BranchPointType.Undock, "dockedD", new[] { "tailC", "stationD" }, 450));
            return tree;
        }

        // catches (review finding 2): the intermediate station's leg missed when it is
        // a /segN interval of the carrier line (RootsAtUndockChild alone matches only
        // an interval the station leg heads, and the carrier check keeps the line),
        // stretching the span to 60000.
        [Fact]
        public void StopStartExclusion_StationIdentityLeg_SegIntervalExcluded()
        {
            RecordingTree tree = BuildStationIdentityThreeDockTree();
            MissionStructure structure = MissionStructureBuilder.Build(tree);
            List<MissionCompositionNode> roots = MissionCompositionBuilder.Build(structure);
            RouteBackingMission.CollectSpanOffshoots(tree, structure, roots, 213.0, 400.0,
                out HashSet<string> legs, out HashSet<string> stationKeys, out int ambiguous);
            Assert.Equal(0, ambiguous);
            Assert.Contains("stationA", legs);
            Assert.DoesNotContain("transD", legs);
            Assert.NotEmpty(stationKeys);
            Assert.DoesNotContain(stationKeys, k => k.StartsWith("stationA", StringComparison.Ordinal));

            // The builder's composition for a stop start: the end trim, the start trim
            // and the stop-start exclusions.
            HashSet<string> excluded = RouteBackingMission.ComputeExcludedIntervalKeys(tree, 400.0, 111.0);
            excluded.UnionWith(RouteBackingMission.ComputeStartExcludedIntervalKeys(tree, 212.0));
            excluded.UnionWith(RouteBackingMission.ComputeStopStartExcludedIntervalKeys(tree, 212.0, 400.0, out _));

            Assert.True(stationKeys.IsSubsetOf(excluded), "station keys not excluded");
            Assert.True(RouteBackingMission.TryComputeSelectionSpan(tree, excluded, out double start, out double end));
            Assert.True(Math.Abs(end - 400.0) < 1e-3, "end=" + end.ToString("R", CultureInfo.InvariantCulture)
                + " excluded=[" + string.Join(",", excluded) + "] stationKeys=[" + string.Join(",", stationKeys)
                + "] legs=[" + string.Join(",", legs) + "] stopKeys=["
                + string.Join(",", RouteBackingMission.ComputeStopStartExcludedIntervalKeys(tree, 212.0, 400.0, out _)) + "]");
            Assert.True(Math.Abs(start - 212.0) < 1.0, "start " + start.ToString("R", CultureInfo.InvariantCulture));
            // The transporter's own leg after the intermediate undock stays drawn.
            Assert.DoesNotContain("transD", excluded);
        }

        // -----------------------------------------------------------------
        // End choice (the loop ends at an earlier stop than the last)
        // -----------------------------------------------------------------

        internal static RouteTrimChoice EndAt(string endWindowId, string startWindowId = null)
        {
            RouteTrimChoice choice = startWindowId == null
                ? new RouteTrimChoice { Start = new RouteStartChoice { Kind = RouteStartKind.Default } }
                : StopAt(startWindowId);
            choice.EndWindowId = endWindowId;
            return choice;
        }

        // catches: an end choice on the automatic start still visiting the stop
        // after the end window, or an end-only choice being read as untrimmed.
        [Fact]
        public void Analyze_EndChoice_DefaultStart_ThreeStops_EndsAtTheMiddleStop()
        {
            RecordingTree tree = BuildKscShuttleTree(withStages: false, thirdStop: true);

            RouteAnalysisResult whole = RouteAnalysisEngine.AnalyzeTree(tree);
            Assert.True(whole.IsEligible, $"got {whole.Status}");
            Assert.Equal(3, whole.Stops.Count);
            Assert.Null(whole.EndWindowId);

            Assert.False(RouteTrimChoice.IsDefaultChoice(EndAt("w-a")));
            RouteAnalysisResult trimmed = RouteAnalysisEngine.AnalyzeTree(
                tree, RouteAnalysisLogMode.Diagnostic, EndAt("w-a"));

            Assert.True(trimmed.IsEligible, $"got {trimmed.Status} {trimmed.TrimRefusalReason}");
            Assert.Equal(RouteStartKind.Default, trimmed.StartKind);
            Assert.Equal("w-a", trimmed.EndWindowId);
            Assert.Equal(2, trimmed.Stops.Count);
            Assert.Equal("w-b", trimmed.Stops[0].ConnectionWindow.WindowId);
            Assert.Equal("w-a", trimmed.Stops[1].ConnectionWindow.WindowId);
            Assert.DoesNotContain(trimmed.Stops, st => st.ConnectionWindow.WindowId == "w-c");
            Assert.Contains(logLines, l => l.Contains("[Route]")
                && l.Contains("RouteAnalysis trim eligible windowsAfterEnd=1 stops=2")
                && l.Contains("start=Default end=w-a"));
        }

        // catches: an end choice on a stop start ignored (the clamp still paying
        // depot C) or the origin still debited for cargo past the end.
        [Fact]
        public void Analyze_EndChoice_StopStart_ThreeStops_DropsTheLaterStop()
        {
            RecordingTree tree = BuildKscShuttleTree(thirdStop: true);

            RouteAnalysisResult toTheEnd = RouteAnalysisEngine.AnalyzeTree(
                tree, RouteAnalysisLogMode.Diagnostic, StopAt("w-b"));
            Assert.True(toTheEnd.IsEligible, $"got {toTheEnd.Status} {toTheEnd.TrimRefusalReason}");
            Assert.Equal(2, toTheEnd.Stops.Count);
            Assert.Equal(10.0, toTheEnd.Stops[1].ResourceDeliveryManifest["Ore"], 6);
            Assert.Equal(40.0, toTheEnd.OriginDrawManifest["Ore"], 6);

            RouteAnalysisResult trimmed = RouteAnalysisEngine.AnalyzeTree(
                tree, RouteAnalysisLogMode.Diagnostic, EndAt("w-a", startWindowId: "w-b"));

            Assert.True(trimmed.IsEligible, $"got {trimmed.Status} {trimmed.TrimRefusalReason}");
            Assert.Equal(RouteStartKind.Stop, trimmed.StartKind);
            Assert.Equal("w-a", trimmed.EndWindowId);
            RouteAnalysisStop stop = Assert.Single(trimmed.Stops);
            Assert.Equal("w-a", stop.ConnectionWindow.WindowId);
            Assert.Equal(30.0, trimmed.OriginDrawManifest["Ore"], 6);
        }

        // catches: an end window that is not on the path, or that does not come
        // after the start, building a route anyway.
        [Fact]
        public void Analyze_EndChoice_Refusals()
        {
            RecordingTree tree = BuildKscShuttleTree(thirdStop: true);

            RouteAnalysisResult unknown = RouteAnalysisEngine.AnalyzeTree(
                tree, RouteAnalysisLogMode.Diagnostic, EndAt("w-nope"));
            Assert.False(unknown.IsEligible);
            Assert.Equal(RouteAnalysisEngine.TrimRefusal.EndWindowNotFound, unknown.TrimRefusalReason);
            Assert.Equal("w-nope", unknown.EndWindowId);

            RouteAnalysisResult atStart = RouteAnalysisEngine.AnalyzeTree(
                tree, RouteAnalysisLogMode.Diagnostic, EndAt("w-b", startWindowId: "w-b"));
            Assert.False(atStart.IsEligible);
            Assert.Equal(RouteAnalysisEngine.TrimRefusal.EndNotAfterStart, atStart.TrimRefusalReason);

            RouteAnalysisResult beforeStart = RouteAnalysisEngine.AnalyzeTree(
                tree, RouteAnalysisLogMode.Diagnostic, EndAt("w-b", startWindowId: "w-a"));
            Assert.False(beforeStart.IsEligible);
            Assert.Equal(RouteAnalysisEngine.TrimRefusal.EndNotAfterStart, beforeStart.TrimRefusalReason);
            Assert.Contains(logLines, l => l.Contains("RouteAnalysis trim refused reason=end-not-after-start"));
        }

        // catches: the built route still clocked to the last stop's dock, a
        // stop after the end still rendered, or the end window not persisted.
        [Fact]
        public void Build_EndChoice_DefaultStart_SpanEndsAtTheEndStopsDock()
        {
            RecordingTree tree = BuildKscShuttleTree(withStages: false, thirdStop: true);
            RouteTrimChoice choice = EndAt("w-a");
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(
                tree, RouteAnalysisLogMode.Diagnostic, choice);

            RouteBuilder.RouteBuildOutcome outcome = RouteBuilder.BuildRoute(
                analysis, tree, Inputs(3000.0), Game.Modes.SANDBOX, trim: choice);

            Assert.Null(outcome.RejectReason);
            Route route = outcome.Route;
            Assert.Equal(2, route.Stops.Count);
            Assert.Equal(DeliveryDockUT, route.RecordedDockUT);
            Assert.Equal("w-a", route.EndWindowId);
            Assert.Equal(RouteStartKind.Default, route.StartKind);
            Assert.True(route.IsKscOrigin);
            // Everything from the end stop's dock on is out of the render; an
            // earlier depot offshoot (depotB, to 2600) stays, as on an untrimmed
            // Default multi-stop route.
            Assert.Contains("depotA", route.ExcludedIntervalKeys);
            Assert.Contains("depotC", route.ExcludedIntervalKeys);
            Assert.DoesNotContain("depotB", route.ExcludedIntervalKeys);
            Assert.Contains(logLines, l => l.Contains("Built route loop end")
                && l.Contains("endWindow=w-a") && l.Contains("spanEndUT=2500"));

            var node = new ConfigNode("ROUTE");
            route.SerializeInto(node);
            Assert.Equal("w-a", node.GetValue("endWindowId"));
            Assert.False(node.HasValue("startKind"));
        }

        // catches: a stop start with an end choice not spanning
        // [start undock .. end stop's dock].
        [Fact]
        public void Build_EndChoice_StopStart_SpanIsStartUndockToEndDock()
        {
            RecordingTree tree = BuildKscShuttleTree(thirdStop: true);
            RouteTrimChoice choice = EndAt("w-a", startWindowId: "w-b");
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(
                tree, RouteAnalysisLogMode.Diagnostic, choice);

            RouteBuilder.RouteBuildOutcome outcome = RouteBuilder.BuildRoute(
                analysis, tree, Inputs(), Game.Modes.SANDBOX, trim: choice);

            Assert.Null(outcome.RejectReason);
            Route route = outcome.Route;
            Assert.Single(route.Stops);
            Assert.Equal(StartUndockUT, route.RecordedOriginUndockUT);
            Assert.Equal(DeliveryDockUT, route.RecordedDockUT);
            Assert.Equal("w-b", route.StartWindowId);
            Assert.Equal("w-a", route.EndWindowId);
            Assert.Equal(30.0, route.CostManifest["Ore"], 6);
        }

        // catches: a build handed an analysis made for another end choice.
        [Fact]
        public void Build_EndChoice_Mismatch_Rejected()
        {
            RecordingTree tree = BuildKscShuttleTree(withStages: false, thirdStop: true);
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(
                tree, RouteAnalysisLogMode.Diagnostic, EndAt("w-a"));

            RouteBuilder.RouteBuildOutcome outcome = RouteBuilder.BuildRoute(
                analysis, tree, Inputs(), Game.Modes.SANDBOX, trim: EndAt("w-c"));

            Assert.Null(outcome.Route);
            Assert.Equal("trim-choice-mismatch", outcome.RejectReason);
        }

        // -----------------------------------------------------------------
        // The loop's end stop (review findings 1 and 3)
        // -----------------------------------------------------------------

        // catches (finding 1): a Default-start run ending at the pickup-only stop
        // (a route that delivers nothing) analysed eligible, while the untrimmed
        // analysis of the same tree is untouched.
        [Fact]
        public void Analyze_DefaultStart_EndAtAPickupOnlyStop_Refused()
        {
            RecordingTree tree = BuildKscShuttleTree();

            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeTree(
                tree, RouteAnalysisLogMode.Diagnostic, EndAt("w-b"));

            Assert.False(result.IsEligible);
            Assert.Equal(RouteAnalysisStatus.NoDeliveryManifest, result.Status);
            Assert.Equal(RouteAnalysisEngine.TrimRefusal.EndStopDeliversNothing, result.TrimRefusalReason);
            Assert.Contains(logLines, l => l.Contains("RouteAnalysis trim refused reason=end-stop-delivers-nothing"));
            Assert.Equal("A route must end at a stop that receives cargo.",
                RouteTrimRefusals.Sentence(result.TrimRefusalReason));

            RouteAnalysisResult whole = RouteAnalysisEngine.AnalyzeTree(tree);
            Assert.True(whole.IsEligible, $"got {whole.Status}");
            Assert.Equal(2, whole.Stops.Count);
        }

        // catches (finding 1): a stop start whose last kept stop only picks up,
        // with the end asked for or left to the flight, building a route that ends
        // by loading cargo it never delivers.
        [Fact]
        public void Analyze_StopStart_EndsAtAPickupOnlyStop_Refused()
        {
            RecordingTree tree = BuildKscShuttleTree(thirdStop: true, thirdWindow: PickupOnlyAtC());

            RouteAnalysisResult implicitEnd = RouteAnalysisEngine.AnalyzeTree(
                tree, RouteAnalysisLogMode.Diagnostic, StopAt("w-b"));
            Assert.False(implicitEnd.IsEligible);
            Assert.Equal(RouteAnalysisEngine.TrimRefusal.EndStopDeliversNothing, implicitEnd.TrimRefusalReason);

            RouteAnalysisResult explicitEnd = RouteAnalysisEngine.AnalyzeTree(
                tree, RouteAnalysisLogMode.Diagnostic, EndAt("w-c", startWindowId: "w-b"));
            Assert.False(explicitEnd.IsEligible);
            Assert.Equal(RouteAnalysisEngine.TrimRefusal.EndStopDeliversNothing, explicitEnd.TrimRefusalReason);

            RouteAnalysisResult defaultEnd = RouteAnalysisEngine.AnalyzeTree(
                tree, RouteAnalysisLogMode.Diagnostic, EndAt("w-c"));
            Assert.Equal(RouteAnalysisEngine.TrimRefusal.EndStopDeliversNothing, defaultEnd.TrimRefusalReason);

            RouteAnalysisResult atA = RouteAnalysisEngine.AnalyzeTree(
                tree, RouteAnalysisLogMode.Diagnostic, EndAt("w-a", startWindowId: "w-b"));
            Assert.True(atA.IsEligible, $"got {atA.Status} {atA.TrimRefusalReason}");
        }

        // catches (finding 1): an explicit end whose stop the clamp drops (it
        // receives only Kerbin cargo) analysed as a route ending at an earlier stop.
        [Fact]
        public void Analyze_StopStart_ExplicitEndTheClampDrops_Refused()
        {
            RecordingTree tree = BuildKscShuttleTree(thirdStop: true, thirdWindow: KerbinFuelOnlyAtC());

            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeTree(
                tree, RouteAnalysisLogMode.Diagnostic, EndAt("w-c", startWindowId: "w-b"));

            Assert.False(result.IsEligible);
            Assert.Equal(RouteAnalysisEngine.TrimRefusal.EndStopDeliversNothing, result.TrimRefusalReason);
        }

        // catches (finding 3): the clamp dropping the flight's last stop leaving the
        // stored end empty while the loop ends at an earlier stop, so the stored choice
        // would rebuild a different route.
        [Fact]
        public void Build_StopStart_ClampDropsTheLastStop_EndIsDerivedAndStored()
        {
            RecordingTree tree = BuildKscShuttleTree(thirdStop: true, thirdWindow: KerbinFuelOnlyAtC());

            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(
                tree, RouteAnalysisLogMode.Diagnostic, StopAt("w-b"));

            Assert.True(analysis.IsEligible, $"got {analysis.Status} {analysis.TrimRefusalReason}");
            Assert.Equal("w-a", analysis.EndWindowId);
            Assert.True(analysis.EndWindowDerived);
            RouteAnalysisStop only = Assert.Single(analysis.Stops);
            Assert.Equal("w-a", only.ConnectionWindow.WindowId);
            Assert.Contains(logLines, l => l.Contains("RouteAnalysis trim loop end derived endWindow=w-a"));

            Route fromNoEnd = RouteBuilder.BuildRoute(analysis, tree, Inputs(), Game.Modes.SANDBOX,
                idFactory: () => "fixed", trim: StopAt("w-b")).Route;
            Assert.NotNull(fromNoEnd);
            Assert.Equal("w-a", fromNoEnd.EndWindowId);
            Assert.Equal(DeliveryDockUT, fromNoEnd.RecordedDockUT);

            RouteTrimChoice stored = RouteTrimService.CurrentChoice(fromNoEnd);
            Assert.Equal("w-a", stored.EndWindowId);
            RouteAnalysisResult again = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Diagnostic, stored);
            Assert.True(again.IsEligible);
            Assert.False(again.EndWindowDerived);
            Route fromStored = RouteBuilder.BuildRoute(again, tree, Inputs(), Game.Modes.SANDBOX,
                idFactory: () => "fixed", trim: stored).Route;
            Assert.NotNull(fromStored);
            fromNoEnd.CreatedUT = fromStored.CreatedUT = 0.0;
            var a = new ConfigNode("ROUTE");
            var b = new ConfigNode("ROUTE");
            fromNoEnd.SerializeInto(a);
            fromStored.SerializeInto(b);
            Assert.Equal(b.ToString(), a.ToString());
        }

        // catches (finding 3): the builder accepting a derived end for a choice that
        // named another end, or refusing the derived end for a choice that named none.
        [Fact]
        public void TrimChoiceMatchesAnalysis_DerivedEnd()
        {
            var analysis = new RouteAnalysisResult
            {
                StartKind = RouteStartKind.Stop,
                StartWindowId = "w-b",
                EndWindowId = "w-a",
                EndWindowDerived = true
            };
            Assert.True(RouteBuilder.TrimChoiceMatchesAnalysis(StopAt("w-b"), analysis));
            Assert.True(RouteBuilder.TrimChoiceMatchesAnalysis(EndAt("w-a", startWindowId: "w-b"), analysis));
            Assert.False(RouteBuilder.TrimChoiceMatchesAnalysis(EndAt("w-c", startWindowId: "w-b"), analysis));
            analysis.EndWindowDerived = false;
            Assert.False(RouteBuilder.TrimChoiceMatchesAnalysis(StopAt("w-b"), analysis));
        }
    }
}
