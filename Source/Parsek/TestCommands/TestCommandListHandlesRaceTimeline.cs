using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Parsek.TestCommands
{
    /// <summary>
    /// Pure half of <c>ListHandles kind=racetimeline</c> (multiplayer R7-06): what the Space Race window's
    /// Ranking and Timeline tabs are drawn from, with nothing folded or gathered. The applier hands in the
    /// view the window builds; the wire keys and the one-log-line-per-fact shape live here.
    /// </summary>
    internal static class TestCommandRaceTimelineReadback
    {
        /// <summary>Prefix of every per-fact Info line.</summary>
        internal const string LogLinePrefix = "listhandles racetimeline";

        /// <summary>Fact word of a player's line.</summary>
        internal const string PlayerFact = "player";

        /// <summary>Fact word of a launch's or milestone's line.</summary>
        internal const string EventFact = "event";

        internal const string LaunchWhat = "launch";
        internal const string MilestoneWhat = "milestone";

        /// <summary>The share time of a player who has shared nothing, and the site of a milestone.</summary>
        internal const string NoneValue = "none";

        /// <summary>The keys of a player line after <c>index=</c>, in the order the line writes them
        /// (each is <c>player&lt;i&gt;</c> + key in the payload).</summary>
        internal static readonly string[] PlayerLogLineKeys = { "id", "name", "rank", "points", "day", "synced" };

        /// <summary>The keys of an event line after <c>index=</c>, likewise.</summary>
        internal static readonly string[] EventLogLineKeys = { "day", "player", "what", "id", "place", "points", "ship", "site" };

        /// <summary>The keys whose value may hold spaces; the line quotes them.</summary>
        private static readonly string[] QuotedKeys = { "name", "ship", "site" };

        /// <summary>
        /// <c>kind=racetimeline count=&lt;n&gt; truncated=false today=&lt;day&gt; players=&lt;p&gt;
        /// launches=&lt;l&gt; milestones=&lt;m&gt;</c>, then <c>player&lt;i&gt;id name rank points day synced</c> per
        /// column from the left (<c>rank</c> 0 without a point, <c>day</c> the last one flown, 0 without a flight, <c>synced</c> the
        /// share's UTC time), then <c>event&lt;j&gt;day player what id place points ship site</c> per launch
        /// and milestone by day and column. <c>id</c> is the flight's of a launch and the milestone's.
        /// </summary>
        /// <param name="view">Null outside a race and before the first run of the exchange: no rows.</param>
        internal static List<KeyValuePair<string, string>> BuildPayload(SpaceRaceView view, double nowUT)
        {
            RaceTimeline timeline = view == null ? null : RaceTimeline.Build(view, nowUT, true, new long[0], int.MaxValue);
            var events = new List<string[]>();
            if (timeline != null)
            {
                foreach (TimelineRow row in timeline.Rows.Where(r => r.RowKind == TimelineRowKind.Day))
                {
                    for (int column = 0; column < row.Cells.Length; column++)
                    {
                        string player = view.Players[timeline.Columns[column].Player].PlayerId;
                        foreach (TimelineItem item in row.Cells[column].Items)
                            AddEvents(events, item, player);
                    }
                }
            }
            int players = timeline == null ? 0 : timeline.Columns.Count;
            var payload = new List<KeyValuePair<string, string>>
            {
                Kv("kind", TestCommandListHandles.RaceTimelineKindToken),
                Kv("count", Int(events.Count)),
                Kv("truncated", "false"),
                Kv("today", Int(timeline == null ? 0 : timeline.Today)),
                Kv("players", Int(players)),
                Kv("launches", Int(events.Count(e => e[2] == LaunchWhat))),
                Kv("milestones", Int(events.Count(e => e[2] == MilestoneWhat))),
            };
            for (int i = 0; i < players; i++)
            {
                RaceColumn column = timeline.Columns[i];
                RacePlayerBlock player = view.Players[column.Player];
                Add(payload, PlayerFact + Int(i), PlayerLogLineKeys, new[]
                {
                    player.PlayerId, player.DisplayName, Int(column.Rank), player.Points.ToDisplay(), Int(player.IsLocal ? timeline.Today : player.HasFlown ? player.Frontier.Day : 0),
                    player.SharedAt == null ? NoneValue
                        : player.SharedAt.Value.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
                });
            }
            for (int j = 0; j < events.Count; j++)
                Add(payload, EventFact + Int(j), EventLogLineKeys, events[j]);
            return payload;
        }

        private static void AddEvents(List<string[]> events, TimelineItem item, string player)
        {
            if (item.Date != null)
                events.Add(new[]
                {
                    Int(item.Date.When.Day), player, MilestoneWhat, item.Date.Row.LadderRow.Id, Int(item.Date.PlaceTaken), item.Date.Points.ToDisplay(),
                    item.Date.ShipName ?? NoneValue, NoneValue,
                });
            foreach (RaceLaunchView launch in item.Launches ?? new List<RaceLaunchView>())
                events.Add(new[]
                    { Int(launch.When.Day), player, LaunchWhat, launch.Flight.Id, "0", default(RacePoints).ToDisplay(), launch.ShipName ?? NoneValue, launch.Flight.LaunchSite });
        }

        /// <summary>The summary line's tail: <c> today=.. players=.. launches=.. milestones=..</c>.</summary>
        internal static string SummaryTail(IReadOnlyList<KeyValuePair<string, string>> payload)
        {
            return string.Concat(new[] { "today", "players", "launches", "milestones" }.Select(key => " " + key + "=" + Value(payload, key)));
        }

        /// <summary>
        /// One Info line per column, then one per launch and milestone, read out of the built payload so the log
        /// cannot disagree with the wire. Empty for every other family.
        /// </summary>
        internal static List<string> LogLines(IReadOnlyList<KeyValuePair<string, string>> payload, ListHandlesKind kind)
        {
            var lines = new List<string>();
            if (kind != ListHandlesKind.RaceTimeline || payload == null)
                return lines;
            AddLines(lines, payload, PlayerFact, PlayerLogLineKeys, "players");
            AddLines(lines, payload, EventFact, EventLogLineKeys, "count");
            return lines;
        }

        private static void AddLines(List<string> lines, IReadOnlyList<KeyValuePair<string, string>> payload,
            string fact, string[] keys, string countKey)
        {
            // By key once: a long game has hundreds of launches.
            var values = payload.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
            int count = int.Parse(values[countKey], CultureInfo.InvariantCulture);
            for (int i = 0; i < count; i++)
            {
                var line = new StringBuilder(LogLinePrefix).Append(' ').Append(fact).Append(" index=").Append(Int(i));
                foreach (string key in keys)
                {
                    string quote = QuotedKeys.Contains(key) ? "'" : "";
                    line.Append(' ').Append(key).Append('=').Append(quote).Append(values[fact + Int(i) + key]).Append(quote);
                }
                lines.Add(line.ToString());
            }
        }

        private static void Add(List<KeyValuePair<string, string>> payload, string prefix, string[] keys, string[] values)
        {
            for (int i = 0; i < keys.Length; i++)
                payload.Add(Kv(prefix + keys[i], values[i]));
        }

        private static string Value(IReadOnlyList<KeyValuePair<string, string>> payload, string key)
            => payload.FirstOrDefault(kv => kv.Key == key).Value ?? string.Empty;

        private static string Int(long value) => value.ToString(CultureInfo.InvariantCulture);

        private static KeyValuePair<string, string> Kv(string key, string value)
            => new KeyValuePair<string, string>(key, value);
    }
}
