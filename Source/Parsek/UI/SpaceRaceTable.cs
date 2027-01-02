using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Parsek
{
    /// <summary>Where the columns of the Milestones, Statistics and Records tabs stand, for one width. Pure.</summary>
    internal struct SpaceRaceColumns
    {
        internal const float PointsWidth = 52f, Gap = 5f, LeastNameWidth = 172f, MostNameWidth = 230f;

        internal float Width;
        internal float NameWidth;
        /// <summary>Each seat's, taken or not.</summary>
        internal float PlayerWidth;

        internal static SpaceRaceColumns For(float width, bool hasPoints)
        {
            float name = Mathf.Clamp(width * 0.21f, LeastNameWidth, MostNameWidth);
            return new SpaceRaceColumns
            {
                Width = width,
                NameWidth = name,
                PlayerWidth = Mathf.Max(0f, width - name - RaceSlots.SeatCount * Gap - (hasPoints ? PointsWidth + Gap : 0f)) / RaceSlots.SeatCount,
            };
        }

        internal float PlayerX(int seat)
        {
            return NameWidth + Gap + seat * (PlayerWidth + Gap);
        }

        internal float PointsX => PlayerX(RaceSlots.SeatCount);

        /// <summary>The first and the last of <paramref name="count"/> rows that show in a view of this height; none: (0, -1).</summary>
        internal static void VisibleRows(float scrollY, float viewHeight, float rowHeight, int count, out int first, out int last)
        {
            first = Mathf.Clamp(Mathf.FloorToInt(scrollY / rowHeight), 0, Mathf.Max(0, count - 1));
            last = Mathf.Min(count - 1, Mathf.FloorToInt((scrollY + viewHeight) / rowHeight));
        }

        /// <summary>The text, or its beginning and three dots when it is wider than <paramref name="width"/>.</summary>
        internal static string Shortened(string text, float width, Func<string, float> measure)
        {
            if (measure(text) <= width)
                return text;
            for (int kept = text.Length - 1; kept > 0; kept--)
            {
                string shorter = text.Substring(0, kept).TrimEnd() + "...";
                if (measure(shorter) <= width)
                    return shorter;
            }
            return "...";
        }
    }

    /// <summary>How wide a text is in the styles of the table, each with the insets of its label.</summary>
    internal struct SpaceRaceFonts
    {
        internal Func<string, float> Cell, Bold, Small;
    }

    internal enum SpaceRaceRowKind
    {
        /// <summary>How many records each player holds.</summary>
        Held,
        /// <summary>A world or a group, which a click opens or shuts.</summary>
        Heading,
        /// <summary>A milestone of the ladder; its cells are <see cref="SpaceRaceRow.Ladder"/>'s.</summary>
        Milestone,
        /// <summary>A line of the <see cref="StatBoard"/>.</summary>
        Entry,
    }

    internal enum SpaceRaceCellLook
    {
        /// <summary>A number that nobody wins, or that another one is better than.</summary>
        Plain,
        /// <summary>It counts for nothing, or there is nothing to count.</summary>
        Gray,
        /// <summary>The best one: the whole cell is filled.</summary>
        Filled,
        /// <summary>One of several that are the best in the same second.</summary>
        Shared,
    }

    /// <summary>What one player has in one row, as it is drawn.</summary>
    internal sealed class SpaceRaceCell
    {
        internal SpaceRaceCellLook Look;
        internal string Text = "";
        /// <summary>The ship and the day of a record, at the left; empty without room.</summary>
        internal string Beside = "";
        /// <summary>Null for the row's.</summary>
        internal string Hover;
    }

    /// <summary>One row of the table, with its finished texts.</summary>
    internal sealed class SpaceRaceRow
    {
        internal SpaceRaceRowKind Kind;
        /// <summary>Of a heading: what its open state is kept by.</summary>
        internal string Key;
        internal bool IsOpen;
        /// <summary>A thin line stands above it.</summary>
        internal bool HasRule;
        internal string Label;
        internal string LabelHover = "";
        /// <summary>Over the players' cells, where a cell has none of its own.</summary>
        internal string Hover = "";
        /// <summary>One per player; null for a <see cref="SpaceRaceRowKind.Milestone"/>, and for a heading without numbers.</summary>
        internal SpaceRaceCell[] Cells;
        internal RaceLineView Ladder;
    }

    /// <summary>
    /// The rows of the Milestones, Statistics and Records tabs (design 7.13). Pure, and over the table of the numbers alone: what an
    /// entry is, its heading and its unit are in <see cref="StatTable"/>. The window keeps what is built until the board, its width or
    /// what is open changes.
    /// </summary>
    internal sealed class SpaceRaceTable
    {
        /// <summary>The key of the heading that the worlds without a number share.</summary>
        internal const string MoreWorlds = "*more";
        /// <summary>Before the key of a group, which may be called as a world is.</summary>
        internal const string GroupMark = "group:";

        /// <summary>A ship's name that keeps fewer letters than this says nothing.</summary>
        private const int LeastShipLetters = 4;

        private readonly SpaceRaceView view;
        private readonly Dictionary<string, bool> turned;
        private readonly SpaceRaceColumns columns;
        private readonly SpaceRaceFonts fonts;
        private readonly Func<string, string> cargoName;
        private readonly StatTab lineTab;
        private readonly List<SpaceRaceRow> rows = new List<SpaceRaceRow>();
        private readonly List<StatLine> lines;

        /// <param name="turned">What the player opened (true) or shut (false), by <see cref="SpaceRaceRow.Key"/>; null for everything open.</param>
        /// <param name="cargoName">What the game calls a resource.</param>
        internal static List<SpaceRaceRow> Build(SpaceRaceView view, SpaceRaceTab tab, Dictionary<string, bool> turned, SpaceRaceColumns columns,
            SpaceRaceFonts fonts, Func<string, string> cargoName)
        {
            var table = new SpaceRaceTable(view, tab, turned, columns, fonts, cargoName);
            table.Fill();
            return table.rows;
        }

        private SpaceRaceTable(SpaceRaceView view, SpaceRaceTab tab, Dictionary<string, bool> turned, SpaceRaceColumns columns, SpaceRaceFonts fonts, Func<string, string> cargoName)
        {
            this.view = view;
            this.turned = turned;
            this.columns = columns;
            this.fonts = fonts;
            this.cargoName = cargoName;
            lineTab = tab == SpaceRaceTab.Statistics ? StatTab.Statistics : tab == SpaceRaceTab.Records ? StatTab.Records : StatTab.Milestones;
            lines = view.Stats == null ? new List<StatLine>() : view.Stats.Lines.Where(l => l.Entry.Tab == lineTab).ToList();
        }

        private bool IsOpen(string key, bool byItself)
        {
            if (turned == null)
                return true;
            bool isOpen;
            return turned.TryGetValue(key, out isOpen) ? isOpen : byItself;
        }

        private void Fill()
        {
            if (lineTab == StatTab.Records && view.Stats != null)
                rows.Add(new SpaceRaceRow
                {
                    Kind = SpaceRaceRowKind.Held, Label = SpaceRaceText.RecordsHeld, LabelHover = SpaceRaceText.RecordsHeldHover, Hover = SpaceRaceText.RecordsHeldHover,
                    Cells = CellsOf(p => !view.Stats.FlightsCounted[p] && view.Stats.HeldCounts[p] == 0 ? null
                        : new SpaceRaceCell { Text = Number(view.Stats.HeldCounts[p]), Look = view.Stats.HeldCounts[p] == 0 ? SpaceRaceCellLook.Gray : SpaceRaceCellLook.Plain }),
                });
            // Every ladder begins at the home world.
            string home = view.Lines.Count > 0 ? view.Lines[0].World : RacePlanetPlace.Home;
            if (lineTab != StatTab.Milestones)
                foreach (IGrouping<string, StatLine> group in lines.Where(l => l.World == null).GroupBy(l => l.Entry.Group))
                    AddGroup(group.Key, group.ToList());
            AddWorlds(home);
        }

        private void AddGroup(string name, List<StatLine> of)
        {
            SpaceRaceRow heading = Heading(GroupMark + name, name, lineTab != StatTab.Records, of);
            if (heading.IsOpen)
                of.ForEach(AddLine);
        }

        // ------------------------------------------------------------------ the worlds

        private void AddWorlds(string home)
        {
            int top = rows.Count;
            var more = new List<string>();
            foreach (string world in WorldsInOrder())
            {
                if (!HasLines(world, home))
                    continue;
                if (world == home || HasNumber(world))
                    AddWorld(world, home, lineTab != StatTab.Records);
                else
                    more.Add(world);
            }
            // One line in place of one line says less.
            if (more.Count == 1)
                AddWorld(more[0], home, false);
            else if (more.Count > 1 && Heading(MoreWorlds, SpaceRaceText.MoreWorlds(more.Count), false, null).IsOpen)
                more.ForEach(world => AddWorld(world, home, false));
            if (top > 0 && rows.Count > top)
                rows[top].HasRule = true;
        }

        /// <summary>As the ladder has them, and behind them those of the numbers alone.</summary>
        private IEnumerable<string> WorldsInOrder()
        {
            return view.Lines.Select(l => l.World).Concat(lines.Select(l => l.World)).Where(w => w != null).Distinct(StringComparer.Ordinal).ToList();
        }

        private bool HasLines(string world, string home)
        {
            return lineTab == StatTab.Milestones && view.Lines.Exists(l => l.Row != null && l.World == world) || LinesOf(world, home).Any();
        }

        private IEnumerable<StatLine> LinesOf(string world, string home)
        {
            return lines.Where(l => l.World == world || l.World == null && lineTab == StatTab.Milestones && world == home);
        }

        /// <summary>Somebody did something there, whatever tab shows it: the same worlds have a line of their own on each.</summary>
        private bool HasNumber(string world)
        {
            return view.Lines.Exists(l => l.World == world && l.Cells != null && Array.Exists(l.Cells, c => c.Date != null))
                || view.Stats != null && view.Stats.Lines.Any(l => l.World == world && Array.Exists(l.Cells, c => c != null));
        }

        private void AddWorld(string world, string home, bool isOpen)
        {
            List<StatLine> of = LinesOf(world, home).ToList();
            if (!Heading(world, world, isOpen, of).IsOpen)
                return;
            if (lineTab == StatTab.Milestones)
                foreach (RaceLineView line in view.Lines)
                {
                    if (line.Row != null && line.World == world)
                        rows.Add(new SpaceRaceRow
                        {
                            Kind = SpaceRaceRowKind.Milestone, Ladder = line, Label = CutLabel(MilestoneWords.Step(line.Row.LadderRow.Id)),
                            LabelHover = SpaceRaceText.StepHover(line.Row.LadderRow.Id) ?? "",
                        });
                }
            of.ForEach(AddLine);
        }

        // ------------------------------------------------------------------ one row

        /// <param name="of">The lines under it, for the records each player holds among them; null for none.</param>
        private SpaceRaceRow Heading(string key, string name, bool isOpen, List<StatLine> of)
        {
            isOpen = IsOpen(key, isOpen);
            bool hasCounts = lineTab == StatTab.Records && !isOpen && of != null;
            string hover = hasCounts ? SpaceRaceText.CountsHover : SpaceRaceText.FoldHover;
            var row = new SpaceRaceRow
            {
                Kind = SpaceRaceRowKind.Heading, Key = key, IsOpen = isOpen, LabelHover = hover, Hover = hover,
                Label = SpaceRaceColumns.Shortened(SpaceRaceWindowUI.Arrow(isOpen) + name, columns.NameWidth, fonts.Bold),
            };
            if (hasCounts)
                row.Cells = CellsOf(p =>
                {
                    int held = of.Count(l => l.Holders.Contains(p));
                    return held == 0 ? null : new SpaceRaceCell { Text = Number(held), Look = SpaceRaceCellLook.Gray };
                });
            rows.Add(row);
            return row;
        }

        private void AddLine(StatLine line)
        {
            string name = NameOf(line);
            rows.Add(new SpaceRaceRow
            {
                Kind = SpaceRaceRowKind.Entry, Label = CutLabel(name),
                LabelHover = SpaceRaceText.LineHover(view, line, name, true), Hover = SpaceRaceText.LineHover(view, line, name, false),
                Cells = CellsOf(p => CellOf(line, name, p)),
            });
        }

        private string NameOf(StatLine line)
        {
            return line.Entry.Names == null ? line.Title : line.Name == FlightHandover.StoredParts ? SpaceRaceText.StoredParts : SpaceRaceText.Cargo(cargoName(line.Name));
        }

        private string CutLabel(string label)
        {
            return SpaceRaceColumns.Shortened(label, columns.NameWidth - SpaceRaceWindowUI.StepIndent, fonts.Cell);
        }

        private SpaceRaceCell[] CellsOf(Func<int, SpaceRaceCell> of)
        {
            return Enumerable.Range(0, view.Players.Count).Select(of).ToArray();
        }

        private static string Number(int count)
        {
            return StatUnits.Show(StatUnit.Count, count, default(GameCalendar));
        }

        private SpaceRaceCell CellOf(StatLine line, string name, int player)
        {
            StatCell cell = line.Cells[player];
            string hover = SpaceRaceText.CellRemark(view, line, name, player);
            if (cell == null)
                return hover == null ? null : new SpaceRaceCell { Hover = hover };
            bool isTotal = line.Entry.IsTotal, holds = line.Holders.Contains(player), counts = isTotal || cell.Counts;
            var made = new SpaceRaceCell
            {
                Hover = hover,
                Look = holds ? line.Holders.Count == 1 ? SpaceRaceCellLook.Filled : SpaceRaceCellLook.Shared
                    : !counts || cell.HasOlderRule || isTotal && cell.Shared.Value == 0 ? SpaceRaceCellLook.Gray : SpaceRaceCellLook.Plain,
            };
            Func<string, float> measure = made.Look == SpaceRaceCellLook.Filled ? fonts.Bold : fonts.Cell;
            made.Text = SpaceRaceColumns.Shortened(SpaceRaceText.Value(view, line, player, text => measure(text) <= columns.PlayerWidth), columns.PlayerWidth, measure);
            if (holds && lineTab == StatTab.Records)
                made.Beside = Beside(line, cell, columns.PlayerWidth - measure(made.Text));
            return made;
        }

        /// <summary><c>Mountaineer, day 60</c>; a long ship's name is cut, and the day never.</summary>
        private string Beside(StatLine line, StatCell cell, float room)
        {
            string day = RaceText.Day(RaceDate.Of(cell.Shared.UT, view.Calendar));
            if (cell.ShipName == null || line.Entry.AddsUp)
                return fonts.Small(day) <= room ? day : "";
            string ship = SpaceRaceText.Ship(cell.ShipName);
            string cut = SpaceRaceColumns.Shortened(ship, room, text => fonts.Small(text + ", " + day));
            return cut.Length < Math.Min(ship.Length, LeastShipLetters + 3) || fonts.Small(cut + ", " + day) > room ? "" : cut + ", " + day;
        }
    }
}
