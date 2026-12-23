using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek.Tests
{
    /// <summary>
    /// The career part of ParsekFlight.Update, driven headless over a list of clocks: the
    /// ledger clock cursor, then the crew hold release. <see cref="PassCrewRows"/> false is the
    /// cursor that recalculates at every row, so two runs over one ledger show what passing the
    /// crew rows changes.
    /// </summary>
    internal sealed class FlightClockRun
    {
        internal bool PassCrewRows = true;
        /// <summary>False is the flight scene before it released crew holds on time.</summary>
        internal bool ReleaseHolds = true;
        /// <summary>True: a crossed row walks through the flight scene's own wrapper
        /// (<see cref="ParsekFlight.RecalculateLedgerAtFlightClockCrossing"/>), as Update does.</summary>
        internal bool ThroughFlightWrapper;
        /// <summary>The cursor's rule for the rows it may pass; the Space Center and Tracking
        /// Station cursors use <see cref="LedgerOrchestrator.ClockPassesRecalculatedRowsOnly"/>.</summary>
        internal Func<double, double, bool> PassRule = LedgerOrchestrator.ClockPassesCrewRowsOnly;
        internal readonly List<double> Recalculated = new List<double>();
        internal readonly List<string> Reasons = new List<string>();
        internal readonly List<double> Passed = new List<double>();
        internal readonly List<double> Released = new List<double>();
        internal readonly List<KeyValuePair<double, double>> Windows = new List<KeyValuePair<double, double>>();
        internal double Clock;

        private CareerLedgerClockCursor cursor;

        /// <summary>A flight scene that loads at <paramref name="ut"/>: the load's own
        /// recalculation, then a new cursor, seeded by its first frame.</summary>
        // A row a recalculation adds itself (a seed) gets a random id: it is named by its place.
        private HashSet<string> loadedIds;

        internal void LoadAt(double ut)
        {
            loadedIds = new HashSet<string>(Ledger.Actions.Select(a => a.ActionId));
            Clock = ut;
            KerbalsModule.LiveClockUTProviderForTesting = () => Clock;
            CommittedFutureIndexCache.NowUtProviderForTesting = () => Clock;
            LedgerOrchestrator.RecalculateAndPatchForCurrentTimelineIfFutureActions(ut, "ksp-load");
            cursor = new CareerLedgerClockCursor("flight",
                recalculate: (clock, reason) =>
                {
                    Recalculated.Add(clock);
                    Reasons.Add(reason);
                    if (ThroughFlightWrapper)
                        ParsekFlight.RecalculateLedgerAtFlightClockCrossing(clock, reason);
                    else
                        LedgerOrchestrator.RecalculateAndPatchForClockAdvance(clock, reason);
                },
                afterRecalculate: (after, upTo, reason) => Windows.Add(new KeyValuePair<double, double>(after, upTo)),
                passesWithoutRecalculation: !PassCrewRows ? (Func<double, double, bool>)null : (after, upTo) =>
                {
                    bool passes = PassRule(after, upTo);
                    if (passes) Passed.Add(upTo);
                    return passes;
                });
            cursor.Advance(ut);
        }

        internal void Frame(double ut)
        {
            Clock = ut;
            cursor.Advance(ut);
            if (ReleaseHolds && ParsekFlight.ReleaseKerbalHoldsAtFlightClock(ut))
            {
                Released.Add(ut);
                cursor.NoteRecalculated(ut);
            }
        }

        /// <summary>Every row clock, and a clock between each two, as a flight would meet them.</summary>
        internal static List<double> ClocksOverTheLedger()
        {
            double[] rows = Ledger.Actions.Select(a => a.UT).Where(ut => ut > 1.0).Distinct().OrderBy(ut => ut).ToArray();
            var clocks = new List<double>();
            for (int i = 0; i < rows.Length; i++)
            {
                if (i > 0) clocks.Add(0.5 * (rows[i - 1] + rows[i]));
                clocks.Add(rows[i]);
            }
            if (rows.Length > 0)
            {
                clocks.Insert(0, rows[0] - 0.5);
                clocks.Add(rows[rows.Length - 1] + 1000.0);
            }
            return clocks;
        }

        // What only says when the last walk ran or which rows it had reached: the walk clock and
        // counter, the release check's own note of the hold end it last acted on (it stops a
        // second walk for the same end), the curves' build points (read through SpendableAt below instead), the effect
        // of an assignment on a pool (always 0; read only by the patch of the same walk) and the
        // rows still ahead at the last patch (compared below without the assignments).
        private static readonly string[] ClockOnlyFields =
        {
            ".walkClockUT = ", ".postWalkCount = ", ".postWalkCountAfterReservationReleaseTrigger",
            ".lastTriggeredReservationReleaseUT",
            "SpendableCurve", ".rowEffects",
        };
        private const string ClockOnlyStatic = "orchestrator.committedFutureActionIdsAtLastPatch";

        private static bool IsClockOnly(string line)
        {
            if (line.StartsWith(ClockOnlyStatic, StringComparison.Ordinal)) return true;
            foreach (string field in ClockOnlyFields)
                if (line.IndexOf(field, StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        /// <summary>The career at this clock: the state dump without the fields above, then what
        /// the game reads of them.</summary>
        internal List<string> Career()
        {
            List<string> lines = CareerStateDump.Capture();
            lines.RemoveAll(IsClockOnly);
            bool renamed = false;
            for (int i = 0; i < Ledger.Actions.Count; i++)
            {
                string id = Ledger.Actions[i].ActionId;
                if (loadedIds.Contains(id)) continue;
                lines = lines.ConvertAll(l => l.Replace(id, "added row " + i));
                renamed = true;
            }
            // The capture is sorted already; only a renamed row can move.
            if (renamed) lines.Sort(StringComparer.Ordinal);
            var ic = System.Globalization.CultureInfo.InvariantCulture;
            foreach (double ut in Ledger.Actions.Select(a => a.UT).Concat(new[] { Clock }).Distinct())
            {
                lines.Add("spendable funds at " + ut.ToString("R", ic) + " = "
                    + (LedgerOrchestrator.Funds.SpendableCurve?.SpendableAt(ut) ?? double.NaN).ToString("R", ic));
                lines.Add("spendable science at " + ut.ToString("R", ic) + " = "
                    + (LedgerOrchestrator.Science.SpendableCurve?.SpendableAt(ut) ?? double.NaN).ToString("R", ic));
            }
            foreach (string name in Ledger.Actions.Select(a => a.KerbalName).Where(n => !string.IsNullOrEmpty(n)).Distinct())
                lines.Add("kerbal " + name + " reservedNow=" + LedgerOrchestrator.Kerbals.IsReservedAt(name, Clock)
                    + " occupant=" + LedgerOrchestrator.Kerbals.GetActiveOccupant(name));
            return lines;
        }
    }
}
