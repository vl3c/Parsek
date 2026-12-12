using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Parsek.Logistics
{
    /// <summary>
    /// One part's storage capacity as the Add docked modules press reads it (from the store the
    /// adoption reads: live parts when loaded, the proto snapshot otherwise): every resource's
    /// <c>maxAmount</c>, and its stock <c>ModuleInventoryPart</c> slot count and
    /// <c>packedVolumeLimit</c> in litres (a limit of 0 or less, stock "unlimited", adds no
    /// volume).
    /// </summary>
    internal sealed class PartStorageCapacity
    {
        /// <summary>Resource name -> maxAmount; null when the part holds no resource.</summary>
        public Dictionary<string, double> ResourceMax;

        /// <summary>Inventory slots over the part's inventory modules.</summary>
        public int InventorySlots;

        /// <summary>Inventory volume limit in litres over the part's limited inventory modules.</summary>
        public double InventoryVolumeLitres;
    }

    /// <summary>
    /// What one Add docked modules press changed in the parts a route's endpoints use (owner
    /// request 2026-12-12): parts that now count as an endpoint's own and did not before
    /// (added), parts that did and no longer do (removed), and the storage those parts carry
    /// (resource capacity per resource, inventory slots and volume), added minus removed.
    /// Summed over the origin and every stop.
    /// </summary>
    internal sealed class DepotConfigurationChange
    {
        public int PartsAdded;
        public int PartsRemoved;

        /// <summary>Resource name -> capacity added minus removed, ordinal order; entries that
        /// round to zero are left out (<see cref="RouteDepotConfigurationChange.Normalize"/>).</summary>
        public readonly SortedDictionary<string, double> ResourceCapacityDelta =
            new SortedDictionary<string, double>(StringComparer.Ordinal);

        public int InventorySlotDelta;
        public double InventoryVolumeDelta;

        /// <summary>True when the press moved any part into or out of an endpoint's set.</summary>
        public bool Changed => PartsAdded > 0 || PartsRemoved > 0;
    }

    /// <summary>
    /// Pure diff and text for the Add docked modules press: the change between the part sets
    /// the endpoint part scope used before the press and the ones it uses after
    /// (<see cref="AccumulateEndpoint"/>), the one-line screen message
    /// (<see cref="FormatScreenMessage"/>), the Route History row
    /// (<see cref="FormatHistoryRow"/>) and the Info log body (<see cref="FormatLogBody"/>).
    /// It names no route type, so it stays out of the route event's type graph; the route
    /// adoption builds the event itself. The screen message posts on every press,
    /// changed or not: the owner asked for a notification on the press itself (owner request
    /// 2026-12-12), which overrides the no-op message rule for this one button.
    /// </summary>
    internal static class RouteDepotConfigurationChange
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>The screen message names at most this many resources, largest change first.</summary>
        internal const int MessageResourceCap = 3;

        /// <summary>A capacity delta that rounds to zero at one decimal is no change.</summary>
        private const double ZeroEpsilon = 0.05;

        /// <summary>
        /// Adds one endpoint's change to <paramref name="change"/>. Both masks index the same
        /// captured part list (<paramref name="partCount"/> parts); a null mask is the scope's
        /// "every part". A part is added when the after mask has it and the before mask does
        /// not, removed the other way round; <paramref name="capacities"/> (same indices, may be
        /// null or shorter, entries may be null) supplies what each part stores.
        /// </summary>
        internal static void AccumulateEndpoint(
            DepotConfigurationChange change, int partCount, bool[] beforeMask, bool[] afterMask,
            IReadOnlyList<PartStorageCapacity> capacities, out int added, out int removed)
        {
            added = 0;
            removed = 0;
            if (change == null || partCount <= 0)
                return;
            for (int i = 0; i < partCount; i++)
            {
                bool before = beforeMask == null || (i < beforeMask.Length && beforeMask[i]);
                bool after = afterMask == null || (i < afterMask.Length && afterMask[i]);
                if (before == after)
                    continue;
                int sign = after ? 1 : -1;
                if (after) added++;
                else removed++;
                PartStorageCapacity cap = capacities != null && i < capacities.Count ? capacities[i] : null;
                if (cap == null)
                    continue;
                if (cap.ResourceMax != null)
                {
                    foreach (KeyValuePair<string, double> kv in cap.ResourceMax)
                    {
                        if (string.IsNullOrEmpty(kv.Key) || double.IsNaN(kv.Value) || double.IsInfinity(kv.Value))
                            continue;
                        change.ResourceCapacityDelta.TryGetValue(kv.Key, out double sum);
                        change.ResourceCapacityDelta[kv.Key] = sum + sign * kv.Value;
                    }
                }
                change.InventorySlotDelta += sign * cap.InventorySlots;
                if (cap.InventoryVolumeLitres > 0.0 && !double.IsInfinity(cap.InventoryVolumeLitres))
                    change.InventoryVolumeDelta += sign * cap.InventoryVolumeLitres;
            }
            change.PartsAdded += added;
            change.PartsRemoved += removed;
        }

        /// <summary>Drops the resource deltas that round to zero (a tank added and an equal one
        /// removed) and a volume delta that rounds to zero.</summary>
        internal static void Normalize(DepotConfigurationChange change)
        {
            if (change == null)
                return;
            var zero = new List<string>();
            foreach (KeyValuePair<string, double> kv in change.ResourceCapacityDelta)
            {
                if (Math.Abs(kv.Value) < ZeroEpsilon)
                    zero.Add(kv.Key);
            }
            for (int i = 0; i < zero.Count; i++)
                change.ResourceCapacityDelta.Remove(zero[i]);
            if (Math.Abs(change.InventoryVolumeDelta) < ZeroEpsilon)
                change.InventoryVolumeDelta = 0.0;
        }

        /// <summary>
        /// The press's one-line screen message. Changed:
        /// <c>Depot configuration updated for 'Fuel run': +2 parts (LiquidFuel +360, Oxidizer +440,
        /// inventory +2 slots)</c>, the resources largest change first, at most
        /// <see cref="MessageResourceCap"/> then <c>+N more</c>. Unchanged:
        /// <c>Depot configuration for 'Fuel run' is unchanged</c>, with
        /// <c>: no endpoint vessel could be read</c> when the press read none. A press that moved
        /// no part but stored a different adoption (<paramref name="adoptionStored"/>):
        /// <c>Depot configuration recorded for 'Fuel run' (no storage change)</c>.
        /// </summary>
        internal static string FormatScreenMessage(
            string routeName, DepotConfigurationChange change, bool anyEndpointRead,
            bool adoptionStored = false)
        {
            string forRoute = string.IsNullOrEmpty(routeName) ? "" : " for '" + routeName + "'";
            if (change == null || !change.Changed)
            {
                if (adoptionStored)
                    return "Depot configuration recorded" + forRoute + " (no storage change)";
                return "Depot configuration" + forRoute + " is unchanged"
                    + (anyEndpointRead ? "" : ": no endpoint vessel could be read");
            }

            var details = new List<string>();
            var byMagnitude = new List<KeyValuePair<string, double>>(change.ResourceCapacityDelta);
            byMagnitude.Sort((x, y) =>
            {
                int c = Math.Abs(y.Value).CompareTo(Math.Abs(x.Value));
                return c != 0 ? c : string.CompareOrdinal(x.Key, y.Key);
            });
            int shown = Math.Min(MessageResourceCap, byMagnitude.Count);
            for (int i = 0; i < shown; i++)
                details.Add(byMagnitude[i].Key + " " + FormatDelta(byMagnitude[i].Value));
            if (byMagnitude.Count > shown)
                details.Add("+" + (byMagnitude.Count - shown).ToString(IC) + " more");
            string inventory = InventoryPhrase(change.InventorySlotDelta, change.InventoryVolumeDelta);
            if (inventory != null)
                details.Add(inventory);

            return "Depot configuration updated" + forRoute + ": " + FormatPartCounts(change)
                + (details.Count > 0 ? " (" + string.Join(", ", details.ToArray()) + ")" : "");
        }

        /// <summary>
        /// The part counts of a change: <c>+2 parts</c>, <c>-1 part</c>, <c>+2 parts, -1 part</c>;
        /// only the non-zero side(s), <c>0 parts</c> for a change that moved none.
        /// </summary>
        internal static string FormatPartCounts(DepotConfigurationChange change)
        {
            if (change == null || !change.Changed)
                return "0 parts";
            if (change.PartsAdded > 0 && change.PartsRemoved > 0)
                return SignedParts(change.PartsAdded, '+') + ", " + SignedParts(change.PartsRemoved, '-');
            if (change.PartsAdded > 0)
                return SignedParts(change.PartsAdded, '+');
            return SignedParts(change.PartsRemoved, '-');
        }

        /// <summary>
        /// The storage a change moves, for the confirm dialog: every resource in ordinal order,
        /// then the inventory clause, e.g. <c>LiquidFuel +360, Oxidizer +440, inventory +2 slots
        /// +600 L</c>. Null when no storage moved (structural parts only).
        /// </summary>
        internal static string FormatStorageDetails(DepotConfigurationChange change)
        {
            if (change == null)
                return null;
            var details = new List<string>();
            foreach (KeyValuePair<string, double> kv in change.ResourceCapacityDelta)
            {
                if (!string.IsNullOrEmpty(kv.Key) && Math.Abs(kv.Value) >= ZeroEpsilon)
                    details.Add(kv.Key + " " + FormatDelta(kv.Value));
            }
            string inventory = InventoryPhrase(change.InventorySlotDelta, change.InventoryVolumeDelta);
            if (inventory != null)
                details.Add(inventory);
            return details.Count > 0 ? string.Join(", ", details.ToArray()) : null;
        }

        /// <summary>Adds <paramref name="part"/> (one endpoint's change) into
        /// <paramref name="total"/>: part counts, every resource delta, inventory slots and
        /// volume. Null-safe.</summary>
        internal static void AddTo(DepotConfigurationChange total, DepotConfigurationChange part)
        {
            if (total == null || part == null)
                return;
            total.PartsAdded += part.PartsAdded;
            total.PartsRemoved += part.PartsRemoved;
            foreach (KeyValuePair<string, double> kv in part.ResourceCapacityDelta)
            {
                total.ResourceCapacityDelta.TryGetValue(kv.Key, out double sum);
                total.ResourceCapacityDelta[kv.Key] = sum + kv.Value;
            }
            total.InventorySlotDelta += part.InventorySlotDelta;
            total.InventoryVolumeDelta += part.InventoryVolumeDelta;
        }

        /// <summary>
        /// The Route History row of a depot configuration change:
        /// <c>Depot configuration updated: +2 parts, -0 parts; LiquidFuel +360, Oxidizer +440;
        /// inventory +2 slots +600 L</c>. Both part counts always; every resource, in ordinal
        /// order; the inventory clause only when slots or volume moved.
        /// </summary>
        internal static string FormatHistoryRow(
            int partsAdded, int partsRemoved, IReadOnlyDictionary<string, double> capacityDelta,
            int inventorySlotDelta, double inventoryVolumeDelta)
        {
            var sb = new StringBuilder("Depot configuration updated: ");
            sb.Append(SignedParts(Math.Max(0, partsAdded), '+')).Append(", ")
                .Append(SignedParts(Math.Max(0, partsRemoved), '-'));
            if (capacityDelta != null && capacityDelta.Count > 0)
            {
                var names = new List<string>();
                foreach (KeyValuePair<string, double> kv in capacityDelta)
                {
                    if (!string.IsNullOrEmpty(kv.Key) && Math.Abs(kv.Value) >= ZeroEpsilon)
                        names.Add(kv.Key);
                }
                names.Sort(StringComparer.Ordinal);
                if (names.Count > 0)
                {
                    sb.Append("; ");
                    for (int i = 0; i < names.Count; i++)
                    {
                        if (i > 0) sb.Append(", ");
                        sb.Append(names[i]).Append(' ').Append(FormatDelta(capacityDelta[names[i]]));
                    }
                }
            }
            string inventory = InventoryPhrase(inventorySlotDelta, inventoryVolumeDelta);
            if (inventory != null)
                sb.Append("; ").Append(inventory);
            return sb.ToString();
        }

        /// <summary>
        /// The log body: <c>changed=true partsAdded=2 partsRemoved=0
        /// capacity=[LiquidFuel:+360,Oxidizer:+440] inventorySlots=+2 inventoryVolume=+600</c>.
        /// </summary>
        internal static string FormatLogBody(DepotConfigurationChange change)
        {
            if (change == null)
                return "changed=false";
            var sb = new StringBuilder();
            sb.Append("changed=").Append(change.Changed ? "true" : "false")
                .Append(" partsAdded=").Append(change.PartsAdded.ToString(IC))
                .Append(" partsRemoved=").Append(change.PartsRemoved.ToString(IC))
                .Append(" capacity=[");
            bool first = true;
            foreach (KeyValuePair<string, double> kv in change.ResourceCapacityDelta)
            {
                if (!first) sb.Append(',');
                first = false;
                sb.Append(kv.Key).Append(':').Append(FormatDelta(kv.Value));
            }
            sb.Append("] inventorySlots=").Append(SignedInt(change.InventorySlotDelta))
                .Append(" inventoryVolume=").Append(FormatDelta(change.InventoryVolumeDelta));
            return sb.ToString();
        }

        /// <summary><c>+360</c>, <c>-12.5</c>, <c>0</c>: one decimal at most, sign always.</summary>
        internal static string FormatDelta(double value)
        {
            double r = Math.Round(value, 1, MidpointRounding.AwayFromZero);
            if (Math.Abs(r) < ZeroEpsilon)
                return "0";
            string s = Math.Abs(r).ToString("0.#", IC);
            return (r > 0 ? "+" : "-") + s;
        }

        private static string SignedInt(int value)
        {
            if (value == 0) return "0";
            return (value > 0 ? "+" : "-") + Math.Abs(value).ToString(IC);
        }

        private static string SignedParts(int count, char sign)
        {
            return sign + count.ToString(IC) + (count == 1 ? " part" : " parts");
        }

        // "inventory +2 slots +600 L", "inventory -1 slot", "inventory +600 L"; null when neither moved.
        private static string InventoryPhrase(int slotDelta, double volumeDelta)
        {
            bool volume = Math.Abs(volumeDelta) >= ZeroEpsilon;
            if (slotDelta == 0 && !volume)
                return null;
            var sb = new StringBuilder("inventory");
            if (slotDelta != 0)
            {
                sb.Append(' ').Append(SignedInt(slotDelta))
                    .Append(Math.Abs(slotDelta) == 1 ? " slot" : " slots");
            }
            if (volume)
                sb.Append(' ').Append(FormatDelta(volumeDelta)).Append(" L");
            return sb.ToString();
        }
    }
}
