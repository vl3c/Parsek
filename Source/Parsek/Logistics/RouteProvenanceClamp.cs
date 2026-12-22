using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Logistics
{
    /// <summary>
    /// One later window as the provenance clamp sees it: what it delivered and
    /// loaded in the recording, plus the plausible harvest gained since the
    /// previous point (Step C; null until the mining start is built).
    /// </summary>
    internal sealed class RouteProvenanceClampStop
    {
        public Dictionary<string, double> Delivery;
        public List<InventoryPayloadItem> InventoryDelivery;
        public Dictionary<string, double> Load;
        public List<InventoryPayloadItem> InventoryLoad;
        public Dictionary<string, double> HarvestBefore;
        /// <summary>
        /// The input the transport's converters turned into route cargo since the
        /// previous point (owner ruling 2026-12-19, "Charge the converted input"):
        /// a sink drawn like a delivery, from the harvest and earlier loads and the
        /// origin pool, but never delivered; what no pool covers is
        /// <see cref="RouteProvenanceClampResult.UncoveredConverted"/>.
        /// </summary>
        public Dictionary<string, double> ConvertedBefore;
    }

    /// <summary>
    /// Output of <see cref="RouteProvenanceClamp.Apply"/>. The per-stop lists are
    /// parallel to the input stops; an entry is null when nothing of that kind
    /// survives at that stop. The origin draws are never null.
    /// </summary>
    internal sealed class RouteProvenanceClampResult
    {
        public List<Dictionary<string, double>> Deliveries;
        public List<List<InventoryPayloadItem>> InventoryDeliveries;
        public Dictionary<string, double> OriginDraw;
        public List<InventoryPayloadItem> OriginInventoryDraw;
        /// <summary>Delivery entries kept but lowered.</summary>
        public int ReducedEntries;
        /// <summary>Delivery entries lowered to nothing.</summary>
        public int DroppedEntries;
        /// <summary>Per resource, the delivered amount neither pool covered,
        /// summed over the stops (what the clamp cut). Never null.</summary>
        public Dictionary<string, double> Uncovered;
        /// <summary>Per stored-part kind, the delivered copies neither pool
        /// covered, summed over the stops. Never null.</summary>
        public List<InventoryPayloadItem> UncoveredInventory;
        /// <summary>Per resource, the converted input (<see cref="RouteProvenanceClampStop.ConvertedBefore"/>)
        /// neither pool covered, summed over the stops: the input the route's source
        /// must pay for, or, with no source, the reason the route cannot run. Never null.</summary>
        public Dictionary<string, double> UncoveredConverted;
    }

    /// <summary>
    /// The provenance clamp of a trimmed route (plan-route-loop-start-choice.md
    /// 2.3, owner ruling R2): a route delivers only cargo taken on after its
    /// start. Walking the windows at and after the start in dock order, every
    /// delivery is cut to what the start depot loaded plus what later stops
    /// loaded (and, from Step C, what was plausibly harvested) and has not been
    /// delivered yet. A stop start draws the start depot's witnessed load first
    /// (<see cref="RouteProvenanceDrawOrder.OriginFirst"/>); a Default depot
    /// origin, whose pool is everything aboard at its first stop, draws it last
    /// (<see cref="RouteProvenanceDrawOrder.OriginLast"/>), so cargo a stop
    /// loaded (and is debited for there) is never charged to the depot as well.
    /// It never invents cargo: each delivered unit is at most the recorded
    /// delivery and at most what was witnessed coming aboard after the start.
    /// Resources match by name, stored parts by payload kind key
    /// (<see cref="InventoryPayloadItem.IdentityHash"/>). Pure.
    /// </summary>
    internal enum RouteProvenanceDrawOrder
    {
        /// <summary>The origin pool first, then later loads and harvest (the stop start, R2).</summary>
        OriginFirst,
        /// <summary>Later loads and harvest first, the origin pool only for the rest
        /// (the Default depot origin, whose pool is a convention, not a witnessed load).</summary>
        OriginLast
    }

    internal static class RouteProvenanceClamp
    {
        /// <summary>The amount below which a resource entry counts as zero; the
        /// same value as the harvest gain epsilon, held here so the clamp names
        /// no analysis type and stays a leaf the analysis calls.</summary>
        internal const double AmountEpsilon = 1e-6;

        internal static RouteProvenanceClampResult Apply(
            Dictionary<string, double> originLoad,
            List<InventoryPayloadItem> originInventoryLoad,
            IList<RouteProvenanceClampStop> stops,
            RouteProvenanceDrawOrder order = RouteProvenanceDrawOrder.OriginFirst)
        {
            bool originFirst = order == RouteProvenanceDrawOrder.OriginFirst;
            int count = stops?.Count ?? 0;
            var result = new RouteProvenanceClampResult
            {
                Deliveries = new List<Dictionary<string, double>>(count),
                InventoryDeliveries = new List<List<InventoryPayloadItem>>(count),
                OriginDraw = new Dictionary<string, double>(),
                OriginInventoryDraw = new List<InventoryPayloadItem>(),
                Uncovered = new Dictionary<string, double>(StringComparer.Ordinal),
                UncoveredInventory = new List<InventoryPayloadItem>(),
                UncoveredConverted = new Dictionary<string, double>(StringComparer.Ordinal)
            };

            var originPool = new Dictionary<string, double>(StringComparer.Ordinal);
            AddPositive(originPool, originLoad);
            var otherPool = new Dictionary<string, double>(StringComparer.Ordinal);

            var originParts = new Dictionary<string, int>(StringComparer.Ordinal);
            var originPartTemplates = new Dictionary<string, InventoryPayloadItem>(StringComparer.Ordinal);
            AddParts(originParts, originPartTemplates, originInventoryLoad);
            var otherParts = new Dictionary<string, int>(StringComparer.Ordinal);
            var originPartsDrawn = new Dictionary<string, int>(StringComparer.Ordinal);
            var uncoveredParts = new Dictionary<string, int>(StringComparer.Ordinal);
            var uncoveredPartTemplates = new Dictionary<string, InventoryPayloadItem>(StringComparer.Ordinal);

            int reduced = 0;
            int dropped = 0;
            for (int i = 0; i < count; i++)
            {
                RouteProvenanceClampStop stop = stops[i];
                AddPositive(otherPool, stop?.HarvestBefore);
                // The converters ran before this dock, so their input draws on what
                // was aboard before the stop's own load.
                DrawConverted(stop?.ConvertedBefore, originPool, otherPool, result.OriginDraw,
                    result.UncoveredConverted, originFirst);
                AddPositive(otherPool, stop?.Load);
                AddParts(otherParts, null, stop?.InventoryLoad);

                result.Deliveries.Add(ClampResources(
                    stop?.Delivery, originPool, otherPool, result.OriginDraw, result.Uncovered,
                    originFirst, ref reduced, ref dropped));
                result.InventoryDeliveries.Add(ClampParts(
                    stop?.InventoryDelivery, originParts, otherParts, originPartsDrawn,
                    uncoveredParts, uncoveredPartTemplates, originFirst, ref reduced, ref dropped));
            }

            var uncoveredKinds = new List<string>(uncoveredParts.Keys);
            uncoveredKinds.Sort(StringComparer.Ordinal);
            for (int i = 0; i < uncoveredKinds.Count; i++)
            {
                string kind = uncoveredKinds[i];
                int missing = uncoveredParts[kind];
                if (missing > 0 && uncoveredPartTemplates.TryGetValue(kind, out InventoryPayloadItem template))
                    result.UncoveredInventory.Add(WithAnyQuantity(template, missing));
            }

            var drawnNames = new List<string>(originPartsDrawn.Keys);
            drawnNames.Sort(StringComparer.Ordinal);
            for (int i = 0; i < drawnNames.Count; i++)
            {
                string kind = drawnNames[i];
                int drawn = originPartsDrawn[kind];
                if (drawn <= 0 || !originPartTemplates.TryGetValue(kind, out InventoryPayloadItem template))
                    continue;
                result.OriginInventoryDraw.Add(WithQuantity(template, drawn));
            }

            result.ReducedEntries = reduced;
            result.DroppedEntries = dropped;
            return result;
        }

        // The converted input of one stretch: drawn in the stop's order like a
        // delivery, but kept out of the deliveries and their counters.
        private static void DrawConverted(
            Dictionary<string, double> converted,
            Dictionary<string, double> originPool,
            Dictionary<string, double> otherPool,
            Dictionary<string, double> originDraw,
            Dictionary<string, double> uncovered,
            bool originFirst)
        {
            if (converted == null || converted.Count == 0)
                return;
            var names = new List<string>(converted.Keys);
            names.Sort(StringComparer.Ordinal);
            for (int i = 0; i < names.Count; i++)
            {
                string name = names[i];
                double wanted = converted[name];
                if (!(wanted > 0.0))
                    continue;
                double fromOrigin;
                double fromOther;
                if (originFirst)
                {
                    fromOrigin = Math.Min(wanted, Pool(originPool, name));
                    fromOther = Math.Min(wanted - fromOrigin, Pool(otherPool, name));
                }
                else
                {
                    fromOther = Math.Min(wanted, Pool(otherPool, name));
                    fromOrigin = Math.Min(wanted - fromOther, Pool(originPool, name));
                }
                originPool[name] = Pool(originPool, name) - fromOrigin;
                otherPool[name] = Pool(otherPool, name) - fromOther;
                if (fromOrigin > AmountEpsilon)
                {
                    originDraw.TryGetValue(name, out double drawnSoFar);
                    originDraw[name] = drawnSoFar + fromOrigin;
                }
                double missing = wanted - fromOrigin - fromOther;
                if (missing > AmountEpsilon)
                {
                    uncovered.TryGetValue(name, out double missingSoFar);
                    uncovered[name] = missingSoFar + missing;
                }
            }
        }

        private static Dictionary<string, double> ClampResources(
            Dictionary<string, double> delivery,
            Dictionary<string, double> originPool,
            Dictionary<string, double> otherPool,
            Dictionary<string, double> originDraw,
            Dictionary<string, double> uncovered,
            bool originFirst,
            ref int reduced,
            ref int dropped)
        {
            if (delivery == null || delivery.Count == 0)
                return null;

            var names = new List<string>(delivery.Keys);
            names.Sort(StringComparer.Ordinal);
            Dictionary<string, double> clamped = null;
            for (int i = 0; i < names.Count; i++)
            {
                string name = names[i];
                double wanted = delivery[name];
                if (!(wanted > 0.0))
                    continue;

                double fromOrigin;
                double fromOther;
                if (originFirst)
                {
                    fromOrigin = Math.Min(wanted, Pool(originPool, name));
                    fromOther = Math.Min(wanted - fromOrigin, Pool(otherPool, name));
                }
                else
                {
                    fromOther = Math.Min(wanted, Pool(otherPool, name));
                    fromOrigin = Math.Min(wanted - fromOther, Pool(originPool, name));
                }
                originPool[name] = Pool(originPool, name) - fromOrigin;
                otherPool[name] = Pool(otherPool, name) - fromOther;
                double kept = fromOrigin + fromOther;

                if (fromOrigin > AmountEpsilon)
                {
                    originDraw.TryGetValue(name, out double drawnSoFar);
                    originDraw[name] = drawnSoFar + fromOrigin;
                }
                double missing = wanted - kept;
                if (missing > AmountEpsilon)
                {
                    uncovered.TryGetValue(name, out double missingSoFar);
                    uncovered[name] = missingSoFar + missing;
                }

                if (kept <= AmountEpsilon)
                {
                    dropped++;
                    continue;
                }
                if (kept < wanted - AmountEpsilon)
                    reduced++;
                else
                    kept = wanted;
                if (clamped == null)
                    clamped = new Dictionary<string, double>();
                clamped[name] = kept;
            }
            return clamped;
        }

        private static List<InventoryPayloadItem> ClampParts(
            List<InventoryPayloadItem> delivery,
            Dictionary<string, int> originParts,
            Dictionary<string, int> otherParts,
            Dictionary<string, int> originPartsDrawn,
            Dictionary<string, int> uncoveredParts,
            Dictionary<string, InventoryPayloadItem> uncoveredPartTemplates,
            bool originFirst,
            ref int reduced,
            ref int dropped)
        {
            if (delivery == null || delivery.Count == 0)
                return null;

            List<InventoryPayloadItem> clamped = null;
            for (int i = 0; i < delivery.Count; i++)
            {
                InventoryPayloadItem item = delivery[i];
                if (item == null || string.IsNullOrEmpty(item.IdentityHash) || item.Quantity <= 0)
                    continue;
                string kind = item.IdentityHash;

                originParts.TryGetValue(kind, out int originHave);
                otherParts.TryGetValue(kind, out int otherHave);
                int fromOrigin;
                int fromOther;
                if (originFirst)
                {
                    fromOrigin = Math.Min(item.Quantity, originHave);
                    fromOther = Math.Min(item.Quantity - fromOrigin, otherHave);
                }
                else
                {
                    fromOther = Math.Min(item.Quantity, otherHave);
                    fromOrigin = Math.Min(item.Quantity - fromOther, originHave);
                }
                originParts[kind] = originHave - fromOrigin;
                otherParts[kind] = otherHave - fromOther;
                int kept = fromOrigin + fromOther;

                if (fromOrigin > 0)
                {
                    originPartsDrawn.TryGetValue(kind, out int drawnSoFar);
                    originPartsDrawn[kind] = drawnSoFar + fromOrigin;
                }
                if (kept < item.Quantity)
                {
                    uncoveredParts.TryGetValue(kind, out int missingSoFar);
                    uncoveredParts[kind] = missingSoFar + (item.Quantity - kept);
                    if (!uncoveredPartTemplates.ContainsKey(kind))
                        uncoveredPartTemplates[kind] = item;
                }

                if (kept <= 0)
                {
                    dropped++;
                    continue;
                }
                if (clamped == null)
                    clamped = new List<InventoryPayloadItem>();
                if (kept < item.Quantity)
                {
                    reduced++;
                    clamped.Add(WithQuantity(item, kept));
                }
                else
                {
                    clamped.Add(item.DeepClone());
                }
            }
            return clamped;
        }

        /// <summary>
        /// A copy of <paramref name="item"/> carrying <paramref name="quantity"/>
        /// copies, its slots scaled down in proportion (rounded up, at least one
        /// slot while any copy remains) and its stored-part node's quantity
        /// rewritten to match.
        /// </summary>
        internal static InventoryPayloadItem WithQuantity(InventoryPayloadItem item, int quantity)
        {
            InventoryPayloadItem copy = item.DeepClone();
            if (quantity == item.Quantity)
                return copy;
            copy.Quantity = quantity;
            copy.SlotsTaken = ScaleSlots(item.SlotsTaken, quantity, item.Quantity);
            // The stored-part node's own count, written the way the window
            // manifests write it.
            copy.StoredPartSnapshot?.SetValue(
                "quantity", quantity.ToString(CultureInfo.InvariantCulture), true);
            return copy;
        }

        /// <summary>
        /// A copy of <paramref name="item"/> carrying <paramref name="quantity"/>
        /// copies, more or fewer than it has: its slots scale in proportion
        /// (rounded up, at least one slot) and its stored-part node's quantity
        /// is rewritten to match.
        /// </summary>
        internal static InventoryPayloadItem WithAnyQuantity(InventoryPayloadItem item, int quantity)
        {
            if (quantity <= item.Quantity)
                return WithQuantity(item, quantity);
            InventoryPayloadItem copy = item.DeepClone();
            copy.Quantity = quantity;
            copy.SlotsTaken = item.SlotsTaken <= 0 || item.Quantity <= 0
                ? item.SlotsTaken
                : Math.Max(1, (int)Math.Ceiling(item.SlotsTaken * (double)quantity / item.Quantity));
            copy.StoredPartSnapshot?.SetValue(
                "quantity", quantity.ToString(CultureInfo.InvariantCulture), true);
            return copy;
        }

        internal static int ScaleSlots(int slots, int newQuantity, int oldQuantity)
        {
            if (slots <= 0 || newQuantity <= 0)
                return 0;
            if (oldQuantity <= 0 || newQuantity >= oldQuantity)
                return slots;
            int scaled = (int)Math.Ceiling(slots * (double)newQuantity / oldQuantity);
            return Math.Max(1, Math.Min(slots, scaled));
        }

        private static double Pool(Dictionary<string, double> pool, string name)
        {
            return pool.TryGetValue(name, out double have) ? have : 0.0;
        }

        private static void AddPositive(
            Dictionary<string, double> pool, Dictionary<string, double> amounts)
        {
            if (amounts == null)
                return;
            foreach (KeyValuePair<string, double> kvp in amounts)
            {
                if (string.IsNullOrEmpty(kvp.Key) || !(kvp.Value > 0.0))
                    continue;
                pool[kvp.Key] = Pool(pool, kvp.Key) + kvp.Value;
            }
        }

        private static void AddParts(
            Dictionary<string, int> pool,
            Dictionary<string, InventoryPayloadItem> templates,
            List<InventoryPayloadItem> items)
        {
            if (items == null)
                return;
            for (int i = 0; i < items.Count; i++)
            {
                InventoryPayloadItem item = items[i];
                if (item == null || string.IsNullOrEmpty(item.IdentityHash) || item.Quantity <= 0)
                    continue;
                pool.TryGetValue(item.IdentityHash, out int have);
                pool[item.IdentityHash] = have + item.Quantity;
                if (templates != null && !templates.ContainsKey(item.IdentityHash))
                    templates[item.IdentityHash] = item;
            }
        }
    }
}
