using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using KSP.UI;
using Parsek.TestCommands;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The window behind Start New and its pages at the live main menu (multiplayer R1-14, R1-15,
    /// R1-17). The xUnit suite proves which page follows what; only the game proves that stock's parts build them, that
    /// every way out wakes the menu, and what they look like: each page is photographed into
    /// <c>Screenshots/</c>, where the harness collects from. Hosted by RACE-21.
    /// </summary>
    public class RaceSetupMenuTests
    {
        private const string Tag = "RaceSetupMenuInGame";
        private const string ProbePrefix = "parsek-r114-probe-";
        private const string StockWindow = "CreateNewGame", StockLock = "newGameDialog";
        private const string FocusLock = "applicationFocus";

        /// <summary>
        /// Stock's own locks that come and go whatever our window does (decompiled KSP 1.12.5). Every
        /// window with keyboard navigation shares the one name: <c>MenuNavigation.Start</c> sets it and
        /// <c>OnDestroy</c> removes it, also when another window set it, and stock's new game window does
        /// the same. The other follows the focus of the game's window (<c>MainMenu.OnApplicationFocus</c>).
        /// </summary>
        private static readonly string[] StocksOwnLocks = { "MenuNavigation", FocusLock };

        private static ParsekRaceMenu Ours => UnityEngine.Object.FindObjectOfType<ParsekRaceMenu>();
        private static MainMenu Menu => UnityEngine.Object.FindObjectOfType<MainMenu>();

        [InGameTest(Category = "RaceSetupMenu", Scene = GameScenes.MAINMENU,
            Description = "Start New opens the Singleplayer / Multiplayer window; Singleplayer leads to stock's own "
                + "new game window, Multiplayer to the page with Create, Join and Continue; Back, "
                + "Cancel and Escape each wake the menu again. Photographs every page, also at UI scale 1.5 and 2.")]
        public IEnumerator PagesOpenAndCloseCleanly()
        {
            yield return WaitFor(() => Ours != null && Ours.Installed, "Parsek to take Start New");
            RaceSetupDialog dialog = Ours.Dialog;
            InGameAssert.AreEqual(RaceSetupPage.Closed, dialog.Page, "no page before Start New");
            string lockBefore = Locks();
            WriteProbes();
            try
            {
                // ---- the first page, both choices
                yield return StartNew();
                InGameAssert.IsNull(Find(StockWindow), "stock's window must not open beside ours");
                InGameAssert.IsTrue(Holds(RaceSetupDialog.LockId), "the menu behind must sleep");
                // The window remembers the last choice, and another cell of this visit can have picked Multiplayer.
                Toggle("Singleplayer").toggle.isOn = true;
                yield return Frames(3);
                CheckFits();
                float choices = LeftOf(dialog.Popup, Toggle("Singleplayer"));
                yield return Shot("r114-start-new-singleplayer");
                Toggle("Multiplayer").toggle.isOn = true;
                yield return Frames(3);
                yield return Shot("r114-start-new-multiplayer");
                yield return Click("Next");
                InGameAssert.AreEqual(RaceSetupPage.Multiplayer, dialog.Page, "Next with Multiplayer picked");
                InGameAssert.IsTrue(Live("Create a game") && Live("Join a game") && Live("Continue a game"), "all three are live");
                CheckFits();
                yield return Shot("r114-multiplayer");

                // ---- Continue: six saves that are nobody's; the good one is played longest ago
                yield return Click("Continue a game");
                yield return WaitFor(() => !dialog.Busy && !dialog.AsksFolders, "the saves and their folders");
                yield return Frames(5);
                List<DialogGUIToggleButton> rows = Parts(dialog.Popup).OfType<DialogGUIToggleButton>().ToList();
                InGameAssert.IsGreaterThan(rows.Count, Probes.Length - 1, "the probe saves are listed");
                InGameAssert.IsTrue(!Row(rows, RaceSaveListing.NoteNewer).toggle.interactable, "the save of a newer Parsek is greyed");
                Row(rows, RaceSaveListing.NoteFilesMissing);
                Row(rows, RaceSaveListing.NoteFolderMissing);
                Row(rows, "Same game and player as " + ProbePrefix + "copy. Play only one.");
                Row(rows, "Same game and player as " + ProbePrefix + "twin. Play only one.");
                InGameAssert.IsTrue(Row(rows, "You play as " + GoodPlayer + ".").toggle.isOn && Live("Load"),
                    "the last played game in order is picked, not one above it with a note");
                CheckList(rows);
                CheckFits();
                yield return Shot("r114-continue");
                dialog.Popup.GetComponentInChildren<ScrollRect>().verticalNormalizedPosition = 0f;
                yield return Frames(3);
                yield return Shot("r114-continue-end");

                // ---- Back leads all the way, Cancel wakes the menu
                yield return Click("Back");
                InGameAssert.AreEqual(RaceSetupPage.Multiplayer, dialog.Page, "Back from Continue");
                yield return Click("Back");
                InGameAssert.AreEqual(RaceSetupPage.StartNew, dialog.Page, "Back from Multiplayer");
                InGameAssert.IsTrue(Toggle("Multiplayer").toggle.isOn, "the choice is kept over Back");
                yield return Click(Cancel);
                CheckAwake("Cancel", lockBefore);

                // ---- Escape, as stock's PopupDialog.Update runs it
                yield return StartNew();
                PopupDialog window = dialog.Popup;
                window.OnDismiss();
                window.Dismiss();
                yield return Frames(5);
                CheckAwake("Escape", lockBefore);

                // ---- a window that vanishes under us
                yield return StartNew();
                PopupDialog.ClearPopUps();
                yield return Frames(5);
                CheckAwake("a mod that closes every popup", lockBefore);

                // ---- Singleplayer is stock's window with stock's lock
                yield return StartNew();
                Toggle("Singleplayer").toggle.isOn = true;
                yield return Frames(3);
                yield return Click("Next");
                InGameAssert.AreEqual(RaceSetupPage.Closed, dialog.Page, "ours is gone");
                PopupDialog stock = Find(StockWindow);
                InGameAssert.IsNotNull(stock, "stock's new game window opens");
                InGameAssert.IsTrue(Holds(StockLock) && !Holds(RaceSetupDialog.LockId), "stock's lock and not ours");
                float stocks = LeftOf(stock, Parts(stock).OfType<DialogGUIToggle>().First());
                ParsekLog.Info(Tag, "choices start at " + choices + ", stock's at " + stocks);
                InGameAssert.IsTrue(Mathf.Abs(choices - stocks) < 5f, "our choices start at " + choices + ", stock's at " + stocks);
                yield return Shot("r114-stock-new-game");
                stock.OnDismiss();
                stock.Dismiss();
                yield return Frames(5);
                CheckAwake("stock's Cancel", lockBefore);

                foreach (float scale in new[] { 1.5f, 2f })
                    yield return AtScale(scale);
            }
            finally
            {
                dialog.Close();
                DeleteProbes();
                UIMasterController.Instance.SetScale(GameSettings.UI_SCALE);
            }
            ParsekLog.Info(Tag, "PagesOpenAndCloseCleanly: every page opened and every way out woke the menu");
        }

        [InGameTest(Category = "RaceSetupMenu", Scene = GameScenes.MAINMENU,
            Description = "The Create pages over a folder of the cell's own: a bad folder is refused in words, stock's "
                + "difficulty panel comes back to the page, the four suits are shown as pictures with their colors, "
                + "the gameplay mods here are listed and ticked, what was typed is kept, a path pasted in quotes corrects itself, and nothing is made. Photographs "
                + "the three pages, also at UI scale 1.5 and 2.")]
        public IEnumerator CreatePagesOpen()
        {
            yield return WaitFor(() => Ours != null && Ours.Installed, "Parsek to take Start New");
            RaceSetupDialog dialog = Ours.Dialog;
            string lockBefore = Locks(), savesBefore = Saves();
            string shared = NewFolder(), empty = Path.Combine(shared, "empty");
            try
            {
                Directory.CreateDirectory(empty);
                yield return ToMultiplayer();
                yield return Click("Create a game");
                InGameAssert.AreEqual(RaceSetupPage.CreateGame, dialog.Page, "Create opens its first page");
                CheckConnect(RaceSetupText.ConnectCreate);
                Type(0, "Mun or <b>Bust</b>");
                Type(1, "Jeb & Co");
                Type(3, Path.Combine(shared, "missing"));
                yield return Click("Next");
                InGameAssert.AreEqual(RaceSetupPage.CreateGame, dialog.Page, "Next stays while the folder is missing");
                CheckInSight(RaceSetupText.Reasons[RaceSetupReasons.FolderMissing]);
                CheckFits();
                yield return Shot("r115-create-1-refused");

                // ---- stock's difficulty panel in the page's place, left by Escape
                Type(3, empty);
                yield return Frames(2);
                InGameAssert.IsFalse(Shows(RaceSetupText.Reasons[RaceSetupReasons.FolderMissing]), "the refusal goes when the path is typed anew");
                // The one button whose text follows a value.
                Parts(dialog.Popup).OfType<DialogGUIButton>().First(b => b.GetString != null)
                    .uiItem.GetComponent<Button>().onClick.Invoke();
                yield return Frames(5);
                PopupDialog panel = Find("GameDifficulty");
                InGameAssert.IsNotNull(panel, "stock's difficulty panel opens");
                InGameAssert.IsTrue(dialog.Popup == null && Holds(RaceSetupDialog.LockId), "our page steps aside and the menu sleeps");
                yield return Shot("r115-difficulty");
                panel.OnDismiss();
                panel.Dismiss();
                yield return Frames(5);
                InGameAssert.IsTrue(dialog.Page == RaceSetupPage.CreateGame && dialog.Popup != null, "the page comes back");
                InGameAssert.AreEqual(empty, Field(3).text, "what was typed is kept over the panel");
                foreach (int filled in new[] { 0, 1, 3 })
                {
                    string hint = Field(filled).gameObject.GetChild("Placeholder").GetComponent<TMP_Text>().text;
                    // The name's hint says how long it may be; any other would read as something typed.
                    InGameAssert.IsTrue(filled == 1 ? hint == RaceSetupText.PlayerNameLimit : string.IsNullOrWhiteSpace(hint),
                        "field " + filled + " would not look empty once it is cleared: " + hint);
                }

                // As Windows' "Copy as path" gives it: the field shows what was taken (R7-01).
                Type(3, Pasted(empty));
                yield return Click("Check");
                InGameAssert.AreEqual(empty, Field(3).text, "the pasted path is corrected in its field");
                InGameAssert.IsTrue(Shows(RaceSetupText.FolderReady), "an empty folder is ready");
                CheckFits();
                float high = dialog.Popup.popupWindow.GetComponent<RectTransform>().rect.height;
                InGameAssert.IsTrue(high <= 540f, "the page fits a 1080p screen at UI scale 2, height=" + high);
                yield return Shot("r115-create-1");
                yield return Click("Next");
                InGameAssert.AreEqual(RaceSetupPage.CreateMods, dialog.Page, "Next with everything in order");
                yield return CheckMods(dialog);
                yield return Click("Next");
                InGameAssert.AreEqual(RaceSetupPage.CreateRules, dialog.Page, "Next with every gameplay mod ticked");
                CheckSuits(-1);
                CheckFits();
                yield return Shot("r115-create-2");
                Suits()[1].toggle.isOn = true;
                yield return Frames(3);
                yield return Shot("r115-create-2-second-suit");
                yield return Click("Back");
                InGameAssert.AreEqual(RaceSetupPage.CreateMods, dialog.Page, "Back from the rules");
                yield return Click("Back");
                InGameAssert.AreEqual("Mun or <b>Bust</b>", Field(0).text, "what was typed is kept over Back");
                yield return Click(Cancel);
                CheckAwake("Cancel on Create", lockBefore);

                foreach (float scale in new[] { 1.5f, 2f })
                {
                    UIMasterController.Instance.SetScale(scale);
                    yield return Frames(5);
                    yield return ToMultiplayer();
                    yield return Click("Create a game");
                    CheckConnect(RaceSetupText.ConnectCreate);
                    Type(3, Path.Combine(shared, "missing"));
                    yield return Click("Next");
                    CheckInSight(RaceSetupText.Reasons[RaceSetupReasons.FolderMissing]);
                    yield return Shot("r115-create-1-refused" + Suffix(scale));
                    Type(3, empty);
                    yield return Click("Check");
                    CheckInSight(RaceSetupText.FolderReady);
                    CheckFits();
                    yield return Shot("r115-create-1" + Suffix(scale));
                    yield return Click("Next");
                    CheckFits();
                    yield return Shot("r128-create-mods" + Suffix(scale));
                    if (Shows(RaceSetupText.GameplayMods))
                    {
                        // With the refusal under the list the page is at its tallest.
                        DialogGUIToggle first = Ticks()[0], relaxed = Toggle(RaceSetupText.OthersUnscored), strict = Toggle(RaceSetupText.OthersRefused);
                        strict.toggle.isOn = true;
                        first.toggle.isOn = false;
                        yield return Click("Next");
                        InGameAssert.AreEqual(RaceSetupPage.CreateMods, dialog.Page, "Next stays with a refusal");
                        CheckInSight(RaceSetupText.Reasons[RaceSetupReasons.ModsNotAllowed]);
                        CheckFits();
                        yield return Shot("r128-create-mods-refused" + Suffix(scale));
                        first.toggle.isOn = true;
                        relaxed.toggle.isOn = true;
                        yield return Frames(3);
                    }
                    yield return Click("Next");
                    CheckFits();
                    yield return Shot("r115-create-2" + Suffix(scale));
                    yield return Click(Cancel);
                }
                InGameAssert.AreEqual(savesBefore, Saves(), "no page makes a save");
                InGameAssert.AreEqual(0, Directory.GetFileSystemEntries(empty).Length, "no page leaves a file in the folder");
            }
            finally
            {
                LeavePages(shared);
            }
            ParsekLog.Info(Tag, "CreatePagesOpen: the pages opened, refused in words and kept what was typed");
        }

        [InGameTest(Category = "RaceSetupMenu", Scene = GameScenes.MAINMENU,
            Description = "The Join pages over a shared folder the cell fills with one game: a folder without a game is "
                + "refused in words, the creator's suit is greyed with his name, starting over asks first, and nothing "
                + "is made. Photographs both pages, also at UI scale 1.5 and 2.")]
        public IEnumerator JoinPagesOpen()
        {
            yield return WaitFor(() => Ours != null && Ours.Installed, "Parsek to take Start New");
            RaceSetupDialog dialog = Ours.Dialog;
            string lockBefore = Locks(), savesBefore = Saves();
            string shared = NewFolder(), empty = Path.Combine(shared, "empty"), race = Path.Combine(shared, "race");
            try
            {
                Directory.CreateDirectory(empty);
                WriteRace(race);
                int files = Directory.GetFileSystemEntries(race).Length;
                yield return ToMultiplayer();
                yield return Click("Join a game");
                CheckConnect(RaceSetupText.ConnectJoin);
                Type(0, empty);
                yield return Click("Next");
                InGameAssert.IsTrue(dialog.Page == RaceSetupPage.JoinFolder && Shows(RaceSetupText.Reasons[RaceSetupReasons.FolderNoRace]),
                    "a folder without a game is refused in words");
                Type(0, Pasted(race));
                yield return Click("Check");
                InGameAssert.AreEqual(race, Field(0).text, "the pasted path is corrected in its field");
                InGameAssert.IsTrue(Shows("1 player found."), "the players are counted");
                CheckFits();
                yield return Shot("r117-join-1");
                yield return Click("Next");
                InGameAssert.AreEqual(RaceSetupPage.JoinSeat, dialog.Page, "Next with a game found");
                CheckSuits(2);
                InGameAssert.AreEqual(1, Parts(dialog.Popup).OfType<DialogGUILabel>().Count(l => l.text != null
                    && l.text.text.Contains("1 player found.")), "the players are counted once");
                InGameAssert.IsTrue(Shows("Mun or <b>Bust</b>") && Shows("<b>Vera has it"), "names stand as they were typed");
                InGameAssert.IsTrue(Live("Join"), "a seat is free");
                CheckFits();
                float again = Beside("Check again"), stocks = Beside(Cancel);
                ParsekLog.Info(Tag, "beside the text of Check again " + again + ", of Cancel " + stocks);
                InGameAssert.IsTrue(again > stocks - 1f, "Check again has " + again + " beside its text, Cancel " + stocks);
                yield return Shot("r117-join-2");

                // Other players' names never style our texts.
                yield return Click("<b>Vera");
                InGameAssert.IsTrue(dialog.Popup != null && Live("Start over"), "starting over is asked first");
                InGameAssert.IsTrue(dialog.Popup.GetComponentsInChildren<TMP_Text>().Any(t => !t.richText && t.text == "Start over as <b>Vera?"),
                    "the question has the name as it was typed");
                CheckButtons();
                yield return Shot("r117-start-over");
                yield return Click(Cancel);
                InGameAssert.IsTrue(dialog.Page == RaceSetupPage.JoinSeat && Live("Join"), "No comes back to the page");
                PopupDialog window = dialog.Popup;
                window.OnDismiss();
                window.Dismiss();
                yield return Frames(5);
                CheckAwake("Escape on Join", lockBefore);

                foreach (float scale in new[] { 1.5f, 2f })
                {
                    UIMasterController.Instance.SetScale(scale);
                    yield return Frames(5);
                    yield return ToMultiplayer();
                    yield return Click("Join a game");
                    CheckConnect(RaceSetupText.ConnectJoin);
                    yield return Click("Check");
                    InGameAssert.IsTrue(Shows("1 player found."), "the answer stands beside Check");
                    CheckFits();
                    yield return Shot("r117-join-1" + Suffix(scale));
                    yield return Click("Next");
                    CheckFits();
                    yield return Shot("r117-join-2" + Suffix(scale));
                    yield return Click(Cancel);
                }
                InGameAssert.AreEqual(savesBefore, Saves(), "no page makes a save");
                InGameAssert.AreEqual(files, Directory.GetFileSystemEntries(race).Length, "no page writes to the folder");
            }
            finally
            {
                LeavePages(shared);
            }
            ParsekLog.Info(Tag, "JoinPagesOpen: both pages opened, the taken suit was greyed and starting over asked first");
        }

        /// <summary>A tick for each gameplay mod of this install; with every one off the creator is refused only by the strict rule.</summary>
        private static IEnumerator CheckMods(RaceSetupDialog dialog)
        {
            List<RaceInstalledMod> mods = RaceModProbe.Read().FindAll(m => m.IsGameplay && !m.IsTestTool);
            DialogGUIToggle relaxed = Toggle(RaceSetupText.OthersUnscored), strict = Toggle(RaceSetupText.OthersRefused);
            List<DialogGUIToggle> ticks = Ticks().FindAll(t => t != relaxed && t != strict);
            ParsekLog.Info(Tag, "mods page: rows=" + ticks.Count + " mods=" + string.Join(",", mods.Select(m => m.FolderName).ToArray()));
            InGameAssert.AreEqual(mods.Count, ticks.Count, "one tick for each gameplay mod");
            InGameAssert.IsTrue(ticks.All(t => t.toggle.isOn), "every mod is ticked at first");
            InGameAssert.IsTrue(strict.toggle.isOn && !relaxed.toggle.isOn, "only players with exactly these mods can play at first");
            InGameAssert.IsTrue(Ticks().IndexOf(strict) < Ticks().IndexOf(relaxed), "the choice made at first stands first");
            InGameAssert.IsTrue(mods.Count > 0 ? Shows(RaceSetupText.GameplayMods) : Shows(RaceSetupText.NoGameplayMods), "the page says what a tick does");
            CheckFits();
            yield return Shot("r128-create-mods");
            if (mods.Count == 0)
                yield break;
            relaxed.toggle.isOn = true;
            yield return Frames(3);
            string mixed = RaceSetupText.Reasons[RaceSetupReasons.ModsMixed];
            if (mods.Count > 1)
            {
                ticks[0].toggle.isOn = false;
                yield return Click("Next");
                InGameAssert.AreEqual(RaceSetupPage.CreateMods, dialog.Page, "Next stays with one mod ticked and one not");
                CheckInSight(mixed);
                CheckFits();
                yield return Shot("r128-create-mods-mixed");
            }
            ticks.ForEach(t => t.toggle.isOn = false);
            yield return Click("Next");
            InGameAssert.AreEqual(RaceSetupPage.CreateRules, dialog.Page, "the creator may play without scoring too");
            yield return Click("Back");
            relaxed = Toggle(RaceSetupText.OthersUnscored);
            strict = Toggle(RaceSetupText.OthersRefused);
            ticks = Ticks().FindAll(t => t != relaxed && t != strict);
            InGameAssert.IsFalse(ticks.Any(t => t.toggle.isOn), "the ticks are kept over Back");
            InGameAssert.IsFalse(Shows(mixed), "nothing is held against a game without mods");
            strict.toggle.isOn = true;
            yield return Frames(3);
            InGameAssert.IsFalse(relaxed.toggle.isOn, "one of the two rules");
            yield return Click("Next");
            InGameAssert.AreEqual(RaceSetupPage.CreateMods, dialog.Page, "Next stays while the creator breaks his own rule");
            CheckInSight(RaceSetupText.Reasons[RaceSetupReasons.ModsNotAllowed]);
            CheckFits();
            yield return Shot("r128-create-mods-refused");
            ticks.ForEach(t => t.toggle.isOn = true);
            yield return Frames(3);
            InGameAssert.IsFalse(Shows(RaceSetupText.Reasons[RaceSetupReasons.ModsNotAllowed]), "the refusal goes with the tick");
            relaxed.toggle.isOn = true;
            yield return Frames(3);
        }

        private static List<DialogGUIToggle> Ticks()
        {
            return Parts(Ours.Dialog.Popup).OfType<DialogGUIToggle>().Where(t => !(t is DialogGUIToggleButton)).ToList();
        }

        internal static string Suffix(float scale)
        {
            return scale > 1.6f ? "-scale-2" : "-scale-1-5";
        }

        private static string NewFolder()
        {
            return Path.Combine(Path.GetTempPath(), "parsek-r115-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        }

        private static string Saves()
        {
            return string.Join("|", Directory.GetDirectories(Path.Combine(KSPUtil.ApplicationRootPath, "saves")).OrderBy(d => d).ToArray());
        }

        private static void LeavePages(string shared)
        {
            Ours.Dialog.Close();
            UIMasterController.Instance.SetScale(GameSettings.UI_SCALE);
            Directory.Delete(shared, true);
        }

        private static IEnumerator AtScale(float scale)
        {
            RaceSetupDialog dialog = Ours.Dialog;
            string suffix = Suffix(scale);
            UIMasterController.Instance.SetScale(scale);
            yield return Frames(5);
            yield return StartNew();
            CheckFits();
            yield return Shot("r114-start-new" + suffix);
            Toggle("Multiplayer").toggle.isOn = true;
            yield return Click("Next");
            CheckFits();
            yield return Shot("r114-multiplayer" + suffix);
            yield return Click("Continue a game");
            yield return WaitFor(() => !dialog.Busy, "the saves to be read");
            yield return Frames(5);
            CheckFits();
            CheckList(Parts(dialog.Popup).OfType<DialogGUIToggleButton>().ToList());
            yield return Shot("r114-continue" + suffix);
            yield return Click(Cancel);
        }

        // ---- moves ----

        private static string Cancel => KSP.Localization.Localizer.Format("#autoLOC_190768");

        private static IEnumerator StartNew()
        {
            Menu.newGameBtn.onTap();
            yield return Frames(5);
            InGameAssert.AreEqual(RaceSetupPage.StartNew, Ours.Dialog.Page, "Start New opens our window");
            InGameAssert.IsNotNull(Ours.Dialog.Popup, "Start New opens our window");
        }

        private static IEnumerator ToMultiplayer()
        {
            yield return StartNew();
            Toggle("Multiplayer").toggle.isOn = true;
            yield return Click("Next");
        }

        private static TMP_InputField Field(int index)
        {
            return Parts(Ours.Dialog.Popup).OfType<DialogGUITextInput>().ElementAt(index).uiItem.GetComponent<TMP_InputField>();
        }

        private static void Type(int field, string text)
        {
            Field(field).text = text;
        }

        internal static string Pasted(string path)
        {
            return "\"" + path + Path.DirectorySeparatorChar + "\" ";
        }

        private static bool Shows(string text)
        {
            return Parts(Ours.Dialog.Popup).OfType<DialogGUILabel>().Any(l => l.text != null && l.text.text.Contains(text));
        }

        /// <summary>The page begins with how to connect and how a first is won, as short as its height allows for (R7-02).</summary>
        private static void CheckConnect(string connect)
        {
            List<DialogGUILabel> labels = Parts(Ours.Dialog.Popup).OfType<DialogGUILabel>().Take(2).ToList();
            InGameAssert.IsTrue(labels.Count == 2 && labels[0].text.text == connect && labels[1].text.text == RaceSetupText.HowToWin,
                "the page begins with how to connect");
            labels.ForEach(l => l.text.ForceMeshUpdate());
            int lines = labels[0].text.textInfo.lineCount, win = labels[1].text.textInfo.lineCount;
            bool scrolls = Parts(Ours.Dialog.Popup).OfType<DialogGUIScrollList>().Any();
            ParsekLog.Info(Tag, "how to connect: page=" + Ours.Dialog.Page + " scrolls=" + scrolls + " lines=" + lines + " win=" + win);
            // A list is narrower than a page, and its height does not matter.
            InGameAssert.IsTrue(scrolls || (lines <= 3 && win <= 1), "how to connect takes " + lines + " and " + win + " lines");
        }

        /// <summary>The page shows this answer once, and no list has to be scrolled to read it.</summary>
        private static void CheckInSight(string answer)
        {
            List<DialogGUILabel> labels = Parts(Ours.Dialog.Popup).OfType<DialogGUILabel>()
                .Where(l => l.text != null && l.text.text.Contains(answer)).ToList();
            InGameAssert.AreEqual(1, labels.Count, "the page answers once: " + answer);
            ScrollRect list = labels[0].uiItem.GetComponentInParent<ScrollRect>();
            if (list == null)
                return;
            GameObject frame = list.viewport != null ? list.viewport.gameObject : list.gameObject;
            float over = Corner(labels[0].uiItem, 1).y - Corner(frame, 1).y, under = Corner(frame, 0).y - Corner(labels[0].uiItem, 0).y;
            InGameAssert.IsTrue(over <= 0f && under <= 0f, "the answer is scrolled out of sight, over=" + over + " under=" + under + ": " + answer);
        }

        private static List<DialogGUIToggleButton> Suits()
        {
            return Parts(Ours.Dialog.Popup).OfType<DialogGUIToggleButton>().ToList();
        }

        /// <summary>Four looks, the base game's two with a picture, and <paramref name="taken"/> alone greyed.</summary>
        /// <summary>The part of a photograph that shows something.</summary>
        private static float Filled(Texture photo)
        {
            var seen = new Texture2D(photo.width, photo.height, TextureFormat.ARGB32, false);
            RenderTexture before = RenderTexture.active;
            RenderTexture.active = photo as RenderTexture;
            seen.ReadPixels(new Rect(0f, 0f, photo.width, photo.height), 0, 0);
            RenderTexture.active = before;
            Color[] pixels = seen.GetPixels();
            UnityEngine.Object.Destroy(seen);
            Color[] kerbal = pixels.Where(p => p.a > 0.5f).ToArray();
            float filled = (float)kerbal.Length / pixels.Length;
            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture, "photograph filled={0:F2} color={1:F2},{2:F2},{3:F2}", filled,
                kerbal.Select(p => p.r).DefaultIfEmpty().Average(), kerbal.Select(p => p.g).DefaultIfEmpty().Average(),
                kerbal.Select(p => p.b).DefaultIfEmpty().Average()));
            return filled;
        }

        private static void CheckSuits(int taken)
        {
            List<DialogGUIToggleButton> suits = Suits();
            InGameAssert.AreEqual(RaceLookTable.LookCount, suits.Count, "one tile for each look");
            InGameAssert.AreEqual(1, suits.Count(s => s.toggle.isOn), "one look is picked");
            for (int i = 0; i < suits.Count; i++)
            {
                InGameAssert.AreEqual(i != taken, suits[i].toggle.interactable, "look " + i + " can be picked");
                InGameAssert.IsTrue(i != taken || !suits[i].toggle.isOn, "the taken look is not picked");
                var parts = new List<DialogGUIBase>();
                Walk(suits[i], parts);
                Texture image = parts.OfType<DialogGUIImage>().First().image;
                bool picture = image != Texture2D.whiteTexture && Filled(image) > 0.15f;
                ParsekLog.Info(Tag, "suit " + i + " picture=" + picture + " text="
                    + string.Join(" / ", parts.OfType<DialogGUILabel>().Select(l => l.OptionText).ToArray()));
                InGameAssert.IsTrue(picture, "there is a photograph of suit " + i);
            }
        }

        private static IEnumerator Click(string text)
        {
            InGameAssert.IsTrue(Live(text), "the button '" + text + "' must be there and live");
            Unity(text).onClick.Invoke();
            yield return Frames(5);
        }

        private static Button Unity(string text)
        {
            DialogGUIButton button = Parts(Ours.Dialog.Popup).OfType<DialogGUIButton>().FirstOrDefault(b => b.OptionText == text);
            return button?.uiItem.GetComponent<Button>();
        }

        /// <summary>What a button leaves free beside its text, both sides together, at UI scale 1.</summary>
        private static float Beside(string text)
        {
            Button button = Unity(text);
            return button.GetComponent<RectTransform>().rect.width - button.GetComponentInChildren<TMP_Text>().preferredWidth;
        }

        /// <summary>The one row of the list that says <paramref name="text"/>.</summary>
        private static DialogGUIToggleButton Row(List<DialogGUIToggleButton> rows, string text)
        {
            DialogGUIToggleButton row = rows.FirstOrDefault(r => r.uiItem.GetComponentsInChildren<TMP_Text>(true).Any(t => t.text.StartsWith(text, StringComparison.Ordinal)));
            InGameAssert.IsNotNull(row, "a row says '" + text + "'");
            return row;
        }

        private static bool Live(string text)
        {
            Button button = Unity(text);
            return button != null && button.interactable;
        }

        private static DialogGUIToggle Toggle(string text)
        {
            return Parts(Ours.Dialog.Popup).OfType<DialogGUIToggle>().First(t => t.label == text);
        }

        private static List<DialogGUIBase> Parts(PopupDialog window)
        {
            var all = new List<DialogGUIBase>();
            foreach (DialogGUIBase part in window.dialogToDisplay.Options)
                Walk(part, all);
            return all;
        }

        private static void Walk(DialogGUIBase part, List<DialogGUIBase> all)
        {
            if (part == null || all.Contains(part))
                return;
            all.Add(part);
            foreach (DialogGUIBase child in part.children)
                Walk(child, all);
        }

        private static PopupDialog Find(string name)
        {
            return UnityEngine.Object.FindObjectsOfType<PopupDialog>()
                .FirstOrDefault(p => p.dialogToDisplay != null && p.dialogToDisplay.name == name);
        }

        /// <summary>Every window of ours that stands, also a hidden one, and one stock never finished and so never named.</summary>
        private static string OurWindows()
        {
            return string.Join(", ", PopupDialogController.PopupDialogCanvas.GetComponentsInChildren<PopupDialog>(true)
                .Where(p => p != PopupDialogController.PopupDialogBase && (p.dialogToDisplay == null
                    || p.dialogToDisplay.name.StartsWith(RaceSetupDialog.NamePrefix, StringComparison.Ordinal)))
                .Select(p => p.gameObject.name).ToArray());
        }

        private static bool Holds(string id)
        {
            return InputLockManager.GetControlLock(id) != ControlTypes.None;
        }

        internal static IEnumerator Frames(int count)
        {
            for (int i = 0; i < count; i++)
                yield return null;
        }

        private static IEnumerator WaitFor(Func<bool> done, string what)
        {
            float until = Time.realtimeSinceStartup + 60f;
            while (!done())
            {
                InGameAssert.IsTrue(Time.realtimeSinceStartup < until, "waited 60 s for " + what);
                yield return null;
            }
        }

        // ---- checks ----

        private static string Locks()
        {
            return "[" + string.Join(", ", InputLockManager.lockStack.Keys.Except(StocksOwnLocks).OrderBy(id => id).ToArray()) + "]";
        }

        /// <summary>The list opens at its first row, and only a row that loads is the picked one.</summary>
        private static void CheckList(List<DialogGUIToggleButton> rows)
        {
            ScrollRect list = Ours.Dialog.Popup.GetComponentInChildren<ScrollRect>();
            GameObject frame = list.viewport != null ? list.viewport.gameObject : list.gameObject;
            float top = Corner(rows[0].uiItem, 1).y, height = top - Corner(rows[0].uiItem, 0).y;
            float hidden = (top - Corner(frame, 1).y) / height;
            ParsekLog.Info(Tag, "list of " + rows.Count + " rows: hidden of the first " + hidden);
            InGameAssert.IsTrue(hidden < 0.05f, "the first row is cut off at the top, hidden=" + hidden);
            InGameAssert.IsTrue(rows.All(r => !r.toggle.isOn || r.toggle.interactable), "a greyed row is not picked");
        }

        private static Vector3 Corner(GameObject part, int index)
        {
            var corners = new Vector3[4];
            part.GetComponent<RectTransform>().GetWorldCorners(corners);
            return corners[index];
        }

        private static void CheckAwake(string way, string lockBefore)
        {
            InGameAssert.AreEqual(RaceSetupPage.Closed, Ours.Dialog.Page, "after " + way);
            InGameAssert.IsFalse(Holds(RaceSetupDialog.LockId) || Holds(StockLock), "a lock is left after " + way);
            InGameAssert.AreEqual("", OurWindows(), "a window is left after " + way);
            InGameAssert.AreEqual(lockBefore, Locks(), "locks after " + way + ": " + Locks() + ", before Start New: " + lockBefore
                + ", with stock's own: " + string.Join(", ", InputLockManager.lockStack.Keys.ToArray()));
            // Without the focus stock itself keeps the whole menu locked.
            InGameAssert.IsTrue(Holds(FocusLock) || !Menu.newGameBtn.IsButtonLocked(), "Start New is dead after " + way);
        }

        private static void CheckFits()
        {
            PopupDialog window = Ours.Dialog.Popup;
            var corners = new Vector3[4];
            window.popupWindow.GetComponent<RectTransform>().GetWorldCorners(corners);
            Canvas canvas = window.GetComponentInParent<Canvas>().rootCanvas;
            Camera camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            Vector2 low = RectTransformUtility.WorldToScreenPoint(camera, corners[0]);
            Vector2 high = RectTransformUtility.WorldToScreenPoint(camera, corners[2]);
            string measured = Ours.Dialog.Page + " from " + low + " to " + high + " on " + Screen.width + "x" + Screen.height;
            ParsekLog.Info(Tag, "window " + measured);
            InGameAssert.IsTrue(low.x >= -1f && low.y >= -1f && high.x <= Screen.width + 1f && high.y <= Screen.height + 1f,
                "the window must fit the screen: " + measured);
            foreach (ScrollRect list in window.GetComponentsInChildren<ScrollRect>())
            {
                GameObject frame = list.viewport != null ? list.viewport.gameObject : list.gameObject;
                float top = Corner(frame, 1).y;
                float hidden = (Corner(list.content.gameObject, 1).y - top) / (top - Corner(frame, 0).y);
                InGameAssert.IsTrue(hidden < 0.02f, "the page opens at its top, hidden=" + hidden + ": " + measured);
            }
            CheckButtons();
            CheckRows(window);
        }

        /// <summary>
        /// Every label beside an input box, a toggle or a button is level with it, and so is the text in
        /// it. Measured in the window's own units, which are pixels at UI scale 1.
        /// </summary>
        internal static void CheckRows(PopupDialog window)
        {
            const float most = 1f;
            Transform frame = window.popupWindow.transform;
            int rows = 0;
            float worst = 0f;
            foreach (DialogGUIHorizontalLayout row in Parts(window).OfType<DialogGUIHorizontalLayout>())
            {
                var parts = new List<DialogGUIBase>();
                Walk(row, parts);
                DialogGUIBase control = parts.FirstOrDefault(p => p is DialogGUITextInput
                    || (p is DialogGUIToggle && !(p is DialogGUIToggleButton)) || p is DialogGUIButton);
                if (control == null)
                    continue;
                float middle = frame.InverseTransformPoint((Corner(control.uiItem, 0) + Corner(control.uiItem, 1)) / 2f).y;
                List<TMP_Text> texts = control.uiItem.GetComponentsInChildren<TMP_Text>().ToList();
                DialogGUILabel label = row.children.OfType<DialogGUILabel>().FirstOrDefault();
                if (label != null)
                    texts.Add(label.text);
                foreach (TMP_Text text in texts.Where(t => t.enabled && !string.IsNullOrWhiteSpace(t.text)))
                {
                    text.ForceMeshUpdate();
                    if (text.textInfo.lineCount == 0)
                        continue;
                    TMP_LineInfo first = text.textInfo.lineInfo[0], last = text.textInfo.lineInfo[text.textInfo.lineCount - 1];
                    float center = frame.InverseTransformPoint(text.transform.TransformPoint(
                        new Vector3(0f, (first.ascender + last.descender) / 2f, 0f))).y;
                    float off = center - middle;
                    worst = Mathf.Max(worst, Mathf.Abs(off));
                    ParsekLog.Verbose(Tag, "row text '" + text.text + "' is " + off.ToString("F2", CultureInfo.InvariantCulture)
                        + " above the middle of its control, alignment=" + text.alignment);
                    InGameAssert.IsTrue(Mathf.Abs(off) <= most, "the text '" + text.text + "' is " + off + " above the middle of its control");
                }
                rows++;
            }
            ParsekLog.Info(Tag, "rows level=" + rows + " worst=" + worst.ToString("F2", CultureInfo.InvariantCulture));
        }

        /// <summary>Every button of the window keeps stock's margin beside its text, in any language and at any scale.</summary>
        private static void CheckButtons()
        {
            foreach (DialogGUIButton button in Parts(Ours.Dialog.Popup).OfType<DialogGUIButton>())
            {
                TMP_Text label = button.uiItem.GetComponentInChildren<TMP_Text>();
                float room = button.uiItem.GetComponent<RectTransform>().rect.width - RaceSetupDialog.ButtonMargin;
                float text = label.overflowMode == TextOverflowModes.Ellipsis ? label.textBounds.size.x : label.preferredWidth;
                InGameAssert.IsTrue(text <= room + 0.5f, "the button '" + label.text + "' has room for " + room + ", its text is " + text);
            }
        }

        /// <summary>How far from the left edge of its window a control starts, at UI scale 1.</summary>
        private static float LeftOf(PopupDialog window, DialogGUIBase part)
        {
            RectTransform frame = window.popupWindow.GetComponent<RectTransform>();
            return frame.InverseTransformPoint(Corner(part.uiItem, 0)).x - frame.rect.xMin;
        }

        internal static IEnumerator Shot(string label)
        {
            string folder = Path.Combine(KSPUtil.ApplicationRootPath, TestCommandCaptureScreenshot.ScreenshotsDirName);
            string path = Path.Combine(folder, TestCommandCaptureScreenshot.FileNameFor(label));
            Directory.CreateDirectory(folder);
            DateTime asked = DateTime.UtcNow.AddSeconds(-1);
            ScreenCapture.CaptureScreenshot(path, TestCommandCaptureScreenshot.DefaultSuperSize);
            long before = -1;
            float until = Time.realtimeSinceStartup + 20f;
            while (true)
            {
                yield return null;
                var file = new FileInfo(path);
                bool written = file.Exists && file.LastWriteTimeUtc >= asked;
                long bytes = written ? file.Length : -1;
                if (bytes > 0 && bytes == before)
                    break;
                before = bytes;
                InGameAssert.IsTrue(Time.realtimeSinceStartup < until, "the picture " + label + " was not written");
            }
            ParsekLog.Info(Tag, "picture " + label);
        }

        // ---- saves to list ----

        private static string ProbePath(string name)
        {
            return Path.Combine(Path.Combine(KSPUtil.ApplicationRootPath, "saves"), ProbePrefix + name);
        }

        /// <summary>The save folders, last played first. "copy" is the save "twin" under another name.</summary>
        private static readonly string[] Probes = { "no-files", "offline", "twin", "copy", "newer", "good" };

        private const string GoodPlayer = "Jeb & Co";

        private static void WriteProbes()
        {
            DeleteProbes();
            RaceCreatePlan plan = null;
            string reason;
            GameParameters difficulty = GameParameters.GetDefaultParameters(Game.Modes.CAREER, GameParameters.Preset.Normal);
            RaceInstall install = RaceInstallFacts.Read(Game.Modes.CAREER, difficulty, ParsekTimeFormat.Calendar);
            DateTime played = DateTime.Now;
            foreach (string name in Probes)
            {
                if (name != "copy")
                {
                    string saves = Path.GetFullPath(Path.Combine(KSPUtil.ApplicationRootPath, "saves"));
                    var request = new RaceCreateRequest
                    {
                        RaceName = "Mun or <b>Bust</b>", DisplayName = name == "good" ? GoodPlayer : "Bill",
                        SharedFolderPath = name == "offline" ? GoneFolder(saves) : saves,
                    };
                    InGameAssert.IsTrue(RaceCreatePlan.TryBuild(request, install, out plan, out reason), "the probe race: " + reason);
                }
                string folder = ProbePath(name), files = Path.Combine(Path.Combine(folder, "Parsek"), "Race");
                Directory.CreateDirectory(files);
                var root = new ConfigNode();
                ConfigNode mark = root.AddNode("GAME").AddNode("SCENARIO");
                mark.AddValue("name", RaceFormat.ScenarioModuleName);
                mark.AddValue("scene", "7, 8, 5, 6");
                RaceLinkCodec.Write(mark, plan.Link);
                if (name == "newer")
                    mark.SetValue(RaceLinkCodec.KeyRaceLinkFormat, "99");
                string save = Path.Combine(folder, "persistent.sfs");
                root.Save(save);
                File.SetLastWriteTime(save, played);
                played = played.AddSeconds(-1);
                if (name == "no-files")
                    continue;
                File.WriteAllBytes(Path.Combine(files, RaceManifestCodec.RaceFileName), plan.RaceFile);
                File.WriteAllBytes(Path.Combine(files, RaceManifestCodec.LocalFileName), plan.LocalFile);
            }
        }

        /// <summary>
        /// A folder on a drive letter nothing has, so that the row's note also proves what Windows answers
        /// for such a letter. A folder gone from a drive that stands is checked beside it.
        /// </summary>
        private static string GoneFolder(string saves)
        {
            string gone = Path.Combine(saves, ProbePrefix + "gone");
            InGameAssert.AreEqual((bool?)false, RaceSharedFolder.IsThere(gone), "a folder that is gone from a drive that stands");
            for (char letter = 'Z'; letter > 'C'; letter--)
            {
                if (RaceSharedFolder.KindOfDrive(letter) != RaceSharedFolder.DriveNoRoot)
                    continue;
                ParsekLog.Info(Tag, "no drive has the letter " + letter);
                return letter + ":\\" + ProbePrefix + "gone";
            }
            return gone;
        }

        /// <summary>A shared folder with one race and its creator, who has the third look.</summary>
        private static void WriteRace(string folder)
        {
            RaceCreatePlan plan;
            string reason;
            var request = new RaceCreateRequest
            {
                RaceName = "Mun or <b>Bust</b>", DisplayName = "<b>Vera", Look = 2, SharedFolderPath = folder,
                EndRealTime = DateTime.UtcNow.AddDays(30), NoRetakes = true,
            };
            GameParameters difficulty = GameParameters.GetDefaultParameters(Game.Modes.CAREER, GameParameters.Preset.Normal);
            InGameAssert.IsTrue(RaceCreatePlan.TryBuild(request, RaceInstallFacts.Read(Game.Modes.CAREER, difficulty, ParsekTimeFormat.Calendar), out plan, out reason),
                "the race to join: " + reason);
            foreach (KeyValuePair<string, byte[]> file in plan.SharedFiles)
            {
                string path = Path.Combine(folder, file.Key.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllBytes(path, file.Value);
            }
        }

        private static void DeleteProbes()
        {
            foreach (string name in Probes)
            {
                if (Directory.Exists(ProbePath(name)))
                    Directory.Delete(ProbePath(name), true);
            }
        }
    }
}
