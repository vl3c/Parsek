using System.Collections.Generic;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Repeated docking at one route stop (todo ROUTES-FINISH-1-0-6 item A7,
    /// <c>docs/dev/plans/plan-route-repeated-docking.md</c> section 2). Production-shaped
    /// windows: each carries its endpoint root part id, the two recorded part sets and a
    /// landed endpoint, so "same vessel" is decided by identity, never by a shared
    /// synthetic pid.
    /// </summary>
    public partial class RouteAnalysisEngineTests
    {
        private const uint RdShipPid = 7000;
        private const uint RdShipRoot = 7001;
        private const uint RdShipPart = 7002;
        private const uint RdStationAPid = 9101;
        private const uint RdStationARoot = 9102;
        private const uint RdStationAPart = 9103;
        private const uint RdStationBPid = 9201;
        private const uint RdStationBRoot = 9202;
        private const uint RdStationBPart = 9203;

        private static Dictionary<string, double> Rd(string name, double amount)
        {
            return new Dictionary<string, double> { [name] = amount };
        }

        private static RouteEndpoint RdEndpoint(uint pid, double latitude = 1.0)
        {
            return new RouteEndpoint
            {
                VesselPersistentId = pid,
                BodyName = "Mun",
                Latitude = latitude,
                Longitude = 2.0,
                Altitude = 3.0,
                IsSurface = true
            };
        }

        // A window at station A (or B with atB): per resource, `deliver` flows ship ->
        // station and `load` flows station -> ship. Corners start at 500 on both sides.
        private static RouteConnectionWindow RdWindow(
            string id, double dockUT, double undockUT,
            Dictionary<string, double> deliver = null,
            Dictionary<string, double> load = null,
            bool atB = false,
            RouteConnectionKind kind = RouteConnectionKind.DockingPort)
        {
            uint pid = atB ? RdStationBPid : RdStationAPid;
            var dockT = new Dictionary<string, ResourceAmount>();
            var undockT = new Dictionary<string, ResourceAmount>();
            var dockE = new Dictionary<string, ResourceAmount>();
            var undockE = new Dictionary<string, ResourceAmount>();
            void Flow(string name, double toStation)
            {
                dockT[name] = new ResourceAmount { amount = 500.0, maxAmount = 1000.0 };
                undockT[name] = new ResourceAmount { amount = 500.0 - toStation, maxAmount = 1000.0 };
                dockE[name] = new ResourceAmount { amount = 500.0, maxAmount = 1000.0 };
                undockE[name] = new ResourceAmount { amount = 500.0 + toStation, maxAmount = 1000.0 };
            }
            if (deliver != null)
                foreach (KeyValuePair<string, double> kvp in deliver) Flow(kvp.Key, kvp.Value);
            if (load != null)
                foreach (KeyValuePair<string, double> kvp in load) Flow(kvp.Key, -kvp.Value);
            if (dockT.Count == 0)
                Flow("LiquidFuel", 0.0);
            return new RouteConnectionWindow
            {
                WindowId = id,
                DockUT = dockUT,
                UndockUT = undockUT,
                TransferTargetVesselPid = pid,
                EndpointRootPartUId = atB ? RdStationBRoot : RdStationARoot,
                TransferKind = kind,
                TransportPartPersistentIds = new List<uint> { RdShipPart },
                EndpointPartPersistentIds = new List<uint> { atB ? RdStationBPart : RdStationAPart },
                DockTransportResources = dockT,
                UndockTransportResources = undockT,
                DockEndpointResources = dockE,
                UndockEndpointResources = undockE,
                EndpointAtDock = RdEndpoint(pid),
                TransferEndpointSituation = 1
            };
        }

        // The same dock flown from the station half (D6): the recorded vessel at the couple
        // is the station, so the transport and endpoint sides swap.
        private static RouteConnectionWindow RdFlippedWindow(string id, double dockUT, double undockUT, double toShip)
        {
            RouteConnectionWindow w = RdWindow(id, dockUT, undockUT, deliver: Rd("LiquidFuel", toShip));
            w.TransferTargetVesselPid = RdShipPid;
            w.EndpointRootPartUId = RdShipRoot;
            w.TransportPartPersistentIds = new List<uint> { RdStationAPart };
            w.EndpointPartPersistentIds = new List<uint> { RdShipPart };
            w.EndpointAtDock = RdEndpoint(RdShipPid);
            return w;
        }

        private static RouteHarvestWindow RdMiningWindow(double startUT, double endUT, double ore)
        {
            return new RouteHarvestWindow
            {
                WindowId = "mine-" + startUT,
                StartUT = startUT,
                EndUT = endUT,
                StartTransportResources = new Dictionary<string, ResourceAmount>
                {
                    ["Ore"] = new ResourceAmount { amount = 0.0, maxAmount = 1000.0 }
                },
                EndTransportResources = new Dictionary<string, ResourceAmount>
                {
                    ["Ore"] = new ResourceAmount { amount = ore, maxAmount = 1000.0 }
                },
                BodyName = "Mun"
            };
        }

        private static RecordingTree RdMidTreeTree(params RouteConnectionWindow[] windows)
        {
            RecordingTree tree = BuildShuttleTree(kscOrigin: false, out Recording source);
            source.RouteConnectionWindows = new List<RouteConnectionWindow>(windows);
            return tree;
        }

        // 2.a: two docks at one station, each delivering.
        [Fact]
        public void RD_SameStation_TwoDeliveries_TwoStopsToday()
        {
            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeRecording(AwKscRecording(
                RdWindow("a1", 100.0, 160.0, deliver: Rd("LiquidFuel", 100.0)),
                RdWindow("a2", 300.0, 360.0, deliver: Rd("LiquidFuel", 50.0))));

            Assert.True(result.IsEligible, $"got {result.Status}");
            Assert.Equal(2, result.Stops.Count);
            Assert.Equal(100.0, result.Stops[0].ResourceDeliveryManifest["LiquidFuel"], 6);
            Assert.Equal(50.0, result.Stops[1].ResourceDeliveryManifest["LiquidFuel"], 6);
        }

        // 2.c, same vessel: a bounce dock with no transfer, then the real dock.
        [Fact]
        public void RD_SameStation_EmptyFirstDock_RefusedToday()
        {
            RouteConnectionWindow bounce = RdWindow("bounce", 100.0, 120.0);
            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeRecording(AwKscRecording(
                bounce, RdWindow("a1", 300.0, 360.0, deliver: Rd("LiquidFuel", 100.0))));

            Assert.Equal(RouteAnalysisStatus.NoDeliveryManifest, result.Status);
            Assert.Same(bounce, result.ConnectionWindow);
        }

        // 2.c, another vessel: dock at A moving nothing, deliver at B.
        [Fact]
        public void RD_OtherVessel_EmptyDock_RefusedToday()
        {
            RouteConnectionWindow empty = RdWindow("a-empty", 100.0, 160.0);
            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeRecording(AwKscRecording(
                empty, RdWindow("b1", 300.0, 360.0, deliver: Rd("LiquidFuel", 100.0), atB: true)));

            Assert.Equal(RouteAnalysisStatus.NoDeliveryManifest, result.Status);
            Assert.Same(empty, result.ConnectionWindow);
        }

        // 2.d: put 100 in, undock, re-dock and take 40 back.
        [Fact]
        public void RD_SameStation_DeliverThenTakeBack_DeliveryAndPickupToday()
        {
            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeRecording(AwKscRecording(
                RdWindow("a1", 100.0, 160.0, deliver: Rd("LiquidFuel", 100.0)),
                RdWindow("a2", 300.0, 360.0, load: Rd("LiquidFuel", 40.0))));

            Assert.True(result.IsEligible, $"got {result.Status}");
            Assert.Equal(2, result.Stops.Count);
            Assert.Equal(100.0, result.Stops[0].ResourceDeliveryManifest["LiquidFuel"], 6);
            Assert.Null(result.Stops[0].ResourceLoadManifest);
            Assert.Null(result.Stops[1].ResourceDeliveryManifest);
            Assert.Equal(40.0, result.Stops[1].ResourceLoadManifest["LiquidFuel"], 6);
        }

        // 2.h: a depot (A) loads 60, re-dock loads 40, the station (B) gets 100. Today the
        // second loading dock is a pickup stop at the route's own origin.
        [Fact]
        public void RD_MidTree_DoubleLoadingDock_PickupStopAtOriginToday()
        {
            RecordingTree tree = RdMidTreeTree(
                RdWindow("a1", 100.0, 160.0, load: Rd("Ore", 60.0)),
                RdWindow("a2", 200.0, 260.0, load: Rd("Ore", 40.0)),
                RdWindow("b1", 400.0, 460.0, deliver: Rd("Ore", 100.0), atB: true));

            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeTree(tree);

            Assert.True(result.IsEligible, $"got {result.Status}");
            Assert.True(result.IsMidTreeDockedOrigin);
            Assert.Equal("a1", result.OriginConnectionWindow.WindowId);
            Assert.Equal(2, result.Stops.Count);
            Assert.Equal("a2", result.Stops[0].ConnectionWindow.WindowId);
            Assert.Equal(40.0, result.Stops[0].ResourceLoadManifest["Ore"], 6);
            Assert.Equal(100.0, result.Stops[1].ResourceDeliveryManifest["Ore"], 6);
        }

        // D6: the re-dock flown from the station half. The second window names the ship as
        // its endpoint; today it is simply a second stop.
        [Fact]
        public void RD_RoleFlippedRedock_SecondStopToday()
        {
            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeRecording(AwKscRecording(
                RdWindow("a1", 100.0, 160.0, deliver: Rd("LiquidFuel", 100.0)),
                RdFlippedWindow("a2-flipped", 300.0, 360.0, toShip: 30.0)));

            Assert.True(result.IsEligible, $"got {result.Status}");
            Assert.Equal(2, result.Stops.Count);
            Assert.Equal(RdShipPid, result.Stops[1].EndpointAtDock.VesselPersistentId);
        }

        // 2.e: A, B, A is three stops and stays three stops.
        [Fact]
        public void RD_ABA_ThreeStops()
        {
            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeRecording(AwKscRecording(
                RdWindow("a1", 100.0, 160.0, deliver: Rd("LiquidFuel", 50.0)),
                RdWindow("b1", 300.0, 360.0, deliver: Rd("LiquidFuel", 50.0), atB: true),
                RdWindow("a2", 500.0, 560.0, deliver: Rd("LiquidFuel", 50.0))));

            Assert.True(result.IsEligible, $"got {result.Status}");
            Assert.Equal(3, result.Stops.Count);
            Assert.Equal("a1", result.Stops[0].ConnectionWindow.WindowId);
            Assert.Equal("b1", result.Stops[1].ConnectionWindow.WindowId);
            Assert.Equal("a2", result.Stops[2].ConnectionWindow.WindowId);
        }

        // 2.h mining: the ship mines between two docks at one station; the second dock is
        // a new stop (owner decision 2).
        [Fact]
        public void RD_MiningBetweenDocksAtOneStation_TwoStops()
        {
            Recording rec = AwKscRecording(
                RdWindow("a1", 100.0, 160.0, deliver: Rd("LiquidFuel", 50.0)),
                RdWindow("a2", 500.0, 560.0, deliver: Rd("LiquidFuel", 50.0)));
            rec.RouteHarvestWindows = new List<RouteHarvestWindow> { RdMiningWindow(200.0, 400.0, 80.0) };

            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeRecording(rec);

            Assert.True(result.IsEligible, $"got {result.Status}");
            Assert.Equal(2, result.Stops.Count);
        }
    }
}
