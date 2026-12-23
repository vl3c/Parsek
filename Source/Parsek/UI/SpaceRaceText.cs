using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Parsek
{
    /// <summary>The words of the Space Race window (design 7.13).</summary>
    internal static class SpaceRaceText
    {
        internal const string LauncherHover = "Who holds each first, and the points.";
        internal const string NoMilestones = "No milestone reached yet.";
        internal const string NoBoard = "The rules of this game could not be read, so there is no board.";
        internal const string NoBoardYet = "There is no board yet: it is worked out when you come to the Space Center.";
        internal const string ByMilestone = "By milestone";
        internal const string ByMilestoneHover = "Every milestone, and when each player reached it.";
        internal const string ByDate = "By date";
        internal const string ByDateHover = "What everybody reached, in the order of the game dates.";
        internal const string PointsHeader = "Points";
        internal const string PointsHover = "What the first is worth. Players who reach it in the same second share it.";
        internal const string NeverShared = "Nothing shared yet.";
        internal const string UnknownDay = "day ?";

        /// <summary>What the window's two-line hover strip holds at its first width.</summary>
        internal const int HoverMost = 248;

        /// <summary>The other dates a hover names; the rest is a count.</summary>
        private const int OthersNamed = 3;
        /// <summary>A player's file can hold thousands of mods.</summary>
        private const int DifferencesNamed = 8;
        /// <summary>A player's name inside a sentence.</summary>
        private const int NameInHover = 24;

        private static readonly CultureInfo Ic = CultureInfo.InvariantCulture;

        /// <summary>A milestone without its body: <c>Orbit</c>.</summary>
        internal static string Step(string milestoneId)
        {
            string step = milestoneId.Substring(milestoneId.IndexOf('/') + 1);
            switch (step)
            {
                case "ReachedSpace": return "Reach space";
                case "Flyby": return "Fly by";
                case "Orbit": return "Orbit";
                case "Landing": return "Land or splash down";
                case "SurfaceEVA": return "Step out or plant a flag";
                case "ReturnFromOrbit": return "Return from orbit";
                case "ReturnFromSurface": return "Return from the surface";
                default: return step;
            }
        }

        /// <summary>With its body: <c>Mun: Orbit</c>.</summary>
        internal static string Milestone(string milestoneId)
        {
            string body = RaceLadder.BodyOf(milestoneId);
            return body == null ? Step(milestoneId) : body + ": " + Step(milestoneId);
        }

        /// <summary>As the player typed it: the window's look reads no rich text (<see cref="StockSkin"/>).</summary>
        internal static string Name(RacePlayerBlock player)
        {
            return RaceText.TypedName(player.DisplayName);
        }

        private static string ShortName(RacePlayerBlock player)
        {
            string name = Name(player);
            return name.Length <= NameInHover ? name : name.Substring(0, NameInHover - 3).TrimEnd() + "...";
        }

        internal static string Day(RaceDate date)
        {
            return date.IsKnown ? "day " + date.Day.ToString(Ic) : UnknownDay;
        }

        /// <summary><c>day 31, 2:14:05</c>.</summary>
        internal static string DayAndTime(RaceDate date)
        {
            return !date.IsKnown ? UnknownDay
                : string.Format(Ic, "{0}, {1}:{2:00}:{3:00}", Day(date), date.Hour, date.Minute, date.Second);
        }

        /// <summary>One character for each thing said against a date; the hover says it in words.</summary>
        internal static string Marks(ClaimStatus marks)
        {
            return ((marks & (ClaimStatus.Unverified | ClaimStatus.BadDate)) != 0 ? "?" : "")
                + ((marks & ClaimStatus.ToolMarked) != 0 ? "!" : "")
                + ((marks & ClaimStatus.NotCheckedHere) != 0 ? "~" : "")
                + ((marks & ClaimStatus.CannotWatchHere) != 0 ? "*" : "");
        }

        /// <summary><c>day 31 ? +2</c>; empty for a player without a date.</summary>
        internal static string Cell(RaceCellView cell)
        {
            if (cell.Date == null)
                return "";
            string marks = Marks(cell.Date.Entry.Marks);
            return (cell.ShowTimeOfDay ? DayAndTime(cell.Date.When) : Day(cell.Date.When))
                + (marks.Length > 0 ? " " + marks : "")
                + (cell.Others.Count > 0 ? " +" + cell.Others.Count.ToString(Ic) : "");
        }

        /// <summary>A date of the list by date: always with its time of day.</summary>
        internal static string DateLine(RaceDateView date)
        {
            string marks = Marks(date.Entry.Marks);
            return DayAndTime(date.When) + (marks.Length > 0 ? " " + marks : "");
        }

        /// <param name="rules">The race's own file; null when it did not read.</param>
        internal static string WhyNoBoard(RaceManifest rules)
        {
            return rules != null && RaceLadder.IsKnown(rules.LadderId) ? NoBoardYet : NoBoard;
        }

        /// <param name="sight">Of the cell's date (<see cref="WatchCellDecision"/>).</param>
        internal static string CellHover(SpaceRaceView view, RaceCellView cell, RivalFlightSight sight)
        {
            return cell.Date == null ? "" : Hover(view, cell.Date, sight, OtherDates(cell.Others));
        }

        /// <summary>One date with everything known about it.</summary>
        internal static string DateHover(SpaceRaceView view, RaceDateView date, RivalFlightSight sight)
        {
            return Hover(view, date, sight, null);
        }

        /// <summary>
        /// What decides the points is always said. The rest is said as far as the strip holds it, the
        /// useful first.
        /// </summary>
        private static string Hover(SpaceRaceView view, RaceDateView date, RivalFlightSight sight, string others)
        {
            var text = new StringBuilder();
            text.Append(ShortName(view.Players[date.Player])).Append(", ").Append(DayAndTime(date.When)).Append('.');
            if (date.Holds)
                text.Append(' ').Append(HoldsSentence(view, date));
            ClaimStatus marks = date.Entry.Marks;
            if ((marks & ClaimStatus.BadDate) != 0)
                text.Append(" 0 points: no game has this date.");
            if ((marks & ClaimStatus.Unverified) != 0)
                text.Append(' ').Append(UnprovedSentence(date.Entry.Unproved));
            string tool = date.Entry.Tool != null ? ToolWords(date.Entry.Tool.Value.MarkKind) : null;
            if ((marks & ClaimStatus.ToolMarked) != 0)
                text.Append(" 0 points: flown with ").Append(tool).Append('.');
            if ((marks & ClaimStatus.NotCheckedHere) != 0)
                text.Append(" Not checked here: a newer Parsek wrote it.");
            if ((marks & ClaimStatus.CannotWatchHere) != 0)
                text.Append(" Cannot be watched here: your game does not have this body.");
            string dayLength = date.When.IsKnown ? "A game day is " + DayLength(view.Calendar) + "." : null;
            string allowedTool = tool != null && (marks & ClaimStatus.ToolMarked) == 0 ? "Flown with " + tool + "." : null;
            foreach (string extra in new[] { allowedTool, SightSentence(sight, date.FlightDay), others, dayLength })
            {
                if (!string.IsNullOrEmpty(extra) && text.Length + 1 + extra.Length <= HoverMost)
                    text.Append(' ').Append(extra);
            }
            return text.ToString();
        }

        /// <summary>How to see the flight behind a date; null when there is nothing to say.</summary>
        internal static string SightSentence(RivalFlightSight sight, RaceDate flightDay)
        {
            switch (sight)
            {
                case RivalFlightSight.FlyingNow: return "Flying now: look for it on the map.";
                case RivalFlightSight.FlyingInFlight: return "Flying now: in a flight, look for it on the map.";
                case RivalFlightSight.FliesLater: return "It flies on " + Day(flightDay) + ".";
                case RivalFlightSight.FlewBefore:
                    return "Rewind, or rewatch one of your flights from " + Day(flightDay) + ", to see it.";
                default: return null;
            }
        }

        private static string OtherDates(List<RaceDate> others)
        {
            if (others.Count == 0)
                return null;
            List<string> named = others.GetRange(0, Math.Min(OthersNamed, others.Count)).ConvertAll(Day);
            return "Also on " + string.Join(", ", named)
                + (others.Count > OthersNamed ? string.Format(Ic, " and {0} more", others.Count - OthersNamed) : "") + ".";
        }

        private static string HoldsSentence(SpaceRaceView view, RaceDateView date)
        {
            List<string> others = date.Row.Holders.FindAll(p => p != date.Player).ConvertAll(p => ShortName(view.Players[p]));
            return others.Count == 0 ? "First: " + date.Row.Share.ToDisplay() + " points."
                : "First in the same second as " + Listed(others) + ": " + date.Row.Share.ToDisplay() + " points each.";
        }

        /// <param name="why">One of <see cref="FlightCover"/>'s reasons.</param>
        internal static string UnprovedSentence(string why)
        {
            return why == FlightCover.NoFlight ? "0 points: no flight was recorded then."
                : why == FlightCover.NotCovered ? "0 points: the shared flight does not show that moment."
                : "0 points: the flight is not shared.";
        }

        /// <param name="kind">The name of a <see cref="ToolKind"/>, or what a newer Parsek calls its own.</param>
        private static string ToolWords(string kind)
        {
            switch (kind)
            {
                case nameof(ToolKind.GravityHack): return "changed gravity";
                case nameof(ToolKind.CheatTeleport): return "a cheat teleport";
                case nameof(ToolKind.CheatCurrency): return "a currency cheat";
                case nameof(ToolKind.TestTooling): return "Parsek's test tools";
                default: return "a cheat or debug tool";
            }
        }

        private static string Listed(List<string> names)
        {
            return names.Count == 1 ? names[0]
                : string.Join(", ", names.GetRange(0, names.Count - 1)) + " and " + names[names.Count - 1];
        }

        private static string DayLength(GameCalendar calendar)
        {
            return calendar.Day % calendar.Hour == 0
                ? Count(calendar.Day / calendar.Hour, "hour")
                : Count(calendar.Day / calendar.Minute, "minute");
        }

        // ------------------------------------------------------------------ the header

        internal static string OpenFirsts(int count)
        {
            return count.ToString(Ic) + (count == 1 ? " first open" : " firsts open");
        }

        internal static string Score(RacePlayerBlock player)
        {
            return player.Points.ToDisplay() + " points, " + Count(player.Held, "first");
        }

        internal static string Frontier(RacePlayerBlock player)
        {
            return player.Frontier.IsKnown ? "at " + Day(player.Frontier) : "";
        }

        internal static string Site(RacePlayerBlock player)
        {
            return player.SiteSlot < 0 ? ""
                : string.Format(Ic, "{0}, {1:0} m", player.SiteSlot == 0 ? "KSC" : "site " + player.SiteSlot.ToString(Ic),
                    player.SiteHeightMeters);
        }

        internal const string SiteHover = "The player's space center, and how high its ground is above the sea.";
        internal const string FrontierHover = "How far the player's own game has come.";

        internal static string NameHover(RacePlayerBlock player, DateTime utcNow)
        {
            string shared = player.SharedAt == null ? NeverShared : "Shared " + Ago(utcNow - player.SharedAt.Value) + ".";
            string text = player.IsLocal ? "You. " + shared
                : shared + " Tick to see " + ShortName(player) + "'s flights, from the next scene on.";
            RaceDisclosure differs = player.Disclosure;
            List<string> mods = differs.Mods.Extra.Select(m => m + " added").Concat(differs.Mods.Missing.Select(m => m + " missing"))
                .Concat(differs.Mods.OtherVersion.Select(m => m + " other version")).Take(DifferencesNamed).ToList();
            int modCount = differs.Mods.Count;
            List<string> settings = RaceSettingNames.Of(differs.Settings);
            string modsAtLeast = Some("Other mods: ", mods, modCount, 0);
            text += Some("Other settings: ", settings, settings.Count, HoverMost - text.Length - modsAtLeast.Length);
            return text + Some("Other mods: ", mods, modCount, HoverMost - text.Length);
        }

        /// <summary>The name above a column. The mark stands first: a long name is cut at its end.</summary>
        internal static string HeaderName(RacePlayerBlock player)
        {
            return (player.Disclosure.IsAny ? "! " : "") + Name(player);
        }

        /// <summary>
        /// A space, <paramref name="label"/> and as many of the names as <paramref name="room"/> holds, the rest
        /// of <paramref name="count"/> as a number; the number alone when not even one fits. Empty for no name.
        /// </summary>
        private static string Some(string label, List<string> names, int count, int room)
        {
            for (int named = names.Count; named > 0; named--)
            {
                string text = " " + label + string.Join(", ", names.GetRange(0, named))
                    + (named < count ? " +" + (count - named).ToString(Ic) : "") + ".";
                if (text.Length <= room)
                    return text;
            }
            return count == 0 ? "" : " " + label + count.ToString(Ic) + ".";
        }

        /// <summary>Real time, in days of 24 hours. The other PC's clock may be ahead of this one.</summary>
        internal static string Ago(TimeSpan time)
        {
            if (time.TotalMinutes < 1)
                return "just now";
            return (time.TotalHours < 1 ? Count((int)time.TotalMinutes, "minute")
                : time.TotalDays < 1 ? Count((int)time.TotalHours, "hour")
                : Count((int)time.TotalDays, "day")) + " ago";
        }

        private static string Count(int count, string what)
        {
            return count.ToString(Ic) + " " + what + (count == 1 ? "" : "s");
        }
    }
}
