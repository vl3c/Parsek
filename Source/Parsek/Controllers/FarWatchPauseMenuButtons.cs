using System;
using HarmonyLib;

namespace Parsek
{
    /// <summary>What a pending pause-menu button replay does this frame (<see cref="FarWatchPauseMenuButtons.DecideReplay"/>).</summary>
    internal enum PauseMenuReplayStep
    {
        None,
        Wait,
        Run,
        Drop,
        Cancel,
    }

    /// <summary>
    /// The stock pause-menu buttons the far watch acts on (design-far-watch.md 9.3): their
    /// localization keys, the label matching, the replay decision and the press of one button
    /// in a freshly drawn menu. Kept apart from the Harmony patch and the controller so neither
    /// depends on the other.
    /// </summary>
    internal static class FarWatchPauseMenuButtons
    {
        internal static readonly string[] LabelKeys =
        {
            "#autoLOC_360545", // Revert
            "#autoLOC_360553", // Load
            "#autoLOC_360569", // Save
            "#autoLOC_8004249", // Save (alternate label)
            "#autoLOC_360586", // Space Center
            "#autoLOC_360600", // Tracking Station
            "#autoLOC_360632", // Quit (opens stock's leave-scenario popup, which saves)
            "#autoLOC_360644", // Main Menu
        };

        internal static string[] ResolveLabels()
        {
            var labels = new string[LabelKeys.Length];
            for (int i = 0; i < LabelKeys.Length; i++)
            {
                string t;
                try { t = KSP.Localization.Localizer.Format(LabelKeys[i]); }
                catch (Exception) { t = null; }
                labels[i] = t;
            }
            return labels;
        }

        /// <summary>
        /// Draws the pause menu again (stock re-reads <c>ClearToSave</c> with the ship active) and
        /// presses the button at <paramref name="labelIndex"/> of <see cref="LabelKeys"/>
        /// through its own wrapped callback, which now runs stock's. False when the menu or the
        /// button cannot be found; the menu then stays open for the player.
        /// </summary>
        internal static bool TryRunStockButton(int labelIndex)
        {
            if (labelIndex < 0 || labelIndex >= LabelKeys.Length || !PauseMenu.exists)
                return false;
            if (!PauseMenu.isOpen)
                PauseMenu.Display();
            PauseMenu menu = Traverse.Create(typeof(PauseMenu)).Field("fetch").GetValue<PauseMenu>();
            PopupDialog dialog = menu != null
                ? Traverse.Create(menu).Field("dialog").GetValue<PopupDialog>() : null;
            DialogGUIBase[] options = dialog != null && dialog.dialogToDisplay != null
                ? dialog.dialogToDisplay.Options : null;
            if (options == null)
                return false;
            string[] labels = ResolveLabels();
            for (int i = 0; i < options.Length; i++)
            {
                DialogGUIButton button = FindButton(options[i], labels, labelIndex, 0);
                if (button == null)
                    continue;
                button.onOptionSelected?.Invoke();
                return true;
            }
            return false;
        }

        private static DialogGUIButton FindButton(DialogGUIBase node, string[] labels, int labelIndex, int depth)
        {
            if (node == null || depth > 8)
                return null;
            var button = node as DialogGUIButton;
            if (button != null && IndexOfLabel(button.OptionText, labels) == labelIndex)
                return button;
            if (node.children == null)
                return null;
            for (int k = 0; k < node.children.Count; k++)
            {
                DialogGUIButton found = FindButton(node.children[k], labels, labelIndex, depth + 1);
                if (found != null)
                    return found;
            }
            return null;
        }

        /// <summary>Pure: the index in <see cref="LabelKeys"/> of the first label the option text carries, else -1.</summary>
        internal static int IndexOfLabel(string optionText, string[] labels)
        {
            if (string.IsNullOrEmpty(optionText) || labels == null)
                return -1;
            for (int i = 0; i < labels.Length; i++)
            {
                string l = labels[i];
                if (!string.IsNullOrEmpty(l) && optionText.IndexOf(l, StringComparison.Ordinal) >= 0)
                    return i;
            }
            return -1;
        }

        /// <summary>Pure: the index is one of the two Save labels in <see cref="LabelKeys"/>.</summary>
        internal static bool IsSaveLabelIndex(int labelIndex)
        {
            return labelIndex == 2 || labelIndex == 3;
        }

        /// <summary>
        /// Pure: what a pending "end the far watch, then the pause-menu button" does this frame.
        /// The button runs once the far watch no longer holds the flight exits (Idle, or Aborted
        /// with no hand-back); a hand-back still running past the timeout drops it. The press
        /// closed the menu, so a menu open while the replay waits is the player's own reopen:
        /// their next press decides, and the old one is cancelled.
        /// </summary>
        internal static PauseMenuReplayStep DecideReplay(bool pending, bool farWatchHoldsExits,
            double elapsedSeconds, double timeoutSeconds, bool menuReopened = false)
        {
            if (!pending)
                return PauseMenuReplayStep.None;
            if (menuReopened)
                return PauseMenuReplayStep.Cancel;
            if (!farWatchHoldsExits)
                return PauseMenuReplayStep.Run;
            return elapsedSeconds > timeoutSeconds ? PauseMenuReplayStep.Drop : PauseMenuReplayStep.Wait;
        }

    }
}
