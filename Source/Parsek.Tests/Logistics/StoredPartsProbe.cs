using Parsek.Logistics;

namespace Parsek.Tests.Logistics
{
    /// <summary>The stored-part half of a scripted capacity probe: the occupied slots, kept with
    /// the product's own <see cref="InventorySlotBook"/>. A subclass scripts the empty slots, the
    /// tanks and the volume.</summary>
    internal abstract class StoredPartsProbe
    {
        /// <summary>The occupied slots; a test adds what is stored before the pass with
        /// <see cref="Store"/>.</summary>
        internal readonly InventorySlotBook Stored = new InventorySlotBook();

        /// <summary>A stack that is there before the pass.</summary>
        internal void Store(InventorySlotAddress address, InventoryPayloadItem item, int units = 1, int stackCapacity = 1) =>
            Stored.Add(address, item.PartName, units, stackCapacity, () => item.IdentityHash);

        /// <summary>Called for each slot the planner assigns.</summary>
        protected abstract void OnSlotTaken(InventorySlotAddress address);

        public void ConsumeInventorySlot(
            InventorySlotAddress address, InventoryPayloadItem item, int units, int stackCapacity)
        {
            OnSlotTaken(address);
            Stored.Add(address, item.PartName, units, stackCapacity, () => item.IdentityHash);
        }

        public int CountInventorySlotsHolding(string partName) => Stored.CountHolding(partName);

        public bool TryFindInventoryStack(InventoryPayloadItem item, out InventorySlotAddress address, out int space) =>
            Stored.TryFindStack(item, out address, out space);

        public void ConsumeInventoryStackSpace(InventorySlotAddress address, int units) =>
            Stored.AddUnits(address, units);
    }
}
