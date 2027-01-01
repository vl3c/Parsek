using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Logistics
{
    /// <summary>
    /// The route-owned event log (todo LOGISTICS-WITHOUT-MONEY phase 2): every
    /// <see cref="RouteEvent"/> the supply-route scheduler writes, in write order. Supply
    /// routes are a real-time system that only delivers resources, so their events never
    /// enter the game-actions ledger (owner ruling 2026-10-21); the ledger holds committed
    /// history only.
    ///
    /// <para><b>Persistence.</b> Written by <see cref="RouteStore.SaveRoutesTo"/> as the
    /// sparse <c>ROUTE_EVENT_LOG</c> child of the PARSEK scenario node, beside the routes,
    /// and read back by <see cref="RouteStore.LoadRoutesFrom"/> on a cold load, so a save
    /// restores exactly the log it was written with.</para>
    ///
    /// <para><b>In-session loads.</b> Like the route store, the log stays in memory across
    /// an in-session load; every load back in time retires the events after its cutoff
    /// (<see cref="RetireFutureRouteActionsAtRewind"/>: the go-back rewind, the in-session
    /// load reconcile) or restores the Re-Fly bundle's capture retired at its cutoff
    /// (<see cref="ReplaceAll"/>), and the live clock decides those cycles again. A
    /// player-setting row (a depot configuration update) is kept by every retire, as the
    /// in-memory route keeps the setting it records
    /// (<see cref="RouteEventRetire.IsPlayerSettingRow"/>).</para>
    ///
    /// <para>Readers take <see cref="Events"/> directly: no event is ever tombstoned or
    /// superseded, so there is no effective view to compute.</para>
    ///
    /// <para><b>The per-route index.</b> The log also keeps each route's rows, and each
    /// (route, cycle) pair's rows, in log order (<see cref="StoredRowsForRoute"/>,
    /// <see cref="RowsForCycle"/>), so the per-cycle replay guards a route tick runs read
    /// a handful of rows instead of the whole career's log (todo ROUTE-TICK-EVENT-LOG-SCANS).
    /// This class is the only writer of the list, and every mutator keeps the index in
    /// step: an append extends it, and every other change (replace, rewind retire, window
    /// removal, removal, load, reset) rebuilds it from the list. A reader that filters a
    /// full scan by route (and cycle) gets the same rows in the same order from the
    /// index. Route events are never edited after they are logged (their route id and
    /// cycle id are the index keys).</para>
    ///
    /// <para><b>Folded runs.</b> The runs of a warp catch-up that moved the same cargo are stored
    /// as one <see cref="RouteRunTable"/> row (<see cref="FoldFinishedRun"/>), so the log and the
    /// save grow with catch-ups, not with runs. <see cref="Events"/> and <see cref="RowsForCycle"/>
    /// give every reader the rows a table stands for; the few readers that know tables read
    /// <see cref="StoredRows"/> and <see cref="StoredRowsForRoute"/>. A load back in time cuts a table at
    /// its cutoff.</para>
    /// </summary>
    internal static class RouteEventLog
    {
        internal const string Tag = "RouteEventLog";
        internal const string NodeName = "ROUTE_EVENT_LOG";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private static readonly List<RouteEvent> events = new List<RouteEvent>();

        // The stored tables, per route in log order; empty on a log with no folded run.
        private static readonly Dictionary<string, List<RouteRunTable>> tablesByRoute =
            new Dictionary<string, List<RouteRunTable>>(StringComparer.Ordinal);

        // The expanded view of the log and the StateVersion it was built at.
        private static IReadOnlyList<RouteEvent> eventsView;
        private static int eventsViewVersion;

        /// <summary>
        /// Every event, in write order, with every folded run given back as its own rows. Take it
        /// again after the log changes. A reader that runs at a UI or tick rate over the whole log
        /// reads <see cref="StoredRows"/>.
        /// </summary>
        internal static IReadOnlyList<RouteEvent> Events
        {
            get
            {
                if (tablesByRoute.Count == 0)
                    return events;
                if (eventsView == null || eventsViewVersion != StateVersion)
                {
                    eventsView = RouteEventRows.Of(events);
                    eventsViewVersion = StateVersion;
                }
                return eventsView;
            }
        }

        /// <summary>
        /// The log as it is stored: ordinary rows, and one <see cref="RouteEventType.RouteRunTable"/>
        /// row per folded stretch of a catch-up. For readers that handle a table themselves or look
        /// only for row types a table never holds (pauses, resumes, trims).
        /// </summary>
        internal static IReadOnlyList<RouteEvent> StoredRows => events;

        /// <summary>Bumped on every change; caches keyed on the log read it.</summary>
        internal static int StateVersion { get; private set; }

        // The index, derived from the events list and never saved; kept in step by every
        // mutator below. Each route's rows in log order, and each route's rows per cycle id
        // (non-empty cycle ids only), also in log order.
        private static readonly Dictionary<string, List<RouteEvent>> rowsByRoute =
            new Dictionary<string, List<RouteEvent>>(StringComparer.Ordinal);
        private static readonly Dictionary<string, Dictionary<string, List<RouteEvent>>> rowsByRouteCycle =
            new Dictionary<string, Dictionary<string, List<RouteEvent>>>(StringComparer.Ordinal);

        private static readonly IReadOnlyList<RouteEvent> NoRows = new RouteEvent[0];

        /// <summary>
        /// Test seam: true makes <see cref="StoredRowsForRoute"/> / <see cref="RowsForCycle"/> hand
        /// back the whole log (the full scan every reader ran before the index), so a test can
        /// prove the index changes no decision. The index itself is still maintained.
        /// </summary>
        internal static bool IndexDisabledForTesting;

        private static void IndexAppend(RouteEvent e)
        {
            if (e == null || string.IsNullOrEmpty(e.RouteId))
                return;
            if (e.RunTable != null)
            {
                if (!tablesByRoute.TryGetValue(e.RouteId, out List<RouteRunTable> tables))
                    tablesByRoute[e.RouteId] = tables = new List<RouteRunTable>();
                tables.Add(e.RunTable);
            }
            if (!rowsByRoute.TryGetValue(e.RouteId, out List<RouteEvent> routeRows))
            {
                routeRows = new List<RouteEvent>();
                rowsByRoute[e.RouteId] = routeRows;
            }
            routeRows.Add(e);
            if (string.IsNullOrEmpty(e.RouteCycleId))
                return;
            if (!rowsByRouteCycle.TryGetValue(e.RouteId, out Dictionary<string, List<RouteEvent>> byCycle))
            {
                byCycle = new Dictionary<string, List<RouteEvent>>(StringComparer.Ordinal);
                rowsByRouteCycle[e.RouteId] = byCycle;
            }
            if (!byCycle.TryGetValue(e.RouteCycleId, out List<RouteEvent> cycleRows))
            {
                cycleRows = new List<RouteEvent>();
                byCycle[e.RouteCycleId] = cycleRows;
            }
            cycleRows.Add(e);
        }

        // Every non-append change rebuilds the index from the list, into new lists, so a
        // reader still holding an old one keeps the snapshot it read.
        private static void RebuildIndex()
        {
            rowsByRoute.Clear();
            rowsByRouteCycle.Clear();
            tablesByRoute.Clear();
            for (int i = 0; i < events.Count; i++)
                IndexAppend(events[i]);
        }

        /// <summary>
        /// The rows of <paramref name="routeId"/> as they are stored: exactly the rows a full scan
        /// of <see cref="StoredRows"/> filtered by ordinal route id yields, in log order (the read
        /// of the per-window hold check, which needs only where a run ended). Empty for an unknown
        /// or empty id. The list is live (an append extends it); do not hold it across a change of
        /// the log. <see cref="RouteEventRows.Of"/> gives the rows its tables stand for.
        /// </summary>
        internal static IReadOnlyList<RouteEvent> StoredRowsForRoute(string routeId)
        {
            if (IndexDisabledForTesting)
                return events;
            if (string.IsNullOrEmpty(routeId) || !rowsByRoute.TryGetValue(routeId, out List<RouteEvent> routeRows))
                return NoRows;
            return routeRows;
        }

        /// <summary>
        /// The rows of <paramref name="routeId"/> whose cycle id is <paramref name="cycleId"/>
        /// (ordinal), in log order: exactly what a full scan filtered by both yields. Empty for
        /// an unknown pair or an empty id (every reader refuses an empty cycle id first).
        /// </summary>
        internal static IReadOnlyList<RouteEvent> RowsForCycle(string routeId, string cycleId)
        {
            if (IndexDisabledForTesting)
                return Events;
            if (string.IsNullOrEmpty(routeId) || string.IsNullOrEmpty(cycleId))
                return NoRows;
            List<RouteEvent> ordinary = null;
            if (rowsByRouteCycle.TryGetValue(routeId, out Dictionary<string, List<RouteEvent>> byCycle))
                byCycle.TryGetValue(cycleId, out ordinary);
            if (!tablesByRoute.TryGetValue(routeId, out List<RouteRunTable> tables))
                return ordinary ?? NoRows;
            List<RouteEvent> folded = null;
            int sources = ordinary != null ? 1 : 0;
            for (int i = 0; i < tables.Count; i++)
            {
                List<RouteEvent> rows = tables[i].RowsForCycle(cycleId);
                if (rows == null)
                    continue;
                folded = rows;
                sources++;
            }
            if (sources < 2)
                return ordinary ?? folded ?? NoRows;
            return MergeRowsForCycle(rowsByRoute[routeId], cycleId);
        }

        // A cycle can have rows in more than one place (an ordinary row the fold left out, two
        // tables): one walk over the route's stored rows gives them in log order.
        private static List<RouteEvent> MergeRowsForCycle(List<RouteEvent> routeRows, string cycleId)
        {
            var merged = new List<RouteEvent>();
            for (int i = 0; i < routeRows.Count; i++)
            {
                RouteEvent e = routeRows[i];
                if (e.RunTable != null)
                    merged.AddRange(e.RunTable.RowsForCycle(cycleId) ?? NoRows);
                else if (string.Equals(e.RouteCycleId, cycleId, StringComparison.Ordinal))
                    merged.Add(e);
            }
            return merged;
        }

        /// <summary>
        /// Test check: true when the index holds exactly what a full scan of the list derives
        /// (the same routes and cycles, the same rows by reference, in the same order). On a
        /// difference <paramref name="mismatch"/> names the first one.
        /// </summary>
        internal static bool IndexMatchesFullScanForTesting(out string mismatch)
        {
            mismatch = null;
            var expected = new Dictionary<string, List<RouteEvent>>(StringComparer.Ordinal);
            var expectedCycles = new Dictionary<string, List<RouteEvent>>(StringComparer.Ordinal);
            for (int i = 0; i < events.Count; i++)
            {
                RouteEvent e = events[i];
                if (e == null || string.IsNullOrEmpty(e.RouteId))
                    continue;
                if (!expected.TryGetValue(e.RouteId, out List<RouteEvent> all))
                    expected[e.RouteId] = all = new List<RouteEvent>();
                all.Add(e);
                if (string.IsNullOrEmpty(e.RouteCycleId))
                    continue;
                string key = e.RouteId + "|" + e.RouteCycleId;
                if (!expectedCycles.TryGetValue(key, out List<RouteEvent> cyc))
                    expectedCycles[key] = cyc = new List<RouteEvent>();
                cyc.Add(e);
            }
            if (expected.Count != rowsByRoute.Count)
            {
                mismatch = $"routes: index={rowsByRoute.Count.ToString(IC)} scan={expected.Count.ToString(IC)}";
                return false;
            }
            int indexedCycles = 0;
            foreach (var kv in rowsByRoute)
            {
                if (!expected.TryGetValue(kv.Key, out List<RouteEvent> all))
                {
                    mismatch = "route " + kv.Key + " is indexed but has no row in the log";
                    return false;
                }
                if (!SameRows(kv.Value, all))
                {
                    mismatch = "route " + kv.Key + ": indexed rows differ from the scan";
                    return false;
                }
            }
            foreach (var kv in rowsByRouteCycle)
            {
                if (!expected.ContainsKey(kv.Key))
                {
                    mismatch = "route " + kv.Key + " has indexed cycles but no row in the log";
                    return false;
                }
                foreach (var c in kv.Value)
                {
                    indexedCycles++;
                    if (!expectedCycles.TryGetValue(kv.Key + "|" + c.Key, out List<RouteEvent> cyc)
                        || !SameRows(c.Value, cyc))
                    {
                        mismatch = "route " + kv.Key + " cycle " + c.Key + ": indexed rows differ from the scan";
                        return false;
                    }
                }
            }
            if (indexedCycles != expectedCycles.Count)
            {
                mismatch = $"cycles: index={indexedCycles.ToString(IC)} scan={expectedCycles.Count.ToString(IC)}";
                return false;
            }
            return true;
        }

        private static bool SameRows(List<RouteEvent> a, List<RouteEvent> b)
        {
            if (a.Count != b.Count)
                return false;
            for (int i = 0; i < a.Count; i++)
            {
                if (!ReferenceEquals(a[i], b[i]))
                    return false;
            }
            return true;
        }

        private static void Bump()
        {
            unchecked { StateVersion++; }
        }

        // The run being flown (plan-route-warp-catch-up.md 4.3): every row the route writes
        // while it is set carries the run's instant as RunUT. Set and cleared by the tick's
        // run queue around one window; null outside it.
        private static string runStampRouteId;
        private static double runStampUT = double.NaN;

        /// <summary>
        /// Starts stamping <paramref name="runUT"/> on every row <paramref name="routeId"/>
        /// writes until <see cref="EndRunStamp"/>: the run queue calls the pair around one
        /// window, so the rows of a caught-up run carry its instant while their UT stays the
        /// write time.
        /// </summary>
        internal static void BeginRunStamp(string routeId, double runUT)
        {
            runStampRouteId = routeId;
            runStampUT = runUT;
        }

        /// <summary>The own time of the run <paramref name="routeId"/> flies now, else
        /// <paramref name="otherwiseUT"/>.</summary>
        internal static double RunUTOr(string routeId, double otherwiseUT)
        {
            return runStampRouteId != null && !double.IsNaN(runStampUT)
                && string.Equals(routeId, runStampRouteId, StringComparison.Ordinal) ? runStampUT : otherwiseUT;
        }

        /// <summary>Stops the stamping <see cref="BeginRunStamp"/> started.</summary>
        internal static void EndRunStamp()
        {
            runStampRouteId = null;
            runStampUT = double.NaN;
        }

        // The warp catch-up under way: the UT it began at, NaN when time runs at 1x.
        private static double catchUpUT = double.NaN;

        /// <summary>True while a warp catch-up is under way (<see cref="BeginCatchUp"/>).</summary>
        internal static bool IsCatchUpOpen => !double.IsNaN(catchUpUT);

        /// <summary>
        /// Time began to run faster than 1x (a warp, or a Parsek time jump's backlog): the runs
        /// flown until <see cref="EndCatchUp"/> carry <paramref name="startUT"/> as their
        /// <see cref="RouteEvent.CatchUpUT"/>. No-op while one is open.
        /// </summary>
        internal static void BeginCatchUp(double startUT)
        {
            if (IsCatchUpOpen || double.IsNaN(startUT) || double.IsInfinity(startUT))
                return;
            catchUpUT = startUT;
            ParsekLog.Verbose(Tag, $"Catch-up opened at ut={startUT.ToString("R", IC)}");
        }

        /// <summary>
        /// Time runs at 1x again with nothing owed, or the log was replaced or cut by a load: the
        /// next warp starts a catch-up of its own. No-op while none is open.
        /// </summary>
        internal static void EndCatchUp(string reason)
        {
            if (!IsCatchUpOpen)
                return;
            ParsekLog.Verbose(Tag,
                $"Catch-up closed ({reason ?? "?"}): opened at ut={catchUpUT.ToString("R", IC)} " +
                $"storedRows={events.Count.ToString(IC)}");
            catchUpUT = double.NaN;
        }

        /// <summary>Appends one event. A null event or one with no route id is refused with a Warn.</summary>
        internal static void Add(RouteEvent e)
        {
            if (e == null || string.IsNullOrEmpty(e.RouteId))
            {
                ParsekLog.Warn(Tag,
                    "Add: refused an event with no route id " +
                    $"(type={(e != null ? e.Type.ToString() : "(null)")})");
                return;
            }
            if (runStampRouteId != null && double.IsNaN(e.RunUT)
                && string.Equals(e.RouteId, runStampRouteId, StringComparison.Ordinal))
            {
                e.RunUT = runStampUT;
                if (RouteRunTable.IsRunRow(e) || e.Type == RouteEventType.RouteHeld)
                    e.CatchUpUT = catchUpUT;
            }
            events.Add(e);
            IndexAppend(e);
            Bump();
            ParsekLog.Verbose(Tag,
                $"Added event: type={e.Type} route={RouteIds.Short(e.RouteId)} " +
                $"cycle={e.RouteCycleId ?? "(none)"} ut={e.UT.ToString("R", IC)} total={events.Count.ToString(IC)}" +
                (double.IsNaN(e.RunUT) ? "" : $" runUT={e.RunUT.ToString("R", IC)}"));
        }

        /// <summary>
        /// Called after a window of <paramref name="routeId"/> was flown: when the route's last run
        /// is finished and belongs to a catch-up, it joins the table right before it, or, as the
        /// fourth run in a row that moved the same cargo evenly spaced, starts one together with
        /// the three before it. <paramref name="openCycleId"/> is the cycle the route flies next:
        /// a run whose rows still carry it is under way and is left alone. Returns true when the
        /// log was folded; it then reads the same through <see cref="Events"/>, except that rows of
        /// other routes written between the folded runs come after them.
        /// </summary>
        internal static bool FoldFinishedRun(string routeId, string openCycleId)
        {
            if (string.IsNullOrEmpty(routeId) || !rowsByRoute.TryGetValue(routeId, out List<RouteEvent> rows))
                return false;
            int end = rows.Count;
            if (!RouteRunTable.TryReadLastGroup(rows, end, out int start)
                || double.IsNaN(rows[end - 1].CatchUpUT)
                || string.Equals(rows[end - 1].RouteCycleId, openCycleId, StringComparison.Ordinal))
                return false;

            List<RouteEvent> group = rows.GetRange(start, end - start);
            RouteEvent before = start > 0 ? rows[start - 1] : null;
            if (before?.RunTable != null)
            {
                RouteRunTable longer = before.RunTable.TryAppend(group);
                if (longer == null)
                    return false;
                ReplaceTail(rows, start - 1, longer);
                ParsekLog.VerboseRateLimited(Tag, "run-table-append-" + routeId,
                    $"Run table: route {RouteIds.Short(routeId)} run appended runs={longer.RunCount.ToString(IC)} " +
                    $"storedRows={events.Count.ToString(IC)}", 5.0);
                return true;
            }

            var groups = new List<List<RouteEvent>> { group };
            int first = start;
            while (groups.Count < RouteRunTable.MinRuns)
            {
                if (!RouteRunTable.TryReadLastGroup(rows, first, out int groupStart))
                    return false;
                groups.Insert(0, rows.GetRange(groupStart, first - groupStart));
                first = groupStart;
            }
            RouteRunTable table = RouteRunTable.TryCreate(groups);
            if (table == null)
                return false;
            ReplaceTail(rows, first, table);
            ParsekLog.Verbose(Tag,
                $"Run table: route {RouteIds.Short(routeId)} opened runs={table.RunCount.ToString(IC)} " +
                $"rowsPerRun={table.RowsPerRun.ToString(IC)} period={table.PeriodSeconds.ToString("R", IC)} " +
                $"cycleStep={table.CycleStep.ToString(IC)} storedRows={events.Count.ToString(IC)}");
            return true;
        }

        // Replaces the route's stored rows from position `from` on with one table row, in the
        // list and in the index. The table takes the place of the first row it replaces.
        private static void ReplaceTail(List<RouteEvent> routeRows, int from, RouteRunTable table)
        {
            RouteEvent stored = table.ToStoredRow();
            string routeId = stored.RouteId;
            rowsByRouteCycle.TryGetValue(routeId, out Dictionary<string, List<RouteEvent>> byCycle);
            int at = events.Count - 1;
            for (int i = routeRows.Count - 1; i >= from; i--)
            {
                RouteEvent e = routeRows[i];
                while (!ReferenceEquals(events[at], e))
                    at--;
                if (i == from)
                    events[at] = stored;
                else
                    events.RemoveAt(at);
                at--;
                if (string.IsNullOrEmpty(e.RouteCycleId) || byCycle == null
                    || !byCycle.TryGetValue(e.RouteCycleId, out List<RouteEvent> cycleRows))
                    continue;
                cycleRows.Remove(e);
                if (cycleRows.Count == 0)
                    byCycle.Remove(e.RouteCycleId);
            }
            if (byCycle != null && byCycle.Count == 0)
                rowsByRouteCycle.Remove(routeId);

            if (!tablesByRoute.TryGetValue(routeId, out List<RouteRunTable> tables))
                tablesByRoute[routeId] = tables = new List<RouteRunTable>();
            if (routeRows[from].RunTable != null)
                tables[tables.Count - 1] = table;
            else
                tables.Add(table);
            routeRows.RemoveRange(from, routeRows.Count - from);
            routeRows.Add(stored);
            Bump();
        }

        /// <summary>Appends several events in order (one cycle's dispatch and debit).</summary>
        internal static void AddRange(IEnumerable<RouteEvent> batch)
        {
            if (batch == null)
                return;
            foreach (RouteEvent e in batch)
                Add(e);
        }

        /// <summary>
        /// Replaces the whole log with <paramref name="kept"/>, rows as they are stored
        /// (<see cref="StoredRows"/>; the Re-Fly bundle's restore).
        /// One Verbose line with the counts.
        /// </summary>
        internal static void ReplaceAll(IReadOnlyList<RouteEvent> kept, string reason)
        {
            int before = events.Count;
            events.Clear();
            if (kept != null)
            {
                for (int i = 0; i < kept.Count; i++)
                {
                    if (kept[i] != null && !string.IsNullOrEmpty(kept[i].RouteId))
                        events.Add(kept[i]);
                }
            }
            RebuildIndex();
            Bump();
            EndCatchUp("log replaced");
            ParsekLog.Verbose(Tag,
                $"ReplaceAll ({reason ?? "?"}): events {before.ToString(IC)} -> {events.Count.ToString(IC)}");
        }

        /// <summary>
        /// Go-back rewind and in-session load seam: retires every event with UT strictly
        /// after <paramref name="cutoffUT"/> in place (<see cref="RouteEventRetire.ShouldRetireAtRewind"/>;
        /// a player-setting row, <see cref="RouteEventRetire.IsPlayerSettingRow"/>, stays),
        /// hands back an independent copy of the kept events for the caller's route-store
        /// reconcile, and gives the retired events to the chain-tip cargo capture
        /// (<see cref="ChainTipRouteCargo.CaptureRetiredRouteCargo"/>) while the route store
        /// still holds the pre-rewind routes (every caller reconciles it after this). The
        /// capture runs with no events too: the cutoff still lowers every tip snapshot's
        /// watermark. The method keeps the name its log line has always carried.
        /// </summary>
        /// <returns>The number of events retired.</returns>
        internal static int RetireFutureRouteActionsAtRewind(
            double cutoffUT, out IReadOnlyList<RouteEvent> keptEvents)
        {
            EndCatchUp("load back in time");
            List<RouteEvent> keptStored = RouteEventRetire.RetireFutureEvents(
                events, cutoffUT, out int retired, out List<RouteEvent> retiredEvents);
            if (retired > 0)
            {
                events.Clear();
                events.AddRange(keptStored);
                RebuildIndex();
                Bump();
                ParsekLog.Info(Tag,
                    $"RetireFutureRouteActionsAtRewind: removed {retired} free-standing route " +
                    $"action(s) after UT {cutoffUT.ToString("R", IC)}, " +
                    $"total={events.Count}");
            }
            else
            {
                ParsekLog.Verbose(Tag,
                    "RetireFutureRouteActionsAtRewind: no free-standing route actions after UT " +
                    $"{cutoffUT.ToString("R", IC)} (total={events.Count})");
            }
            keptEvents = RouteEventRows.Of(new List<RouteEvent>(events));
            ChainTipRouteCargo.CaptureRetiredRouteCargo(
                retiredEvents, cutoffUT,
                RouteStore.CommittedRoutes, RouteStore.DormantRoutes,
                "route event retire");
            return retired;
        }

        /// <summary>
        /// The window half of a load of a save written inside a go-back rewind's lead-time
        /// window (todo ROUTE-WINDOW-SAVE-LOAD-KEEPS-WINDOW-ACTIONS): removes the events in
        /// (<paramref name="saveUT"/>, <paramref name="floorUT"/>] that the loaded save's own log
        /// (<paramref name="savedEvents"/>) does not hold
        /// (<see cref="RouteEventRetire.SelectUnheldWindowRows"/>) and hands them back. The
        /// ordinary retire above the floor runs after it.
        ///
        /// <para>The removed events are NOT handed to the chain-tip cargo capture. They were
        /// written after the save, inside its 15 s window, so the only snapshots that can hold
        /// their cargo are ones committed inside that same window, while every older snapshot
        /// captured past their UT (a later recording of the route's endpoint) would match them by
        /// UT and lose cargo it never had. Leaving them out keeps every snapshot as recorded,
        /// which is what the code did before (it kept these events).</para>
        /// One Info line when anything is removed, Verbose otherwise. Returns the count.
        /// </summary>
        internal static int RetireUnheldWindowRows(
            double saveUT, double floorUT, IReadOnlyList<RouteEvent> savedEvents,
            out List<RouteEvent> retiredRows)
        {
            // Folded runs are compared row by row; only a table that loses a row is cut.
            IReadOnlyList<RouteEvent> rows = RouteEventRetire.IsInSaveWindow(saveUT, floorUT)
                ? new List<RouteEvent>(Events)
                : StoredRows;
            retiredRows = RouteEventRetire.SelectUnheldWindowRows(rows, saveUT, floorUT, savedEvents);
            if (retiredRows.Count == 0)
            {
                ParsekLog.Verbose(Tag,
                    "RetireUnheldWindowRows: every route event in (" + saveUT.ToString("R", IC) + ", " +
                    floorUT.ToString("R", IC) + "] is held by the loaded save " +
                    $"(saved={(savedEvents?.Count ?? 0).ToString(IC)} total={events.Count.ToString(IC)})");
                return 0;
            }
            var drop = new HashSet<RouteEvent>(retiredRows);
            List<RouteEvent> kept = DropRows(rows, drop);
            events.Clear();
            events.AddRange(kept);
            RebuildIndex();
            Bump();
            var routes = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < retiredRows.Count; i++)
                routes.Add(retiredRows[i].RouteId);
            ParsekLog.Info(Tag,
                $"RetireUnheldWindowRows: removed {retiredRows.Count.ToString(IC)} route event(s) in (" +
                saveUT.ToString("R", IC) + ", " + floorUT.ToString("R", IC) + "] the loaded save does not hold " +
                $"(written after it) for {routes.Count.ToString(IC)} route(s); total={events.Count.ToString(IC)}");
            return retiredRows.Count;
        }

        // The stored rows without the ones in `drop`, which are instances of `expanded` (the log's
        // rows one by one). A table that loses none stays as it is; one that does keeps the runs
        // before its first dropped row folded, and what is left after it becomes ordinary rows.
        private static List<RouteEvent> DropRows(IReadOnlyList<RouteEvent> expanded, HashSet<RouteEvent> drop)
        {
            var kept = new List<RouteEvent>(events.Count);
            int at = 0;
            for (int i = 0; i < events.Count; i++)
            {
                RouteRunTable table = events[i]?.RunTable;
                int end = at + (table != null ? table.RowCount : 1);
                int first = at;
                while (first < end && !drop.Contains(expanded[first]))
                    first++;
                if (first == end)
                    kept.Add(events[i]);
                else
                    table?.AppendPrefix(first - at, kept);
                for (int r = first; r < end; r++)
                {
                    if (!drop.Contains(expanded[r]))
                        kept.Add(expanded[r]);
                }
                at = end;
            }
            return kept;
        }

        /// <summary>
        /// The events a saved PARSEK scenario node's <c>ROUTE_EVENT_LOG</c> child carries, decoded
        /// WITHOUT touching the log (none: empty; unreadable events dropped, as a cold load drops
        /// them). The in-session load reads the loaded save's own log from it.
        /// </summary>
        internal static IReadOnlyList<RouteEvent> ReadSavedEvents(ConfigNode parsekNode)
        {
            return RouteEventRows.Of(ReadEventsFrom(parsekNode?.GetNode(NodeName), out _, out _));
        }

        private static List<RouteEvent> ReadEventsFrom(ConfigNode node, out int dropped, out string firstReject)
        {
            var read = new List<RouteEvent>();
            dropped = 0;
            firstReject = null;
            if (node == null)
                return read;
            ConfigNode[] eventNodes = node.GetNodes(RouteEvent.NodeName);
            for (int i = 0; i < eventNodes.Length; i++)
            {
                RouteEvent e = RouteEvent.DeserializeFrom(eventNodes[i], out string reject);
                if (e == null)
                {
                    dropped++;
                    if (firstReject == null)
                        firstReject = reject;
                    continue;
                }
                read.Add(e);
            }
            return read;
        }

        /// <summary>
        /// True when the log holds an event the rewind retire would remove at
        /// <paramref name="cutoffUT"/> (same predicate and strict boundary, so a player-setting
        /// row such as a depot configuration update is never evidence). Read-only: the
        /// in-session load reconcile reads it as evidence that a load went back past route activity.
        /// </summary>
        internal static bool HasEventsAfterUT(double cutoffUT)
        {
            for (int i = 0; i < events.Count; i++)
            {
                if (RouteEventRetire.ShouldRetireAtRewind(events[i], cutoffUT))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Removes the events <paramref name="shouldRemove"/> selects (in-game test cleanup of
        /// a synthetic route's events). Returns the number removed; one Verbose line.
        /// </summary>
        internal static int RemoveWhere(Func<RouteEvent, bool> shouldRemove, string reason)
        {
            if (shouldRemove == null)
                return 0;
            int removed = 0;
            for (int i = events.Count - 1; i >= 0; i--)
            {
                if (events[i] != null && shouldRemove(events[i]))
                {
                    events.RemoveAt(i);
                    removed++;
                }
            }
            if (removed > 0)
            {
                RebuildIndex();
                Bump();
            }
            ParsekLog.Verbose(Tag,
                $"RemoveWhere ({reason ?? "?"}): removed={removed.ToString(IC)} total={events.Count.ToString(IC)}");
            return removed;
        }

        /// <summary>
        /// Writes the log as the sparse <c>ROUTE_EVENT_LOG</c> child of the PARSEK scenario
        /// node (nothing while empty, so a save with no route activity stays byte-identical).
        /// Strips a stale child first.
        /// </summary>
        internal static void SaveInto(ConfigNode parsekNode)
        {
            if (parsekNode == null)
                return;
            parsekNode.RemoveNodes(NodeName);
            if (events.Count == 0)
            {
                ParsekLog.Verbose(Tag, "Save: no route events to write");
                return;
            }
            ConfigNode node = parsekNode.AddNode(NodeName);
            for (int i = 0; i < events.Count; i++)
                events[i]?.SerializeInto(node);
            ParsekLog.Verbose(Tag,
                $"Save: wrote {events.Count.ToString(IC)} route event(s) for {CountRoutes(events).ToString(IC)} route(s)");
        }

        /// <summary>
        /// Replaces the log with the PARSEK scenario node's <c>ROUTE_EVENT_LOG</c> child (none:
        /// empty), on a cold load. An unreadable event is dropped and counted. Logs one Info
        /// summary and the walk summary (<see cref="LogWalkSummary"/>). Returns the number loaded.
        /// </summary>
        internal static int LoadFrom(ConfigNode parsekNode)
        {
            events.Clear();
            Bump();
            EndCatchUp("log loaded");
            eventsView = null;
            eventsViewVersion = 0;
            ConfigNode node = parsekNode?.GetNode(NodeName);
            events.AddRange(ReadEventsFrom(node, out int dropped, out string firstReject));
            RebuildIndex();
            if (dropped > 0)
            {
                ParsekLog.Warn(Tag,
                    $"Load: dropped {dropped.ToString(IC)} unreadable route event(s) " +
                    $"(first reason={firstReject ?? "?"}); loaded={events.Count.ToString(IC)}");
            }
            ParsekLog.Info(Tag,
                $"Load: route event log loaded events={events.Count.ToString(IC)} " +
                $"routes={CountRoutes(events).ToString(IC)} dropped={dropped.ToString(IC)} " +
                $"node={(node != null ? "present" : "absent")}");
            LogWalkSummary();
            return events.Count;
        }

        /// <summary>
        /// One Verbose summary over the log: routes, how many end paused or on a lost
        /// endpoint, dispatched cycles, delivered stops, physical debits and pickups. Keeps
        /// the <c>PostWalk: routes=</c> wording the ledger's route module printed, which
        /// harness lanes pin as the reading of an empty route log on the way in. Runs on every
        /// load (cold and in-session) and after a go-back rewind.
        /// </summary>
        internal static void LogWalkSummary()
        {
            ComputeWalkSummary(events, out int routes, out int paused, out int endpointLost,
                out int dispatched, out int delivered, out int physicalDebits, out int physicalPickups);
            ParsekLog.Verbose("Route",
                $"PostWalk: routes={routes.ToString(IC)}, " +
                $"paused={paused.ToString(IC)}, endpointLost={endpointLost.ToString(IC)}, " +
                $"totalDispatched={dispatched.ToString(IC)}, " +
                $"totalDelivered={delivered.ToString(IC)}, " +
                $"physicalDebits={physicalDebits.ToString(IC)}, " +
                $"physicalPickups={physicalPickups.ToString(IC)}");
        }

        /// <summary>
        /// Pure: the walk summary's counters over <paramref name="log"/> in order. A route
        /// counts as paused when its last pause or resume event is a pause, and as endpoint
        /// lost once it has a lost-endpoint event. A debit or pickup is physical when it names
        /// the vessel it took cargo from.
        /// </summary>
        internal static void ComputeWalkSummary(
            IReadOnlyList<RouteEvent> log,
            out int routes, out int paused, out int endpointLost,
            out int dispatched, out int delivered, out int physicalDebits, out int physicalPickups)
        {
            routes = paused = endpointLost = dispatched = delivered = physicalDebits = physicalPickups = 0;
            if (log == null)
                return;
            var pausedByRoute = new Dictionary<string, bool>(StringComparer.Ordinal);
            var lostRoutes = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < log.Count; i++)
            {
                RouteEvent e = log[i];
                if (e == null || string.IsNullOrEmpty(e.RouteId))
                    continue;
                if (!pausedByRoute.ContainsKey(e.RouteId))
                    pausedByRoute[e.RouteId] = false;
                if (e.RunTable != null)
                {
                    for (int t = 0; t < e.RunTable.RowsPerRun; t++)
                        CountRunRows(e.RunTable.Template[t], e.RunTable.RunCount,
                            ref dispatched, ref delivered, ref physicalDebits, ref physicalPickups);
                    continue;
                }
                CountRunRows(e, 1, ref dispatched, ref delivered, ref physicalDebits, ref physicalPickups);
                switch (e.Type)
                {
                    case RouteEventType.RoutePaused: pausedByRoute[e.RouteId] = true; break;
                    case RouteEventType.RouteResumed: pausedByRoute[e.RouteId] = false; break;
                    case RouteEventType.RouteEndpointLost: lostRoutes.Add(e.RouteId); break;
                }
            }
            routes = pausedByRoute.Count;
            foreach (var kv in pausedByRoute)
            {
                if (kv.Value)
                    paused++;
            }
            endpointLost = lostRoutes.Count;
        }

        private static void CountRunRows(RouteEvent e, int runs,
            ref int dispatched, ref int delivered, ref int physicalDebits, ref int physicalPickups)
        {
            switch (e.Type)
            {
                case RouteEventType.RouteDispatched: dispatched += runs; break;
                case RouteEventType.RouteCargoDelivered: delivered += runs; break;
                case RouteEventType.RouteCargoDebited:
                    if (e.RouteOriginVesselPid != 0u) physicalDebits += runs;
                    break;
                case RouteEventType.RouteCargoPickedUp:
                    if (e.RouteOriginVesselPid != 0u) physicalPickups += runs;
                    break;
            }
        }

        private static int CountRoutes(IReadOnlyList<RouteEvent> log)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < log.Count; i++)
            {
                if (log[i] != null && !string.IsNullOrEmpty(log[i].RouteId))
                    ids.Add(log[i].RouteId);
            }
            return ids.Count;
        }

        /// <summary>Test seam: empties the log.</summary>
        internal static void ResetForTesting()
        {
            events.Clear();
            rowsByRoute.Clear();
            rowsByRouteCycle.Clear();
            tablesByRoute.Clear();
            IndexDisabledForTesting = false;
            EndRunStamp();
            catchUpUT = double.NaN;
            eventsView = null;
            eventsViewVersion = 0;
            Bump();
        }
    }
}
