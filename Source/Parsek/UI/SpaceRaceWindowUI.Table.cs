using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    // The Milestones, Statistics and Records tabs: one table, whose rows SpaceRaceTable makes. Only the rows in view are drawn.
    internal sealed partial class SpaceRaceWindowUI
    {
        /// <summary>Between the names and the first row.</summary>
        private const float NamesGap = 4f;
        private const float BesideAlpha = 0.85f;

        /// <summary>What the player opened (true) or shut (false), for each tab.</summary>
        private readonly Dictionary<SpaceRaceTab, Dictionary<string, bool>> turnedRows = new Dictionary<SpaceRaceTab, Dictionary<string, bool>>();

        private List<SpaceRaceRow> table;
        /// <summary>What <see cref="table"/> was made for.</summary>
        private SpaceRaceView tableOf;
        private SpaceRaceTab tableTab;
        private float tableWidth;
        /// <summary>The players from the left column on: as the Ranking has them, so that nobody's column moves from tab to tab.</summary>
        private List<RaceColumn> tableSeats;

        /// <summary>A text and its hover for one call; a new one for every cell of every frame would be thrown away at once.</summary>
        private readonly GUIContent once = new GUIContent();
        private readonly GUIContent pointsSays = new GUIContent(SpaceRaceText.PointsHeader, SpaceRaceText.PointsHover);
        /// <summary>How many installed parts do not score; null until it is drawn.</summary>
        private GUIContent installedSays;

        /// <summary>Opens or shuts a heading by hand, as a click does.</summary>
        private void Turn(SpaceRaceRow row)
        {
            TurnedOn(tab)[row.Key] = !row.IsOpen;
            table = null;
        }

        private Dictionary<string, bool> TurnedOn(SpaceRaceTab on)
        {
            Dictionary<string, bool> turned;
            if (!turnedRows.TryGetValue(on, out turned))
                turnedRows[on] = turned = new Dictionary<string, bool>(StringComparer.Ordinal);
            return turned;
        }

        private void MakeTable(SpaceRaceColumns columns)
        {
            if (table != null && tableOf == view && tableTab == tab && tableWidth == columns.Width)
                return;
            Stopwatch time = Stopwatch.StartNew();
            var fonts = new SpaceRaceFonts { Cell = t => WidthOf(t, right), Bold = t => WidthOf(t, boldRight), Small = t => WidthOf(t, small) };
            table = SpaceRaceTable.Build(view, tab, galleryIsOpen ? null : TurnedOn(tab), columns, fonts, ResourceName);
            tableOf = view;
            tableTab = tab;
            tableWidth = columns.Width;
            tableSeats = RaceColumn.Of(view);
            ParsekLog.VerboseRateLimited("UI", "space-race-table " + tab, string.Format(CultureInfo.InvariantCulture, "Space Race table: tab={0} rows={1} players={2} ms={3:F1}",
                tab, table.Count, view.Players.Count, time.Elapsed.TotalMilliseconds));
        }

        /// <summary>What the game calls a resource; of one that this install does not have the name its config has.</summary>
        private static string ResourceName(string name)
        {
            string shown = ResourceNameHere(name);
            // KSP keeps a word's grammar behind a caret.
            int grammar = shown == null ? -1 : shown.IndexOf('^');
            if (grammar >= 0)
                shown = shown.Substring(0, grammar);
            return string.IsNullOrEmpty(shown) ? name : shown;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string ResourceNameHere(string name) => PartResourceLibrary.Instance?.GetDefinition(name)?.displayName;

        // ------------------------------------------------------------------ drawing

        /// <param name="race">Null for a synthetic board.</param>
        private void DrawTable(RaceRuntime race)
        {
            Rect body = GUILayoutUtility.GetRect(0f, 0f, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            // As in DrawColumns.
            if (Event.current.type == EventType.Layout || body.width < 2f)
                return;
            bool hasPoints = tab == SpaceRaceTab.Milestones;
            SpaceRaceColumns columns = SpaceRaceColumns.For(body.width - ScrollbarWidth(), hasPoints);
            MakeTable(columns);
            ColumnsOffForTesting = columns.PointsX + (hasPoints ? SpaceRaceColumns.PointsWidth : -SpaceRaceColumns.Gap) - columns.Width;
            FillPanel(new Rect(body.x, body.y, columns.NameWidth, body.height), true);
            for (int seat = 0; seat < RaceSlots.SeatCount; seat++)
                FillPanel(new Rect(body.x + columns.PlayerX(seat), body.y, columns.PlayerWidth, body.height), seat < tableSeats.Count);
            if (hasPoints)
                FillPanel(new Rect(body.x + columns.PointsX, body.y, SpaceRaceColumns.PointsWidth, body.height), true);
            float head = DrawNames(body, columns.PlayerX, columns.PlayerWidth, tableSeats, hasPoints, race);
            if (hasPoints)
            {
                if (installedSays == null)
                    installedSays = new GUIContent(Shortened(SpaceRaceText.UncountedInstalled(view.UncountedInstalled), columns.NameWidth, muted),
                        SpaceRaceText.UncountedInstalledHover(view.UncountedInstalled));
                Text(new Rect(body.x, body.y, columns.NameWidth, HeadHeight), installedSays, muted);
                Text(new Rect(body.x + columns.PointsX, body.y, SpaceRaceColumns.PointsWidth, HeadHeight), pointsSays, right);
            }
            var list = new Rect(body.x, body.y + head, body.width, Mathf.Max(0f, body.height - head));
            scrollViewHeight = list.height;
            if (table.Count == 0)
            {
                Word(new Rect(list.x, list.y, list.width, RowHeight), hasPoints ? SpaceRaceText.NoMilestones : SpaceRaceText.NoNumbers, muted);
                return;
            }
            scroll = GUI.BeginScrollView(list, scroll, new Rect(0f, 0f, columns.Width, table.Count * RowHeight), false, true);
            int first, last;
            SpaceRaceColumns.VisibleRows(scroll.y, list.height, RowHeight, table.Count, out first, out last);
            List<SpaceRaceRow> rows = table;
            // A click takes the rows away.
            for (int i = first; i <= last && table == rows; i++)
                DrawRow(new Rect(0f, i * RowHeight, columns.Width, RowHeight), columns, rows[i]);
            GUI.EndScrollView();
        }

        private static void FillPanel(Rect at, bool isTaken)
        {
            Fill(at, new Color(0f, 0f, 0f, isTaken ? PanelAlpha : FreeSeatAlpha));
        }

        /// <summary>
        /// The names over the columns, each in its player's color, and beside it who it is for this player and whether they score. Where
        /// that has no room beside a name it stands in a line of its own.
        /// </summary>
        /// <param name="hasSwitches">A rival's name is the switch that shows their flights.</param>
        /// <param name="race">Null for a synthetic board, whose switches do nothing.</param>
        /// <returns>The height of it.</returns>
        private float DrawNames(Rect body, Func<int, float> x, float width, List<RaceColumn> seats, bool hasSwitches, RaceRuntime race)
        {
            bool isUnder = false;
            foreach (RaceColumn seat in seats)
            {
                RacePlayerBlock player = view.Players[seat.Player];
                string word = SpaceRaceText.BesideName(player);
                isUnder |= word.Length > 0 && WidthOf(NameIn(player, width, hasSwitches).text, NameStyle(player, hasSwitches)) + WidthOf(word, muted) > width;
            }
            for (int seat = 0; seat < RaceSlots.SeatCount; seat++)
            {
                var line = new Rect(body.x + x(seat), body.y, width, HeadHeight);
                if (seat >= seats.Count)
                {
                    Word(line, SpaceRaceText.FreePlace, muted);
                    continue;
                }
                RacePlayerBlock player = view.Players[seats[seat].Player];
                GUIContent name = NameIn(player, width, hasSwitches);
                GUIStyle style = NameStyle(player, hasSwitches);
                float nameWidth = Mathf.Min(width, WidthOf(name.text, style));
                Color before = GUI.contentColor;
                GUI.contentColor = ColorOf(player.Look, 1f);
                if (style == bigSwitch)
                    DrawShowSwitch(new Rect(line.x, line.y + (HeadHeight - SwitchHeight) / 2f, nameWidth, SwitchHeight), name, player, race);
                else
                    Text(new Rect(line.x, line.y, nameWidth, line.height), name, style);
                GUI.contentColor = before;
                Rect word = isUnder ? new Rect(line.x, line.yMax - 2f, width, RowHeight) : new Rect(line.x + nameWidth, line.y, width - nameWidth, line.height);
                string text = SpaceRaceText.BesideName(player);
                if (text.Length > 0)
                    Text(word, new GUIContent(isUnder ? Shortened(text, width, muted) : text, name.tooltip), muted);
            }
            return HeadHeight + (isUnder ? RowHeight : 0f) + NamesGap;
        }

        private GUIStyle NameStyle(RacePlayerBlock player, bool hasSwitches)
        {
            return hasSwitches && !player.IsLocal ? bigSwitch : big;
        }

        private GUIContent NameIn(RacePlayerBlock player, float width, bool hasSwitches)
        {
            GUIContent text;
            if (!texts.TryGetValue(player, out text))
                texts[player] = text = new GUIContent(Shortened(SpaceRaceText.Name(player), width, NameStyle(player, hasSwitches)),
                    SpaceRaceText.NameHover(player, DateTime.UtcNow, hasSwitches));
            return text;
        }

        private void DrawRow(Rect line, SpaceRaceColumns columns, SpaceRaceRow row)
        {
            if (row.Kind != SpaceRaceRowKind.Heading && IsUnderPointer(line))
                FillColumns(line, columns, LitColor);
            if (row.HasRule)
                FillColumns(new Rect(line.x, line.y, line.width, 1f), columns, new Color(1f, 1f, 1f, RuleAlpha));
            bool isTop = row.Kind == SpaceRaceRowKind.Heading || row.Kind == SpaceRaceRowKind.Held;
            float indent = isTop ? 0f : StepIndent;
            // Under the cells, so that one with a hover of its own says that.
            Hover(line, row.Hover);
            Labelled(new Rect(line.x, line.y, columns.NameWidth, line.height), indent, row.Label, row.LabelHover, isTop ? bold : cell);
            for (int seat = 0; seat < tableSeats.Count; seat++)
            {
                int player = tableSeats[seat].Player;
                var at = new Rect(line.x + columns.PlayerX(seat), line.y, columns.PlayerWidth, line.height);
                if (row.Kind == SpaceRaceRowKind.Milestone)
                    DrawDate(at, row.Ladder.Cells[player]);
                else if (row.Cells != null && row.Cells[player] != null)
                    DrawNumber(at, row.Cells[player], view.Players[player], row.Kind);
            }
            if (row.Kind == SpaceRaceRowKind.Milestone)
                Word(new Rect(line.x + columns.PointsX, line.y, SpaceRaceColumns.PointsWidth, line.height), RacePoints.FromWhole(row.Ladder.Row.LadderRow.Points).ToShort(), right);
            if (row.Kind == SpaceRaceRowKind.Heading && GUI.Button(line, GUIContent.none, GUIStyle.none))
                Turn(row);
        }

        private void Hover(Rect at, string text)
        {
            if (string.IsNullOrEmpty(text))
                return;
            once.text = "";
            once.tooltip = text;
            GUI.Label(at, once, GUIStyle.none);
        }

        private void Labelled(Rect at, float indent, string text, string hover, GUIStyle style)
        {
            at.xMin += indent;
            once.text = text;
            once.tooltip = hover;
            NoteIfCut(at, once, style);
            GUI.Label(at, once, style);
        }

        /// <summary>Not the free seats, which have no rows.</summary>
        private void FillColumns(Rect line, SpaceRaceColumns columns, Color color)
        {
            Fill(new Rect(line.x, line.y, columns.NameWidth, line.height), color);
            for (int seat = 0; seat < tableSeats.Count; seat++)
                Fill(new Rect(line.x + columns.PlayerX(seat), line.y, columns.PlayerWidth, line.height), color);
            if (columns.PointsX < columns.Width)
                Fill(new Rect(line.x + columns.PointsX, line.y, columns.Width - columns.PointsX, line.height), color);
        }

        private void DrawNumber(Rect at, SpaceRaceCell number, RacePlayerBlock player, SpaceRaceRowKind kind)
        {
            Hover(at, number.Hover);
            if (number.Text.Length == 0)
                return;
            bool isFilled = number.Look == SpaceRaceCellLook.Filled;
            FillHeld(at, player, isFilled, number.Look == SpaceRaceCellLook.Shared);
            Color before = GUI.contentColor;
            if (number.Beside.Length > 0)
            {
                GUI.contentColor = isFilled ? new Color(0f, 0f, 0f, BesideAlpha) : MutedText;
                Word(at, number.Beside, small);
            }
            GUI.contentColor = isFilled ? Color.black : Color.white;
            Word(at, number.Text, isFilled || kind == SpaceRaceRowKind.Held && number.Look == SpaceRaceCellLook.Plain ? boldRight
                : number.Look == SpaceRaceCellLook.Gray ? mutedRight : right);
            GUI.contentColor = before;
            datesDrawn++;
        }

        /// <summary>The whole cell in its player's color, every one of which is light enough for black; dimmed for one of several holders.</summary>
        private static void FillHeld(Rect at, RacePlayerBlock player, bool isAlone, bool isShared)
        {
            if (isAlone || isShared)
                Fill(at, ColorOf(player.Look, isAlone ? 1f : SharedAlpha));
        }

        /// <summary>A date of a milestone that brings points. Its hover says what flies now, so it is made anew each second.</summary>
        private void DrawDate(Rect at, RaceCellView cellView)
        {
            RaceDateView date = cellView.Date;
            if (date == null)
                return;
            bool alone = date.Holds && date.Row.Holders.Count == 1;
            GUIStyle style = alone ? boldRight : date.Entry.Scores ? right : mutedRight;
            GUIContent text;
            if (!texts.TryGetValue(cellView, out text))
                texts[cellView] = text = new GUIContent(Shortened(SpaceRaceText.Cell(cellView, Fits(at.width, style)), at.width, style),
                    SpaceRaceText.CellHover(view, cellView, SightOf(date)));
            FillHeld(at, view.Players[date.Player], alone, date.Holds && !alone);
            Color before = GUI.contentColor;
            GUI.contentColor = alone ? Color.black : Color.white;
            Text(at, text, style);
            GUI.contentColor = before;
            NoteDateWord(SpaceRaceText.DateWord(date.Entry), text.text);
            datesDrawn++;
        }
    }
}
