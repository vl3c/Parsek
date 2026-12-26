using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// The house rule "no retakes" (design 7.11): a player cannot take a first with a flight that was first
    /// shared after their game had seen a rival's real, clean one; its place is behind every date seen by then.
    /// It goes by what the standings say was seen, never by a clock, so every PC comes to the same answer.
    /// </summary>
    internal static class NoRetakes
    {
        /// <summary>
        /// Marks the dates that are blocked. Whether a rival's date blocks is asked of the date alone, also of
        /// one that is itself blocked: so no chain of other players' standings decides anything, and nothing can
        /// go in circles.
        /// </summary>
        /// <param name="rows">With every date's own marks on it.</param>
        internal static void Apply(IReadOnlyList<RacePlayerRecord> players, BoardRow[] rows)
        {
            var blocked = new List<BoardEntry>();
            foreach (BoardRow row in rows)
            {
                for (int player = 0; player < players.Count; player++)
                {
                    foreach (BoardEntry entry in row.Cells[player].Entries)
                    {
                        if (entry.Scores && IsBlocked(entry, player, row, players))
                            blocked.Add(entry);
                    }
                }
            }
            foreach (BoardEntry entry in blocked)
                entry.Marks |= ClaimStatus.SeenFirst;
        }

        private static bool IsBlocked(BoardEntry entry, int player, BoardRow row, IReadOnlyList<RacePlayerRecord> players)
        {
            Standing first = null;
            for (int rival = 0; rival < players.Count; rival++)
            {
                if (rival == player || !row.Cells[rival].Entries.Exists(e => e.Scores))
                    continue;
                first = first ?? players[player].StandingOf(entry.Reached.Since);
                if (first == null)
                {
                    entry.Marks |= ClaimStatus.HistoryIncomplete;
                    return false;
                }
                int seen;
                if (!first.Seen.TryGetValue(players[rival].PlayerId, out seen))
                    continue;
                BoardEntry known = row.Cells[rival].Entries.Find(e => e.Scores && e.Reached.Since <= seen);
                if (known == null)
                    continue;
                entry.SeenUT = Math.Max(entry.SeenUT, known.Reached.UT);
                if (entry.SeenFirst != null)
                    continue;
                entry.SeenFirst = known;
                entry.SeenFirstOf = rival;
            }
            return entry.SeenFirst != null;
        }
    }
}
