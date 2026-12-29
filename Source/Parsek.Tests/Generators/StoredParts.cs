using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Logistics;

namespace Parsek.Tests
{
    /// <summary>Stored inventory parts of a vessel snapshot, in stock's STOREDPART shape.</summary>
    internal static class StoredParts
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        internal static ConfigNode Node(string part, int quantity, int slot, int stackCapacity = 2)
        {
            var node = new ConfigNode("STOREDPART");
            node.AddValue("slotIndex", slot.ToString(IC));
            node.AddValue("partName", part);
            node.AddValue("quantity", quantity.ToString(IC));
            node.AddValue("stackCapacity", stackCapacity.ToString(IC));
            node.AddNode("PART").AddValue("name", part);
            return node;
        }

        /// <summary>A route manifest item: with the part's snapshot as a pickup or debit writes it, without as a delivery does.</summary>
        internal static InventoryPayloadItem Item(string part, int quantity, bool withSnapshot, int stackCapacity = 2)
        {
            ConfigNode node = Node(part, 1, 0, stackCapacity);
            return new InventoryPayloadItem
            {
                PartName = part,
                Quantity = quantity,
                IdentityHash = VesselSnapshotOps.ComputeInventoryPayloadKindKey(node),
                StoredPartSnapshot = withSnapshot ? node : null
            };
        }

        /// <summary>Adds a container module; <paramref name="slots"/> below 0 leaves the slot count out, as stock does.</summary>
        internal static ConfigNode AddContainer(ConfigNode part, int slots, params (string part, int quantity, int slot)[] stored)
        {
            ConfigNode module = part.AddNode("MODULE");
            module.AddValue("name", "ModuleInventoryPart");
            if (slots >= 0)
                module.AddValue("InventorySlots", slots.ToString(IC));
            ConfigNode list = module.AddNode("STOREDPARTS");
            foreach (var s in stored)
                list.AddNode(Node(s.part, s.quantity, s.slot));
            return module;
        }

        /// <summary>"slot:part xN" of every stored part of a VESSEL or PART node, containers in order separated by " | ".</summary>
        internal static string Describe(ConfigNode node)
        {
            IEnumerable<ConfigNode> parts = node.name == "PART" ? new[] { node } : node.GetNodes("PART");
            return string.Join(" | ", parts
                .SelectMany(p => p.GetNodes("MODULE").Where(m => m.GetValue("name") == "ModuleInventoryPart"))
                .Select(m => string.Join(", ", (m.GetNode("STOREDPARTS")?.GetNodes("STOREDPART") ?? new ConfigNode[0])
                    .OrderBy(s => int.Parse(s.GetValue("slotIndex"), IC))
                    .Select(s => s.GetValue("slotIndex") + ":" + s.GetValue("partName") + " x" + s.GetValue("quantity")))));
        }
    }
}
