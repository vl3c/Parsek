using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Parsek
{
    /// <summary>What one player shared of one entry.</summary>
    internal sealed class StatCell
    {
        internal readonly StandingStat Shared;
        /// <summary>The marks of the date, as a milestone's has them; null for a total.</summary>
        internal BoardEntry Claim;
        /// <summary>Another player's row goes by a newer rule: another version of Parsek wrote this one, and it holds nothing.</summary>
        internal bool HasOlderRule;
        /// <summary>It can hold the record: a milestone of that flight at that date would score.</summary>
        internal bool Counts;
        /// <summary>The ship of the flight, not made safe to show; null when nothing says it.</summary>
        internal string ShipName;

        internal StatCell(StandingStat shared)
        {
            Shared = shared;
        }
    }

    /// <summary>One entry, or one row of an entry that has many.</summary>
    internal sealed class StatLine
    {
        internal readonly StatEntry Entry;
        /// <summary>The world, or the name of an entry with a row for each; null for an entry of one row.</summary>
        internal readonly string Name;
        /// <summary>One per player, in the order of <see cref="StatBoard.PlayerIds"/>; null where they shared none.</summary>
        internal readonly StatCell[] Cells;
        /// <summary>Places in <see cref="StatBoard.PlayerIds"/>: more than one with the same value at the same second. Empty for a total.</summary>
        internal readonly List<int> Holders = new List<int>();

        /// <summary>Nobody knows yet whether there can be a number at all (<see cref="StatEntry.NeedsSea"/>).</summary>
        internal bool IsUnsure;

        /// <summary><see cref="StatEntry.OutOf"/> of this game; 0 where it has no end.</summary>
        internal int OutOf;

        internal StatLine(StatEntry entry, string name, int players)
        {
            Entry = entry;
            Name = name;
            Cells = new StatCell[players];
        }

        internal string RowId => Entry.RowId(Name);
        internal string World => Entry.ForWorld != null ? Name : null;
        /// <summary>What the line is called. One of an entry of worlds stands under its world.</summary>
        internal string Title => Entry.Names != null ? Name : Entry.Title;
    }

    /// <summary>
    /// The Statistics and Records tabs (design 7.13): every player's numbers side by side, and who holds which record. It reads the
    /// standings that <see cref="RaceBoard"/> reads, by the same rules on every PC, so the same files name the same holders everywhere,
    /// also where the players have unlike versions of Parsek: the newest rule among the rows that count competes, whoever reads them.
    /// </summary>
    internal sealed class StatBoard
    {
        /// <summary>In the order of <see cref="RacePlayerRecords.Build"/>, which the board has too.</summary>
        internal readonly string[] PlayerIds;
        /// <summary>In the order of the table, of an entry of a world outward from the sun, of one with names by the name.</summary>
        internal readonly IReadOnlyList<StatLine> Lines;
        /// <summary>One per player: the records held, shared ones too, without the milestones and the hall of shame.</summary>
        internal readonly int[] HeldCounts;
        /// <summary>
        /// One per player: their flights were counted, so what they have no number of they never did. False while their PC still reads
        /// them, and for a player whose Parsek shares none.
        /// </summary>
        internal readonly bool[] FlightsCounted;

        private readonly RaceManifest race;
        private readonly Standing[] standings;

        private StatBoard(RaceManifest race, IReadOnlyList<RacePlayerRecord> players, List<StatLine> lines)
        {
            this.race = race;
            PlayerIds = players.Select(p => p.PlayerId).ToArray();
            standings = players.Select(p => p.Applied).ToArray();
            Lines = lines.AsReadOnly();
            HeldCounts = new int[players.Count];
            FlightsCounted = new bool[players.Count];
        }

        /// <summary>The board of these standings; <paramref name="before"/> itself while they are the ones it was made of.</summary>
        /// <param name="before">May be null.</param>
        internal static StatBoard Next(StatBoard before, RaceManifest race, IReadOnlyList<RacePlayerRecord> players)
        {
            return before != null && before.race == race && before.standings.SequenceEqual(players.Select(p => p.Applied))
                && before.PlayerIds.SequenceEqual(players.Select(p => p.PlayerId)) ? before : Compute(race, players);
        }

        /// <param name="players">In the order of <see cref="RacePlayerRecords.Build"/>.</param>
        /// <param name="table">Null for <see cref="StatTable.Entries"/>.</param>
        internal static StatBoard Compute(RaceManifest race, IReadOnlyList<RacePlayerRecord> players, IReadOnlyList<StatEntry> table = null)
        {
            List<StatLine> lines = LinesOf(table ?? StatTable.Entries, race, players);
            var board = new StatBoard(race, players, lines);
            for (int player = 0; player < players.Count; player++)
            {
                if (players[player].Applied != null)
                    board.Enter(player, players[player]);
            }
            lines.RemoveAll(line => line.IsUnsure && Array.TrueForAll(line.Cells, cell => cell == null));
            foreach (StatLine line in lines)
                board.Award(line);
            return board;
        }

        private static List<StatLine> LinesOf(IReadOnlyList<StatEntry> table, RaceManifest race, IReadOnlyList<RacePlayerRecord> players)
        {
            var lines = new List<StatLine>();
            IReadOnlyList<StatWorld> worlds = null;
            foreach (StatEntry entry in table)
            {
                if (entry.NeedsWorlds != null && !entry.IsIn(worlds = worlds ?? StatWorld.AllOf(race)))
                    continue;
                if (entry.ForWorld != null)
                    lines.AddRange((worlds = worlds ?? StatWorld.AllOf(race)).Where(entry.ForWorld)
                        .Select(w => new StatLine(entry, w.Name, players.Count) { IsUnsure = entry.NeedsSea && !w.HasSea }));
                else if (entry.Names != null)
                    lines.AddRange(NamesIn(entry, players).Select(name => new StatLine(entry, name, players.Count)));
                else
                    lines.Add(new StatLine(entry, null, players.Count) { OutOf = entry.OutOf?.Invoke(worlds = worlds ?? StatWorld.AllOf(race)) ?? 0 });
            }
            return lines;
        }

        /// <summary>Every name that a player has a row of.</summary>
        private static IEnumerable<string> NamesIn(StatEntry entry, IReadOnlyList<RacePlayerRecord> players)
        {
            string head = entry.RowId("");
            return players.Where(p => p.Applied != null).SelectMany(p => p.Applied.Stats).Where(row => row.Id.StartsWith(head, StringComparison.Ordinal))
                .Select(row => row.Id.Substring(head.Length)).Distinct(StringComparer.Ordinal).OrderBy(name => name, StringComparer.Ordinal).ToList();
        }

        private void Enter(int player, RacePlayerRecord record)
        {
            var rows = new Dictionary<string, StandingStat>(StringComparer.Ordinal);
            foreach (StandingStat row in record.Applied.Stats)
                rows[row.Id] = row;
            var claims = new List<BoardEntry>();
            foreach (StatLine line in Lines)
            {
                StandingStat row;
                if (!rows.TryGetValue(line.RowId, out row))
                    continue;
                StatCell cell = line.Cells[player] = new StatCell(row);
                // A total is shared with a 0 too.
                FlightsCounted[player] |= line.Entry.IsTotal && line.Entry.ReadsShips;
                if (line.Entry.IsTotal)
                    continue;
                cell.Claim = new BoardEntry(new StandingMilestone { MilestoneId = row.Id, UT = row.UT, RecordingId = row.RecordingId });
                cell.ShipName = RaceBoardPresentation.ShipOf(record, row.RecordingId);
                claims.Add(cell.Claim);
            }
            RaceBoard.CheckClaims(record, claims, race.TestGame);
            foreach (StatLine line in Lines)
            {
                StatCell cell = line.Cells[player];
                if (cell?.Claim != null)
                    cell.Counts = cell.Claim.Scores;
            }
        }

        /// <summary>The best value by the newest rule holds it; of equal ones the earliest, and all of the same second.</summary>
        private void Award(StatLine line)
        {
            bool isTotal = line.Entry.IsTotal;
            List<StatCell> competing = line.Cells.Where(c => c != null && (isTotal || c.Counts)).ToList();
            if (competing.Count == 0)
                return;
            int newest = competing.Max(c => c.Shared.RuleNumber);
            foreach (StatCell cell in line.Cells)
            {
                if (cell != null)
                    cell.HasOlderRule = cell.Shared.RuleNumber < newest;
            }
            if (isTotal)
                return;
            competing.RemoveAll(c => c.HasOlderRule);
            StatCell best = competing[0];
            foreach (StatCell cell in competing)
            {
                if (line.Entry.GoesBefore(cell.Shared, best.Shared))
                    best = cell;
            }
            for (int player = 0; player < line.Cells.Length; player++)
            {
                StatCell cell = line.Cells[player];
                if (cell == null || !competing.Contains(cell) || cell.Shared.Value != best.Shared.Value
                    || !RaceCalendar.SameSecond(cell.Shared.UT, best.Shared.UT))
                    continue;
                line.Holders.Add(player);
                if (line.Entry.IsARecord)
                    HeldCounts[player]++;
            }
        }

        /// <summary>The held records, each with its value and its holders: two boards with one text name the same ones.</summary>
        internal string HoldersText()
        {
            var text = new StringBuilder();
            foreach (StatLine line in Lines.Where(l => l.Holders.Count > 0))
                text.Append(text.Length > 0 ? " " : "").Append(line.RowId).Append('=')
                    .Append(string.Join(",", line.Holders.Select(p => PlayerIds[p]))).Append('@')
                    .Append(line.Cells[line.Holders[0]].Shared.Value.ToString("R", CultureInfo.InvariantCulture));
            return text.ToString();
        }

        /// <summary>One line for the log.</summary>
        internal string Describe()
        {
            List<StatCell> cells = Lines.SelectMany(l => l.Cells).Where(c => c != null).ToList();
            string held = HoldersText();
            return string.Format(CultureInfo.InvariantCulture, "Records compared: players={0} lines={1} numbers={2} notCounting={3} olderRule={4} held {5}",
                PlayerIds.Length, Lines.Count, cells.Count, cells.Count(c => c.Claim != null && !c.Counts), cells.Count(c => c.HasOlderRule),
                held.Length > 0 ? held : "none");
        }

        /// <summary>For the log: one line for each player with rows that could not be read.</summary>
        internal IEnumerable<string> PassedOver()
        {
            for (int player = 0; player < standings.Length; player++)
            {
                List<string> why = standings[player]?.StatsPassedOver;
                if (why?.Count > 0)
                    yield return string.Format(CultureInfo.InvariantCulture, "numbers passed over: player={0} count={1} reasons={2}", PlayerIds[player],
                        why.Count, string.Join(",", why.Distinct(StringComparer.Ordinal).Take(5)));
            }
        }
    }
}
