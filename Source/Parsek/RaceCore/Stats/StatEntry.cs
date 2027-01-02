using System;

namespace Parsek
{
    /// <summary>On which tab of the Space Race window an entry stands.</summary>
    internal enum StatTab
    {
        /// <summary>How many times, or how much in all.</summary>
        Statistics,
        /// <summary>The best single one of each player.</summary>
        Records,
    }

    /// <summary>Which of two values is the better one.</summary>
    internal enum StatBest
    {
        /// <summary>A total: nobody holds it, and it has no date and no flight.</summary>
        None,
        Most,
        Least,
    }

    /// <summary>The headings of the Records tab for the entries that name no world.</summary>
    internal static class StatGroups
    {
        internal const string Explored = "Explored";
        /// <summary>What nobody wants to hold: it is not in "records held".</summary>
        internal const string HallOfShame = "Hall of shame";
    }

    /// <summary>
    /// One number that the players are compared by (plan R9, section 2): everything about it in one row of <see cref="StatTable"/>.
    /// What is written, compared, shown and logged runs over that table, so no other code names an entry.
    /// </summary>
    internal sealed class StatEntry
    {
        /// <summary>Lower case with hyphens; it stays for good, with its unit and its <see cref="Best"/>.</summary>
        internal readonly string Id;
        internal readonly StatTab Tab;
        /// <summary>The heading it stands under; null without one. An entry of a world stands under its world.</summary>
        internal readonly string Group;
        internal readonly string Title;
        internal readonly StatUnit Unit;
        internal readonly StatBest Best;
        /// <summary>One higher with every change of what counts: of two rules the older one holds nothing.</summary>
        internal readonly int RuleNumber;
        /// <summary>What it is and what counts, in one or two sentences.</summary>
        internal readonly string Hover;
        /// <summary>Which worlds have a row of it; null for an entry of no world.</summary>
        internal readonly Func<StatWorld, bool> ForWorld;
        /// <summary>A record that is made of several flights, so the one it names does not show all of it.</summary>
        internal readonly bool AddsUp;
        /// <summary>Also a rival's doing changes it: it goes out with the next share and never makes one.</summary>
        internal readonly bool ChangesWithRivals;
        /// <summary>It asks <see cref="OwnFacts.Ships"/>: until they are read the last number stays.</summary>
        internal readonly bool ReadsShips;

        private readonly Func<OwnFacts, string, StatValue?> rule;

        /// <param name="answer">Pure: what the facts say, or null for nothing.</param>
        internal StatEntry(string id, StatTab tab, string group, string label, StatUnit unit, StatBest best, int rule, string hover,
            Func<OwnFacts, StatValue?> answer, bool addsUp = false, bool changesWithRivals = false, bool readsShips = false)
            : this(id, tab, null, group, label, unit, best, rule, hover, (facts, world) => answer(facts), addsUp, changesWithRivals, readsShips)
        {
        }

        /// <summary>An entry with a row for each world that <paramref name="forWorld"/> takes.</summary>
        internal StatEntry(string id, StatTab tab, Func<StatWorld, bool> forWorld, string label, StatUnit unit, StatBest best, int rule, string hover,
            Func<OwnFacts, string, StatValue?> answer, bool addsUp = false, bool changesWithRivals = false, bool readsShips = false)
            : this(id, tab, forWorld, null, label, unit, best, rule, hover, answer, addsUp, changesWithRivals, readsShips)
        {
        }

        private StatEntry(string id, StatTab tab, Func<StatWorld, bool> forWorld, string group, string label, StatUnit unit, StatBest best, int rule,
            string hover, Func<OwnFacts, string, StatValue?> answer, bool addsUp, bool changesWithRivals, bool readsShips)
        {
            Id = id;
            Tab = tab;
            ForWorld = forWorld;
            Group = group;
            Title = label;
            Unit = unit;
            Best = best;
            RuleNumber = rule;
            Hover = hover;
            AddsUp = addsUp;
            ChangesWithRivals = changesWithRivals;
            ReadsShips = readsShips;
            this.rule = answer;
        }

        internal bool IsTotal => Best == StatBest.None;
        internal bool IsShame => Group == StatGroups.HallOfShame;

        /// <param name="world">Null for an entry of no world.</param>
        internal StatValue? Answer(OwnFacts facts, string world) => rule(facts, world);

        /// <summary>Whether a value is better than another one. Of a total the higher one.</summary>
        internal bool IsBetter(double value, double than) => Best == StatBest.Least ? value < than : value > than;

        /// <summary>Of two rows of one player: the better value, or the same one earlier.</summary>
        internal bool GoesBefore(StandingStat a, StandingStat b) => IsBetter(a.Value, b.Value) || a.Value == b.Value && a.UT < b.UT;

        /// <summary>The id of a row of a standing.</summary>
        internal string RowId(string world) => world == null ? Id : Id + StatTable.WorldMark + world;
    }
}
