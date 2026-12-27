using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Parsek.TestCommands
{
    /// <summary>
    /// Pure half of <c>ListHandles kind=board</c> (multiplayer T-30): the race's board as the last run
    /// of the exchange worked it out. The applier hands in <see cref="RaceRuntime.Board"/>; the wire
    /// keys, the mark tokens and the one-log-line-per-fact shape live here.
    /// </summary>
    internal static class TestCommandBoardReadback
    {
        /// <summary>Prefix of every per-fact Info line.</summary>
        internal const string BoardLogLinePrefix = "listhandles board";

        /// <summary>Fact word of a player's line.</summary>
        internal const string PlayerFact = "player";

        /// <summary>Fact word of a milestone's line.</summary>
        internal const string RowFact = "row";

        /// <summary>The ladder of a game without a board, and the holder and date of a row nobody holds.</summary>
        internal const string NoneValue = "none";

        internal const string BadDateMark = "bad-date";
        /// <summary>Followed by a colon and why.</summary>
        internal const string UnverifiedMark = "unverified";
        internal const string NotCheckedMark = "not-checked-here";
        /// <summary>A docking that nothing shared shows in orbit.</summary>
        internal const string NotInOrbitMark = "not-in-orbit";
        /// <summary>Followed by a colon and the rival's player id, <c>@</c> and the date they had.</summary>
        internal const string SeenFirstMark = "seen-first";
        internal const string HistoryIncompleteMark = "history-incomplete";
        internal const string AfterTheEndMark = "after-the-end";
        internal const string ArrivedLateMark = "arrived-late";
        internal const string CannotWatchMark = "cannot-watch-here";
        /// <summary>Followed by a colon and the tool's kind.</summary>
        internal const string ToolMark = "tool";
        /// <summary>The test tools in a test game, where the date may score.</summary>
        internal const string TestToolsMark = "test-tools";
        /// <summary>Followed by a colon and the parts' names, with <see cref="ChangedPartWord"/> behind one with changed values.</summary>
        internal const string PartsMark = "parts";
        internal const string ChangedPartWord = "=changed";
        /// <summary>Followed by a colon and the kind of the save's mark, <c>@</c> and its date.</summary>
        internal const string SaveMark = "save-mark";

        /// <summary>The keys of a player line after <c>index=</c>, in the order the line writes them
        /// (each is <c>player&lt;i&gt;</c> + key in the payload).</summary>
        internal static readonly string[] PlayerLogLineKeys = { "id", "name", "seq", "points", "held" };

        /// <summary>The keys of a milestone line after <c>index=</c>, likewise.</summary>
        internal static readonly string[] RowLogLineKeys = { "id", "holders", "names", "ut", "points", "marks", "later" };

        /// <summary>The keys whose value may hold spaces; the line quotes them.</summary>
        private static readonly string[] QuotedKeys = { "name", "names", "marks" };

        /// <summary>
        /// <c>kind=board count=&lt;n&gt; truncated=false ladder=&lt;id&gt; testGame=&lt;b&gt;
        /// players=&lt;p&gt; held=&lt;h&gt;</c>, then <c>player&lt;i&gt;id name seq points held</c> per
        /// player in player id order, then <c>row&lt;j&gt;id holders names ut points marks later</c> per
        /// milestone that some player has a date for, in ladder order. <c>count</c> is the number of
        /// those rows and <c>held</c> the number that has a holder. <c>ut</c> is the earliest date that
        /// counts and <c>points</c> what each holder gets. <c>marks</c> lists every date something is
        /// known about: <c>&lt;player id&gt;@&lt;ut&gt;:&lt;mark&gt;</c>, separated by spaces. <c>later</c> lists
        /// the places behind the first in player order: <c>&lt;player id&gt;:&lt;place&gt;:&lt;points&gt;</c>, separated by commas.
        /// </summary>
        /// <param name="board">Null outside a race, before the first run of the exchange and for an
        /// unknown ladder: <c>ladder=none</c> and no rows.</param>
        internal static List<KeyValuePair<string, string>> BuildPayload(RaceBoard board, RaceManifest race)
        {
            BoardRow[] rows = board == null
                ? new BoardRow[0]
                : board.Rows.Where(r => r.Cells.Any(c => c.Entries.Count > 0)).ToArray();
            int players = board != null ? board.Players.Count : 0;
            var payload = new List<KeyValuePair<string, string>>
            {
                Kv("kind", TestCommandListHandles.BoardKindToken),
                Kv("count", Int(rows.Length)),
                Kv("truncated", "false"),
                Kv("ladder", board != null ? board.LadderId : NoneValue),
                Kv("testGame", race != null && race.TestGame ? "true" : "false"),
                Kv("players", Int(players)),
                Kv("held", Int(rows.Count(r => r.Holders.Count > 0))),
            };
            for (int i = 0; i < players; i++)
            {
                RacePlayerRecord player = board.Players[i];
                string prefix = PlayerFact + Int(i);
                payload.Add(Kv(prefix + "id", player.PlayerId));
                payload.Add(Kv(prefix + "name", player.DisplayName));
                payload.Add(Kv(prefix + "seq", Int(player.Applied != null ? player.Applied.Seq : 0)));
                payload.Add(Kv(prefix + "points", board.Scores[i].ToDisplay()));
                payload.Add(Kv(prefix + "held", Int(board.HeldCounts[i])));
            }
            for (int j = 0; j < rows.Length; j++)
            {
                BoardRow row = rows[j];
                bool held = row.Holders.Count > 0;
                string prefix = RowFact + Int(j);
                payload.Add(Kv(prefix + "id", row.LadderRow.Id));
                payload.Add(Kv(prefix + "holders", held ? string.Join(",", row.Holders.Select(p => board.Players[p].PlayerId)) : NoneValue));
                payload.Add(Kv(prefix + "names", string.Join(",", row.Holders.Select(p => board.Players[p].DisplayName))));
                payload.Add(Kv(prefix + "ut", held ? Ut(row.HeldUT) : NoneValue));
                payload.Add(Kv(prefix + "points", row.Share.ToDisplay()));
                payload.Add(Kv(prefix + "marks", Marks(board, row)));
                payload.Add(Kv(prefix + "later", Later(board, row)));
            }
            return payload;
        }

        private static string Later(RaceBoard board, BoardRow row)
        {
            string later = string.Join(",", Enumerable.Range(0, row.Cells.Length).Where(p => row.Cells[p].PlaceTaken > 1)
                .Select(p => board.Players[p].PlayerId + ":" + Int(row.Cells[p].PlaceTaken) + ":" + row.Cells[p].Points.ToDisplay()));
            return later.Length > 0 ? later : NoneValue;
        }

        private static string Marks(RaceBoard board, BoardRow row)
        {
            var marks = new List<string>();
            for (int player = 0; player < row.Cells.Length; player++)
            {
                foreach (BoardEntry entry in row.Cells[player].Entries)
                {
                    string date = board.Players[player].PlayerId + "@" + Ut(entry.Reached.UT) + ":";
                    if ((entry.Marks & ClaimStatus.BadDate) != 0)
                        marks.Add(date + BadDateMark);
                    if ((entry.Marks & ClaimStatus.Unverified) != 0)
                        marks.Add(date + UnverifiedMark + ":" + entry.Unproved);
                    if ((entry.Marks & ClaimStatus.NotInOrbit) != 0)
                        marks.Add(date + NotInOrbitMark);
                    if (entry.Tool != null)
                        marks.Add(date + ((entry.Marks & ClaimStatus.ToolMarked) != 0 ? ToolMark + ":" + entry.Tool.Value.MarkKind : TestToolsMark));
                    if ((entry.Marks & ClaimStatus.UncountedParts) != 0)
                        marks.Add(date + PartsMark + ":" + string.Join(",", entry.Uncounted.Where(p => p.UT <= entry.Reached.UT)
                            .Select(p => p.Detail + (p.MarkKind == UncountedPathWalk.WhyChanged ? ChangedPartWord : ""))));
                    if ((entry.Marks & ClaimStatus.AfterSaveMark) != 0)
                        marks.Add(date + SaveMark + ":" + entry.SaveMark.Value.MarkKind + "@" + Ut(entry.SaveMark.Value.UT));
                    if ((entry.Marks & ClaimStatus.SeenFirst) != 0)
                        marks.Add(date + SeenFirstMark + ":" + board.Players[entry.SeenFirstOf].PlayerId + "@" + Ut(entry.SeenFirst.Reached.UT));
                    if ((entry.Marks & ClaimStatus.HistoryIncomplete) != 0)
                        marks.Add(date + HistoryIncompleteMark);
                    if ((entry.Marks & ClaimStatus.AfterTheEnd) != 0)
                        marks.Add(date + AfterTheEndMark);
                    if ((entry.Marks & ClaimStatus.ArrivedLate) != 0)
                        marks.Add(date + ArrivedLateMark);
                    if ((entry.Marks & ClaimStatus.NotCheckedHere) != 0)
                        marks.Add(date + NotCheckedMark);
                    if ((entry.Marks & ClaimStatus.CannotWatchHere) != 0)
                        marks.Add(date + CannotWatchMark);
                }
            }
            return string.Join(" ", marks);
        }

        /// <summary>The summary line's tail: <c> ladder=.. testGame=.. players=.. held=..</c>.</summary>
        internal static string SummaryTail(IReadOnlyList<KeyValuePair<string, string>> payload)
        {
            return " ladder=" + Value(payload, "ladder") + " testGame=" + Value(payload, "testGame")
                + " players=" + Value(payload, "players") + " held=" + Value(payload, "held");
        }

        /// <summary>
        /// One Info line per player, then one per listed milestone, read out of the built payload so the
        /// log cannot disagree with the wire: <c>listhandles board player index=&lt;i&gt;
        /// &lt;PlayerLogLineKeys&gt;</c>, <c>listhandles board row index=&lt;j&gt; &lt;RowLogLineKeys&gt;</c>.
        /// Empty for every other family.
        /// </summary>
        internal static List<string> LogLines(IReadOnlyList<KeyValuePair<string, string>> payload, ListHandlesKind kind)
        {
            var lines = new List<string>();
            if (kind != ListHandlesKind.Board || payload == null)
                return lines;
            AddLines(lines, payload, PlayerFact, PlayerLogLineKeys, "players");
            AddLines(lines, payload, RowFact, RowLogLineKeys, "count");
            return lines;
        }

        private static void AddLines(List<string> lines, IReadOnlyList<KeyValuePair<string, string>> payload,
            string fact, string[] keys, string countKey)
        {
            int count = int.Parse(Value(payload, countKey), CultureInfo.InvariantCulture);
            for (int i = 0; i < count; i++)
            {
                var line = new StringBuilder(BoardLogLinePrefix).Append(' ').Append(fact).Append(" index=").Append(Int(i));
                foreach (string key in keys)
                {
                    string quote = QuotedKeys.Contains(key) ? "'" : "";
                    line.Append(' ').Append(key).Append('=').Append(quote)
                        .Append(Value(payload, fact + Int(i) + key)).Append(quote);
                }
                lines.Add(line.ToString());
            }
        }

        private static string Value(IReadOnlyList<KeyValuePair<string, string>> payload, string key)
            => payload.FirstOrDefault(kv => kv.Key == key).Value ?? string.Empty;

        private static string Ut(double ut) => ut.ToString("R", CultureInfo.InvariantCulture);

        private static string Int(int value) => value.ToString(CultureInfo.InvariantCulture);

        private static KeyValuePair<string, string> Kv(string key, string value)
            => new KeyValuePair<string, string>(key, value);
    }
}
