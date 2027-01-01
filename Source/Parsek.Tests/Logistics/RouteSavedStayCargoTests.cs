using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Xunit;
using Flown = Parsek.Tests.Logistics.RouteSplitStayTests.Flown;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// The cargo of a docked stay the player left and came back to: what another mission's ship, or
    /// nothing recorded at all, moved into or out of the parked ship meanwhile is no exchange of the
    /// dock, so the window stays open and the flight is no route. The same in one sitting is read as
    /// it always was.
    /// </summary>
    [Collection("Sequential")]
    public class RouteSavedStayCargoTests : IDisposable
    {
        private const uint Ship = RouteSplitStayTests.Ship, DepotA = RouteSplitStayTests.DepotA,
            DepotB = RouteSplitStayTests.DepotB, TugTank = 601u;
        private const string PairLaunch = "0123456789abcdef0123456789abcdef",
            ShipLaunch = "11111111111111111111111111111111", ElseLaunch = "22222222222222222222222222222222";
        private readonly List<string> log = new List<string>();

        public RouteSavedStayCargoTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = l => log.Add(l);
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
        }

        public void Dispose()
        {
            RecordingStore.ResetForTesting();
            ParsekScenario.SetInstanceForTesting(null);
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static ConfigNode Vessel(params (uint pid, double ore)[] parts) => RouteSplitStayTests.Vessel(parts);

        /// <summary>A committed flight of another mission that docked at <paramref name="dockUT"/>.</summary>
        private static RouteConnectionWindow OtherDock(
            double dockUT, double undockUT, uint[] ship, uint[] target, string targetLaunch = null, string treeId = "tug")
        {
            var window = new RouteConnectionWindow
            {
                WindowId = "other-" + treeId, DockUT = dockUT, UndockUT = undockUT,
                TransportPartPersistentIds = ship.ToList(), EndpointPartPersistentIds = target.ToList(),
                EndpointAtDock = new RouteEndpoint { LaunchGuid = targetLaunch },
            };
            RecordingStore.AddRecordingWithTreeForTesting(new Recording
            {
                RecordingId = treeId + "-docked", TreeId = treeId, VesselName = "Tug",
                ExplicitStartUT = dockUT, ExplicitEndUT = double.IsNaN(undockUT) ? dockUT + 50.0 : undockUT,
                RouteConnectionWindows = new List<RouteConnectionWindow> { window },
            });
            RecordingStore.BumpStateVersion();
            return window;
        }

        // Docks at A, is left at 120 and flown again from 1000, undocks at 1100, delivers 500 at B.
        private static Flown LoadedWhileParked(
            (double ship, double depot) docked, (double ship, double depot) back, (double ship, double depot) parted,
            Action<Flown> meanwhile = null, bool away = true)
        {
            var f = new Flown();
            f.Dock(100.0, new[] { Ship }, new[] { DepotA }, Vessel((Ship, docked.ship), (DepotA, docked.depot)));
            if (away)
                f.LeaveAndComeBack(120.0, 1000.0, Vessel((Ship, back.ship), (DepotA, back.depot)));
            meanwhile?.Invoke(f);
            f.Undock(1100.0, Vessel((Ship, parted.ship)), Vessel((DepotA, parted.depot)));
            f.Dock(1300.0, new[] { Ship }, new[] { DepotB }, Vessel((Ship, parted.ship), (DepotB, 0)));
            f.Undock(1400.0, Vessel((Ship, 0)), Vessel((DepotB, parted.ship)));
            return f;
        }

        private static string Say(RouteAnalysisResult r) => r.Status + " " + r.RejectDetail + " " + string.Join(" | ",
            (r.Stops ?? new List<RouteAnalysisStop>()).Select(s => "dock=" + s.DockUT));

        private void AssertLeftOpen(Flown f, string why)
        {
            RouteAnalysisResult r = RouteAnalysisEngine.AnalyzeTree(f.Tree);
            Assert.False(r.IsEligible, "analysis " + Say(r));
            Assert.Contains(log, l => l.Contains("[INFO][Flight] Route window of a split stay stays open: " + why));
        }

        // catches: ore another mission's tug pumped into the parked ship offered as free cargo, also
        // where the depot gave a part of it.
        [Theory]
        [InlineData(0.0)]
        [InlineData(100.0)]
        public void CargoFromNowhere_IsNoRoute(double fromDepot)
        {
            Flown f = LoadedWhileParked((0, fromDepot), (500, fromDepot), (500 + fromDepot, 0));
            AssertLeftOpen(f, "the ship gained cargo the other vessel did not lose");
            Assert.Contains(log, l => l.Contains("resource=Ore") && l.Contains("gained=" + (500 + fromDepot))
                && l.Contains("otherLost=" + fromDepot));
        }

        // catches: the same gain refused in one sitting, which a flight recorded whole never was.
        [Fact]
        public void TheSameGainInOneSitting_ReadsAsBefore()
        {
            Flown f = LoadedWhileParked((0, 0), (0, 0), (500, 0), away: false);
            RouteAnalysisResult r = RouteAnalysisEngine.AnalyzeTree(f.Tree);
            Assert.True(r.IsEligible, "analysis " + Say(r));
        }

        // catches: a full ship's own mining while docked taken for cargo from nowhere.
        [Theory]
        [InlineData(500.0, true)]
        [InlineData(499.9995, true)]
        [InlineData(300.0, false)]
        public void WhatTheShipMinedWhileDocked_IsExplained(double mined, bool closes)
        {
            Flown f = LoadedWhileParked((0, 0), (0, 0), (500, 0), g => g.Leg.RouteHarvestWindows = new List<RouteHarvestWindow>
            {
                new RouteHarvestWindow
                {
                    WindowId = "h", StartUT = 1010.0, EndUT = 1090.0,
                    StartTransportResources = Ore(0), EndTransportResources = Ore(mined),
                },
            });
            Assert.Equal(closes, log.Any(l => l.Contains("Route window of a split stay completed:")));
            Assert.Equal(!closes, log.Any(l => l.Contains("the ship gained cargo")));
            Assert.Equal(closes, f.Tree.Recordings.Values.Any(r => r.RouteConnectionWindows?.Any(
                w => w.DockUT == 100.0 && w.UndockUT == 1100.0) == true));
        }

        private static Dictionary<string, ResourceAmount> Ore(double amount) => new Dictionary<string, ResourceAmount>
            { ["Ore"] = new ResourceAmount { amount = amount, maxAmount = 1000.0 } };

        // catches: ore the tug took out of the parked ship read as delivered to the station, which a
        // supply route filled meanwhile. Nothing in the amounts tells it; the tug's own dock does,
        // whichever of the two ships it went to, and also when it is still docked there.
        [Theory]
        [InlineData(Ship, 800.0)]
        [InlineData(DepotA, 800.0)]
        [InlineData(DepotA, double.NaN)]
        public void AnotherMissionsShipDockedDuringTheStay_IsNoRoute(uint at, double leftUT)
        {
            OtherDock(500.0, leftUT, new[] { TugTank }, new[] { at });
            var f = new Flown();
            f.Dock(100.0, new[] { Ship }, new[] { DepotA }, Vessel((Ship, 500), (DepotA, 0)));
            f.LeaveAndComeBack(120.0, 1000.0, Vessel((Ship, 0), (DepotA, 500)));
            f.Undock(1100.0, Vessel((Ship, 0)), Vessel((DepotA, 500)));
            AssertLeftOpen(f, "a ship of another flight docked during the stay");
            Assert.Contains(log, l => l.Contains("other=tug-docked") && l.Contains("otherDockUT=500"));
        }

        private static RouteConnectionWindow Visit(
            double undockUT, (double ore, double ec) before, (double ore, double ec) after, uint storedAfter = 0u)
        {
            Dictionary<string, ResourceAmount> Held((double ore, double ec) a) => new Dictionary<string, ResourceAmount>
            {
                ["Ore"] = new ResourceAmount { amount = a.ore, maxAmount = 1000.0 },
                ["ElectricCharge"] = new ResourceAmount { amount = a.ec, maxAmount = 1000.0 },
            };
            RouteConnectionWindow w = OtherDock(500.0, undockUT, new[] { TugTank }, new[] { Ship, DepotA });
            w.DockEndpointResources = Held(before);
            w.UndockEndpointResources = Held(after);
            if (storedAfter > 0u)
                w.UndockEndpointInventory = new List<InventoryPayloadItem>
                    { new InventoryPayloadItem { IdentityHash = "kit", PartName = "kit", Quantity = (int)storedAfter, SlotsTaken = 1 } };
            return w;
        }

        // catches: a crew ship that came and went costing the tanker its offer. What the two ships
        // moved between themselves meanwhile, and the power they used, is no cargo of the visitor.
        [Fact]
        public void AVisitThatLeftTheCargoAsItWas_DoesNotCount()
        {
            Visit(600.0, (500, 900), (500, 100));
            AssertDelivers(Delivery(), 400.0);
        }

        // Mirrors: cargo or a stored part came or went, the visitor is still there, nobody read the amounts.
        [Theory]
        [InlineData(600.0, 490.0, 0u)]
        [InlineData(600.0, 510.0, 0u)]
        [InlineData(600.0, 500.0, 1u)]
        [InlineData(double.NaN, 500.0, 0u)]
        [InlineData(600.0, double.NaN, 0u)]
        public void AVisitThatMovedCargo_OrMayHave_IsNoRoute(double leftUT, double oreAfter, uint storedAfter)
        {
            RouteConnectionWindow w = Visit(leftUT, (500, 0), (oreAfter, 0), storedAfter);
            if (double.IsNaN(oreAfter))
                w.UndockEndpointResources = null;
            Flown f = Delivery();
            f.Undock(1100.0, Vessel((Ship, 100)), Vessel((DepotA, 400)));
            AssertLeftOpen(f, "a ship of another flight docked during the stay");
        }

        private static Flown Delivery()
        {
            var f = new Flown();
            f.Dock(100.0, new[] { Ship }, new[] { DepotA }, Vessel((Ship, 500), (DepotA, 0)));
            f.LeaveAndComeBack(120.0, 1000.0, Vessel((Ship, 500), (DepotA, 0)));
            return f;
        }

        private void AssertDelivers(Flown f, double delivered, double shipLeft = 100.0)
        {
            f.Undock(1100.0, Vessel((Ship, shipLeft)), Vessel((DepotA, delivered)));
            RouteAnalysisResult r = RouteAnalysisEngine.AnalyzeTree(f.Tree);
            Assert.True(r.IsEligible, "analysis " + Say(r));
            Assert.Equal(delivered, Assert.Single(r.Stops).ResourceDeliveryManifest["Ore"]);
        }

        // catches: a station other missions built or visit refusing every saved stay at it: a dock
        // from before the ship came (a module, still there), one after it left, one that ended before.
        [Theory]
        [InlineData(50.0, double.NaN)]
        [InlineData(50.0, 90.0)]
        [InlineData(1200.0, 1300.0)]
        [InlineData(double.NaN, double.NaN)]
        public void OtherDocksOutsideTheStay_DoNotCount(double dockUT, double undockUT)
        {
            OtherDock(dockUT, undockUT, new[] { TugTank }, new[] { DepotA });
            AssertDelivers(Delivery(), 400.0);
        }

        // catches: another ship elsewhere, and the flight's own saved rows, taken for a visitor.
        [Fact]
        public void ADockElsewhere_AndTheFlightsOwnRows_DoNotCount()
        {
            OtherDock(500.0, 600.0, new[] { TugTank }, new[] { DepotB });
            Flown f = Delivery();
            OtherDock(500.0, 600.0, new[] { TugTank }, new[] { DepotA }, treeId: f.Tree.Id);
            foreach (Recording rec in f.Tree.Recordings.Values.ToList())
                RecordingStore.AddRecordingWithTreeForTesting(rec);
            RecordingStore.BumpStateVersion();
            AssertDelivers(f, 400.0);
        }

        // catches: a copy of the same craft docked elsewhere (part ids are baked into the craft file)
        // refusing a flight although its launch says it is another ship, and a launch nobody read, or
        // one that is the pair's, believed to be another.
        [Theory]
        [InlineData(ElseLaunch, "both", true)]
        [InlineData(PairLaunch, "both", false)]
        [InlineData(ShipLaunch, "both", false)]
        [InlineData(null, "both", false)]
        [InlineData(ElseLaunch, "ship", false)]
        [InlineData(ElseLaunch, "station", false)]
        public void ALaunchThatIsNeitherOfThePair_IsAnotherShip(string otherAt, string known, bool closes)
        {
            OtherDock(500.0, 600.0, new[] { TugTank }, new[] { DepotA }, otherAt);
            var f = new Flown();
            f.Leg.RecordedVesselGuid = known == "station" ? null : ShipLaunch;
            RouteConnectionWindow w = f.Dock(100.0, new[] { Ship }, new[] { DepotA }, Vessel((Ship, 500), (DepotA, 0)));
            RouteEndpoint at = w.EndpointAtDock.Value;
            at.LaunchGuid = known == "ship" ? null : PairLaunch;
            w.EndpointAtDock = at;
            f.LeaveAndComeBack(120.0, 1000.0, Vessel((Ship, 500), (DepotA, 0)));
            f.Undock(1100.0, Vessel((Ship, 100)), Vessel((DepotA, 400)));
            Assert.Equal(closes, RouteAnalysisEngine.AnalyzeTree(f.Tree).IsEligible);
        }

        // catches: the pair cleared by a launch id it may have taken when the ship it went by left it.
        [Fact]
        public void PairThatLostAPart_IsNotToldByItsLaunch()
        {
            const uint probe = 301u;
            OtherDock(500.0, 600.0, new[] { TugTank }, new[] { DepotA }, ElseLaunch);
            var f = new Flown();
            f.Leg.RecordedVesselGuid = ShipLaunch;
            ConfigNode trio = Vessel((Ship, 500), (DepotA, 0), (probe, 0));
            trio.GetNodes("PART")[2].RemoveNodes("RESOURCE"); // holds no cargo, so its going is no reason of its own
            RouteConnectionWindow w = f.Dock(100.0, new[] { Ship }, new[] { DepotA, probe }, trio);
            RouteEndpoint at = w.EndpointAtDock.Value;
            at.LaunchGuid = PairLaunch;
            w.EndpointAtDock = at;
            f.LeaveAndComeBack(120.0, 1000.0, Vessel((Ship, 500), (DepotA, 0)));
            f.Undock(1100.0, Vessel((Ship, 100)), Vessel((DepotA, 400)));
            AssertLeftOpen(f, "a ship of another flight docked during the stay");
        }

        // catches: ore mined before the dock counted as mined while docked.
        [Theory]
        [InlineData(100.0, true)]
        [InlineData(90.0, false)]
        public void OnlyMiningSinceTheDockExplainsAGain(double startUT, bool explained)
        {
            var leg = new Recording
            {
                RouteHarvestWindows = new List<RouteHarvestWindow>
                {
                    null,
                    new RouteHarvestWindow { StartUT = startUT, EndUT = 200.0, StartTransportResources = Ore(0), EndTransportResources = Ore(500) },
                },
            };
            var window = new RouteConnectionWindow
            {
                DockUT = 100.0, UndockUT = 300.0, DockTransportResources = Ore(0), UndockTransportResources = Ore(500),
                DockEndpointResources = Ore(0), UndockEndpointResources = Ore(100),
            };
            Assert.Equal(explained, RouteSplitStay.FindUnexplainedGain(new List<Recording> { new Recording(), leg }, window) == null);
        }

        // catches: a visitor whose own ship holds the pair's part ids cleared by the launch of what it
        // docked with.
        [Fact]
        public void PairFlownByAnotherMissionToADock_IsNoRoute()
        {
            OtherDock(500.0, 600.0, new[] { Ship, DepotA }, new[] { TugTank }, ElseLaunch);
            Flown f = Delivery();
            f.Undock(1100.0, Vessel((Ship, 100)), Vessel((DepotA, 400)));
            AssertLeftOpen(f, "a ship of another flight docked during the stay");
        }

        // catches: the everyday stays refused: a station that used or refined some of what it got
        // while the player was away, and a depot that filled the ship and lost the same.
        [Fact]
        public void StationThatUsedSomeOfIt_StillDelivers() => AssertDelivers(Delivery(), 250.0);

        [Fact]
        public void DepotThatFilledTheShip_StillLoads()
        {
            Flown f = LoadedWhileParked((0, 500), (0, 500), (500, 0));
            RouteAnalysisResult r = RouteAnalysisEngine.AnalyzeTree(f.Tree);
            Assert.True(r.IsEligible, "analysis " + Say(r));
            Assert.Equal(500.0, r.Stops[0].ResourceLoadManifest["Ore"]);
        }

        [Fact]
        public void AKerbalOutsideInEachVisit_StillDelivers()
        {
            var f = new Flown();
            ConfigNode pair = Vessel((Ship, 500), (DepotA, 0));
            f.Dock(100.0, new[] { Ship }, new[] { DepotA }, pair);
            f.Board(110.0, f.Eva(105.0, pair), pair);
            f.LeaveAndComeBack(120.0, 1000.0, pair);
            f.Board(1020.0, f.Eva(1010.0, pair), pair);
            AssertDelivers(f, 400.0);
        }

        // catches: a stored part from nowhere. The analysis refuses it in any stay, so nothing is
        // checked at the undock.
        [Fact]
        public void StoredPartFromNowhere_IsNoRoute()
        {
            Flown f = Delivery();
            f.Undock(1100.0, Vessel((Ship, 100)), Vessel((DepotA, 400)));
            RouteConnectionWindow copy = f.Closed.RouteConnectionWindows.Single();
            copy.UndockTransportInventory = new List<InventoryPayloadItem>
                { new InventoryPayloadItem { IdentityHash = "wheel", PartName = "wheel", Quantity = 1 } };
            Assert.Equal(RouteAnalysisStatus.MixedPickupDelivery, RouteAnalysisEngine.AnalyzeTree(f.Tree).Status);
        }
    }
}
