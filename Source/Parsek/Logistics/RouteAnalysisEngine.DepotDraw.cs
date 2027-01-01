using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Logistics
{
    /// <summary>
    /// The depot draw of a Default-start route with a docked origin and more
    /// than one stop (todo ROUTE-DEPOT-DEBIT-FIRST-STOP-ONLY): what the origin
    /// depot pays per run for the cargo EVERY stop receives from it, not only
    /// the first stop. Computed by the provenance clamp the stop start uses
    /// (<see cref="RouteProvenanceClamp"/>) with two differences: the origin
    /// pool is the cargo already aboard (the depot convention, not only a
    /// witnessed load), and it is drawn LAST
    /// (<see cref="RouteProvenanceDrawOrder.OriginLast"/>), because that pool
    /// holds the transport's own cargo too: drawing it first would charge the
    /// depot for cargo a later stop loaded and was debited for, destroying it.
    /// </summary>
    internal static partial class RouteAnalysisEngine
    {
        /// <summary>
        /// The Default depot draw for an eligible untrimmed run, or null when
        /// the run is not a docked-origin run with two or more stops (a KSC
        /// origin is free, a harvest origin pays nothing, a single stop keeps
        /// its delivery as the debit). The stops are the visits (todo A7,
        /// <paramref name="visits"/>, net cargo per stop); the physical windows
        /// (<paramref name="built"/>) only feed the carrier line and the
        /// docked-mining filter. The origin pool is the cargo aboard when the
        /// transport docks at its first stop (the visit's first dock), less the
        /// plausible harvest gained before that dock (harvest is never the
        /// depot's). Each stop's delivery draws first on what earlier stops
        /// (and this one) loaded and on harvest, all of it already paid for
        /// where it came aboard, and only the rest on the depot pool, so per
        /// resource depot draw + pickups + harvest = delivered + the pickups and
        /// harvest no stop received (carried home), with nothing paid twice.
        /// A delivered amount no source covers (a harvest above the plausible
        /// rate, or a gain the analysis could not witness) is charged to the
        /// depot too, as the single-stop D8 rule charges the delivery less the
        /// plausible harvest (owner ruling HARVEST-ROUTE-PLAUSIBILITY-CAP: a
        /// depot route keeps its delivery and its origin pays the burst; only a
        /// harvest origin, which has no depot, has its delivery cut). So every
        /// delivered unit is paid exactly once.
        /// </summary>
        private static RouteProvenanceClampResult ComputeDefaultDepotDraw(
            List<PerWindowManifests> built,
            List<PerWindowManifests> visits,
            int stopStartIndex,
            bool midTreeDockedOrigin,
            bool isHarvestOrigin,
            bool harvestEngaged,
            Recording originRec,
            RecordingTree tree,
            RouteAnalysisLogMode logMode)
        {
            int stopCount = visits.Count - stopStartIndex;
            if (stopCount < 2 || isHarvestOrigin)
                return null;
            bool dockedOrigin = midTreeDockedOrigin
                || (!IsKscOriginRecording(originRec) && HasDockedOriginProof(originRec));
            if (!dockedOrigin)
                return null;

            List<PerWindowManifests> kept = visits.GetRange(stopStartIndex, stopCount);
            RouteConnectionWindow first = kept[0].Window;
            // A mid-tree origin is a visit too: its run starts at the visit's last undock.
            double harvestFromUT = midTreeDockedOrigin
                ? VisitLastWindow(visits[0]).UndockUT
                : double.NegativeInfinity;

            List<Dictionary<string, double>> harvestBefore;
            List<Dictionary<string, double>> convertedBefore = null;
            int bridges = 0;
            if (harvestEngaged && tree != null)
            {
                HashSet<string> carrierLine = CarrierLineOf(tree, built, logMode);
                harvestBefore = HarvestBeforeEachStop(
                    tree, CollectHarvestWindows(tree, carrierLine), carrierLine, kept,
                    DockedTimes(tree, carrierLine, built), harvestFromUT, plausible: true, out bridges,
                    out convertedBefore);
            }
            else
            {
                harvestBefore = new List<Dictionary<string, double>>(stopCount);
                for (int i = 0; i < stopCount; i++)
                    harvestBefore.Add(null);
            }

            Dictionary<string, double> pool = DepotPoolAtFirstStop(
                ToAmountDict(first.DockTransportResources), harvestBefore[0]);
            RouteProvenanceClampResult clamp = RouteProvenanceClamp.Apply(
                pool, first.DockTransportInventory, ClampStops(kept, harvestBefore, convertedBefore),
                RouteProvenanceDrawOrder.OriginLast);
            Dictionary<string, double> poolDraw = clamp.OriginDraw;
            ChargeUncoveredToDepot(clamp);

            Diag(logMode,
                $"RouteAnalysis depot draw over stops: origin={(midTreeDockedOrigin ? "midtree" : "start-docked")} " +
                $"stops={stopCount.ToString(CultureInfo.InvariantCulture)} " +
                $"firstStopWindow={first.WindowId ?? "<none>"} " +
                $"firstStopDocks={(kept[0].Members?.Count ?? 1).ToString(CultureInfo.InvariantCulture)} " +
                $"pool=[{FormatAmounts(pool)}] " +
                $"harvestBeforeFirst=[{FormatAmounts(harvestBefore[0])}] " +
                $"harvestBridges={bridges.ToString(CultureInfo.InvariantCulture)} " +
                $"fromPool=[{FormatAmounts(poolDraw)}] " +
                $"uncovered=[{FormatAmounts(clamp.Uncovered)}] " +
                $"converted=[{FormatAmounts(SumPools(convertedBefore))}] " +
                $"convertedUncovered=[{FormatAmounts(clamp.UncoveredConverted)}] " +
                $"uncoveredParts={clamp.UncoveredInventory.Count.ToString(CultureInfo.InvariantCulture)} " +
                $"uncoveredEntries={(clamp.ReducedEntries + clamp.DroppedEntries).ToString(CultureInfo.InvariantCulture)} " +
                $"draw=[{FormatAmounts(clamp.OriginDraw)}] order=origin-last " +
                $"drawParts={clamp.OriginInventoryDraw.Count.ToString(CultureInfo.InvariantCulture)}");
            return clamp;
        }

        /// <summary>
        /// Adds what the clamp could not cover (<see cref="RouteProvenanceClampResult.Uncovered"/>,
        /// <see cref="RouteProvenanceClampResult.UncoveredInventory"/>) to its
        /// origin draw, in place: the Default depot pays for every delivered
        /// unit no pickup or plausible harvest paid for. The clamped deliveries
        /// are left as they are (the route delivers the recorded visits). Pure.
        /// </summary>
        internal static void ChargeUncoveredToDepot(RouteProvenanceClampResult clamp)
        {
            if (clamp == null)
                return;
            var draw = new Dictionary<string, double>(StringComparer.Ordinal);
            AddAmounts(draw, clamp.OriginDraw);
            AddAmounts(draw, clamp.Uncovered);
            AddAmounts(draw, clamp.UncoveredConverted);
            clamp.OriginDraw = draw;

            if (clamp.UncoveredInventory == null || clamp.UncoveredInventory.Count == 0)
                return;
            var parts = new List<InventoryPayloadItem>();
            var kinds = new List<string>();
            var totals = new Dictionary<string, int>(StringComparer.Ordinal);
            var templates = new Dictionary<string, InventoryPayloadItem>(StringComparer.Ordinal);
            AddPartCounts(clamp.OriginInventoryDraw, kinds, totals, templates);
            AddPartCounts(clamp.UncoveredInventory, kinds, totals, templates);
            for (int i = 0; i < kinds.Count; i++)
                parts.Add(RouteProvenanceClamp.WithAnyQuantity(templates[kinds[i]], totals[kinds[i]]));
            clamp.OriginInventoryDraw = parts;
        }

        /// <summary>
        /// Adds the converted input no pool covered
        /// (<see cref="RouteProvenanceClampResult.UncoveredConverted"/>) to the clamp's
        /// origin draw, in place, and returns it: a stop start's start depot pays for the
        /// input its route's converters used that no load or harvest after the start paid
        /// for (owner ruling 2026-12-19, "Charge the converted input"). Pure.
        /// </summary>
        internal static Dictionary<string, double> ChargeUncoveredConvertedToOrigin(
            RouteProvenanceClampResult clamp)
        {
            if (clamp?.UncoveredConverted == null || clamp.UncoveredConverted.Count == 0)
                return null;
            var draw = new Dictionary<string, double>(StringComparer.Ordinal);
            AddAmounts(draw, clamp.OriginDraw);
            AddAmounts(draw, clamp.UncoveredConverted);
            clamp.OriginDraw = draw;
            return clamp.UncoveredConverted;
        }

        private static void AddAmounts(Dictionary<string, double> into, Dictionary<string, double> amounts)
        {
            if (amounts == null)
                return;
            foreach (KeyValuePair<string, double> kvp in amounts)
            {
                if (string.IsNullOrEmpty(kvp.Key) || !(kvp.Value > RouteProvenanceClamp.AmountEpsilon))
                    continue;
                into.TryGetValue(kvp.Key, out double have);
                into[kvp.Key] = have + kvp.Value;
            }
        }

        private static void AddPartCounts(
            List<InventoryPayloadItem> items,
            List<string> kinds,
            Dictionary<string, int> totals,
            Dictionary<string, InventoryPayloadItem> templates)
        {
            if (items == null)
                return;
            for (int i = 0; i < items.Count; i++)
            {
                InventoryPayloadItem item = items[i];
                if (item == null || string.IsNullOrEmpty(item.IdentityHash) || item.Quantity <= 0)
                    continue;
                if (!totals.TryGetValue(item.IdentityHash, out int have))
                {
                    kinds.Add(item.IdentityHash);
                    templates[item.IdentityHash] = item;
                }
                totals[item.IdentityHash] = have + item.Quantity;
            }
        }

        /// <summary>
        /// The depot's share of the cargo aboard at the first stop's dock: the
        /// transport's amounts less the harvest gained before that dock, never
        /// below zero. Pure.
        /// </summary>
        internal static Dictionary<string, double> DepotPoolAtFirstStop(
            Dictionary<string, double> aboardAtFirstDock,
            Dictionary<string, double> harvestBeforeFirstDock)
        {
            var pool = new Dictionary<string, double>(StringComparer.Ordinal);
            if (aboardAtFirstDock == null)
                return pool;
            foreach (KeyValuePair<string, double> kvp in aboardAtFirstDock)
            {
                if (string.IsNullOrEmpty(kvp.Key) || !(kvp.Value > 0.0))
                    continue;
                double harvested = 0.0;
                if (harvestBeforeFirstDock != null)
                    harvestBeforeFirstDock.TryGetValue(kvp.Key, out harvested);
                double share = kvp.Value - Math.Max(0.0, harvested);
                if (share > RouteProvenanceClamp.AmountEpsilon)
                    pool[kvp.Key] = share;
            }
            return pool;
        }
    }
}
