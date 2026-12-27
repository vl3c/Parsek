using System;
using System.Collections.Generic;
using Parsek;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// Pin the pure destination gate (owner ruling 2026-12-23, "we should definitely
    /// deliver something until B is full"): a run flies when any stop has room for any
    /// of its cargo, is held only when nothing fits anywhere, names the first cargo of
    /// the first delivering stop deterministically, skips pure-pickup stops, and fails
    /// OPEN on an unresolvable stop (null probe - the endpoint gate owns that failure).
    /// </summary>
    [Collection("Sequential")]
    public class RouteDestinationCapacityCheckTests
    {
        /// <summary>Same scripted-probe shape as RouteDeliveryPlannerTests.</summary>
        private sealed class FakeProbe : StoredPartsProbe, IDeliveryCapacityProbe
        {
            public Dictionary<string, double> ResourceCapacity = new Dictionary<string, double>();
            public List<InventorySlotAddress> SlotQueue = new List<InventorySlotAddress>();

            public double ProbeResourceFreeCapacity(string resourceName)
            {
                if (resourceName == null) return 0.0;
                return ResourceCapacity.TryGetValue(resourceName, out double cap) ? cap : 0.0;
            }

            public InventorySlotAddress ProbeFirstEmptyInventorySlot()
                => SlotQueue.Count == 0 ? InventorySlotAddress.None : SlotQueue[0];

            protected override void OnSlotTaken(InventorySlotAddress address)
            {
                if (SlotQueue.Count > 0 && SlotQueue[0].Equals(address))
                    SlotQueue.RemoveAt(0);
            }

            // Parity-fix probe surface: these tests gate on SLOT availability,
            // so stack capacity is 1 (one unit per slot, matching the Quantity=1
            // fixtures) and volume/mass admission is unlimited (everything the
            // caller asks for fits) - the slot queue is the only limiter.
            public int ProbeInventoryStackableQuantity(InventoryPayloadItem item) => 1;

            public int ProbeInventoryUnitsThatFit(InventoryPayloadItem item, int requestedUnits)
                => requestedUnits;

            public void ConsumeInventoryCapacity(InventoryPayloadItem item, int units) { }
        }

        private static InventorySlotAddress Slot(int slotIndex) => new InventorySlotAddress(0, 0, slotIndex);

        private static Route MakeRoute(params RouteStop[] stops)
        {
            return new Route
            {
                Id = "route-1",
                Stops = new List<RouteStop>(stops),
            };
        }

        private static InventoryPayloadItem MakeItem(string hash, string partName)
        {
            return new InventoryPayloadItem
            {
                IdentityHash = hash,
                PartName = partName,
                Quantity = 1,
                SlotsTaken = 1,
            };
        }

        // catches: a fitting manifest holding the route (false full).
        [Fact]
        public void FullFit_Passes()
        {
            var route = MakeRoute(new RouteStop
            {
                DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 100.0 } },
                InventoryDeliveryManifest = new List<InventoryPayloadItem>
                {
                    MakeItem("hashA", "evaJetpack"),
                },
            });
            var probe = new FakeProbe
            {
                ResourceCapacity = new Dictionary<string, double> { { "LiquidFuel", 200.0 } },
                SlotQueue = new List<InventorySlotAddress> { Slot(0) },
            };

            bool ok = RouteDestinationCapacityCheck.HasRoom(
                route, _ => probe, out string token, out int stopIndex);

            Assert.True(ok);
            Assert.Equal(string.Empty, token);
            Assert.Equal(-1, stopIndex);
        }

        // catches: the old all-or-nothing hold. The station has room for 1 of the recorded
        // 100 LiquidFuel, or a full tank and one free slot: the run flies.
        [Theory]
        [InlineData(1.0, 0)]
        [InlineData(0.0, 1)]
        public void SomethingFits_Passes(double freeFuel, int freeSlots)
        {
            var route = MakeRoute(new RouteStop
            {
                DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 100.0 }, { "Oxidizer", 50.0 } },
                InventoryDeliveryManifest = new List<InventoryPayloadItem>
                {
                    MakeItem("hashA", "evaJetpack"),
                    MakeItem("hashB", "sensorThermometer"),
                },
            });
            var probe = new FakeProbe
            {
                ResourceCapacity = new Dictionary<string, double> { { "LiquidFuel", freeFuel } },
            };
            for (int i = 0; i < freeSlots; i++)
                probe.SlotQueue.Add(Slot(i));

            Assert.True(RouteDestinationCapacityCheck.HasRoom(route, _ => probe, out string token, out int stop));
            Assert.Equal(string.Empty, token);
            Assert.Equal(-1, stop);
        }

        // catches: a full station not holding the run, or the token not naming the first
        // cargo (resources by name first, then parts by identity hash). A hair of room
        // left by float noise reads full.
        [Theory]
        [InlineData(0.0)]
        [InlineData(0.004)]
        public void NothingFits_Holds_NamesTheFirstCargo(double freeFuel)
        {
            var route = MakeRoute(new RouteStop
            {
                DeliveryManifest = new Dictionary<string, double> { { "Oxidizer", 50.0 }, { "LiquidFuel", 100.0 } },
                InventoryDeliveryManifest = new List<InventoryPayloadItem> { MakeItem("hashA", "evaJetpack") },
            });
            var probe = new FakeProbe
            {
                ResourceCapacity = new Dictionary<string, double> { { "LiquidFuel", freeFuel } },
            };

            bool ok = RouteDestinationCapacityCheck.HasRoom(
                route, _ => probe, out string token, out int stopIndex);

            Assert.False(ok);
            Assert.Equal("LiquidFuel", token);
            Assert.Equal(0, stopIndex);
        }

        // catches: a parts-only route to a station with no free slot flying, or the token
        // not carrying the stored-part family + part name.
        [Fact]
        public void NoSlotForAnyPart_Holds_NamesStoredPart()
        {
            var route = MakeRoute(new RouteStop
            {
                InventoryDeliveryManifest = new List<InventoryPayloadItem>
                {
                    MakeItem("hashA", "evaJetpack"),
                    MakeItem("hashB", "sensorThermometer"),
                },
            });

            bool ok = RouteDestinationCapacityCheck.HasRoom(
                route, _ => new FakeProbe(), out string token, out int stopIndex);

            Assert.False(ok);
            Assert.Equal("stored-part:evaJetpack", token);
            Assert.Equal(0, stopIndex);
        }

        // catches: a pure-pickup stop (no delivery manifest) holding the route.
        [Fact]
        public void PurePickupStop_NeverHolds()
        {
            var route = MakeRoute(new RouteStop
            {
                PickupManifest = new Dictionary<string, double> { { "Ore", 50.0 } },
            });

            bool ok = RouteDestinationCapacityCheck.HasRoom(
                route, _ => new FakeProbe(), out string token, out _);

            Assert.True(ok);
            Assert.Equal(string.Empty, token);
        }

        // catches: an unresolvable stop (null probe) holding the route - the
        // endpoint eligibility check owns that failure; this gate fails OPEN.
        [Fact]
        public void UnresolvedStop_NullProbe_FailsOpen()
        {
            var route = MakeRoute(new RouteStop
            {
                DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 100.0 } },
            });

            bool ok = RouteDestinationCapacityCheck.HasRoom(
                route, _ => null, out string token, out _);

            Assert.True(ok);
            Assert.Equal(string.Empty, token);
        }

        // catches: one full stop holding a run whose other stop has room (either order),
        // and two full stops flying or naming the wrong one.
        [Theory]
        [InlineData(0.0, 40.0, true)]
        [InlineData(5.0, 0.0, true)]
        [InlineData(0.0, 0.0, false)]
        public void MultiStop_FliesWhileAnyStopHasRoom(double roomA, double roomB, bool expected)
        {
            var route = MakeRoute(
                new RouteStop { DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 10.0 } } },
                new RouteStop { DeliveryManifest = new Dictionary<string, double> { { "Ore", 100.0 } } });
            var probeA = new FakeProbe
            {
                ResourceCapacity = new Dictionary<string, double> { { "LiquidFuel", roomA } },
            };
            var probeB = new FakeProbe
            {
                ResourceCapacity = new Dictionary<string, double> { { "Ore", roomB } },
            };

            bool ok = RouteDestinationCapacityCheck.HasRoom(
                route, i => i == 0 ? (IDeliveryCapacityProbe)probeA : probeB,
                out string token, out int stopIndex);

            Assert.Equal(expected, ok);
            Assert.Equal(expected ? string.Empty : "LiquidFuel", token);
            Assert.Equal(expected ? -1 : 0, stopIndex);
        }

        // catches: two stops at the SAME station each being offered its full free
        // capacity: the caller returns the SAME probe instance per vessel, and the second
        // stop gets what the first leaves.
        [Theory]
        [InlineData(100.0, 60.0, 40.0)]
        [InlineData(50.0, 50.0, 0.0)]
        [InlineData(500.0, 60.0, 60.0)]
        public void SameDestination_TwoStops_ShareTheTanks(double free, double first, double second)
        {
            var route = MakeRoute(
                new RouteStop { DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 60.0 } } },
                new RouteStop { DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 60.0 } } });
            var shared = new FakeProbe
            {
                ResourceCapacity = new Dictionary<string, double> { { "LiquidFuel", free } },
            };

            RouteRunForecast forecast = ForecastOf(route, _ => shared);

            Assert.Equal(first, forecast.Delivered[0][0], 9);
            Assert.Equal(second, forecast.Delivered[0][1], 9);
        }

        // catches: two stops' stored parts each being offered the same single
        // inventory slot (the shared probe's consumed-slot tracking must span stops).
        [Fact]
        public void SameDestination_TwoStops_SharedInventorySlots()
        {
            var route = MakeRoute(
                new RouteStop { InventoryDeliveryManifest = new List<InventoryPayloadItem> { MakeItem("hashA", "evaJetpack") } },
                new RouteStop { InventoryDeliveryManifest = new List<InventoryPayloadItem> { MakeItem("hashB", "sensorThermometer") } });
            var shared = new FakeProbe { SlotQueue = new List<InventorySlotAddress> { Slot(0) } }; // ONE slot

            RouteRunForecast forecast = ForecastOf(route, _ => shared);

            Assert.Equal(1.0, forecast.Delivered[0][0], 9);
            Assert.Equal(0.0, forecast.Delivered[1][1], 9);
        }

        // catches: degenerate inputs throwing or holding (null route / stops /
        // factory all mean "nothing to gate").
        [Fact]
        public void DegenerateInputs_Pass()
        {
            Assert.True(RouteDestinationCapacityCheck.HasRoom(null, _ => null, out _, out _));
            Assert.True(RouteDestinationCapacityCheck.HasRoom(
                new Route { Id = "r", Stops = null }, _ => null, out _, out _));
            Assert.True(RouteDestinationCapacityCheck.HasRoom(
                MakeRoute(new RouteStop()), null, out _, out _));
            Assert.True(RouteDestinationCapacityCheck.HasRoom(null, out _, out _));
        }

        private static RouteRunForecast ForecastOf(Route route, Func<int, IDeliveryCapacityProbe> probeForStop)
        {
            RouteRunCargo cargo = RouteRunCargo.NewRun(route);
            return cargo.Forecast(0, RouteRunRoom.Read(route, cargo, 0, probeForStop));
        }
    }
}
