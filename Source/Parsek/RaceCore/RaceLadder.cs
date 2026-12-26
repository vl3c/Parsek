using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>One row of a ladder: a first a player can hold, and what it is worth.</summary>
    internal sealed class LadderMilestone
    {
        /// <summary>The first of <see cref="StockIds"/>; unique in its ladder.</summary>
        internal readonly string Id;

        /// <summary>
        /// The milestone ids that reach the row, whichever came first, spelled as the ledger holds them
        /// (<c>GameStateRecorder.QualifyMilestoneId</c>): <c>Mun/Landing</c>, <c>ReachedSpace</c>.
        /// </summary>
        internal readonly IReadOnlyList<string> StockIds;

        /// <summary>Whole points; a shared first splits them exactly (design 7.8).</summary>
        internal readonly int Points;

        /// <summary>A date counts only with <see cref="StandingMilestone.InOrbit"/>.</summary>
        internal readonly bool OnlyInOrbit;

        internal LadderMilestone(int points, params string[] stockIds) : this(points, false, stockIds)
        {
        }

        private LadderMilestone(int points, bool onlyInOrbit, string[] stockIds)
        {
            Id = stockIds[0];
            StockIds = Array.AsReadOnly(stockIds);
            Points = points;
            OnlyInOrbit = onlyInOrbit;
        }

        internal static LadderMilestone InOrbitOnly(int points, string stockId)
        {
            return new LadderMilestone(points, true, new[] { stockId });
        }
    }

    /// <summary>
    /// A ladder this build can score a race by (design 7.9). A race keeps the ladder it was created
    /// with, so a retune ships as a new table under a new id and never as an edit of a shipped one.
    /// </summary>
    internal sealed class RaceLadder
    {
        private static readonly RaceLadder Standard1 = new RaceLadder(LadderStandard1.Rows);

        /// <summary>In the order a board lists them.</summary>
        internal readonly IReadOnlyList<LadderMilestone> Rows;

        private readonly Dictionary<string, int> rowOf = new Dictionary<string, int>(StringComparer.Ordinal);

        private RaceLadder(IReadOnlyList<LadderMilestone> rows)
        {
            Rows = rows;
            for (int row = 0; row < rows.Count; row++)
            {
                foreach (string stockId in rows[row].StockIds)
                    rowOf.Add(stockId, row);
            }
        }

        /// <summary>False for a race whose ladder a newer build brought.</summary>
        internal static bool IsKnown(string ladderId)
        {
            return TryGet(ladderId, out _);
        }

        internal static bool TryGet(string ladderId, out RaceLadder ladder)
        {
            ladder = ladderId == RaceFormat.LadderStandard1 ? Standard1 : null;
            return ladder != null;
        }

        /// <summary>The place in <see cref="Rows"/> of the row a stock milestone reaches; false for one outside the ladder.</summary>
        internal bool TryGetRow(string stockId, out int row)
        {
            return rowOf.TryGetValue(stockId, out row);
        }

        /// <summary>The body in a stock milestone id; null for one that names none (<c>ReachedSpace</c>).</summary>
        internal static string BodyOf(string stockId)
        {
            int end = stockId.IndexOf('/');
            return end < 0 ? null : stockId.Substring(0, end);
        }
    }
}
