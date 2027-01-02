using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek
{
    /// <summary>The numbers of this PC's player, worked out by <see cref="StatTable"/> from his own facts.</summary>
    internal sealed class OwnStats
    {
        internal static readonly OwnStats Nothing = new OwnStats(new StandingStat[0], new string[0]);

        /// <summary>One for each entry, and world, that has a value.</summary>
        internal readonly IReadOnlyList<StandingStat> Rows;
        /// <summary>The ids of the entries that could not be asked now. What was shared of them last stays.</summary>
        internal readonly ICollection<string> NotAsked;

        internal OwnStats(IReadOnlyList<StandingStat> rows, ICollection<string> notAsked)
        {
            Rows = rows;
            NotAsked = notAsked;
        }

        /// <param name="calendar">The game's, which the lengths of time are rounded in.</param>
        /// <param name="table">Null for <see cref="StatTable.Entries"/>.</param>
        internal static OwnStats Ask(OwnFacts facts, IReadOnlyList<StatWorld> worlds, GameCalendar calendar, IReadOnlyList<StatEntry> table = null)
        {
            var rows = new List<StandingStat>();
            var notAsked = new List<string>();
            foreach (StatEntry entry in table ?? StatTable.Entries)
            {
                if (!entry.IsIn(worlds))
                    continue;
                if (entry.ReadsShips && facts.Ships == null || entry.ChangesWithRivals && facts.TheirFlags == null)
                {
                    notAsked.Add(entry.Id);
                    continue;
                }
                int before = rows.Count;
                try
                {
                    Ask(entry, facts, worlds, calendar, rows);
                }
                // One rule that fails must not keep the flights from being shared.
                catch (Exception fault)
                {
                    rows.RemoveRange(before, rows.Count - before);
                    notAsked.Add(entry.Id);
                    ParsekLog.WarnRateLimited("RaceStats", "fault " + entry.Id, "entry not worked out: id=" + entry.Id + " fault="
                        + fault.GetType().Name + ": " + fault.Message);
                }
            }
            return new OwnStats(rows.AsReadOnly(), notAsked.AsReadOnly());
        }

        /// <summary>Both together: each entry is asked in one of the two.</summary>
        internal OwnStats With(OwnStats others)
        {
            return new OwnStats(Rows.Concat(others.Rows).ToList().AsReadOnly(), NotAsked.Concat(others.NotAsked).ToList().AsReadOnly());
        }

        private static void Ask(StatEntry entry, OwnFacts facts, IReadOnlyList<StatWorld> worlds, GameCalendar calendar, List<StandingStat> rows)
        {
            IEnumerable<string> names = entry.ForWorld != null ? worlds.Where(entry.ForWorld).Select(w => w.Name)
                : entry.Names != null ? entry.Names(facts) : new string[] { null };
            foreach (string name in names)
                Add(entry, name, entry.Answer(facts, name), calendar, rows);
        }

        private static void Add(StatEntry entry, string name, StatValue? answer, GameCalendar calendar, List<StandingStat> rows)
        {
            if (answer == null)
                return;
            var row = new StandingStat
            {
                Id = entry.RowId(name), RuleNumber = entry.RuleNumber, Value = StatUnits.Round(entry.Unit, answer.Value.Value, calendar),
                UT = entry.IsTotal ? double.NaN : answer.Value.UT, RecordingId = entry.IsTotal ? null : answer.Value.RecordingId,
            };
            // A planet pack names its worlds as it likes, a parts mod its resources, and no number is worth a standing that does not read back.
            if (StandingCodec.CanWriteStat(row))
                rows.Add(row);
        }
    }
}
