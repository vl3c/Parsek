using System.Collections.Generic;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>The stored-part half of taking a retired route crossing out of a spawn copy (owner rule 2026-12-29).</summary>
    [Collection("Sequential")]
    public class RetiredRoutePartsTests : System.IDisposable
    {
        private const uint OwnPart = 7771u;
        private const uint DockedShipPart = 5001u;

        public RetiredRoutePartsTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        /// <summary>A docked ship's part first in the vessel, then the station's own part.</summary>
        private static ConfigNode Vessel(out ConfigNode dockedShip, out ConfigNode own)
        {
            var vessel = new ConfigNode("VESSEL");
            dockedShip = vessel.AddNode("PART");
            dockedShip.AddValue("name", "shipBox");
            dockedShip.AddValue("persistentId", DockedShipPart.ToString());
            own = vessel.AddNode("PART");
            own.AddValue("name", "stationBox");
            own.AddValue("persistentId", OwnPart.ToString());
            return vessel;
        }

        private static RetiredRouteCargoRow Row(RouteEventType type, params InventoryPayloadItem[] parts)
        {
            return new RetiredRouteCargoRow { Type = type, RouteId = "route-a", Parts = new List<InventoryPayloadItem>(parts) };
        }

        private static RetiredRoutePartsEntry UndoOne(
            ConfigNode vessel, RetiredRouteCargoRow row, bool ownKnown = true, RetiredRouteParts.SlotCountResolver slots = null)
        {
            return Assert.Single(RetiredRouteParts.Undo(
                vessel, new[] { row }, ownKnown ? new HashSet<uint> { OwnPart } : null, slots));
        }

        [Fact]
        public void Delivery_ComesOutOfTheOwnPartsFirst_ThenTheRest()
        {
            ConfigNode vessel = Vessel(out ConfigNode ship, out ConfigNode own);
            StoredParts.AddContainer(ship, 3, ("evaChute", 2, 0));
            StoredParts.AddContainer(own, 3, ("evaChute", 1, 0), ("evaChute", 1, 2));

            RetiredRoutePartsEntry e = UndoOne(vessel, Row(RouteEventType.RouteCargoDelivered, StoredParts.Item("evaChute", 3, false)));

            Assert.Equal("0:evaChute x1 | ", StoredParts.Describe(vessel));
            Assert.Equal(3, e.Removed);
            Assert.Equal(0, e.Clamped);
        }

        [Fact]
        public void Delivery_OnlyItsOwnKind_AndNeverMoreThanIsAboard()
        {
            ConfigNode vessel = Vessel(out _, out ConfigNode own);
            StoredParts.AddContainer(own, 3, ("evaChute", 1, 0), ("evaScienceKit", 2, 1));

            RetiredRoutePartsEntry e = UndoOne(vessel, Row(RouteEventType.RouteCargoDelivered, StoredParts.Item("evaChute", 4, false)));

            Assert.Equal("1:evaScienceKit x2", StoredParts.Describe(vessel));
            Assert.Equal(1, e.Removed);
            Assert.Equal(3, e.Clamped);
        }

        [Fact]
        public void Pickup_GoesBackOnAStackWithRoom_ThenIntoTheFirstEmptySlot_OwnPartsFirst()
        {
            ConfigNode vessel = Vessel(out ConfigNode ship, out ConfigNode own);
            StoredParts.AddContainer(ship, 4);
            StoredParts.AddContainer(own, 3, ("evaScienceKit", 1, 0), ("evaChute", 1, 2));

            RetiredRoutePartsEntry e = UndoOne(vessel, Row(RouteEventType.RouteCargoPickedUp, StoredParts.Item("evaChute", 4, true)));

            Assert.Equal("0:evaChute x1 | 0:evaScienceKit x1, 1:evaChute x2, 2:evaChute x2", StoredParts.Describe(vessel));
            Assert.Equal(4, e.Added);
            Assert.Equal(0, e.Clamped);
        }

        [Fact]
        public void Debit_WithNoRoomLeft_ReportsWhatDidNotFit()
        {
            ConfigNode vessel = Vessel(out _, out ConfigNode own);
            StoredParts.AddContainer(own, 1);

            RetiredRoutePartsEntry e = UndoOne(vessel, Row(RouteEventType.RouteCargoDebited, StoredParts.Item("evaChute", 5, true)));

            Assert.Equal("0:evaChute x2", StoredParts.Describe(vessel));
            Assert.Equal(2, e.Added);
            Assert.Equal(3, e.Clamped);
        }

        [Fact]
        public void PutBack_AsksForTheSlotCountStockDoesNotSave()
        {
            // Stock never writes InventorySlots; a container with nothing in it has no STOREDPARTS child either.
            ConfigNode vessel = Vessel(out _, out ConfigNode own);
            own.AddNode("MODULE").AddValue("name", "ModuleCommand");
            StoredParts.AddContainer(own, -1).RemoveNodes("STOREDPARTS");

            RetiredRoutePartsEntry e = UndoOne(
                vessel, Row(RouteEventType.RouteCargoPickedUp, StoredParts.Item("evaChute", 9, true)), ownKnown: false,
                slots: (part, module) => part == "stationBox" && module == 1 ? 3 : 0);

            Assert.Equal("0:evaChute x2, 1:evaChute x2, 2:evaChute x2", StoredParts.Describe(vessel));
            Assert.Equal(3, e.Clamped);
        }

        [Fact]
        public void PutBack_WithoutThePartsOwnSnapshot_PutsNothingBack()
        {
            ConfigNode vessel = Vessel(out _, out ConfigNode own);
            StoredParts.AddContainer(own, 3);

            RetiredRoutePartsEntry e = UndoOne(vessel, Row(RouteEventType.RouteCargoPickedUp, StoredParts.Item("evaChute", 1, false)));

            Assert.Equal("", StoredParts.Describe(vessel));
            Assert.Equal(1, e.Clamped);
        }

        [Fact]
        public void PickupAndDelivery_AreUndoneInTheOrderGiven()
        {
            // The route brought a chute at 1300 and another route took it at 1400: the later
            // one is undone first, so the earlier one finds its chute and takes it out again.
            ConfigNode vessel = Vessel(out _, out ConfigNode own);
            StoredParts.AddContainer(own, 1);

            List<RetiredRoutePartsEntry> entries = RetiredRouteParts.Undo(vessel, new[]
            {
                Row(RouteEventType.RouteCargoPickedUp, StoredParts.Item("evaChute", 1, true)),
                Row(RouteEventType.RouteCargoDelivered, StoredParts.Item("evaChute", 1, false))
            }, null, null);

            Assert.Equal("", StoredParts.Describe(vessel));
            RetiredRoutePartsEntry e = Assert.Single(entries);
            Assert.Equal(1, e.Added);
            Assert.Equal(1, e.Removed);
            Assert.Equal(0, e.Clamped);
        }
    }
}
