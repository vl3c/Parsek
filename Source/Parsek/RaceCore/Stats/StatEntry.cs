using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek
{
    /// <summary>On which tab of the Space Race window an entry stands.</summary>
    internal enum StatTab
    {
        /// <summary>When each player did it first. It brings no points, and is in no "records held".</summary>
        Milestones,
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

    /// <summary>The headings of the Statistics tab, and of the Records tab for the entries that name no world.</summary>
    internal static class StatGroups
    {
        internal const string Flights = "Flights";
        internal const string Fleet = "Fleet";
        internal const string Supply = "Supply";

        internal const string Speed = "Speed";
        internal const string Distance = "Distance";
        internal const string Ships = "Ships";
        internal const string Explored = "Explored";
        internal const string SupplyInOneFlight = "Supply: most in one flight";
        internal const string Landings = "Landings";
        internal const string Instruments = "Instruments";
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
        /// <summary>It needs a sea. Of a world that may have none it is a line only once a player has a number there.</summary>
        internal readonly bool NeedsSea;
        /// <summary>An entry with a row for each name that the player's facts have, such as the resources he delivered; null for any other.</summary>
        internal readonly Func<OwnFacts, IEnumerable<string>> Names;
        /// <summary>A record that is made of several flights, so the one it names does not show all of it.</summary>
        internal readonly bool AddsUp;
        /// <summary>Also a rival's doing changes it: it goes out with the next share and never makes one.</summary>
        internal readonly bool ChangesWithRivals;
        /// <summary>It asks <see cref="OwnFacts.Ships"/>: until they are read the last number stays.</summary>
        internal readonly bool ReadsShips;

        /// <summary>It is a line only where the game's own planet list has all of these; null for any game.</summary>
        internal readonly IReadOnlyList<string> NeedsWorlds;

        /// <summary>How many the game has of it in all, for "5 of 16"; null where it has no end.</summary>
        internal readonly Func<IReadOnlyList<StatWorld>, int> OutOf;

        private readonly Func<OwnFacts, string, StatValue?> rule;

        /// <param name="answer">Pure: what the facts say, or null for nothing.</param>
        internal StatEntry(string id, StatTab tab, string group, string label, StatUnit unit, StatBest best, int rule, string hover,
            Func<OwnFacts, StatValue?> answer, bool addsUp = false, bool changesWithRivals = false, bool readsShips = false, IReadOnlyList<string> needsWorlds = null,
            Func<IReadOnlyList<StatWorld>, int> outOf = null)
            : this(id, tab, null, null, group, label, unit, best, rule, hover, (facts, name) => answer(facts), addsUp, changesWithRivals, readsShips, false)
        {
            NeedsWorlds = needsWorlds;
            OutOf = outOf;
        }

        /// <summary>An entry with a row for each world that <paramref name="forWorld"/> takes.</summary>
        internal StatEntry(string id, StatTab tab, Func<StatWorld, bool> forWorld, string label, StatUnit unit, StatBest best, int rule, string hover,
            Func<OwnFacts, string, StatValue?> answer, bool addsUp = false, bool changesWithRivals = false, bool readsShips = false, bool needsSea = false)
            : this(id, tab, forWorld, null, null, label, unit, best, rule, hover, answer, addsUp, changesWithRivals, readsShips, needsSea)
        {
        }

        /// <summary>An entry with a row for each of <paramref name="names"/>, which is also what the row is called.</summary>
        internal StatEntry(string id, StatTab tab, string group, Func<OwnFacts, IEnumerable<string>> names, string label, StatUnit unit, StatBest best, int rule, string hover,
            Func<OwnFacts, string, StatValue?> answer, bool readsShips = false)
            : this(id, tab, null, names, group, label, unit, best, rule, hover, answer, false, false, readsShips, false)
        {
        }

        private StatEntry(string id, StatTab tab, Func<StatWorld, bool> forWorld, Func<OwnFacts, IEnumerable<string>> names, string group, string label, StatUnit unit,
            StatBest best, int rule, string hover, Func<OwnFacts, string, StatValue?> answer, bool addsUp, bool changesWithRivals, bool readsShips, bool needsSea)
        {
            Id = id;
            Tab = tab;
            ForWorld = forWorld;
            NeedsSea = needsSea;
            Names = names;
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

        internal bool IsIn(IEnumerable<StatWorld> worlds) => NeedsWorlds == null || NeedsWorlds.All(name => worlds.Any(w => w.Name == name));

        internal bool IsTotal => Best == StatBest.None;
        internal bool IsShame => Group == StatGroups.HallOfShame;
        /// <summary>It is in "records held" of who holds it.</summary>
        internal bool IsARecord => Tab == StatTab.Records && !IsShame;
        /// <summary>It has a row for each world or each name.</summary>
        internal bool HasMany => ForWorld != null || Names != null;

        /// <param name="name">The world, or one of <see cref="Names"/>; null for an entry of one row.</param>
        internal StatValue? Answer(OwnFacts facts, string name) => rule(facts, name);

        /// <summary>Whether a value is better than another one. Of a total the higher one.</summary>
        internal bool IsBetter(double value, double than) => Best == StatBest.Least ? value < than : value > than;

        /// <summary>Of two rows of one player: the better value, or the same one earlier.</summary>
        internal bool GoesBefore(StandingStat a, StandingStat b) => IsBetter(a.Value, b.Value) || a.Value == b.Value && a.UT < b.UT;

        /// <summary>The id of a row of a standing.</summary>
        internal string RowId(string name) => name == null ? Id : Id + StatTable.NameMark + name;
    }
}
