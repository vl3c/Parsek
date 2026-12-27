using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Parsek
{
    // The words of the Ranking and Timeline tabs, whose columns take short ones.
    internal static partial class SpaceRaceText
    {
        internal const string Ranking = "Ranking";
        internal const string RankingHover = "The players by points, what each reached, and what you can get next.";
        internal const string Timeline = "Timeline";
        internal const string TimelineHover = "Every game day on which somebody launched or reached something.";
        internal const string Milestones = "Milestones";
        internal const string MilestonesHover = "Every milestone of the game and who has it. Here you choose whose flights you see.";
        internal const string Launches = "Launches";
        internal const string LaunchesHover = "Show the launches and the names of the ships.";
        internal const string Rule = "The earliest date is 1st and gets all points. 2nd gets 75%, 3rd 50%, 4th 25%.";
        internal const string RuleHover = "On the same game day the exact second decides. Players who were there in the same second share.";
        internal const string FreePlace = "Free place";
        internal const string FreePlaceHint = "a friend can join any time";
        internal const string NoMilestoneYet = "No milestone yet.";
        internal const string You = "you";
        internal const string PointsWord = "points";
        internal const string DayHeader = "Game day";
        internal const string DayHeaderHover = "Days of KSP's own clock, counted from the start of the game.";
        internal const string WorldHover = "Click to open or close it for every player.";
        internal const string SpanHover = "Click to open or close these days.";
        internal const string FlyOn = "Fly on and get these";
        internal const string FlyOnHover = "What you get if you reach these next, the most points first.";
        internal const string GoBack = "Rewind and be 1st in these";
        internal const string GoBackHover = "Their dates are behind you: go back before them and be there first.";
        internal const string InYourFolder = "in your folder";
        internal const string NotInYourFolder = "not in your folder yet";
        internal const string NotSynced = "nothing synced yet";
        internal const string NotUsable = "nothing usable synced yet";
        private const string WarpHover = "Click to warp your own game to that day.";
        private const string UnnamedShip = "a ship";

        /// <summary>A milestone under its world's heading: <c>Home from orbit</c>.</summary>
        internal static string ShortStep(string milestoneId)
        {
            string step = milestoneId.Substring(milestoneId.IndexOf('/') + 1);
            switch (step)
            {
                case "ReachedSpace": return "Reach space";
                case "Flyby": return "Fly-by";
                case "SurfaceEVA": return "Surface walk";
                case "ReturnFromOrbit": return "Home from orbit";
                case "ReturnFromSurface": return "Home from surface";
                default: return step;
            }
        }

        /// <summary>Away from a heading: <c>Mun landing</c>, <c>Home from Mun orbit</c>, and of the home world <c>Kerbin orbit</c>, <c>Docking</c>.</summary>
        internal static string ShortMilestone(string milestoneId)
        {
            string step = ShortStep(milestoneId), world = RaceLadder.BodyOf(milestoneId);
            const string home = "Home from ";
            if (world == null || (world == HomeWorld && step != "Orbit"))
                return step;
            return step.StartsWith(home, StringComparison.Ordinal) ? home + world + " " + step.Substring(home.Length)
                : world + " " + char.ToLowerInvariant(step[0]) + step.Substring(1);
        }

        private const string HomeWorld = "Kerbin";

        /// <summary><c>1. Bob</c>; no number before the first point.</summary>
        internal static string ColumnName(RacePlayerBlock player, int rank)
        {
            return (rank > 0 ? rank.ToString(Ic) + ". " : "") + Name(player);
        }

        /// <summary><c>flown to day 64</c>, and of the local player <c>you are on day 61</c>; behind it the word of <see cref="PlayerWord"/>.</summary>
        /// <param name="fits">As of <see cref="Cell"/>.</param>
        internal static string FlownTo(RacePlayerBlock player, long today, Func<string, bool> fits = null)
        {
            string text = player.IsLocal ? "you are on day " + today.ToString(Ic)
                : player.HasFlown && player.Frontier.IsKnown ? "flown to " + RaceText.Day(player.Frontier) : player.SharedAt != null ? "nothing flown yet" : "";
            string word = PlayerWord(player);
            return word.Length == 0 ? text : FirstThatFits(fits, Joined(text, word), word);
        }

        internal static string FlownToHover(RacePlayerBlock player)
        {
            return player.IsLocal ? FrontierHover(player, "The day of your own game.") : FrontierHover(player, "The day the last flight you got from this player ends.");
        }

        /// <param name="now">By this PC's clock and time zone.</param>
        internal static string Synced(RacePlayerBlock player, DateTime now)
        {
            if (player.IsLocal)
                return player.SharedAt == null ? NotInYourFolder : InYourFolder;
            return player.SharedAt == null ? (player.Notes.IsAny ? NotUsable : NotSynced)
                : "synced " + DaysAgo(player.SharedAt.Value.ToLocalTime(), now);
        }

        /// <summary>In days of the calendar on the wall. The other PC's clock may be ahead of this one.</summary>
        internal static string DaysAgo(DateTime then, DateTime now)
        {
            int days = (now.Date - then.Date).Days;
            return days <= 0 ? "today" : days == 1 ? "yesterday" : days.ToString(Ic) + " days ago";
        }

        // ------------------------------------------------------------------ the timeline

        internal static string DayName(long day)
        {
            return "Day " + day.ToString(Ic);
        }

        internal static string Span(long first)
        {
            return first.ToString(Ic) + "-" + (first + RaceTimeline.SpanDays - 1).ToString(Ic);
        }

        internal static string YourDay(RaceTimeline timeline)
        {
            string text = "You are on day " + timeline.Today.ToString(Ic) + ".";
            switch (timeline.Ahead)
            {
                case TimelineAhead.Others: return text + " The others have already flown what is below.";
                case TimelineAhead.Own: return text + " You have already flown what is below.";
                case TimelineAhead.Both: return text + " What is below has already been flown.";
                default: return timeline.IsEmpty ? text + " Nothing flown yet." : text;
            }
        }

        internal static string EndsHere(long day)
        {
            return "flown to day " + day.ToString(Ic);
        }

        /// <summary>The ship, <c>Hopper 13 +2</c> with more behind it.</summary>
        internal static string ShipLine(TimelineItem item)
        {
            int more = item.Launches == null ? 0 : item.Launches.Count - 1;
            return Ship(item.ShipName) + (more > 0 ? " +" + more.ToString(Ic) : "");
        }

        /// <summary><c>launch</c>, <c>3 launches</c>; empty for the ship's name alone.</summary>
        internal static string LaunchWord(TimelineItem item)
        {
            return item.Launches == null ? "" : item.Launches.Count == 1 ? "launch" : LaunchCount(item.Launches.Count);
        }

        internal static string LaunchCount(int count)
        {
            return count == 0 ? "" : count.ToString(Ic) + (count == 1 ? " launch" : " launches");
        }

        internal static string LaunchHover(SpaceRaceView view, TimelineItem item, int player)
        {
            string name = Name(view.Players[player]);
            if (item.Launches == null)
                return name + ". Ship: " + Ship(item.ShipName) + ".";
            RaceLaunchView first = item.Launches[0];
            if (item.Launches.Count == 1)
                return name + " launched " + Ship(first.ShipName) + " on " + RaceText.DayAndTime(first.When)
                    + (first.Flight.LaunchSite.Length > 0 ? ", from " + RaceText.CleanTitle(first.Flight.LaunchSite) : "") + ".";
            const string end = ". None of them reached a milestone.";
            var text = new StringBuilder(name).Append(" launched ");
            for (int i = 0; i < item.Launches.Count; i++)
            {
                string ship = (i > 0 ? ", " : "") + Ship(item.Launches[i].ShipName) + " (" + RaceText.Day(item.Launches[i].When) + ")";
                string rest = i + 1 < item.Launches.Count ? " and " + (item.Launches.Count - i - 1).ToString(Ic) + " more" : "";
                if (i > 0 && text.Length + ship.Length + rest.Length + end.Length > HoverMost)
                {
                    text.Append(" and ").Append(item.Launches.Count - i).Append(" more");
                    break;
                }
                text.Append(ship);
            }
            return text.Append(end).ToString();
        }

        /// <summary>As the player typed it, on one line.</summary>
        internal static string Ship(string name)
        {
            return string.IsNullOrEmpty(name) ? UnnamedShip : RaceText.Clean(name, RaceText.MaxVesselNameLength, 1, true);
        }

        // ------------------------------------------------------------------ what to do next

        internal static string MoreInMilestones(int count)
        {
            return count <= 0 ? "" : count.ToString(Ic) + " more in " + Milestones;
        }

        internal static string GainPoints(RaceGain gain)
        {
            return "+" + gain.Points.ToBox();
        }

        /// <summary>What stands before and behind the other player's name: <c>1st before </c>, <c>, day 296</c>.</summary>
        internal static void GainPlace(RaceGain gain, out string before, out string after)
        {
            after = gain.PlaceTaken == 1 && gain.Other != null ? ", " + RaceText.Day(gain.Other.When) : "";
            before = gain.Other == null ? "nobody scored it yet" : gain.PlaceTaken == 1 ? "1st before " : RaceText.PlaceName(gain.PlaceTaken) + " place, after ";
        }

        internal static string GainHover(SpaceRaceView view, RaceGain gain, bool isBack)
        {
            string name = ShortMilestone(gain.Row.LadderRow.Id) + ". ", all = RacePoints.FromWhole(gain.Row.LadderRow.Points).ToShort();
            if (gain.Other == null)
                return name + "The first to score it gets " + all + " points.";
            if (gain.PlaceTaken > 1)
                return name + "As " + RaceText.PlaceName(gain.PlaceTaken) + " you get " + gain.Points.ToShort() + " of " + all + " points.";
            RacePoints had = RacePoints.FromWhole(gain.Row.LadderRow.Points) - gain.Points;
            return name + "Be there before " + Name(view.Players[gain.Other.Player]) + "'s " + RaceText.DayAndTime(gain.Other.When) + " and you are 1st: "
                + all + " points" + (had.IsNone ? "." : " in place of the " + had.ToShort() + " you have.")
                + (isBack ? " That day is behind you, so go back first." : "");
        }
    }
}
