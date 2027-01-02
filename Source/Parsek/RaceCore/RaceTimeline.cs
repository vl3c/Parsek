using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek
{
    /// <summary>One line in a player's column of one day: a milestone, a launch or several, or the ship of what follows.</summary>
    internal sealed class TimelineItem
    {
        /// <summary>Null for a launch or a ship's name.</summary>
        internal RaceDateView Date;
        /// <summary>One, or several that brought nothing; null for the others.</summary>
        internal List<RaceLaunchView> Launches;
        /// <summary>The first launch's ship, or the one the milestones below were flown with; null when nothing says it.</summary>
        internal string ShipName;
    }

    /// <summary>What one player has in one row of the Timeline.</summary>
    internal sealed class TimelineCell
    {
        internal readonly List<TimelineItem> Items = new List<TimelineItem>();
        /// <summary>The player's game had come so far.</summary>
        internal bool IsFlown;
        /// <summary>Of a <see cref="TimelineRowKind.FlownTo"/> row: the player's flights end here.</summary>
        internal bool EndsHere;
        /// <summary>Of a span: the launches in it.</summary>
        internal int Launches;
        /// <summary>Of a span: the points of the milestones in it.</summary>
        internal RacePoints Points;
    }

    internal enum TimelineRowKind
    {
        /// <summary>The heading of <see cref="RaceTimeline.SpanDays"/> days.</summary>
        Span,
        Day,
        /// <summary>The last day of what one player or more have flown.</summary>
        FlownTo,
        /// <summary>The local player's own day.</summary>
        You,
    }

    internal sealed class TimelineRow
    {
        internal TimelineRowKind RowKind;
        /// <summary>The first one of a span.</summary>
        internal long Day;
        /// <summary>By column; null for <see cref="TimelineRowKind.You"/>.</summary>
        internal TimelineCell[] Cells;
        /// <summary>It lies after the local player's own day.</summary>
        internal bool IsAhead;
        /// <summary>The second of the two shades the days take turns in.</summary>
        internal bool IsStriped;
        /// <summary>Of a span: its days are listed.</summary>
        internal bool IsOpen;
        /// <summary>How many lines high it is.</summary>
        internal int Lines = 1;
    }

    /// <summary>Who has flights after the local player's own day.</summary>
    internal enum TimelineAhead
    {
        Nobody,
        Others,
        /// <summary>The local player alone, who went back.</summary>
        Own,
        Both,
    }

    /// <summary>
    /// The Timeline tab of the Space Race window (design 7.13): one row for each game day with anything in
    /// it, a column for each player. A launch whose mission brought no milestone is gathered with the ones
    /// next to it. Past <see cref="FoldAbove"/> lines the days are folded in spans, of which only the local
    /// player's own is open at first.
    /// </summary>
    internal sealed class RaceTimeline
    {
        internal const int SpanDays = 100;
        internal const int FoldAbove = 60;

        internal List<RaceColumn> Columns;
        internal readonly List<TimelineRow> Rows = new List<TimelineRow>();
        /// <summary>The local player's own day.</summary>
        internal long Today;
        internal TimelineAhead Ahead;
        /// <summary>Nobody has launched or reached anything.</summary>
        internal bool IsEmpty;

        private SpaceRaceView view;
        // By day and column; a day is there when anything is in it.
        private readonly SortedDictionary<long, TimelineCell[]> days = new SortedDictionary<long, TimelineCell[]>();

        /// <param name="nowUT">Of the local player's game.</param>
        /// <param name="launches">With the launches and the ships' names.</param>
        /// <param name="turned">The first days of the spans a player opened or shut.</param>
        internal static RaceTimeline Build(SpaceRaceView view, double nowUT, bool launches, ICollection<long> turned, int foldAbove = FoldAbove)
        {
            var timeline = new RaceTimeline { view = view, Columns = RaceColumn.Of(view), Today = Math.Max(1, RaceDate.Of(nowUT, view.Calendar).Day) };
            for (int column = 0; column < timeline.Columns.Count; column++)
                timeline.Place(column, launches);
            timeline.IsEmpty = timeline.days.Count == 0 && view.Launches.Count == 0 && !view.Players.Exists(p => p.HasFlown && !p.IsLocal);
            timeline.Ahead = timeline.WhoIsAhead();
            timeline.MakeRows(turned, foldAbove);
            return timeline;
        }

        /// <summary>A flight that is listed as a launch: it begins at one, and at a date that can be shown.</summary>
        internal static bool IsLaunch(StandingRecording rec) => rec.LaunchSite != null && RaceDate.CanBeShown(rec.StartUT);

        internal static long SpanOf(long day)
        {
            return (day - 1) / SpanDays * SpanDays + 1;
        }

        // ------------------------------------------------------------------ a player's column

        private struct TimelineMoment
        {
            internal double UT;
            internal long Day;
            internal RaceLaunchView Started;
            internal RaceDateView Date;
        }

        private void Place(int column, bool launches)
        {
            int player = Columns[column].Player;
            // A row's other dates are in the hover.
            List<RaceDateView> dates = view.Dates.FindAll(d => d.Player == player && d.When.IsKnown && d.IsInCell);
            List<TimelineMoment> events = dates.ConvertAll(d => new TimelineMoment { UT = d.Entry.Reached.UT, Day = d.When.Day, Date = d });
            if (launches)
                events.InsertRange(0, view.Launches.FindAll(l => l.Player == player)
                    .ConvertAll(l => new TimelineMoment { UT = l.Flight.StartUT, Day = l.When.Day, Started = l }));
            var fruitful = new HashSet<string>(dates.Where(d => d.Flight != null).Select(d => d.Flight.TreeId), StringComparer.Ordinal);
            var run = new List<TimelineMoment>();
            string named = null;
            foreach (TimelineMoment at in events.OrderBy(e => e.UT))
            {
                if (at.Started != null && !fruitful.Contains(at.Started.Flight.TreeId))
                {
                    if (run.Count > 0 && (SpanOf(run[0].Day) != SpanOf(at.Day) || run[0].Day > Today != at.Day > Today))
                        Gather(column, run);
                    run.Add(at);
                    named = null;
                    continue;
                }
                Gather(column, run);
                if (at.Started != null)
                {
                    Add(at.Day, column, new TimelineItem { Launches = new List<RaceLaunchView> { at.Started }, ShipName = at.Started.ShipName });
                    named = at.Started.ShipName;
                    continue;
                }
                if (launches && at.Date.ShipName != null && at.Date.ShipName != named)
                    Add(at.Day, column, new TimelineItem { ShipName = named = at.Date.ShipName });
                Add(at.Day, column, new TimelineItem { Date = at.Date });
            }
            Gather(column, run);
        }

        private void Gather(int column, List<TimelineMoment> run)
        {
            if (run.Count > 0)
                Add(run[0].Day, column, new TimelineItem { Launches = run.ConvertAll(e => e.Started), ShipName = run[0].Started.ShipName });
            run.Clear();
        }

        private void Add(long day, int column, TimelineItem item)
        {
            TimelineCell[] cells;
            if (!days.TryGetValue(day, out cells))
                days[day] = cells = NewCells(day);
            cells[column].Items.Add(item);
        }

        private TimelineCell[] NewCells(long day)
        {
            return Columns.Select(c => new TimelineCell { IsFlown = day <= LastDayOf(view.Players[c.Player]) }).ToArray();
        }

        private long LastDayOf(RacePlayerBlock player)
        {
            return Math.Max(player.IsLocal ? Today : 0, player.HasFlown ? player.Frontier.Day : 0);
        }

        private TimelineAhead WhoIsAhead()
        {
            bool own = false, others = false;
            foreach (KeyValuePair<long, TimelineCell[]> day in days.Where(d => d.Key > Today))
            {
                for (int column = 0; column < day.Value.Length; column++)
                {
                    if (day.Value[column].Items.Count == 0)
                        continue;
                    if (view.Players[Columns[column].Player].IsLocal)
                        own = true;
                    else
                        others = true;
                }
            }
            return own ? (others ? TimelineAhead.Both : TimelineAhead.Own) : others ? TimelineAhead.Others : TimelineAhead.Nobody;
        }

        // ------------------------------------------------------------------ the rows

        private void MakeRows(ICollection<long> turned, int foldAbove)
        {
            // A player's column ends at the last day flown; the local one's at the line of the own day.
            ILookup<long, int> ends = Enumerable.Range(0, Columns.Count)
                .Where(c => !view.Players[Columns[c].Player].IsLocal && LastDayOf(view.Players[Columns[c].Player]) > 0)
                .ToLookup(c => view.Players[Columns[c].Player].Frontier.Day);
            var all = new SortedSet<long>(days.Keys.Concat(ends.Select(e => e.Key))) { Today };
            bool folds = days.Values.Sum(LinesOf) > foldAbove;
            bool striped = false;
            foreach (IGrouping<long, long> span in all.GroupBy(SpanOf))
            {
                bool isOwn = span.Key == SpanOf(Today), isOpen = !folds || isOwn != turned.Contains(span.Key);
                if (folds)
                    Rows.Add(HeadingOf(span.Key, isOpen));
                foreach (long day in span)
                {
                    bool hasItems = days.ContainsKey(day), isEnd = ends.Contains(day), isAhead = day > Today;
                    if (hasItems || isEnd)
                        striped = !striped;
                    if (isOpen && hasItems)
                        Rows.Add(new TimelineRow
                            { RowKind = TimelineRowKind.Day, Day = day, Cells = days[day], IsAhead = isAhead, IsStriped = striped, Lines = LinesOf(days[day]) });
                    if (isOpen && isEnd)
                    {
                        TimelineCell[] cells = NewCells(day);
                        for (int column = 0; column < cells.Length; column++)
                        {
                            cells[column].EndsHere = ends[day].Contains(column);
                            cells[column].IsFlown = cells[column].EndsHere || day < LastDayOf(view.Players[Columns[column].Player]);
                        }
                        Rows.Add(new TimelineRow { RowKind = TimelineRowKind.FlownTo, Day = day, Cells = cells, IsAhead = isAhead, IsStriped = striped });
                    }
                    // Said also where its days are shut.
                    if (day == Today)
                        Rows.Add(new TimelineRow { RowKind = TimelineRowKind.You, Day = day });
                }
            }
        }

        private static int LinesOf(TimelineCell[] cells)
        {
            return Math.Max(1, cells.Length == 0 ? 0 : cells.Max(c => c.Items.Count));
        }

        private TimelineRow HeadingOf(long first, bool isOpen)
        {
            var cells = new TimelineCell[Columns.Count];
            for (int column = 0; column < cells.Length; column++)
            {
                TimelineCell cell = cells[column] = new TimelineCell();
                foreach (TimelineItem item in days.Where(d => SpanOf(d.Key) == first).SelectMany(d => d.Value[column].Items))
                {
                    if (item.Date != null)
                        cell.Points += item.Date.Points;
                    else if (item.Launches != null)
                        cell.Launches += item.Launches.Count;
                }
            }
            return new TimelineRow { RowKind = TimelineRowKind.Span, Day = first, Cells = cells, IsOpen = isOpen, IsAhead = first > Today };
        }
    }
}
