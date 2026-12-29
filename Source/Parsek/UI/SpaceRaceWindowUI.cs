using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    internal enum SpaceRaceTab
    {
        Ranking = 0,
        Timeline = 1,
        Milestones = 2,
    }

    /// <summary>Where the columns of the Space Race window stand, for one width. Pure.</summary>
    internal struct SpaceRaceColumns
    {
        internal const float MilestoneWidth = 172f, PointsWidth = 52f;

        internal float Width;
        /// <summary>Each player's.</summary>
        internal float PlayerWidth;

        internal static SpaceRaceColumns For(float width, int players)
        {
            return new SpaceRaceColumns
            {
                Width = width,
                PlayerWidth = players == 0 ? 0f : Mathf.Max(0f, width - MilestoneWidth - PointsWidth) / players,
            };
        }

        internal float PlayerX(int player)
        {
            return MilestoneWidth + player * PlayerWidth;
        }

        internal float PointsX => Mathf.Max(MilestoneWidth, Width - PointsWidth);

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

    /// <summary>
    /// The Space Race window (design 7.13): the players by points with what each reached, what happened on
    /// every game day, and the table of every milestone. It wears the look of stock's dialogs (<see cref="StockSkin"/>) and
    /// reads the race only through <see cref="RaceRuntime"/>.
    ///
    /// <para>A rival's file can hold thousands of dates, so only the rows in view are drawn.</para>
    /// </summary>
    internal sealed partial class SpaceRaceWindowUI : ISpaceRaceWindow
    {
        internal const string WindowTitle = "Parsek - Space Race";
        internal const string WindowIdKey = "ParsekSpaceRace";
        private const string InputLockId = "Parsek_SpaceRaceWindow";

        internal const float DefaultWindowWidth = 1100f;
        private const float DefaultWindowHeight = 640f;
        /// <summary>What a screen 1280 wide has at a UI Scale of 2.</summary>
        internal const float MinWindowWidth = 640f;
        internal const float MinWindowHeight = 300f;
        private const float CascadeOffset = 40f;

        private const float RowHeight = 20f;
        private const int HeaderLines = 4;
        private const float TabButtonWidth = 110f, BoardButtonWidth = 100f;
        private const float CellInset = 4f, StepIndent = 12f;
        private const float HeldAlpha = 0.9f, SharedAlpha = 0.22f;
        /// <summary>Of black over the window's grey, on which half of the players' colors cannot be read.</summary>
        private const float PanelAlpha = 0.6f;
        private const float RuleAlpha = 0.25f;

        private readonly TableWindowChrome chrome;
        private readonly Action drawBody;
        private readonly TooltipEchoBox tooltipEcho = new TooltipEchoBox(TooltipEchoBox.DefaultSpacing, TooltipEchoBox.DoubleLine);

        private bool isOpen;
        private SpaceRaceTab tab;
        private Vector2 scroll;
        private float scrollViewHeight;

        private StockSkin skin;
        private GUIStyle title, cell, muted, onHeld, bold, right, nameLine, nameSwitch, panel;
        private GUIStyle center, big, bigRight, mutedRight, boldRight, dayLine;

        private SpaceRaceView view;
        /// <summary>The text and hover of each player and date of <see cref="view"/> drawn since <see cref="textsSince"/>.</summary>
        private readonly Dictionary<object, GUIContent> texts = new Dictionary<object, GUIContent>();
        private readonly Dictionary<RacePlayerBlock, GUIContent[]> underNames = new Dictionary<RacePlayerBlock, GUIContent[]>();
        /// <summary>Real time in seconds: a hover says what flies now.</summary>
        private float textsSince;
        private const float TextsLast = 1f;
        private RaceBoard viewOf;
        /// <summary>The stage whose board at its end the player chose, 0 for the board of now; null for what the window opens on.</summary>
        private int? stage;
        private GUIContent timeLeft = GUIContent.none;
        private string gameName;
        /// <summary>A synthetic board (<c>UiAction op=mock</c>); null in every player's game.</summary>
        private SpaceRaceView galleryView;

        private readonly ITimelineWindow warps;

        /// <param name="warps">Has the warp to a date.</param>
        internal SpaceRaceWindowUI(ParsekUI parentUI, ITimelineWindow warps)
        {
            this.warps = warps;
            drawBody = DrawBody;
            chrome = new TableWindowChrome(parentUI, WindowIdKey, InputLockId, "SpaceRace", "Space Race window",
                MinWindowWidth, MinWindowHeight,
                main => FirstOpenRect(main, ParsekUiScale.ScaledScreenWidth),
                tooltipEcho, Close);
        }

        /// <summary>
        /// Beside the main window, or as far left as it takes to be whole on the screen: four columns are wider
        /// than what a small one has there. Pure.
        /// </summary>
        internal static Rect FirstOpenRect(Rect main, float screenWidth)
        {
            Rect rect = LogTableWindowFrame.DefaultRect(main, CascadeOffset, DefaultWindowWidth, DefaultWindowHeight);
            rect.width = Mathf.Clamp(screenWidth, MinWindowWidth, rect.width);
            rect.x = Mathf.Max(0f, Mathf.Min(rect.x, screenWidth - rect.width));
            return rect;
        }

        /// <summary>A race is running in this scene, so there is something to show.</summary>
        internal static bool HasRace => RaceGate.IsRaceActive && RaceRuntime.Current != null;

        bool ISpaceRaceWindow.CanOpen => HasRace;

        public bool IsOpen
        {
            get { return isOpen; }
            set { isOpen = value; }
        }

        internal Rect WindowRectForTesting
        {
            get { return chrome.WindowRect; }
            set { chrome.WindowRect = value; }
        }

        internal int SelectedTabForTesting
        {
            get { return (int)tab; }
            set { SelectTab((SpaceRaceTab)value); }
        }

        /// <summary>The dates the last repaint put on screen; negative when it did not get to its end.</summary>
        internal int DatesDrawnForTesting { get; private set; }

        private int datesDrawn;

        /// <summary>
        /// How far the last repaint had the table's columns from their headers, or beyond what shows of
        /// them, in pixels.
        /// </summary>
        internal float ColumnsOffForTesting { get; private set; }

        /// <summary>The texts of a synthetic board that the last repaint cut off, each with its width and its place's.</summary>
        internal readonly List<string> CutForTesting = new List<string>();

        /// <summary>The words of <see cref="SpaceRaceText.DateWord"/> that the last repaint of a synthetic board put on screen.</summary>
        internal readonly HashSet<string> DateWordsForTesting = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>The name last drawn over a player's column; null when none was.</summary>
        internal string NameDrawnForTesting(RacePlayerBlock player)
        {
            GUIContent text;
            return texts.TryGetValue(player, out text) ? text.text : null;
        }

        /// <summary><see cref="PlayersLine"/> with the names as they were last drawn.</summary>
        internal string PlayersDrawnForTesting => view == null ? "" : PlayersLine(view, NameDrawnForTesting);

        /// <summary>
        /// Name and third line of each player's column, <c>Ada, day 4, not scoring; Bela, at day 1</c>: for the
        /// automation seam.
        /// </summary>
        internal static string PlayersLine(SpaceRaceView view, Func<RacePlayerBlock, string> nameOf)
        {
            return string.Join("; ", view.Players.ConvertAll(player =>
            {
                string frontier = SpaceRaceText.Frontier(player);
                return nameOf(player) + (frontier.Length == 0 ? "" : ", " + frontier);
            }));
        }

        private float headerLeft;

        /// <summary>
        /// Opens the window on a synthetic board, also outside a race; null goes back to the running one.
        /// Only the armed test seam calls it.
        /// </summary>
        internal void ShowGalleryView(string name, SpaceRaceView mocked)
        {
            galleryView = view = mocked;
            viewOf = null;
            gameName = name;
            ForgetTexts();
            timeLeft = null;
            DatesDrawnForTesting = -1;
            scroll = Vector2.zero;
            ForgetTabs();
            isOpen = isOpen || mocked != null;
        }

        public void ReleaseInputLock()
        {
            chrome.ReleaseInputLock();
        }

        public void DropLook()
        {
            if (skin != null)
                skin.Destroy();
            skin = null;
            // They are made of its pictures.
            cell = null;
        }

        public void DrawIfOpen(Rect mainWindowRect)
        {
            if (isOpen && !HasRace && galleryView == null)
            {
                isOpen = false;
                ParsekLog.Verbose("UI", "Space Race window closed: no race is running");
            }
            if (!isOpen)
            {
                ReleaseInputLock();
                return;
            }
            if (skin == null)
                skin = StockSkin.Make();
            StockSkin.Under(skin.Skin, () => GUI.skin, s => GUI.skin = s,
                () => chrome.Draw(mainWindowRect, WindowTitle, drawBody, skin.Window));
        }

        private void Close()
        {
            isOpen = false;
            ReleaseInputLock();
            ParsekLog.Verbose("UI", "Space Race window closed via button");
        }

        private void ForgetTexts()
        {
            texts.Clear();
            lineTexts.Clear();
            underNames.Clear();
        }

        private void SelectTab(SpaceRaceTab to)
        {
            if (tab == to)
                return;
            tab = to;
            scroll = Vector2.zero;
            showYourDay = true;
            ForgetTexts();
            ParsekLog.Verbose("UI", "Space Race tab: " + to);
        }

        // ------------------------------------------------------------------ the body

        private void DrawBody()
        {
            bool repaint = Event.current.type == EventType.Repaint;
            if (repaint)
            {
                DatesDrawnForTesting = -1;
                CutForTesting.Clear();
                DateWordsForTesting.Clear();
                TakeLitRow();
            }
            datesDrawn = 0;
            DrawBoard();
            if (repaint)
                DatesDrawnForTesting = datesDrawn;
        }

        private void DrawBoard()
        {
            EnsureStyles();
            RaceRuntime race = galleryView != null ? null : RaceRuntime.Current;
            // Between two passes of one frame the window must hold the same controls.
            if (Event.current.type == EventType.Layout)
            {
                SpaceRaceView before = view;
                if (race != null)
                    Refresh(race);
                if (view != before || Time.realtimeSinceStartup - textsSince > TextsLast)
                {
                    textsSince = Time.realtimeSinceStartup;
                    ForgetTexts();
                    timeLeft = null;
                    if (race != null && view != null)
                        foreach (RacePlayerBlock player in view.Players)
                            player.Notes.MissingParts = race.MissingPartsOf(player.PlayerId);
                }
                if (timeLeft == null)
                    timeLeft = view?.End == null ? GUIContent.none
                        : new GUIContent(SpaceRaceText.TimeLeft(view, race?.Session.Sync?.Now ?? DateTime.UtcNow), RaceSetupText.Ends(view.End));
            }

            DrawTopLine();
            if (view == null)
            {
                GUILayout.Label(SpaceRaceText.WhyNoBoard(race?.Session.Manifest), cell);
                GUILayout.FlexibleSpace();
                return;
            }
            if (view.Winners != null || view.IsFinal)
                DrawEnd(race);
            if (tab == SpaceRaceTab.Milestones)
                DrawMilestones(race);
            else
                DrawColumns();
        }

        private void DrawMilestones(RaceRuntime race)
        {
            Color background = GUI.backgroundColor;
            GUI.backgroundColor = new Color(0f, 0f, 0f, PanelAlpha);
            GUILayout.BeginVertical(panel, GUILayout.ExpandHeight(true));
            GUI.backgroundColor = background;
            Rect header = GUILayoutUtility.GetRect(0f, HeaderLines * RowHeight, GUILayout.ExpandWidth(true));
            header.width -= ScrollbarWidth();
            SpaceRaceColumns columns = SpaceRaceColumns.For(header.width, view.Players.Count);
            headerLeft = GUIUtility.GUIToScreenPoint(header.position).x;
            GUI.BeginGroup(header);
            DrawHeader(columns, race);
            GUI.EndGroup();
            Rule(new Rect(header.x, header.yMax - 1f, header.width, 1f));
            DrawTable(columns);
            GUILayout.EndVertical();
        }

        /// <param name="race">Null for a synthetic board.</param>
        private void DrawEnd(RaceRuntime race)
        {
            Rect line = GUILayoutUtility.GetRect(0f, RowHeight, GUILayout.ExpandWidth(true));
            bool hasNext = view.Winners != null;
            float buttons = line.xMax - (hasNext ? 3f : 2f) * BoardButtonWidth;
            Text(new Rect(line.x, line.y, Mathf.Max(0f, buttons - line.x), line.height), WinnerText(buttons - line.x), bold);
            if (hasNext)
            {
                DrawWhatNext(new Rect(buttons, line.y, BoardButtonWidth, line.height), race);
                buttons += BoardButtonWidth;
            }
            // While a stage runs it is the older one that was clicked.
            DrawBoardButton(new Rect(buttons, line.y, BoardButtonWidth, line.height), hasNext ? view.Stages.Count : view.ShownStage,
                SpaceRaceText.FinalBoard, SpaceRaceText.FinalBoardHover);
            DrawBoardButton(new Rect(buttons + BoardButtonWidth, line.y, BoardButtonWidth, line.height), 0,
                SpaceRaceText.BoardNow, SpaceRaceText.BoardNowHover);
        }

        private void DrawWhatNext(Rect at, RaceRuntime race)
        {
            string blocked = race == null || HighLogic.LoadedScene == GameScenes.SPACECENTER ? null : SpaceRaceText.AtSpaceCenter;
            var text = new GUIContent(SpaceRaceText.WhatNext, blocked ?? SpaceRaceText.WhatNextHover);
            NoteIfCut(at, text, GUI.skin.button);
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && blocked == null;
            bool clicked = GUI.Button(at, text);
            DisabledHoverEcho.Carry(at, blocked == null, blocked);
            GUI.enabled = enabled;
            if (clicked && race != null)
                RaceSetupDialog.InGame(race.Session).AskWhatNext();
        }

        private void DrawBoardButton(Rect at, int which, string text, string hover)
        {
            NoteIfCut(at, new GUIContent(text), GUI.skin.button);
            if (GUI.Toggle(at, view.ShownStage == which, new GUIContent(text, hover), GUI.skin.button))
                ShowBoard(which);
        }

        /// <param name="which"><see cref="SpaceRaceView.ShownStage"/>.</param>
        private void ShowBoard(int which)
        {
            if (view.ShownStage == which || stage == which || galleryView != null)
                return;
            // The next layout pass builds it.
            stage = which;
            viewOf = null;
            scroll = Vector2.zero;
            showYourDay = true;
            ParsekLog.Verbose("UI", "Space Race board: " + (which == 0 ? "now" : "stage " + which.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        private void Refresh(RaceRuntime race)
        {
            RaceBoard board = race.Board;
            RaceManifest rules = race.Session.Manifest;
            if (gameName == null)
                gameName = GameName(rules);
            if (rules == null || board == viewOf)
                return;
            // Each look at the shared folder makes a board, so the place in the list and the open spans stay.
            ranking = null;
            timeline = null;
            ForgetTexts();
            timeLeft = null;
            SpaceRaceView before = view;
            view = race.View(stage);
            // When a stage ends or the next one starts, the window goes to what it opens on.
            if (stage != null && before != null && view != null
                && (view.Stages.Count != before.Stages.Count || view.Winners == null != (before.Winners == null)))
            {
                stage = null;
                view = race.View();
            }
            if (view != null)
                view.UncountedInstalled = race.UncountedInstalledParts;
            // Last, so that a fault in it is seen in every frame and not as a race without a board.
            viewOf = board;
        }

        /// <param name="rules">Null when the race's file did not read.</param>
        internal static string GameName(RaceManifest rules)
        {
            return rules == null ? "" : rules.TitleOf(RaceText.TypedGameName(rules.Name));
        }

        private float ScrollbarWidth()
        {
            GUIStyle bar = GUI.skin.verticalScrollbar;
            return bar.fixedWidth + bar.margin.left;
        }

        private void DrawHeader(SpaceRaceColumns columns, RaceRuntime race)
        {
            Text(new Rect(0f, (HeaderLines - 2) * RowHeight, SpaceRaceColumns.MilestoneWidth, RowHeight),
                new GUIContent(SpaceRaceText.UncountedInstalled(view.UncountedInstalled),
                    SpaceRaceText.UncountedInstalledHover(view.UncountedInstalled)), cell);
            Text(new Rect(0f, (HeaderLines - 1) * RowHeight, SpaceRaceColumns.MilestoneWidth, RowHeight),
                SpaceRaceText.OpenFirsts(view.OpenFirsts), cell);
            Text(new Rect(columns.PointsX, (HeaderLines - 1) * RowHeight, SpaceRaceColumns.PointsWidth, RowHeight),
                new GUIContent(SpaceRaceText.PointsHeader, SpaceRaceText.PointsHover), right);
            for (int i = 0; i < view.Players.Count; i++)
                DrawPlayer(new Rect(columns.PlayerX(i), 0f, columns.PlayerWidth, RowHeight), view.Players[i], race);
        }

        private void Text(Rect at, string text, GUIStyle style)
        {
            Text(at, new GUIContent(text), style);
        }

        private void Text(Rect at, GUIContent text, GUIStyle style)
        {
            NoteIfCut(at, text, style);
            GUI.Label(at, text, style);
        }

        private void NoteIfCut(Rect at, GUIContent text, GUIStyle style)
        {
            // An empty text has its style's insets for a width.
            if (galleryView != null && !string.IsNullOrEmpty(text.text) && Event.current.type == EventType.Repaint
                && style.CalcSize(text).x > at.width + 0.5f)
                CutForTesting.Add(text.text + " (" + style.CalcSize(text).x.ToString("F0", CultureInfo.InvariantCulture) + " in "
                    + at.width.ToString("F0", CultureInfo.InvariantCulture) + ")");
        }

        private void NoteDateWord(string word, string shown)
        {
            if (galleryView != null && Event.current.type == EventType.Repaint && word.Length > 0 && shown.StartsWith(word, StringComparison.Ordinal))
                DateWordsForTesting.Add(word);
        }

        /// <summary>What the texts of <see cref="SpaceRaceText"/> ask before they leave something out.</summary>
        private static Func<string, bool> Fits(float width, GUIStyle style)
        {
            return text => style.CalcSize(new GUIContent(text)).x <= width;
        }

        private static string Shortened(string text, float width, GUIStyle style)
        {
            return SpaceRaceColumns.Shortened(text, width, t => style.CalcSize(new GUIContent(t)).x);
        }

        /// <summary>The layout pass has no real widths yet, and an event a control has used none at all.</summary>
        private static bool HasNoWidths => Event.current.type == EventType.Layout || Event.current.type == EventType.Used;

        private void DrawPlayer(Rect line, RacePlayerBlock player, RaceRuntime race)
        {
            GUIContent name = TextOf(player, line.width);
            Color before = GUI.contentColor;
            GUI.contentColor = ColorOf(player.Look, 1f);
            if (player.IsLocal)
                Text(line, name, nameLine);
            else
                DrawShowSwitch(line, name, player, race);
            GUI.contentColor = before;
            // As in TextOf of a player.
            if (HasNoWidths)
                return;
            GUIContent[] under = UnderName(player, line.width);
            foreach (GUIContent text in under)
            {
                line.y += RowHeight;
                Text(line, text, cell);
            }
        }

        /// <summary>The points, the day and the space center.</summary>
        private GUIContent[] UnderName(RacePlayerBlock player, float width)
        {
            GUIContent[] lines;
            if (underNames.TryGetValue(player, out lines))
                return lines;
            Func<string, bool> fits = Fits(width, cell);
            return underNames[player] = new[]
            {
                new GUIContent(Shortened(SpaceRaceText.Score(player, fits), width, cell)),
                new GUIContent(Shortened(SpaceRaceText.Frontier(player, fits), width, cell), SpaceRaceText.FrontierHover(player)),
                new GUIContent(Shortened(SpaceRaceText.Site(player), width, cell), SpaceRaceText.SiteHover),
            };
        }

        /// <param name="race">Null for a synthetic board, whose switches do nothing.</param>
        private void DrawShowSwitch(Rect at, GUIContent name, RacePlayerBlock player, RaceRuntime race)
        {
            string freeze = RaceFreeze.ReasonNone;
            bool may = race == null || RaceFreeze.WritesAllowed(out freeze);
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && may;
            at.height = StockSkin.ToggleHeight;
            NoteIfCut(at, name, nameSwitch);
            bool shown = GUI.Toggle(at, player.FlightsShown, name, nameSwitch);
            GUI.enabled = enabled;
            DisabledHoverEcho.Carry(at, may, RaceSettingsText.WhyBlocked(freeze));
            if (shown == player.FlightsShown || !may || race == null)
                return;
            RacePlayerSettings.TrySetShown(race.Session, player.PlayerId, shown, RaceFolder.ForCurrentSave(), out _);
            player.FlightsShown = race.IsRivalShown(player.PlayerId);
        }

        // ------------------------------------------------------------------ the table

        private void DrawTable(SpaceRaceColumns columns)
        {
            int lines = view.Lines.Count;
            // No frame of the skin's own: its padding would move the columns off their headers.
            scroll = GUILayout.BeginScrollView(scroll, false, true, GUIStyle.none, GUI.skin.verticalScrollbar, GUIStyle.none,
                GUILayout.ExpandHeight(true));
            if (lines == 0)
            {
                GUILayout.Label(SpaceRaceText.NoMilestones, muted);
                GUILayout.EndScrollView();
                return;
            }
            Rect all = GUILayoutUtility.GetRect(0f, lines * RowHeight, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint)
                ColumnsOffForTesting = Mathf.Max(Mathf.Abs(GUIUtility.GUIToScreenPoint(all.position).x - headerLeft), columns.Width - all.width);
            int first, last;
            SpaceRaceColumns.VisibleRows(scroll.y, scrollViewHeight, RowHeight, lines, out first, out last);
            for (int i = first; i <= last; i++)
            {
                DrawLine(new Rect(all.x, all.y + i * RowHeight, columns.Width, RowHeight), columns, view.Lines[i]);
            }
            GUILayout.EndScrollView();
            if (Event.current.type == EventType.Repaint)
                scrollViewHeight = GUILayoutUtility.GetLastRect().height;
        }

        private void DrawLine(Rect line, SpaceRaceColumns columns, RaceLineView row)
        {
            if (row.Row == null)
            {
                Text(line, row.World, bold);
                Rule(new Rect(line.x, line.yMax - 1f, line.width, 1f));
                return;
            }
            Text(new Rect(line.x + StepIndent, line.y, SpaceRaceColumns.MilestoneWidth - StepIndent, line.height),
                new GUIContent(MilestoneWords.Step(row.Row.LadderRow.Id), SpaceRaceText.StepHover(row.Row.LadderRow.Id)), cell);
            for (int i = 0; i < row.Cells.Length; i++)
            {
                if (row.Cells[i].Date != null)
                    DrawCell(new Rect(line.x + columns.PlayerX(i), line.y, columns.PlayerWidth, line.height),
                        row.Cells[i].Date, TextOf(row.Cells[i], columns.PlayerWidth));
            }
            Text(new Rect(line.x + columns.PointsX, line.y, SpaceRaceColumns.PointsWidth, line.height),
                RacePoints.FromWhole(row.Row.LadderRow.Points).ToShort(), right);
        }

        /// <summary>A date, on its player's color when it holds the first (every one of them is light enough for black), dimmed when the first is shared.</summary>
        private void DrawCell(Rect at, RaceDateView date, GUIContent text)
        {
            bool alone = date.Holds && date.Row.Holders.Count == 1;
            if (date.Holds)
                Fill(new Rect(at.x + 1f, at.y + 1f, at.width - 2f, at.height - 2f),
                    ColorOf(view.Players[date.Player].Look, alone ? HeldAlpha : SharedAlpha));
            Text(at, text, alone ? onHeld : date.Entry.Scores ? cell : muted);
            NoteDateWord(SpaceRaceText.DateWord(date.Entry), text.text);
            datesDrawn++;
        }

        /// <param name="width">Of the player's column.</param>
        private GUIContent TextOf(RaceCellView cellView, float width)
        {
            // As in TextOf of a player.
            if (HasNoWidths)
                return GUIContent.none;
            GUIContent text;
            if (!texts.TryGetValue(cellView, out text))
                texts[cellView] = text = new GUIContent(Shortened(SpaceRaceText.Cell(cellView, Fits(width, cell)), width, cell),
                    SpaceRaceText.CellHover(view, cellView, SightOf(cellView.Date)));
            return text;
        }

        /// <param name="width">Of the player's column.</param>
        private GUIContent TextOf(RacePlayerBlock player, float width)
        {
            // What it cut short would stay for the repaint.
            if (HasNoWidths)
                return GUIContent.none;
            GUIContent text;
            if (!texts.TryGetValue(player, out text))
                texts[player] = text = new GUIContent(
                    Shortened(SpaceRaceText.Name(player), width - CellInset, player.IsLocal ? nameLine : nameSwitch),
                    SpaceRaceText.NameHover(player, DateTime.UtcNow));
            return text;
        }

        private GUIContent WinnerText(float width)
        {
            // As in TextOf of a player.
            if (HasNoWidths)
                return GUIContent.none;
            GUIContent text;
            if (!texts.TryGetValue(view.Stages, out text))
            {
                string all = view.IsFinal && (view.Winners == null || view.ShownStage < view.Stages.Count)
                    ? SpaceRaceText.StageLine(view.Stages[view.ShownStage - 1]) : SpaceRaceText.Winner(view), shown = Shortened(all, width - CellInset, bold);
                texts[view.Stages] = text = new GUIContent(shown, shown == all ? "" : all);
            }
            return text;
        }

        /// <param name="date">Null for a player without one.</param>
        private RivalFlightSight SightOf(RaceDateView date)
        {
            return date == null ? RivalFlightSight.None
                : WatchCellDecision.Decide(date, view.Players[date.Player], HighLogic.LoadedSceneIsFlight, NowUT());
        }

        // ------------------------------------------------------------------ styles and colors

        private void EnsureStyles()
        {
            if (cell != null)
                return;
            cell = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleLeft,
                wordWrap = false,
                richText = false,
                clipping = TextClipping.Clip,
                padding = new RectOffset((int)CellInset, (int)CellInset, 0, 0),
                margin = new RectOffset(0, 0, 0, 0),
            };
            cell.normal.textColor = Color.white;
            nameLine = new GUIStyle(cell) { fontStyle = FontStyle.Bold };
            bold = new GUIStyle(cell) { fontStyle = FontStyle.Bold };
            title = new GUIStyle(cell) { fontStyle = FontStyle.Bold, fontSize = cell.fontSize > 0 ? cell.fontSize + 2 : 0 };
            muted = new GUIStyle(cell);
            muted.normal.textColor = MutedText;
            onHeld = new GUIStyle(cell);
            onHeld.normal.textColor = Color.black;
            right = new GUIStyle(cell) { alignment = TextAnchor.MiddleRight };
            center = new GUIStyle(bold) { alignment = TextAnchor.MiddleCenter, padding = new RectOffset(0, 0, 0, 0) };
            big = new GUIStyle(bold) { fontSize = cell.fontSize > 0 ? cell.fontSize + 4 : 0 };
            bigRight = new GUIStyle(big) { alignment = TextAnchor.MiddleRight };
            mutedRight = new GUIStyle(muted) { alignment = TextAnchor.MiddleRight };
            boldRight = new GUIStyle(bold) { alignment = TextAnchor.MiddleRight };
            dayLine = new GUIStyle(bold);
            dayLine.normal.textColor = Color.black;
            // White, so that the player's color comes out whole: the skin's own is a grey.
            nameSwitch = new GUIStyle(GUI.skin.toggle);
            foreach (GUIStyleState state in new[] { nameSwitch.normal, nameSwitch.hover, nameSwitch.active, nameSwitch.focused,
                nameSwitch.onNormal, nameSwitch.onHover, nameSwitch.onActive, nameSwitch.onFocused })
                state.textColor = Color.white;
            panel = new GUIStyle { padding = new RectOffset((int)CellInset, (int)CellInset, (int)CellInset, (int)CellInset) };
            panel.normal.background = Texture2D.whiteTexture;
        }

        /// <summary>A date that does not count. Darker than <see cref="ParsekUI.MutedTextColor"/>, which is too near white here.</summary>
        private static readonly Color MutedText = new Color(0.68f, 0.68f, 0.68f);

        private static Color ColorOf(int look, float alpha)
        {
            // A player without a look yet is drawn white.
            int rgb = look < 0 ? 0xFFFFFF : RaceLookTable.LookAt(look).UiRgb;
            return new Color((rgb >> 16 & 0xFF) / 255f, (rgb >> 8 & 0xFF) / 255f, (rgb & 0xFF) / 255f, alpha);
        }

        private static void Rule(Rect at)
        {
            Fill(at, new Color(1f, 1f, 1f, RuleAlpha));
        }

        private static void Fill(Rect at, Color color)
        {
            if (Event.current.type != EventType.Repaint)
                return;
            Color before = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(at, Texture2D.whiteTexture);
            GUI.color = before;
        }
    }
}
