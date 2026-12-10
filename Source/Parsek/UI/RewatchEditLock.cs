using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The edit lock of a Mission Rewatch (docs/dev/design-mission-rewatch.md 12 item 11):
    /// a rewatch copies the save folder aside and puts it back byte for byte when it ends,
    /// so an edit made in a Parsek window while one runs (a Loop toggle, a rename, a route
    /// edit) would be silently lost at the restore. While a rewatch runs (any state but
    /// Idle, <see cref="RewatchHooks.CallIsRunning"/>, which also covers the seconds at the
    /// Space Center before and after the visit) every such control is greyed with the hover
    /// <see cref="RewatchHooks.NotWhileRewatchingText"/>, and the mutation path behind it
    /// refuses and logs, because some edits start from events rather than the control's
    /// return value (a double-click rename, Enter or a click away, a dialog's confirm).
    ///
    /// <para>The greying never changes the control count: a greyed control is the same
    /// control drawn under <c>GUI.enabled = false</c>, and the lock only changes between
    /// frames (the session's Update), so a frame's Layout and Repaint passes agree.</para>
    /// </summary>
    internal static class RewatchEditLock
    {
        internal const string LogTag = "Rewatch";

        /// <summary>A rewatch owns the save: per-save edits are refused.</summary>
        internal static bool IsLocked => RewatchHooks.CallIsRunning();

        /// <summary>The greyed control's hover while rewatching, else null. Pure.</summary>
        internal static string DisabledReason(bool rewatching)
        {
            return rewatching ? RewatchHooks.NotWhileRewatchingText : null;
        }

        /// <summary>
        /// The hover of a control that has its own disabled reason too: the rewatch comes
        /// first (as <c>MissionsWindowUI.MissionWarpToDisabledReason</c> does), else the
        /// control's own reason. Pure.
        /// </summary>
        internal static string ReasonFirst(bool rewatching, string otherReason)
        {
            return rewatching ? RewatchHooks.NotWhileRewatchingText : otherReason;
        }

        /// <summary>
        /// The hover of a name a double-click renames (a mission title, a recording or folder
        /// name), while a rewatch runs: the name stays the row's text and keeps its other
        /// clicks, only the rename is refused.
        /// </summary>
        internal const string RenameLockedHover = "Renaming is not available while rewatching.";

        /// <summary>
        /// The row hover's fragment separator, the Missions tab's own
        /// (<c>MissionPresentation.DetailFragmentSeparator</c>, pinned equal by a test). Not
        /// read from there: that type sits in the type knot and this helper stays out of it.
        /// </summary>
        internal const string HoverFragmentSeparator = " - ";

        /// <summary>A composed row hover with the rename-locked sentence last. Pure.</summary>
        internal static string AppendRenameLockedHover(string tooltip)
        {
            return string.IsNullOrEmpty(tooltip)
                ? RenameLockedHover
                : tooltip + HoverFragmentSeparator + RenameLockedHover;
        }

        /// <summary>The refusal log line for a control. Pure.</summary>
        internal static string FormatRefusal(string control)
        {
            return "Edit refused control=" + (string.IsNullOrEmpty(control) ? "<unnamed>" : control)
                + ": a rewatch is running; the save is put back when it ends";
        }

        /// <summary>The cancel log line for an edit left open when the lock came on. Pure.</summary>
        internal static string FormatCancel(string control)
        {
            return "Edit cancelled control=" + (string.IsNullOrEmpty(control) ? "<unnamed>" : control)
                + ": a rewatch is running; the save is put back when it ends";
        }

        /// <summary>
        /// The mutation guard: true (and one rate-limited Info line per control) when a
        /// rewatch is running, so the caller returns without writing.
        /// </summary>
        internal static bool RefuseEdit(string control)
        {
            if (!IsLocked)
                return false;
            ParsekLog.InfoRateLimited(LogTag, "edit-refused|" + control, FormatRefusal(control));
            return true;
        }

        /// <summary>Logs that an open edit was dropped because a rewatch started.</summary>
        internal static void LogCancelled(string control)
        {
            ParsekLog.Info(LogTag, FormatCancel(control));
        }

        /// <summary>
        /// Starts a greyed scope for one control that has no other disabled reason of its
        /// own to report: returns whether the lock is on and greys the GUI when it is. End it
        /// with <see cref="EndGrey"/> right after the control, inside the same layout group.
        /// </summary>
        internal static bool BeginGrey(out bool restoreEnabled)
        {
            restoreEnabled = GUI.enabled;
            bool locked = IsLocked;
            if (locked)
                GUI.enabled = false;
            return locked;
        }

        /// <summary>Carries the rewatch hover for the control just drawn and restores GUI.enabled.</summary>
        internal static void EndGrey(bool locked, bool restoreEnabled)
        {
            if (locked)
                DisabledHoverEcho.CarryLastControl(false, RewatchHooks.NotWhileRewatchingText);
            GUI.enabled = restoreEnabled;
        }

        /// <summary>
        /// A <c>GUILayout.Button</c> that greys while a rewatch runs (hover
        /// <see cref="RewatchHooks.NotWhileRewatchingText"/>) and never reports a click then.
        /// </summary>
        internal static bool Button(string control, GUIContent content, GUIStyle style,
            params GUILayoutOption[] options)
        {
            bool locked = BeginGrey(out bool restore);
            bool clicked = GUILayout.Button(content, style, options);
            EndGrey(locked, restore);
            return clicked && !RefuseIfLocked(locked, control);
        }

        /// <summary><see cref="Button(string, GUIContent, GUIStyle, GUILayoutOption[])"/> in the skin's button style.</summary>
        internal static bool Button(string control, GUIContent content, params GUILayoutOption[] options)
        {
            return Button(control, content, GUI.skin.button, options);
        }

        /// <summary>
        /// A <c>GUILayout.Toggle</c> that greys while a rewatch runs and then always answers
        /// <paramref name="value"/> unchanged.
        /// </summary>
        internal static bool Toggle(string control, bool value, GUIContent content, GUIStyle style,
            params GUILayoutOption[] options)
        {
            bool locked = BeginGrey(out bool restore);
            bool now = GUILayout.Toggle(value, content, style, options);
            EndGrey(locked, restore);
            if (now != value && RefuseIfLocked(locked, control))
                return value;
            return now;
        }

        /// <summary><see cref="Toggle(string, bool, GUIContent, GUIStyle, GUILayoutOption[])"/> in the skin's toggle style.</summary>
        internal static bool Toggle(string control, bool value, GUIContent content, params GUILayoutOption[] options)
        {
            return Toggle(control, value, content, GUI.skin.toggle, options);
        }

        private static bool RefuseIfLocked(bool locked, string control)
        {
            if (!locked)
                return false;
            ParsekLog.InfoRateLimited(LogTag, "edit-refused|" + control, FormatRefusal(control));
            return true;
        }
    }
}
