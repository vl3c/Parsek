using System;
using System.Collections;
using System.Globalization;
using System.Reflection;
using Parsek.TestCommands;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Stock's time warp keys while a Parsek window's click block holds the controls (lanes
    /// KEY-4 and KEY-5). The block is the one a window under the pointer sets: the lock name
    /// ClickThroughBlocker keeps for the open Parsek main window, or Parsek's own under a UI scale;
    /// the test sets it itself, so the lane needs neither the mouse nor the focus. The keys are
    /// real: posted to KSP's own window, read by Unity's input and by stock's
    /// <c>TimeWarp.Update</c>. The pointer itself is lane KEY-3's.
    /// </summary>
    public sealed class WindowWarpKeysInGameTests
    {
        private const string LogTag = "TestRunner";
        private const int MaxKeyFrames = 180;
        private const int CalmFrames = 30;
        private const float MaxCalmSeconds = 30f;
        private const int ProbeWindowId = 730117;
        private const string OtherLockId = "WarpKeysProbeOtherLock";

        [InGameTest(Category = "WarpKeys",
            Description = "With a Parsek window's click block on, the warp keys step and stop the warp while the warp gauge's buttons stay blocked; a text field or another lock keeps the keys")]
        public IEnumerator WarpKeysWorkUnderAWindowsClickBlock_AndTheGaugeStaysBlocked()
        {
            TimeWarp warp = TimeWarp.fetch;
            if (warp == null || Planetarium.fetch == null
                || (HighLogic.LoadedScene != GameScenes.FLIGHT && HighLogic.LoadedScene != GameScenes.SPACECENTER))
            {
                InGameAssert.Skip("Needs the FLIGHT or SPACECENTER scene with a time warp");
                yield break;
            }
            if (!OwnProcessWindowFinder.IsWindowsHost())
            {
                InGameAssert.Skip("Keys are posted to the game's window, which only Windows can do");
                yield break;
            }
            IntPtr hwnd = OwnProcessWindowFinder.FindOwnWindow(out bool visible);
            InGameAssert.IsTrue(hwnd != IntPtr.Zero, "the game's own window was not found");

            ParsekUI ui = ParsekUI.ActiveInstance;
            int mainId = ui != null && ui.MainWindowId != null ? ui.MainWindowId() : 0;
            for (int i = 0; i < 120 && !ParsekWindowFocus.WasDrawnRecently(mainId, Time.frameCount); i++)
                yield return null;
            if (!ParsekWindowFocus.WasDrawnRecently(mainId, Time.frameCount))
            {
                InGameAssert.Skip("Open the Parsek main window first");
                yield break;
            }

            string scene = HighLogic.LoadedScene.ToString();
            string scaledLock = ParsekUiScale.ScaledLockId(ProbeWindowId);
            string windowLock = ParsekUiScale.CurrentSettingScale() == 1f
                ? ClickThroughLockNameOf(mainId) : scaledLock;
            InGameAssert.IsFalse(string.IsNullOrEmpty(windowLock), "ClickThroughBlocker keeps no lock name for the main window");
            GameObject fieldGo = null;
            GameObject gaugeGo = null;
#pragma warning disable 618
            bool eatKeys = Input.eatKeyPressOnTextFieldFocus;
#pragma warning restore 618
            try
            {
                // Stock's own holds after a load (physics, a scene start) end first.
                for (int i = 0; i < 600 && InputLockManager.IsLocked(ControlTypes.TIMEWARP); i++) yield return null;
                InGameAssert.IsTrue(InputLockManager.IsUnlocked(ControlTypes.TIMEWARP),
                    "something else locks the warp: " + InputLockManager.PrintLockStack());
                InGameAssert.AreEqual(0, warp.current_rate_index, "the scene must start at 1x");

                var gauge = UnityEngine.Object.FindObjectOfType<KSP.UI.UITimeWarpController>();
                string gaugeFrom = "scene";
                if (gauge == null)
                {
                    // A component of our own on an inactive object: its Start never runs, and
                    // its click is stock's code over the same lock and the same time warp.
                    gaugeGo = new GameObject("ParsekWarpKeysGaugeProbe");
                    gaugeGo.SetActive(false);
                    gauge = gaugeGo.AddComponent<KSP.UI.UITimeWarpController>();
                    gaugeFrom = "own";
                }
                ParsekLog.Info(LogTag, "WarpKeys_InGame: lock=" + windowLock + " gauge=" + gaugeFrom + " scene=" + scene);

                // The control: with no block stock itself steps the warp here and now.
                yield return WaitForStockToAllowWarp();
                gauge.ClickTimewarp1();
                LogWarpState("control", warp);
                InGameAssert.AreEqual(1, warp.current_rate_index, "stock refuses the warp here even without the block");
                gauge.ClickTimewarp0();
                yield return null;
                InGameAssert.AreEqual(0, warp.current_rate_index, "the control click did not stop the warp");

                InputLockManager.SetControlLock(ControlTypes.ALLBUTCAMERAS, windowLock);
                AssertBlocked("after the block is set");
                yield return WaitForStockToAllowWarp();

                // 1. A click on the gauge behind the window presses nothing.
                gauge.ClickTimewarp1();
                InGameAssert.AreEqual(0, warp.current_rate_index, "the warp gauge answered under a window's click block");

                // 2. The keys.
                LogWarpState("before the first key", warp);
                yield return Press(hwnd, KeyCode.Period);
                InGameAssert.AreEqual(1, warp.current_rate_index, "'.' must step the warp up");
                AssertBlocked("after '.'");
                yield return Press(hwnd, KeyCode.Comma);
                InGameAssert.AreEqual(0, warp.current_rate_index, "',' must step the warp down");
                yield return WaitForStockToAllowWarp();
                yield return Press(hwnd, KeyCode.Period);
                InGameAssert.AreEqual(1, warp.current_rate_index, "'.' must step the warp up again");
                yield return Press(hwnd, KeyCode.Slash);
                InGameAssert.AreEqual(0, warp.current_rate_index, "'/' must stop the warp");
                AssertBlocked("after '/'");

                // 3. The same under the lock Parsek sets itself when the UI scale is not 1.
                InputLockManager.RemoveControlLock(windowLock);
                InputLockManager.SetControlLock(ControlTypes.ALLBUTCAMERAS, scaledLock);
                yield return WaitForStockToAllowWarp();
                yield return Press(hwnd, KeyCode.Period);
                InGameAssert.AreEqual(1, warp.current_rate_index, "'.' must step the warp up under a scaled window's block");
                yield return Press(hwnd, KeyCode.Slash);
                InGameAssert.AreEqual(0, warp.current_rate_index, "'/' must stop the warp under a scaled window's block");
                InputLockManager.SetControlLock(ControlTypes.ALLBUTCAMERAS, windowLock);
                if (scaledLock != windowLock) InputLockManager.RemoveControlLock(scaledLock);

                // 4. A text field with the keyboard keeps the key. Unity itself hides the key
                // from Input then, so it is pressed twice: as the game runs, and with that
                // hiding switched off, where only Parsek's own check is left.
                yield return WaitForStockToAllowWarp();
                fieldGo = new GameObject("ParsekWarpKeysTextFieldProbe");
                fieldGo.AddComponent<TextFieldProbe>();
                for (int i = 0; i < 4; i++) yield return null;
                InGameAssert.IsTrue(ImguiTextFieldFocus.IsFocused(GUIUtility.keyboardControl, Time.frameCount),
                    "the probe text field did not take the keyboard");
                yield return Press(hwnd, KeyCode.Period, mustBeSeen: false);
                bool seenAsPlayed = lastKeySeen;
                InGameAssert.AreEqual(0, warp.current_rate_index, "a key typed into a text field changed the warp");
#pragma warning disable 618
                Input.eatKeyPressOnTextFieldFocus = false;
#pragma warning restore 618
                yield return Press(hwnd, KeyCode.Period, mustBeSeen: false);
                InGameAssert.AreEqual(0, warp.current_rate_index, "a key read past a text field changed the warp");
                ParsekLog.Info(LogTag, "WarpKeys_InGame: text field kept the key seenAsPlayed=" + seenAsPlayed
                    + " seenUnhidden=" + lastKeySeen + " scene=" + scene);
#pragma warning disable 618
                Input.eatKeyPressOnTextFieldFocus = eatKeys;
#pragma warning restore 618
                UnityEngine.Object.Destroy(fieldGo);
                fieldGo = null;
                GUIUtility.keyboardControl = 0;
                for (int i = 0; i < ImguiTextFieldFocus.MaxFrameAge + 2; i++) yield return null;

                // 5. Another holder of the warp control keeps the keys blocked.
                InputLockManager.SetControlLock(ControlTypes.TIMEWARP, OtherLockId);
                yield return Press(hwnd, KeyCode.Period);
                InGameAssert.AreEqual(0, warp.current_rate_index, "a key went through another holder's warp lock");
                InputLockManager.RemoveControlLock(OtherLockId);

                // 6. Without the block the same gauge click steps the warp again.
                InputLockManager.RemoveControlLock(windowLock);
                yield return WaitForStockToAllowWarp();
                gauge.ClickTimewarp1();
                InGameAssert.AreEqual(1, warp.current_rate_index, "the gauge click does nothing even unblocked");

                ParsekLog.Info(LogTag, "WarpKeys_InGame: PASS keys, gauge, text field, other lock scene=" + scene);
            }
            finally
            {
#pragma warning disable 618
                Input.eatKeyPressOnTextFieldFocus = eatKeys;
#pragma warning restore 618
                if (fieldGo != null)
                {
                    UnityEngine.Object.Destroy(fieldGo);
                    GUIUtility.keyboardControl = 0;
                }
                InputLockManager.RemoveControlLock(OtherLockId);
                InputLockManager.RemoveControlLock(windowLock);
                InputLockManager.RemoveControlLock(scaledLock);
                if (gaugeGo != null) UnityEngine.Object.Destroy(gaugeGo);
                TimeWarp.SetRate(0, instant: true, postScreenMessage: false);
            }
        }

        /// <summary>The name ClickThroughBlocker locks the controls under for a window it drew
        /// (its private window list), or null.</summary>
        private static string ClickThroughLockNameOf(int windowId)
        {
            const BindingFlags Any = BindingFlags.Static | BindingFlags.Instance
                | BindingFlags.Public | BindingFlags.NonPublic;
            FieldInfo listField = typeof(ClickThroughFix.ClickThruBlocker).GetField("winList", Any);
            var list = listField != null ? listField.GetValue(null) as IDictionary : null;
            InGameAssert.IsNotNull(list, "ClickThroughBlocker's window list was not found");
            object window = list[windowId];
            FieldInfo name = window != null ? window.GetType().GetField("lockName", Any) : null;
            return name != null ? name.GetValue(window) as string : null;
        }

        /// <summary>
        /// In flight stock refuses rails warp above 0.1 g (<c>TimeWarp.getMaxOnRailsRateIdx</c>),
        /// which a ship passes for a moment as it comes off rails: after a load and after every
        /// warp. Waits until the ship has been calm for a while.
        /// </summary>
        private static IEnumerator WaitForStockToAllowWarp()
        {
            if (HighLogic.LoadedScene != GameScenes.FLIGHT) yield break;
            int calm = 0;
            float until = Time.realtimeSinceStartup + MaxCalmSeconds;
            while (calm < CalmFrames && Time.realtimeSinceStartup < until)
            {
                yield return null;
                Vessel v = FlightGlobals.ActiveVessel;
                calm = FlightGlobals.ready && v != null && !v.packed && v.geeForce < 0.05 ? calm + 1 : 0;
            }
            LogWarpState("calm=" + (calm >= CalmFrames), TimeWarp.fetch);
        }

        private static void LogWarpState(string step, TimeWarp warp)
        {
            Vessel v = HighLogic.LoadedScene == GameScenes.FLIGHT ? FlightGlobals.ActiveVessel : null;
            ParsekLog.Info(LogTag, string.Format(CultureInfo.InvariantCulture,
                "WarpKeys_InGame: state step={0} rateIndex={1} mode={2} rate={3:0.##} ready={4} packed={5} gee={6:0.####} pressure={7:0.####} altitude={8:0}",
                step, warp.current_rate_index, TimeWarp.WarpMode, TimeWarp.CurrentRate, FlightGlobals.ready,
                v != null && v.packed, v != null ? v.geeForce : 0.0, v != null ? v.staticPressurekPa : 0.0,
                v != null ? v.altitude : 0.0));
        }

        private bool lastKeySeen;

        private static void AssertBlocked(string when)
        {
            InGameAssert.IsTrue(InputLockManager.IsLocked(ControlTypes.TIMEWARP)
                && InputLockManager.IsLocked(ControlTypes.STAGING), "the window's click block is not whole " + when);
        }

        /// <summary>One press of a real key; the block must be whole again in every frame of it.</summary>
        private IEnumerator Press(IntPtr hwnd, KeyCode key, bool mustBeSeen = true)
        {
            InGameAssert.IsTrue(TestCommandMenusKey.TryMapVirtualKey(key, out ushort vk), "no virtual key for " + key);
            uint scan = MenusKeyNative.ScanCodeFor(vk);
            InGameAssert.IsTrue(MenusKeyNative.PostKey(hwnd, vk, scan, keyUp: false), "the key was not posted: " + key);
            bool seen = false;
            int maxFrames = mustBeSeen ? MaxKeyFrames : 30;
            try
            {
                for (int i = 0; i < maxFrames && !seen; i++)
                {
                    yield return null;
                    seen = Input.GetKey(key) || Input.GetKeyDown(key);
                    AssertBlocked("while " + key + " goes down");
                }
            }
            finally
            {
                MenusKeyNative.PostKey(hwnd, vk, scan, keyUp: true);
            }
            lastKeySeen = seen;
            InGameAssert.IsTrue(seen || !mustBeSeen, "the game never read the posted key " + key);
            for (int i = 0; i < MaxKeyFrames && Input.GetKey(key); i++) yield return null;
            InGameAssert.IsFalse(Input.GetKey(key), "the posted key stayed down: " + key);
            yield return null;
            AssertBlocked("after " + key);
        }

        /// <summary>One IMGUI text field that keeps the keyboard on itself.</summary>
        private sealed class TextFieldProbe : MonoBehaviour
        {
            private string text = "warp";

            private void OnGUI()
            {
                GUI.SetNextControlName("ParsekWarpKeysProbeField");
                text = GUI.TextField(new Rect(400f, 650f, 120f, 22f), text);
                if (GUI.GetNameOfFocusedControl() != "ParsekWarpKeysProbeField")
                    GUI.FocusControl("ParsekWarpKeysProbeField");
            }
        }
    }
}
