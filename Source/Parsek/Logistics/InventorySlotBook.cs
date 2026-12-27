using System;
using System.Collections.Generic;

namespace Parsek.Logistics
{
    /// <summary>
    /// The occupied inventory slots of one destination during one planning pass: what is stored
    /// there plus what the pass has placed so far. Answers how many spaces a part type holds and
    /// where a stack of one kind still has room. Pure; <see cref="LiveDeliveryCapacityProbe"/>
    /// fills it from the loaded or the unloaded vessel, so both read the same rules.
    ///
    /// <para>A stack takes one more unit under the rule of stock's
    /// <c>ModuleInventoryPart.CanStackInSlot</c> (same part name, same variant, quantity below the
    /// stored stack's own <c>stackCapacity</c>), read through the kind key
    /// (<see cref="InventoryPayloadItem.IdentityHash"/>), which adds what the part holds. Stock
    /// gives a part that holds resources a stack capacity of 1, so those never stack.</para>
    /// </summary>
    internal sealed class InventorySlotBook
    {
        private sealed class Slot
        {
            internal InventorySlotAddress Address;
            internal string PartName;
            internal int Units;
            internal int StackCapacity;
            internal string Kind;
            internal Func<string> ReadKind;
        }

        private readonly List<Slot> slots = new List<Slot>();

        /// <summary>An occupied slot. <paramref name="readKind"/> gives its kind key and is called
        /// at most once, only when a stack of that part name is looked for.</summary>
        internal void Add(
            InventorySlotAddress address, string partName, int units, int stackCapacity, Func<string> readKind)
        {
            slots.Add(new Slot
            {
                Address = address,
                PartName = partName,
                Units = units,
                StackCapacity = stackCapacity,
                ReadKind = readKind,
            });
        }

        /// <summary>How many slots hold a part named <paramref name="partName"/>, any variant.</summary>
        internal int CountHolding(string partName)
        {
            int count = 0;
            foreach (Slot slot in slots)
                if (string.Equals(slot.PartName, partName, StringComparison.Ordinal))
                    count++;
            return count;
        }

        /// <summary>The first stack of the item's kind with room, and how many units more it takes.</summary>
        internal bool TryFindStack(InventoryPayloadItem item, out InventorySlotAddress address, out int space)
        {
            address = InventorySlotAddress.None;
            space = 0;
            if (string.IsNullOrEmpty(item?.IdentityHash))
                return false;
            foreach (Slot slot in slots)
            {
                if (slot.Units >= slot.StackCapacity
                    || !string.Equals(slot.PartName, item.PartName, StringComparison.Ordinal))
                    continue;
                if (slot.ReadKind != null)
                {
                    slot.Kind = slot.ReadKind();
                    slot.ReadKind = null;
                }
                if (!string.Equals(slot.Kind, item.IdentityHash, StringComparison.Ordinal))
                    continue;
                address = slot.Address;
                space = slot.StackCapacity - slot.Units;
                return true;
            }
            return false;
        }

        /// <summary>Puts <paramref name="units"/> more on the stack at <paramref name="address"/>.</summary>
        internal void AddUnits(InventorySlotAddress address, int units)
        {
            foreach (Slot slot in slots)
                if (slot.Address.Equals(address))
                {
                    slot.Units += units;
                    return;
                }
        }
    }
}
