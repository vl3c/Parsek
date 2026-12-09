using System;

namespace Parsek
{
    /// <summary>
    /// The one "Confirm: Leave Rewatch" dialog (docs/dev/design-mission-rewatch.md 11.17): the
    /// pause menu's exits (owner request 2026-12-03; since owner ruling 2026-12-09 22:50Z the
    /// only way a player leaves) ask through it before the rewatch starts its leave. Leave runs the caller's
    /// leave, Cancel lets the rewatch go on. At most one stands at a time.
    /// </summary>
    internal static class RewatchLeaveConfirmDialog
    {
        internal const string DialogName = "ParsekRewatchLeaveConfirm";
        internal const string Title = "Confirm: Leave Rewatch";
        internal const string LeaveButtonText = "Leave";
        internal const string CancelButtonText = "Cancel";

        private static PopupDialog current;
        private static DialogGUIButton currentLeave;
        private static DialogGUIButton currentCancel;

        /// <summary>Pure: the body for the destination the leave returns to.</summary>
        internal static string BuildMessage(bool menuExit)
        {
            return "Leave the rewatch?\n\nYour save is put back as it was, then "
                + (menuExit ? "the main menu" : "the Space Center") + " loads.";
        }

        /// <summary>A leave confirmation stands on screen (Unity's null check covers a dismissed one).</summary>
        internal static bool IsOpen => current != null;

        /// <summary>
        /// Puts the dialog up: <paramref name="onLeave"/> on Leave, <paramref name="onCancel"/>
        /// on Cancel. A dialog already standing is replaced.
        /// </summary>
        internal static void Show(bool menuExit, Action onLeave, Action onCancel)
        {
            Dismiss();
            currentLeave = new DialogGUIButton(LeaveButtonText, () =>
            {
                Forget();
                onLeave?.Invoke();
            });
            currentCancel = new DialogGUIButton(CancelButtonText, () =>
            {
                Forget();
                onCancel?.Invoke();
            });
            current = PopupDialog.SpawnPopupDialog(
                new UnityEngine.Vector2(0.5f, 0.5f), new UnityEngine.Vector2(0.5f, 0.5f),
                new MultiOptionDialog(DialogName, BuildMessage(menuExit), Title, HighLogic.UISkin,
                    currentLeave, currentCancel),
                false, HighLogic.UISkin);
        }

        /// <summary>
        /// The seam's press of the standing dialog's Leave or Cancel: that button's own
        /// callback, then the dialog closes as a click closes it. False when none stands.
        /// </summary>
        internal static bool TryPress(bool leave)
        {
            if (!IsOpen)
                return false;
            DialogGUIButton button = leave ? currentLeave : currentCancel;
            PopupDialog dialog = current;
            Callback press = button != null ? button.onOptionSelected : null;
            press?.Invoke();
            if (dialog != null)
                dialog.Dismiss();
            Forget();
            return press != null;
        }

        private static void Dismiss()
        {
            if (current != null)
                current.Dismiss();
            Forget();
        }

        private static void Forget()
        {
            current = null;
            currentLeave = null;
            currentCancel = null;
        }
    }
}
