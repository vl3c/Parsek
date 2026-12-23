using System;
using System.Collections.Generic;
using System.Globalization;
using Parsek.Logistics;

namespace Parsek
{
    // The Route History's summary rows of a warp catch-up (owner ruling R8, 2026-12-16).
    internal static partial class RouteHistoryBuilder
    {
        /// <summary>A catch-up of at most this many runs keeps a row per event.</summary>
        internal const int MaxListedCatchUpRuns = 3;

        /// <summary>
        /// For every row of <paramref name="els"/>: the catch-up it is summarized in, or null when
        /// it keeps its own row. A run belongs to the catch-up of its Sent row, wherever its cargo
        /// rows were written. A pause, an activation, a trim, a lost endpoint, a depot update, a
        /// run at 1x or a run sent by Send once ends the catch-up: the next run starts another.
        /// </summary>
        private static CatchUpRuns[] FindSummarizedCatchUps(
            IReadOnlyList<RouteEvent> els, string routeId, out List<CatchUpRuns> summaries)
        {
            var rowOf = new CatchUpRuns[els.Count];
            var all = new List<CatchUpRuns>();
            var byCycle = new Dictionary<string, CatchUpRuns>(StringComparer.Ordinal);
            var tables = new List<KeyValuePair<RouteRunTable, CatchUpRuns>>();
            CatchUpRuns open = null;
            for (int i = 0; i < els.Count; i++)
            {
                RouteEvent a = els[i];
                if (a == null || !string.Equals(a.RouteId, routeId, StringComparison.Ordinal))
                    continue;
                bool sent = a.Type == RouteEventType.RouteDispatched;
                if (a.RunTable != null || sent)
                {
                    if (double.IsNaN(a.CatchUpUT) || a.RouteSendOnce)
                        open = null;
                    else if (open == null || open.CatchUpUT != a.CatchUpUT)
                        all.Add(open = new CatchUpRuns(a.CatchUpUT));
                    if (open != null)
                    {
                        open.RunCount += a.RunTable != null ? a.RunTable.RunCount : 1;
                        open.LastRunIndex = i;
                    }
                    if (open != null)
                        NoteCycles(open, a);
                    if (a.RunTable != null)
                        tables.Add(new KeyValuePair<RouteRunTable, CatchUpRuns>(a.RunTable, open));
                    if (sent && !string.IsNullOrEmpty(a.RouteCycleId))
                        byCycle[a.RouteCycleId] = open;
                    rowOf[i] = open;
                }
                else if (RouteRunTable.IsRunRow(a))
                {
                    if (!string.IsNullOrEmpty(a.RouteCycleId)
                        && (byCycle.TryGetValue(a.RouteCycleId, out CatchUpRuns run)
                            || TryFindInTables(tables, a.RouteCycleId, out run)))
                        rowOf[i] = run;
                }
                else if (a.Type == RouteEventType.RouteHeld)
                {
                    if (open != null && open.CatchUpUT == a.CatchUpUT)
                        rowOf[i] = open;
                }
                else
                {
                    open = null;
                }
            }
            for (int i = 0; i < rowOf.Length; i++)
            {
                if (rowOf[i] != null && rowOf[i].RunCount <= MaxListedCatchUpRuns)
                    rowOf[i] = null;
            }
            all.RemoveAll(c => c.RunCount <= MaxListedCatchUpRuns);
            summaries = all;
            return rowOf;
        }

        // The catch-up of a run whose Sent row is folded into a table.
        private static bool TryFindInTables(
            List<KeyValuePair<RouteRunTable, CatchUpRuns>> tables, string cycleId, out CatchUpRuns runs)
        {
            for (int i = tables.Count - 1; i >= 0; i--)
            {
                if (tables[i].Key.RowsForCycle(cycleId) == null)
                    continue;
                runs = tables[i].Value;
                return true;
            }
            runs = null;
            return false;
        }

        private static void NoteCycles(CatchUpRuns runs, RouteEvent sentOrTable)
        {
            RouteRunTable table = sentOrTable.RunTable;
            if (table == null)
            {
                if (RouteRunTable.TryParseCycle(sentOrTable.RouteCycleId, out long cycle))
                    runs.NoteCycles(cycle, cycle);
                else
                    runs.CyclesUnknown = true;
                return;
            }
            // Every run of a table has its Sent row, and the rows of one run after its holds share
            // its cycle: the last row's.
            int lastRow = table.RowsPerRun - 1;
            runs.NoteCycles(table.CycleOf(0, lastRow), table.CycleOf(table.RunCount - 1, lastRow));
        }

        // One catch-up's totals while the rows are read.
        private sealed class CatchUpRuns
        {
            internal readonly double CatchUpUT;
            internal readonly List<StopTotal> Stops = new List<StopTotal>();
            internal readonly Cargo Cost = new Cargo();
            internal readonly Cargo ExtraFuel = new Cargo();
            internal int RunCount;
            // The log index of the last run's Sent row (or of the last folded table).
            internal int LastRunIndex = -1;

            internal int FirstRun;
            internal int LastRun;
            internal double LastSentUT = double.NaN;
            internal int LastSentOrder;
            // A Sent row whose cycle id is no number: the held runs cannot be counted.
            internal bool CyclesUnknown;
            private long firstCycle = -1;
            private long lastCycle = -1;

            internal CatchUpRuns(double catchUpUT)
            {
                CatchUpUT = catchUpUT;
            }

            internal bool HasRuns => FirstRun != 0;

            /// <summary>
            /// The held runs between the catch-up's first and last run. A held run writes a row only
            /// when its hold or reason is new, but it uses up a cycle number like a flown one, so the
            /// numbers no run of the catch-up has are the held ones. 0 when they are not known.
            /// </summary>
            internal long HeldRuns => CyclesUnknown ? 0 : lastCycle - firstCycle + 1 - RunCount;

            internal void NoteRuns(int firstOrdinal, int runs)
            {
                if (FirstRun == 0)
                    FirstRun = firstOrdinal;
                LastRun = Math.Max(LastRun, firstOrdinal + runs - 1);
            }

            internal void NoteCycles(long first, long last)
            {
                if (firstCycle < 0)
                    firstCycle = first;
                lastCycle = last;
            }

            /// <summary>Adds <paramref name="count"/> rows like <paramref name="a"/>, the last at
            /// <paramref name="lastUT"/>.</summary>
            internal void Add(RouteEvent a, int count, double lastUT, ref int order)
            {
                switch (a.Type)
                {
                    case RouteEventType.RouteDispatched:
                        LastSentUT = lastUT;
                        LastSentOrder = order++;
                        break;
                    case RouteEventType.RouteCargoDebited:
                        // The same rule as SentCostSuffix: a legacy row without a pid took nothing.
                        if (a.RouteOriginVesselPid != 0u)
                            Cost.Add(a.RouteResourceManifest, null, a.RouteInventoryManifest, count);
                        break;
                    case RouteEventType.RouteFuelDebited:
                        ExtraFuel.Add(a.RouteResourceManifest, null, null, count);
                        break;
                    case RouteEventType.RouteCargoPickedUp:
                    case RouteEventType.RouteCargoDelivered:
                    {
                        StopTotal stop = StopOf(a);
                        stop.Cargo.Add(a.RouteResourceManifest, a.RouteRequestedResourceManifest,
                            a.RouteInventoryManifest, count);
                        stop.LastUT = lastUT;
                        stop.LastRow = a;
                        stop.Order = order++;
                        break;
                    }
                }
            }

            private StopTotal StopOf(RouteEvent a)
            {
                for (int i = 0; i < Stops.Count; i++)
                {
                    RouteEvent of = Stops[i].LastRow;
                    if (of.Type == a.Type && of.RouteStopIndex == a.RouteStopIndex
                        && of.RouteOriginVesselPid == a.RouteOriginVesselPid)
                        return Stops[i];
                }
                var stop = new StopTotal { LastRow = a };
                Stops.Add(stop);
                return stop;
            }
        }

        // One catch-up's summary rows: one per stop, the holds and the cost on the first.
        private static void AddSummaryRows(CatchUpRuns runs,
            List<KeyValuePair<int, StructureStep>> rows, ref int order,
            string originPlace, string originVessel,
            Func<int, string> stopPlace, Func<int, string> stopVessel, Func<uint, string> vesselByPid)
        {
            string prefix = "Runs " + runs.FirstRun.ToString(IC) + " to " + runs.LastRun.ToString(IC) + ": ";
            string suffix = HeldText(runs.HeldRuns);
            string costText = runs.Cost.Describe(showAsked: false);
            string fuelText = runs.ExtraFuel.Describe(showAsked: false);
            if (costText != null || fuelText != null)
                suffix += " (" + (costText != null ? "cost " + costText : "")
                    + (costText != null && fuelText != null ? ", " : "")
                    + (fuelText != null ? "extra fuel " + fuelText : "") + ")";
            List<StopTotal> stops = runs.Stops;
            if (stops.Count == 0)
            {
                rows.Add(new KeyValuePair<int, StructureStep>(runs.LastSentOrder, Row(runs.LastSentUT,
                    StructureStepKind.Launch, prefix + "Sent" + suffix, Or(originPlace), Or(originVessel))));
                return;
            }
            stops.Sort((x, y) =>
            {
                int byUt = x.LastUT.CompareTo(y.LastUT);
                return byUt != 0 ? byUt : x.Order.CompareTo(y.Order);
            });
            for (int i = 0; i < stops.Count; i++)
            {
                StopTotal stop = stops[i];
                RouteEvent a = stop.LastRow;
                bool pickup = a.Type == RouteEventType.RouteCargoPickedUp;
                string label = prefix + (pickup ? "Picked up " : "Delivered ")
                    + (stop.Cargo.Describe(showAsked: !pickup) ?? "nothing")
                    + (pickup && stop.Cargo.IsShort ? " (the source was short)" : "")
                    + (i == 0 ? suffix : "");
                string vessel = pickup ? PickupVessel(a, stopVessel, vesselByPid)
                    : stopVessel != null ? stopVessel(a.RouteStopIndex) : null;
                rows.Add(new KeyValuePair<int, StructureStep>(stop.Order, Row(stop.LastUT,
                    StructureStepKind.Dock, label,
                    Or(stopPlace != null ? stopPlace(a.RouteStopIndex) : null), Or(vessel))));
            }
        }

        private static string HeldText(long heldRuns)
        {
            return heldRuns <= 0 ? ""
                : heldRuns == 1 ? ", held once"
                : ", held " + heldRuns.ToString("N0", IC) + " times";
        }

        private sealed class StopTotal
        {
            internal readonly Cargo Cargo = new Cargo();
            internal RouteEvent LastRow;
            internal double LastUT;
            internal int Order;
        }

        // Summed cargo: what moved, what was asked for, and stored parts.
        private sealed class Cargo
        {
            private static readonly CultureInfo NumberCulture = CultureInfo.InvariantCulture;

            private readonly SortedDictionary<string, double> moved =
                new SortedDictionary<string, double>(StringComparer.Ordinal);
            private readonly Dictionary<string, double> asked = new Dictionary<string, double>(StringComparer.Ordinal);
            private long parts;

            internal bool IsShort { get; private set; }

            internal void Add(IReadOnlyDictionary<string, double> actual,
                IReadOnlyDictionary<string, double> requested, List<InventoryPayloadItem> inventory, int count)
            {
                bool shortRow = requested != null && requested.Count > 0;
                IsShort |= shortRow;
                Sum(moved, actual, count);
                // A full fill stores no requested amounts: it asked for what it moved.
                if (!shortRow)
                {
                    Sum(asked, actual, count);
                }
                else
                {
                    Sum(asked, requested, count);
                    foreach (string key in requested.Keys)
                        if (!moved.ContainsKey(key))
                            moved[key] = 0.0;
                    if (actual != null)
                        foreach (KeyValuePair<string, double> kv in actual)
                            if (!requested.ContainsKey(kv.Key))
                                asked[kv.Key] = (asked.TryGetValue(kv.Key, out double had) ? had : 0.0) + kv.Value * count;
                }
                parts += (long)InventoryPayloadItem.CountUnits(inventory) * count;
            }

            private static void Sum(IDictionary<string, double> into, IReadOnlyDictionary<string, double> from, int count)
            {
                if (from == null)
                    return;
                foreach (KeyValuePair<string, double> kv in from)
                    into[kv.Key] = (into.TryGetValue(kv.Key, out double had) ? had : 0.0) + kv.Value * count;
            }

            /// <summary>"19,200.0 LiquidFuel, 48 stored parts", with "a of b" for a resource that
            /// fell short when <paramref name="showAsked"/>; null when nothing moved.</summary>
            internal string Describe(bool showAsked)
            {
                var text = new List<string>();
                foreach (KeyValuePair<string, double> kv in moved)
                {
                    bool fellShort = showAsked && asked.TryGetValue(kv.Key, out double want)
                        && want.ToString("N1", NumberCulture) != kv.Value.ToString("N1", NumberCulture) && want > kv.Value;
                    if (kv.Value <= 0.0 && !fellShort)
                        continue;
                    text.Add(kv.Value.ToString("N1", NumberCulture)
                        + (fellShort ? " of " + asked[kv.Key].ToString("N1", NumberCulture) : "") + " " + kv.Key);
                }
                if (parts > 0)
                    text.Add(parts.ToString("N0", NumberCulture) + (parts == 1 ? " stored part" : " stored parts"));
                return text.Count == 0 ? null : string.Join(", ", text.ToArray());
            }
        }
    }
}
