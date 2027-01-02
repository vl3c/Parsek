using System;
using System.Collections.Generic;

namespace Parsek.Logistics
{
    /// <summary>
    /// Module-qualified inventory slot address on the destination vessel. A
    /// bare slot index is ambiguous once the destination carries more than one
    /// <c>ModuleInventoryPart</c> (multiple cargo containers, or a pod plus a
    /// container), so the probe/planner/writer contract addresses a slot by
    /// (part, module, slot). <see cref="PartIndex"/> / <see cref="ModuleIndex"/>
    /// are positional indices into the SAME collections the probe walked —
    /// <c>vessel.parts[i].Modules[m]</c> on the loaded branch,
    /// <c>protoVessel.protoPartSnapshots[i].modules[m]</c> on the unloaded
    /// branch — so the writer must resolve them on the same captured
    /// <c>isLoaded</c> branch the probe reported against.
    /// </summary>
    internal readonly struct InventorySlotAddress : IEquatable<InventorySlotAddress>
    {
        public readonly int PartIndex;
        public readonly int ModuleIndex;
        public readonly int SlotIndex;
        // default(InventorySlotAddress) would otherwise read as the VALID
        // address (0, 0, 0) — the root part's first slot — so a forgotten
        // initialization anywhere downstream would silently target a real
        // slot. The constructor is the only place that sets this, making the
        // type's default value invalid by construction.
        private readonly bool isSet;

        public InventorySlotAddress(int partIndex, int moduleIndex, int slotIndex)
        {
            PartIndex = partIndex;
            ModuleIndex = moduleIndex;
            SlotIndex = slotIndex;
            isSet = true;
        }

        /// <summary>Sentinel for "no empty slot available" (the old bare -1).</summary>
        public static readonly InventorySlotAddress None = new InventorySlotAddress(-1, -1, -1);

        public bool IsValid => isSet && PartIndex >= 0 && ModuleIndex >= 0 && SlotIndex >= 0;

        public bool Equals(InventorySlotAddress other)
        {
            // isSet participates so default(InventorySlotAddress) never
            // compares equal to the constructed (0, 0, 0) — two values with
            // different IsValid must not be interchangeable as keys.
            return PartIndex == other.PartIndex
                && ModuleIndex == other.ModuleIndex
                && SlotIndex == other.SlotIndex
                && isSet == other.isSet;
        }

        public override bool Equals(object obj) => obj is InventorySlotAddress other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = PartIndex;
                hash = (hash * 397) ^ ModuleIndex;
                hash = (hash * 397) ^ SlotIndex;
                hash = (hash * 397) ^ (isSet ? 1 : 0);
                return hash;
            }
        }

        public override string ToString()
        {
            return IsValid
                ? "part" + PartIndex.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "/mod" + ModuleIndex.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "/slot" + SlotIndex.ToString(System.Globalization.CultureInfo.InvariantCulture)
                : "<none>";
        }
    }

    /// <summary>
    /// Probe interface for destination capacity queries. The pure planner calls
    /// this for each resource and each inventory item; live KSP queries live
    /// behind it in Phase B's LiveDeliveryCapacityProbe.
    /// </summary>
    internal interface IDeliveryCapacityProbe
    {
        /// <summary>Free capacity on the destination for the named resource, summed across all parts that hold it (and that have flowState=true).</summary>
        double ProbeResourceFreeCapacity(string resourceName);

        /// <summary>
        /// Returns the address of the next empty inventory slot across ALL
        /// inventory modules on the destination (deterministic order: vessel
        /// part order, then module order within the part, then ascending slot
        /// index), or <see cref="InventorySlotAddress.None"/> if every module
        /// is full.
        /// </summary>
        InventorySlotAddress ProbeFirstEmptyInventorySlot();

        /// <summary>
        /// Notify the probe that the given empty slot has been assigned
        /// <paramref name="units"/> of the item, in a stack of at most
        /// <paramref name="stackCapacity"/>: subsequent ProbeFirstEmptyInventorySlot calls skip
        /// it, and it counts as a slot and a stack of that part.
        /// </summary>
        void ConsumeInventorySlot(InventorySlotAddress address, InventoryPayloadItem item, int units, int stackCapacity);

        /// <summary>How many inventory slots of the destination hold a part named
        /// <paramref name="partName"/>, any variant: stored there now, whoever put it there, or
        /// assigned in this pass.</summary>
        int CountInventorySlotsHolding(string partName);

        /// <summary>The first stack of the item's kind with room for more units, and how many
        /// more it takes. False when there is none.</summary>
        bool TryFindInventoryStack(InventoryPayloadItem item, out InventorySlotAddress address, out int space);

        /// <summary>Notify the probe that <paramref name="units"/> more go on the stack
        /// <see cref="TryFindInventoryStack"/> gave.</summary>
        void ConsumeInventoryStackSpace(InventorySlotAddress address, int units);

        /// <summary>
        /// Fallback stack size for the item's part, read from the live
        /// <c>ModuleCargoPart.stackableQuantity</c> on the part prefab.
        /// Consulted only when the payload's STOREDPART wrapper carries no
        /// <c>stackCapacity</c> value and its inner PART node no
        /// <c>moduleCargoStackableQuantity</c>. Returns 1 when unknown.
        /// </summary>
        int ProbeInventoryStackableQuantity(InventoryPayloadItem item);

        /// <summary>
        /// Volume/mass admission for storing <paramref name="requestedUnits"/>
        /// units of the item into the destination's inventory containers,
        /// mirroring stock <c>ModuleInventoryPart.HasCapacity</c>: per-unit
        /// packed volume and prefab mass against the summed
        /// <c>packedVolumeLimit</c> / <c>massLimit</c> across ALL inventory
        /// modules (a limit &lt;= 0 is unlimited; any unlimited module makes
        /// that axis unlimited vessel-wide), accounting for what is already
        /// stored plus capacity consumed earlier in this planning pass.
        /// Returns how many of the requested units fit (0 when the item cannot
        /// be stored at all).
        /// </summary>
        int ProbeInventoryUnitsThatFit(InventoryPayloadItem item, int requestedUnits);

        /// <summary>Notify the probe that capacity for the given units has been claimed, so subsequent ProbeInventoryUnitsThatFit calls see less headroom.</summary>
        void ConsumeInventoryCapacity(InventoryPayloadItem item, int units);
    }

    internal readonly struct ResourceDeliveryLine
    {
        public readonly string Name;
        public readonly double Requested;
        public readonly double Available;

        public ResourceDeliveryLine(string name, double requested, double available)
        {
            Name = name;
            Requested = requested;
            Available = available;
        }
    }

    internal readonly struct InventoryDeliveryLine
    {
        public readonly InventoryPayloadItem Item;
        public readonly InventorySlotAddress AssignedSlot; // None (!IsValid) = skipped (no empty slot / does not fit)

        /// <summary>
        /// Units to store in the assigned slot (a manifest item whose Quantity
        /// exceeds its stack capacity splits into multiple lines). On a skipped
        /// line (AssignedSlot invalid) this is the count of units that could
        /// NOT be placed, for diagnostics; the writer never reads it there.
        /// </summary>
        public readonly int Units;

        /// <summary>The units go on a stack already in the slot, which uses no new space.</summary>
        public readonly bool TopUp;

        public InventoryDeliveryLine(
            InventoryPayloadItem item, InventorySlotAddress assignedSlot, int units, bool topUp = false)
        {
            Item = item;
            AssignedSlot = assignedSlot;
            Units = units;
            TopUp = topUp;
        }
    }

    /// <summary>
    /// Recorded cargo a stop does not get because of the player's settings: left out, or a stored
    /// part whose type already fills its number of inventory spaces. No shortfall: it is in no
    /// partial-delivery report and no row.
    /// </summary>
    internal readonly struct HeldBackCargo
    {
        /// <summary>The stored part; null for a resource.</summary>
        public readonly InventoryPayloadItem Part;
        public readonly string Name;
        public readonly double Amount;
        /// <summary>True for an item left out, false for a part at its number of spaces.</summary>
        public readonly bool LeftOut;

        public HeldBackCargo(string name, InventoryPayloadItem part, double amount, bool leftOut)
        {
            Name = name;
            Part = part;
            Amount = amount;
            LeftOut = leftOut;
        }
    }

    internal readonly struct DeliveryPlan
    {
        public readonly IReadOnlyList<ResourceDeliveryLine> Resources;
        public readonly IReadOnlyList<InventoryDeliveryLine> Inventory;
        public readonly bool IsPartial;
        public readonly bool IsZero;
        /// <summary>What the cargo settings keep from this stop; empty when nothing.</summary>
        public readonly IReadOnlyList<HeldBackCargo> HeldBack;

        public DeliveryPlan(
            IReadOnlyList<ResourceDeliveryLine> resources,
            IReadOnlyList<InventoryDeliveryLine> inventory,
            bool isPartial,
            bool isZero,
            IReadOnlyList<HeldBackCargo> heldBack = null)
        {
            HeldBack = heldBack ?? Array.Empty<HeldBackCargo>();
            Resources = resources;
            Inventory = inventory;
            IsPartial = isPartial;
            IsZero = isZero;
        }

        internal static DeliveryPlan Empty()
        {
            return new DeliveryPlan(
                Array.Empty<ResourceDeliveryLine>(),
                Array.Empty<InventoryDeliveryLine>(),
                false,
                true);
        }
    }

    /// <summary>
    /// The one place that decides what lands at a stop: the room there (tanks, slots, volume,
    /// mass) and the player's cargo settings (<see cref="RouteCargoSettings"/>). The delivery, the
    /// run forecast (<see cref="RouteRunRoom.Read"/>) with the launch check and the claims of ships
    /// under way on it, and the Logistics window all plan through it.
    /// </summary>
    internal static class RouteDeliveryPlanner
    {
        /// <summary>
        /// Plans one stop's delivery against the destination's free capacity. The
        /// optional <paramref name="aboard"/> gives what the ship has aboard of a resource
        /// (by name) or stored part (by identity hash, in units): no more than that is
        /// planned. The line keeps the recorded amount as <c>Requested</c>, so a capped
        /// line reads as partial. Null plans as if everything recorded were aboard.
        /// </summary>
        internal static DeliveryPlan PrepareDelivery(
            Route route,
            int stopIndex,
            IDeliveryCapacityProbe probe,
            Func<string, bool, double> aboard = null)
        {
            // Null guards
            if (route == null || probe == null) return DeliveryPlan.Empty();
            if (route.Stops == null || stopIndex < 0 || stopIndex >= route.Stops.Count)
                return DeliveryPlan.Empty();
            return PrepareDelivery(route.Stops[stopIndex], probe, aboard, numberLimits: true);
        }

        private static DeliveryPlan PrepareDelivery(
            RouteStop stop, IDeliveryCapacityProbe probe, Func<string, bool, double> aboard, bool numberLimits)
        {
            if (stop == null) return DeliveryPlan.Empty();
            var heldBack = new List<HeldBackCargo>();

            // Build resource plan
            var resources = new List<ResourceDeliveryLine>();
            bool anyResourcePartial = false;
            bool anyResourceDelivered = false;
            if (stop.DeliveryManifest != null && stop.DeliveryManifest.Count > 0)
            {
                // Deterministic order: sort by resource name. Avoids hash-set order leaking into route events.
                var names = new List<string>(stop.DeliveryManifest.Keys);
                names.Sort(StringComparer.Ordinal);
                for (int i = 0; i < names.Count; i++)
                {
                    string name = names[i];
                    if (string.IsNullOrEmpty(name)) continue;
                    double requested = stop.DeliveryManifest[name];
                    if (requested <= 0.0) continue;
                    if (!RouteCargoSettings.Delivers(stop, name, isPart: false))
                    {
                        heldBack.Add(new HeldBackCargo(name, null, requested, leftOut: true));
                        continue;
                    }
                    double available = RouteRunCargo.AmountThatFits(
                        requested, probe.ProbeResourceFreeCapacity(name), isPart: false);
                    // The amount aboard is a sum of what each tank gave, so a full load can read a
                    // hair under what it is.
                    double loaded = aboard?.Invoke(name, false) ?? double.PositiveInfinity;
                    if (loaded < available - RouteRunCargo.Epsilon)
                        available = Math.Max(0.0, loaded);
                    resources.Add(new ResourceDeliveryLine(name, requested, available));
                    if (available < requested) anyResourcePartial = true;
                    if (available > 0.0) anyResourceDelivered = true;
                }
            }

            // Build inventory plan
            var inventory = new List<InventoryDeliveryLine>();
            bool anyInventoryPartial = false;
            bool anyInventoryDelivered = false;
            if (stop.InventoryDeliveryManifest != null && stop.InventoryDeliveryManifest.Count > 0)
            {
                // Iterate in the manifest's existing order (already sorted by IdentityHash from item 1's RouteProofCapture).
                for (int i = 0; i < stop.InventoryDeliveryManifest.Count; i++)
                {
                    InventoryPayloadItem item = stop.InventoryDeliveryManifest[i];
                    if (item == null) continue;

                    int remaining = item.Quantity > 0 ? item.Quantity : 1;
                    if (!RouteCargoSettings.Delivers(stop, item.PartName, isPart: true))
                    {
                        heldBack.Add(new HeldBackCargo(item.PartName, item, remaining, leftOut: true));
                        continue;
                    }
                    int spaces = numberLimits
                        ? RouteCargoSettings.SpacesFor(stop, item.PartName) : int.MaxValue;

                    // The manifest compresses identical stored parts per
                    // identity hash (Quantity is the delivered unit count),
                    // but a slot holds at most stackCapacity units. The units
                    // go on stacks of the same kind with room first, which
                    // uses no new space, then into empty slots across ALL the
                    // destination's inventory modules, each its own
                    // (part, module, slot) address and its own stack, while
                    // the part type fills fewer spaces than its number.
                    int stackCapacity = ResolveStackCapacity(item, probe);
                    int notAboard = aboard == null
                        ? 0
                        : Math.Max(0, remaining - (int)Math.Round(aboard(item.IdentityHash, true)));
                    remaining -= notAboard;
                    InventorySlotAddress stack = InventorySlotAddress.None;
                    int stackSpace = 0;
                    while (remaining > 0)
                    {
                        bool topUp = stackCapacity > 1
                            && probe.TryFindInventoryStack(item, out stack, out stackSpace);
                        if (!topUp && probe.CountInventorySlotsHolding(item.PartName) >= spaces)
                            break;
                        int want = Math.Min(remaining, topUp ? stackSpace : stackCapacity);
                        // Volume/mass admission BEFORE claiming a slot, so an
                        // oversized item is skipped identically on the loaded
                        // and unloaded branches (stock StoreCargoPartAtSlot
                        // never checks limits itself — its enforcement lives
                        // in the storage UI, which automated delivery bypasses).
                        int admitted = probe.ProbeInventoryUnitsThatFit(item, want);
                        if (admitted <= 0) break;
                        InventorySlotAddress slot = topUp ? stack : probe.ProbeFirstEmptyInventorySlot();
                        if (!slot.IsValid) break;
                        if (topUp)
                            probe.ConsumeInventoryStackSpace(slot, admitted);
                        else
                            probe.ConsumeInventorySlot(slot, item, admitted, stackCapacity);
                        probe.ConsumeInventoryCapacity(item, admitted);
                        inventory.Add(new InventoryDeliveryLine(item, slot, admitted, topUp));
                        anyInventoryDelivered = true;
                        remaining -= admitted;
                    }
                    remaining += notAboard;
                    if (remaining > 0)
                    {
                        // What the number of spaces would keep out even with everything aboard
                        // is no shortfall.
                        int over = remaining - UnitsTheNumberLeaves(item, probe, spaces, stackCapacity);
                        if (over > 0)
                        {
                            heldBack.Add(new HeldBackCargo(item.PartName, item, over, leftOut: false));
                            remaining -= over;
                        }
                    }
                    if (remaining > 0)
                    {
                        // No empty slot on any container, no volume/mass
                        // headroom or none aboard for the rest: record ONE skip
                        // line carrying the unplaced unit count so the plan
                        // stays partial-aware.
                        inventory.Add(new InventoryDeliveryLine(item, InventorySlotAddress.None, remaining));
                        anyInventoryPartial = true;
                    }
                }
            }

            bool isPartial = anyResourcePartial || anyInventoryPartial;
            bool isZero = !anyResourceDelivered && !anyInventoryDelivered;
            return new DeliveryPlan(resources, inventory, isPartial, isZero, heldBack);
        }

        // How many more units of the item its number of spaces leaves room for: on a stack that
        // has room, and in the spaces its type does not fill yet.
        private static int UnitsTheNumberLeaves(
            InventoryPayloadItem item, IDeliveryCapacityProbe probe, int spaces, int stackCapacity)
        {
            long free = Math.Max(0, spaces - (long)probe.CountInventorySlotsHolding(item.PartName));
            long units = free * stackCapacity;
            if (stackCapacity > 1 && probe.TryFindInventoryStack(item, out _, out int stackSpace))
                units += stackSpace;
            return (int)Math.Min(int.MaxValue, units);
        }

        /// <summary>
        /// Takes the slots, volume and mass <paramref name="parts"/> will need off what
        /// <paramref name="probe"/> reports from now on: stored parts another ship brings there first.
        /// They are what that ship's own settings let it store, so no number limits them here.
        /// Returns what found a place.
        /// </summary>
        internal static DeliveryPlan ClaimRoomForParts(List<InventoryPayloadItem> parts, IDeliveryCapacityProbe probe) =>
            parts != null && parts.Count > 0
                ? PrepareDelivery(new RouteStop { InventoryDeliveryManifest = parts }, probe, null, numberLimits: false)
                : DeliveryPlan.Empty();

        /// <summary>True when <paramref name="plan"/> stores none of the part kind
        /// <paramref name="identityHash"/> and only its number of spaces is why.</summary>
        internal static bool IsAtItsNumber(DeliveryPlan plan, string identityHash)
        {
            foreach (InventoryDeliveryLine line in plan.Inventory)
                if (string.Equals(line.Item?.IdentityHash, identityHash, StringComparison.Ordinal))
                    return false;
            foreach (HeldBackCargo held in plan.HeldBack)
                if (!held.LeftOut && string.Equals(held.Part?.IdentityHash, identityHash, StringComparison.Ordinal))
                    return true;
            return false;
        }

        /// <summary>The units <paramref name="plan"/> places, per stored-part identity hash.</summary>
        internal static Dictionary<string, double> PlacedParts(DeliveryPlan plan)
        {
            var units = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (InventoryDeliveryLine line in plan.Inventory)
            {
                if (!line.AssignedSlot.IsValid || string.IsNullOrEmpty(line.Item?.IdentityHash))
                    continue;
                units.TryGetValue(line.Item.IdentityHash, out double placed);
                units[line.Item.IdentityHash] = placed + line.Units;
            }
            return units;
        }

        /// <summary>
        /// Resolves the per-slot stack capacity for a manifest item. Priority:
        /// the STOREDPART wrapper's <c>stackCapacity</c> value (stock
        /// <c>StoredPart.Save</c> writes it, so recorded payloads carry it),
        /// then the inner PART node's <c>moduleCargoStackableQuantity</c>
        /// (stock <c>ProtoPartSnapshot.Save</c> writes it). The probe's live
        /// prefab lookup (<c>ModuleCargoPart.stackableQuantity</c>) is
        /// consulted ONLY when the item has no snapshot at all: when a
        /// snapshot exists but carries neither value, both stock load paths
        /// reconstruct it with stack capacity 1 (the loaded writer's
        /// UpdateStackAmountAtSlot clamps to the snapshot-derived capacity
        /// and the unloaded path's StoredPart.Load defaults to 1), so a
        /// prefab value above 1 would desync the plan from what the writers
        /// can actually persist. A resource-bearing payload is forced to 1
        /// regardless — stock <c>ModuleCargoPart</c> forces
        /// <c>stackableQuantity = 1</c> for parts that contain resources.
        /// Never below 1.
        /// </summary>
        internal static int ResolveStackCapacity(InventoryPayloadItem item, IDeliveryCapacityProbe probe)
        {
            if (item == null) return 1;

            if (item.StoredResources != null && item.StoredResources.Count > 0)
                return 1;

            ConfigNode wrapper = item.StoredPartSnapshot;
            if (wrapper == null)
            {
                int prefabCapacity = probe != null ? probe.ProbeInventoryStackableQuantity(item) : 1;
                return prefabCapacity > 0 ? prefabCapacity : 1;
            }

            int capacity = ReadPositiveIntValue(wrapper, "stackCapacity");
            if (capacity <= 0)
            {
                ConfigNode partNode = wrapper.GetNode("PART");
                if (partNode != null)
                    capacity = ReadPositiveIntValue(partNode, "moduleCargoStackableQuantity");
            }
            return capacity > 0 ? capacity : 1;
        }

        private static int ReadPositiveIntValue(ConfigNode node, string valueName)
        {
            string raw = node.GetValue(valueName);
            if (string.IsNullOrEmpty(raw)) return 0;
            return int.TryParse(raw, System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out int parsed) && parsed > 0
                ? parsed
                : 0;
        }
    }
}
