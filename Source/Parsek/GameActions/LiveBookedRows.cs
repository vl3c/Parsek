using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// The ledger rows live events booked, and whether the last finished recalculation reached
    /// them. A live event adds its row and recalculates at once; a clock cursor
    /// (<see cref="CareerLedgerClockCursor"/>) that then finds the row between its last cutoff
    /// and the clock would recalculate the same ledger a second time. Bookkeeping about
    /// recalculations only: nothing here changes what one computes, and it is never saved.
    /// </summary>
    internal static class LiveBookedRows
    {
        // Row id -> the number of recalculations finished when the row was booked.
        private static readonly Dictionary<string, int> walkNumberAtBooking =
            new Dictionary<string, int>(StringComparer.Ordinal);
        private static int finishedWalks;
        private static double lastWalkCutoffUT = double.NaN;
        private static int lastWalkLedgerVersion;

        /// <summary>Marks rows just added to the ledger, before their event's own
        /// recalculation runs (or is held by an open <see cref="LiveRecalcBatch"/>).</summary>
        internal static void Note(IReadOnlyList<GameAction> rows)
        {
            if (rows == null)
                return;
            for (int i = 0; i < rows.Count; i++)
                if (rows[i] != null && !string.IsNullOrEmpty(rows[i].ActionId))
                    walkNumberAtBooking[rows[i].ActionId] = finishedWalks;
        }

        /// <summary>A recalculation ran to its end: its cutoff (null: none, every row) and the
        /// ledger version it left.</summary>
        internal static void NoteWalkFinished(double? cutoffUT, int ledgerVersion)
        {
            finishedWalks++;
            lastWalkCutoffUT = cutoffUT ?? double.PositiveInfinity;
            lastWalkLedgerVersion = ledgerVersion;
        }

        /// <summary>True when a live event booked <paramref name="row"/> and the last finished
        /// recalculation ran after that and reached it. A later one at an earlier clock takes
        /// the row out again, and this then answers false.</summary>
        internal static bool IsRecalculated(GameAction row)
        {
            int walkNumber;
            return row != null && row.ActionId != null
                && walkNumberAtBooking.TryGetValue(row.ActionId, out walkNumber)
                && finishedWalks > walkNumber
                && row.UT <= lastWalkCutoffUT;
        }

        /// <summary>True when the last finished recalculation had no cutoff and the ledger has
        /// not changed since.</summary>
        internal static bool LastWalkReachedEveryRow(int ledgerVersion)
        {
            return double.IsPositiveInfinity(lastWalkCutoffUT) && lastWalkLedgerVersion == ledgerVersion;
        }

        internal static void Reset()
        {
            walkNumberAtBooking.Clear();
            finishedWalks = 0;
            lastWalkCutoffUT = double.NaN;
            lastWalkLedgerVersion = 0;
        }
    }
}
