using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Parsek.Logistics
{
    /// <summary>What one route moved of one kind of stored part in an adjustment.</summary>
    internal struct RetiredRoutePartsEntry
    {
        internal string RouteId;
        internal string PartName;
        internal string VariantName;
        internal int Removed;
        internal int Added;
        /// <summary>Units that were no longer aboard to take out, or that found no room (or carried no snapshot) to put back.</summary>
        internal int Clamped;
    }

    /// <summary>
    /// Undoes the stored parts of retired route crossings on an end-of-recording spawn copy
    /// (owner rule 2026-12-29: a rewind restores the ship as it was at that moment, and the
    /// routes have to run again to fill it). The stored-part half of
    /// <see cref="ChainTipRouteCargo"/>, which picks the crossings and does the tanks.
    ///
    /// <para>A delivery is undone by taking its parts out, a pickup or an origin debit by
    /// putting them back. Parts match by KIND, the one notion of a stored part the routes have
    /// (<see cref="VesselSnapshotOps.ComputeInventoryPayloadKindKey"/>). The claimed vessel's
    /// own parts come first, as with the tanks. Units come out of the LAST stack of their kind,
    /// so what the player had aboard before the route stays in its slot; units go back onto a
    /// stack of their kind that has room, then into the first empty slot, the order a delivery
    /// uses. Nothing is checked against a container's volume or mass limit: the parts were in
    /// it when the route took them.</para>
    /// </summary>
    internal static class RetiredRouteParts
    {
        private const string InventoryModuleName = "ModuleInventoryPart";
        private const string StoredPartsNodeName = "STOREDPARTS";
        private const string StoredPartNodeName = "STOREDPART";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>The slots of a container whose snapshot does not name them: part name, module index on the part.</summary>
        internal delegate int SlotCountResolver(string partName, int moduleIndex);

        private struct Container
        {
            internal ConfigNode Module;
            internal string PartName;
            internal int ModuleIndex;
            internal bool Own;
        }

        /// <summary>
        /// Edits <paramref name="spawnCopy"/> (a VESSEL node) in place: undoes the parts of
        /// <paramref name="rows"/> in the order given (the caller passes latest first).
        /// <paramref name="ownParts"/> are the claimed vessel's part persistentIds, taken from
        /// and filled first; null when unknown. Returns one entry per route and kind.
        /// </summary>
        internal static List<RetiredRoutePartsEntry> Undo(
            ConfigNode spawnCopy, IList<RetiredRouteCargoRow> rows,
            HashSet<uint> ownParts, SlotCountResolver slotCount)
        {
            var entries = new List<RetiredRoutePartsEntry>();
            if (spawnCopy == null || rows == null)
                return entries;

            List<Container> containers = null;
            var entryIndex = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int r = 0; r < rows.Count; r++)
            {
                RetiredRouteCargoRow row = rows[r];
                if (row?.Parts == null)
                    continue;
                for (int p = 0; p < row.Parts.Count; p++)
                {
                    InventoryPayloadItem item = row.Parts[p];
                    if (item == null || item.Quantity <= 0 || string.IsNullOrEmpty(item.IdentityHash))
                        continue;
                    if (containers == null)
                        containers = ReadContainers(spawnCopy, ownParts);
                    int moved = row.TookFromVessel
                        ? PutBack(containers, item, slotCount)
                        : TakeOut(containers, item.IdentityHash, item.Quantity);

                    string key = (row.RouteId ?? "") + "|" + item.IdentityHash;
                    if (!entryIndex.TryGetValue(key, out int idx))
                    {
                        idx = entries.Count;
                        entryIndex[key] = idx;
                        entries.Add(new RetiredRoutePartsEntry
                        {
                            RouteId = row.RouteId,
                            PartName = item.PartName,
                            VariantName = item.VariantName
                        });
                    }
                    RetiredRoutePartsEntry e = entries[idx];
                    if (row.TookFromVessel)
                        e.Added += moved;
                    else
                        e.Removed += moved;
                    e.Clamped += item.Quantity - moved;
                    entries[idx] = e;
                }
            }
            return entries;
        }

        /// <summary>The inventory modules of the vessel, in part order, the own parts' first.</summary>
        private static List<Container> ReadContainers(ConfigNode vessel, HashSet<uint> ownParts)
        {
            var own = new List<Container>();
            var others = new List<Container>();
            foreach (ConfigNode part in vessel.GetNodes("PART"))
            {
                bool isOwn = ownParts == null || ownParts.Count == 0
                    || (VesselSnapshotOps.TryGetPartPersistentId(part, out uint pid) && ownParts.Contains(pid));
                ConfigNode[] modules = part.GetNodes("MODULE");
                for (int m = 0; m < modules.Length; m++)
                {
                    if (!string.Equals(modules[m].GetValue("name"), InventoryModuleName, StringComparison.Ordinal))
                        continue;
                    (isOwn ? own : others).Add(new Container
                    {
                        Module = modules[m],
                        PartName = part.GetValue("name"),
                        ModuleIndex = m,
                        Own = isOwn
                    });
                }
            }
            own.AddRange(others);
            return own;
        }

        /// <summary>Takes up to <paramref name="units"/> of a kind out, last container and last slot of the own parts first; returns how many came out.</summary>
        private static int TakeOut(List<Container> containers, string kind, int units)
        {
            int left = units;
            for (int pass = 0; pass < 2 && left > 0; pass++)
            {
                for (int c = containers.Count - 1; c >= 0 && left > 0; c--)
                {
                    if (containers[c].Own != (pass == 0))
                        continue;
                    ConfigNode stored = containers[c].Module.GetNode(StoredPartsNodeName);
                    if (stored == null)
                        continue;
                    while (left > 0)
                    {
                        ConfigNode stack = LastStackOf(stored, kind);
                        if (stack == null
                            || !LiveInventoryPickupWriter.RemoveOneUnitFromStoredPartsNode(stored, stack, out _, out _))
                            break;
                        left--;
                    }
                }
            }
            return units - left;
        }

        private static ConfigNode LastStackOf(ConfigNode stored, string kind)
        {
            ConfigNode last = null;
            int lastSlot = int.MinValue;
            foreach (ConfigNode node in stored.GetNodes(StoredPartNodeName))
            {
                int slot = LiveDeliveryWriters.ReadInt(node, "slotIndex", -1);
                if ((last == null || slot > lastSlot) && IsKind(node, kind))
                {
                    last = node;
                    lastSlot = slot;
                }
            }
            return last;
        }

        private static bool IsKind(ConfigNode storedPart, string kind)
        {
            return string.Equals(
                VesselSnapshotOps.ComputeInventoryPayloadKindKey(storedPart), kind, StringComparison.Ordinal);
        }

        /// <summary>
        /// Puts the item's units back: per container group (own parts, then the rest) onto the
        /// stacks of its kind that have room, then into empty slots. Returns how many went back;
        /// none without the part's own snapshot, which a stored part cannot be made without.
        /// </summary>
        private static int PutBack(List<Container> containers, InventoryPayloadItem item, SlotCountResolver slotCount)
        {
            if (item.StoredPartSnapshot?.GetNode("PART") == null)
                return 0;
            int perSlot = RouteDeliveryPlanner.ResolveStackCapacity(item, null);
            int left = item.Quantity;
            for (int pass = 0; pass < 2 && left > 0; pass++)
            {
                for (int c = 0; perSlot > 1 && c < containers.Count && left > 0; c++)
                {
                    ConfigNode stored = containers[c].Own == (pass == 0)
                        ? containers[c].Module.GetNode(StoredPartsNodeName)
                        : null;
                    if (stored == null)
                        continue;
                    foreach (ConfigNode stack in stored.GetNodes(StoredPartNodeName))
                    {
                        if (left > 0 && IsKind(stack, item.IdentityHash))
                            left -= LiveDeliveryWriters.TopUpUnloadedStack(stack, left);
                    }
                }
                for (int c = 0; c < containers.Count && left > 0; c++)
                {
                    if (containers[c].Own != (pass == 0))
                        continue;
                    ConfigNode module = containers[c].Module;
                    int slots = LiveDeliveryCapacityProbe.TryGetPersistedSlotCount(module, out int named)
                        ? named
                        : slotCount?.Invoke(containers[c].PartName, containers[c].ModuleIndex) ?? 0;
                    while (left > 0)
                    {
                        int slot = LiveDeliveryCapacityProbe.FindFirstEmptySlotInUnloadedModule(
                            module, slots, 0, 0, null, out _, out _);
                        if (slot < 0)
                            break;
                        int units = Math.Min(left, perSlot);
                        ConfigNode stored = module.GetNode(StoredPartsNodeName) ?? module.AddNode(StoredPartsNodeName);
                        stored.AddNode(LiveDeliveryWriters.BuildUnloadedStoredPartNode(
                            item.StoredPartSnapshot, slot, units));
                        left -= units;
                    }
                }
            }
            return item.Quantity - left;
        }

        internal static string Format(List<RetiredRoutePartsEntry> entries)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < entries.Count; i++)
            {
                if (i > 0)
                    sb.Append("; ");
                RetiredRoutePartsEntry e = entries[i];
                sb.Append("route=").Append(e.RouteId ?? "(null)")
                    .Append(" part=").Append(e.PartName ?? "(null)");
                if (!string.IsNullOrEmpty(e.VariantName))
                    sb.Append('/').Append(e.VariantName);
                sb.Append(" removed=").Append(e.Removed.ToString(IC))
                    .Append(" added=").Append(e.Added.ToString(IC))
                    .Append(" clamped=").Append(e.Clamped.ToString(IC));
            }
            return sb.ToString();
        }
    }
}
