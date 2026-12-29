using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using KSP.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Parsek
{
    /// <summary>What the pages borrow from stock's main menu: the skin and the icons of its own new game window.</summary>
    internal sealed class RaceSetupArt
    {
        internal UISkinDef Skin;
        internal Texture Sandbox, Science, Career, Multiplayer;
        /// <summary>One for each look of <see cref="RaceLookTable"/>; null where this install has none.</summary>
        internal Texture[] Suits;
    }

    /// <summary>The main menu, as the pages need it. A page's task adds what its buttons do here.</summary>
    internal interface IRaceSetupHost
    {
        RaceSetupArt ReadArt();

        /// <summary>What Start New did before ours: stock's own new game window, or another mod's.</summary>
        void OpenStockNewGame();

        /// <summary>A search through this PC's saves for the Continue page.</summary>
        RaceSaveScan FindSaves();

        /// <summary>False when this game version has no known way to open a save from here.</summary>
        bool CanContinue { get; }

        void Continue(RaceSaveRow save);

        /// <summary>What this install has, for the Create pages; null when it cannot be read.</summary>
        RaceInstall ReadInstall(Game.Modes mode, GameParameters parameters, out string reason);

        /// <summary>Every check of <see cref="Create"/>, with nothing made. Each of these gives a <see cref="RaceSetupReasons"/> reason.</summary>
        bool CheckCreate(RaceCreateRequest request, Game.Modes mode, GameParameters parameters, out string reason);

        /// <summary>Makes the race and starts its game.</summary>
        /// <param name="confirmUnscored">
        /// Asked, before anything is made, when this install's tree or parts are not the race's: given
        /// the text of the question, whether to play without scoring. False gives <see cref="RaceSetupReasons.ContentNotConfirmed"/>.
        /// </param>
        bool Create(RaceCreateRequest request, Game.Modes mode, GameParameters parameters, Func<string, bool> confirmUnscored,
            out string reason);

        /// <summary>The race in a shared folder.</summary>
        bool ReadRace(string folder, out RaceJoinView view, out RaceInstall install, out string reason);

        /// <summary>Joins a race, or starts over as one of its players, and starts the game.</summary>
        bool Join(RaceJoinRequest request, Func<string, bool> confirmUnscored, out string reason);
    }

    /// <summary>
    /// The window Start New opens (Singleplayer or Multiplayer) and the multiplayer pages behind it
    /// (multiplayer plan R1-14): stock <c>PopupDialog</c>s made of the parts, the sizes and the skin of
    /// stock's own new game window, with stock's keyboard navigation. They follow KSP's UI Scale by
    /// themselves.
    ///
    /// <para>One page is open at a time and every way off it goes through <see cref="Press"/>. Decompiled
    /// KSP 1.12.5: <c>PopupDialog.OnDismiss</c> runs on Escape only, never for a button, so the one
    /// input lock is released here for all of them; and a <c>DialogGUITextInput</c> hands its text over
    /// only when it loses the focus, so a page with fields reads them (<see cref="ReadFields"/>) before
    /// it closes or is asked anything. What a player typed or picked is kept in this object, not in the window.</para>
    ///
    /// <para>If a page cannot be built, stock's own new game window opens in its place.</para>
    ///
    /// <para>In a running race Settings opens two pages of it (<c>RaceSetupDialog.Settings.cs</c>), and the end of a
    /// stage three (<c>RaceSetupDialog.Stages.cs</c>).</para>
    /// </summary>
    internal partial class RaceSetupDialog
    {
        private const string Tag = "StartNew";
        internal const string LockId = "ParsekRaceSetup";
        internal const string NamePrefix = "ParsekRaceSetup";
        /// <summary>Before the name of each question, which its caller gives without it: how <c>UiAction op=dialog</c> finds it.</summary>
        private const string QuestionPrefix = "ParsekRace";
        private const string UnscoredName = "SetupUnscored";
        private const string ChoiceSource = "dialog";

        internal const string NotAvailable = "Not available yet.";
        internal const string Searching = "Looking for your multiplayer games...";
        internal const string NoGames = "No multiplayer games on this PC yet.";
        internal const string UseResumeSaved = "Open it with Resume Saved in the main menu.";

        // Stock's new game window (decompiled MainMenu.NewGame and CreateNewGameDialog).
        internal const float Width = 500f;
        private const float ControlWidth = 200f, ControlHeight = 30f, ButtonWidth = 80f;
        // Right of stock's name field and game types stands its flag column: a gap of 4, a pad of 4 and a
        // button 64 wide (decompiled FlagBrowserGUIButton). A space here gets the same gap before it.
        private const float FlagColumn = 4f + 64f;
        // What stock leaves beside the text of a button without a width, both sides together (decompiled DialogGUIButton.Resize).
        internal const float ButtonMargin = 8f;
        private const int WhiteText = 6;
        // Stock's Resume Saved list (decompiled LoadGameDialog.CreateLoadList).
        private const int RowButton = 11, RowTitle = 0, RowDetail = 1, RowDate = 2;

        private readonly IRaceSetupHost host;
        private readonly List<DialogGUILabel> typedText = new List<DialogGUILabel>();
        private readonly List<DialogGUIButton> nameButtons = new List<DialogGUIButton>();
        private readonly List<DialogGUIImage> playerColors = new List<DialogGUIImage>();
        private readonly List<DialogGUILabel> rowLabels = new List<DialogGUILabel>();
        private RaceSetupArt art;
        private MenuNavigation keys;
        private DialogGUIButton firstKey;
        private bool multiplayerPicked;
        /// <summary>
        /// A window is being made. Stock's <c>SpawnPopupDialog</c> runs the new window's update before it
        /// returns it, and what that update does must not replace the window under it.
        /// </summary>
        private bool opening;
        private RaceSaveScan scan;
        private RaceSaveRow picked;
        private bool pickedByPlayer;

        internal RaceSetupDialog(IRaceSetupHost host)
        {
            this.host = host;
        }

        internal RaceSetupPage Page { get; private set; } = RaceSetupPage.Closed;

        /// <summary>The open page's window; null when none is open.</summary>
        internal PopupDialog Popup { get; private set; }

        /// <summary>Whether the page still waits for something it shows.</summary>
        internal bool Busy => Page == RaceSetupPage.Continue && !scan.Done;

        /// <summary>Whether the Continue page, with its rows up, still looks for their shared folders.</summary>
        internal bool AsksFolders => Page == RaceSetupPage.Continue && scan.AsksFolders;

        /// <summary>A save of a newer Parsek, or a broken one, is listed and never loads.</summary>
        private bool CanLoad => picked != null && picked.Loads && host.CanContinue;

        internal void Press(RaceSetupAct act)
        {
            ReadFields();
            if (act == RaceSetupAct.Load && !CanLoad)
                return;
            RaceSetupPage from = Page, to = RaceSetupFlow.Next(from, act);
            if (to == from)
                return;
            ParsekLog.Info(Tag, "Setup page: from=" + from + " to=" + to + " act=" + act);
            PopupDialog old = Popup;
            Popup = null;
            Page = to;
            // An answer is about the page it was asked on, as that page stood.
            ForgetAnswers();
            OnStagePage(from, to, act);
            if (to == RaceSetupPage.Closed)
            {
                try
                {
                    // Stock's window takes its own lock before ours goes, so the menu behind stays asleep.
                    if (act == RaceSetupAct.Singleplayer)
                        host.OpenStockNewGame();
                    else if (act == RaceSetupAct.Load)
                        host.Continue(picked);
                }
                finally
                {
                    // Stock dismisses the window itself after Escape.
                    if (act != RaceSetupAct.Escape)
                        Dismiss(old);
                    InputLockManager.RemoveControlLock(LockId);
                }
                return;
            }
            if (to == RaceSetupPage.Continue)
            {
                scan = null;
                picked = null;
            }
            ShowOrStock(old);
        }

        /// <summary>Closes whatever is open, for a main menu that goes away.</summary>
        internal void Close()
        {
            Press(RaceSetupAct.Cancel);
        }

        /// <summary>
        /// Shows the current page in place of <paramref name="old"/>; stock's window when that fails.
        /// The old window goes either way: nothing on it leads anywhere any more.
        /// </summary>
        private void ShowOrStock(PopupDialog old)
        {
            try
            {
                Show();
            }
            catch (Exception ex)
            {
                OpenStockInstead(ex, old);
                return;
            }
            Dismiss(old);
        }

        private void OpenStockInstead(Exception ex, PopupDialog old)
        {
            ParsekLog.Error(Tag, "Setup page " + Page + " could not be shown"
                + (session == null ? ", stock's new game window opens: " : ": ") + ex);
            Popup = null;
            Page = RaceSetupPage.Closed;
            try
            {
                if (session == null)
                    host.OpenStockNewGame();
            }
            finally
            {
                InputLockManager.RemoveControlLock(LockId);
                Dismiss(old);
            }
        }

        // ---- the frame of a page ----

        /// <summary>Opens the current page's window; the same page again replaces its own.</summary>
        private void Show()
        {
            Popup = null;
            keys = null;
            firstKey = null;
            typedText.Clear();
            nameButtons.Clear();
            playerColors.Clear();
            rowLabels.Clear();
            fields.Clear();
            folderField = null;
            InputLockManager.SetControlLock(session == null ? ControlTypes.MAIN_MENU : ControlTypes.All, LockId);
            art = session == null ? host.ReadArt() : readArtInGame();
            if (Page == RaceSetupPage.Continue && scan == null)
                scan = host.FindSaves();
            opening = true;
            try
            {
                Popup = OpenWindow();
            }
            finally
            {
                opening = false;
            }
        }

        // The two moves only a running game can make; the xUnit suite puts its own in their place.

        protected virtual void Dismiss(PopupDialog window)
        {
            if (window != null)
                window.Dismiss();
        }

        protected virtual PopupDialog OpenWindow()
        {
            string title;
            float height = 0f;
            List<DialogGUIBase> parts;
            switch (Page)
            {
                case RaceSetupPage.StartNew:
                    title = Localizer.Format("#autoLOC_190662");
                    parts = StartNewPage();
                    break;
                case RaceSetupPage.Multiplayer:
                    title = "Multiplayer";
                    parts = MultiplayerPage();
                    break;
                case RaceSetupPage.CreateGame:
                    title = "New Multiplayer Game (1/3)";
                    parts = ToFit(CreateGamePage(), CreateGameHeight, () => createAnswer, true);
                    break;
                case RaceSetupPage.CreateMods:
                    title = "New Multiplayer Game (2/3)";
                    parts = ToFit(CreateModsPage(), ModsPageRest + LaunchSitesLine + (create.Mods.Count == 0 ? 0f : LeastModList), () => createAnswer);
                    break;
                case RaceSetupPage.CreateRules:
                    title = "New Multiplayer Game (3/3)";
                    parts = ToFit(CreateRulesPage(), 480f, () => createAnswer);
                    break;
                case RaceSetupPage.JoinFolder:
                    title = "Join a Multiplayer Game (1/2)";
                    parts = JoinFolderPage();
                    height = 220f;
                    break;
                case RaceSetupPage.JoinSeat:
                    title = "Join a Multiplayer Game (2/2)";
                    parts = ToFit(JoinSeatPage(), 500f + 34f * (join.Notes().Count + (join.StillArriving ? 2 : 0)), () => joinAnswer);
                    break;
                case RaceSetupPage.Continue:
                    title = "Continue a Multiplayer Game";
                    parts = ContinuePage();
                    height = 260f;
                    break;
                case RaceSetupPage.ChangeFolder:
                    title = "Shared Folder";
                    parts = ChangeFolderPage();
                    height = 180f;
                    break;
                case RaceSetupPage.ChangePlayer:
                    title = "Your Name, Color and Suit";
                    parts = ToFit(ChangePlayerPage(), 300f, () => changeAnswer);
                    break;
                case RaceSetupPage.StageEnd:
                    title = "Space Race";
                    parts = StageEndPage();
                    break;
                case RaceSetupPage.NewStage:
                    title = "Another Stage";
                    parts = NewStagePage();
                    break;
                case RaceSetupPage.Stopping:
                    title = "Stop Here";
                    parts = StoppingPage();
                    break;
                default:
                    throw new InvalidOperationException("no window for " + Page);
            }

            // The page's height is its content's; one with a height of its own keeps the free space
            // above its last row, so the buttons stay on the bottom edge as in stock's window.
            parts.Insert(parts.Count - 1, new DialogGUIFlexibleSpace());
            var page = new DialogGUIVerticalLayout(-1f, height, 4f, new RectOffset(), TextAnchor.UpperLeft, parts.ToArray());
            var dialog = new MultiOptionDialog(NamePrefix + Page, "", title, art.Skin, new Rect(0.5f, 0.5f, Width, 100f), page);
            if (Busy)
                dialog.OnUpdate = Search;
            else if (AsksFolders)
                dialog.OnUpdate = AskFolder;
            else if (Page == RaceSetupPage.StageEnd || Page == RaceSetupPage.NewStage || Page == RaceSetupPage.Stopping)
                dialog.OnUpdate = WatchStages;
            return SpawnWhole(dialog, art.Skin, Finish);
        }

        /// <summary>
        /// A window of stock's, or none. Decompiled KSP 1.12.5: <c>SpawnPopupDialog</c> puts the new window
        /// on its canvas, builds the parts, and names it only then, so one that failed is found by no name
        /// and <c>PopupDialog.DismissPopup</c> leaves it standing. It is the one that was not there before.
        /// <paramref name="finish"/> may be null.
        /// </summary>
        private static PopupDialog SpawnWhole(MultiOptionDialog dialog, UISkinDef skin, Action<PopupDialog> finish)
        {
            Transform canvas = PopupDialogController.PopupDialogCanvas;
            PopupDialog[] before = canvas.GetComponentsInChildren<PopupDialog>(true);
            var centre = new Vector2(0.5f, 0.5f);
            try
            {
                PopupDialog window = PopupDialog.SpawnPopupDialog(centre, centre, dialog, false, skin);
                finish?.Invoke(window);
                return window;
            }
            catch
            {
                int closed = 0;
                foreach (PopupDialog half in canvas.GetComponentsInChildren<PopupDialog>(true))
                {
                    if (Array.IndexOf(before, half) >= 0)
                        continue;
                    half.Dismiss();
                    closed++;
                }
                ParsekLog.Warn(Tag, "Window " + dialog.name + " could not be built: half-built windows closed=" + closed);
                throw;
            }
        }

        /// <summary>
        /// Asks in stock's confirmation dialog, in the page's place. Its answers run with the question
        /// still open, so each must show a page or close the setup.
        /// </summary>
        private void Ask(string name, string text, string title, string yes, Action onYes, Action onNo, float width = 0f)
        {
            PopupDialog question = OpenQuestion(name, text, title, yes, onYes, onNo, width), page = Popup;
            Popup = question;
            Dismiss(page);
        }

        protected virtual PopupDialog OpenQuestion(string name, string text, string title, string yes, Action onYes, Action onNo, float width)
        {
            PopupDialog question = SpawnQuestion(name, text, title, yes, onYes, onNo, width);
            question.onDestroy.AddListener(() => OnWindowGone(question));
            return question;
        }

        /// <summary>Stock's confirmation dialog; Escape is a no. <paramref name="width"/> 0: as wide as stock makes it.</summary>
        internal static PopupDialog SpawnQuestion(string name, string text, string title, string yes, Action onYes, Action onNo, float width)
        {
            var buttons = new DialogGUIBase[]
            {
                new DialogGUIButton(yes, () => onYes(), true), new DialogGUIButton(CancelText, () => onNo(), true),
            };
            text = RaceText.ForDialog(text);
            title = RaceText.ForDialog(title);
            PopupDialog question = SpawnWhole(width > 0f ? new MultiOptionDialog(QuestionPrefix + name, text, title, null, width, buttons)
                : new MultiOptionDialog(QuestionPrefix + name, text, title, null, buttons), null, window =>
                {
                    // Names in it stand as they were typed.
                    foreach (TextMeshProUGUI label in window.GetComponentsInChildren<TextMeshProUGUI>(true))
                        label.richText = false;
                });
            question.OnDismiss = () => onNo();
            MenuNavigation.SpawnMenuNavigation(question.gameObject, Navigation.Mode.Vertical, true);
            return question;
        }

        /// <summary>
        /// The warning before a game that will not score. Continue does it all again with the text the
        /// player has accepted; anything else comes back to the page with nothing made.
        /// </summary>
        private void AskUnscored(string text, Action goOn)
        {
            Ask(UnscoredName, text, RaceSetupText.UnscoredTitle, RaceSetupText.UnscoredYes, () =>
            {
                RaceContentCheck.LogChoice(true, ChoiceSource);
                goOn();
            }, () =>
            {
                RaceContentCheck.LogChoice(false, ChoiceSource);
                ShowOrStock(null);
            }, Width);
        }

        private void Finish(PopupDialog window)
        {
            window.OnDismiss = () =>
            {
                if (ReferenceEquals(Popup, window))
                    Press(RaceSetupAct.Escape);
            };
            window.onDestroy.AddListener(() => OnWindowGone(window));
            // Names other people typed are shown as they are, never read as text styles.
            foreach (DialogGUILabel label in typedText)
                label.text.richText = false;
            // A dark edge, so that each color, white or green, stands out from a light tile as from a dark one.
            foreach (DialogGUIImage color in playerColors)
                color.uiItem.AddComponent<Outline>().effectColor = Color.black;
            foreach (DialogGUILabel label in rowLabels)
                label.text.alignment = TextAlignmentOptions.Left;
            // Stock centers a choice's text by its letters, so one with a g or p in it stands higher.
            foreach (Toggle choice in window.GetComponentsInChildren<Toggle>(true))
            {
                TMP_Text text = choice.transform.Find("Label")?.GetComponent<TMP_Text>();
                if (text != null && text.alignment == TextAlignmentOptions.MidlineLeft)
                    text.alignment = TextAlignmentOptions.Left;
            }
            FitButtons(window);
            PrepareFields();
            // Unity's ToggleGroup.Start turns its first toggle on when none is, greyed or not.
            foreach (ToggleGroup group in window.GetComponentsInChildren<ToggleGroup>(true))
                group.allowSwitchOff = !group.AnyTogglesOn();
            ListsToTop(window);

            keys = MenuNavigation.SpawnMenuNavigation(window.gameObject, Navigation.Mode.Automatic, hasText: true, limitCheck: true);
            // The first arrow key would land on the first button, also when it is greyed.
            if (firstKey != null)
                keys.SetLastItemSelected(keys.selectableItems.IndexOf(firstKey.uiItem.GetComponent<Selectable>()));
        }

        /// <summary>
        /// Stock never widens a button that was given a width, whatever its text needs. Here it grows to
        /// the text and the margin that stock's Cancel, a button as wide as ours, has around its word; one
        /// with a player's name keeps its width and cuts the name.
        /// </summary>
        private void FitButtons(PopupDialog window)
        {
            float margin = ButtonMargin;
            foreach (Button button in window.GetComponentsInChildren<Button>(true))
            {
                TextMeshProUGUI label = button.GetComponentInChildren<TextMeshProUGUI>(true);
                if (label != null && label.text == CancelText)
                    margin = Mathf.Max(margin, ButtonWidth - LayoutUtility.GetPreferredWidth(label.rectTransform));
            }
            foreach (Button button in window.GetComponentsInChildren<Button>(true))
            {
                TextMeshProUGUI label = button.GetComponentInChildren<TextMeshProUGUI>(true);
                LayoutElement room = button.GetComponent<LayoutElement>();
                if (label == null || room == null)
                    continue;
                if (nameButtons.Exists(b => b.uiItem == button.gameObject))
                {
                    label.richText = false;
                    label.margin = new Vector4(ButtonMargin / 2f, 0f, ButtonMargin / 2f, 0f);
                }
                else
                    room.minWidth = Mathf.Max(room.minWidth, LayoutUtility.GetPreferredWidth(label.rectTransform) + margin);
            }
        }

        /// <summary>
        /// Stock puts a new list at its top before the rows have their size (decompiled KSP 1.12.5,
        /// <c>DialogGUIScrollList.Create</c>), and the content then grows about its pivot, so the first
        /// rows can end above the edge. Here it grows down from its top, and goes there once it has its size.
        /// </summary>
        private static void ListsToTop(PopupDialog window)
        {
            ScrollRect[] lists = window.GetComponentsInChildren<ScrollRect>(true);
            foreach (ScrollRect list in lists)
                list.content.pivot = new Vector2(list.content.pivot.x, 1f);
            if (lists.Length > 0)
                Canvas.ForceUpdateCanvases();
            foreach (ScrollRect list in lists)
                list.verticalNormalizedPosition = 1f;
        }

        /// <summary>The window went without us (the scene ended, or a mod closed every popup): a lock left behind would keep the menu dead.</summary>
        private void OnWindowGone(PopupDialog window)
        {
            if (!ReferenceEquals(Popup, window))
                return;
            ParsekLog.Info(Tag, "Setup page: from=" + Page + " to=Closed act=window-gone");
            Popup = null;
            Page = RaceSetupPage.Closed;
            InputLockManager.RemoveControlLock(LockId);
        }

        // ---- the pages ----

        private List<DialogGUIBase> StartNewPage()
        {
            return new List<DialogGUIBase>
            {
                new DialogGUIHorizontalLayout(new DialogGUIFlexibleSpace(),
                    new DialogGUIVerticalLayout(false, true, 0f, new RectOffset(), TextAnchor.UpperLeft,
                        new DialogGUIToggleGroup(
                            new DialogGUIToggle(!multiplayerPicked, "Singleplayer", on => { if (on) multiplayerPicked = false; }, ControlWidth, ControlHeight),
                            new DialogGUIToggle(multiplayerPicked, "Multiplayer", on => { if (on) multiplayerPicked = true; }, ControlWidth, ControlHeight))),
                    new DialogGUISpace(FlagColumn)),
                PictureBox(() => !multiplayerPicked, art.Career,
                    "Your own space program.\n\nNext you pick the type of game: sandbox, science or career."),
                PictureBox(() => multiplayerPicked, art.Multiplayer,
                    "Compete with your rivals in the same solar system.\n\nEveryone plays in their own time and sees what the others flew."),
                BottomRow(Button(CancelText, RaceSetupAct.Cancel),
                    new DialogGUIButton("Next", () => Press(multiplayerPicked ? RaceSetupAct.Multiplayer : RaceSetupAct.Singleplayer),
                        ButtonWidth, -1f, false)),
            };
        }

        private List<DialogGUIBase> MultiplayerPage()
        {
            return new List<DialogGUIBase>
            {
                Choice("Create a game", RaceSetupAct.Create, "Start a new game and share its folder."),
                Choice("Join a game", RaceSetupAct.JoinGame, "Somebody shared a folder with you."),
                Choice("Continue a game", RaceSetupAct.Continue, "Go on with a game you already play."),
                BottomRow(Button("Back", RaceSetupAct.Back), Button(CancelText, RaceSetupAct.Cancel)),
            };
        }

        private List<DialogGUIBase> ContinuePage()
        {
            var parts = new List<DialogGUIBase>();
            if (Busy)
                parts.Add(WhiteLabel(Searching));
            else if (scan.Rows.Count == 0)
                parts.Add(WhiteLabel(NoGames));
            else
            {
                var rows = new DialogGUIToggle[scan.Rows.Count];
                for (int i = 0; i < rows.Length; i++)
                    rows[i] = SaveRow(scan.Rows[i]);
                parts.Add(new DialogGUIScrollList(new Vector2(480f, 210f), false, true,
                    new DialogGUIVerticalLayout(10f, 100f, 4f, new RectOffset(6, 24, 10, 10), TextAnchor.UpperLeft,
                        new DialogGUIContentSizer(ContentSizeFitter.FitMode.Unconstrained, ContentSizeFitter.FitMode.PreferredSize, true),
                        new DialogGUIToggleGroup(rows))));
                if (!host.CanContinue)
                    parts.Add(WhiteLabel(UseResumeSaved));
            }
            DialogGUIButton load = Button("Load", RaceSetupAct.Load);
            load.OptionInteractableCondition = () => CanLoad;
            parts.Add(BottomRow(Button("Back", RaceSetupAct.Back), Button(CancelText, RaceSetupAct.Cancel), load));
            return parts;
        }

        /// <summary>Runs in the window's own update, so it ends with the window.</summary>
        internal void Search()
        {
            if (!Busy || opening)
                return;
            try
            {
                scan.ReadNext();
                if (!scan.Done)
                    return;
                picked = RaceSaveListing.FirstToOffer(scan.Rows);
                pickedByPlayer = false;
            }
            catch (Exception ex)
            {
                OpenStockInstead(ex, Popup);
                return;
            }
            ShowOrStock(Popup);
        }

        /// <summary>
        /// One folder in each of the window's updates. After the last, a game that is in order takes the pick
        /// from one whose folder is gone, unless the player picked that himself.
        /// </summary>
        internal void AskFolder()
        {
            if (!AsksFolders || opening)
                return;
            scan.AskNextFolder();
            if (scan.AsksFolders || pickedByPlayer)
                return;
            RaceSaveRow first = RaceSaveListing.FirstToOffer(scan.Rows);
            if (first == null || first == picked)
                return;
            picked = first;
            ShowOrStock(Popup);
        }

        private DialogGUIToggleButton SaveRow(RaceSaveRow row)
        {
            Texture icon = row.GameMode == nameof(Game.Modes.CAREER) ? art.Career
                : row.GameMode == nameof(Game.Modes.SCIENCE_SANDBOX) ? art.Science
                : row.GameMode == nameof(Game.Modes.SANDBOX) ? art.Sandbox : art.Multiplayer;
            var button = new DialogGUIToggleButton(row == picked, string.Empty, on => OnRow(row, on), 440f, 72f)
            {
                guiStyle = art.Skin.customStyles[RowButton],
                OptionInteractableCondition = () => row.Loads,
            };
            button.AddChild(new DialogGUIHorizontalLayout(false, false, 4f, new RectOffset(4, 8, 6, 7), TextAnchor.MiddleLeft,
                new DialogGUIImage(new Vector2(58f, 58f), Vector2.zero, Color.white, icon),
                new DialogGUIVerticalLayout(true, false, 0f, new RectOffset(), TextAnchor.UpperLeft,
                    RowLine(row.Title, RowTitle), RowLine(() => DetailLine(row, ModeText), RowDetail), RowLine(DateLine(row), RowDate))));
            return button;
        }

        internal void OnRow(RaceSaveRow row, bool on)
        {
            if (!on || !row.Loads)
                return;
            // Stock's toggle group turns a row on by itself only when none is picked.
            pickedByPlayer |= row != picked;
            picked = row;
            if (CanLoad && AskedToLoad())
                Press(RaceSetupAct.Load);
        }

        /// <summary>
        /// As in stock's Resume Saved list: a double click, or Enter on the row that is picked, loads.
        /// Kept out of its caller, which a test runs without Unity.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        protected virtual bool AskedToLoad()
        {
            return Mouse.Left.GetDoubleClick(true) || (keys != null && keys.SumbmitOnSelectedToggle());
        }

        internal static string DetailLine(RaceSaveRow row, Func<string, string> modeText)
        {
            if (row.Problem != null)
                return row.Problem;
            return "You play as " + row.PlayerName + ". " + modeText(row.GameMode);
        }

        internal static string DateLine(RaceSaveRow row)
        {
            string line = "Last played " + row.LastPlayed.ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture);
            return row.HasTwin ? line + ". Save: " + row.Save
                : row.LastShared != null ? line + ". Shared " + row.LastShared.Value.ToString("d MMM, HH:mm", CultureInfo.InvariantCulture) : line;
        }

        private static string ModeText(string gameMode)
        {
            return gameMode == nameof(Game.Modes.CAREER) ? Localizer.Format("#autoLOC_190722")
                : gameMode == nameof(Game.Modes.SCIENCE_SANDBOX) ? Localizer.Format("#autoLOC_190714")
                : gameMode == nameof(Game.Modes.SANDBOX) ? Localizer.Format("#autoLOC_190706") : "";
        }

        // ---- the parts ----

        internal static string CancelText => Localizer.Format("#autoLOC_190768");

        private DialogGUILabel WhiteLabel(string text)
        {
            return new DialogGUILabel(text, art.Skin.customStyles[WhiteText], true);
        }

        private DialogGUILabel RowLine(string text, int style)
        {
            return RowLine(new DialogGUILabel(RaceText.ForDialog(text), art.Skin.customStyles[style], true));
        }

        private DialogGUILabel RowLine(Func<string> text, int style)
        {
            // Stock asks a function first in the label's next update; until then the line shows this.
            return RowLine(new DialogGUILabel(() => RaceText.ForDialog(text()), art.Skin.customStyles[style], true) { OptionText = RaceText.ForDialog(text()) });
        }

        private DialogGUILabel RowLine(DialogGUILabel label)
        {
            label.textLabelOptions = new DialogGUILabel.TextLabelOptions
            {
                resizeBestFit = true,
                resizeMinFontSize = 11,
                resizeMaxFontSize = 12,
                enableWordWrapping = false,
                OverflowMode = TextOverflowModes.Ellipsis,
            };
            typedText.Add(label);
            return label;
        }

        private DialogGUIBase PictureBox(Func<bool> shown, Texture icon, string about, int style = WhiteText)
        {
            return new DialogGUIBox("", -1f, 100f, shown,
                new DialogGUIHorizontalLayout(false, false, 2f, new RectOffset(8, 8, 8, 8), TextAnchor.MiddleLeft,
                    new DialogGUIImage(new Vector2(96f, 96f), Vector2.zero, Color.white, icon),
                    new DialogGUILabel(about, art.Skin.customStyles[style], true, true)));
        }

        /// <summary>A button with its explanation; greyed, and saying so, while it leads nowhere.</summary>
        private DialogGUIBase Choice(string text, RaceSetupAct act, string about)
        {
            bool leads = RaceSetupFlow.Leads(Page, act);
            return Choice(text, act, WhiteLabel(leads ? about : NotAvailable), leads);
        }

        private DialogGUIBase Choice(string text, RaceSetupAct act, DialogGUIBase about, bool leads)
        {
            return Choice(text, () => Press(act), about, leads);
        }

        private DialogGUIBase Choice(string text, Callback press, DialogGUIBase about, bool leads)
        {
            var button = new DialogGUIButton(text, press, ControlWidth, ControlHeight, false)
            {
                OptionInteractableCondition = () => leads,
            };
            if (leads && firstKey == null)
                firstKey = button;
            return new DialogGUIHorizontalLayout(false, false, 12f, new RectOffset(), TextAnchor.MiddleLeft,
                button, about);
        }

        private DialogGUIButton Button(string text, RaceSetupAct act)
        {
            return new DialogGUIButton(text, () => Press(act), ButtonWidth, -1f, false);
        }

        /// <summary>The page's last row, its buttons at the right with the main one last, as stock's.</summary>
        private static DialogGUIBase BottomRow(params DialogGUIBase[] buttons)
        {
            var row = new List<DialogGUIBase> { new DialogGUIFlexibleSpace() };
            row.AddRange(buttons);
            return new DialogGUIHorizontalLayout(false, false, 8f, new RectOffset(), TextAnchor.MiddleLeft, row.ToArray());
        }
    }
}
