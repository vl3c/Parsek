using System;

namespace Parsek
{
    /// <summary>
    /// The dialog that asks about a ship standing on a launch site at the Space Center (owner ruling
    /// 2027-01-02, docs/dev/design-gui-inventory.md section 8): Recover or Fly, nothing else. Stock closes a
    /// popup on the Esc key without running a button (<c>PopupDialog.Update</c>, decompiled KSP 1.12.5), so
    /// <see cref="LaunchSiteRecoverPrompt"/> puts it up again while it has no answer. When it shows and what
    /// the answers do is decided there.
    /// </summary>
    internal static class LaunchSiteRecoverDialog
    {
        internal const string DialogName = "ParsekLaunchSiteRecover";
        internal const string Title = "Clear the Launch Site";
        internal const string RecoverButtonText = "Recover";
        internal const string FlyButtonText = "Fly";
        internal const string InputLockId = "ParsekLaunchSiteRecover";

        private static PopupDialog current;

        /// <summary>Pure: the question about one ship.</summary>
        internal static string BuildMessage(string shipName, LaunchSiteZoneHit site)
        {
            string ship = string.IsNullOrEmpty(shipName) ? "A ship" : shipName;
            if (!site.IsKsc)
                return ship + " stands on the launch site " + LaunchSiteExclusionZones.DescribeSite(site.SiteName)
                    + ". Recover it to keep the launch site free.";
            string ground = site.Kind == KscExclusionZone.Runway ? "runway" : "launch pad";
            return ship + " stands on the " + ground + ". Recover it to keep the " + ground + " free.";
        }

        /// <summary>The dialog stands on screen (Unity's null check covers a dismissed one).</summary>
        internal static bool IsOpen => current != null;

        /// <summary>Puts the dialog up and locks the controls; a standing one is replaced.</summary>
        internal static void Show(string message, Action onRecover, Action onFly)
        {
            Close();
            InputLockManager.SetControlLock(ControlTypes.All, InputLockId);
            PopupDialog popup = PopupDialog.SpawnPopupDialog(
                new UnityEngine.Vector2(0.5f, 0.5f), new UnityEngine.Vector2(0.5f, 0.5f),
                new MultiOptionDialog(DialogName, message, Title, HighLogic.UISkin,
                    new DialogGUIButton(RecoverButtonText, () => onRecover()),
                    new DialogGUIButton(FlyButtonText, () => onFly())),
                false, HighLogic.UISkin);
            current = popup;
            if (popup != null)
                // Esc: the controls come back even if nobody puts the question up again. OnDismiss is the only
                // call stock makes then, and neither a button nor Dismiss() makes it.
                popup.OnDismiss += Forget;
            else
                InputLockManager.RemoveControlLock(InputLockId);
        }

        /// <summary>An answer: stock takes the popup down itself, the controls come back.</summary>
        internal static void Forget()
        {
            current = null;
            InputLockManager.RemoveControlLock(InputLockId);
        }

        /// <summary>Takes the dialog down without an answer and gives the controls back.</summary>
        internal static void Close()
        {
            PopupDialog dialog = current;
            Forget();
            if (dialog != null)
                dialog.Dismiss();
        }
    }
}
