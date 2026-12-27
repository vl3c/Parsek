using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Parsek
{
    /// <summary>The words of the Space Race window (design 7.13).</summary>
    internal static partial class SpaceRaceText
    {
        internal const string LauncherHover = "Who was first where, and the points.";
        internal const string NoMilestones = "No milestone reached yet.";
        internal const string NoBoard = "The rules of this game could not be read, so there is no board.";
        internal const string NoBoardYet = "There is no board yet: it is worked out when you come to the Space Center.";
        internal const string PointsHeader = "Points";
        internal const string PointsHover = "What the 1st gets. 2nd gets 75%, 3rd 50%, 4th 25%. In the same second you share.";
        internal const string NeverShared = "Nothing synced yet.";
        internal const string NothingInFolder = "Nothing in your folder yet.";
        internal const string NoGoodShare = "Nothing that can be used yet.";
        internal const string NewerParsek = " Plays with a newer Parsek: update yours to see everything.";
        internal const string TestTooling = " Parsek's test tools ran in this game.";
        internal const string FinalBoard = "Final board";
        internal const string FinalBoardHover = "What everybody had shared when the race ended. It decides the race.";
        internal const string BoardNow = "Now";
        internal const string BoardNowHover = "What everybody has by now. What came after the end has a > and decides nothing.";

        /// <summary>What the window's two-line hover strip holds at its first width.</summary>
        internal const int HoverMost = 277;

        /// <summary>The other dates a hover names; the rest is a count.</summary>
        private const int OthersNamed = 3;
        /// <summary>A player's file can hold thousands of mods.</summary>
        private const int DifferencesNamed = 8;
        private const int PartsNamed = 10;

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
                case "Docking": return "Dock in orbit";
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

        /// <summary>One character for each thing said against a date; the hover says it in words.</summary>
        internal static string Marks(ClaimStatus marks)
        {
            return ((marks & (ClaimStatus.Unverified | ClaimStatus.BadDate)) != 0 ? "?" : "")
                + ((marks & ClaimStatus.NotInOrbit) != 0 ? "o" : "")
                + ((marks & ClaimStatus.ToolMarked) != 0 ? "!" : "")
                + ((marks & ClaimStatus.UncountedParts) != 0 ? "p" : "")
                + ((marks & ClaimStatus.AfterSaveMark) != 0 ? "m" : "")
                + ((marks & ClaimStatus.SeenFirst) != 0 ? "s" : "")
                + ((marks & ClaimStatus.HistoryIncomplete) != 0 ? "#" : "")
                + ((marks & ClaimStatus.AfterTheEnd) != 0 ? ">" : "")
                + ((marks & ClaimStatus.ArrivedLate) != 0 ? "<" : "")
                + ((marks & ClaimStatus.NotCheckedHere) != 0 ? "~" : "")
                + ((marks & ClaimStatus.CannotWatchHere) != 0 ? "*" : "");
        }

        /// <summary><c>day 31 ? +2</c>; empty for a player without a date.</summary>
        internal static string Cell(RaceCellView cell)
        {
            if (cell.Date == null)
                return "";
            string marks = Marks(cell.Date.Entry.Marks);
            return (cell.ShowTimeOfDay ? RaceText.DayAndTime(cell.Date.When) : RaceText.Day(cell.Date.When))
                + (marks.Length > 0 ? " " + marks : "")
                + (cell.Others.Count > 0 ? " +" + cell.Others.Count.ToString(Ic) : "");
        }

        /// <param name="rules">The race's own file; null when it did not read.</param>
        internal static string WhyNoBoard(RaceManifest rules)
        {
            return rules != null && RaceLadder.IsKnown(rules.LadderId) ? NoBoardYet : NoBoard;
        }

        /// <param name="sight">Of the cell's date (<see cref="WatchCellDecision"/>).</param>
        internal static string CellHover(SpaceRaceView view, RaceCellView cell, RivalFlightSight sight)
        {
            return cell.Date == null ? "" : Hover(view, cell.Date, sight, "", null);
        }

        /// <summary><see cref="CellHover"/> with the milestone's name, for the columns, which do not stand beside it.</summary>
        /// <param name="canWarp">A click offers a warp to the day.</param>
        internal static string DateHover(SpaceRaceView view, RaceDateView date, RivalFlightSight sight, bool canWarp = false)
        {
            return Hover(view, date, sight, ShortMilestone(date.Row.LadderRow.Id) + ", ", canWarp ? WarpHover : null);
        }

        /// <summary>
        /// What decides the points is always said. The rest is said as far as the strip holds it, the
        /// useful first.
        /// </summary>
        private static string Hover(SpaceRaceView view, RaceDateView date, RivalFlightSight sight, string milestone, string click)
        {
            var text = new StringBuilder();
            text.Append(Name(view.Players[date.Player])).Append(", ").Append(milestone).Append(RaceText.DayAndTime(date.When)).Append('.');
            if (date.PlaceTaken > 0)
                text.Append(' ').Append(PlaceSentence(view, date));
            ClaimStatus marks = date.Entry.Marks;
            if ((marks & ClaimStatus.BadDate) != 0)
                text.Append(" 0 points: no game has this date.");
            if ((marks & ClaimStatus.Unverified) != 0)
                text.Append(' ').Append(UnprovedSentence(date.Entry.Unproved));
            if ((marks & ClaimStatus.NotInOrbit) != 0)
                text.Append(" 0 points: a docking counts in orbit only.");
            string tool = date.Entry.Tool != null ? ToolWords(date.Entry.Tool.Value) : null;
            if ((marks & ClaimStatus.ToolMarked) != 0)
                text.Append(" 0 points: flown with ").Append(tool).Append('.');
            if ((marks & ClaimStatus.AfterSaveMark) != 0)
                text.Append(" 0 points: after ").Append(SaveMarkWords(date.Entry.SaveMark.Value)).Append(" on ")
                    .Append(RaceText.Day(RaceDate.Of(date.Entry.SaveMark.Value.UT, view.Calendar))).Append('.');
            if ((marks & ClaimStatus.SeenFirst) != 0)
                text.Append(" Not 1st, no retakes: ").Append(Name(view.Players[date.Entry.SeenFirstOf])).Append("'s ")
                    .Append(RaceText.Day(RaceDate.Of(date.Entry.SeenFirst.Reached.UT, view.Calendar))).Append(" was known by then.");
            if ((marks & ClaimStatus.NotCheckedHere) != 0)
                text.Append(" Not checked here: a newer Parsek wrote it.");
            if ((marks & ClaimStatus.CannotWatchHere) != 0)
                text.Append(" Cannot be watched here: your game does not have this body.");
            // Behind the others, whose length does not change, so that it names as many as there is room for.
            if ((marks & ClaimStatus.UncountedParts) != 0)
                AppendParts(text, date.Entry);
            string dayLength = date.When.IsKnown ? "A game day is " + DayLength(view.Calendar) + "." : null;
            string allowedTool = tool != null && (marks & ClaimStatus.ToolMarked) == 0 ? "Flown with " + tool + "." : null;
            string late = (marks & ClaimStatus.AfterTheEnd) != 0 ? "First shared after the end."
                : (marks & ClaimStatus.ArrivedLate) != 0 ? "Shared before the end, and here only after it." : null;
            string unknown = (marks & ClaimStatus.HistoryIncomplete) != 0 ? "Not checked for a retake: an old share is missing." : null;
            string ship = date.ShipName == null ? null : "Ship: " + Ship(date.ShipName) + ".", others = OtherDates(date.Others);
            foreach (string extra in new[] { late, unknown, allowedTool, ship, SightSentence(sight, date.FlightDay), click, others, dayLength })
            {
                if (!string.IsNullOrEmpty(extra) && text.Length + 1 + extra.Length <= HoverMost)
                    text.Append(' ').Append(extra);
            }
            return text.ToString();
        }

        private static void AppendParts(StringBuilder text, BoardEntry entry)
        {
            const string outside = "0 points: flown with parts outside this game's list: ", changed = "0 points: flown with changed values: ";
            int outsideCount, changedCount;
            List<string> outsideNames = PartsFor(entry, false, out outsideCount), changedNames = PartsFor(entry, true, out changedCount);
            // A flight's list ends there, whatever else was aboard.
            string end = entry.Uncounted.Count >= UncountedPathWalk.MostListed ? " or more" : "";
            int changedAtLeast = Some(changed, changedNames, changedCount, 0, end).Length;
            text.Append(Some(outside, outsideNames, outsideCount, HoverMost - text.Length - changedAtLeast, end));
            text.Append(Some(changed, changedNames, changedCount, HoverMost - text.Length, end));
        }

        /// <summary>The first few parts there were on the way by the date; a player's file can list thousands.</summary>
        private static List<string> PartsFor(BoardEntry entry, bool changed, out int count)
        {
            var named = new List<string>();
            count = 0;
            foreach (StandingMark part in entry.Uncounted)
            {
                // A newer Parsek's own reason keeps the flight from scoring as well.
                if (part.UT > entry.Reached.UT || (part.MarkKind == UncountedPathWalk.WhyChanged) != changed)
                    continue;
                count++;
                if (named.Count < PartsNamed)
                    named.Add(part.Detail);
            }
            return named;
        }

        /// <summary>How to see the flight behind a date; null when there is nothing to say.</summary>
        internal static string SightSentence(RivalFlightSight sight, RaceDate flightDay)
        {
            switch (sight)
            {
                case RivalFlightSight.FlyingNow: return "Flying now: look for it on the map.";
                case RivalFlightSight.FlyingInFlight: return "Flying now: in a flight, look for it on the map.";
                case RivalFlightSight.FliesLater: return "It flies on " + RaceText.Day(flightDay) + ".";
                case RivalFlightSight.FlewBefore:
                    return "Rewind, or rewatch one of your flights from " + RaceText.Day(flightDay) + ", to see it.";
                default: return null;
            }
        }

        private static string OtherDates(List<RaceDate> others)
        {
            if (others.Count == 0)
                return null;
            List<string> named = others.GetRange(0, Math.Min(OthersNamed, others.Count)).ConvertAll(RaceText.Day);
            return "Also on " + string.Join(", ", named)
                + (others.Count > OthersNamed ? string.Format(Ic, " and {0} more", others.Count - OthersNamed) : "") + ".";
        }

        private static string PlaceSentence(SpaceRaceView view, RaceDateView date)
        {
            BoardCell[] cells = date.Row.Cells;
            List<string> others = Enumerable.Range(0, cells.Length).Where(p => p != date.Player && cells[p].PlaceTaken == date.PlaceTaken)
                .Select(p => Name(view.Players[p])).ToList();
            string place = PlaceName(date.PlaceTaken), points = date.Points.ToShort();
            return others.Count == 0 ? place + ": " + points + " points."
                : place + " in the same second as " + RaceText.Listed(others) + ": " + points + " points each.";
        }

        internal static string PlaceName(int place)
        {
            return place == 1 ? "1st" : place == 2 ? "2nd" : place == 3 ? "3rd" : place.ToString(Ic) + "th";
        }

        /// <param name="why">One of <see cref="FlightCover"/>'s reasons.</param>
        internal static string UnprovedSentence(string why)
        {
            return why == FlightCover.NoFlight ? "0 points: no flight was recorded then."
                : why == FlightCover.NotCovered ? "0 points: the shared flight does not show that moment."
                : "0 points: the flight is not shared.";
        }

        /// <param name="tool">Of the name of a <see cref="ToolKind"/>, or of what a newer Parsek calls its own.</param>
        private static string ToolWords(StandingMark tool)
        {
            switch (tool.MarkKind)
            {
                case nameof(ToolKind.ContentDiffers): return DiffersWords(tool.Detail);
                case nameof(ToolKind.GravityHack): return "changed gravity";
                case nameof(ToolKind.CheatTeleport): return "a cheat teleport";
                case nameof(ToolKind.CheatCurrency): return "a currency cheat";
                case nameof(ToolKind.TestTooling): return "Parsek's test tools";
                default: return "a cheat or debug tool";
            }
        }

        /// <param name="what">One of <see cref="StandingGame.ContentDiffers"/>.</param>
        private static string DiffersWords(string what)
        {
            switch (what)
            {
                case RaceDisclosure.DiffersInTree: return "another tech tree";
                case RaceDisclosure.DiffersInPhysics: return "other physics settings";
                case RaceDisclosure.DiffersInPlanets: return "other planets";
                case RaceDisclosure.DiffersInMods: return "other gameplay mods";
                case RaceDisclosure.DiffersInParts: return "changed part values";
                default: return "another KSP";
            }
        }

        /// <summary>The mark of research under another tech tree, for the pictures: they may not name what keeps it.</summary>
        internal const string ResearchMark = FactCapture.ResearchUnderOtherTree;

        private static string SaveMarkWords(StandingMark mark)
        {
            if (mark.MarkKind == ResearchMark)
                return "research under another tech tree";
            // These come from the ledger, whether a flight was recorded or not.
            switch (mark.MarkKind == FactCapture.DebugProgression ? mark.Detail : null)
            {
                case ToolUseDecision.FundsDetail:
                case ToolUseDecision.ScienceDetail:
                case ToolUseDecision.ReputationDetail: return "cheated " + mark.Detail;
                case RaceDisclosure.CheatedContract: return "a contract from the debug menu";
                default: return "a debug action outside a flight";
            }
        }

        private static string DayLength(GameCalendar calendar)
        {
            return calendar.Day % calendar.Hour == 0
                ? Count(calendar.Day / calendar.Hour, "hour")
                : Count(calendar.Day / calendar.Minute, "minute");
        }

        // ------------------------------------------------------------------ the end

        /// <summary><c>12d 4h left</c>, in real time. Empty for a race without an end.</summary>
        internal static string TimeLeft(SpaceRaceView view, DateTime utcNow)
        {
            if (view.End == null)
                return "";
            if (KeepRule.IsAfterEnd(utcNow, view.End))
                return view.Winners != null ? "Final" : "Ended";
            TimeSpan left = view.End.Value - utcNow;
            return left.TotalDays >= 1 ? string.Format(Ic, "{0}d {1}h left", (int)left.TotalDays, left.Hours)
                : left.TotalHours >= 1 ? string.Format(Ic, "{0}h {1}m left", left.Hours, left.Minutes)
                : left.TotalMinutes >= 1 ? string.Format(Ic, "{0}m left", left.Minutes) : "less than 1m left";
        }

        /// <summary><c>Ana wins with 14 points.</c></summary>
        internal static string Winner(SpaceRaceView view)
        {
            List<string> names = view.Winners.ConvertAll(Name);
            return names.Count == 0 ? "Nobody has points."
                : names.Count == 1 ? names[0] + " wins with " + view.Winners[0].Points.ToShort() + " points."
                : "Joint winners: " + RaceText.Listed(names) + ", " + view.Winners[0].Points.ToShort() + " points each.";
        }

        // ------------------------------------------------------------------ the header

        internal static string OpenFirsts(int count)
        {
            return count.ToString(Ic) + (count == 1 ? " first open" : " firsts open");
        }

        internal static string Score(RacePlayerBlock player)
        {
            return player.Points.ToShort() + " points, " + Count(player.Held, "first");
        }

        /// <summary>
        /// <c>at day 61</c>, or <c>day 61, not scoring</c> while no flight of the player's does: with "at" that is too
        /// long for a column of four players once the day has three digits.
        /// </summary>
        internal static string Frontier(RacePlayerBlock player)
        {
            string day = player.Frontier.IsKnown ? RaceText.Day(player.Frontier) : "";
            return player.Disclosure.NotScoring ? (day.Length == 0 ? "" : day + ", ") + "not scoring"
                : day.Length == 0 ? "" : "at " + day;
        }

        internal static string FrontierHover(RacePlayerBlock player, string what = FrontierIs)
        {
            RaceDisclosure found = player.Disclosure;
            string text = !found.HasOtherGame ? what
                : what + " Flights recorded in it now get 0 points: it has " + Differs(found) + ".";
            return WithIfItFits(text, found.IsPastSaveMark ? SaveMarkSentence(player) : null, 0);
        }

        // A player's file can hold any number of them.
        private static string Differs(RaceDisclosure disclosure)
        {
            return string.Join(", ", disclosure.ContentDiffers.Select(DiffersWords).Distinct());
        }

        /// <summary><c>12 parts do not count</c>; empty for none.</summary>
        internal static string UncountedInstalled(IReadOnlyList<string> parts)
        {
            return parts.Count == 0 ? "" : parts.Count.ToString(Ic) + (parts.Count == 1 ? " part does not count" : " parts do not count");
        }

        internal static string UncountedInstalledHover(IReadOnlyList<string> parts)
        {
            return parts.Count == 0 ? "" : UncountedInstalledHead
                + Some("", parts.Take(PartsNamed).ToList(), parts.Count, HoverMost - UncountedInstalledHead.Length);
        }

        private const string UncountedInstalledHead = "Installed here, and a flight with one gets 0 points:";

        internal static string Site(RacePlayerBlock player)
        {
            return player.SiteSlot < 0 ? ""
                : string.Format(Ic, "{0}, {1:0} m", player.SiteSlot == 0 ? "KSC" : "space center " + (player.SiteSlot + 1).ToString(Ic),
                    player.SiteHeightMeters);
        }

        internal const string SiteHover = "The player's space center, and how high its ground is above the sea.";
        internal const string FrontierIs = "How far the player's own game has come.";

        /// <param name="hasSwitch">The name is the switch that shows the player's flights.</param>
        internal static string NameHover(RacePlayerBlock player, DateTime utcNow, bool hasSwitch = true)
        {
            string shared = player.SharedAt != null ? (player.IsLocal ? "Put in your folder " : "Synced ") + Ago(utcNow - player.SharedAt.Value) + "."
                : player.Notes.IsAny ? NoGoodShare : player.IsLocal ? NothingInFolder : NeverShared;
            string text = player.IsLocal ? "You. " + shared
                : shared + (hasSwitch ? " Tick to see " + Name(player) + "'s flights, from the next scene on." : "");
            RaceDisclosure differs = player.Disclosure;
            List<string> mods = differs.Mods.Extra.Select(m => m + " added").Concat(differs.Mods.Missing.Select(m => m + " missing"))
                .Concat(differs.Mods.OtherVersion.Select(m => m + " other version")).Take(DifferencesNamed).ToList();
            int modCount = differs.Mods.Count;
            List<string> settings = RaceSettingNames.Of(differs.Settings);
            int modsAtLeast = Some("Other mods: ", mods, modCount, 0).Length;
            int differencesAtLeast = modsAtLeast + Some("Other settings: ", settings, settings.Count, 0).Length;
            text = WithIfItFits(text, SaveMarkSentence(player), 0);
            text = WithIfItFits(text, DebugCompletedSentence(player), 0);
            text = WithIfItFits(text, differs.ContentDiffers.Length > 0 ? " Has " + Differs(differs) + "." : null, 0);
            text = WithIfItFits(text, FilesChangedSentence(player), 0);
            text = WithIfItFits(text, DisagreesSentence(player), differencesAtLeast);
            text = WithIfItFits(text, player.Notes.NewerParsek ? NewerParsek : null, differencesAtLeast);
            text = WithIfItFits(text, differs.TestTooling ? TestTooling : null, differencesAtLeast);
            text = WithIfItFits(text, Some("Other settings: ", settings, settings.Count, HoverMost - text.Length - modsAtLeast), 0);
            text = WithIfItFits(text, Some("Other mods: ", mods, modCount, HoverMost - text.Length), 0);
            IReadOnlyList<string> lacking = player.Notes.MissingParts;
            return WithIfItFits(text, Some("Parts you do not have: ", lacking.Take(PartsNamed).ToList(), lacking.Count, HoverMost - text.Length), 0);
        }

        /// <param name="more">Null or empty for nothing.</param>
        /// <param name="keep">So many characters stay free behind it.</param>
        private static string WithIfItFits(string text, string more, int keep)
        {
            return !string.IsNullOrEmpty(more) && text.Length + more.Length + keep <= HoverMost ? text + more : text;
        }

        /// <summary>
        /// It says nothing of who changed them: nobody can tell, and the likeliest one to be hurt by it is the player
        /// whose folder it is (design 7.15). Null when none were.
        /// </summary>
        private static string FilesChangedSentence(RacePlayerBlock player)
        {
            if (!player.Notes.FilesChanged)
                return null;
            string how;
            switch (player.Notes.Cause)
            {
                case WitnessLog.WordTwoVersions: how = ": one share has two versions, as from two computers."; break;
                case WitnessLog.WordBackwards: how = ": the newest share is gone."; break;
                case WitnessLog.WordChain: how = ": two shares do not fit together."; break;
                case WitnessLog.WordChanged: how = ": a file is not what it was."; break;
                default: how = "."; break;
            }
            return " Files in " + Name(player) + "'s folder were changed" + how + (player.SharedAt != null ? " The last good share counts." : "");
        }

        private static string SaveMarkSentence(RacePlayerBlock player)
        {
            return player.Disclosure.SaveMark == null ? null
                : " Nothing scores from " + RaceText.Day(player.SaveMarkDay) + " on: " + SaveMarkWords(player.Disclosure.SaveMark.Value) + ".";
        }

        private static string DebugCompletedSentence(RacePlayerBlock player)
        {
            int count = player.Disclosure.DebugCompleted;
            return count == 0 ? null : count == 1 ? " One milestone from the debug menu is left out."
                : " " + count.ToString(Ic) + " milestones from the debug menu are left out.";
        }

        private static string DisagreesSentence(RacePlayerBlock player)
        {
            if (player.Notes.DisagreesOnSeq == 0)
                return null;
            string whose = player.DisagreesOnLocal ? "your"
                : player.DisagreesOnName != null ? RaceText.TypedName(player.DisagreesOnName) + "'s" : "another player's";
            return " Saw another version of " + whose + " share " + player.Notes.DisagreesOnSeq.ToString(Ic) + " than you.";
        }

        /// <summary>The name above a column. The mark stands first: a long name is cut at its end.</summary>
        internal static string HeaderName(RacePlayerBlock player)
        {
            return (HasMark(player) ? "! " : "") + Name(player);
        }

        private static bool HasMark(RacePlayerBlock player)
        {
            return player.Disclosure.IsAny || player.Notes.IsAny;
        }

        /// <summary>
        /// A space, <paramref name="label"/> and as many of the names as <paramref name="room"/> holds, the rest
        /// of <paramref name="count"/> as a number; the number alone when not even one fits. Empty for no name.
        /// </summary>
        private static string Some(string label, List<string> names, int count, int room, string end = "")
        {
            for (int named = names.Count; named > 0; named--)
            {
                string text = " " + label + string.Join(", ", names.GetRange(0, named))
                    + (named < count ? " +" + (count - named).ToString(Ic) : "") + end + ".";
                if (text.Length <= room)
                    return text;
            }
            return count == 0 ? "" : " " + label + count.ToString(Ic) + end + ".";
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
