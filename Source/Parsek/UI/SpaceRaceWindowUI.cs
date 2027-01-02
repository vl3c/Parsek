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
        Statistics = 3,
        Records = 4,
    }

    /// <summary>
    /// The Space Race window (design 7.13): the players by points with what each reached, what happened on
    /// every game day, and the tables of every milestone, of how often each player did what, and of who holds which record. It looks
    /// like every other Parsek window (owner, 2026-12-29) and reads the race only through <see cref="RaceRuntime"/>.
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

        private const float RowHeight = 20f, SwitchHeight = 20f;
        /// <summary>Five of these leave room for the name of the game and the time left in the smallest window.</summary>
        private const float TabButtonWidth = 88f, ScoreButtonWidth = 100f;
        internal const float StepIndent = 12f;
        private const float CellInset = 4f, SharedAlpha = 0.22f;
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

        private GUIStyle title, cell, muted, bold, right, small, nameSwitch, bigSwitch;
        private GUIStyle center, big, bigRight, mutedRight, boldRight, dayLine;

        /// <summary>The score of the chosen <see cref="stage"/>, for the Ranking, and what every other tab shows: how it stands now.</summary>
        private SpaceRaceView scoreView, nowView;
        private SpaceRaceView view => tab == SpaceRaceTab.Ranking ? scoreView : nowView;
        /// <summary>The text and hover of each player and date of <see cref="view"/> drawn since <see cref="textsSince"/>.</summary>
        private readonly Dictionary<object, GUIContent> texts = new Dictionary<object, GUIContent>();
        /// <summary>Real time in seconds: a hover says what flies now.</summary>
        private float textsSince;
        private const float TextsLast = 1f;
        private RaceBoard viewOf;
        /// <summary>The stage whose board at its end the player chose, 0 for the current one; null for what the window opens on.</summary>
        private int? stage;
        private GUIContent timeLeft = GUIContent.none;
        private string gameName;
        /// <summary>A synthetic board (<c>UiAction op=mock</c>); null in every player's game.</summary>
        private SpaceRaceView galleryView;
        private bool galleryIsOpen;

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

        /// <summary><see cref="PlayersLine"/> with the names as they were last drawn, which on the Ranking have their places: <c>1. Ada</c>.</summary>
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

        /// <summary>
        /// Opens the window on a synthetic board, also outside a race; null goes back to the running one.
        /// Only the armed test seam calls it.
        /// </summary>
        /// <param name="isAllOpen">Every heading of the tables stands open.</param>
        internal void ShowGalleryView(string name, SpaceRaceView mocked, bool isAllOpen = false)
        {
            galleryView = scoreView = nowView = mocked;
            galleryIsOpen = isAllOpen;
            table = null;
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
            chrome.Draw(mainWindowRect, WindowTitle, drawBody);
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
            tabSays = installedSays = null;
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
                    {
                        // The tab can change before the next time.
                        TellMissingParts(race, scoreView);
                        if (nowView != scoreView)
                            TellMissingParts(race, nowView);
                    }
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
            if (tab == SpaceRaceTab.Ranking && (view.Winners != null || view.IsFinal))
                DrawEnd(race);
            if (tab == SpaceRaceTab.Ranking && SpaceRaceText.HasStages(view))
                DrawStages();
            DrawTabSays();
            if (tab == SpaceRaceTab.Ranking || tab == SpaceRaceTab.Timeline)
                DrawColumns();
            else
                DrawTable(race);
        }

        private static void TellMissingParts(RaceRuntime race, SpaceRaceView of)
        {
            foreach (RacePlayerBlock player in of.Players)
                player.Notes.MissingParts = race.MissingPartsOf(player.PlayerId);
        }

        /// <param name="race">Null for a synthetic board.</param>
        private void DrawEnd(RaceRuntime race)
        {
            Rect line = GUILayoutUtility.GetRect(0f, RowHeight, GUILayout.ExpandWidth(true));
            bool hasNext = view.Winners != null;
            float buttons = line.xMax - (hasNext ? 3f : 2f) * ScoreButtonWidth;
            Text(new Rect(line.x, line.y, Mathf.Max(0f, buttons - line.x), line.height), WinnerText(buttons - line.x), bold);
            if (hasNext)
            {
                DrawWhatNext(new Rect(buttons, line.y, ScoreButtonWidth, line.height), race);
                buttons += ScoreButtonWidth;
            }
            // While a stage runs it is the older one that was clicked.
            DrawScoreButton(new Rect(buttons, line.y, ScoreButtonWidth, line.height), hasNext ? view.Stages.Count : view.ShownStage,
                SpaceRaceText.FinalScore, SpaceRaceText.FinalScoreHover);
            DrawScoreButton(new Rect(buttons + ScoreButtonWidth, line.y, ScoreButtonWidth, line.height), 0,
                SpaceRaceText.CurrentScore, SpaceRaceText.CurrentScoreHover);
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

        private void DrawScoreButton(Rect at, int which, string text, string hover)
        {
            NoteIfCut(at, new GUIContent(text), GUI.skin.button);
            if (GUI.Toggle(at, view.ShownStage == which, new GUIContent(text, hover), GUI.skin.button))
                ShowScore(which);
        }

        /// <param name="which"><see cref="SpaceRaceView.ShownStage"/>.</param>
        private void ShowScore(int which)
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
            SpaceRaceView before = scoreView;
            scoreView = race.View(stage);
            // When a stage ends or the next one starts, the window goes to what it opens on.
            if (stage != null && before != null && scoreView != null
                && (scoreView.Stages.Count != before.Stages.Count || scoreView.Winners == null != (before.Winners == null)))
            {
                stage = null;
                scoreView = race.View();
            }
            nowView = scoreView == null || !scoreView.IsFinal ? scoreView : race.View(0);
            if (nowView != null)
                nowView.UncountedInstalled = race.UncountedInstalledParts;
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

        /// <param name="race">Null for a synthetic board, whose switches do nothing.</param>
        private void DrawShowSwitch(Rect at, GUIContent name, RacePlayerBlock player, RaceRuntime race)
        {
            string freeze = RaceFreeze.ReasonNone;
            bool may = race == null || RaceFreeze.WritesAllowed(out freeze);
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && may;
            NoteIfCut(at, name, bigSwitch);
            bool shown = GUI.Toggle(at, player.FlightsShown, name, bigSwitch);
            GUI.enabled = enabled;
            DisabledHoverEcho.Carry(at, may, RaceSettingsText.WhyBlocked(freeze));
            if (shown == player.FlightsShown || !may || race == null)
                return;
            RacePlayerSettings.TrySetShown(race.Session, player.PlayerId, shown, RaceFolder.ForCurrentSave(), out _);
            player.FlightsShown = race.IsRivalShown(player.PlayerId);
        }

        private GUIContent WinnerText(float width)
        {
            // What it cut short would stay for the repaint.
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
            // A style without a size of its own has its font's.
            int size = cell.fontSize > 0 ? cell.fontSize : cell.font != null ? cell.font.fontSize : GUI.skin.font != null ? GUI.skin.font.fontSize : 13;
            bold = new GUIStyle(cell) { fontStyle = FontStyle.Bold };
            title = new GUIStyle(cell) { fontStyle = FontStyle.Bold, fontSize = size + 2 };
            muted = new GUIStyle(cell);
            muted.normal.textColor = MutedText;
            small = new GUIStyle(cell) { fontSize = Math.Max(8, size - 1) };
            right = new GUIStyle(cell) { alignment = TextAnchor.MiddleRight };
            center = new GUIStyle(bold) { alignment = TextAnchor.MiddleCenter, padding = new RectOffset(0, 0, 0, 0) };
            big = new GUIStyle(bold) { fontSize = size + 4 };
            bigRight = new GUIStyle(big) { alignment = TextAnchor.MiddleRight };
            mutedRight = new GUIStyle(muted) { alignment = TextAnchor.MiddleRight };
            boldRight = new GUIStyle(bold) { alignment = TextAnchor.MiddleRight };
            dayLine = new GUIStyle(bold);
            dayLine.normal.textColor = Color.black;
            // White, so that the player's color comes out whole: the skin's own is a grey.
            nameSwitch = new GUIStyle(GUI.skin.toggle) { richText = false };
            foreach (GUIStyleState state in new[] { nameSwitch.normal, nameSwitch.hover, nameSwitch.active, nameSwitch.focused,
                nameSwitch.onNormal, nameSwitch.onHover, nameSwitch.onActive, nameSwitch.onFocused })
                state.textColor = Color.white;
            bigSwitch = new GUIStyle(nameSwitch) { fontStyle = FontStyle.Bold, fontSize = size + 4, alignment = TextAnchor.MiddleLeft, wordWrap = false };
        }

        /// <summary>A date that does not count. Darker than <see cref="ParsekUI.MutedTextColor"/>, which is too near white here.</summary>
        private static readonly Color MutedText = new Color(0.68f, 0.68f, 0.68f);

        private static Color ColorOf(int look, float alpha)
        {
            // A player without a look yet is drawn white.
            int rgb = look < 0 ? 0xFFFFFF : RaceLookTable.LookAt(look).UiRgb;
            return new Color((rgb >> 16 & 0xFF) / 255f, (rgb >> 8 & 0xFF) / 255f, (rgb & 0xFF) / 255f, alpha);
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
