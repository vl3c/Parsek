using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// The extra propellant a circling run burns (docs/dev/plans/plan-route-catch-up-hop.md 5): how
    /// much it is, and that every reader of the route's rows takes it for fuel, not for cargo. The
    /// charge of real runs is in <see cref="RouteRoundTripStayLaneTests"/>.
    /// </summary>
    [Collection("Sequential")]
    public class RouteCirclingFuelTests : IDisposable
    {
        public RouteCirclingFuelTests()
        {
            RouteCirclingFuel.ResetForTesting();
        }

        public void Dispose()
        {
            RouteCirclingFuel.ResetForTesting();
        }

        private static RouteCirclingFuel.EngineFacts Engine(double isp, double thrust, params (string, double, double)[] mix)
        {
            var e = new RouteCirclingFuel.EngineFacts { VacuumIsp = isp, Thrust = thrust };
            foreach ((string name, double ratio, double density) in mix)
                e.Propellants.Add(new RouteCirclingFuel.EnginePropellant { Name = name, Ratio = ratio, Density = density });
            return e;
        }

        private static RouteCirclingFuel.EngineFacts Terrier()
            => Engine(345.0, 60.0, ("LiquidFuel", 0.9, 0.005), ("Oxidizer", 1.1, 0.005));

        [Fact]
        public void OneEngine_BurnsByTheRocketEquation_InItsOwnMixture()
        {
            Dictionary<string, double> fuel = RouteCirclingFuel.Amounts(10.0, 45.0, new[] { Terrier() });
            // 10 t * (1 - exp(-45 / 3383.29)) = 0.13213 t, 0.005 t a unit: 26.42 units, 9 to 11.
            Assert.Equal(new[] { "LiquidFuel", "Oxidizer" }, fuel.Keys.OrderBy(k => k));
            Assert.Equal(11.891, fuel["LiquidFuel"], 2);
            Assert.Equal(14.534, fuel["Oxidizer"], 2);
        }

        [Fact]
        public void SeveralEngines_ShareTheBurnByTheirMassFlow()
        {
            RouteCirclingFuel.EngineFacts mono = Engine(240.0, 2.0, ("MonoPropellant", 1.0, 0.004));
            Dictionary<string, double> fuel = RouteCirclingFuel.Amounts(10.0, 45.0, new[] { Terrier(), mono });
            double flowMain = 60.0 / 345.0, flowMono = 2.0 / 240.0;
            double tons = 10.0 * (1.0 - Math.Exp(-45.0 * (flowMain + flowMono) / (62.0 * RouteCirclingFuel.StandardGravity)));
            Assert.Equal(tons * flowMono / (flowMain + flowMono) / 0.004, fuel["MonoPropellant"], 9);
            Assert.Equal(tons, fuel["MonoPropellant"] * 0.004 + (fuel["LiquidFuel"] + fuel["Oxidizer"]) * 0.005, 9);
        }

        [Fact]
        public void APropellantWithoutMass_IsNotCharged()
        {
            Dictionary<string, double> fuel = RouteCirclingFuel.Amounts(5.0, 30.0,
                new[] { Engine(4200.0, 2.0, ("ElectricCharge", 1.8, 0.0), ("XenonGas", 0.1, 0.0001)) });
            Assert.Equal(new[] { "XenonGas" }, fuel.Keys);
            Assert.Equal(5.0 * (1.0 - Math.Exp(-30.0 / (4200.0 * RouteCirclingFuel.StandardGravity))) / 0.0001, fuel["XenonGas"], 6);
        }

        [Fact]
        public void NothingToBurn_OrNoUsableEngine_ChargesNothing()
        {
            Assert.Null(RouteCirclingFuel.Amounts(10.0, 0.0, new[] { Terrier() }));
            // 0.003 m/s for 10 t is under 0.01 units.
            Assert.Null(RouteCirclingFuel.Amounts(10.0, 0.003, new[] { Terrier() }));
            Assert.Null(RouteCirclingFuel.Amounts(0.0, 45.0, new[] { Terrier() }));
            Assert.Null(RouteCirclingFuel.Amounts(10.0, 45.0, new RouteCirclingFuel.EngineFacts[0]));
            Assert.Null(RouteCirclingFuel.Amounts(10.0, 45.0, new[] { Engine(0.0, 60.0, ("LiquidFuel", 1.0, 0.005)) }));
        }

        [Fact]
        public void WhatTheStationHasNoTankFor_IsLeftOut()
        {
            var wanted = new Dictionary<string, double> { { "LiquidFuel", 1.0 }, { "Oxidizer", 2.0 } };
            Assert.Equal(new[] { "Oxidizer" }, RouteCirclingFuel.OfTanks(wanted, n => n == "Oxidizer").Keys);
            Assert.Null(RouteCirclingFuel.OfTanks(wanted, n => false));
            Assert.Null(RouteCirclingFuel.OfTanks(null, n => true));
        }

        [Fact]
        public void TheShipsMass_IsItsDryPartsPlusWhatItSetOutWith()
        {
            var snapshot = new ConfigNode("VESSEL");
            foreach (string mass in new[] { "1.5", "0.25" })
                snapshot.AddNode("PART").AddValue("mass", mass);
            var aboard = new Dictionary<string, ResourceAmount>
            {
                { "LiquidFuel", new ResourceAmount { amount = 100.0, maxAmount = 400.0 } },
                { "ElectricCharge", new ResourceAmount { amount = 50.0, maxAmount = 50.0 } },
            };
            Assert.Equal(2.25, RouteCirclingFuel.ShipMassTons(snapshot, aboard, n => n == "LiquidFuel" ? 0.005 : 0.0), 9);
        }

        private static RouteEvent FuelRow(string cycle = "cycle-0") => new RouteEvent
        {
            Type = RouteEventType.RouteFuelDebited, UT = 100.0, RunUT = 99.0, RouteId = "route-a", RouteCycleId = cycle,
            RouteStopIndex = -1, Sequence = 4, RouteOriginVesselPid = 7u,
            RouteResourceManifest = new Dictionary<string, double> { { "LiquidFuel", 12.0 } },
        };

        [Fact]
        public void TheRow_SurvivesASave()
        {
            var node = new ConfigNode("LOG");
            FuelRow().SerializeInto(node);
            RouteEvent read = RouteEvent.DeserializeFrom(node.GetNodes(RouteEvent.NodeName).Single(), out string why);
            Assert.Null(why);
            Assert.Equal(RouteEventType.RouteFuelDebited, read.Type);
            Assert.Equal(12.0, read.RouteResourceManifest["LiquidFuel"]);
            Assert.Equal(7u, read.RouteOriginVesselPid);
        }

        // The ship does not carry it to a stop, so what the origin still owes for the cargo is the same.
        [Fact]
        public void TheRow_IsNoCargoAboard()
        {
            var route = new Route
            {
                Id = "route-a",
                CostManifest = new Dictionary<string, double> { { "LiquidFuel", 50.0 } },
                Origin = new RouteEndpoint { VesselPersistentId = 7u },
                Stops = new List<RouteStop>
                {
                    new RouteStop { DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 50.0 } } },
                },
            };
            RouteRunCargo cargo = RouteRunCargo.FromRows(route, "cycle-0", new[] { FuelRow() });
            Assert.False(cargo.AnythingAboard);
            Assert.Equal(0.0, cargo.AboardAt("LiquidFuel", false, 0));
            Assert.Equal(50.0, cargo.Lines.Single().Cost);
        }

        // A rewind that takes the run back takes the fuel along like the cargo the origin paid.
        [Fact]
        public void ARetiredRow_IsStashedAsTakenFromTheOrigin()
        {
            var route = new Route
            {
                Id = "route-a",
                Origin = new RouteEndpoint { VesselPersistentId = 7u, LaunchGuid = "guid-a" },
            };
            Assert.True(RouteEventRetire.IsPhysicalRouteMutation(FuelRow()));
            RetiredRouteCargoRow row = RetiredRouteCargoStore.BuildRow(FuelRow(), 50.0, route);
            Assert.True(row.TookFromVessel);
            Assert.Equal("guid-a", row.EndpointGuid);
            Assert.Equal(7u, row.ActualVesselPid);
            Assert.Equal(12.0, row.Resources["LiquidFuel"]);
            // A cargo payment of the same run at the same moment is another row.
            RouteEvent paid = FuelRow();
            paid.Type = RouteEventType.RouteCargoDebited;
            Assert.NotEqual(
                RetiredRouteCargoStore.RowKey("route-a", "cycle-0", -1, FuelRow().Type, 100.0),
                RetiredRouteCargoStore.RowKey("route-a", "cycle-0", -1, paid.Type, 100.0));
        }

        private static RouteEvent Sent(string cycle) => new RouteEvent
        {
            Type = RouteEventType.RouteDispatched, UT = 100.0, RouteId = "route-a", RouteCycleId = cycle,
        };

        [Fact]
        public void TheRouteHistory_NamesItBesideTheCost()
        {
            RouteEvent paid = FuelRow();
            paid.Type = RouteEventType.RouteCargoDebited;
            paid.RouteResourceManifest = new Dictionary<string, double> { { "Ore", 50.0 } };
            string Label(params RouteEvent[] rows) => RouteHistoryBuilder.Build(
                rows, "route-a", "origin", "origin", i => "stop", i => "stop", null).Single().Label;
            Assert.Equal("Run 1: Sent, cost 50.0 Ore, extra fuel 12.0 LiquidFuel", Label(Sent("cycle-0"), FuelRow(), paid));
            Assert.Equal("Run 1: Sent, extra fuel 12.0 LiquidFuel", Label(Sent("cycle-0"), FuelRow()));
            Assert.Equal("Run 1: Sent, cost 50.0 Ore", Label(Sent("cycle-0"), paid));
        }

        // Four runs of one warp are one line, folded or not.
        [Fact]
        public void TheRouteHistory_SumsItOverAWarp()
        {
            var groups = new List<List<RouteEvent>>();
            for (int i = 0; i < 4; i++)
            {
                var group = new List<RouteEvent> { Sent("cycle-" + i), FuelRow("cycle-" + i) };
                foreach (RouteEvent e in group)
                {
                    e.UT = 5000.0;
                    e.RunUT = 1000.0 + 500.0 * i;
                    e.CatchUpUT = 900.0;
                }
                groups.Add(group);
            }
            RouteRunTable table = RouteRunTable.TryCreate(groups);
            Assert.NotNull(table);
            string[] Labels(IReadOnlyList<RouteEvent> rows) => RouteHistoryBuilder.Build(
                rows, "route-a", "origin", "origin", i => "stop", i => "stop", null).Select(r => r.Label).ToArray();
            var expected = new[] { "Runs 1 to 4: Sent (extra fuel 48.0 LiquidFuel)" };
            Assert.Equal(expected, Labels(groups.SelectMany(g => g).ToList()));
            Assert.Equal(expected, Labels(new[] { table.ToStoredRow() }));
        }
    }
}
