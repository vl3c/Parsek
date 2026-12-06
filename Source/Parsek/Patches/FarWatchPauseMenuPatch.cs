using System;
using HarmonyLib;

namespace Parsek
{
    /// <summary>What a blocked-list pause-menu button does now (read live at draw and at click).</summary>
    internal enum PauseMenuButtonAction
    {
        /// <summary>Stock's own button, enabled as stock enables it.</summary>
        Stock,
        /// <summary>Greyed: "Stop watching first ([ or ])" (Save while a far watch holds the flight exits).</summary>
        BlockedByFarWatch,
        /// <summary>
        /// Enabled, and the click ends the far watch first (the camera goes back to the ship),
        /// then runs stock's own button from a freshly drawn pause menu.
        /// </summary>
        EndFarWatchThenStock,
        /// <summary>Greyed: "Not available while rewatching" (Revert, Save, Load in a rewatch).</summary>
        BlockedByRewatch,
        /// <summary>Enabled, and the click leaves the rewatch instead of stock's save-and-exit.</summary>
        LeaveRewatch,
    }

    /// <summary>
    /// The pause menu during a far watch (design-far-watch.md 9.3, owner request 2026-12-03):
    /// Save is greyed through stock's own interactable condition, with stock's own
    /// <c>tooltipText</c> carrying "Stop watching first ([ or ])". Load, Revert, Space Center,
    /// Tracking Station, Quit and Main Menu stay enabled: the click closes the menu and ends the
    /// far watch (the camera goes back to the ship, the drone is gone), then the menu is drawn
    /// again and stock's own button runs, so stock's save-and-exit never writes the drone. The
    /// condition reads the far watch live, so Save comes back the moment the watch ends, and in
    /// Aborted with no hand-back (7.6), where a scene exit is the only way out.
    /// During a Mission Rewatch's visit (design-mission-rewatch.md 6.1, step 3) Space Center,
    /// Tracking Station, Main Menu (and a scenario's Quit) stay enabled and their click leaves
    /// the rewatch the way [ or ] does (the countdown, a second press skips it), never stock's
    /// save-and-exit; Revert, Save and Load stay greyed. After a failed restore Main Menu and
    /// Quit are stock's own again (11.14).
    /// </summary>
    [HarmonyPatch(typeof(PauseMenu), "draw")]
    internal static class FarWatchPauseMenuPatch
    {
        internal static readonly string[] BlockedLabelKeys = FarWatchPauseMenuButtons.LabelKeys;

        static void Postfix(DialogGUIBase[] __result)
        {
            if (ParsekGameModeGate.CheckInert("FarWatchPauseMenuPatch.Postfix")) return; // S9 game-mode gate
            if (__result == null || HighLogic.LoadedScene != GameScenes.FLIGHT)
                return;
            try
            {
                string[] labels = FarWatchPauseMenuButtons.ResolveLabels();
                int wrapped = 0;
                for (int i = 0; i < __result.Length; i++)
                    wrapped += Wrap(__result[i], labels, 0);
                ParsekLog.Verbose("FarWatch", "pause menu buttons wrapped for the far-watch block count="
                    + wrapped.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("FarWatch", "pause menu wrap threw " + ex.GetType().Name);
            }
        }

        private static int Wrap(DialogGUIBase node, string[] labels, int depth)
        {
            if (node == null || depth > 8)
                return 0;
            int n = 0;
            var button = node as DialogGUIButton;
            if (button != null && IsBlockedLabel(button.OptionText, labels))
            {
                Func<bool> original = button.OptionInteractableCondition;
                Callback originalSelected = button.onOptionSelected;
                string originalTip = button.tooltipText;
                DialogGUIButton b = button;
                string optionText = button.OptionText;
                bool menuExit = IsMainMenuExitLabel(optionText, labels);
                bool rewatchExit = IsRewatchExitLabel(optionText, labels);
                int labelIndex = FarWatchPauseMenuButtons.IndexOfLabel(optionText, labels);
                bool saveButton = FarWatchPauseMenuButtons.IsSaveLabelIndex(labelIndex);
                button.OptionInteractableCondition = () =>
                {
                    PauseMenuButtonAction action = ReadAction(menuExit, rewatchExit, saveButton);
                    b.tooltipText = TooltipFor(action, menuExit, originalTip);
                    if (action == PauseMenuButtonAction.LeaveRewatch)
                        return true;
                    return (action == PauseMenuButtonAction.Stock
                            || action == PauseMenuButtonAction.EndFarWatchThenStock)
                        && (original == null || original());
                };
                button.onOptionSelected = () =>
                {
                    PauseMenuButtonAction action = ReadAction(menuExit, rewatchExit, saveButton);
                    if (action == PauseMenuButtonAction.LeaveRewatch)
                    {
                        ShowLeaveRewatchConfirmation(optionText, menuExit);
                        return;
                    }
                    if (action == PauseMenuButtonAction.EndFarWatchThenStock)
                    {
                        EndFarWatchFromPauseMenu(optionText, labelIndex);
                        return;
                    }
                    if (action != PauseMenuButtonAction.Stock)
                    {
                        ParsekLog.Verbose("FarWatch", "pause menu press refused button=" + optionText + " action=" + action);
                        return;
                    }
                    originalSelected?.Invoke();
                };
                n++;
            }
            if (node.children != null)
            {
                for (int k = 0; k < node.children.Count; k++)
                    n += Wrap(node.children[k], labels, depth + 1);
            }
            return n;
        }

        private static PauseMenuButtonAction ReadAction(bool menuExit, bool rewatchExit, bool saveButton)
        {
            return DecideButton(menuExit, rewatchExit, RewatchHooks.CallMainMenuExitOpen(),
                RewatchHooks.CallIsInVisitFlight(), RewatchHooks.CallIsRunning(), FarWatchHoldsTheFlightExits(),
                saveButton);
        }

        /// <summary>
        /// The click of a pause-menu button that ends the far watch first: the menu closes (a
        /// paused game would hold the hand-back), the far watch takes the end request, and once
        /// the hand-back no longer holds the flight exits the controller draws the menu again and
        /// runs the same button (<c>FarWatchPauseMenuButtons.TryRunStockButton</c>).
        /// </summary>
        private static void EndFarWatchFromPauseMenu(string optionText, int labelIndex)
        {
            ParsekFlight f = ParsekFlight.Instance;
            FarWatchController farWatch = f != null ? f.FarWatch : null;
            if (farWatch == null)
            {
                ParsekLog.Warn("FarWatch", "pause menu button=" + (optionText ?? "(none)")
                    + " asked to end the far watch but no controller is present");
                return;
            }
            try
            {
                if (PauseMenu.exists && PauseMenu.isOpen)
                    PauseMenu.Close();
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("FarWatch", "pause menu close threw " + ex.GetType().Name);
            }
            farWatch.EndFromPauseMenu(labelIndex, optionText);
        }

        /// <summary>The leave hover on an exit kept open in a rewatch, the block hovers, else stock's own.</summary>
        internal static string TooltipFor(PauseMenuButtonAction action, bool menuExit, string originalTip)
        {
            switch (action)
            {
                case PauseMenuButtonAction.BlockedByFarWatch:
                    return FarWatchShipSafety.StopWatchingFirstHoverText;
                case PauseMenuButtonAction.BlockedByRewatch:
                    return RewatchHooks.NotWhileRewatchingText;
                case PauseMenuButtonAction.LeaveRewatch:
                    return menuExit ? LeaveRewatchToMainMenuHoverText : LeaveRewatchToSpaceCenterHoverText;
                default:
                    return originalTip;
            }
        }

        internal const string LeaveRewatchToSpaceCenterHoverText =
            "Leaves the rewatch: your save is put back, then the Space Center";
        internal const string LeaveRewatchToMainMenuHoverText =
            "Leaves the rewatch: your save is put back, then the main menu";

        internal const string LeaveRewatchConfirmDialogName = "ParsekRewatchLeaveConfirm";
        internal const string LeaveRewatchConfirmTitle = "Confirm: Leave Rewatch";
        internal const string LeaveRewatchConfirmButton = "Leave";
        internal const string LeaveRewatchConfirmCancelButton = "Cancel";

        /// <summary>Pure: the leave confirmation's body for the exit pressed.</summary>
        internal static string BuildLeaveRewatchConfirmMessage(bool menuExit)
        {
            return "Leave the rewatch?\n\nYour save is put back as it was, then "
                + (menuExit ? "the main menu" : "the Space Center") + " loads.";
        }

        /// <summary>
        /// An exit kept open in a rewatch asks first (owner request 2026-12-03: "buttons that
        /// change scene should exit Rewatch and require confirmation"): Leave runs
        /// <see cref="LeaveRewatchFromPauseMenu"/>, Cancel leaves the pause menu standing.
        /// </summary>
        private static void ShowLeaveRewatchConfirmation(string optionText, bool menuExit)
        {
            string button = optionText ?? "(none)";
            ParsekLog.Info(RewatchDecisions.Tag, "Pause menu button=" + button
                + " asks to leave the rewatch: confirm dialog shown");
            PopupDialog.SpawnPopupDialog(
                new UnityEngine.Vector2(0.5f, 0.5f), new UnityEngine.Vector2(0.5f, 0.5f),
                new MultiOptionDialog(
                    LeaveRewatchConfirmDialogName,
                    BuildLeaveRewatchConfirmMessage(menuExit),
                    LeaveRewatchConfirmTitle,
                    HighLogic.UISkin,
                    new DialogGUIButton(LeaveRewatchConfirmButton, () =>
                    {
                        // The state can change while the dialog stands: read the action again.
                        if (!RewatchHooks.CallIsInVisitFlight())
                        {
                            ParsekLog.Info(RewatchDecisions.Tag, "Pause menu button=" + button
                                + " leave confirmed but the rewatch visit is over: nothing to leave");
                            return;
                        }
                        LeaveRewatchFromPauseMenu(optionText, menuExit);
                    }),
                    new DialogGUIButton(LeaveRewatchConfirmCancelButton, () =>
                        ParsekLog.Info(RewatchDecisions.Tag, "Pause menu button=" + button
                            + " leave cancelled: the rewatch goes on"))),
                false, HighLogic.UISkin);
        }

        /// <summary>
        /// The click of an exit kept open in a rewatch: the pause menu closes (so the countdown
        /// runs; a paused game holds it) and the session takes the end request, the main menu
        /// as the destination for Main Menu / Quit, the Space Center for the rest. Stock's
        /// save-and-exit never runs, so nothing writes the rewound game here.
        /// </summary>
        private static void LeaveRewatchFromPauseMenu(string optionText, bool menuExit)
        {
            ParsekLog.Info(RewatchDecisions.Tag, "Pause menu button=" + (optionText ?? "(none)")
                + " leaves the rewatch dest=" + (menuExit ? "MAINMENU" : "SPACECENTER")
                + ": the pause menu closes, stock's save-and-exit does not run");
            try
            {
                if (PauseMenu.exists && PauseMenu.isOpen)
                    PauseMenu.Close();
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(RewatchDecisions.Tag, "pause menu close threw " + ex.GetType().Name);
            }
            RewatchHooks.CallRequestPauseMenuExit(menuExit);
        }

        /// <summary>
        /// Pure: what a blocked-list button does. After a failed rewatch restore Main Menu and
        /// Quit are stock's (11.14: the main menu loads no save, quitting there is the way out).
        /// In the rewatch's visit the four exits leave the rewatch (step 3). Anything else in a
        /// rewatch is greyed (Revert, Save, Load; and the exits outside the visit, where the
        /// scene-load gate would refuse them). Outside a rewatch the far watch's block applies.
        /// </summary>
        internal static PauseMenuButtonAction DecideButton(bool isMainMenuExit, bool isRewatchExit,
            bool rewatchMainMenuOpen, bool rewatchInVisit, bool rewatchRunning, bool farWatchHoldsExits,
            bool isSave = false)
        {
            if (isMainMenuExit && rewatchMainMenuOpen)
                return PauseMenuButtonAction.Stock;
            if (rewatchInVisit && isRewatchExit)
                return PauseMenuButtonAction.LeaveRewatch;
            if (rewatchRunning)
                return PauseMenuButtonAction.BlockedByRewatch;
            if (!ExitStaysBlocked(farWatchHoldsExits, isMainMenuExit, rewatchMainMenuOpen))
                return PauseMenuButtonAction.Stock;
            return isSave ? PauseMenuButtonAction.BlockedByFarWatch : PauseMenuButtonAction.EndFarWatchThenStock;
        }

        /// <summary>Pure: the label is Space Center, Tracking Station, Quit or Main Menu (the last four blocked keys).</summary>
        internal static bool IsRewatchExitLabel(string optionText, string[] labels)
        {
            if (labels == null || labels.Length < 4)
                return false;
            int n = labels.Length;
            return IsBlockedLabel(optionText, new[] { labels[n - 4], labels[n - 3], labels[n - 2], labels[n - 1] });
        }

        /// <summary>Pure: a pause-menu label is one of the blocked ones (stock may wrap it in a color tag).</summary>
        internal static bool IsBlockedLabel(string optionText, string[] labels)
        {
            if (string.IsNullOrEmpty(optionText) || labels == null)
                return false;
            for (int i = 0; i < labels.Length; i++)
            {
                string l = labels[i];
                if (!string.IsNullOrEmpty(l) && optionText.IndexOf(l, StringComparison.Ordinal) >= 0)
                    return true;
            }
            return false;
        }

        /// <summary>Pure: the label is Quit or Main Menu (the last two blocked keys), the ways to the main menu.</summary>
        internal static bool IsMainMenuExitLabel(string optionText, string[] labels)
        {
            if (labels == null || labels.Length < 2)
                return false;
            return IsBlockedLabel(optionText, new[] { labels[labels.Length - 2], labels[labels.Length - 1] });
        }

        /// <summary>
        /// Pure: a blocked exit stays greyed while the far watch holds the flight exits, except
        /// Quit and Main Menu once a Mission Rewatch could not put the save back
        /// (design-mission-rewatch.md 11.14): the main menu loads no save, and quitting the game
        /// there is how the next start puts the save back.
        /// </summary>
        internal static bool ExitStaysBlocked(bool farWatchHoldsExits, bool isMainMenuExit, bool rewatchMainMenuOpen)
        {
            return farWatchHoldsExits && !(isMainMenuExit && rewatchMainMenuOpen);
        }

        private static bool FarWatchHoldsTheFlightExits()
        {
            ParsekFlight f = ParsekFlight.Instance;
            return f != null && f.FarWatch != null && f.FarWatch.HoldsTheFlightExits;
        }
    }
}
