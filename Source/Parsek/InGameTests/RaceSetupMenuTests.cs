using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using KSP.UI;
using Parsek.TestCommands;
using UnityEngine;
using UnityEngine.UI;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The window behind Start New and its pages at the live main menu (multiplayer R1-14). The xUnit
    /// suite proves which page follows what; only the game proves that stock's parts build them, that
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
                + "new game window, Multiplayer to the page with Create and Join greyed and Continue live; Back, "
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
                CheckFits();
                yield return Shot("r114-start-new-singleplayer");
                Toggle("Multiplayer").toggle.isOn = true;
                yield return Frames(3);
                yield return Shot("r114-start-new-multiplayer");
                yield return Click("Next");
                InGameAssert.AreEqual(RaceSetupPage.Multiplayer, dialog.Page, "Next with Multiplayer picked");
                InGameAssert.IsFalse(Live("Create a game"), "Create is greyed until R1-15");
                InGameAssert.IsFalse(Live("Join a game"), "Join is greyed until R1-17");
                InGameAssert.IsTrue(Live("Continue a game"), "Continue is live");
                CheckFits();
                yield return Shot("r114-multiplayer");

                // ---- Continue: three saves that are nobody's, one good, one without files, one too new
                yield return Click("Continue a game");
                yield return WaitFor(() => !dialog.Busy, "the saves to be read");
                yield return Frames(5);
                List<DialogGUIToggleButton> rows = Parts(dialog.Popup).OfType<DialogGUIToggleButton>().ToList();
                InGameAssert.IsGreaterThan(rows.Count, 2, "the three probe saves are listed");
                InGameAssert.IsTrue(rows.Any(r => !r.toggle.interactable), "the save of a newer Parsek is greyed");
                InGameAssert.IsTrue(Live("Load"), "Load is live with a save picked");
                CheckList(rows);
                CheckFits();
                yield return Shot("r114-continue");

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

        private static IEnumerator AtScale(float scale)
        {
            RaceSetupDialog dialog = Ours.Dialog;
            string suffix = scale > 1.6f ? "-scale-2" : "-scale-1-5";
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

        private static bool Holds(string id)
        {
            return InputLockManager.GetControlLock(id) != ControlTypes.None;
        }

        private static IEnumerator Frames(int count)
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
        }

        private static IEnumerator Shot(string label)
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

        private static readonly string[] Probes = { "good", "no-files", "newer" };

        private static void WriteProbes()
        {
            DeleteProbes();
            RaceCreatePlan plan;
            string reason;
            var request = new RaceCreateRequest { RaceName = "Mun or <b>Bust</b>", DisplayName = "Jeb's Garage", SharedFolderPath = "C:\\Sync\\Race" };
            GameParameters difficulty = GameParameters.GetDefaultParameters(Game.Modes.CAREER, GameParameters.Preset.Normal);
            InGameAssert.IsTrue(RaceCreatePlan.TryBuild(request, RaceInstallFacts.Read(Game.Modes.CAREER, difficulty, ParsekTimeFormat.Calendar), out plan, out reason),
                "the probe race: " + reason);
            foreach (string name in Probes)
            {
                string folder = ProbePath(name), files = Path.Combine(Path.Combine(folder, "Parsek"), "Race");
                Directory.CreateDirectory(files);
                var root = new ConfigNode();
                ConfigNode mark = root.AddNode("GAME").AddNode("SCENARIO");
                mark.AddValue("name", RaceFormat.ScenarioModuleName);
                mark.AddValue("scene", "7, 8, 5, 6");
                RaceLinkCodec.Write(mark, plan.Link);
                if (name == "newer")
                    mark.SetValue(RaceLinkCodec.KeyRaceLinkFormat, "99");
                root.Save(Path.Combine(folder, "persistent.sfs"));
                if (name == "no-files")
                    continue;
                File.WriteAllBytes(Path.Combine(files, RaceManifestCodec.RaceFileName), plan.RaceFile);
                File.WriteAllBytes(Path.Combine(files, RaceManifestCodec.LocalFileName), plan.LocalFile);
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
