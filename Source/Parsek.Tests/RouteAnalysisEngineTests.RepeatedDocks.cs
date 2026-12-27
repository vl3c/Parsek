using System.Collections.Generic;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Repeated docking at one route stop (todo ROUTES-FINISH-1-0-6 item A7,
    /// <c>docs/dev/done/plans/plan-route-repeated-docking.md</c> section 2). Production-shaped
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

        // 2.a: two docks at one station, each delivering: one stop, at the first dock, with
        // the sum (owner decision 1).
        [Fact]
        public void RD_SameStation_TwoDeliveries_OneStopWithTheSum()
        {
            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeRecording(AwKscRecording(
                RdWindow("a1", 100.0, 160.0, deliver: Rd("LiquidFuel", 100.0)),
                RdWindow("a2", 300.0, 360.0, deliver: Rd("LiquidFuel", 50.0))));

            Assert.True(result.IsEligible, $"got {result.Status}");
            RouteAnalysisStop stop = Assert.Single(result.Stops);
            Assert.Equal(150.0, stop.ResourceDeliveryManifest["LiquidFuel"], 6);
            Assert.Null(stop.ResourceLoadManifest);
            Assert.Equal("a1", stop.ConnectionWindow.WindowId);
            Assert.Equal(100.0, stop.DockUT);
            Assert.Equal(new[] { "a1", "a2" }, WindowIds(stop.MemberWindows));
            Assert.Equal(150.0, result.ResourceDeliveryManifest["LiquidFuel"], 6);
            Assert.Contains(logLines, l => l.Contains("Route visits: one stop for windows=a1,a2 ") &&
                l.Contains("netDelivery=[LiquidFuel:150]"));
            Assert.Contains(logLines, l => l.Contains("Route visits: windows=2 visits=1 folded=1"));
        }

        // A single dock keeps its own manifests (the same dictionary), so a run with no
        // repeated dock builds exactly what it built before.
        [Fact]
        public void RD_SingleDock_KeepsItsOwnManifests()
        {
            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeRecording(AwKscRecording(
                RdWindow("a1", 100.0, 160.0, deliver: Rd("LiquidFuel", 100.0)),
                RdWindow("b1", 300.0, 360.0, deliver: Rd("LiquidFuel", 50.0), atB: true)));

            Assert.True(result.IsEligible, $"got {result.Status}");
            Assert.Equal(2, result.Stops.Count);
            Assert.Same(result.ResourceDeliveryManifest, result.Stops[0].ResourceDeliveryManifest);
            Assert.Single(result.Stops[0].MemberWindows);
            Assert.Equal(0, CountLines("Route visits: one stop"));
        }

        // 2.c, same vessel: a bounce dock with no transfer, then the real dock: one stop at
        // the bounce (the first dock) carrying the real dock's cargo.
        [Fact]
        public void RD_SameStation_EmptyFirstDock_AbsorbedIntoTheStop()
        {
            RouteConnectionWindow bounce = RdWindow("bounce", 100.0, 120.0);
            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeRecording(AwKscRecording(
                bounce, RdWindow("a1", 300.0, 360.0, deliver: Rd("LiquidFuel", 100.0))));

            Assert.True(result.IsEligible, $"got {result.Status}");
            RouteAnalysisStop stop = Assert.Single(result.Stops);
            Assert.Same(bounce, stop.ConnectionWindow);
            Assert.Equal(100.0, stop.ResourceDeliveryManifest["LiquidFuel"], 6);
            Assert.Equal(0, CountLines("empty visit is not a stop"));
        }

        // 2.c, another vessel: dock at A moving nothing, deliver at B: the empty dock is
        // ignored (owner decision 3).
        [Fact]
        public void RD_OtherVessel_EmptyDock_IgnoredRouteToB()
        {
            RouteConnectionWindow empty = RdWindow("a-empty", 100.0, 160.0);
            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeRecording(AwKscRecording(
                empty, RdWindow("b1", 300.0, 360.0, deliver: Rd("LiquidFuel", 100.0), atB: true)));

            Assert.True(result.IsEligible, $"got {result.Status}");
            RouteAnalysisStop stop = Assert.Single(result.Stops);
            Assert.Equal("b1", stop.ConnectionWindow.WindowId);
            Assert.Equal(RdStationBPid, stop.EndpointAtDock.VesselPersistentId);
            Assert.Contains(logLines, l => l.Contains("Route visits: empty visit is not a stop window=a-empty"));
        }

        // Every dock empty: still no route.
        [Fact]
        public void RD_EveryVisitEmpty_StillRefused()
        {
            RouteConnectionWindow empty = RdWindow("a-empty", 100.0, 160.0);
            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeRecording(AwKscRecording(
                empty, RdWindow("b-empty", 300.0, 360.0, atB: true)));

            Assert.Equal(RouteAnalysisStatus.NoDeliveryManifest, result.Status);
            Assert.Same(empty, result.ConnectionWindow);
            Assert.Equal(0, CountLines("empty visit is not a stop"));
        }

        // An empty dock at B between two docks at A keeps them two stops (the visits are
        // grouped before the empty one is dropped).
        [Fact]
        public void RD_EmptyOtherVesselBetween_KeepsTwoStopsAtA()
        {
            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeRecording(AwKscRecording(
                RdWindow("a1", 100.0, 160.0, deliver: Rd("LiquidFuel", 50.0)),
                RdWindow("b-empty", 300.0, 360.0, atB: true),
                RdWindow("a2", 500.0, 560.0, deliver: Rd("LiquidFuel", 50.0))));

            Assert.True(result.IsEligible, $"got {result.Status}");
            Assert.Equal(2, result.Stops.Count);
            Assert.Equal("a1", result.Stops[0].ConnectionWindow.WindowId);
            Assert.Equal("a2", result.Stops[1].ConnectionWindow.WindowId);
        }

        // 2.d: put 100 in, undock, re-dock and take 40 back: one stop delivering 60.
        [Fact]
        public void RD_SameStation_DeliverThenTakeBack_DeliversTheNet()
        {
            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeRecording(AwKscRecording(
                RdWindow("a1", 100.0, 160.0, deliver: Rd("LiquidFuel", 100.0)),
                RdWindow("a2", 300.0, 360.0, load: Rd("LiquidFuel", 40.0))));

            Assert.True(result.IsEligible, $"got {result.Status}");
            RouteAnalysisStop stop = Assert.Single(result.Stops);
            Assert.Equal(60.0, stop.ResourceDeliveryManifest["LiquidFuel"], 6);
            Assert.Null(stop.ResourceLoadManifest);
        }

        // Mirror: take 40 first, then put 100 in: still 60 delivered.
        [Fact]
        public void RD_SameStation_TakeThenDeliver_DeliversTheNet()
        {
            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeRecording(AwKscRecording(
                RdWindow("a1", 100.0, 160.0, load: Rd("LiquidFuel", 40.0)),
                RdWindow("a2", 300.0, 360.0, deliver: Rd("LiquidFuel", 100.0))));

            Assert.True(result.IsEligible, $"got {result.Status}");
            RouteAnalysisStop stop = Assert.Single(result.Stops);
            Assert.Equal(60.0, stop.ResourceDeliveryManifest["LiquidFuel"], 6);
            Assert.Null(stop.ResourceLoadManifest);
        }

        // Mirror: take 100, give 40 back: one pickup of 60.
        [Fact]
        public void RD_SameStation_TakeThenGiveBack_PicksUpTheNet()
        {
            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeRecording(AwKscRecording(
                RdWindow("a1", 100.0, 160.0, load: Rd("LiquidFuel", 100.0)),
                RdWindow("a2", 300.0, 360.0, deliver: Rd("LiquidFuel", 40.0)),
                RdWindow("b1", 500.0, 560.0, deliver: Rd("LiquidFuel", 60.0), atB: true)));

            Assert.True(result.IsEligible, $"got {result.Status}");
            Assert.Equal(2, result.Stops.Count);
            Assert.Null(result.Stops[0].ResourceDeliveryManifest);
            Assert.Equal(60.0, result.Stops[0].ResourceLoadManifest["LiquidFuel"], 6);
            Assert.Equal(60.0, result.Stops[1].ResourceDeliveryManifest["LiquidFuel"], 6);
        }

        // Put in and taken back in full: the visit moved nothing. Alone it refuses; with a
        // real stop elsewhere it is not a stop.
        [Fact]
        public void RD_SameStation_PutInAndTakenBackInFull_IsAnEmptyVisit()
        {
            RouteAnalysisResult alone = RouteAnalysisEngine.AnalyzeRecording(AwKscRecording(
                RdWindow("a1", 100.0, 160.0, deliver: Rd("LiquidFuel", 50.0)),
                RdWindow("a2", 300.0, 360.0, load: Rd("LiquidFuel", 50.0))));
            Assert.Equal(RouteAnalysisStatus.NoDeliveryManifest, alone.Status);
            Assert.Equal("a1", alone.ConnectionWindow.WindowId);

            RouteAnalysisResult withB = RouteAnalysisEngine.AnalyzeRecording(AwKscRecording(
                RdWindow("a1", 100.0, 160.0, deliver: Rd("LiquidFuel", 50.0)),
                RdWindow("a2", 300.0, 360.0, load: Rd("LiquidFuel", 50.0)),
                RdWindow("b1", 500.0, 560.0, deliver: Rd("LiquidFuel", 20.0), atB: true)));
            Assert.True(withB.IsEligible, $"got {withB.Status}");
            RouteAnalysisStop stop = Assert.Single(withB.Stops);
            Assert.Equal("b1", stop.ConnectionWindow.WindowId);
        }

        // 2.h: a depot (A) loads 60, re-dock loads 40, the station (B) gets 100: the two
        // loading docks are the origin; the loop starts at the second undock.
        [Fact]
        public void RD_MidTree_DoubleLoadingDock_IsTheOrigin()
        {
            RecordingTree tree = RdMidTreeTree(
                RdWindow("a1", 100.0, 160.0, load: Rd("Ore", 60.0)),
                RdWindow("a2", 200.0, 260.0, load: Rd("Ore", 40.0)),
                RdWindow("b1", 400.0, 460.0, deliver: Rd("Ore", 100.0), atB: true));

            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeTree(tree);

            Assert.True(result.IsEligible, $"got {result.Status}");
            Assert.True(result.IsMidTreeDockedOrigin);
            Assert.Equal("a2", result.OriginConnectionWindow.WindowId);
            Assert.Equal(260.0, result.OriginConnectionWindow.UndockUT);
            Assert.Equal(new[] { "a1", "a2" }, WindowIds(result.OriginVisitWindows));
            RouteAnalysisStop stop = Assert.Single(result.Stops);
            Assert.Equal("b1", stop.ConnectionWindow.WindowId);
            Assert.Equal(100.0, stop.ResourceDeliveryManifest["Ore"], 6);
            Assert.Contains(logLines, l => l.Contains("mid-tree docked origin resolved") &&
                l.Contains("window=a2") && l.Contains("originDocks=2"));
        }

        // A run whose every stop is at the vessel it started docked to goes nowhere: two
        // visits at A kept apart by a fallback (another transport part) are refused.
        [Fact]
        public void RD_MidTree_EveryStopAtTheOrigin_Refused()
        {
            RouteConnectionWindow second = RdWindow("a2", 300.0, 360.0, deliver: Rd("Ore", 40.0));
            second.TransportPartPersistentIds = new List<uint> { 7999 };
            RecordingTree tree = RdMidTreeTree(
                RdWindow("a1", 100.0, 160.0, load: Rd("Ore", 60.0)), second);

            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeTree(tree);

            Assert.Equal(RouteAnalysisStatus.NoDeliveryManifest, result.Status);
            Assert.Same(second, result.ConnectionWindow);
            Assert.Contains(logLines, l => l.Contains("Route visits: not folded window=a2 after=a1 reason=transport"));
            Assert.Contains(logLines, l => l.Contains("every stop is at the origin vessel origin=mid-tree"));
        }

        // The start-docked (M1) mirror: the origin depot is named by its root part id.
        [Fact]
        public void RD_StartDocked_EveryStopAtTheOriginDepot_Refused()
        {
            Recording rec = AwKscRecording(
                RdWindow("a1", 100.0, 160.0, deliver: Rd("Ore", 40.0)));
            rec.LaunchSiteName = null;
            rec.RouteOriginProof = new RouteOriginProof
            {
                StartDockedOriginVesselPid = RdStationAPid,
                StartDockedOriginRootPartUId = RdStationARoot,
                StartDockedTransportRootPartUId = RdShipRoot,
                StartDockedOriginBindState = StartDockedOriginBindState.BoundAtUndock,
                StartDockedOriginPickupValidated = true,
                StartDockedOriginPickupKind = OriginPickupKind.Gain
            };
            Assert.True(RouteAnalysisEngine.HasDockedOriginProof(rec), "fixture must carry a valid origin proof");

            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeRecording(rec);

            Assert.Equal(RouteAnalysisStatus.NoDeliveryManifest, result.Status);
            Assert.Contains(logLines, l => l.Contains("every stop is at the origin vessel origin=start-docked"));
        }

        // D6 (owner ruling 2026-12-20 "Same station stop"): the re-dock flown from the station's
        // half is that station's stop: put 100 in, the station gives 30 back, one stop of 70.
        [Fact]
        public void RD_RoleFlippedRedock_IsThatStationsStop()
        {
            RouteConnectionWindow flipped = RdFlippedWindow("a2-flipped", 300.0, 360.0, toShip: 30.0);
            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeRecording(AwKscRecording(
                RdWindow("a1", 100.0, 160.0, deliver: Rd("LiquidFuel", 100.0)), flipped));

            Assert.True(result.IsEligible, $"got {result.Status}");
            RouteAnalysisStop stop = Assert.Single(result.Stops);
            Assert.Equal(RdStationAPid, stop.EndpointAtDock.VesselPersistentId);
            Assert.Equal(new[] { "a1", "a2-flipped" }, WindowIds(stop.MemberWindows));
            Assert.Equal(70.0, stop.ResourceDeliveryManifest["LiquidFuel"], 6);
            Assert.Null(stop.ResourceLoadManifest);
            Assert.Contains(logLines, l => l.Contains("dock flown from the station's half, sides swapped " +
                "window=a2-flipped stationWindow=a1 stationPid=9101"));
            // The recorded window is read through a copy.
            Assert.Equal(RdShipPid, flipped.TransferTargetVesselPid);
            Assert.Equal(new List<uint> { RdStationAPart }, flipped.TransportPartPersistentIds);
        }

        // The mirror: the first dock is the one flown from the station's half. Which side is the
        // ship is told by another stop's dock, or by the recording the flight starts on.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void RD_FlippedThenNormal_IsThatStationsStop(bool toldByAnotherStop)
        {
            var windows = new List<RouteConnectionWindow>
            {
                RdFlippedWindow("a1-flipped", 100.0, 160.0, toShip: 30.0),
                RdWindow("a2", 300.0, 360.0, deliver: Rd("LiquidFuel", 100.0))
            };
            if (toldByAnotherStop)
                windows.Add(RdWindow("b1", 500.0, 560.0, deliver: Rd("LiquidFuel", 20.0), atB: true));
            RecordingTree tree = BuildShuttleTree(kscOrigin: true, out Recording source);
            source.RouteConnectionWindows = windows;
            if (!toldByAnotherStop)
                tree.Recordings[tree.RootRecordingId].VesselPersistentId = RdShipPid;

            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeTree(tree);

            Assert.True(result.IsEligible, $"got {result.Status}");
            Assert.Equal(toldByAnotherStop ? 2 : 1, result.Stops.Count);
            RouteAnalysisStop stop = result.Stops[0];
            Assert.Equal(new[] { "a1-flipped", "a2" }, WindowIds(stop.MemberWindows));
            Assert.Equal(100.0, stop.DockUT);
            Assert.Equal(RdStationAPid, stop.EndpointAtDock.VesselPersistentId);
            Assert.Equal(70.0, stop.ResourceDeliveryManifest["LiquidFuel"], 6);
        }

        // Which of two crossed docks the station flew, from each fact the flight's first recording
        // can give, in both orders; with none, the side that flew more docks, then the earlier one.
        [Theory]
        [InlineData("root")]
        [InlineData("depot")]
        [InlineData("parts")]
        [InlineData("pid")]
        public void RD_FindFlipped_ReadsTheShipFromTheStart(string known)
        {
            RouteConnectionWindow flipped = RdFlippedWindow("flipped", 100.0, 160.0, toShip: 30.0);
            RouteConnectionWindow normal = RdWindow("normal", 300.0, 360.0, deliver: Rd("LiquidFuel", 100.0));
            var ship = new RouteVisits.ShipEvidence
            {
                RootPartUId = known == "root" ? RdShipRoot : 0u,
                DepotRootPartUId = known == "depot" ? RdStationARoot : 0u,
                Parts = known == "parts" ? new List<uint> { RdShipPart } : null,
                Pid = known == "pid" ? RdShipPid : 0u
            };
            Assert.Equal(new[] { 1, -1 }, RouteVisits.FindFlipped(new[] { flipped, normal }, ship));
            Assert.Equal(new[] { -1, 0 }, RouteVisits.FindFlipped(new[] { normal, flipped }, ship));
        }

        [Fact]
        public void RD_FindFlipped_NothingKnown_MoreDocksThenTheEarlier()
        {
            RouteConnectionWindow flipped = RdFlippedWindow("flipped", 100.0, 160.0, toShip: 30.0);
            RouteConnectionWindow normal = RdWindow("normal", 300.0, 360.0, deliver: Rd("LiquidFuel", 100.0));
            RouteConnectionWindow again = RdWindow("again", 500.0, 560.0, deliver: Rd("LiquidFuel", 10.0));
            var unknown = default(RouteVisits.ShipEvidence);
            Assert.Equal(new[] { 1, -1, -1 }, RouteVisits.FindFlipped(new[] { flipped, normal, again }, unknown));
            Assert.Equal(new[] { -1, 0 }, RouteVisits.FindFlipped(new[] { flipped, normal }, unknown));
            Assert.Null(RouteVisits.FindFlipped(new[] { normal, again }, unknown));
        }

        // Mining between keeps two stops (owner decision 2), both at the station: the flipped
        // one is never a stop at the ship itself.
        [Fact]
        public void RD_MiningBeforeAFlippedRedock_TwoStopsAtTheStation()
        {
            Recording rec = AwKscRecording(
                RdWindow("a1", 100.0, 160.0, deliver: Rd("LiquidFuel", 50.0)),
                RdFlippedWindow("a2-flipped", 500.0, 560.0, toShip: -20.0));
            rec.RouteHarvestWindows = new List<RouteHarvestWindow> { RdMiningWindow(200.0, 400.0, 80.0) };

            RouteAnalysisResult result = RouteAnalysisEngine.AnalyzeRecording(rec);

            Assert.True(result.IsEligible, $"got {result.Status}");
            Assert.Equal(2, result.Stops.Count);
            foreach (RouteAnalysisStop stop in result.Stops)
                Assert.Equal(RdStationAPid, stop.EndpointAtDock.VesselPersistentId);
            Assert.Equal(20.0, result.Stops[1].ResourceDeliveryManifest["LiquidFuel"], 6);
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
            Assert.Contains(logLines, l => l.Contains("Route visits: not folded window=a2 after=a1 reason=mining"));
        }

        private static string[] WindowIds(List<RouteConnectionWindow> windows)
        {
            var ids = new string[windows.Count];
            for (int i = 0; i < windows.Count; i++)
                ids[i] = windows[i].WindowId;
            return ids;
        }
    }
}
