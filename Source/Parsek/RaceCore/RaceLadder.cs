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

        internal LadderMilestone(int points, params string[] stockIds)
        {
            Id = stockIds[0];
            StockIds = System.Array.AsReadOnly(stockIds);
            Points = points;
        }
    }

    /// <summary>
    /// The ladders this build can score a race by (design 7.9). A race keeps the ladder it was created
    /// with, so a retune ships as a new table under a new id and never as an edit of a shipped one.
    /// </summary>
    internal static class RaceLadder
    {
        /// <summary>False for a race whose ladder a newer build brought.</summary>
        internal static bool IsKnown(string ladderId)
        {
            return ladderId == RaceFormat.LadderStandard1;
        }
    }
}
