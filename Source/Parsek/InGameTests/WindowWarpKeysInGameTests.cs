using System;
using System.Collections;
using Parsek.TestCommands;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Stock's time warp keys while a Parsek window's click block holds the controls (lanes
    /// KEY-4 and KEY-5). The block is the one a window under the pointer sets (its lock id and its mask);
    /// the test sets it itself, so the lane needs neither the mouse nor the focus. The keys are
    /// real: posted to KSP's own window, read by Unity's input and by stock's
    /// <c>TimeWarp.Update</c>. The pointer itself is lane KEY-3's.
    /// </summary>
    public sealed class WindowWarpKeysInGameTests
    {
        private const string LogTag = "TestRunner";
        private const int MaxKeyFrames = 180;
        private const int ProbeWindowId = 730117;
        private const string OtherLockId = "WarpKeysProbeOtherLock";

        [InGameTest(Category = "WarpKeys",
            Description = "With a Parsek window's click block on, the warp keys step and stop the warp while the warp gauge's buttons stay blocked; a text field or another lock keeps the keys; at the Space Center the clock keeps running")]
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

            string scene = HighLogic.LoadedScene.ToString();
            string windowLock = ParsekUiScale.ScaledLockId(ProbeWindowId);
            GameObject fieldGo = null;
            try
            {
                // Stock's own holds after a load (physics, a scene start) end first.
                for (int i = 0; i < 600 && InputLockManager.IsLocked(ControlTypes.TIMEWARP); i++) yield return null;
                InGameAssert.IsTrue(InputLockManager.IsUnlocked(ControlTypes.TIMEWARP),
                    "something else locks the warp: " + InputLockManager.PrintLockStack());
                InGameAssert.AreEqual(0, warp.current_rate_index, "the scene must start at 1x");

                var gauge = UnityEngine.Object.FindObjectOfType<KSP.UI.UITimeWarpController>();
                InGameAssert.IsNotNull(gauge, "no stock warp gauge in this scene");

                InputLockManager.SetControlLock(ControlTypes.ALLBUTCAMERAS, windowLock);
                AssertBlocked("after the block is set");

                // 1. The Space Center clock.
                if (HighLogic.LoadedScene == GameScenes.SPACECENTER)
                {
                    InGameAssert.IsFalse(Planetarium.fetch.pause, "a Parsek window stopped the Space Center clock");
                    double before = Planetarium.GetUniversalTime();
                    yield return new WaitForSecondsRealtime(1f);
                    InGameAssert.IsTrue(Planetarium.GetUniversalTime() > before, "the Space Center clock did not move");

                    InputLockManager.SetControlLock(ControlTypes.ALLBUTCAMERAS, OtherLockId);
                    InGameAssert.IsTrue(Planetarium.fetch.pause, "another holder's full lock must still stop the clock");
                    InputLockManager.RemoveControlLock(OtherLockId);
                    InGameAssert.IsFalse(Planetarium.fetch.pause, "the clock stayed stopped after the other lock left");
                }

                // 2. A click on the gauge behind the window presses nothing.
                gauge.ClickTimewarp1();
                InGameAssert.AreEqual(0, warp.current_rate_index, "the warp gauge answered under a window's click block");

                // 3. The keys.
                yield return Press(hwnd, KeyCode.Period);
                InGameAssert.AreEqual(1, warp.current_rate_index, "'.' must step the warp up");
                AssertBlocked("after '.'");
                yield return Press(hwnd, KeyCode.Comma);
                InGameAssert.AreEqual(0, warp.current_rate_index, "',' must step the warp down");
                yield return Press(hwnd, KeyCode.Period);
                InGameAssert.AreEqual(1, warp.current_rate_index, "'.' must step the warp up again");
                yield return Press(hwnd, KeyCode.Slash);
                InGameAssert.AreEqual(0, warp.current_rate_index, "'/' must stop the warp");
                AssertBlocked("after '/'");
                ParsekLog.Info(LogTag, "WarpKeys_InGame: keys done scene=" + scene);

                // 4. A text field with the keyboard keeps the key.
                fieldGo = new GameObject("ParsekWarpKeysTextFieldProbe");
                fieldGo.AddComponent<TextFieldProbe>();
                for (int i = 0; i < 4; i++) yield return null;
                InGameAssert.IsTrue(ImguiTextFieldFocus.IsFocused(GUIUtility.keyboardControl, Time.frameCount),
                    "the probe text field did not take the keyboard");
                yield return Press(hwnd, KeyCode.Period);
                InGameAssert.AreEqual(0, warp.current_rate_index, "a key typed into a text field changed the warp");
                UnityEngine.Object.Destroy(fieldGo);
                fieldGo = null;
                GUIUtility.keyboardControl = 0;
                for (int i = 0; i < ImguiTextFieldFocus.MaxFrameAge + 2; i++) yield return null;

                // 5. Another holder of the warp control keeps the keys blocked.
                InputLockManager.SetControlLock(ControlTypes.TIMEWARP, OtherLockId);
                yield return Press(hwnd, KeyCode.Period);
                InGameAssert.AreEqual(0, warp.current_rate_index, "a key went through another holder's warp lock");
                InputLockManager.RemoveControlLock(OtherLockId);

                // 6. The control: without the block the same gauge click does step the warp.
                InputLockManager.RemoveControlLock(windowLock);
                gauge.ClickTimewarp1();
                InGameAssert.AreEqual(1, warp.current_rate_index, "the gauge click does nothing even unblocked");

                ParsekLog.Info(LogTag, "WarpKeys_InGame: PASS keys, gauge, text field, other lock scene=" + scene);
            }
            finally
            {
                if (fieldGo != null)
                {
                    UnityEngine.Object.Destroy(fieldGo);
                    GUIUtility.keyboardControl = 0;
                }
                InputLockManager.RemoveControlLock(OtherLockId);
                InputLockManager.RemoveControlLock(windowLock);
                TimeWarp.SetRate(0, instant: true, postScreenMessage: false);
            }
        }

        private static void AssertBlocked(string when)
        {
            InGameAssert.IsTrue(InputLockManager.IsLocked(ControlTypes.TIMEWARP)
                && InputLockManager.IsLocked(ControlTypes.STAGING), "the window's click block is not whole " + when);
        }

        /// <summary>One press of a real key; the block must be whole again in every frame of it.</summary>
        private static IEnumerator Press(IntPtr hwnd, KeyCode key)
        {
            InGameAssert.IsTrue(TestCommandMenusKey.TryMapVirtualKey(key, out ushort vk), "no virtual key for " + key);
            uint scan = MenusKeyNative.ScanCodeFor(vk);
            InGameAssert.IsTrue(MenusKeyNative.PostKey(hwnd, vk, scan, keyUp: false), "the key was not posted: " + key);
            bool seen = false;
            try
            {
                for (int i = 0; i < MaxKeyFrames && !seen; i++)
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
            InGameAssert.IsTrue(seen, "the game never read the posted key " + key);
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
