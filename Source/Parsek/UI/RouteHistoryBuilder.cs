using System;
using System.Collections.Generic;
using System.Globalization;
using Parsek.Logistics;

namespace Parsek
{
    /// <summary>
    /// The rows of a supply route's Route History window: one row per route event,
    /// in time order, drawn by the Mission Log's table (<see cref="StructureListWindowUI"/>
    /// in its route mode) under the same Time | Event | Location | Vessel columns.
    /// <list type="bullet">
    ///   <item>RouteDispatched: "Run N: Sent", or "Run N: Sent once" for a run armed by Send
    ///   (the row's <c>RouteSendOnce</c> stamp), followed by the cargo the launch took from
    ///   its origin vessel when it took any (", cost 257.8 LiquidFuel, 315.1 Oxidizer"), read from the run's own
    ///   RouteCargoDebited row (same RouteCycleId). Location and Vessel name the origin.</item>
    ///   <item>RouteCargoPickedUp: "Run N: Picked up ..." at an intermediate stop, located
    ///   at that stop and its vessel (the row's endpoint pid first).</item>
    ///   <item>RouteCargoDelivered: "Run N: Delivered ..." (with "of" amounts when the run
    ///   fell short), the row that finishes a run, located at its stop.</item>
    ///   <item>RouteHeld: "Held: origin is short 108.8 LiquidFuel" - the hold's reason as
    ///   the Logistics window words it, without its live-route advice, and with no run
    ///   number (a held run is not a run). One row per hold episode and reason. Located at
    ///   the origin for an origin-cargo hold, at the named pickup source's vessel
    ///   for a source hold, "-" otherwise.</item>
    ///   <item>RoutePaused / RouteResumed / RouteEndpointLost: state rows ("Paused",
    ///   "Paused after the run", "Activated", "Stopped: destination lost", ...).</item>
    ///   <item>RouteDepotConfigurationUpdated: "Depot configuration updated: +2 parts, -0 parts;
    ///   LiquidFuel +360, Oxidizer +440; inventory +2 slots" - an Add docked modules press that
    ///   changed the parts the route's endpoints use; located "-" (it spans every endpoint).</item>
    ///   <item>RouteTrimmed: "Trimmed: now runs from Depot B to Depot A", the start and end
    ///   named at the trim (<see cref="TrimmedLabel"/>).</item>
    /// </list>
    /// Cargo reads amount first everywhere ("150.0 LiquidFuel, 40.0 Oxidizer"), as the Sent
    /// cost and a short delivery do. Stored parts in a held reason are named by
    /// <c>partTitle</c> (the part's title; the raw name when it does not resolve).
    /// <para><b>A warp catch-up of more than three runs</b> (<see cref="RouteEvent.CatchUpUT"/>,
    /// owner ruling R8, 2026-12-16) shows one row per stop with the totals, at its last run there:
    /// "Runs 13 to 60: Delivered 19,200.0 LiquidFuel, held 4 times (cost 9,600.0 Ore)". The holds
    /// are the runs held between its first and last run; a hold before its first or after its last run keeps
    /// its row. The holds and the cost stand on its first summary row only. Runs flown at 1x, runs
    /// sent by Send once and catch-ups of up to three runs keep a row per event.</para>
    /// N is the run's position in dispatch order (a run's first row assigns it). The input
    /// is the route event log's stored rows (<see cref="Logistics.RouteEventLog.StoredRows"/>;
    /// the expanded <c>Events</c> give the same rows), so a run a
    /// rewind retired is simply absent, its debit with it. Debit rows (origin cargo)
    /// are not shown as rows: their cost is folded into the run's Sent row, and a
    /// debit with no Sent row of its own adds nothing. Pure: names come through the resolvers.
    /// </summary>
    internal static partial class RouteHistoryBuilder
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>The window's empty-state line.</summary>
        internal const string EmptyText = "No runs yet.";

        /// <summary>
        /// Builds the rows for <paramref name="routeId"/> from <paramref name="els"/>.
        /// <paramref name="originPlace"/> / <paramref name="originVessel"/> label the Sent
        /// rows ("KSC" / "-" for a Space Center launch); <paramref name="stopPlace"/> and
        /// <paramref name="stopVessel"/> name a stop by index; <paramref name="vesselByPid"/>
        /// names a pickup endpoint by its recorded pid (null when it no longer resolves).
        /// </summary>
        internal static List<StructureStep> Build(
            IReadOnlyList<RouteEvent> els, string routeId,
            string originPlace, string originVessel,
            Func<int, string> stopPlace, Func<int, string> stopVessel,
            Func<uint, string> vesselByPid, Func<string, string> partTitle = null,
            Func<string, string> routeName = null)
        {
            var rows = new List<KeyValuePair<int, StructureStep>>();
            if (els == null || string.IsNullOrEmpty(routeId))
                return new List<StructureStep>();

            // What the origin paid over the run (one debit row per stop it paid at), keyed by
            // RouteCycleId, folded into the run's Sent row below.
            var debitByRun = new Dictionary<string, RouteEvent>(StringComparer.Ordinal);
            var fuelByRun = new Dictionary<string, RouteEvent>(StringComparer.Ordinal);
            for (int i = 0; i < els.Count; i++)
            {
                RouteEvent d = els[i];
                if (d != null && d.Type == RouteEventType.RouteCargoDebited
                    && !string.IsNullOrEmpty(d.RouteCycleId)
                    && string.Equals(d.RouteId, routeId, StringComparison.Ordinal))
                    debitByRun[d.RouteCycleId] = debitByRun.TryGetValue(d.RouteCycleId, out RouteEvent paid)
                        ? SumDebits(paid, d) : d;
                else if (d != null && d.Type == RouteEventType.RouteFuelDebited
                    && !string.IsNullOrEmpty(d.RouteCycleId)
                    && string.Equals(d.RouteId, routeId, StringComparison.Ordinal))
                    fuelByRun[d.RouteCycleId] = d;
            }

            CatchUpRuns[] catchUps = FindSummarizedCatchUps(els, routeId, out List<CatchUpRuns> summaries);
            var runOrdinal = new RunOrdinals();
            int order = 0;
            for (int i = 0; i < els.Count; i++)
            {
                RouteEvent a = els[i];
                if (a == null || !string.Equals(a.RouteId, routeId, StringComparison.Ordinal))
                    continue;
                CatchUpRuns catchUp = catchUps[i];
                if (catchUp != null && !(a.Type == RouteEventType.RouteHeld && i > catchUp.LastRunIndex))
                {
                    if (a.RunTable == null)
                    {
                        catchUp.Add(a, 1, a.HistoryUT, ref order);
                        if (a.Type == RouteEventType.RouteDispatched)
                            catchUp.NoteRuns(runOrdinal.Of(a.RouteCycleId), 1);
                        continue;
                    }
                    RouteRunTable table = a.RunTable;
                    bool opensCatchUp = !catchUp.HasRuns;
                    catchUp.NoteRuns(runOrdinal.AddFolded(table.RunCount), table.RunCount);
                    bool sent = false;
                    for (int t = 0; t < table.RowsPerRun; t++)
                    {
                        RouteEvent first = table.Template[t];
                        sent |= first.Type == RouteEventType.RouteDispatched;
                        if (first.Type == RouteEventType.RouteHeld && opensCatchUp && !sent)
                        {
                            // A hold before the catch-up's first run is not between its runs.
                            rows.Add(new KeyValuePair<int, StructureStep>(order++, HeldRow(table.RowAt(t),
                                originPlace, originVessel, vesselByPid, partTitle, routeName)));
                        }
                        catchUp.Add(first, table.RunCount, table.InstantOf(table.RunCount - 1, t), ref order);
                    }
                    continue;
                }
                StructureStep step;
                switch (a.Type)
                {
                    case RouteEventType.RouteDispatched:
                    {
                        RouteEvent debit = null, fuel = null;
                        if (!string.IsNullOrEmpty(a.RouteCycleId))
                        {
                            debitByRun.TryGetValue(a.RouteCycleId, out debit);
                            fuelByRun.TryGetValue(a.RouteCycleId, out fuel);
                        }
                        step = Row(a.HistoryUT, StructureStepKind.Launch,
                            RunPrefix(runOrdinal, a.RouteCycleId) + (a.RouteSendOnce ? "Sent once" : "Sent")
                                + SentCostSuffix(debit) + ExtraFuelSuffix(fuel),
                            Or(originPlace), Or(originVessel));
                        break;
                    }
                    case RouteEventType.RouteCargoPickedUp:
                    {
                        string vessel = PickupVessel(a, stopVessel, vesselByPid);
                        step = Row(a.HistoryUT, StructureStepKind.Dock,
                            RunPrefix(runOrdinal, a.RouteCycleId) + "Picked up "
                                + Amounts(null, a.RouteResourceManifest, a.RouteInventoryManifest)
                                + (a.RouteRequestedResourceManifest != null
                                   && a.RouteRequestedResourceManifest.Count > 0
                                    ? " (the source was short)" : ""),
                            Or(stopPlace != null ? stopPlace(a.RouteStopIndex) : null), Or(vessel));
                        break;
                    }
                    case RouteEventType.RouteCargoDelivered:
                        step = Row(a.HistoryUT, StructureStepKind.Dock,
                            RunPrefix(runOrdinal, a.RouteCycleId) + "Delivered "
                                + Amounts(a.RouteRequestedResourceManifest, a.RouteResourceManifest,
                                    a.RouteInventoryManifest),
                            Or(stopPlace != null ? stopPlace(a.RouteStopIndex) : null),
                            Or(stopVessel != null ? stopVessel(a.RouteStopIndex) : null));
                        break;
                    case RouteEventType.RouteHeld:
                        step = HeldRow(a, originPlace, originVessel, vesselByPid, partTitle, routeName);
                        break;
                    case RouteEventType.RoutePaused:
                        step = Row(a.HistoryUT, StructureStepKind.Terminal, PausedLabel(a.RouteEndpointReason),
                            StructureLocationFormatter.Missing, StructureLocationFormatter.Missing);
                        break;
                    case RouteEventType.RouteResumed:
                        step = Row(a.HistoryUT, StructureStepKind.Terminal, ResumedLabel(a.RouteEndpointReason),
                            StructureLocationFormatter.Missing, StructureLocationFormatter.Missing);
                        break;
                    case RouteEventType.RouteDepotConfigurationUpdated:
                        step = Row(a.HistoryUT, StructureStepKind.Terminal,
                            RouteDepotConfigurationChange.FormatHistoryRow(
                                a.RouteDepotPartsAdded, a.RouteDepotPartsRemoved, a.RouteDepotCapacityDelta,
                                a.RouteDepotInventorySlotDelta, a.RouteDepotInventoryVolumeDelta),
                            StructureLocationFormatter.Missing, StructureLocationFormatter.Missing);
                        break;
                    case RouteEventType.RouteEndpointLost:
                        step = Row(a.HistoryUT, StructureStepKind.Terminal,
                            a.RouteEndpointReason != null
                                && a.RouteEndpointReason.StartsWith("origin-", StringComparison.Ordinal)
                                ? "Stopped: origin lost" : "Stopped: destination lost",
                            StructureLocationFormatter.Missing, StructureLocationFormatter.Missing);
                        break;
                    case RouteEventType.RouteTrimmed:
                        step = Row(a.HistoryUT, StructureStepKind.Terminal, TrimmedLabel(a.RouteTrimFrom, a.RouteTrimTo),
                            StructureLocationFormatter.Missing, StructureLocationFormatter.Missing);
                        break;
                    default:
                        continue;
                }
                rows.Add(new KeyValuePair<int, StructureStep>(order++, step));
            }

            foreach (CatchUpRuns catchUp in summaries)
                AddSummaryRows(catchUp, rows, ref order, originPlace, originVessel, stopPlace, stopVessel, vesselByPid);

            // Time order; log order breaks ties (a run's Sent before its first cargo row).
            rows.Sort((x, y) =>
            {
                int byUt = x.Value.UT.CompareTo(y.Value.UT);
                return byUt != 0 ? byUt : x.Key.CompareTo(y.Key);
            });
            var result = new List<StructureStep>(rows.Count);
            for (int i = 0; i < rows.Count; i++)
                result.Add(rows[i].Value);
            return result;
        }

        // Two debits of one run as one row, for the cost text only.
        private static RouteEvent SumDebits(RouteEvent a, RouteEvent b)
        {
            var sum = new RouteEvent
            {
                Type = a.Type,
                RouteOriginVesselPid = a.RouteOriginVesselPid != 0u ? a.RouteOriginVesselPid : b.RouteOriginVesselPid,
                RouteResourceManifest = new Dictionary<string, double>(StringComparer.Ordinal),
                RouteInventoryManifest = new List<InventoryPayloadItem>(),
            };
            foreach (RouteEvent e in new[] { a, b })
            {
                if (e.RouteOriginVesselPid == 0u)
                    continue;
                if (e.RouteResourceManifest != null)
                    foreach (KeyValuePair<string, double> kv in e.RouteResourceManifest)
                    {
                        sum.RouteResourceManifest.TryGetValue(kv.Key, out double before);
                        sum.RouteResourceManifest[kv.Key] = before + kv.Value;
                    }
                if (e.RouteInventoryManifest != null)
                    sum.RouteInventoryManifest.AddRange(e.RouteInventoryManifest);
            }
            return sum;
        }

        /// <summary>
        /// What a run took from its origin vessel, from its RouteCargoDebited rows:
        /// ", cost 257.8 LiquidFuel, 315.1 Oxidizer", or "" when it took nothing. Cargo is
        /// shown only for a debit taken from an origin VESSEL (the row carries its pid): a
        /// legacy row's manifest is one nothing removed, so it is not a cost. A Space Center
        /// launch is free and writes no debit row. Cargo reads amount first, as a short
        /// delivery does ("40.0 of 150.0 LiquidFuel").
        /// </summary>
        internal static string SentCostSuffix(RouteEvent debit)
        {
            if (debit == null || debit.RouteOriginVesselPid == 0u)
                return "";
            string cargo = DebitedCargo(debit.RouteResourceManifest, debit.RouteInventoryManifest);
            return string.IsNullOrEmpty(cargo) ? "" : ", cost " + cargo;
        }

        /// <summary>What a run that circled burned on top of its recorded flight, from its
        /// RouteFuelDebited row: ", extra fuel 1.2 LiquidFuel, 1.5 Oxidizer", or "".</summary>
        internal static string ExtraFuelSuffix(RouteEvent fuel)
        {
            string burned = fuel == null ? null : DebitedCargo(fuel.RouteResourceManifest, null);
            return string.IsNullOrEmpty(burned) ? "" : ", extra fuel " + burned;
        }

        // The cargo a run took from its origin vessel; null when it took nothing.
        private static string DebitedCargo(
            IReadOnlyDictionary<string, double> resources, List<InventoryPayloadItem> inventory)
        {
            var taken = new List<string>();
            if (resources != null)
            {
                foreach (KeyValuePair<string, double> kv in resources)
                {
                    if (kv.Value > 0.0)
                        taken.Add(kv.Value.ToString("F1", IC) + " " + kv.Key);
                }
            }
            int parts = InventoryPayloadItem.CountUnits(inventory);
            if (parts > 0)
                taken.Add(parts.ToString(IC) + (parts == 1 ? " stored part" : " stored parts"));
            return taken.Count == 0 ? null : string.Join(", ", taken.ToArray());
        }

        /// <summary>
        /// Where a held row is located. An origin-cargo hold sits at the origin
        /// (<paramref name="originPlace"/> / <paramref name="originVessel"/>); a pickup-source
        /// hold ("source:" / "source-reserved:" / "source-kept:" tokens carry the source's pid and name) names
        /// that vessel, live name first; every other hold (destination full, endpoint lost,
        /// a linked-route wait, unavailable flights) has no single place, so "-".
        /// </summary>
        internal static void HeldPlace(RouteEvent held, string originPlace, string originVessel,
            Func<uint, string> vesselByPid, out string place, out string vessel)
        {
            place = StructureLocationFormatter.Missing;
            vessel = StructureLocationFormatter.Missing;
            if (held == null)
                return;
            bool originKind = held.RouteHoldKind == RouteDispatchEvaluator.EligibilityFailureKind.OriginLacksCargo;
            if (!originKind)
                return;
            string token = held.RouteEndpointReason ?? "";
            if (token.StartsWith("origin-lacks-", StringComparison.Ordinal))
                token = token.Substring("origin-lacks-".Length);
            string sourceBody = token.StartsWith("source:", StringComparison.Ordinal)
                ? token.Substring("source:".Length)
                : token.StartsWith("source-reserved:", StringComparison.Ordinal)
                    ? token.Substring("source-reserved:".Length)
                    : RouteKeptCargo.IsToken(token) ? token.Substring(RouteKeptCargo.TokenPrefix.Length) : null;
            if (sourceBody != null)
            {
                string[] parts = sourceBody.Split(new[] { ':' }, 3);
                string live = null;
                if (parts.Length > 0 && vesselByPid != null
                    && uint.TryParse(parts[0], NumberStyles.Integer, IC, out uint pid) && pid != 0u)
                    live = vesselByPid(pid);
                vessel = Or(live ?? (parts.Length > 1 ? parts[1] : null));
                return;
            }
            if (token.StartsWith("pickup-source-unresolved:", StringComparison.Ordinal))
                return;
            place = Or(originPlace);
            vessel = Or(originVessel);
        }

        /// <summary>
        /// A held row's detail as the reason sentence wants it. A linked-route wait stores
        /// the partner route's ID (stable across a rename); the sentence names the partner's
        /// current name through <paramref name="routeName"/>, or "the linked route" when it
        /// no longer resolves. Every other detail passes through.
        /// </summary>
        internal static string HeldDetailForDisplay(RouteEvent held, Func<string, string> routeName)
        {
            if (held == null)
                return null;
            string detail = held.RouteEndpointReason;
            if (held.RouteHoldKind != RouteDispatchEvaluator.EligibilityFailureKind.WaitingForPartner
                || detail == null
                || !detail.StartsWith(RouteOrchestrator.HeldPartnerDetailPrefix, StringComparison.Ordinal))
                return detail;
            string id = detail.Substring(RouteOrchestrator.HeldPartnerDetailPrefix.Length);
            string name = routeName != null && id.Length > 0 ? routeName(id) : null;
            return RouteOrchestrator.HeldPartnerDetailPrefix + (name ?? "");
        }

        /// <summary>The state row label of a RoutePaused reason.</summary>
        internal static string PausedLabel(string reason)
        {
            switch (reason)
            {
                case "delivered-then-paused":
                case "delivered-partial-then-paused":
                case RouteOrchestrator.DeliveredReplayThenPausedReason:
                    return "Paused after the run";
                case "blocked-then-paused":
                    return "Paused after a held run";
                case "AutoPause:MissingSourceRecording":
                    return "Stopped: flight missing";
                case "AutoPause:SourceChanged":
                    return "Stopped: flight changed";
                default:
                    return "Paused";
            }
        }

        /// <summary>
        /// The row label of a trim: <c>Trimmed: now runs from &lt;from&gt; to &lt;to&gt;</c>, the
        /// names the trim stored; <c>Trimmed</c> alone when it stored neither.
        /// </summary>
        internal static string TrimmedLabel(string from, string to)
        {
            bool hasFrom = !string.IsNullOrEmpty(from);
            bool hasTo = !string.IsNullOrEmpty(to);
            if (!hasFrom && !hasTo)
                return "Trimmed";
            return "Trimmed: now runs from " + (hasFrom ? from : StructureLocationFormatter.Missing)
                + " to " + (hasTo ? to : StructureLocationFormatter.Missing);
        }

        /// <summary>The state row label of a RouteResumed reason.</summary>
        internal static string ResumedLabel(string reason)
        {
            return string.IsNullOrEmpty(reason) || reason == "player-activate" ? "Activated" : "Resumed";
        }

        /// <summary>
        /// One Time cell per row: every row its own exact date (a route's runs are days to
        /// years apart, so the Mission Log's elapsed "T+" from the first row would read as
        /// noise). A row with no time reads the missing-value text.
        /// </summary>
        internal static string[] FormatRowTimes(List<StructureStep> steps, Func<double, string> dateFormatter)
        {
            if (steps == null) return new string[0];
            var cells = new string[steps.Count];
            for (int i = 0; i < steps.Count; i++)
            {
                double ut = steps[i].UT;
                cells[i] = double.IsNaN(ut) || double.IsInfinity(ut)
                    ? StructureLocationFormatter.Missing
                    : ReservationExplanation.FormatDate(ut, dateFormatter);
            }
            return cells;
        }

        private static string PickupVessel(
            RouteEvent a, Func<int, string> stopVessel, Func<uint, string> vesselByPid)
        {
            return (a.RouteOriginVesselPid != 0u && vesselByPid != null
                    ? vesselByPid(a.RouteOriginVesselPid) : null)
                ?? (stopVessel != null ? stopVessel(a.RouteStopIndex) : null);
        }

        private static StructureStep HeldRow(
            RouteEvent a, string originPlace, string originVessel,
            Func<uint, string> vesselByPid, Func<string, string> partTitle, Func<string, string> routeName)
        {
            HeldPlace(a, originPlace, originVessel, vesselByPid, out string heldPlace, out string heldVessel);
            return Row(a.HistoryUT, StructureStepKind.Terminal,
                LogisticsHoldPresentation.FormatHistoryHeldRow(
                    LogisticsHoldPresentation.DescribeHoldForHistory(
                        a.RouteHoldKind, HeldDetailForDisplay(a, routeName),
                        a.RouteHoldShortfall, partTitle)),
                heldPlace, heldVessel);
        }

        // The run numbers of one route's log: a cycle's first row assigns the next number; the
        // runs of a folded table take one each, in order.
        private sealed class RunOrdinals
        {
            private readonly Dictionary<string, int> byCycle = new Dictionary<string, int>(StringComparer.Ordinal);
            private int count;

            internal int Of(string cycleId)
            {
                if (string.IsNullOrEmpty(cycleId))
                    return 0;
                if (!byCycle.TryGetValue(cycleId, out int n))
                    byCycle[cycleId] = n = ++count;
                return n;
            }

            internal int AddFolded(int runs)
            {
                int first = count + 1;
                count += runs;
                return first;
            }
        }

        private static string RunPrefix(RunOrdinals ordinals, string cycleId)
        {
            int n = ordinals.Of(cycleId);
            return n == 0 ? "" : "Run " + n.ToString(IC) + ": ";
        }

        // A delivery that fell short: "40.0 of 150.0 LiquidFuel (110.0 did not fit), 2 stored
        // parts" (the delivered-row wording); otherwise amount first, resources in ordinal
        // order: "150.0 LiquidFuel, 40.0 Oxidizer, 2 stored parts"; "nothing" when nothing
        // moved. (The Logistics table's Delivers column keeps its own "LiquidFuel 150.0".)
        private static string Amounts(
            IReadOnlyDictionary<string, double> requested, IReadOnlyDictionary<string, double> actual,
            List<InventoryPayloadItem> inventory)
        {
            string text;
            if (requested != null && requested.Count > 0)
            {
                text = LogisticsDeliveryPresentation.FormatRealizedDelivery(requested, actual);
                if (text.StartsWith("delivered ", StringComparison.Ordinal))
                    text = text.Substring("delivered ".Length);
            }
            else if (actual != null && actual.Count > 0)
            {
                text = LogisticsDeliveryPresentation.FormatRealizedDelivery(null, actual);
                if (text.StartsWith("delivered ", StringComparison.Ordinal))
                    text = text.Substring("delivered ".Length);
            }
            else
            {
                text = null;
            }
            int parts = InventoryPayloadItem.CountUnits(inventory);
            if (parts > 0)
            {
                string partsText = parts.ToString(IC) + (parts == 1 ? " stored part" : " stored parts");
                text = string.IsNullOrEmpty(text) ? partsText : text + ", " + partsText;
            }
            return string.IsNullOrEmpty(text) ? "nothing" : text;
        }

        private static StructureStep Row(double ut, StructureStepKind kind, string label, string location, string vessel)
        {
            return new StructureStep
            {
                UT = ut,
                Kind = kind,
                Label = label,
                Location = location,
                VesselName = vessel,
            };
        }

        private static string Or(string text)
        {
            return string.IsNullOrEmpty(text) ? StructureLocationFormatter.Missing : text;
        }
    }
}
