using System;
using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The live half of the Esc key for Parsek windows (rules and the pure decision:
    /// <see cref="ParsekEscapeClose"/>). Parsek acts on the key's PRESS; stock acts on its
    /// RELEASE (<c>PauseMenu.Update</c> in flight, <c>UISpaceCenter.Update</c> at the Space
    /// Center, both reading <c>GetKeyUp</c>), so a press Parsek used arms a latch that keeps
    /// the matching release from stock (<c>StockEscapeSwallowPatches</c>) and clears the
    /// first frame the key is up again.
    ///
    /// <para><see cref="ProcessFrame"/> runs once per frame from the prefix on the stock
    /// Esc reader itself, which runs every frame in the two scenes that host Parsek windows
    /// (<c>PauseMenu</c> in flight, <c>UISpaceCenter</c> at the Space Center). So the key is
    /// read in Update, before the frame's OnGUI draws the windows, always ahead of stock's
    /// own read, a press and release in one frame included. The scene hosts do not call
    /// it: a host call would put this class in a reference cycle with ParsekUI and the
    /// hosts (the architecture knot gate).</para>
    /// </summary>
    internal static class ParsekEscapeRouter
    {
        private const string Tag = ParsekEscapeClose.Tag;

        private static int lastProcessedFrame = -1;
        private static bool swallowStockEscapeUntilRelease;

        /// <summary>Whether a press Parsek used is still keeping its release from stock.</summary>
        internal static bool SwallowingStockEscape => swallowStockEscapeUntilRelease;

        /// <summary>Reads the key once per frame and handles a press. Cheap when idle.</summary>
        internal static void ProcessFrame()
        {
            int frame = Time.frameCount;
            if (frame == lastProcessedFrame)
                return;
            lastProcessedFrame = frame;

            bool down = Input.GetKeyDown(KeyCode.Escape);
            if (ShouldReleaseLatch(swallowStockEscapeUntilRelease, down,
                    Input.GetKey(KeyCode.Escape), Input.GetKeyUp(KeyCode.Escape)))
            {
                swallowStockEscapeUntilRelease = false;
                ParsekLog.Verbose(Tag, "Esc released: stock gets the key again");
            }
            if (!down)
                return;

            EscapeCloseDecision decision = HandlePress("key", frame);
            if (decision.Consumed)
                swallowStockEscapeUntilRelease = true;
        }

        /// <summary>
        /// Called from the stock Esc readers' prefixes: true when this frame's release
        /// belongs to a press Parsek used, so stock must skip its Update this frame.
        /// </summary>
        internal static bool ShouldSwallowStockEscape(string site)
        {
            ProcessFrame();
            if (!ShouldSwallow(swallowStockEscapeUntilRelease, Input.GetKeyUp(KeyCode.Escape)))
                return false;
            ParsekLog.Info(Tag, "Esc release kept from stock: site=" + (site ?? "unknown"));
            return true;
        }

        /// <summary>Pure: stock skips this frame only on the release of a press Parsek used.</summary>
        internal static bool ShouldSwallow(bool latched, bool keyUpThisFrame)
            => latched && keyUpThisFrame;

        /// <summary>
        /// Pure: the latch clears on the first frame the key is fully up (not pressed, not
        /// held, not released this frame), so the release frame itself is still swallowed
        /// and the next press starts clean.
        /// </summary>
        internal static bool ShouldReleaseLatch(bool latched, bool down, bool held, bool up)
            => latched && !down && !held && !up;

        /// <summary>
        /// One Esc press: decide over the Parsek windows open now and apply the outcome.
        /// The in-game test drives this directly (a real key cannot be injected).
        /// </summary>
        internal static EscapeCloseDecision HandlePress(string source, int frame)
        {
            ParsekUI ui = ParsekUI.ActiveInstance;
            List<EscClosableWindow> table = ui != null
                ? ui.BuildEscClosableWindows(null)
                : new List<EscClosableWindow>();
            var openRows = new List<EscClosableWindow>();
            List<EscapeCloseCandidate> open = ParsekEscapeClose.CollectOpen(table, frame, openRows);

            bool pauseMenuOpen = PauseMenuGate.IsPauseMenuOpen();
            bool stockDialogOpen = IsStockDialogOpen();
            int keyboardControl = GUIUtility.keyboardControl;
            // A field drawn with the keyboard, never the bare keyboardControl: that keeps
            // the id of a field no longer drawn (ImguiTextFieldFocus).
            bool textFieldFocused = open.Count > 0
                && ImguiTextFieldFocus.IsFocused(keyboardControl, frame);
            EscapeCloseDecision decision = ParsekEscapeClose.Decide(
                pauseMenuOpen, stockDialogOpen, textFieldFocused, open);
            string openList = ParsekEscapeClose.FormatOpenList(open);

            switch (decision.Outcome)
            {
                case EscapeCloseOutcome.None:
                    ParsekLog.Verbose(Tag, $"Esc left to stock: source={source} reason={decision.Reason} " +
                        $"open={openList} kbd={keyboardControl}");
                    break;
                case EscapeCloseOutcome.LeaveTextField:
                    GUIUtility.keyboardControl = 0;
                    ParsekLog.Info(Tag, $"Esc left a text field: source={source} open={openList} kbd={keyboardControl}");
                    break;
                case EscapeCloseOutcome.CloseWindow:
                case EscapeCloseOutcome.CloseAll:
                {
                    EscClosableWindow target = openRows[decision.Target];
                    ParsekLog.Info(Tag, $"Esc closed window={target.Name} " +
                        $"all={(decision.Outcome == EscapeCloseOutcome.CloseAll ? "true" : "false")} " +
                        $"source={source} reason={decision.Reason} open={openList} kbd={keyboardControl}");
                    try
                    {
                        target.Close();
                    }
                    catch (Exception ex)
                    {
                        ParsekLog.Warn(Tag, $"Esc close threw for window={target.Name}: " +
                            $"{ex.GetType().Name}: {ex.Message}");
                    }
                    break;
                }
            }
            return decision;
        }

        private static bool IsStockDialogOpen()
        {
            try
            {
                return PopupDialog.CheckForOpenDialogs();
            }
            catch (Exception ex)
            {
                ParsekLog.VerboseRateLimited(Tag, "dialog-probe-failure",
                    "PopupDialog probe failed: " + ex.GetType().Name + ": " + ex.Message, 5.0);
                return false;
            }
        }
    }
}
