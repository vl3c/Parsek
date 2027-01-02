using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Parsek
{
    // The words of the Statistics and Records tabs, and the sentence under the tabs. What an entry is called and what counts for it is in StatTable.
    internal static partial class SpaceRaceText
    {
        internal const string Statistics = "Statistics";
        internal const string StatisticsHover = "How many times each player did something, and how much in all.";
        internal const string Records = "Records";
        internal const string RecordsHover = "The highest, the fastest, the heaviest: who holds each record.";

        internal const string RecordsHeld = "Records held";
        internal const string RecordsHeldHover = "How many records each player holds. One that two players share counts for both. The hall of shame does not count.";
        internal const string FoldHover = "Click to open or close it.";
        internal const string CountsHover = "How many of these records each player holds. Click to open it.";
        internal const string StoredParts = "Stored parts";
        internal const string DoesNotCount = "does not count";
        internal const string NoNumbers = "Nothing to show yet. The flights are counted when you are at the Space Center.";

        private const string NoRecord = "It does not count";
        private const string NoPointsForIt = "It brings no points.";
        private const string NobodyYet = "Nobody yet.";
        private const string StillCounting = "Your flights are still being counted.";

        /// <summary>What is told of a ship in a hover that also has to hold three more players.</summary>
        private const int ShipNameMost = 40;

        private static readonly string[] MilestonesSays = { "The day each player first did it.", "The filled cell was the earliest." };
        private static readonly string[] StatisticsSays =
            { "How many times each player did it.", "Only what was flown by hand counts, never what a route or loop repeats." };
        private static readonly string[] RecordsSays =
            { "The best single one of each player.", "The filled cell holds the record.", "Only what was flown by hand counts." };
        private static readonly string[] TimelineSays = { TimelineHover };
        private static readonly string[] RankingSays = { Rule };

        /// <summary>The line under the tabs: what the tab shows.</summary>
        /// <param name="fits">There is room for that text; the last sentences go first. Null: there is room for all.</param>
        internal static string TabSays(SpaceRaceTab tab, Func<string, bool> fits = null)
        {
            string[] says = tab == SpaceRaceTab.Ranking ? RankingSays : tab == SpaceRaceTab.Timeline ? TimelineSays
                : tab == SpaceRaceTab.Milestones ? MilestonesSays : tab == SpaceRaceTab.Statistics ? StatisticsSays : RecordsSays;
            return FirstThatFits(fits, Enumerable.Range(0, says.Length).Select(left => string.Join(" ", says, 0, says.Length - left)).ToArray());
        }

        /// <summary>The whole of it, with what else there is to say of the tab.</summary>
        internal static string TabSaysHover(SpaceRaceTab tab, SpaceRaceView view)
        {
            return tab == SpaceRaceTab.Ranking ? RuleHover : tab == SpaceRaceTab.Milestones ? TabSays(tab) + " " + OpenFirsts(view.OpenFirsts) + "." : TabSays(tab);
        }

        /// <summary><c>12 more worlds</c>.</summary>
        internal static string MoreWorlds(int count)
        {
            return count.ToString(Ic) + " more worlds";
        }

        /// <summary>What the game calls a resource, on one line: a mod names its own.</summary>
        internal static string Cargo(string name)
        {
            return RaceText.CleanTitle(name);
        }

        // ------------------------------------------------------------------ a number

        /// <summary><c>4,030 m</c>, <c>5 of 16</c>, <c>day 12</c>, <c>does not count, 4,030 m</c>.</summary>
        /// <param name="fits">As of <see cref="Cell"/>. What has no room is in the hover.</param>
        internal static string Value(SpaceRaceView view, StatLine line, int player, Func<string, bool> fits = null)
        {
            StatCell cell = line.Cells[player];
            double value = cell.Shared.Value;
            if (line.Entry.IsTotal && value == 0)
                return "0";
            string word = line.Entry.IsTotal || cell.Counts ? "" : DoesNotCount;
            if (line.Entry.Unit != StatUnit.Date)
            {
                string outOf = line.OutOf > 0 ? " of " + line.OutOf.ToString(Ic) : "";
                string whole = StatUnits.Show(line.Entry.Unit, value, view.Calendar) + outOf, brief = StatUnits.Show(line.Entry.Unit, value, view.Calendar, true);
                return word.Length > 0 ? FirstThatFits(fits, Joined(word, whole), word) : FirstThatFits(fits, whole, brief);
            }
            RaceDate when = RaceDate.Of(value, view.Calendar);
            bool isShared = Enumerable.Range(0, line.Cells.Length).Any(p => p != player && line.Cells[p] != null
                && RaceDate.Of(line.Cells[p].Shared.Value, view.Calendar).Day == when.Day);
            string day = RaceText.Day(when);
            return FirstThatFits(fits, Joined(word, isShared ? RaceText.DayAndTime(when) : day), Joined(word, day), word.Length > 0 ? word : day);
        }

        private static string InHover(SpaceRaceView view, StatLine line, int player)
        {
            double value = line.Cells[player].Shared.Value;
            return line.Entry.Unit == StatUnit.Date ? RaceText.DayAndTime(RaceDate.Of(value, view.Calendar))
                : StatUnits.Show(line.Entry.Unit, value, view.Calendar) + (line.OutOf > 0 ? " of " + line.OutOf.ToString(Ic) : "");
        }

        // ------------------------------------------------------------------ the bottom line

        /// <summary><c>Kerbin, highest peak</c>, <c>Mun and back</c>, <c>Cargo, Liquid Fuel</c>.</summary>
        private static string Subject(StatLine line, string name)
        {
            return line.World != null ? line.World + ", " + char.ToLowerInvariant(name[0]) + name.Substring(1)
                : line.Entry.Names != null ? line.Entry.Title + ", " + name : name;
        }

        /// <summary>
        /// <c>Kerbin, highest peak: Bob, 4,030 m, with Mountaineer on day 60. Ana 2,210 m, Cora 1,160 m. The highest ground...</c> The
        /// players' numbers and what the entry is, whichever fits behind the other.
        /// </summary>
        /// <param name="name">What the row is called.</param>
        /// <param name="isLabel">Over the row's name: what it is comes first.</param>
        internal static string LineHover(SpaceRaceView view, StatLine line, string name, bool isLabel)
        {
            string subject = Subject(line, name), who = Who(view, line), what = line.Entry.Hover;
            if (line.Entry.Tab == StatTab.Milestones)
                who += " " + NoPointsForIt;
            string text = isLabel ? subject + ". " + what : subject + ": " + who;
            return WithIfItFits(text, " " + (isLabel ? who : what), 0);
        }

        private static string Who(SpaceRaceView view, StatLine line)
        {
            bool isTotal = line.Entry.IsTotal;
            List<int> others = Enumerable.Range(0, line.Cells.Length).Where(p => line.Cells[p] != null && !line.Cells[p].HasOlderRule && !line.Holders.Contains(p)
                && (isTotal ? line.Cells[p].Shared.Value != 0 : line.Cells[p].Counts)).ToList();
            others.Sort((a, b) => line.Entry.GoesBefore(line.Cells[a].Shared, line.Cells[b].Shared) ? -1
                : line.Entry.GoesBefore(line.Cells[b].Shared, line.Cells[a].Shared) ? 1 : a.CompareTo(b));
            string rest = others.Count == 0 ? "" : string.Join(", ", others.Select(p => Name(view.Players[p]) + " " + InHover(view, line, p))) + ".";
            if (line.Holders.Count > 0)
                return Holders(view, line) + (rest.Length > 0 ? " " + rest : "");
            int own = view.Players.FindIndex(p => p.IsLocal);
            return rest.Length > 0 ? rest : own >= 0 && IsUncounted(view, line, own) ? StillCounting : NobodyYet;
        }

        /// <summary><c>Bob, 4,030 m, with Mountaineer on day 60.</c></summary>
        private static string Holders(SpaceRaceView view, StatLine line)
        {
            int first = line.Holders[0];
            return line.Holders.Count == 1 ? Flown(view, line, first)
                : RaceText.Listed(line.Holders.ConvertAll(p => Name(view.Players[p]))) + ", " + InHover(view, line, first) + ", in the same second"
                    + (line.Entry.Unit == StatUnit.Date ? "" : " of " + RaceText.Day(RaceDate.Of(line.Cells[first].Shared.UT, view.Calendar))) + ".";
        }

        private static string Flown(SpaceRaceView view, StatLine line, int player)
        {
            StatCell cell = line.Cells[player];
            RaceDate when = RaceDate.Of(cell.Shared.UT, view.Calendar);
            string ship = line.Entry.AddsUp || cell.ShipName == null ? "" : " with " + CutShip(cell.ShipName);
            string day = line.Entry.Unit == StatUnit.Date || !when.IsKnown ? "" : " on " + RaceText.Day(when);
            return Name(view.Players[player]) + ", " + InHover(view, line, player) + (ship.Length + day.Length > 0 ? "," : "") + ship + day + ".";
        }

        private static string CutShip(string name)
        {
            return SpaceRaceColumns.Shortened(Ship(name), ShipNameMost, text => text.Length);
        }

        /// <summary>Nobody can say whether the player did it: their flights are not counted yet, or their Parsek does not know it.</summary>
        private static bool IsUncounted(SpaceRaceView view, StatLine line, int player)
        {
            return line.Cells[player] == null && (line.Entry.IsTotal || line.Entry.ReadsShips && !view.Stats.FlightsCounted[player]);
        }

        /// <summary>What a cell says of its own in the place of <see cref="LineHover"/>; null when there is nothing special about it.</summary>
        internal static string CellRemark(SpaceRaceView view, StatLine line, string name, int player)
        {
            StatCell cell = line.Cells[player];
            RacePlayerBlock who = view.Players[player];
            string subject = Subject(line, name) + ": ";
            if (cell == null)
                return !IsUncounted(view, line, player) ? null
                    : subject + (who.IsLocal ? StillCounting : Name(who) + (who.SharedAt == null ? " has not synced anything yet."
                        // Their other numbers are there. This one waits until they have seen everybody's flights.
                        : line.Entry.ChangesWithRivals && view.Stats.FlightsCounted[player] ? " has not synced this number yet."
                        : " has another version of Parsek, which does not count this."));
            if (cell.HasOlderRule)
                return subject + Name(who) + ", " + InHover(view, line, player) + ". "
                    + (who.IsLocal ? "You have" : Name(who) + " has") + " another version of Parsek, which counts this in another way.";
            if (line.Entry.IsTotal || cell.Counts)
                return null;
            var text = new StringBuilder(subject).Append(Flown(view, line, player));
            AppendClaim(text, view, cell.Claim, player, NoRecord);
            return text.ToString();
        }
    }
}
