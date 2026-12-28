using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// The dates of the ladder's sets (design 7.9): "all moons", "flags on 5 worlds". No player's file names one; it is worked out from
    /// the dates that score, and has the date and the flight of the part that completes it.
    /// </summary>
    internal static class RaceSets
    {
        /// <summary>Puts one player's sets into the rows.</summary>
        /// <param name="rows">With every date's own marks on it, in the order of <paramref name="ladder"/>.</param>
        internal static void Enter(BoardRow[] rows, int player, RaceLadder ladder)
        {
            foreach (BoardRow row in rows)
            {
                if (row.LadderRow.IsSet)
                    row.Cells[player].Entries.AddRange(Completed(row.LadderRow, rows, player, ladder));
            }
        }

        /// <summary>
        /// Earliest first. An earlier part that was shared later moves the set, and the date it had before stays on record, as every
        /// other milestone's does: "no retakes" goes by when a date was first shared (<see cref="NoRetakes"/>).
        /// </summary>
        private static List<BoardEntry> Completed(LadderMilestone set, BoardRow[] rows, int player, RaceLadder ladder)
        {
            var parts = new Dictionary<string, int>(StringComparer.Ordinal);
            var from = new SortedSet<int>();
            for (int part = 0; part < set.Parts.Count; part++)
            {
                foreach (string stockId in set.Parts[part])
                {
                    int row;
                    parts.Add(stockId, part);
                    if (ladder.TryGetRow(stockId, out row))
                        from.Add(row);
                }
            }
            var scoring = new List<BoardEntry>();
            foreach (int row in from)
                scoring.AddRange(rows[row].Cells[player].Entries.FindAll(e => e.Scores && parts.ContainsKey(e.Reached.MilestoneId)));
            scoring.Sort((a, b) => a.Reached.Since != b.Reached.Since ? a.Reached.Since.CompareTo(b.Reached.Since) : InOrder(a, b));

            var sets = new List<BoardEntry>();
            var earliest = new BoardEntry[set.Parts.Count];
            for (int i = 0; i < scoring.Count; i++)
            {
                BoardEntry entry = scoring[i];
                int part = parts[entry.Reached.MilestoneId];
                if (earliest[part] == null || InOrder(entry, earliest[part]) < 0)
                    earliest[part] = entry;
                bool shareGoesOn = i + 1 < scoring.Count && scoring[i + 1].Reached.Since == entry.Reached.Since;
                List<BoardEntry> done = shareGoesOn ? null : new List<BoardEntry>(Array.FindAll(earliest, e => e != null));
                if (done == null || done.Count < set.PartsNeeded)
                    continue;
                done.Sort(InOrder);
                BoardEntry last = done[set.PartsNeeded - 1];
                if (sets.Count == 0 || sets[0].Reached.UT != last.Reached.UT)
                    sets.Insert(0, Of(set, last, entry.Reached.Since));
            }
            return sets;
        }

        private static BoardEntry Of(LadderMilestone set, BoardEntry last, int since)
        {
            return new BoardEntry(new StandingMilestone { MilestoneId = set.Id, UT = last.Reached.UT, RecordingId = last.Reached.RecordingId, Since = since })
            {
                Marks = last.Marks, Tool = last.Tool,
            };
        }

        /// <summary>One order on every PC.</summary>
        private static int InOrder(BoardEntry a, BoardEntry b)
        {
            int order = a.Reached.UT.CompareTo(b.Reached.UT);
            if (order == 0)
                order = string.CompareOrdinal(a.Reached.MilestoneId, b.Reached.MilestoneId);
            return order != 0 ? order : string.CompareOrdinal(a.Reached.RecordingId, b.Reached.RecordingId);
        }
    }
}
