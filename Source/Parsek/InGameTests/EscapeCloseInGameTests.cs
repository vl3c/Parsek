using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using KSP.UI.Screens;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The Esc key for Parsek windows against live IMGUI windows (lane ESC-1). A real key
    /// cannot be injected without taking the game window's focus, so the press itself is
    /// <see cref="ParsekEscapeRouter.HandlePress"/>, the method a real press runs; every
    /// input it reads is live: the windows' real draws (their open state and the front
    /// order kept from those draws), the drawn-rect table a mouse press is matched
    /// against, the keyboard focus, the stock popup dialog list and the host's main
    /// window. The stock swallow half is pinned by its two prefixes being attached to
    /// their stock targets; its decision is pure and unit-tested.
    /// </summary>
    public sealed class EscapeCloseInGameTests
    {
        private const string LogTag = "TestRunner";
        private const int MaxWaitFrames = 120;

        [InGameTest(Category = "EscClose", Scene = GameScenes.FLIGHT,
            Description = "Esc closes the front Parsek window, a press raises the window under it, a text field or a stock dialog takes Esc first, and the main window closes everything")]
        public IEnumerator EscClosesTheFrontWindow_ThenTheMainWindowClosesEverything()
        {
            ParsekUI ui = ParsekUI.ActiveInstance;
            ParsekFlight flight = ParsekFlight.Instance;
            if (ui == null || flight == null || ui.MainWindowId == null)
            {
                InGameAssert.Skip("No live ParsekUI / ParsekFlight with a wired main window in this scene");
                yield break;
            }

            ParsekWindowSet set = ParsekWindowSet.Of(ui);
            KerbalsWindowUI kerbals = set.GetKerbalsUI();
            SettingsWindowUI settings = set.GetSettingsWindowUI();
            TimelineWindowUI timeline = set.GetTimelineUI();
            int mainId = ui.MainWindowId();
            int kerbalsId = KerbalsWindowUI.WindowIdKey.GetHashCode();
            int settingsId = SettingsWindowUI.WindowIdKey.GetHashCode();
            int timelineId = TimelineWindowUI.WindowIdKey.GetHashCode();

            bool originalShowUi = flight.ShowUIForTesting;
            Rect originalMain = flight.MainWindowRectForTesting;
            Rect originalKerbals = kerbals.WindowRectForTesting;
            Rect originalSettings = settings.WindowRectForTesting;
            Rect originalTimeline = timeline.WindowRectForTesting;
            PopupDialog dialog = null;
            GameObject probeGo = null;
            try
            {

                // 1. Main, then Kerbals, Settings, Timeline, each opened once the one before
                // it drew: the order the player opened them is the front order.
                flight.ShowUIForTesting = true;
                yield return WaitDrawn(mainId, "main");
                kerbals.IsOpen = true;
                yield return WaitDrawn(kerbalsId, "kerbals");
                settings.IsOpen = true;
                yield return WaitDrawn(settingsId, "settings");
                timeline.IsOpen = true;
                yield return WaitDrawn(timelineId, "timeline");
                // Apart once every window has its size (a sub-window places itself beside
                // the main window on its first draw), so a press at the Kerbals window's
                // corner lands on it alone.
                PlaceApart(flight, kerbals, settings, timeline);
                for (int i = 0; i < 3; i++) yield return null;
                Log("opened main,kerbals,settings,timeline kerbalsRect=" + FormatRect(kerbals.WindowRectForTesting)
                    + " settingsRect=" + FormatRect(settings.WindowRectForTesting)
                    + " mainRect=" + FormatRect(flight.MainWindowRectForTesting));

                // 2. Esc closes the last one opened, and only it.
                EscapeCloseDecision d = Press("front");
                InGameAssert.AreEqual(EscapeCloseOutcome.CloseWindow, d.Outcome, "first Esc must close one window");
                InGameAssert.IsFalse(timeline.IsOpen, "the Timeline (opened last) must close first");
                InGameAssert.IsTrue(kerbals.IsOpen && settings.IsOpen && flight.ShowUIForTesting,
                    "the first Esc closed more than the front window");
                yield return WaitGone(timelineId, "timeline");

                // 3. A press on the Kerbals window (behind Settings) raises it, matched against
                // the rects the windows really drew.
                float scale = ParsekUiScale.CurrentSettingScale();
                Rect kr = kerbals.WindowRectForTesting;
                var point = new Vector2((kr.x + 12f) * scale, (kr.y + 12f) * scale);
                var under = new List<int>();
                ParsekUiScale.CollectDrawnWindowIdsAt(point, Time.frameCount, under);
                Log("press point=(" + F(point.x) + "," + F(point.y) + ") under=" + under.Count);
                InGameAssert.IsTrue(under.Count == 1 && under[0] == kerbalsId,
                    "the press point is not on the Kerbals window alone (windows overlap); under=" + under.Count);
                int? raised = ParsekWindowFocus.NoteMouseDown(point, Time.frameCount, under);
                InGameAssert.IsTrue(raised.HasValue && raised.Value == kerbalsId, "the press did not raise the Kerbals window");
                d = Press("after-press");
                InGameAssert.IsFalse(kerbals.IsOpen, "Esc after a press on Kerbals must close Kerbals");
                InGameAssert.IsTrue(settings.IsOpen, "Esc after a press on Kerbals closed Settings instead");
                yield return WaitGone(kerbalsId, "kerbals");

                // 4. A text field drawn with the keyboard takes the press: the field is left,
                // nothing closes. A real IMGUI field (a probe that focuses itself), so the
                // focus read goes through the live text-field hook.
                probeGo = new GameObject("ParsekEscTextFieldProbe");
                Object.DontDestroyOnLoad(probeGo);
                probeGo.AddComponent<EscTextFieldProbe>();
                for (int i = 0; i < 4; i++) yield return null;
                d = Press("text-field");
                InGameAssert.AreEqual(EscapeCloseOutcome.LeaveTextField, d.Outcome, "a focused text field must take Esc first");
                InGameAssert.AreEqual(0, GUIUtility.keyboardControl, "Esc must leave the text field");
                InGameAssert.IsTrue(settings.IsOpen, "Esc in a text field closed a window");
                Object.Destroy(probeGo);
                probeGo = null;
                for (int i = 0; i < ImguiTextFieldFocus.MaxFrameAge + 2; i++) yield return null;

                // 5. A stock popup dialog on screen takes the press: Parsek leaves it to stock.
                dialog = PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                    new MultiOptionDialog("ParsekEscProbe", "Esc probe", "Esc probe", HighLogic.UISkin,
                        new DialogGUIButton("OK", () => { })),
                    false, HighLogic.UISkin);
                yield return null;
                d = Press("stock-dialog");
                InGameAssert.AreEqual(EscapeCloseOutcome.None, d.Outcome, "Esc with a stock dialog open must stay stock's");
                InGameAssert.AreEqual("stock-dialog-open", d.Reason, "wrong reason with a stock dialog open");
                InGameAssert.IsTrue(settings.IsOpen, "Esc closed a Parsek window under a stock dialog");
                dialog.Dismiss();
                dialog = null;
                yield return null;

                // 6. Settings is the last sub-window: Esc closes it, even with the keyboard
                // left on a field that is no longer drawn (a stale keyboardControl, which a
                // first flight found holding the first Esc); then only the main window is
                // left, and Esc closes it.
                GUIUtility.keyboardControl = 424242;
                d = Press("settings-stale-keyboard");
                InGameAssert.IsFalse(settings.IsOpen, "Esc must close Settings");
                InGameAssert.IsTrue(flight.ShowUIForTesting, "Esc closed the main window while Settings was in front");
                yield return WaitGone(settingsId, "settings");
                d = Press("last-window");
                InGameAssert.AreEqual(EscapeCloseOutcome.CloseAll, d.Outcome, "Esc on the last window must close the main window");
                InGameAssert.IsFalse(flight.ShowUIForTesting, "the main window is still shown after Esc closed it");
                yield return WaitGone(mainId, "main");
                d = Press("nothing-open");
                InGameAssert.AreEqual(EscapeCloseOutcome.None, d.Outcome, "Esc with no Parsek window must stay stock's");

                // 7. Main in front with windows open: Esc closes everything at once.
                flight.ShowUIForTesting = true;
                kerbals.IsOpen = true;
                settings.IsOpen = true;
                yield return WaitDrawn(kerbalsId, "kerbals");
                yield return WaitDrawn(settingsId, "settings");
                ParsekWindowFocus.BringToFront(mainId);
                d = Press("main-in-front");
                InGameAssert.AreEqual(EscapeCloseOutcome.CloseAll, d.Outcome, "Esc with the main window in front must close everything");
                InGameAssert.IsFalse(flight.ShowUIForTesting || kerbals.IsOpen || settings.IsOpen,
                    "a window survived closing the main window");

                Log("PASS order, press, text field, dialog, last window, main closes all");
            }
            finally
            {
                if (dialog != null) dialog.Dismiss();
                if (probeGo != null) Object.Destroy(probeGo);
                GUIUtility.keyboardControl = 0;
                kerbals.IsOpen = false;
                settings.IsOpen = false;
                timeline.IsOpen = false;
                kerbals.WindowRectForTesting = originalKerbals;
                settings.WindowRectForTesting = originalSettings;
                timeline.WindowRectForTesting = originalTimeline;
                flight.MainWindowRectForTesting = originalMain;
                flight.ShowUIForTesting = originalShowUi;
            }
        }

        [InGameTest(Category = "EscClose", Scene = GameScenes.FLIGHT,
            Description = "A Parsek dialog stands in front of the Parsek windows: they step aside while it is open and come back when it closes; a cursor ghost menu leaves them drawn")]
        public IEnumerator ParsekDialog_WindowsStepAsideUntilItCloses()
        {
            ParsekUI ui = ParsekUI.ActiveInstance;
            ParsekFlight flight = ParsekFlight.Instance;
            if (ui == null || flight == null || ui.MainWindowId == null)
            {
                InGameAssert.Skip("No live ParsekUI / ParsekFlight with a wired main window in this scene");
                yield break;
            }

            TimelineWindowUI timeline = ParsekWindowSet.Of(ui).GetTimelineUI();
            int mainId = ui.MainWindowId();
            int timelineId = TimelineWindowUI.WindowIdKey.GetHashCode();
            bool originalShowUi = flight.ShowUIForTesting;
            bool originalTimelineOpen = timeline.IsOpen;
            PopupDialog dialog = null;
            try
            {
                // 1. The main window and the Timeline (the window the Rewind confirm drew
                // behind) are on screen.
                flight.ShowUIForTesting = true;
                yield return WaitDrawn(mainId, "main");
                timeline.IsOpen = true;
                yield return WaitDrawn(timelineId, "timeline");
                InGameAssert.IsFalse(ParsekDialogGate.IsParsekDialogOpen(), "a Parsek dialog was already standing");

                // 2. A cursor ghost menu (same popup kind, the exempt name) leaves them drawn.
                dialog = SpawnProbeDialog(new MultiOptionDialog("ParsekFlightGhostMarkerMenu",
                    "Dialog order probe", "Dialog order probe", HighLogic.UISkin,
                    new DialogGUIButton("OK", () => { })));
                for (int i = 0; i < ParsekWindowFocus.OpenMaxFrameAge + 3; i++) yield return null;
                InGameAssert.IsFalse(ParsekDialogGate.IsParsekDialogOpen(), "a cursor ghost menu hid the Parsek windows");
                InGameAssert.IsTrue(ParsekWindowFocus.WasDrawnRecently(mainId, Time.frameCount)
                    && ParsekWindowFocus.WasDrawnRecently(timelineId, Time.frameCount),
                    "a Parsek window stopped drawing under a cursor ghost menu");
                dialog.Dismiss();
                dialog = null;
                yield return null;

                // 3. A Parsek confirm dialog: both windows stop drawing (nothing paints over
                // the dialog) while they stay open.
                dialog = SpawnProbeDialog(new MultiOptionDialog("ParsekDialogFrontProbe",
                    "Dialog order probe", "Dialog order probe", HighLogic.UISkin,
                    new DialogGUIButton("OK", () => { })));
                yield return WaitGone(mainId, "main");
                yield return WaitGone(timelineId, "timeline");
                InGameAssert.IsTrue(ParsekDialogGate.IsParsekDialogOpen(), "the gate does not see the standing Parsek dialog");
                InGameAssert.IsTrue(flight.ShowUIForTesting && timeline.IsOpen,
                    "a window was closed rather than set aside");
                for (int i = 0; i < 5; i++) yield return null;
                InGameAssert.IsFalse(ParsekWindowFocus.WasDrawnRecently(mainId, Time.frameCount)
                    || ParsekWindowFocus.WasDrawnRecently(timelineId, Time.frameCount),
                    "a Parsek window drew over the standing dialog");

                // 4. The dialog closes: both windows come back.
                dialog.Dismiss();
                dialog = null;
                yield return WaitDrawn(mainId, "main");
                yield return WaitDrawn(timelineId, "timeline");
                InGameAssert.IsFalse(ParsekDialogGate.IsParsekDialogOpen(), "the gate still sees a closed dialog");

                Log("PASS dialog in front: windows set aside while it stands, back when it closes, cursor menu exempt");
            }
            finally
            {
                if (dialog != null) dialog.Dismiss();
                timeline.IsOpen = originalTimelineOpen;
                flight.ShowUIForTesting = originalShowUi;
            }
        }

        private static PopupDialog SpawnProbeDialog(MultiOptionDialog probe)
        {
            return PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                probe, false, HighLogic.UISkin);
        }

        [InGameTest(Category = "EscClose",
            Description = "The stock Esc readers (flight pause menu, Space Center) carry Parsek's swallow prefix")]
        public void StockEscReaders_CarryTheSwallowPrefix()
        {
            AssertPrefixed(AccessTools.Method(typeof(PauseMenu), "Update"), "PauseMenuEscapeSwallowPatch");
            AssertPrefixed(AccessTools.Method(typeof(UISpaceCenter), "Update"), "SpaceCenterEscapeSwallowPatch");
            Log("PASS swallow prefixes attached");
        }

        private static void AssertPrefixed(System.Reflection.MethodBase target, string patchClass)
        {
            InGameAssert.IsNotNull(target, "stock target for " + patchClass + " not found");
            HarmonyLib.Patches info = Harmony.GetPatchInfo(target);
            bool found = false;
            if (info != null)
            {
                foreach (Patch p in info.Prefixes)
                {
                    if (p.PatchMethod != null && p.PatchMethod.DeclaringType != null
                        && p.PatchMethod.DeclaringType.Name == patchClass)
                        found = true;
                }
            }
            InGameAssert.IsTrue(found, patchClass + " is not attached to " + target.DeclaringType.Name + "." + target.Name);
        }

        private static EscapeCloseDecision Press(string step)
        {
            EscapeCloseDecision d = ParsekEscapeRouter.HandlePress("ingame-test", Time.frameCount);
            Log("step=" + step + " outcome=" + d.Outcome + " reason=" + d.Reason);
            return d;
        }

        private static IEnumerator WaitDrawn(int id, string name)
        {
            for (int i = 0; i < MaxWaitFrames; i++)
            {
                yield return null;
                if (ParsekWindowFocus.WasDrawnRecently(id, Time.frameCount))
                {
                    // One more frame so its rect is in the drawn-rect table from a Repaint.
                    yield return null;
                    yield break;
                }
            }
            InGameAssert.Fail("window " + name + " never drew");
        }

        private static IEnumerator WaitGone(int id, string name)
        {
            for (int i = 0; i < MaxWaitFrames; i++)
            {
                yield return null;
                if (!ParsekWindowFocus.WasDrawnRecently(id, Time.frameCount))
                    yield break;
            }
            InGameAssert.Fail("window " + name + " still draws after it closed");
        }

        private static void PlaceApart(ParsekFlight flight, KerbalsWindowUI kerbals,
            SettingsWindowUI settings, TimelineWindowUI timeline)
        {
            Rect main = flight.MainWindowRectForTesting;
            Rect k = kerbals.WindowRectForTesting;
            Rect s = settings.WindowRectForTesting;
            Rect t = timeline.WindowRectForTesting;
            flight.MainWindowRectForTesting = new Rect(1000f, 300f, main.width, main.height);
            kerbals.WindowRectForTesting = new Rect(10f, 10f, k.width, k.height);
            settings.WindowRectForTesting = new Rect(700f, 360f, s.width, s.height);
            timeline.WindowRectForTesting = new Rect(700f, 10f, t.width, t.height);
        }

        private static string FormatRect(Rect r)
            => "(" + F(r.x) + "," + F(r.y) + "," + F(r.width) + "," + F(r.height) + ")";

        /// <summary>One IMGUI text field that keeps the keyboard on itself.</summary>
        private sealed class EscTextFieldProbe : MonoBehaviour
        {
            private string text = "esc";

            private void OnGUI()
            {
                GUI.SetNextControlName("ParsekEscProbeField");
                text = GUI.TextField(new Rect(400f, 650f, 120f, 22f), text);
                if (GUI.GetNameOfFocusedControl() != "ParsekEscProbeField")
                    GUI.FocusControl("ParsekEscProbeField");
            }
        }

        private static void Log(string message)
            => ParsekLog.Info(LogTag, "EscClose_InGame: " + message);

        private static string F(float v) => v.ToString("0.#", CultureInfo.InvariantCulture);
    }
}
