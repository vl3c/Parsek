using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>One row of a ladder: a first a player can hold, and what it is worth.</summary>
    internal sealed class LadderMilestone
    {
        /// <summary>The first of <see cref="StockIds"/>, or a name of its own (<see cref="LadderAchievements"/>); unique in its ladder.</summary>
        internal readonly string Id;

        /// <summary>
        /// The milestone ids that reach the row, whichever came first, spelled as the ledger holds them
        /// (<c>GameStateRecorder.QualifyMilestoneId</c>): <c>Mun/Landing</c>, <c>ReachedSpace</c>. Empty for a set.
        /// </summary>
        internal readonly IReadOnlyList<string> StockIds;

        /// <summary>Whole points; a shared first splits them exactly (design 7.8).</summary>
        internal readonly int Points;

        /// <summary>A date counts only with <see cref="StandingMilestone.InOrbit"/>.</summary>
        internal readonly bool OnlyInOrbit;

        /// <summary>
        /// Of a set (<see cref="RaceSets"/>): what it is made of, for each part the milestone ids that reach it, whichever came first.
        /// They are ids of other rows. Empty for any other row.
        /// </summary>
        internal readonly IReadOnlyList<string[]> Parts;

        /// <summary>So many of <see cref="Parts"/> complete the set.</summary>
        internal readonly int PartsNeeded;

        internal bool IsSet => Parts.Count > 0;

        internal LadderMilestone(int points, params string[] stockIds) : this(stockIds[0], points, false, stockIds, new string[0][], 0)
        {
        }

        private LadderMilestone(string id, int points, bool onlyInOrbit, string[] stockIds, string[][] parts, int partsNeeded)
        {
            Id = id;
            StockIds = Array.AsReadOnly(stockIds);
            Points = points;
            OnlyInOrbit = onlyInOrbit;
            Parts = Array.AsReadOnly(parts);
            PartsNeeded = partsNeeded;
        }

        internal static LadderMilestone InOrbitOnly(int points, string stockId)
        {
            return new LadderMilestone(stockId, points, true, new[] { stockId }, new string[0][], 0);
        }

        internal static LadderMilestone Named(string id, int points, params string[] stockIds)
        {
            return new LadderMilestone(id, points, false, stockIds, new string[0][], 0);
        }

        internal static LadderMilestone Set(string id, int points, int partsNeeded, IEnumerable<string[]> parts)
        {
            return new LadderMilestone(id, points, false, new string[0], new List<string[]>(parts).ToArray(), partsNeeded);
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

        /// <summary>The ladder this one is with the rows of a game's own planets behind it; null for a table of the build.</summary>
        internal readonly RaceLadder Base;

        private RaceLadder(IReadOnlyList<LadderMilestone> rows, RaceLadder baseLadder = null)
        {
            Base = baseLadder;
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

        /// <summary>
        /// The ladder of a game: the one it names and, with a planet mod, the rows of the planets that mod adds (design 7.9).
        /// They are worked out from the game's own content table, which is one file for all its players, and never from what is
        /// installed here. A game whose table is not known here is refused before it has a board.
        /// </summary>
        internal static bool TryGet(RaceManifest race, out RaceLadder ladder)
        {
            RaceContentTable table;
            if (!TryGet(race.LadderId, out ladder))
                return false;
            if (RaceGameTable.IsGameId(race.ContentTableId) && RaceContentTables.TryGet(race.ContentTableId, out table))
                ladder = table.LadderOver(ladder);
            return true;
        }

        internal RaceLadder With(IReadOnlyCollection<LadderMilestone> more)
        {
            var rows = new List<LadderMilestone>(Rows);
            rows.AddRange(more);
            return new RaceLadder(rows.AsReadOnly(), this);
        }

        /// <summary>The place in <see cref="Rows"/> of the row a stock milestone reaches; false for one outside the ladder.</summary>
        internal bool TryGetRow(string stockId, out int row)
        {
            return rowOf.TryGetValue(stockId, out row);
        }

        /// <summary>The body in a stock milestone id or a row's; null for one that names none (<c>ReachedSpace</c>).</summary>
        internal static string BodyOf(string stockId)
        {
            int end = stockId.IndexOf('/');
            return end < 0 ? null : stockId.Substring(0, end);
        }
    }
}
