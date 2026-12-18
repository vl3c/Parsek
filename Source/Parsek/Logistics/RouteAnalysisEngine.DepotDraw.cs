using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Logistics
{
    /// <summary>
    /// The depot draw of a Default-start route with a docked origin and more
    /// than one stop (todo ROUTE-DEPOT-DEBIT-FIRST-STOP-ONLY): what the origin
    /// depot pays per run for the cargo EVERY stop receives from it, not only
    /// the first stop. Computed by the same provenance clamp the stop start
    /// uses (<see cref="RouteProvenanceClamp"/>, origin cargo drawn first);
    /// only the origin pool differs, because on a Default start the depot
    /// convention owns the cargo already aboard, not only a witnessed load.
    /// </summary>
    internal static partial class RouteAnalysisEngine
    {
        /// <summary>
        /// The Default depot draw for an eligible untrimmed run, or null when
        /// the run is not a docked-origin run with two or more stops (a KSC
        /// origin is free, a harvest origin pays nothing, a single stop keeps
        /// its delivery as the debit). The origin pool is the cargo aboard when
        /// the transport docks at its first stop, less the plausible harvest
        /// gained before that dock (harvest is never the depot's); each stop's
        /// delivery draws on that pool first, then on what earlier stops loaded
        /// and later harvest, so cargo picked up at a stop (debited there) is
        /// not charged to the depot again unless the depot's own cargo ran out.
        /// The stops are the visits (todo A7, <paramref name="visits"/>); the
        /// physical windows (<paramref name="built"/>) only feed the carrier
        /// line and the docked-mining filter.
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
            int bridges = 0;
            if (harvestEngaged && tree != null)
            {
                HashSet<string> carrierLine = CarrierLineOf(tree, built, logMode);
                harvestBefore = HarvestBeforeEachStop(
                    tree, CollectHarvestWindows(tree, carrierLine), carrierLine, kept,
                    ConnectionWindowsOf(built), harvestFromUT, plausible: true, out bridges);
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
                pool, first.DockTransportInventory, ClampStops(kept, harvestBefore));

            Diag(logMode,
                $"RouteAnalysis depot draw over stops: origin={(midTreeDockedOrigin ? "midtree" : "start-docked")} " +
                $"stops={stopCount.ToString(CultureInfo.InvariantCulture)} " +
                $"firstStopWindow={first.WindowId ?? "<none>"} " +
                $"pool=[{FormatAmounts(pool)}] " +
                $"harvestBeforeFirst=[{FormatAmounts(harvestBefore[0])}] " +
                $"harvestBridges={bridges.ToString(CultureInfo.InvariantCulture)} " +
                $"draw=[{FormatAmounts(clamp.OriginDraw)}] " +
                $"drawParts={clamp.OriginInventoryDraw.Count.ToString(CultureInfo.InvariantCulture)} " +
                $"uncoveredEntries={(clamp.ReducedEntries + clamp.DroppedEntries).ToString(CultureInfo.InvariantCulture)}");
            return clamp;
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
