using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek
{
    // The player's own numbers for the Statistics and Records tabs (design 6.1). Its rows are dropped one by one, as the loops' are:
    // no number is worth a flight. A row of an entry this build does not know is kept and read by nobody.
    internal static partial class StandingCodec
    {
        internal const string NodeStats = "STATS";
        internal const string NodeStat = "S";
        /// <summary>The number of the entry's rule.</summary>
        internal const string KeyRule = "r";
        internal const string KeyValue = "v";

        /// <summary>Five times what the longest table has in a game with KSP's own planets.</summary>
        internal const int MaxStatRows = 1000;
        internal const int MaxStatIdLength = 100;
        private const int MaxRule = 9999;

        internal const string ReasonStatRowsFull = "too-many-stat-rows";

        /// <param name="leaveOut">By the row's id; null for none.</param>
        internal static void AddStats(ConfigNode node, IEnumerable<StandingStat> stats, Func<string, bool> leaveOut)
        {
            List<StandingStat> written = stats.Where(stat => leaveOut == null || !leaveOut(stat.Id)).ToList();
            if (written.Count == 0)
                return;
            ConfigNode block = node.AddNode(NodeStats);
            foreach (StandingStat stat in written)
            {
                ConfigNode row = block.AddNode(NodeStat);
                row.AddValue(KeyId, stat.Id);
                row.AddValue(KeyRule, Number(stat.RuleNumber));
                row.AddValue(KeyValue, Number(stat.Value));
                if (!double.IsNaN(stat.UT))
                    row.AddValue(KeyUT, Number(stat.UT));
                AddIfSet(row, KeyRecordingId, stat.RecordingId);
            }
        }

        /// <summary>Whether the row reads back as it is.</summary>
        internal static bool CanWriteStat(StandingStat stat)
        {
            return IsStatId(stat.Id) && stat.RuleNumber >= 1 && stat.RuleNumber <= MaxRule && IsStatValue(stat.Value) && !double.IsInfinity(stat.UT)
                && (stat.RecordingId == null || RaceFileNames.IsSafeSharedId(stat.RecordingId));
        }

        /// <summary>An entry's id, and behind a <see cref="StatTable.NameMark"/> the name of a world or a resource, which a mod may have chosen.</summary>
        internal static bool IsStatId(string id)
        {
            int end = id.IndexOf(StatTable.NameMark);
            string entry = end < 0 ? id : id.Substring(0, end);
            foreach (char c in entry)
            {
                if (!(c >= 'a' && c <= 'z') && !(c >= '0' && c <= '9') && c != '-')
                    return false;
            }
            return entry.Length > 0 && end != id.Length - 1 && id.Length <= MaxStatIdLength && id == id.Trim() && RaceNames.FitsCfgValue(id);
        }

        private static bool IsStatValue(double value) => Math.Abs(value) <= StatUnits.Most;

        /// <summary>Of two rows with one id the first one counts.</summary>
        private static void ReadStats(ConfigNode node, Standing s)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            int rows = 0;
            foreach (ConfigNode row in Rows(node.GetNode(NodeStats), NodeStat))
            {
                if (++rows > MaxStatRows)
                {
                    s.StatsPassedOver.Add(ReasonStatRowsFull);
                    return;
                }
                StandingStat stat;
                string why;
                if (TryReadStat(row, out stat, out why) && (ids.Add(stat.Id) || Refuse(DuplicatePrefix + NodeStat, out why)))
                    s.Stats.Add(stat);
                else
                    s.StatsPassedOver.Add(why);
            }
        }

        private static bool TryReadStat(ConfigNode row, out StandingStat stat, out string reason)
        {
            stat = new StandingStat { UT = double.NaN };
            if (!RaceLinkCodec.TryReadString(row, KeyId, out stat.Id, out reason))
                return false;
            if (!IsStatId(stat.Id))
                return Refuse(UnsafeIdPrefix + KeyId, out reason);
            if (!RaceLinkCodec.TryReadInt(row, KeyRule, out stat.RuleNumber, out reason) || !TryReadNumber(row, KeyValue, out stat.Value, out reason))
                return false;
            if (stat.RuleNumber < 1 || stat.RuleNumber > MaxRule)
                return Bad(KeyRule, out reason);
            if (!IsStatValue(stat.Value))
                return Bad(KeyValue, out reason);
            return (Optional(row, KeyUT) == null || TryReadNumber(row, KeyUT, out stat.UT, out reason))
                && (Optional(row, KeyRecordingId) == null || TryReadId(row, KeyRecordingId, out stat.RecordingId, out reason));
        }
    }
}
