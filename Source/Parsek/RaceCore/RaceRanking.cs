using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek
{
    /// <summary>One player's column of the Ranking and Timeline tabs.</summary>
    internal sealed class RaceColumn
    {
        /// <summary>A place in <see cref="SpaceRaceView.Players"/>.</summary>
        internal int Player;
        /// <summary>1 plus the players with more points; 0 for one without a point.</summary>
        internal int Rank;
        /// <summary>What the player is ranked by.</summary>
        internal RacePoints Points;
        /// <summary>Of the most points anybody has, from 0 to 1.</summary>
        internal float Share;

        /// <summary>The players by points, in a later stage by those gained in it; those level by name; their ids are chance.</summary>
        internal static List<RaceColumn> Of(SpaceRaceView view)
        {
            List<RacePoints> points = view.Players.ConvertAll(p => view.RanksByGained ? p.Gained : p.Points);
            List<int> order = Enumerable.Range(0, view.Players.Count).OrderByDescending(p => points[p])
                .ThenBy(p => view.Players[p].DisplayName, StringComparer.Ordinal).ToList();
            return order.ConvertAll(p => new RaceColumn
            {
                Player = p,
                Rank = points[p].IsNone ? 0 : 1 + order.Count(q => points[q].CompareTo(points[p]) > 0),
                Points = points[p],
                Share = points[p].PartOf(points[order[0]]),
            });
        }
    }

    /// <summary>One line of a player's column: a world's heading, or a milestone reached there.</summary>
    internal sealed class RankingLine
    {
        internal string World;
        /// <summary>Of a heading: what the player has there.</summary>
        internal RacePoints Points;
        /// <summary>Of a heading: its milestones are listed.</summary>
        internal bool IsOpen;
        /// <summary>Null for a heading.</summary>
        internal RaceDateView Date;
        /// <summary>It lies after the local player's own day.</summary>
        internal bool IsAhead;
    }

    /// <summary>A milestone the local player can still gain points by.</summary>
    internal sealed class RaceGain
    {
        internal BoardRow Row;
        /// <summary>What it brings more than the player has.</summary>
        internal RacePoints Points;
        /// <summary>The place it would be.</summary>
        internal int PlaceTaken;
        /// <summary>Whom it would be before (as 1st) or behind; null while nobody has the milestone.</summary>
        internal RaceDateView Other;
    }

    /// <summary>
    /// The Ranking tab of the Space Race window (design 7.13): the players by points, each with what they
    /// reached, and what the local player can do next. Numbers and codes; the words are <c>SpaceRaceText</c>'s.
    /// </summary>
    internal sealed class RaceRanking
    {
        internal List<RaceColumn> Columns;
        /// <summary>By column.</summary>
        internal List<RankingLine>[] Lines;
        /// <summary>What flying on brings, the most first.</summary>
        internal readonly List<RaceGain> FlyOn = new List<RaceGain>();
        /// <summary>What going back brings: the 1st place of a date that is over.</summary>
        internal readonly List<RaceGain> GoBack = new List<RaceGain>();
        /// <summary>Of the others' milestones with a place, which <see cref="FlyOn"/> and <see cref="GoBack"/> go by.</summary>
        private readonly List<double> dates = new List<double>();

        /// <param name="nowUT">Of the local player's game.</param>
        /// <param name="shut">The worlds whose milestones are not listed.</param>
        internal static RaceRanking Build(SpaceRaceView view, double nowUT, ICollection<string> shut)
        {
            var ranking = new RaceRanking { Columns = RaceColumn.Of(view) };
            long today = RaceDate.Of(nowUT, view.Calendar).Day;
            ranking.Lines = ranking.Columns.ConvertAll(c => LinesOf(view, c.Player, today, shut)).ToArray();
            int own = view.Players.FindIndex(p => p.IsLocal);
            // After an end nothing more is decided before the next stage.
            if (own >= 0 && view.Winners == null && !view.IsFinal && !view.Players[own].Disclosure.NotScoring)
                ranking.FindGains(view, own, nowUT);
            return ranking;
        }

        /// <summary>
        /// What was made at <paramref name="madeAt"/> is not true at <paramref name="nowUT"/>: a rival's date lies
        /// between the two.
        /// </summary>
        internal bool IsOver(double madeAt, double nowUT)
        {
            double from = Math.Min(madeAt, nowUT), to = Math.Max(madeAt, nowUT);
            foreach (double date in dates)
            {
                if (date > from && date <= to)
                    return true;
            }
            return false;
        }

        private static List<RankingLine> LinesOf(SpaceRaceView view, int player, long today, ICollection<string> shut)
        {
            var lines = new List<RankingLine>();
            RankingLine heading = null;
            foreach (RaceLineView row in view.Lines)
            {
                RaceDateView date = row.Row == null ? null : row.Cells[player].Date;
                if (date == null)
                    continue;
                if (heading == null || heading.World != row.World)
                    lines.Add(heading = new RankingLine { World = row.World, IsOpen = !shut.Contains(row.World) });
                heading.Points += date.Points;
                if (heading.IsOpen)
                    lines.Add(new RankingLine { World = row.World, Date = date, IsAhead = date.When.Day > today });
            }
            return lines;
        }

        private void FindGains(SpaceRaceView view, int own, double nowUT)
        {
            var reached = new HashSet<string>(StringComparer.Ordinal) { view.Lines[0].World };
            foreach (RaceLineView row in view.Lines)
            {
                if (row.Row != null && row.Cells[own].Date != null)
                    reached.Add(row.World);
            }
            string next = null;
            var openWorld = new List<RaceGain>();
            foreach (RaceLineView row in view.Lines)
            {
                if (row.Row == null)
                    continue;
                int points = row.Row.LadderRow.Points;
                List<RaceDateView> rivals = row.Cells.Where((c, p) => p != own && c.Date != null && c.Date.PlaceTaken > 0)
                    .Select(c => c.Date).OrderBy(d => d.PlaceTaken).ToList();
                foreach (RaceDateView rival in rivals)
                    dates.Add(rival.Entry.Reached.UT);
                // A date the player knows of cannot be beaten in such a game, wherever the own clock stands.
                List<RaceDateView> ahead = rivals.FindAll(d => view.NoRetakes || d.Entry.Reached.UT <= nowUT);
                RaceDateView mine = row.Cells[own].Date;
                // Stock gives a milestone once, so also one that does not score is not flown again. A set is no next step: its parts are.
                if (mine == null && (rivals.Count > 0 || !row.Row.LadderRow.IsSet))
                {
                    var gain = new RaceGain
                    {
                        Row = row.Row, PlaceTaken = 1 + ahead.Count, Points = RacePoints.OfPlace(points, 1 + ahead.Count),
                        Other = ahead.LastOrDefault() ?? rivals.FirstOrDefault(),
                    };
                    if (rivals.Count > 0 || reached.Contains(row.World))
                        FlyOn.Add(gain);
                    else if (next == null || next == row.World)
                    {
                        next = row.World;
                        openWorld.Add(gain);
                    }
                }
                if (!view.NoRetakes && row.Row.Holders.Count > 0 && !row.Row.Holders.Contains(own) && row.Row.HeldUT <= nowUT)
                    GoBack.Add(new RaceGain
                    {
                        Row = row.Row, PlaceTaken = 1, Other = rivals[0],
                        Points = RacePoints.FromWhole(points) - (mine == null ? default(RacePoints) : mine.Points),
                    });
            }
            if (FlyOn.Count == 0)
                FlyOn.AddRange(openWorld);
            SortByPoints(FlyOn);
            SortByPoints(GoBack);
        }

        /// <summary>The most first, the others in the order of the ladder.</summary>
        private static void SortByPoints(List<RaceGain> gains)
        {
            List<RaceGain> sorted = gains.OrderByDescending(g => g.Points).ToList();
            gains.Clear();
            gains.AddRange(sorted);
        }
    }
}
