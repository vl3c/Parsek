using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Parsek.Logistics
{
    /// <summary>
    /// The runs of one warp catch-up that moved the same cargo, kept as ONE stored row of the
    /// route event log (docs/dev/done/plans/plan-route-warp-catch-up.md 4.7): the rows of the first
    /// run, how far each later run lies after it (cycles and game seconds) and the UT every row
    /// was written at. It stands for exactly the rows it replaced, in their order:
    /// <see cref="RowAt"/> gives any of them back, so every reader of
    /// <see cref="RouteEventLog.Events"/> sees the same log with or without folding.
    ///
    /// <para><b>A run here is a GROUP of rows</b>: the held rows written since the previous run
    /// (a linked partner's turn, a source that needed another delivery), then the run's own
    /// Sent, debit, pickup and delivery rows. Groups fold when they have the same shape and
    /// cargo and lie a constant number of cycles and seconds apart; a route whose runs are not
    /// evenly spaced (a transfer window schedule, a station lock) keeps its ordinary rows.</para>
    ///
    /// <para><b>Immutable.</b> <see cref="TryAppend"/> returns a new table, so a snapshot of the
    /// log (the Re-Fly bundle) keeps the runs it saw. The write marks are shared between a table
    /// and the one it grew from (an append-only list and a length), so growing costs no copy.</para>
    /// </summary>
    internal sealed class RouteRunTable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>The fewest runs a table holds: up to three runs of a catch-up keep their own
        /// Route History rows (owner ruling R8, 2026-12-16), and the fourth folds them.</summary>
        internal const int MinRuns = 4;

        /// <summary>Most rows one group may have; a longer one is never folded.</summary>
        internal const int MaxRowsPerRun = 64;

        /// <summary>How far a run's instant may lie from the even spacing (rounding only).</summary>
        internal const double InstantToleranceSeconds = 1e-3;

        // Two amounts that differ by less than this share of themselves are the same cargo.
        private const double AmountTolerance = 1e-6;

        private const string CycleIdPrefix = "cycle-";
        private const string CycleStepKey = "cycleStep";
        private const string PeriodKey = "period";
        private const string RunsKey = "runs";
        private const string WritesKey = "writes";
        private const int MarksPerWritesLine = 32;

        // Rows FirstRow.. (up to the next mark) were written at UT.
        private struct WriteMark
        {
            internal int FirstRow;
            internal double UT;
        }

        private readonly RouteEvent[] template;
        private readonly long[] firstCycles;
        private readonly List<WriteMark> marks;
        private readonly int markCount;

        /// <summary>The runs the table stands for.</summary>
        internal int RunCount { get; }

        /// <summary>Cycles from one run to the next: 1, or more when every run is followed by held ones.</summary>
        internal long CycleStep { get; }

        /// <summary>Game seconds from one run's instant to the next one's.</summary>
        internal double PeriodSeconds { get; }

        private RouteRunTable(RouteEvent[] template, long[] firstCycles, long cycleStep, double period,
            int runCount, List<WriteMark> marks, int markCount)
        {
            this.template = template;
            this.firstCycles = firstCycles;
            CycleStep = cycleStep;
            PeriodSeconds = period;
            RunCount = runCount;
            this.marks = marks;
            this.markCount = markCount;
        }

        /// <summary>Rows per run.</summary>
        internal int RowsPerRun => template.Length;

        /// <summary>The rows the table stands for.</summary>
        internal int RowCount => RunCount * template.Length;

        /// <summary>The first run's rows, in order. Read only: their UT is the first run's.</summary>
        internal IReadOnlyList<RouteEvent> Template => template;

        /// <summary>The route the runs belong to.</summary>
        internal string RouteId => template[0].RouteId;

        /// <summary>The catch-up the runs belong to (<see cref="RouteEvent.CatchUpUT"/>).</summary>
        internal double CatchUpUT => template[0].CatchUpUT;

        /// <summary>The write UT of the last row.</summary>
        internal double LastUT => marks[markCount - 1].UT;

        /// <summary>The cycle number of template row <paramref name="templateRow"/> in run <paramref name="run"/>.</summary>
        internal long CycleOf(int run, int templateRow)
        {
            return firstCycles[templateRow] + run * CycleStep;
        }

        /// <summary>The instant of template row <paramref name="templateRow"/> in run <paramref name="run"/>.</summary>
        internal double InstantOf(int run, int templateRow)
        {
            return template[templateRow].RunUT + run * PeriodSeconds;
        }

        /// <summary>The write UT of row <paramref name="row"/>.</summary>
        internal double WriteUT(int row)
        {
            int lo = 0;
            int hi = markCount - 1;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (marks[mid].FirstRow <= row)
                    lo = mid;
                else
                    hi = mid - 1;
            }
            return marks[lo].UT;
        }

        /// <summary>
        /// Row <paramref name="row"/> as the event it stands for (a new object; the cargo lists
        /// are shared with the first run's row and never edited).
        /// </summary>
        internal RouteEvent RowAt(int row)
        {
            int run = row / template.Length;
            int t = row % template.Length;
            RouteEvent e = template[t].CopyRow();
            e.UT = WriteUT(row);
            e.RunUT = InstantOf(run, t);
            e.RouteCycleId = CycleId(CycleOf(run, t));
            return e;
        }

        /// <summary>How many rows, from the first, were written at or before <paramref name="ut"/>.</summary>
        internal int RowsWrittenUpTo(double ut)
        {
            int lo = 0;
            int hi = markCount;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (marks[mid].UT <= ut)
                    lo = mid + 1;
                else
                    hi = mid;
            }
            return lo == markCount ? RowCount : marks[lo].FirstRow;
        }

        /// <summary>The rows whose cycle id is <paramref name="cycleId"/>, in order; null when none.</summary>
        internal List<RouteEvent> RowsForCycle(string cycleId)
        {
            if (!TryParseCycle(cycleId, out long cycle))
                return null;
            List<RouteEvent> rows = null;
            for (int t = 0; t < template.Length; t++)
            {
                long offset = cycle - firstCycles[t];
                if (offset < 0 || offset % CycleStep != 0)
                    continue;
                long run = offset / CycleStep;
                if (run >= RunCount)
                    continue;
                if (rows == null)
                    rows = new List<RouteEvent>();
                rows.Add(RowAt((int)run * template.Length + t));
            }
            return rows;
        }

        /// <summary>The first <paramref name="runs"/> runs as a table of their own; null when they
        /// are fewer than <see cref="MinRuns"/> (they are ordinary rows then).</summary>
        internal RouteRunTable TakeRuns(int runs)
        {
            if (runs >= RunCount)
                return this;
            if (runs < MinRuns)
                return null;
            int rows = runs * template.Length;
            int keep = markCount;
            while (keep > 1 && marks[keep - 1].FirstRow >= rows)
                keep--;
            return new RouteRunTable(template, firstCycles, CycleStep, PeriodSeconds, runs, marks, keep);
        }

        /// <summary>
        /// The stored rows that stand for this table's first <paramref name="keptRows"/> rows: a
        /// shorter table while enough whole runs remain, then what is left as ordinary rows.
        /// Appends them to <paramref name="into"/>.
        /// </summary>
        internal void AppendPrefix(int keptRows, List<RouteEvent> into)
        {
            RouteRunTable head = TakeRuns(keptRows / template.Length);
            int from = 0;
            if (head != null)
            {
                into.Add(head.ToStoredRow());
                from = head.RowCount;
            }
            for (int i = from; i < keptRows; i++)
                into.Add(RowAt(i));
        }

        /// <summary>Appends every row the table stands for to <paramref name="into"/>.</summary>
        internal void AppendRows(List<RouteEvent> into)
        {
            for (int i = 0; i < RowCount; i++)
                into.Add(RowAt(i));
        }

        /// <summary>
        /// The table as one stored row of the log. Its UT is the LAST write UT, so "written after
        /// a cutoff" reads true as soon as one of its rows was.
        /// </summary>
        internal RouteEvent ToStoredRow()
        {
            return new RouteEvent
            {
                Type = RouteEventType.RouteRunTable,
                UT = LastUT,
                RouteId = RouteId,
                CatchUpUT = CatchUpUT,
                RunTable = this,
            };
        }

        // ------------------------------------------------------------------
        // Folding
        // ------------------------------------------------------------------

        /// <summary>
        /// Folds <paramref name="groups"/> (oldest first, each one run's rows in log order) into a
        /// table, or returns null when they do not repeat evenly.
        /// </summary>
        internal static RouteRunTable TryCreate(IReadOnlyList<List<RouteEvent>> groups)
        {
            if (groups == null || groups.Count < 2)
                return null;
            List<RouteEvent> first = groups[0];
            List<RouteEvent> second = groups[1];
            if (first == null || second == null || first.Count == 0 || first.Count > MaxRowsPerRun
                || first.Count != second.Count)
                return null;
            var cycles = new long[first.Count];
            for (int i = 0; i < first.Count; i++)
            {
                if (first[i] == null || !IsFinite(first[i].RunUT)
                    || !TryParseCycle(first[i].RouteCycleId, out cycles[i]))
                    return null;
            }
            int last = first.Count - 1;
            if (!TryParseCycle(second[last].RouteCycleId, out long nextCycle))
                return null;
            long step = nextCycle - cycles[last];
            double period = second[last].RunUT - first[last].RunUT;
            if (step < 1 || !IsFinite(period) || period <= 0.0)
                return null;

            var marks = new List<WriteMark>();
            if (!AppendMarks(marks, 0, first))
                return null;
            var table = new RouteRunTable(first.ToArray(), cycles, step, period, 1, marks, marks.Count);
            for (int g = 1; g < groups.Count; g++)
            {
                table = table.TryAppend(groups[g]);
                if (table == null)
                    return null;
            }
            return table;
        }

        /// <summary>
        /// The table with one more run, or null when <paramref name="group"/> is not the next run:
        /// other cargo, another shape, a held run more or less, or off the even spacing.
        /// </summary>
        internal RouteRunTable TryAppend(List<RouteEvent> group)
        {
            if (group == null || group.Count != template.Length)
                return null;
            for (int t = 0; t < template.Length; t++)
            {
                RouteEvent e = group[t];
                if (e == null || !SameRow(template[t], e)
                    || !TryParseCycle(e.RouteCycleId, out long cycle) || cycle != CycleOf(RunCount, t)
                    || !(Math.Abs(e.RunUT - InstantOf(RunCount, t)) <= InstantToleranceSeconds)
                    || e.UT < LastUT)
                    return null;
            }
            // The newest table owns the shared list's end; one grown from an older table copies.
            List<WriteMark> own = marks.Count == markCount ? marks : marks.GetRange(0, markCount);
            int before = own.Count;
            if (!AppendMarks(own, RowCount, group))
            {
                own.RemoveRange(before, own.Count - before);
                return null;
            }
            return new RouteRunTable(template, firstCycles, CycleStep, PeriodSeconds, RunCount + 1, own, own.Count);
        }

        private static bool AppendMarks(List<WriteMark> marks, int firstRow, List<RouteEvent> group)
        {
            for (int i = 0; i < group.Count; i++)
            {
                double ut = group[i].UT;
                if (!IsFinite(ut))
                    return false;
                if (marks.Count > 0)
                {
                    double last = marks[marks.Count - 1].UT;
                    if (ut == last)
                        continue;
                    if (ut < last)
                        return false;
                }
                marks.Add(new WriteMark { FirstRow = firstRow + i, UT = ut });
            }
            return true;
        }

        /// <summary>
        /// The last run group of <paramref name="rows"/> that ends at <paramref name="end"/>
        /// (exclusive): a run's Sent row and everything after it in the same cycle, plus the held
        /// rows right before it. False when the rows there are anything else (a pause, a table, a
        /// run armed by Send once, a run outside a catch-up).
        /// </summary>
        internal static bool TryReadLastGroup(IReadOnlyList<RouteEvent> rows, int end, out int start)
        {
            start = end;
            if (rows == null || end <= 0 || end > rows.Count)
                return false;
            RouteEvent last = rows[end - 1];
            if (last == null || !IsRunRow(last) || string.IsNullOrEmpty(last.RouteCycleId))
                return false;
            double catchUp = last.CatchUpUT;
            int i = end - 1;
            bool sent = false;
            while (i >= 0 && end - i <= MaxRowsPerRun)
            {
                RouteEvent e = rows[i];
                if (!IsRunRow(e) || e.CatchUpUT != catchUp || !IsFinite(e.RunUT) || e.RouteSendOnce
                    || !string.Equals(e.RouteCycleId, last.RouteCycleId, StringComparison.Ordinal))
                    break;
                i--;
                if (e.Type == RouteEventType.RouteDispatched)
                {
                    sent = true;
                    break;
                }
            }
            if (!sent)
                return false;
            while (i >= 0 && end - i <= MaxRowsPerRun)
            {
                RouteEvent e = rows[i];
                if (e == null || e.Type != RouteEventType.RouteHeld || e.CatchUpUT != catchUp || !IsFinite(e.RunUT))
                    break;
                i--;
            }
            start = i + 1;
            return true;
        }

        /// <summary>True for a row a run writes: sent, origin debits (cargo, circling fuel), pickup, delivery.</summary>
        internal static bool IsRunRow(RouteEvent e)
        {
            return e != null
                && (e.Type == RouteEventType.RouteDispatched
                    || e.Type == RouteEventType.RouteCargoDebited
                    || e.Type == RouteEventType.RouteFuelDebited
                    || e.Type == RouteEventType.RouteCargoPickedUp
                    || e.Type == RouteEventType.RouteCargoDelivered);
        }

        // Everything a row says except when it was and which cycle it was.
        private static bool SameRow(RouteEvent a, RouteEvent b)
        {
            return a.Type == b.Type
                && a.Sequence == b.Sequence
                && a.RouteStopIndex == b.RouteStopIndex
                && a.RouteOriginVesselPid == b.RouteOriginVesselPid
                && a.RouteSendOnce == b.RouteSendOnce
                && a.RoutePartsCounted == b.RoutePartsCounted
                && a.CatchUpUT == b.CatchUpUT
                && string.Equals(a.RouteId, b.RouteId, StringComparison.Ordinal)
                && string.Equals(a.RouteEndpointReason ?? "", b.RouteEndpointReason ?? "", StringComparison.Ordinal)
                && a.RouteHoldKind == b.RouteHoldKind
                && SameAmount(a.RouteHoldShortfall, b.RouteHoldShortfall)
                && SameResources(a.RouteResourceManifest, b.RouteResourceManifest)
                && SameResources(a.RouteRequestedResourceManifest, b.RouteRequestedResourceManifest)
                && SameInventory(a.RouteInventoryManifest, b.RouteInventoryManifest)
                && SameInventory(a.RouteRequestedInventoryManifest, b.RouteRequestedInventoryManifest);
        }

        private static bool SameAmount(double a, double b)
        {
            return Math.Abs(a - b) <= AmountTolerance * Math.Max(1.0, Math.Abs(a));
        }

        private static bool SameResources(Dictionary<string, double> a, Dictionary<string, double> b)
        {
            int countA = a?.Count ?? 0;
            if (countA != (b?.Count ?? 0))
                return false;
            if (countA == 0)
                return true;
            foreach (KeyValuePair<string, double> kv in a)
            {
                if (!b.TryGetValue(kv.Key, out double amount) || !SameAmount(kv.Value, amount))
                    return false;
            }
            return true;
        }

        // Stored parts are the same cargo when their kinds, counts and contents match; the part
        // snapshot's own ids differ per piece and no reader of a logged row uses it.
        private static bool SameInventory(List<InventoryPayloadItem> a, List<InventoryPayloadItem> b)
        {
            int count = a?.Count ?? 0;
            if (count != (b?.Count ?? 0))
                return false;
            for (int i = 0; i < count; i++)
            {
                InventoryPayloadItem x = a[i];
                InventoryPayloadItem y = b[i];
                if (x == null || y == null)
                {
                    if (x != y)
                        return false;
                    continue;
                }
                if (!string.Equals(x.IdentityHash, y.IdentityHash, StringComparison.Ordinal)
                    || !string.Equals(x.PartName, y.PartName, StringComparison.Ordinal)
                    || !string.Equals(x.VariantName, y.VariantName, StringComparison.Ordinal)
                    || x.Quantity != y.Quantity || x.SlotsTaken != y.SlotsTaken)
                    return false;
                int stored = x.StoredResources?.Count ?? 0;
                if (stored != (y.StoredResources?.Count ?? 0))
                    return false;
                if (stored == 0)
                    continue;
                foreach (KeyValuePair<string, ResourceAmount> kv in x.StoredResources)
                {
                    if (!y.StoredResources.TryGetValue(kv.Key, out ResourceAmount other)
                        || !SameAmount(kv.Value.amount, other.amount)
                        || !SameAmount(kv.Value.maxAmount, other.maxAmount))
                        return false;
                }
            }
            return true;
        }

        private static bool IsFinite(double v)
        {
            return !double.IsNaN(v) && !double.IsInfinity(v);
        }

        private static string CycleId(long cycle)
        {
            return CycleIdPrefix + cycle.ToString(IC);
        }

        /// <summary>Reads the number of a <c>cycle-N</c> id; false for any other text.</summary>
        internal static bool TryParseCycle(string cycleId, out long cycle)
        {
            cycle = 0;
            return cycleId != null && cycleId.StartsWith(CycleIdPrefix, StringComparison.Ordinal)
                && long.TryParse(cycleId.Substring(CycleIdPrefix.Length), NumberStyles.None, IC, out cycle);
        }

        // ------------------------------------------------------------------
        // Codec: the table's part of its EVENT node
        // ------------------------------------------------------------------

        /// <summary>
        /// Writes the run spacing, the write marks (packed as <c>ut*rows;ut;...</c>, the row count
        /// only where it changes) and the first run's rows as nested <c>EVENT</c> nodes.
        /// </summary>
        internal void SerializeInto(ConfigNode n)
        {
            n.AddValue(RunsKey, RunCount.ToString(IC));
            n.AddValue(CycleStepKey, CycleStep.ToString(IC));
            n.AddValue(PeriodKey, PeriodSeconds.ToString("R", IC));
            var sb = new StringBuilder();
            int previousRows = -1;
            for (int m = 0; m < markCount; m++)
            {
                int next = m + 1 < markCount ? marks[m + 1].FirstRow : RowCount;
                int rows = next - marks[m].FirstRow;
                if (sb.Length > 0)
                    sb.Append(';');
                sb.Append(marks[m].UT.ToString("R", IC));
                if (rows != previousRows)
                    sb.Append('*').Append(rows.ToString(IC));
                previousRows = rows;
                if ((m + 1) % MarksPerWritesLine == 0 || m + 1 == markCount)
                {
                    n.AddValue(WritesKey, sb.ToString());
                    sb.Length = 0;
                }
            }
            for (int t = 0; t < template.Length; t++)
                template[t].SerializeInto(n);
        }

        /// <summary>
        /// Reads a table back from its <c>EVENT</c> node. Null (and the reason) when a number does
        /// not parse, a row is unreadable, or the write marks do not add up to its rows.
        /// </summary>
        internal static RouteRunTable DeserializeFrom(ConfigNode n, out string rejectReason)
        {
            rejectReason = null;
            if (!int.TryParse(n.GetValue(RunsKey), NumberStyles.None, IC, out int runs) || runs < 1
                || !long.TryParse(n.GetValue(CycleStepKey), NumberStyles.None, IC, out long step) || step < 1
                || !double.TryParse(n.GetValue(PeriodKey), NumberStyles.Float, IC, out double period)
                || !IsFinite(period) || period <= 0.0)
            {
                rejectReason = "run-table-bad-spacing";
                return null;
            }
            ConfigNode[] rowNodes = n.GetNodes(RouteEvent.NodeName);
            if (rowNodes.Length == 0 || rowNodes.Length > MaxRowsPerRun || runs > int.MaxValue / rowNodes.Length)
            {
                rejectReason = "run-table-bad-rows";
                return null;
            }
            var template = new RouteEvent[rowNodes.Length];
            var cycles = new long[rowNodes.Length];
            for (int t = 0; t < rowNodes.Length; t++)
            {
                RouteEvent e = RouteEvent.DeserializeFrom(rowNodes[t], out string rowReject);
                if (e == null || e.RunTable != null || !IsFinite(e.RunUT)
                    || !TryParseCycle(e.RouteCycleId, out cycles[t])
                    || !string.Equals(e.RouteId, n.GetValue("routeId"), StringComparison.Ordinal))
                {
                    rejectReason = "run-table-row:" + (rowReject ?? "bad-run");
                    return null;
                }
                template[t] = e;
            }

            int total = runs * template.Length;
            var marks = new List<WriteMark>();
            int row = 0;
            int rowsPerMark = 0;
            foreach (string line in n.GetValues(WritesKey))
            {
                foreach (string part in line.Split(';'))
                {
                    int star = part.IndexOf('*');
                    string utText = star < 0 ? part : part.Substring(0, star);
                    if (star >= 0 && !int.TryParse(part.Substring(star + 1), NumberStyles.None, IC, out rowsPerMark))
                        rowsPerMark = 0;
                    if (!double.TryParse(utText, NumberStyles.Float, IC, out double ut) || !IsFinite(ut)
                        || rowsPerMark < 1 || rowsPerMark > total - row
                        || (marks.Count > 0 && ut < marks[marks.Count - 1].UT))
                    {
                        rejectReason = "run-table-bad-writes";
                        return null;
                    }
                    marks.Add(new WriteMark { FirstRow = row, UT = ut });
                    row += rowsPerMark;
                }
            }
            if (row != total)
            {
                rejectReason = "run-table-bad-writes";
                return null;
            }
            return new RouteRunTable(template, cycles, step, period, runs, marks, marks.Count);
        }
    }
}
