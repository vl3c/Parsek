using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek
{
    /// <summary>
    /// Every number of the Statistics and Records tabs, in the order the tabs show them (plan R9, sections 2 and 4). To take an
    /// entry out is to delete its row here and its test: nothing else names one.
    /// </summary>
    internal static class StatTable
    {
        /// <summary>Between an entry's id and its world in the id of a row.</summary>
        internal const char WorldMark = '/';

        internal static readonly IReadOnlyList<StatEntry> Entries = Array.AsReadOnly(new[]
        {
            // Statistics: how many times.
            new StatEntry("launches", StatTab.Statistics, null, "Launches", StatUnit.Count, StatBest.None, 1,
                "How many ships the player launched. A launch that does not score is not counted.",
                StatRules.Launches),
            new StatEntry("flags", StatTab.Statistics, null, "Flags planted", StatUnit.Count, StatBest.None, 1,
                "How many flags the player's kerbals planted, those that were taken away again too.",
                StatRules.FlagsPlanted),
            new StatEntry("anomalies", StatTab.Statistics, null, "Anomalies discovered", StatUnit.Count, StatBest.None, 1,
                "How many anomalies the player found, each once. Nobody is told which ones.",
                StatRules.AnomaliesFound),

            // Records: the best single one.
            new StatEntry("most-anomalies", StatTab.Records, StatGroups.Explored, "Most anomalies", StatUnit.Count, StatBest.Most, 1,
                "The player who found the most anomalies on all worlds together. Of two with the same number, the one who had it first.",
                StatRules.MostAnomalies, addsUp: true),
        });

        private static readonly Dictionary<string, StatEntry> ById = Entries.ToDictionary(e => e.Id, StringComparer.Ordinal);

        /// <summary>The entry of a row of a standing; null for one that this build does not know.</summary>
        internal static StatEntry Of(string rowId)
        {
            int end = rowId.IndexOf(WorldMark);
            StatEntry entry;
            return ById.TryGetValue(end < 0 ? rowId : rowId.Substring(0, end), out entry) && end < 0 == (entry.ForWorld == null) ? entry : null;
        }

        /// <summary><see cref="StatEntry.ChangesWithRivals"/> of a row of a standing.</summary>
        internal static bool IsNoNews(string rowId) => Of(rowId)?.ChangesWithRivals == true;
    }
}
