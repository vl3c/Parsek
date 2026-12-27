using System;
using System.Collections.Generic;
using System.Globalization;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// The pure visit rule (todo ROUTES-FINISH-1-0-6 item A7,
    /// <c>docs/dev/done/plans/plan-route-repeated-docking.md</c> 5.1): every clause of the fold,
    /// the grouping and the net cargo of a visit.
    /// </summary>
    [Collection("Sequential")]
    public class RouteVisitsTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public RouteVisitsTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ResourceTransferability.ResetForTesting();
        }

        public void Dispose()
        {
            ResourceTransferability.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private const uint ShipPart = 7002;
        private const uint StationPid = 9101;
        private const uint StationRoot = 9102;
        private const uint StationPart = 9103;

        private static RouteConnectionWindow W(
            string id, double dockUT, double undockUT,
            uint pid = StationPid, uint root = StationRoot, uint part = StationPart,
            uint shipPart = ShipPart,
            RouteConnectionKind kind = RouteConnectionKind.DockingPort,
            string body = "Mun", double lat = 1.0, double lon = 2.0, bool surface = true)
        {
            return new RouteConnectionWindow
            {
                WindowId = id,
                DockUT = dockUT,
                UndockUT = undockUT,
                TransferTargetVesselPid = pid,
                EndpointRootPartUId = root,
                TransferKind = kind,
                TransportPartPersistentIds = new List<uint> { shipPart },
                EndpointPartPersistentIds = part != 0 ? new List<uint> { part } : null,
                EndpointAtDock = new RouteEndpoint
                {
                    VesselPersistentId = pid,
                    BodyName = body,
                    Latitude = lat,
                    Longitude = lon,
                    Altitude = 3.0,
                    IsSurface = surface
                },
                TransferEndpointSituation = surface ? 1 : 4
            };
        }

        private static RouteHarvestWindow Mine(double startUT, double endUT, string resource = "Ore", double gain = 50.0)
        {
            return new RouteHarvestWindow
            {
                WindowId = "mine",
                StartUT = startUT,
                EndUT = endUT,
                StartTransportResources = new Dictionary<string, ResourceAmount>
                {
                    [resource] = new ResourceAmount { amount = 0.0, maxAmount = 1000.0 }
                },
                EndTransportResources = new Dictionary<string, ResourceAmount>
                {
                    [resource] = new ResourceAmount { amount = gain, maxAmount = 1000.0 }
                }
            };
        }

        private static string Fold(
            RouteConnectionWindow earlier, RouteConnectionWindow later, IList<RouteHarvestWindow> mining)
        {
            return RouteVisits.FoldRefusal(
                earlier, later, RouteAnalysisEngine.VisitMinedSpans(mining),
                RouteAnalysisEngine.VisitBodyRadiusMeters);
        }

        private static bool SamePlace(RouteEndpoint? a, RouteEndpoint? b)
        {
            return RouteVisits.IsSamePlace(a, b, RouteAnalysisEngine.VisitBodyRadiusMeters);
        }

        [Fact]
        public void PlaceTolerance_IsTheEndpointResolverRadius()
        {
            Assert.Equal(RouteOrchestrator.SurfaceProximityRadiusMeters, RouteVisits.SurfacePlaceToleranceMeters);
        }

        [Fact]
        public void Place_WithoutARadius_ComparesDegrees()
        {
            // 0.01 degree is inside 100 m on the Mun but outside the degree tolerance.
            Assert.False(RouteVisits.IsSamePlace(
                W("a", 0, 1).EndpointAtDock, W("b", 2, 3, lat: 1.01).EndpointAtDock));
        }

        // ---------------------------------------------------------------
        // Clause 1: same vessel
        // ---------------------------------------------------------------

        [Fact]
        public void Fold_SameRootPartId_Folds()
        {
            Assert.Null(Fold(W("a", 100, 160), W("b", 300, 360), null));
        }

        [Fact]
        public void Fold_DifferentRootPartId_IsAnotherVessel()
        {
            Assert.Equal(RouteVisits.ReasonOtherVessel, Fold(
                W("a", 100, 160), W("b", 300, 360, root: 9999), null));
        }

        // The root id wins over a shared pid: two vessels of one craft file.
        [Fact]
        public void Fold_SamePidDifferentRoot_IsAnotherVessel()
        {
            Assert.Equal(RouteVisits.VesselMatch.Different,
                RouteVisits.MatchVessel(W("a", 100, 160), W("b", 300, 360, root: 9999)));
        }

        [Fact]
        public void Fold_NoRootSamePidIntersectingParts_Folds()
        {
            Assert.Null(Fold(
                W("a", 100, 160, root: 0), W("b", 300, 360, root: 0), null));
        }

        [Fact]
        public void Fold_OneRootMissing_FallsBackToPidAndParts()
        {
            Assert.Null(Fold(W("a", 100, 160, root: 0), W("b", 300, 360), null));
        }

        [Fact]
        public void Fold_NoRootSamePidNoPartSets_IsInDoubt()
        {
            Assert.Equal(RouteVisits.ReasonIdentity, Fold(
                W("a", 100, 160, root: 0, part: 0), W("b", 300, 360, root: 0, part: 0), null));
        }

        [Fact]
        public void Fold_NoRootSamePidDisjointParts_IsInDoubt()
        {
            Assert.Equal(RouteVisits.ReasonIdentity, Fold(
                W("a", 100, 160, root: 0), W("b", 300, 360, root: 0, part: 1234), null));
        }

        // An old window without a root id whose vessel pid changed across the re-dock.
        [Fact]
        public void Fold_NoRootPidChangedPartsIntersect_IsInDoubt()
        {
            Assert.Equal(RouteVisits.ReasonIdentity, Fold(
                W("a", 100, 160, root: 0), W("b", 300, 360, pid: 5555, root: 0), null));
        }

        [Fact]
        public void Fold_NoRootPidDiffersPartsDisjoint_IsAnotherVessel()
        {
            Assert.Equal(RouteVisits.ReasonOtherVessel, Fold(
                W("a", 100, 160, root: 0), W("b", 300, 360, pid: 5555, root: 0, part: 1234), null));
        }

        // ---------------------------------------------------------------
        // Clauses 2 to 6
        // ---------------------------------------------------------------

        [Fact]
        public void Fold_PortThenClaw_KeptApartByKind()
        {
            Assert.Equal(RouteVisits.ReasonKind, Fold(
                W("a", 100, 160), W("b", 300, 360, kind: RouteConnectionKind.Grapple), null));
        }

        [Fact]
        public void Fold_ClawThenClaw_Folds()
        {
            Assert.Null(Fold(
                W("a", 100, 160, kind: RouteConnectionKind.Grapple),
                W("b", 300, 360, kind: RouteConnectionKind.Grapple), null));
        }

        [Fact]
        public void Fold_IncompleteFirst_KeptApartByOrder()
        {
            Assert.Equal(RouteVisits.ReasonOrder, Fold(
                W("a", 100, double.NaN), W("b", 300, 360), null));
        }

        [Fact]
        public void Fold_Overlapping_KeptApartByOrder()
        {
            Assert.Equal(RouteVisits.ReasonOrder, Fold(
                W("a", 100, 320), W("b", 300, 360), null));
        }

        // The undock and the next dock in one frame still fold.
        [Fact]
        public void Fold_UndockAtNextDockUT_Folds()
        {
            Assert.Null(Fold(W("a", 100, 300), W("b", 300, 360), null));
        }

        [Fact]
        public void Fold_FlownFromTheOtherHalf_KeptApartByTransport()
        {
            Assert.Equal(RouteVisits.ReasonTransport, Fold(
                W("a", 100, 160), W("b", 300, 360, shipPart: 4242), null));
        }

        [Fact]
        public void Fold_SurfaceVesselMoved_KeptApartByPlace()
        {
            // 0.1 degree of latitude on the Mun (radius 200 km) is about 349 m.
            Assert.Equal(RouteVisits.ReasonPlace, Fold(
                W("a", 100, 160), W("b", 300, 360, lat: 1.1), null));
        }

        [Fact]
        public void Fold_SurfaceVesselWithinTolerance_Folds()
        {
            // 0.01 degree on the Mun is about 35 m, inside the 100 m radius.
            Assert.Null(Fold(W("a", 100, 160), W("b", 300, 360, lat: 1.01), null));
        }

        [Fact]
        public void Fold_OtherBody_KeptApartByPlace()
        {
            Assert.Equal(RouteVisits.ReasonPlace, Fold(
                W("a", 100, 160), W("b", 300, 360, body: "Minmus"), null));
        }

        [Fact]
        public void Fold_SurfaceThenOrbit_KeptApartByPlace()
        {
            Assert.Equal(RouteVisits.ReasonPlace, Fold(
                W("a", 100, 160), W("b", 300, 360, surface: false), null));
        }

        // An orbiting station's recorded position moves with its orbit: the body is all
        // that is compared.
        [Fact]
        public void Fold_OrbitingStationAnywhereOnItsOrbit_Folds()
        {
            Assert.Null(Fold(
                W("a", 100, 160, surface: false, lat: 0.0, lon: 10.0),
                W("b", 300, 360, surface: false, lat: 1.0, lon: 170.0), null));
        }

        [Fact]
        public void Place_UnknownBody_UsesTheDegreeTolerance()
        {
            Assert.True(SamePlace(
                W("a", 0, 1, body: "Rask").EndpointAtDock, W("b", 2, 3, body: "Rask", lat: 1.0005).EndpointAtDock));
            Assert.False(SamePlace(
                W("a", 0, 1, body: "Rask").EndpointAtDock, W("b", 2, 3, body: "Rask", lat: 1.01).EndpointAtDock));
        }

        [Fact]
        public void Place_LongitudeWrap_IsTheSamePlace()
        {
            Assert.True(SamePlace(
                W("a", 0, 1, lon: 179.99995).EndpointAtDock, W("b", 2, 3, lon: -179.99995).EndpointAtDock));
        }

        [Fact]
        public void Fold_MiningBetween_StartsANewStop()
        {
            Assert.Equal(RouteVisits.ReasonMining, Fold(
                W("a", 100, 160), W("b", 500, 560), new[] { Mine(200, 400) }));
        }

        // A drill that started while docked and ran on past the undock counts.
        [Fact]
        public void Fold_MiningRunningOnPastTheUndock_StartsANewStop()
        {
            Assert.Equal(RouteVisits.ReasonMining, Fold(
                W("a", 100, 160), W("b", 500, 560), new[] { Mine(120, 200) }));
        }

        [Fact]
        public void Fold_MiningOutsideTheGap_Folds()
        {
            Assert.Null(Fold(
                W("a", 100, 160), W("b", 500, 560), new[] { Mine(10, 90), Mine(600, 700) }));
        }

        // Mining inside the docked stretch is a transfer, never a new stop.
        [Fact]
        public void Fold_MiningWhileDocked_Folds()
        {
            Assert.Null(Fold(
                W("a", 100, 160), W("b", 500, 560), new[] { Mine(110, 150) }));
        }

        [Fact]
        public void Fold_HarvestWindowThatGainedOnlyElectricCharge_Folds()
        {
            Assert.Null(Fold(
                W("a", 100, 160), W("b", 500, 560), new[] { Mine(200, 400, "ElectricCharge") }));
        }

        [Fact]
        public void Fold_HarvestWindowThatGainedNothing_Folds()
        {
            Assert.Null(Fold(
                W("a", 100, 160), W("b", 500, 560), new[] { Mine(200, 400, gain: 0.0) }));
        }

        [Fact]
        public void Fold_OpenHarvestWindowBeforeTheSecondDock_StartsANewStop()
        {
            RouteHarvestWindow open = Mine(200, 400);
            open.EndUT = double.NaN;
            Assert.True(open.IsOpen);
            Assert.Equal(RouteVisits.ReasonMining, Fold(
                W("a", 100, 160), W("b", 500, 560), new[] { open }));
        }

        // Owner decision 2: no time limit.
        [Fact]
        public void Fold_DaysApart_Folds()
        {
            Assert.Null(Fold(W("a", 100, 160), W("b", 100 + 50 * 21600.0, 100 + 50 * 21600.0 + 60), null));
        }

        // ---------------------------------------------------------------
        // Group
        // ---------------------------------------------------------------

        [Fact]
        public void Group_AAB_A_GivesThreeVisits()
        {
            var windows = new List<RouteConnectionWindow>
            {
                W("a1", 100, 160),
                W("a2", 200, 260),
                W("b1", 300, 360, pid: 9201, root: 9202, part: 9203),
                W("a3", 400, 460)
            };
            var notFolded = new List<RouteVisits.NotFolded>();

            List<RouteVisit> visits = RouteVisits.Group(windows, null, notFolded, RouteAnalysisEngine.VisitBodyRadiusMeters);

            Assert.Equal(3, visits.Count);
            Assert.Equal(new[] { 0, 1 }, visits[0].Members);
            Assert.Equal(new[] { 2 }, visits[1].Members);
            Assert.Equal(new[] { 3 }, visits[2].Members);
            Assert.Equal(1, visits[0].Last);
            Assert.Equal(2, notFolded.Count);
            Assert.All(notFolded, n => Assert.Equal(RouteVisits.ReasonOtherVessel, n.Reason));
        }

        [Fact]
        public void Group_EmptyAndSingle()
        {
            Assert.Empty(RouteVisits.Group(new List<RouteConnectionWindow>(), null));
            List<RouteVisit> one = RouteVisits.Group(new List<RouteConnectionWindow> { W("a", 1, 2) }, null);
            Assert.Single(one);
            Assert.Equal(0, one[0].First);
        }

        // ---------------------------------------------------------------
        // Net cargo
        // ---------------------------------------------------------------

        [Fact]
        public void Net_PutInThenTakeBack_IsTheDifference()
        {
            RouteVisits.NetResources(
                new[] { new Dictionary<string, double> { ["LiquidFuel"] = 100.0 }, null },
                new[] { null, new Dictionary<string, double> { ["LiquidFuel"] = 40.0 } },
                out Dictionary<string, double> delivery, out Dictionary<string, double> load);

            Assert.Equal(60.0, delivery["LiquidFuel"], 9);
            Assert.Null(load);
        }

        // Mirror direction: take 100, give 40 back = pick up 60.
        [Fact]
        public void Net_TakeThenGiveBack_IsAPickup()
        {
            RouteVisits.NetResources(
                new[] { null, new Dictionary<string, double> { ["Ore"] = 40.0 } },
                new[] { new Dictionary<string, double> { ["Ore"] = 100.0 }, null },
                out Dictionary<string, double> delivery, out Dictionary<string, double> load);

            Assert.Null(delivery);
            Assert.Equal(60.0, load["Ore"], 9);
        }

        [Fact]
        public void Net_FullTakeBack_IsNothing()
        {
            RouteVisits.NetResources(
                new[] { new Dictionary<string, double> { ["Ore"] = 40.0 } },
                new[] { new Dictionary<string, double> { ["Ore"] = 40.0 } },
                out Dictionary<string, double> delivery, out Dictionary<string, double> load);

            Assert.Null(delivery);
            Assert.Null(load);
        }

        [Fact]
        public void Net_DifferentResources_KeepBothDirections()
        {
            RouteVisits.NetResources(
                new[] { new Dictionary<string, double> { ["LiquidFuel"] = 100.0 }, null },
                new[] { null, new Dictionary<string, double> { ["Ore"] = 30.0 } },
                out Dictionary<string, double> delivery, out Dictionary<string, double> load);

            Assert.Equal(100.0, delivery["LiquidFuel"], 9);
            Assert.Equal(30.0, load["Ore"], 9);
            Assert.False(delivery.ContainsKey("Ore"));
        }

        private static InventoryPayloadItem Item(string key, int quantity, int slots)
        {
            var node = new ConfigNode("STOREDPART");
            node.AddValue("partName", key);
            node.AddValue("quantity", quantity.ToString(CultureInfo.InvariantCulture));
            return new InventoryPayloadItem
            {
                IdentityHash = key,
                PartName = key,
                Quantity = quantity,
                SlotsTaken = slots,
                StoredPartSnapshot = node
            };
        }

        [Fact]
        public void NetInventory_DeliverThreeTakeOneBack_DeliversTwo()
        {
            InventoryPayloadItem delivered = Item("evaChute", 3, 3);
            InventoryPayloadItem loaded = Item("evaChute", 1, 1);

            RouteVisits.NetInventory(
                new[] { new List<InventoryPayloadItem> { delivered }, null },
                new[] { null, new List<InventoryPayloadItem> { loaded } },
                out List<InventoryPayloadItem> netDelivery, out List<InventoryPayloadItem> netLoad);

            InventoryPayloadItem item = Assert.Single(netDelivery);
            Assert.Null(netLoad);
            Assert.Equal(2, item.Quantity);
            Assert.Equal(2, item.SlotsTaken);
            Assert.Equal("2", item.StoredPartSnapshot.GetValue("quantity"));
            // The inputs are never changed.
            Assert.Equal(3, delivered.Quantity);
            Assert.Equal("3", delivered.StoredPartSnapshot.GetValue("quantity"));
        }

        // A negative net is a load carried by a copy of the loaded (depot-side) item.
        [Fact]
        public void NetInventory_TakeTwoGiveOneBack_LoadsOneFromTheLoadedSample()
        {
            InventoryPayloadItem loaded = Item("evaScienceKit", 2, 2);
            loaded.VariantName = "depot-copy";
            InventoryPayloadItem delivered = Item("evaScienceKit", 1, 1);
            delivered.VariantName = "ship-copy";

            RouteVisits.NetInventory(
                new[] { null, new List<InventoryPayloadItem> { delivered } },
                new[] { new List<InventoryPayloadItem> { loaded }, null },
                out List<InventoryPayloadItem> netDelivery, out List<InventoryPayloadItem> netLoad);

            Assert.Null(netDelivery);
            InventoryPayloadItem item = Assert.Single(netLoad);
            Assert.Equal(1, item.Quantity);
            Assert.Equal("depot-copy", item.VariantName);
        }

        [Fact]
        public void NetInventory_SortedByKeyAndCancelledKindsDropped()
        {
            RouteVisits.NetInventory(
                new[] { new List<InventoryPayloadItem> { Item("z", 1, 1), Item("a", 1, 1), Item("m", 1, 1) } },
                new[] { new List<InventoryPayloadItem> { Item("m", 1, 1) } },
                out List<InventoryPayloadItem> netDelivery, out List<InventoryPayloadItem> netLoad);

            Assert.Equal(2, netDelivery.Count);
            Assert.Equal("a", netDelivery[0].IdentityHash);
            Assert.Equal("z", netDelivery[1].IdentityHash);
            Assert.Null(netLoad);
        }

        // ---------------------------------------------------------------
        // The analysis log line (plan PR 1)
        // ---------------------------------------------------------------

        private static Recording KscRecording(params RouteConnectionWindow[] windows)
        {
            foreach (RouteConnectionWindow w in windows)
            {
                w.DockTransportResources = new Dictionary<string, ResourceAmount>
                {
                    ["LiquidFuel"] = new ResourceAmount { amount = 500.0, maxAmount = 1000.0 }
                };
                w.UndockTransportResources = new Dictionary<string, ResourceAmount>
                {
                    ["LiquidFuel"] = new ResourceAmount { amount = 450.0, maxAmount = 1000.0 }
                };
                w.DockEndpointResources = new Dictionary<string, ResourceAmount>
                {
                    ["LiquidFuel"] = new ResourceAmount { amount = 0.0, maxAmount = 1000.0 }
                };
                w.UndockEndpointResources = new Dictionary<string, ResourceAmount>
                {
                    ["LiquidFuel"] = new ResourceAmount { amount = 50.0, maxAmount = 1000.0 }
                };
            }
            return new Recording
            {
                RecordingId = "visits-ksc",
                StartBodyName = "Kerbin",
                LaunchSiteName = "LaunchPad",
                RouteConnectionWindows = new List<RouteConnectionWindow>(windows)
            };
        }

        [Fact]
        public void Analysis_LogsOneSummaryAndEachFallback_InDiagnosticMode()
        {
            RouteAnalysisEngine.AnalyzeRecording(KscRecording(
                W("a1", 100, 160), W("a2", 200, 260), W("a3", 300, 360, shipPart: 4242)));

            Assert.Contains(logLines, l => l.Contains("[INFO][Route]")
                && l.Contains("Route visits: windows=3 visits=2 folded=1 mining=0"));
            Assert.Contains(logLines, l => l.Contains("[INFO][Route]")
                && l.Contains("Route visits: not folded window=a3 after=a2 reason=transport dockUT=300"));
        }

        [Fact]
        public void Analysis_QuietMode_WritesNoVisitLine()
        {
            RouteAnalysisEngine.AnalyzeRecording(KscRecording(
                W("a1", 100, 160), W("a3", 300, 360, shipPart: 4242)), RouteAnalysisLogMode.Quiet);

            Assert.DoesNotContain(logLines, l => l.Contains("Route visits"));
        }

        [Fact]
        public void Analysis_SingleWindow_WritesNoVisitLine()
        {
            RouteAnalysisEngine.AnalyzeRecording(KscRecording(W("a1", 100, 160)));

            Assert.DoesNotContain(logLines, l => l.Contains("Route visits"));
        }

        // Another vessel is the ordinary new stop: no fallback line for it.
        [Fact]
        public void Analysis_OtherVessel_WritesOnlyTheSummary()
        {
            RouteAnalysisEngine.AnalyzeRecording(KscRecording(
                W("a1", 100, 160), W("b1", 300, 360, pid: 9201, root: 9202, part: 9203)));

            Assert.Contains(logLines, l => l.Contains("Route visits: windows=2 visits=2 folded=0"));
            Assert.DoesNotContain(logLines, l => l.Contains("Route visits: not folded"));
        }
    }
}
