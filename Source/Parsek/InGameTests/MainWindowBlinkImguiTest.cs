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
    ///
    /// <para><b>Internal_MoveWindow runs only inside OnGUI, after a window call of the same
    /// pass.</b> It reads the GUI state's window list without a null check, and Unity sets that
    /// list only while it runs OnGUI, so a call from a coroutine crashes the game
    /// (UnityPlayer.dll of KSP 1.12.5; flight 2026-12-27_1405). So the probe's OnGUI does every
    /// move and every reading, and the coroutine only waits.</para>
    /// </summary>
    public sealed class MainWindowBlinkImguiTest
    {
        private const string LogTag = "TestRunner";
        private const int WantedRounds = 10;
        private const int MaxFrames = 600;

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

            bool originalShowUi = flight != null ? flight.ShowUIForTesting : ksc.ShowUIForTesting;
            var go = new GameObject("ParsekMainWindowBlinkProbe");
            UnityEngine.Object.DontDestroyOnLoad(go);
            BlinkProbe probe = go.AddComponent<BlinkProbe>();
            probe.Move = move;
            probe.MainId = flight != null ? flight.MainWindowIdForTesting : ksc.MainWindowIdForTesting;
            probe.MainRect = () =>
                flight != null ? flight.MainWindowRectForTesting : ksc.MainWindowRectForTesting;
            try
            {
                SetShowUi(flight, ksc, true);
                for (int i = 0; i < MaxFrames && probe.Rounds < WantedRounds; i++)
                    yield return null;
                if (probe.Repaints == 0)
                {
                    InGameAssert.Skip("no IMGUI repaint in this context; nothing can be measured");
                    yield break;
                }

                ParsekLog.Info(LogTag, string.Format(CultureInfo.InvariantCulture,
                    "MainWindowBlink_InGame: rounds={0} mainHeight={1:0.#} mainLowest={2:0.#} mainLost={3} mainReached={4} mainControl={5} probeHeight={6:0.#} probeLost={7}",
                    probe.Rounds, probe.MainHeight, probe.MainLowest, probe.MainLost, probe.MainReached,
                    probe.MainControl, probe.ProbeHeight, probe.ProbeLost));
                InGameAssert.AreEqual(WantedRounds, probe.Rounds,
                    "the windows never drew enough quiet frames to measure");
                InGameAssert.AreEqual(WantedRounds, probe.MainControl,
                    "the main window's Layout pass did not start from height zero in an ordinary frame, so the probe does not read it after its own draw and this cell proves nothing");
                InGameAssert.AreEqual(WantedRounds, probe.MainReached,
                    "the main window did not reach the state after a used event, so this cell proves nothing");
                InGameAssert.AreEqual(WantedRounds, probe.ProbeLost,
                    "the probe that hands over height zero on every pass kept its height, so the state after a used event was not reached and this cell proves nothing");
                InGameAssert.AreEqual(0, probe.MainLost,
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

        /// <summary>
        /// Draws the probe window and runs the rounds. A round is two quiet frames (one Layout
        /// pass, then the Repaint): an ordinary one, then one that starts with both windows
        /// marked as moved. A frame with an input event in it does not count and is repeated.
        /// </summary>
        private sealed class BlinkProbe : MonoBehaviour
        {
            private const int WindowId = 0x5A1E5CB;
            // Frames for the draw order that GUI.depth asks for to take hold.
            private const int WarmUpRepaints = 5;

            internal MethodInfo Move;
            internal int MainId;
            internal Func<Rect> MainRect;

            internal int Repaints;
            internal int Rounds;
            internal int MainControl;
            internal int MainReached;
            internal int MainLost;
            internal int ProbeLost;
            internal float MainHeight;
            internal float MainLowest;
            internal float ProbeHeight;

            private Rect stored = new Rect(300f, 100f, 200f, 0f);
            private bool marked;
            private bool controlDone;
            private int layouts;
            private int otherPasses;
            private float mainAtLayout;

            private void OnGUI()
            {
                // Behind every other script of the scene, so each pass reads the main window
                // after its own call; MainControl proves it did.
                GUI.depth = -10000;
                stored.height = 0f;
                stored = GUILayout.Window(WindowId, stored, DrawProbe, "Parsek blink probe",
                    GUI.skin.window, GUILayout.Width(200f));

                EventType type = Event.current.type;
                if (type == EventType.Layout)
                {
                    layouts++;
                    mainAtLayout = MainRect().height;
                }
                else if (type == EventType.Repaint)
                {
                    Repaints++;
                    AfterRepaint(layouts == 1 && otherPasses == 0);
                    layouts = 0;
                    otherPasses = 0;
                }
                else
                {
                    otherPasses++;
                }
            }

            private void AfterRepaint(bool quiet)
            {
                Rect main = MainRect();
                if (marked)
                {
                    marked = false;
                    if (!quiet) return;
                    controlDone = false;
                    Rounds++;
                    if (mainAtLayout > MainHeight - 1f) MainReached++;
                    if (main.height < MainLowest) MainLowest = main.height;
                    if (main.height < MainHeight - 1f) MainLost++;
                    if (stored.height < ProbeHeight - 1f) ProbeLost++;
                    return;
                }
                if (Repaints <= WarmUpRepaints || Rounds >= WantedRounds || !quiet || main.height < 50f || stored.height < 50f)
                    return;
                if (!controlDone)
                {
                    controlDone = true;
                    if (mainAtLayout < 1f) MainControl++;
                }
                MainHeight = main.height;
                if (Rounds == 0) MainLowest = main.height;
                ProbeHeight = stored.height;
                LeaveMarkedAsMoved(MainId, main);
                LeaveMarkedAsMoved(WindowId, stored);
                marked = true;
            }

            private void LeaveMarkedAsMoved(int windowId, Rect rect)
            {
                var away = new Rect(rect.x, rect.y, rect.width, rect.height + 1f);
                Move.Invoke(null, new object[] { windowId, away });
                Move.Invoke(null, new object[] { windowId, rect });
            }

            private void DrawProbe(int id)
            {
                GUILayout.Label("Parsek blink probe");
                GUILayout.Space(80f);
            }
        }
    }
}
