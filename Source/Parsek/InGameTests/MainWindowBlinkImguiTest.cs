using System;
using System.Collections;
using System.Globalization;
using System.Reflection;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The main Parsek window keeps its height in the frames where another window used the
    /// mouse wheel or a click (todo MAIN-WINDOW-BLINKS-WHILE-SCROLLING, lane ESC-1).
    ///
    /// <para>A real wheel turn needs the OS pointer, so the cell puts Unity's window into the
    /// state such an event leaves instead: fitted, and marked as moved with no window call after
    /// it. <c>GUILayoutUtility.Internal_MoveWindow</c>, the call the fit itself ends in, sets
    /// that mark when it changes the rect, so moving the window one unit away and back does it.
    /// A probe window that hands over height zero on every pass, as the main window used to, is
    /// drawn beside it and must lose its height: without that the cell would prove nothing.</para>
    /// </summary>
    public sealed class MainWindowBlinkImguiTest
    {
        private const string LogTag = "TestRunner";
        private const int ArmedFrames = 10;

        [InGameTest(Category = "MainWindow",
            Description = "The main window keeps its height in a frame where another window used the mouse wheel or a click")]
        public IEnumerator MainWindow_KeepsItsHeight_WhenAnotherWindowUsedTheEvent()
        {
            ParsekFlight flight = ParsekFlight.Instance;
            ParsekKSC ksc = flight == null ? UnityEngine.Object.FindObjectOfType<ParsekKSC>() : null;
            if (flight == null && ksc == null)
            {
                InGameAssert.Skip("no Parsek main window host in this scene");
                yield break;
            }
            MethodInfo move = typeof(GUILayoutUtility).GetMethod("Internal_MoveWindow",
                BindingFlags.NonPublic | BindingFlags.Static, null,
                new[] { typeof(int), typeof(Rect) }, null);
            InGameAssert.IsNotNull(move, "GUILayoutUtility.Internal_MoveWindow(int, Rect) not found");

            Func<Rect> mainRect = () =>
                flight != null ? flight.MainWindowRectForTesting : ksc.MainWindowRectForTesting;
            int mainId = flight != null ? flight.MainWindowIdForTesting : ksc.MainWindowIdForTesting;
            bool originalShowUi = flight != null ? flight.ShowUIForTesting : ksc.ShowUIForTesting;
            var go = new GameObject("ParsekMainWindowBlinkProbe");
            UnityEngine.Object.DontDestroyOnLoad(go);
            BlinkProbe probe = go.AddComponent<BlinkProbe>();
            try
            {
                SetShowUi(flight, ksc, true);
                for (int i = 0; i < 240 && (probe.Repaints < 3 || mainRect().height < 50f); i++)
                    yield return null;
                if (probe.Repaints == 0)
                {
                    InGameAssert.Skip("no IMGUI repaint in this context; nothing can be measured");
                    yield break;
                }

                float mainHeight = mainRect().height;
                float probeHeight = probe.Drawn.height;
                InGameAssert.IsTrue(mainHeight >= 50f, "the main window never drew at its height: "
                    + mainHeight.ToString("0.#", CultureInfo.InvariantCulture));
                InGameAssert.IsTrue(probeHeight >= 50f, "the probe window never drew at its height: "
                    + probeHeight.ToString("0.#", CultureInfo.InvariantCulture));

                int mainLost = 0;
                int probeLost = 0;
                float mainLowest = mainHeight;
                for (int i = 0; i < ArmedFrames; i++)
                {
                    LeaveMarkedAsMoved(move, mainId, mainRect());
                    LeaveMarkedAsMoved(move, BlinkProbe.WindowId, probe.Drawn);
                    yield return null;
                    float h = mainRect().height;
                    if (h < mainLowest) mainLowest = h;
                    if (h < mainHeight - 1f) mainLost++;
                    if (probe.Drawn.height < probeHeight - 1f) probeLost++;
                    // A frame of its own, so each round starts from the fitted window.
                    yield return null;
                }

                ParsekLog.Info(LogTag, string.Format(CultureInfo.InvariantCulture,
                    "MainWindowBlink_InGame: rounds={0} mainHeight={1:0.#} mainLowest={2:0.#} mainLost={3} probeHeight={4:0.#} probeLost={5}",
                    ArmedFrames, mainHeight, mainLowest, mainLost, probeHeight, probeLost));
                InGameAssert.IsTrue(probeLost > 0,
                    "the probe that hands over height zero on every pass kept its height, so the state after a used event was not reached and this cell proves nothing");
                InGameAssert.AreEqual(0, mainLost,
                    "the main window was drawn without its height after an event another window used; it blinks while the player scrolls");
                ParsekLog.Info(LogTag, "MainWindowBlink_InGame: PASS the main window kept its height");
            }
            finally
            {
                UnityEngine.Object.Destroy(go);
                SetShowUi(flight, ksc, originalShowUi);
            }
        }

        private static void SetShowUi(ParsekFlight flight, ParsekKSC ksc, bool show)
        {
            if (flight != null) flight.ShowUIForTesting = show;
            else if (ksc != null) ksc.ShowUIForTesting = show;
        }

        private static void LeaveMarkedAsMoved(MethodInfo move, int windowId, Rect rect)
        {
            var away = new Rect(rect.x, rect.y, rect.width, rect.height + 1f);
            move.Invoke(null, new object[] { windowId, away });
            move.Invoke(null, new object[] { windowId, rect });
        }

        private sealed class BlinkProbe : MonoBehaviour
        {
            internal const int WindowId = 0x5A1E5CB;

            internal int Repaints;
            // What the window call returned at the last Repaint: the rect it was painted at.
            internal Rect Drawn;
            private Rect stored = new Rect(300f, 100f, 200f, 0f);

            private void OnGUI()
            {
                stored.height = 0f;
                stored = GUILayout.Window(WindowId, stored, DrawProbe, "Parsek blink probe",
                    GUI.skin.window, GUILayout.Width(200f));
                if (Event.current.type == EventType.Repaint)
                {
                    Drawn = stored;
                    Repaints++;
                }
            }

            private void DrawProbe(int id)
            {
                GUILayout.Label("Parsek blink probe");
                GUILayout.Space(80f);
            }
        }
    }
}
