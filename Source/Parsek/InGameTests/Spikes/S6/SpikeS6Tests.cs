using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using KSP.Localization;
using KSP.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Parsek.InGameTests.Spikes.S6
{
    // R0 spike branch only. The S6 lanes' tests. A FAIL answers a question and never stops the
    // lane; a section that could not ask its questions logs NOT-MEASURED, is cleaned up after, and
    // reds the test at the end.
    public class SpikeS6Tests
    {
        private const string Id = SpikeS6.Id;
        private static readonly List<string> broken = new List<string>();
        private static HashSet<string> stockLook = new HashSet<string>();
        private static Rect stockRect;
        private static string cleanLocks;
        private static int cleanPopups;

        private static MainMenu Menu => SpikeS6Host.Menu;

        private static void Armed()
        {
            if (!SpikeHost.IsArmed(Id)) InGameAssert.Skip("PARSEK_SPIKE does not name S6");
            broken.Clear();
        }

        // ---- running ----

        /// <summary>
        /// Runs nested steps itself, so an exception in one reaches the caller: a nested coroutine
        /// that throws inside Unity's own scheduler would leave the test waiting for ever.
        /// </summary>
        private static IEnumerator Section(string label, IEnumerator steps)
        {
            var stack = new Stack<IEnumerator>();
            stack.Push(steps);
            while (stack.Count > 0)
            {
                object current = null;
                try
                {
                    if (!stack.Peek().MoveNext()) { stack.Pop(); continue; }
                    current = stack.Peek().Current;
                }
                catch (Exception ex)
                {
                    broken.Add(label);
                    SpikeS6.Warn("section " + label + " stopped: " + ex);
                    SpikeCheck.NotMeasured(Id, label, "s6.section", ex.GetType().Name + ": " + ex.Message);
                    // Disposing runs their finally blocks; leaving them would keep a changed UI scale.
                    foreach (IDisposable left in stack.OfType<IDisposable>()) left.Dispose();
                    stack.Clear();
                    if (HighLogic.LoadedScene == GameScenes.MAINMENU) CloseEverything();
                }
                var nested = current as IEnumerator;
                if (nested != null) stack.Push(nested);
                else yield return current;
            }
        }

        private static void CloseEverything()
        {
            DifficultyOptionsMenu panel = UnityEngine.Object.FindObjectOfType<DifficultyOptionsMenu>();
            if (panel != null) UnityEngine.Object.Destroy(panel.gameObject);
            InputLockManager.RemoveControlLock("difficultyOptionsMenu");
            PopupDialog.ClearPopUps();
            InputLockManager.RemoveControlLock("newGameDialog");
            InputLockManager.RemoveControlLock("loadGameDialog");
            SpikeS6Window.SceneReset();
        }

        private static void Finish()
        {
            if (broken.Count > 0) InGameAssert.Fail("not measured: " + string.Join(", ", broken.ToArray()));
        }

        private static void That(string label, string check, bool pass, string measured, string limit, string note = null) =>
            SpikeCheck.That(Id, label, "s6." + check, pass, measured, limit, note);

        private static IEnumerator Frames(int n)
        {
            for (int i = 0; i < n; i++) yield return null;
        }

        private static IEnumerator WaitFor(Func<bool> done, float seconds, string what)
        {
            float until = Time.realtimeSinceStartup + seconds;
            while (!done())
            {
                if (Time.realtimeSinceStartup > until) throw new TimeoutException("waited " + seconds + " s for " + what);
                yield return null;
            }
        }

        // ---- moves ----

        private static IEnumerator MenuReady()
        {
            yield return WaitFor(() => HighLogic.LoadedScene == GameScenes.MAINMENU && Menu != null && SpikeS6Host.Kept != null, 60f, "the main menu");
            yield return new WaitForSecondsRealtime(3f);
            // Start New is on the second set of buttons, behind Start Game.
            if (!Menu.newGameBtn.gameObject.activeInHierarchy || UnityEngine.Object.FindObjectOfType<MainMenuEnvLogic>().currentStage == 0)
            {
                yield return SpikeS6Ui.Tap(Menu.startBtn);
                yield return new WaitForSecondsRealtime(4f);
            }
            cleanLocks = SpikeS6Ui.Locks();
            cleanPopups = SpikeS6Ui.OpenCount();
        }

        private static IEnumerator StartNew()
        {
            yield return SpikeS6Ui.Tap(Menu.newGameBtn);
            yield return WaitFor(() => SpikeS6Window.Page == SpikeS6Page.StartNew && SpikeS6Window.Dialog != null, 5f, "our Start New window");
            yield return Frames(5);
        }

        private static IEnumerator Press(PopupDialog dialog, string text)
        {
            string blocked = SpikeS6Ui.Click(SpikeS6Ui.Button(dialog, text));
            if (blocked != null) throw new InvalidOperationException("button '" + text + "': " + blocked);
            yield return Frames(5);
        }

        private static IEnumerator Press(string text) => Press(SpikeS6Window.Dialog, text);

        private static IEnumerator Escape()
        {
            SpikeS6Keys.Press(KeyCode.Escape);
            yield return Frames(6);
        }

        private static IEnumerator OpenCreate()
        {
            yield return StartNew();
            yield return Press("Multiplayer");
            yield return Press("Create a game");
        }

        private static IEnumerator OpenPanel()
        {
            string before = Localizer.Format("#autoLOC_190762", "@@", "@@");
            // The button's text is "Difficulty: <colour><preset>": find it by the part before the colour.
            yield return Press(before.Split('@')[0].Split('<')[0].Trim());
            yield return WaitFor(() => SpikeS6Ui.Find(SpikeS6Difficulty.PanelName) != null, 5f, "the difficulty panel");
            yield return Frames(10);
        }

        private static IEnumerator Shot(string label) => SpikeShot.Take(Id, label);

        /// <summary>The way out left nothing behind: no lock, no window, every menu button awake.</summary>
        private static IEnumerator CheckClean(string way)
        {
            yield return Frames(6);
            string locks = SpikeS6Ui.Locks();
            int asleep = SpikeS6Ui.MenuButtons(Menu).Count(b => b.gameObject.activeInHierarchy && b.IsButtonLocked());
            int popups = SpikeS6Ui.OpenCount();
            That(way, "exit-clean", locks == cleanLocks && asleep == 0 && popups == cleanPopups,
                "locks=[" + locks + "] sleepingButtons=" + asleep + " windows=" + popups, "locks=[" + cleanLocks + "] 0 " + cleanPopups);
            yield return SpikeS6Ui.Tap(Menu.newGameBtn);
            yield return Frames(20);
            bool again = SpikeS6Window.Page == SpikeS6Page.StartNew;
            That(way, "exit-start-new-again", again, again ? "opens" : "dead", "opens");
            if (again) yield return Press("Cancel");
        }

        private static void CheckLook(string label, PopupDialog dialog, bool hasList = false)
        {
            HashSet<string> look = SpikeS6Ui.Look(dialog);
            var foreign = look.Where(l => !stockLook.Contains(l)).OrderBy(l => l, StringComparer.Ordinal).ToArray();
            string measured = foreign.Length + " of " + look.Count + " not on stock's window";
            // Stock's new game window has no list, so a page with one always adds a scroll bar.
            if (hasList) SpikeCheck.Info(Id, label, "s6.look-from-stock", measured, string.Join(" ", foreign));
            else That(label, "look-from-stock", foreign.Length == 0, measured, "0", string.Join(" ", foreign));
        }

        private static void CheckFits(string label, PopupDialog dialog)
        {
            Rect r = SpikeS6Ui.PixelRect(dialog);
            That(label, "fits-screen", SpikeS6Ui.OnScreen(r), SpikeCheck.F("{0:0}x{1:0} at {2:0},{3:0}", r.width, r.height, r.x, r.y),
                Screen.width + "x" + Screen.height);
        }

        // ================================================================ the windows

        [InGameTest(Category = "SpikeS6Window", Scene = GameScenes.MAINMENU,
            Description = "Spike S6: the Start New window, the multiplayer pages, the difficulty panel, every way out, and the UI scale, at the main menu")]
        public IEnumerator Window()
        {
            Armed();
            yield return Section("menu", MenuReady());
            if (broken.Count > 0) Finish();
            SpikeS6Window.ResetValues();
            yield return Section("facts", Facts());
            yield return Section("stock", StockReference());
            yield return Section("mouse", ByMouse());
            yield return Section("picture-variant", PictureVariant());
            yield return Section("keyboard", ByKeyboard());
            yield return Section("singleplayer", Singleplayer());
            yield return Section("exits", Exits());
            yield return Section("pages", Pages());
            yield return Section("panel-accept", PanelAccept());
            yield return Section("panel-cancel", PanelCancel());
            yield return Section("panel-escape", PanelEscape());
            yield return Section("panel-preset", PanelPreset());
            foreach (float scale in new[] { 1.5f, 2f }) yield return Section("scale-" + SpikeCheck.N(scale), AtScale(scale));
            UIMasterController.Instance.SetScale(GameSettings.UI_SCALE);
            CloseEverything();
            Finish();
        }

        private static IEnumerator Facts()
        {
            That("menu", "kept-is-stock", SpikeS6Host.Kept.Method.Name == "NewGame", SpikeS6Host.Kept.Method.Name, "MainMenu.NewGame",
                "another name means another mod took Start New first");
            CelestialBody home = FlightGlobals.GetHomeBody();
            That("menu", "bodies", FlightGlobals.Bodies.Count == 17 && home != null && home.Radius == 600000.0,
                FlightGlobals.Bodies.Count + " bodies, home radius " + (home == null ? "none" : SpikeCheck.N(home.Radius)), "17, 600000");
            UISkinDef menuSkin = Menu.guiSkinDef.SkinDef;
            SpikeCheck.Info(Id, "menu", "s6.skins", "menu=" + menuSkin.name + " HighLogic.UISkin=" + HighLogic.UISkin.name
                + " same=" + ReferenceEquals(menuSkin, HighLogic.UISkin)
                + " sameWindow=" + (menuSkin.window.normal.background == HighLogic.UISkin.window.normal.background)
                + " sameButton=" + (menuSkin.button.normal.background == HighLogic.UISkin.button.normal.background));
            SpikeCheck.Info(Id, "menu", "s6.keys-swapped", SpikeS6Keys.CallsSwapped.ToString());
            yield return Shot("s6-main-menu");
        }

        private static IEnumerator StockReference()
        {
            SpikeS6Host.Kept();
            yield return WaitFor(() => SpikeS6Ui.Find("CreateNewGame") != null, 5f, "stock's new game window");
            yield return Frames(10);
            PopupDialog stock = SpikeS6Ui.Find("CreateNewGame");
            stockLook = SpikeS6Ui.Look(stock);
            stockRect = SpikeS6Ui.PixelRect(stock);
            SpikeCheck.Info(Id, "stock", "s6.stock-window", SpikeCheck.F("{0:0}x{1:0} px, {2} parts", stockRect.width, stockRect.height, SpikeS6Ui.Parts(stock).Count),
                string.Join(" ", stockLook.OrderBy(l => l, StringComparer.Ordinal).ToArray()));
            yield return Shot("s6-stock-new-game");

            // The control for "Enter on Cancel": does stock's own window come back?
            SpikeS6Keys.Press(KeyCode.DownArrow);
            yield return Frames(3);
            GameObject cancel = SpikeS6Ui.Button(stock, Localizer.Format("#autoLOC_190768"));
            EventSystem.current.SetSelectedGameObject(cancel);
            yield return null;
            SpikeS6Ui.Enter();
            yield return Frames(20);
            SpikeCheck.Info(Id, "stock", "s6.enter-on-cancel-stock", "windows after=" + (SpikeS6Ui.OpenCount() - cleanPopups) + " locks=[" + SpikeS6Ui.Locks() + "]");
            CloseEverything();
            yield return Frames(5);
        }

        private static IEnumerator ByMouse()
        {
            yield return StartNew();
            PopupDialog ours = SpikeS6Window.Dialog;
            That("mouse", "opens-first", SpikeS6Ui.Find("CreateNewGame") == null, "stock's window is " + (SpikeS6Ui.Find("CreateNewGame") == null ? "not open" : "open"), "not open");
            That("mouse", "lock", SpikeS6Ui.Locks().Contains(SpikeS6Window.LockId), SpikeS6Ui.Locks(), SpikeS6Window.LockId);
            CheckLook("start-new", ours);
            CheckFits("start-new", ours);
            Rect r = SpikeS6Ui.PixelRect(ours);
            SpikeCheck.Limit(Id, "start-new", "s6.width-as-stock", Mathf.Abs(r.width - stockRect.width), 2, " px");
            yield return Shot("s6-start-new");

            List<TextProButton3D> shown = SpikeS6Ui.MenuButtons(Menu).Where(b => b.gameObject.activeInHierarchy).ToList();
            int awake = shown.Count(b => !b.IsButtonLocked());
            That("mouse", "menu-asleep", awake == 0, awake + " of " + shown.Count + " awake", "0");
            yield return SpikeS6Ui.Tap(Menu.continueBtn);
            yield return Frames(20);
            That("mouse", "nothing-behind", !SpikeS6Ui.Locks().Contains("loadGameDialog"), SpikeS6Ui.Locks(), "Resume Saved stays shut");
            Menu.continueBtn.OnMouseExit();

            yield return Press("Multiplayer");
            That("mouse", "to-multiplayer", SpikeS6Window.Page == SpikeS6Page.Multiplayer, SpikeS6Window.Page.ToString(), "Multiplayer");
            yield return Press("Cancel");
            yield return CheckClean("mouse-cancel");
        }

        private static IEnumerator PictureVariant()
        {
            SpikeS6Window.PictureVariant = true;
            try
            {
                yield return StartNew();
                CheckLook("start-new-pictures", SpikeS6Window.Dialog);
                yield return Shot("s6-start-new-pictures-single");
                string blocked = SpikeS6Ui.Click(SpikeS6Ui.Toggle(SpikeS6Window.Dialog, "Multiplayer").toggle.gameObject);
                yield return Frames(5);
                yield return Shot("s6-start-new-pictures-multi");
                That("picture-variant", "switch", blocked == null, blocked ?? "clicked", "clicked");
                yield return Press("Next");
                That("picture-variant", "to-multiplayer", SpikeS6Window.Page == SpikeS6Page.Multiplayer, SpikeS6Window.Page.ToString(), "Multiplayer");
                yield return Press("Cancel");
            }
            finally
            {
                SpikeS6Window.PictureVariant = false;
            }
        }

        private static IEnumerator WalkTo(GameObject target)
        {
            if (SpikeS6Ui.Selected == null)
            {
                SpikeS6Keys.Press(KeyCode.DownArrow);
                yield return Frames(3);
            }
            if (SpikeS6Ui.Selected == null) throw new InvalidOperationException("an arrow key selected nothing");
            var paths = SpikeS6Ui.Reach(SpikeS6Ui.Selected.GetComponent<Selectable>(), SpikeS6Window.Dialog.transform);
            var goal = target.GetComponentInChildren<Selectable>();
            if (!paths.ContainsKey(goal)) throw new InvalidOperationException("arrow keys do not reach " + target.name);
            foreach (MoveDirection way in paths[goal])
            {
                SpikeS6Ui.Arrow(way);
                yield return Frames(2);
            }
            if (SpikeS6Ui.Selected != goal.gameObject) throw new InvalidOperationException("the arrows ended on " + SpikeS6Ui.Selected?.name);
        }

        private static IEnumerator CheckReach(string label)
        {
            SpikeS6Keys.Press(KeyCode.DownArrow);
            yield return Frames(3);
            Selectable first = SpikeS6Ui.Selected == null ? null : SpikeS6Ui.Selected.GetComponent<Selectable>();
            List<Selectable> all = SpikeS6Window.Dialog.GetComponentsInChildren<Selectable>().Where(s => s.IsInteractable() && !(s is Scrollbar)).ToList();
            List<string> missed = first == null ? all.Select(s => s.name).ToList()
                : all.Where(s => !SpikeS6Ui.Reach(first, SpikeS6Window.Dialog.transform).ContainsKey(s)).Select(s => s.name).ToList();
            That(label, "arrows-reach-all", missed.Count == 0, (all.Count - missed.Count) + " of " + all.Count, "all", string.Join(" ", missed.ToArray()));
        }

        private static IEnumerator ByKeyboard()
        {
            // On the 3D menu, by the event stock's own key reader sends.
            foreach (TextProButton3D b in SpikeS6Ui.MenuButtons(Menu)) b.UnHighlight();
            GameEvents.onMenuNavGetInput.Fire(MenuNavInput.Down);
            for (int i = 0; i < 12 && !Menu.newGameBtn.isBeingHovered; i++)
            {
                GameEvents.onMenuNavGetInput.Fire(i < 6 ? MenuNavInput.Up : MenuNavInput.Down);
                yield return Frames(2);
            }
            That("keyboard", "menu-highlight", Menu.newGameBtn.isBeingHovered, Menu.newGameBtn.isBeingHovered ? "on Start New" : "never on Start New", "on Start New");
            GameEvents.onMenuNavGetInput.Fire(MenuNavInput.Accept);
            yield return Frames(10);
            bool opened = SpikeS6Window.Page == SpikeS6Page.StartNew;
            That("keyboard", "enter-opens", opened, SpikeS6Window.Page.ToString(), "StartNew");
            if (!opened) yield return StartNew();
            yield return CheckReach("start-new");
            yield return WalkTo(SpikeS6Ui.Button(SpikeS6Window.Dialog, "Multiplayer"));
            yield return Shot("s6-start-new-keyboard");
            SpikeS6Ui.Enter();
            yield return Frames(10);
            That("keyboard", "enter-picks", SpikeS6Window.Page == SpikeS6Page.Multiplayer, SpikeS6Window.Page.ToString(), "Multiplayer");
            yield return CheckReach("multiplayer");
            yield return WalkTo(SpikeS6Ui.Button(SpikeS6Window.Dialog, "Cancel"));
            SpikeS6Ui.Enter();
            yield return Frames(20);
            // The same key press also reaches the menu behind, where Start New is still highlighted.
            That("keyboard", "enter-on-cancel", SpikeS6Window.Page == SpikeS6Page.Closed && SpikeS6Ui.OpenCount() == cleanPopups,
                SpikeS6Window.Page.ToString(), "stays closed", "compare s6.enter-on-cancel-stock");
            if (SpikeS6Window.Page != SpikeS6Page.Closed) yield return Press("Cancel");
            yield return CheckClean("keyboard-cancel");
        }

        private static IEnumerator Singleplayer()
        {
            yield return StartNew();
            yield return Press("Singleplayer");
            yield return WaitFor(() => SpikeS6Ui.Find("CreateNewGame") != null, 5f, "stock's new game window");
            yield return Frames(10);
            PopupDialog stock = SpikeS6Ui.Find("CreateNewGame");
            Rect r = SpikeS6Ui.PixelRect(stock);
            bool same = Mathf.Abs(r.width - stockRect.width) < 1f && Mathf.Abs(r.height - stockRect.height) < 1f && SpikeS6Ui.Look(stock).SetEquals(stockLook);
            That("singleplayer", "stock-unchanged", same, SpikeCheck.F("{0:0}x{1:0}", r.width, r.height), SpikeCheck.F("{0:0}x{1:0}, same sprites and fonts", stockRect.width, stockRect.height));
            That("singleplayer", "one-lock", !SpikeS6Ui.Locks().Contains(SpikeS6Window.LockId) && SpikeS6Ui.Locks().Contains("newGameDialog"), SpikeS6Ui.Locks(), "newGameDialog and not ours");
            yield return Shot("s6-singleplayer-stock");
            yield return Press(stock, Localizer.Format("#autoLOC_190768"));
            yield return CheckClean("singleplayer-cancel");
        }

        private static IEnumerator Exits()
        {
            yield return StartNew();
            yield return Press("Cancel");
            yield return CheckClean("start-new-cancel");

            yield return StartNew();
            yield return Escape();
            yield return CheckClean("start-new-escape");

            yield return StartNew();
            yield return Press("Multiplayer");
            yield return Press("Back");
            That("back", "back-to-first", SpikeS6Window.Page == SpikeS6Page.StartNew, SpikeS6Window.Page.ToString(), "StartNew");
            yield return Press("Cancel");
            yield return CheckClean("multiplayer-back-cancel");

            foreach (string page in new[] { "Create a game", "Join a game", "Continue a game" })
            {
                foreach (string way in new[] { "Cancel", "Escape", "Back" })
                {
                    yield return StartNew();
                    yield return Press("Multiplayer");
                    yield return Press(page);
                    if (way == "Escape") yield return Escape();
                    else yield return Press(way);
                    if (way == "Back") yield return Press("Cancel");
                    yield return CheckClean(page.Split(' ')[0].ToLowerInvariant() + "-" + way.ToLowerInvariant());
                }
            }

            yield return StartNew();
            yield return Press("Singleplayer");
            yield return Escape();
            yield return CheckClean("singleplayer-escape");
        }

        private static IEnumerator Pages()
        {
            yield return StartNew();
            yield return Press("Multiplayer");
            CheckLook("multiplayer", SpikeS6Window.Dialog);
            CheckFits("multiplayer", SpikeS6Window.Dialog);
            yield return Shot("s6-multiplayer");

            yield return Press("Join a game");
            yield return Shot("s6-join-empty");
            GameObject next = SpikeS6Ui.Button(SpikeS6Window.Dialog, "Next");
            bool grey = !next.GetComponentInChildren<Selectable>().IsInteractable();
            That("join", "next-waits-for-path", grey, grey ? "greyed" : "awake", "greyed while the path is empty");
            string path = "C:\\" + new string('a', 60) + "\\" + new string('b', 60) + "\\" + new string('c', 74); // 200 characters
            SpikeS6Ui.Paste(SpikeS6Window.LiveField("join"), path);
            yield return Frames(5);
            That("join", "paste-200", SpikeS6Window.FieldText("join") == path, SpikeS6Window.FieldText("join").Length + " characters", "200, the same");
            yield return Shot("s6-join-path");
            yield return Press("Back");
            That("join", "typed-kept", SpikeS6Window.JoinFolder == path, SpikeS6Window.JoinFolder.Length + " characters kept", "200");

            yield return Press("Continue a game");
            CheckLook("continue", SpikeS6Window.Dialog, hasList: true);
            yield return Shot("s6-continue");
            yield return Press("Back");

            yield return Press("Create a game");
            CheckLook("create-1", SpikeS6Window.Dialog);
            CheckFits("create-1", SpikeS6Window.Dialog);
            yield return CheckReach("create-1");
            SpikeS6Ui.Paste(SpikeS6Window.LiveField("folder"), path);
            yield return Frames(5);
            yield return Shot("s6-create-1");
            yield return Press("Next");
            CheckLook("create-2", SpikeS6Window.Dialog);
            CheckFits("create-2", SpikeS6Window.Dialog);
            yield return Press("Next look");
            yield return Shot("s6-create-2");
            yield return Press("Back");
            That("create-1", "typed-kept", SpikeS6Window.FieldText("folder") == path, SpikeS6Window.FieldText("folder").Length + " characters on the page", "200");
            yield return Press("Next");
            yield return Escape();
            yield return OpenCreate();
            That("create-1", "typed-kept-over-escape", SpikeS6Window.FieldText("folder") == path, SpikeS6Window.FieldText("folder").Length + " characters on the page", "200");
            yield return Press("Cancel");
            SpikeS6Window.ResetValues();
        }

        // ---- the difficulty panel ----

        private static IEnumerator PanelAccept()
        {
            yield return OpenCreate();
            SpikeS6Ui.Paste(SpikeS6Window.LiveField("race"), "Panel Trip");
            yield return Frames(2);
            ConfigNode before = SpikeS6Difficulty.Read(SpikeS6Window.Pars);
            yield return OpenPanel();
            PopupDialog panel = SpikeS6Ui.Find(SpikeS6Difficulty.PanelName);
            That("panel", "alone", SpikeS6Window.Dialog == null && SpikeS6Ui.OpenCount() == cleanPopups + 1, SpikeS6Ui.OpenCount() - cleanPopups + " window", "the panel only");
            CheckFits("panel", panel);
            yield return Shot("s6-panel");
            var planned = new List<string>();
            yield return SpikeS6Difficulty.EditFive(panel, planned);
            yield return Shot("s6-panel-edited");
            yield return Press(panel, Localizer.Format("#autoLOC_190328"));
            yield return Frames(5);
            That("panel-accept", "page-back", SpikeS6Window.Page == SpikeS6Page.CreateOne && SpikeS6Window.Dialog != null, SpikeS6Window.Page.ToString(), "CreateOne");
            That("panel-accept", "typed-kept", SpikeS6Window.FieldText("race") == "Panel Trip", SpikeS6Window.FieldText("race"), "Panel Trip");
            string wrong = SpikeS6Difficulty.Check(before, SpikeS6Difficulty.Read(SpikeS6Window.Pars), planned);
            That("panel-accept", "values", SpikeS6Window.PanelAccepted && wrong == null, planned.Count + " edits: " + string.Join(", ",
                SpikeS6Difficulty.Diff(before, SpikeS6Difficulty.Read(SpikeS6Window.Pars)).ToArray()), "these five and no other of the 43", wrong);
            SpikeCheck.Info(Id, "panel-accept", "s6.same-object", ReferenceEquals(SpikeS6Window.PanelGiven, SpikeS6Window.PanelReturned).ToString());
            yield return Shot("s6-create-1-after-panel");

            ConfigNode edited = SpikeS6Difficulty.Read(SpikeS6Window.Pars);
            yield return OpenPanel();
            yield return Press(SpikeS6Ui.Find(SpikeS6Difficulty.PanelName), Localizer.Format("#autoLOC_190323"));
            List<string> moved = SpikeS6Difficulty.Diff(edited, SpikeS6Difficulty.Read(SpikeS6Window.Pars));
            That("panel-again", "edits-survive-cancel", moved.Count == 0, moved.Count + " moved", "0", string.Join(", ", moved.ToArray()));
            yield return Press("Cancel");
            yield return CheckClean("panel-accept-cancel");
            SpikeS6Window.ResetValues();
        }

        private static IEnumerator PanelCancel()
        {
            yield return OpenCreate();
            ConfigNode before = SpikeS6Difficulty.Read(SpikeS6Window.Pars);
            yield return OpenPanel();
            PopupDialog panel = SpikeS6Ui.Find(SpikeS6Difficulty.PanelName);
            yield return SpikeS6Difficulty.EditFive(panel, new List<string>());
            yield return Press(panel, Localizer.Format("#autoLOC_190323"));
            List<string> moved = SpikeS6Difficulty.Diff(before, SpikeS6Difficulty.Read(SpikeS6Window.Pars));
            That("panel-cancel", "defaults-kept", moved.Count == 0 && !SpikeS6Window.PanelAccepted, moved.Count + " of 43 moved", "0", string.Join(", ", moved.ToArray()));
            SpikeCheck.Info(Id, "panel-cancel", "s6.same-object", ReferenceEquals(SpikeS6Window.PanelGiven, SpikeS6Window.PanelReturned).ToString(),
                "given object now differs in " + SpikeS6Difficulty.Diff(before, SpikeS6Difficulty.Read(SpikeS6Window.PanelGiven)).Count + " values");
            yield return Press("Cancel");
            yield return CheckClean("panel-cancel");
            SpikeS6Window.ResetValues();
        }

        private static IEnumerator PanelEscape()
        {
            yield return OpenCreate();
            yield return OpenPanel();
            yield return Escape();
            bool back = SpikeS6Window.Page == SpikeS6Page.CreateOne && SpikeS6Window.Dialog != null;
            That("panel-escape", "page-survives", back, SpikeS6Window.Page.ToString(), "CreateOne",
                "a FAIL means the same key press closed the page too: open it a frame later");
            if (!back)
            {
                SpikeS6Window.DeferReopen = true;
                yield return OpenCreate();
                yield return OpenPanel();
                yield return Escape();
                yield return Frames(5);
                That("panel-escape", "page-survives-deferred", SpikeS6Window.Page == SpikeS6Page.CreateOne, SpikeS6Window.Page.ToString(), "CreateOne");
            }
            yield return Press("Cancel");
            yield return CheckClean("panel-escape");
        }

        private static IEnumerator PanelPreset()
        {
            yield return OpenCreate();
            yield return OpenPanel();
            PopupDialog panel = SpikeS6Ui.Find(SpikeS6Difficulty.PanelName);
            DialogGUIToggle hard = SpikeS6Ui.Toggle(panel, SpikeS6Difficulty.PresetText(GameParameters.Preset.Hard, "#autoLoc_6002174"));
            string blocked = hard == null ? "not found" : SpikeS6Ui.Click(hard.toggle.gameObject);
            if (blocked != null) throw new InvalidOperationException("the Hard button: " + blocked);
            yield return Frames(5);
            yield return Press(panel, Localizer.Format("#autoLOC_190328"));
            That("panel-preset", "preset-comes-back", SpikeS6Window.Pars.preset == GameParameters.Preset.Hard, SpikeS6Window.Pars.preset.ToString(), "Hard");
            SpikeCheck.Info(Id, "panel-preset", "s6.same-object", ReferenceEquals(SpikeS6Window.PanelGiven, SpikeS6Window.PanelReturned).ToString(),
                "False: whoever keeps the object it gave loses the choice");
            yield return Press("Cancel");
            SpikeS6Window.ResetValues();
        }

        private static IEnumerator AtScale(float scale)
        {
            string s = "scale-" + SpikeCheck.N(scale);
            UIMasterController.Instance.SetScale(scale);
            yield return Frames(10);
            try
            {
                yield return StartNew();
                Rect r = SpikeS6Ui.PixelRect(SpikeS6Window.Dialog);
                float ratio = r.width / stockRect.width * GameSettings.UI_SCALE;
                SpikeCheck.Limit(Id, s, "s6.follows-scale", Math.Abs(ratio - scale), 0.02, "", "width ratio " + SpikeCheck.N(ratio));
                CheckFits(s + "-start-new", SpikeS6Window.Dialog);
                yield return Shot("s6-" + s.Replace('.', '-') + "-start-new");
                yield return Press("Multiplayer");
                CheckFits(s + "-multiplayer", SpikeS6Window.Dialog);
                yield return Press("Create a game");
                CheckFits(s + "-create-1", SpikeS6Window.Dialog);
                yield return Shot("s6-" + s.Replace('.', '-') + "-create-1");
                yield return OpenPanel();
                PopupDialog panel = SpikeS6Ui.Find(SpikeS6Difficulty.PanelName);
                Rect p = SpikeS6Ui.PixelRect(panel);
                SpikeCheck.Info(Id, s + "-panel", "s6.panel-size", SpikeCheck.F("{0:0}x{1:0}", p.width, p.height), "stock's own panel; fits=" + SpikeS6Ui.OnScreen(p));
                yield return Shot("s6-" + s.Replace('.', '-') + "-panel");
                yield return Escape();
                yield return Frames(3);
                yield return Press("Next");
                CheckFits(s + "-create-2", SpikeS6Window.Dialog);
                yield return Shot("s6-" + s.Replace('.', '-') + "-create-2");
                yield return Press("Cancel");
            }
            finally
            {
                UIMasterController.Instance.SetScale(GameSettings.UI_SCALE);
            }
            yield return Frames(10);
        }

        // ================================================================ create, play, continue

        [InGameTest(Category = "SpikeS6Create", Scene = GameScenes.MAINMENU,
            Description = "Spike S6: a race made from the pages with edited difficulty, its Space Center, the skin copy, back to the menu, and Continue")]
        public IEnumerator Create()
        {
            Armed();
            yield return Section("menu", MenuReady());
            if (broken.Count > 0) Finish();
            SpikeS6Window.ResetValues();
            yield return Section("create", CreateRace());
            if (broken.Count == 0) yield return Section("skin", SkinPictures("space-center"));
            if (HighLogic.LoadedScene == GameScenes.SPACECENTER) yield return Section("continue", BackAndContinue());
            Finish();
        }

        private static ConfigNode wanted;
        private static string raceSave;
        private static RaceLink made;

        private static IEnumerator CreateRace()
        {
            string shared = Path.GetFullPath(Path.Combine(KSPUtil.ApplicationRootPath, "rs", "0"));
            if (!Directory.Exists(shared)) throw new DirectoryNotFoundException("the lane stages no rs/0");
            // Named after the lane's own save, so the lane's cleanup knows it.
            raceSave = HighLogic.SaveFolder + "-b";
            SpikeS6Window.CreateSaveName = raceSave;
            SpikeS6Window.DeferReopen = true;
            yield return OpenCreate();
            ConfigNode before = SpikeS6Difficulty.Read(SpikeS6Window.Pars);
            SpikeS6Ui.Paste(SpikeS6Window.LiveField("folder"), Path.Combine(shared, "missing"));
            yield return OpenPanel();
            PopupDialog panel = SpikeS6Ui.Find(SpikeS6Difficulty.PanelName);
            var planned = new List<string>();
            yield return SpikeS6Difficulty.EditFive(panel, planned);
            yield return Press(panel, Localizer.Format("#autoLOC_190328"));
            yield return Frames(5);
            yield return Press("Next");

            yield return Press("Create");
            string save = Path.Combine(KSPUtil.ApplicationRootPath, "saves", raceSave);
            bool stayed = SpikeS6Window.Page == SpikeS6Page.CreateTwo && !string.IsNullOrEmpty(SpikeS6Window.Problem) && !Directory.Exists(save);
            That("create", "refused-in-place", stayed, SpikeS6Window.Page + ", save folder " + (Directory.Exists(save) ? "left" : "none"), "the page with a reason, no save", SpikeS6Window.Problem);
            yield return Shot("s6-create-refused");
            yield return Press("Back");
            SpikeS6Ui.Paste(SpikeS6Window.LiveField("folder"), shared);
            yield return Frames(2);
            yield return Press("Next");
            // One setting with two switches: the page's, and the one on stock's panel.
            wanted = SpikeS6Difficulty.Read(SpikeS6Window.Pars);
            yield return Press("Create");
            if (SpikeS6Window.Page != SpikeS6Page.Closed) throw new InvalidOperationException("not created: " + SpikeS6Window.Problem);
            yield return WaitFor(() => HighLogic.LoadedScene == GameScenes.SPACECENTER, 120f, "the Space Center");
            yield return new WaitForSecondsRealtime(8f);

            made = RaceGate.CurrentLink;
            That("created", "race-active", RaceGate.IsRaceActive && HighLogic.SaveFolder == raceSave, "active=" + RaceGate.IsRaceActive + " save=" + HighLogic.SaveFolder, "active, " + raceSave);
            string wrong = SpikeS6Difficulty.Check(before, SpikeS6Difficulty.Read(HighLogic.CurrentGame.Parameters), planned);
            That("created", "difficulty-in-game", wrong == null, planned.Count + " edits", "in the running game, and no other of the 43", wrong);
            That("created", "lock-gone", !SpikeS6Ui.Locks().Contains(SpikeS6Window.LockId), SpikeS6Ui.Locks(), "ours is gone");
            string[] files = Directory.GetFiles(shared, "*", SearchOption.AllDirectories);
            SpikeCheck.Info(Id, "created", "s6.shared-files", files.Length + " files", string.Join(" ", files.Select(Path.GetFileName).ToArray()));
            yield return Shot("s6-created-space-center");
        }

        private static IEnumerator ToMainMenu()
        {
            // As the Space Center's pause menu leaves: save, then the scene.
            GamePersistence.SaveGame("persistent", HighLogic.SaveFolder, SaveMode.OVERWRITE);
            yield return Frames(2);
            HighLogic.LoadScene(GameScenes.MAINMENU);
            yield return Frames(5);
            yield return MenuReady();
        }

        private static IEnumerator BackAndContinue()
        {
            yield return ToMainMenu();
            yield return StartNew();
            yield return Press("Multiplayer");
            yield return Press("Continue a game");
            That("continue", "listed", SpikeS6Window.PickedSave == raceSave, SpikeS6Window.PickedSave ?? "none", raceSave);
            CheckLook("continue-list", SpikeS6Window.Dialog, hasList: true);
            yield return Shot("s6-continue-list");
            yield return Press("Play");
            yield return WaitFor(() => HighLogic.LoadedScene == GameScenes.SPACECENTER, 120f, "the Space Center");
            yield return new WaitForSecondsRealtime(8f);
            That("continue", "same-race", RaceGate.IsRaceActive && RaceGate.SameLink(made, RaceGate.CurrentLink) && HighLogic.SaveFolder == raceSave,
                "active=" + RaceGate.IsRaceActive + " save=" + HighLogic.SaveFolder, "the race that was made");
            List<string> moved = SpikeS6Difficulty.Diff(wanted, SpikeS6Difficulty.Read(HighLogic.CurrentGame.Parameters));
            That("continue", "difficulty-in-save", moved.Count == 0, moved.Count + " of 43 moved", "0", string.Join(", ", moved.ToArray()));
            That("continue", "lock-gone", !SpikeS6Ui.Locks().Contains(SpikeS6Window.LockId), SpikeS6Ui.Locks(), "ours is gone");
        }

        // ================================================================ the skin copy

        [InGameTest(Category = "SpikeS6SkinFlight", Scene = GameScenes.FLIGHT,
            Description = "Spike S6: the skin copy beside a stock window, in flight")]
        public IEnumerator SkinFlight()
        {
            Armed();
            yield return Section("skin-flight", SkinPictures("flight"));
            Finish();
        }

        private static IEnumerator SkinPictures(string where)
        {
            SpikeS6Skin.Clear();
            SpikeS6Skin.Build(HighLogic.UISkin);
            yield return Frames(3);
            foreach (string row in SpikeS6Skin.Rows) SpikeS6.Info("skin " + row);
            File.WriteAllText(Path.Combine(SpikeS6.Folder(), "skin-" + where + ".csv"),
                "style,state,sprite,rect,border_lbrt,packed,readable,text_color\n" + string.Join("\n", SpikeS6Skin.Rows.ToArray()) + "\n");
            SpikeCheck.Limit(Id, where, "s6.skin-time", SpikeS6Skin.Milliseconds, 50, " ms");
            SpikeCheck.Limit(Id, where, "s6.skin-memory", SpikeS6Skin.TextureBytes / 1048576.0, 5, " MB");

            var go = new GameObject("ParsekSpikeS6Skin");
            go.AddComponent<SpikeS6Skin>();
            PopupDialog stock = null;
            try
            {
                foreach (float scale in new[] { 1f, 1.5f })
                {
                    UIMasterController.Instance.SetScale(scale);
                    SpikeS6Skin.Scale = scale;
                    if (stock != null) stock.Dismiss();
                    var at = new Vector2(0.86f, 0.5f);
                    stock = PopupDialog.SpawnPopupDialog(at, at, new MultiOptionDialog("ParsekSpikeS6Beside", "A line of ordinary text.", "Stock window",
                        HighLogic.UISkin, new Rect(0.86f, 0.5f, 240f, 200f),
                        new DialogGUIButton("Normal", () => { }, 220f, 30f, false),
                        new DialogGUIButton("Hovered", () => { }, 220f, 30f, false),
                        new DialogGUIButton("Pressed", () => { }, 220f, 30f, false),
                        new DialogGUIToggle(true, "A switch", b => { }, 220f, 30f),
                        new DialogGUISlider(() => 0.4f, 0f, 1f, false, 220f, 28f, v => { })), false, HighLogic.UISkin, isModal: false);
                    yield return Frames(5);
                    var pointer = new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left };
                    GameObject hovered = SpikeS6Ui.Button(stock, "Hovered"), pressed = SpikeS6Ui.Button(stock, "Pressed");
                    ExecuteEvents.ExecuteHierarchy(hovered.GetComponentInChildren<Selectable>().gameObject, pointer, ExecuteEvents.pointerEnterHandler);
                    ExecuteEvents.ExecuteHierarchy(pressed.GetComponentInChildren<Selectable>().gameObject, pointer, ExecuteEvents.pointerEnterHandler);
                    ExecuteEvents.ExecuteHierarchy(pressed.GetComponentInChildren<Selectable>().gameObject, pointer, ExecuteEvents.pointerDownHandler);
                    yield return new WaitForSecondsRealtime(0.5f);
                    yield return Shot("s6-skin-" + where + "-" + (scale == 1f ? "100" : "150"));
                }
            }
            finally
            {
                UIMasterController.Instance.SetScale(GameSettings.UI_SCALE);
                if (stock != null) stock.Dismiss();
                UnityEngine.Object.Destroy(go);
                SpikeS6Skin.Clear();
            }
        }

        // ================================================================ the content table

        private static string ContentLabel => Environment.GetEnvironmentVariable("PARSEK_SPIKE_S6_LABEL") ?? "run";

        [InGameTest(Category = "SpikeS6RnD", Scene = GameScenes.SPACECENTER,
            Description = "Spike S6: the tech tree the R&D building shows")]
        public IEnumerator RnD()
        {
            Armed();
            yield return Section("rnd", ReadRnD());
            Finish();
        }

        private static IEnumerator ReadRnD()
        {
            int closed = SpikeS6ContentDump.RnDTech().Count;
            var building = UnityEngine.Object.FindObjectOfType<RnDBuilding>();
            HarmonyLib.AccessTools.Method(typeof(RnDBuilding), "OnClicked").Invoke(building, null);
            yield return new WaitForSecondsRealtime(4f);
            SpikeS6ContentDump.RnDLines = SpikeS6ContentDump.RnDTech();
            if (SpikeS6ContentDump.RnDLines.Count == 0) throw new InvalidOperationException("the R&D building shows no tech tree");
            SpikeS6ContentDump.WriteRnD(ContentLabel);
            SpikeCheck.Info(Id, ContentLabel, "s6.rnd-nodes", SpikeS6ContentDump.RnDLines.Count + " nodes, " + closed + " before the building opened");
            GameEvents.onGUIRnDComplexDespawn.Fire();
            yield return new WaitForSecondsRealtime(2f);
        }

        [InGameTest(Category = "SpikeS6Content", Scene = GameScenes.MAINMENU,
            Description = "Spike S6: tech tree, parts and experiments written at the main menu, against the R&D building's tree")]
        public IEnumerator Content()
        {
            Armed();
            yield return Section("content", WriteContent());
            Finish();
        }

        private static IEnumerator WriteContent()
        {
            yield return MenuReady();
            string summary;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            string path = SpikeS6ContentDump.WriteMainMenu(ContentLabel, out summary);
            SpikeCheck.Info(Id, ContentLabel, "s6.content", summary, Path.GetFileName(path) + " in " + clock.ElapsedMilliseconds + " ms");
            if (SpikeS6ContentDump.RnDLines == null) throw new InvalidOperationException("SpikeS6RnD did not run first");
            int trees;
            List<string> diff = SpikeS6Content.CompareTech(SpikeS6ContentDump.MainMenuTech(out trees), SpikeS6ContentDump.RnDLines, "menu", "rnd");
            That(ContentLabel, "tree-menu-is-rnd", diff.Count == 0 && trees == 1, diff.Count + " nodes differ, " + trees + " tree", "0, one tree", string.Join("; ", diff.Take(5).ToArray()));
        }
    }
}
