using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Parsek
{
    // The player's own numbers in the next standing (plan R9, section 2). They never hold a share back: what cannot be worked out now
    // stays as it was last shared.
    internal static partial class RaceSync
    {
        /// <summary>
        /// Gives the next standing its numbers. Beside those of the state these of the newest standing stay: of an entry that could not be
        /// asked, and while a mission is carried what that mission may have brought, so that one damaged file takes nothing away: a record
        /// that one of its flights holds, and what adds up over the flights, each where the new one is not better.
        /// </summary>
        /// <param name="next">With its flights, the carried ones too.</param>
        /// <returns>How many are repeated.</returns>
        private static int NextStats(Standing next, OwnStats own, CarriedRows carried, Standing latest)
        {
            var rows = new Dictionary<string, StandingStat>(StringComparer.Ordinal);
            foreach (StandingStat row in own.Rows)
                rows[row.Id] = row;
            int repeated = 0;
            foreach (StandingStat last in latest?.Stats ?? new List<StandingStat>())
            {
                StatEntry entry = StatTable.Of(last.Id);
                if (entry == null || !IsShownIn(next.Recordings, last))
                    continue;
                if (!own.NotAsked.Contains(entry.Id) && (!MayBeOf(carried, entry, last) || IsMade(rows, entry, last)))
                    continue;
                rows[last.Id] = last;
                repeated++;
            }
            next.Stats.AddRange(rows.Values);
            next.Stats.Sort(StandingStat.Compare);
            return repeated;
        }

        /// <summary>Whether a carried mission may have a part in the number.</summary>
        private static bool MayBeOf(CarriedRows carried, StatEntry entry, StandingStat last)
        {
            return carried.Trees.Count > 0 && (entry.IsTotal || entry.AddsUp || carried.Recordings.Exists(r => r.Id == last.RecordingId));
        }

        /// <summary>Whether what can be read now has a number that is as good; of another rule any will do.</summary>
        private static bool IsMade(Dictionary<string, StandingStat> rows, StatEntry entry, StandingStat last)
        {
            StandingStat now;
            return rows.TryGetValue(last.Id, out now) && (now.RuleNumber != last.RuleNumber || !entry.GoesBefore(last, now));
        }

        /// <summary>A total always; a record while its flight is there with its date.</summary>
        private static bool IsShownIn(List<StandingRecording> recordings, StandingStat row)
        {
            return row.RecordingId == null || recordings.Exists(r => r.Id == row.RecordingId
                && r.StartUT - FlightCover.SlackSeconds <= row.UT && row.UT <= r.EndUT + FlightCover.SlackSeconds);
        }

        private static void LogStats(Standing next, int repeated, OwnStats own)
        {
            ParsekLog.Info("RaceStats", string.Format(CultureInfo.InvariantCulture, "own numbers: seq={0} rows={1} repeated={2} notAsked={3}",
                next.Seq, next.Stats.Count, repeated, own.NotAsked.Count == 0 ? "none"
                : own.NotAsked.Count.ToString(CultureInfo.InvariantCulture) + " (" + string.Join(",", own.NotAsked.Take(3)) + (own.NotAsked.Count > 3 ? ",..." : "") + ")"));
        }
    }
}
