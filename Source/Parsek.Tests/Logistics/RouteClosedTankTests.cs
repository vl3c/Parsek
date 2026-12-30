using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// A closed tank named instead of "out of fuel" / "full" (owner, 2026-12-29; design review
    /// S8-G5). The rule stands: a route leaves a closed tank alone.
    /// </summary>
    [Collection("Sequential")]
    public class RouteClosedTankTests : IDisposable
    {
        private const RouteDispatchEvaluator.EligibilityFailureKind Lacks =
            RouteDispatchEvaluator.EligibilityFailureKind.OriginLacksCargo;
        private const RouteDispatchEvaluator.EligibilityFailureKind Full =
            RouteDispatchEvaluator.EligibilityFailureKind.DestinationFull;

        private readonly List<string> logLines = new List<string>();

        public RouteClosedTankTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private static RouteClosedTank Tank(string title, double amount, double free) =>
            new RouteClosedTank { Title = title, Amount = amount, Free = free };

        private static Route Held(RouteDispatchEvaluator.EligibilityFailureKind kind, string detail,
            double shortfall, params RouteStop[] stops)
        {
            var route = new Route { Id = "r1", Name = "Fuel run", Origin = new RouteEndpoint { VesselPersistentId = 10u } };
            route.Stops = new List<RouteStop>(stops);
            route.LastHoldKind = kind;
            route.LastHoldDetail = detail;
            route.LastHoldShortfall = shortfall;
            return route;
        }

        private static RouteStop Stop(uint pid, Dictionary<string, double> delivers = null, Dictionary<string, double> picksUp = null) =>
            new RouteStop
            {
                Endpoint = new RouteEndpoint { VesselPersistentId = pid },
                DeliveryManifest = delivers,
                PickupManifest = picksUp,
            };

        private static Dictionary<string, double> Fuel(double amount) =>
            new Dictionary<string, double> { { "LiquidFuel", amount } };

        /// <summary>Ends by recorded pid; the resolved pid is the recorded one + 1000.</summary>
        private static RouteOrchestrator.ClosedTankProbe Ends(double openRoom, uint withTanks, params RouteClosedTank[] tanks)
        {
            return (Route route, RouteEndpoint endpoint, string resource,
                out uint pid, out List<RouteClosedTank> closed, out double room) =>
            {
                pid = endpoint.VesselPersistentId + 1000u;
                closed = new List<RouteClosedTank>();
                if (endpoint.VesselPersistentId == withTanks && resource == "LiquidFuel")
                    closed.AddRange(tanks);
                room = openRoom;
                return true;
            };
        }

        /// <summary>The Logistics window's two texts for the hold: the long clause and the cell.</summary>
        private static bool TryDescribe(Route route, RouteOrchestrator.ClosedTankProbe probe,
            out string clause, out string compact)
        {
            bool found = RouteOrchestrator.TryFindClosedTank(route, probe, out RouteClosedTank tank);
            clause = found ? LogisticsHoldPresentation.DescribeClosedTank(
                route.LastHoldKind, route.LastHoldDetail, tank, compact: false) : null;
            compact = found ? LogisticsHoldPresentation.DescribeClosedTank(
                route.LastHoldKind, route.LastHoldDetail, tank, compact: true) : null;
            return found;
        }

        // catches: "origin is out of LiquidFuel" beside a full tank the player closed.
        [Fact]
        public void Origin_WithAClosedTank_NamesIt()
        {
            Route route = Held(Lacks, "origin-lacks-LiquidFuel", 90.0);
            Assert.True(TryDescribe(route, Ends(0.0, 10u, Tank("FL-T400 Fuel Tank", 180.0, 0.0)),
                out string clause, out string compact));
            Assert.Equal("origin's LiquidFuel is in a closed tank ('FL-T400 Fuel Tank') - delivers when you open it", clause);
            Assert.Equal("origin's LiquidFuel tank is closed", compact);
            Assert.Equal("Held: origin's LiquidFuel tank is closed", LogisticsHoldPresentation.StatusCellOf(compact));
            Assert.Contains(logLines, l => l.Contains("Hold names a closed tank") && l.Contains("route=r1"));
        }

        // catches: naming a closed tank that would not cover the short (opening it helps nobody).
        [Fact]
        public void Origin_WhoseClosedTankIsTooSmall_KeepsTheOrdinaryWords()
        {
            Route route = Held(Lacks, "LiquidFuel", 90.0);
            Assert.False(TryDescribe(route, Ends(0.0, 10u, Tank("Small", 12.0, 0.0)), out _, out _));
            Assert.False(TryDescribe(route, Ends(0.0, 10u, Tank("Empty", 0.0, 100.0)), out _, out _));
            Assert.False(TryDescribe(route, Ends(0.0, 10u), out _, out _));
        }

        // catches: a pickup source found by its recorded pid instead of the ship the gate resolved.
        [Fact]
        public void PickupSource_NamesTheSourceTheTokenNames()
        {
            Route route = Held(Lacks, "source:1022:Mun Depot:LiquidFuel", 0.0,
                Stop(21u, picksUp: Fuel(50.0)), Stop(22u, picksUp: Fuel(50.0)));
            Assert.True(TryDescribe(route,
                Ends(0.0, 22u, Tank("Small", 10.0, 0.0), Tank("Big", 40.0, 0.0), Tank("Mid", 20.0, 0.0)),
                out string clause, out string compact));
            Assert.Equal("Mun Depot's LiquidFuel is in a closed tank ('Big' and 2 more) - delivers when you open it", clause);
            Assert.Equal("Mun Depot: LiquidFuel tank is closed", compact);
            Assert.False(TryDescribe(route, Ends(0.0, 21u, Tank("Big", 40.0, 0.0)), out _, out _));
        }

        // catches: "destination has no room" for a station whose empty tanks are closed.
        [Fact]
        public void Destination_WithClosedRoom_NamesIt()
        {
            Route route = Held(Full, "destination-full-LiquidFuel", 0.0, Stop(30u, delivers: Fuel(100.0)));
            Assert.True(TryDescribe(route, Ends(0.0, 30u, Tank("Full one", 90.0, 0.0), Tank("Rockomax X200-8", 0.0, 360.0)),
                out string clause, out string compact));
            Assert.Equal("destination's room for LiquidFuel is in a closed tank ('Rockomax X200-8') - delivers when you open it", clause);
            Assert.Equal("LiquidFuel tank is closed", compact);
            // Its open tanks have room again: the hold is over, the closed one is not the reason.
            Assert.False(TryDescribe(route, Ends(25.0, 30u, Tank("Rockomax X200-8", 0.0, 360.0)), out _, out _));
        }

        // catches: a stored part, a reservation, a player's setting or a lost vessel read as a resource.
        [Theory]
        [InlineData(Lacks, "origin-lacks-inventory:evaRepairKit")]
        [InlineData(Lacks, "inventory-state:evaRepairKit")]
        [InlineData(Lacks, "origin-unresolved:gone")]
        [InlineData(Lacks, "source-reserved:7:Depot:LiquidFuel:Other")]
        [InlineData(Lacks, "source:7:Depot:inventory:evaRepairKit")]
        [InlineData(Lacks, "source:7")]
        [InlineData(Lacks, "")]
        [InlineData(Full, "destination-full-on-the-way:LiquidFuel")]
        [InlineData(Full, "destination-full-stored-part:evaRepairKit")]
        [InlineData(Full, "destination-full-part-number:evaRepairKit")]
        [InlineData(Full, "destination-full-cargo-left-out")]
        [InlineData(RouteDispatchEvaluator.EligibilityFailureKind.EndpointLost, "LiquidFuel")]
        public void OtherHolds_NameNoResource(object kind, string detail)
        {
            var k = (RouteDispatchEvaluator.EligibilityFailureKind)kind;
            Assert.False(RouteDispatchEvaluator.TryGetShortResource(k, detail, out _, out _, out string resource), detail);
            Assert.Null(resource);
            Assert.Null(LogisticsHoldPresentation.DescribeClosedTank(k, detail, Tank("T", 1.0, 1.0), compact: false));
        }

        // catches: the Send refusal still saying "out of".
        [Fact]
        public void SendRefusal_SaysTheClosedTankClause()
        {
            Assert.Equal("Send: route 'Fuel run' did not run - origin's LiquidFuel is in a closed tank ('FL-T400 Fuel Tank') - delivers when you open it - route is now Paused",
                RouteSendOncePresentation.BuildBlockedMessage("Fuel run", "r1", Lacks, "LiquidFuel", 90.0,
                    Tank("FL-T400 Fuel Tank", 180.0, 0.0)));
        }

        // catches: the live read missing a closed tank, counting an open one, another resource or
        // a part outside the end's own parts.
        [Fact]
        public void Collect_ReadsTheClosedTanksOfAnUnloadedShip()
        {
            Vessel ship = Unloaded(
                Part("Open tank", Res("LiquidFuel", 50.0, 180.0, true)),
                Part("Closed tank", Res("LiquidFuel", 120.0, 180.0, false), Res("Oxidizer", 5.0, 220.0, false)),
                Part("Visitor's tank", Res("LiquidFuel", 7.0, 90.0, false)));
            var own = new EndpointPartScope(new[] { true, true, false }, false, 1);

            RouteClosedTank only = Assert.Single(RouteOrchestrator.CollectClosedTanks(ship, false, own, "LiquidFuel"));
            Assert.Equal("Closed tank", only.Title);
            Assert.Equal(120.0, only.Amount);
            Assert.Equal(60.0, only.Free);
            Assert.Equal(2, RouteOrchestrator.CollectClosedTanks(ship, false, null, "LiquidFuel").Count);
            Assert.Empty(RouteOrchestrator.CollectClosedTanks(null, false, null, "LiquidFuel"));
        }

        private static ProtoPartResourceSnapshot Res(string name, double amount, double max, bool open)
        {
            var r = (ProtoPartResourceSnapshot)FormatterServices.GetUninitializedObject(typeof(ProtoPartResourceSnapshot));
            r.resourceName = name;
            r.amount = amount;
            r.maxAmount = max;
            r.flowState = open;
            return r;
        }

        private static ProtoPartSnapshot Part(string title, params ProtoPartResourceSnapshot[] resources)
        {
            var part = (ProtoPartSnapshot)FormatterServices.GetUninitializedObject(typeof(ProtoPartSnapshot));
            part.resources = new List<ProtoPartResourceSnapshot>(resources);
            part.partInfo = (AvailablePart)FormatterServices.GetUninitializedObject(typeof(AvailablePart));
            part.partInfo.title = title;
            return part;
        }

        private static Vessel Unloaded(params ProtoPartSnapshot[] parts)
        {
            var pv = (ProtoVessel)FormatterServices.GetUninitializedObject(typeof(ProtoVessel));
            pv.protoPartSnapshots = new List<ProtoPartSnapshot>(parts);
            var vessel = (Vessel)FormatterServices.GetUninitializedObject(typeof(Vessel));
            // Alive to Unity's == without native code.
            typeof(UnityEngine.Object).GetField("m_CachedPtr", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(vessel, new IntPtr(1));
            vessel.protoVessel = pv;
            return vessel;
        }
    }
}
