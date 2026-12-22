using System.Collections.Generic;
using System.Globalization;
using Parsek;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// Truth table of the provenance clamp (plan-route-loop-start-choice.md 2.3,
    /// cargo cases C1 to C7; C3, C5 and C6 are shape cases the analysis decides
    /// and are pinned in <see cref="RouteTrimTests"/>).
    /// </summary>
    public class RouteProvenanceClampTests
    {
        private static Dictionary<string, double> D(params (string name, double amount)[] entries)
        {
            var d = new Dictionary<string, double>();
            foreach (var e in entries)
                d[e.name] = e.amount;
            return d;
        }

        private static InventoryPayloadItem Part(string kind, int quantity, int slots)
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

        private static RouteProvenanceClampStop Deliver(Dictionary<string, double> delivery,
            Dictionary<string, double> load = null)
        {
            return new RouteProvenanceClampStop { Delivery = delivery, Load = load };
        }

        // C1: cargo that came from Kerbin is not the start depot's: only what the
        // depot loaded is delivered.
        [Fact]
        public void C1_PreStartCargo_IsNotDelivered()
        {
            RouteProvenanceClampResult r = RouteProvenanceClamp.Apply(
                D(("Ore", 40.0)), null,
                new[] { Deliver(D(("Ore", 30.0), ("LiquidFuel", 50.0))) });

            Assert.Equal(D(("Ore", 30.0)), r.Deliveries[0]);
            Assert.Equal(D(("Ore", 30.0)), r.OriginDraw);
            Assert.Equal(1, r.DroppedEntries);
            Assert.Equal(0, r.ReducedEntries);
        }

        // C2: the depot loaded more than was delivered (fuel burned on the way):
        // it pays only what is delivered.
        [Fact]
        public void C2_LoadAboveDelivery_DepotPaysTheDelivery()
        {
            RouteProvenanceClampResult r = RouteProvenanceClamp.Apply(
                D(("LiquidFuel", 100.0)), null,
                new[] { Deliver(D(("LiquidFuel", 60.0))) });

            Assert.Equal(D(("LiquidFuel", 60.0)), r.Deliveries[0]);
            Assert.Equal(D(("LiquidFuel", 60.0)), r.OriginDraw);
            Assert.Equal(0, r.DroppedEntries + r.ReducedEntries);
        }

        // A delivery above what came aboard after the start is lowered to it.
        [Fact]
        public void DeliveryAboveLoad_IsLowered()
        {
            RouteProvenanceClampResult r = RouteProvenanceClamp.Apply(
                D(("Ore", 40.0)), null,
                new[] { Deliver(D(("Ore", 55.0))) });

            Assert.Equal(D(("Ore", 40.0)), r.Deliveries[0]);
            Assert.Equal(D(("Ore", 40.0)), r.OriginDraw);
            Assert.Equal(1, r.ReducedEntries);
        }

        // One budget across stops: a second stop gets what the first left.
        [Fact]
        public void TwoStops_ShareOneBudget()
        {
            RouteProvenanceClampResult r = RouteProvenanceClamp.Apply(
                D(("Ore", 40.0)), null,
                new[] { Deliver(D(("Ore", 30.0))), Deliver(D(("Ore", 30.0))) });

            Assert.Equal(D(("Ore", 30.0)), r.Deliveries[0]);
            Assert.Equal(D(("Ore", 10.0)), r.Deliveries[1]);
            Assert.Equal(D(("Ore", 40.0)), r.OriginDraw);
        }

        // C4: a later pickup joins the pool at its dock; the start depot is drawn
        // first, so it pays the most it can and the pickup covers the rest.
        [Fact]
        public void C4_LaterPickup_JoinsThePool_OriginDrawnFirst()
        {
            RouteProvenanceClampResult r = RouteProvenanceClamp.Apply(
                D(("Ore", 20.0)), null,
                new[]
                {
                    Deliver(null, load: D(("Ore", 30.0))),
                    Deliver(D(("Ore", 60.0)))
                });

            Assert.Null(r.Deliveries[0]);
            Assert.Equal(D(("Ore", 50.0)), r.Deliveries[1]);
            Assert.Equal(D(("Ore", 20.0)), r.OriginDraw);
        }

        // C4 order: a pickup AFTER a delivery cannot feed it.
        [Fact]
        public void C4_PickupAfterTheDelivery_DoesNotFeedIt()
        {
            RouteProvenanceClampResult r = RouteProvenanceClamp.Apply(
                D(("Ore", 10.0)), null,
                new[]
                {
                    Deliver(D(("Ore", 30.0))),
                    Deliver(null, load: D(("Ore", 30.0)))
                });

            Assert.Equal(D(("Ore", 10.0)), r.Deliveries[0]);
            Assert.Null(r.Deliveries[1]);
        }

        // C7: stored parts clamp per payload kind; slots scale with the count and
        // the stored-part node carries the clamped quantity.
        [Fact]
        public void C7_Inventory_ClampsPerKind()
        {
            RouteProvenanceClampResult r = RouteProvenanceClamp.Apply(
                null, new List<InventoryPayloadItem> { Part("jetpack", 3, 3) },
                new[]
                {
                    new RouteProvenanceClampStop
                    {
                        InventoryDelivery = new List<InventoryPayloadItem>
                            { Part("jetpack", 5, 5), Part("drill", 1, 2) }
                    }
                });

            InventoryPayloadItem delivered = Assert.Single(r.InventoryDeliveries[0]);
            Assert.Equal("jetpack", delivered.IdentityHash);
            Assert.Equal(3, delivered.Quantity);
            Assert.Equal(3, delivered.SlotsTaken);
            Assert.Equal("3", delivered.StoredPartSnapshot.GetValue("quantity"));
            InventoryPayloadItem drawn = Assert.Single(r.OriginInventoryDraw);
            Assert.Equal(3, drawn.Quantity);
            Assert.Equal(1, r.ReducedEntries);
            Assert.Equal(1, r.DroppedEntries);
            Assert.Empty(r.OriginDraw);
        }

        // The harvest term is an input (Step C): it joins the other pool, never
        // the origin draw.
        [Fact]
        public void HarvestBefore_JoinsThePool_NotTheOriginDraw()
        {
            RouteProvenanceClampResult r = RouteProvenanceClamp.Apply(
                null, null,
                new[]
                {
                    new RouteProvenanceClampStop
                    {
                        HarvestBefore = D(("Ore", 10.0)),
                        Delivery = D(("Ore", 20.0))
                    }
                });

            Assert.Equal(D(("Ore", 10.0)), r.Deliveries[0]);
            Assert.Empty(r.OriginDraw);
        }

        // catches: the converted input drawn in the wrong order (owner ruling
        // 2026-12-19, "Charge the converted input"). The converters ran before the
        // dock, so their input draws on the harvest and the pool before the stop's
        // own load, in the stop's order (origin first or last), and it is never
        // delivered. Here Ore 50 converted, harvest Ore 30 before it, a load of
        // Ore 40 after it, and the next stop delivers Ore 40.
        [Theory]
        [InlineData(true, 90.0)]
        [InlineData(false, 20.0)]
        public void ConvertedBefore_DrawsBeforeTheStopsLoad_InTheStopsOrder(
            bool originFirst, double originOre)
        {
            RouteProvenanceDrawOrder order = originFirst
                ? RouteProvenanceDrawOrder.OriginFirst : RouteProvenanceDrawOrder.OriginLast;
            var stops = new[]
            {
                new RouteProvenanceClampStop
                {
                    HarvestBefore = D(("Ore", 30.0)),
                    ConvertedBefore = D(("Ore", 50.0)),
                    Load = D(("Ore", 40.0))
                },
                Deliver(D(("Ore", 40.0)))
            };

            RouteProvenanceClampResult r = RouteProvenanceClamp.Apply(D(("Ore", 100.0)), null, stops, order);

            // Origin first: the converter takes Ore 50 of the depot's 100, the
            // delivery the next 40 (90). Origin last: the harvest pays 30 of the
            // conversion and the depot 20, the load pays the delivery (20).
            Assert.Equal(originOre, r.OriginDraw["Ore"], 6);
            Assert.Null(r.Deliveries[0]);
            Assert.Equal(D(("Ore", 40.0)), r.Deliveries[1]);
            Assert.Empty(r.UncoveredConverted);
            Assert.Equal(0, r.DroppedEntries + r.ReducedEntries);
        }

        // catches: a load AFTER the conversion paying for it. With no pool and the
        // load after the converters ran, Ore 20 of the 50 converted is uncovered.
        [Fact]
        public void ConvertedBefore_LaterLoadDoesNotCoverIt_RemainderUncovered()
        {
            RouteProvenanceClampResult r = RouteProvenanceClamp.Apply(
                null, null,
                new[]
                {
                    new RouteProvenanceClampStop
                    {
                        HarvestBefore = D(("Ore", 30.0)),
                        ConvertedBefore = D(("Ore", 50.0)),
                        Load = D(("Ore", 40.0))
                    }
                });

            Assert.Empty(r.OriginDraw);
            Assert.Single(r.UncoveredConverted);
            Assert.Equal(20.0, r.UncoveredConverted["Ore"], 6);
            Assert.Empty(r.Uncovered);
        }

        // The clamp reports what it cut (todo ROUTE-DEPOT-DEBIT-FIRST-STOP-ONLY,
        // the catch-up burst review): per resource and per part kind, summed over
        // the stops, so a Default depot can pay for it.
        [Fact]
        public void Uncovered_SumsWhatNeitherPoolCovered()
        {
            RouteProvenanceClampResult r = RouteProvenanceClamp.Apply(
                D(("Metal", 50.0)), null,
                new[]
                {
                    new RouteProvenanceClampStop { Delivery = D(("Metal", 50.0)) },
                    new RouteProvenanceClampStop
                    {
                        HarvestBefore = D(("Ore", 9.0)),
                        Delivery = D(("Ore", 50.0)),
                        InventoryDelivery = new List<InventoryPayloadItem> { Part("jetpack", 2, 2) }
                    }
                },
                RouteProvenanceDrawOrder.OriginLast);

            Assert.Equal(D(("Metal", 50.0)), r.OriginDraw);
            Assert.Equal(D(("Ore", 9.0)), r.Deliveries[1]);
            Assert.Single(r.Uncovered);
            Assert.Equal(41.0, r.Uncovered["Ore"], 6);
            InventoryPayloadItem missing = Assert.Single(r.UncoveredInventory);
            Assert.Equal("jetpack", missing.IdentityHash);
            Assert.Equal(2, missing.Quantity);
        }

        // Every delivered unit is paid once: the Default depot draw is the pool
        // draw plus what nothing covered, parts merged by kind.
        [Fact]
        public void ChargeUncoveredToDepot_AddsTheRemainderToTheDraw()
        {
            RouteProvenanceClampResult r = RouteProvenanceClamp.Apply(
                D(("Metal", 50.0)), new List<InventoryPayloadItem> { Part("jetpack", 1, 1) },
                new[]
                {
                    new RouteProvenanceClampStop
                    {
                        Delivery = D(("Metal", 50.0)),
                        InventoryDelivery = new List<InventoryPayloadItem> { Part("jetpack", 1, 1) }
                    },
                    new RouteProvenanceClampStop
                    {
                        HarvestBefore = D(("Ore", 9.0)),
                        Delivery = D(("Ore", 50.0), ("Metal", 5.0)),
                        InventoryDelivery = new List<InventoryPayloadItem> { Part("jetpack", 2, 2) }
                    }
                },
                RouteProvenanceDrawOrder.OriginLast);

            RouteAnalysisEngine.ChargeUncoveredToDepot(r);

            Assert.Equal(2, r.OriginDraw.Count);
            Assert.Equal(55.0, r.OriginDraw["Metal"], 6);
            Assert.Equal(41.0, r.OriginDraw["Ore"], 6);
            InventoryPayloadItem paid = Assert.Single(r.OriginInventoryDraw);
            Assert.Equal("jetpack", paid.IdentityHash);
            Assert.Equal(3, paid.Quantity);
            Assert.Equal(3, paid.SlotsTaken);
            Assert.Equal("3", paid.StoredPartSnapshot.GetValue("quantity"));
        }

        [Fact]
        public void WithAnyQuantity_ScalesSlotsUpAndDown()
        {
            InventoryPayloadItem item = Part("jetpack", 2, 1);
            Assert.Equal(2, RouteProvenanceClamp.WithAnyQuantity(item, 4).SlotsTaken);
            Assert.Equal(4, RouteProvenanceClamp.WithAnyQuantity(item, 4).Quantity);
            Assert.Equal(1, RouteProvenanceClamp.WithAnyQuantity(item, 1).SlotsTaken);
            Assert.Equal(2, item.Quantity);
        }

        // Nothing aboard after the start: nothing delivered, no draw.
        [Fact]
        public void NoLoad_DeliversNothing()
        {
            RouteProvenanceClampResult r = RouteProvenanceClamp.Apply(
                D(("Ore", 0.0)), null,
                new[] { Deliver(D(("Ore", 20.0))) });

            Assert.Null(r.Deliveries[0]);
            Assert.Empty(r.OriginDraw);
            Assert.Empty(r.OriginInventoryDraw);
        }

        // The refinery relay on a Default depot origin (todo
        // ROUTE-DEPOT-DEBIT-FIRST-STOP-ONLY review): the pool is everything
        // aboard (Ore 40 from the depot, LiquidFuel 500 the transport's own);
        // stop 1 delivers the Ore and loads LiquidFuel 200 from a refinery,
        // stop 2 delivers that LiquidFuel 200. Drawn last, the pool pays only
        // the Ore: the LiquidFuel was paid for where it came aboard.
        [Fact]
        public void OriginLast_LaterDeliveryOfAPickup_IsNotChargedToTheDepot()
        {
            var stops = new[]
            {
                Deliver(D(("Ore", 40.0)), D(("LiquidFuel", 200.0))),
                Deliver(D(("LiquidFuel", 200.0)))
            };

            RouteProvenanceClampResult last = RouteProvenanceClamp.Apply(
                D(("Ore", 40.0), ("LiquidFuel", 500.0)), null, stops, RouteProvenanceDrawOrder.OriginLast);

            Assert.Equal(D(("Ore", 40.0)), last.OriginDraw);
            Assert.Equal(D(("Ore", 40.0)), last.Deliveries[0]);
            Assert.Equal(D(("LiquidFuel", 200.0)), last.Deliveries[1]);
            Assert.Equal(0, last.DroppedEntries + last.ReducedEntries);

            // The stop start keeps its origin-first order (owner ruling R2):
            // there the pool is only the start depot's own witnessed load.
            RouteProvenanceClampResult first = RouteProvenanceClamp.Apply(
                D(("Ore", 40.0), ("LiquidFuel", 500.0)), null, stops);
            Assert.Equal(D(("LiquidFuel", 200.0), ("Ore", 40.0)), first.OriginDraw);
        }

        // Drawn last, the pool still covers what the pickups cannot: a delivery
        // before the pickup, and the part of a delivery above it.
        [Fact]
        public void OriginLast_PoolPaysTheShortfallOnly()
        {
            var stops = new[]
            {
                Deliver(D(("Ore", 30.0))),
                Deliver(null, D(("Ore", 20.0))),
                Deliver(D(("Ore", 50.0)))
            };

            RouteProvenanceClampResult r = RouteProvenanceClamp.Apply(
                D(("Ore", 100.0)), null, stops, RouteProvenanceDrawOrder.OriginLast);

            Assert.Equal(D(("Ore", 60.0)), r.OriginDraw);
            Assert.Equal(D(("Ore", 30.0)), r.Deliveries[0]);
            Assert.Null(r.Deliveries[1]);
            Assert.Equal(D(("Ore", 50.0)), r.Deliveries[2]);
        }

        // Stored parts follow the same order by kind.
        [Fact]
        public void OriginLast_StoredParts_PickupFirst()
        {
            var stops = new[]
            {
                new RouteProvenanceClampStop { InventoryLoad = new List<InventoryPayloadItem> { Part("jetpack", 1, 1) } },
                new RouteProvenanceClampStop { InventoryDelivery = new List<InventoryPayloadItem> { Part("jetpack", 2, 2) } }
            };

            RouteProvenanceClampResult r = RouteProvenanceClamp.Apply(
                null, new List<InventoryPayloadItem> { Part("jetpack", 3, 3) }, stops,
                RouteProvenanceDrawOrder.OriginLast);

            InventoryPayloadItem drawn = Assert.Single(r.OriginInventoryDraw);
            Assert.Equal(1, drawn.Quantity);
            Assert.Equal(2, Assert.Single(r.InventoryDeliveries[1]).Quantity);
        }

        [Theory]
        [InlineData(4, 2, 4, 2)]
        [InlineData(4, 1, 4, 1)]
        [InlineData(3, 1, 2, 2)]
        [InlineData(5, 4, 5, 4)]
        [InlineData(5, 0, 5, 0)]
        [InlineData(0, 2, 3, 0)]
        [InlineData(2, 5, 3, 2)]
        public void ScaleSlots_RoundsUpAndNeverExceeds(int slots, int newQty, int oldQty, int expected)
        {
            Assert.Equal(expected, RouteProvenanceClamp.ScaleSlots(slots, newQty, oldQty));
        }
    }
}
