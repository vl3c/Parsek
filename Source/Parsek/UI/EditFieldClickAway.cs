using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The click-away test every inline edit field shares: a press outside the open field
    /// commits it, a press inside it only moves the caret.
    ///
    /// <para>Two rules, both needed. (1) The field's rect is captured on Repaint only:
    /// <c>GUILayoutUtility.GetLastRect</c> answers a 1x1 dummy on Layout and Used events, and
    /// IMGUI runs a Layout pass before every mouse event. (2) The rect and the press are
    /// compared in one space (<see cref="ParsekUiScale.GuiPointToScaledRoot"/>): the field is
    /// often drawn inside a scroll view while the test runs before that view opens.</para>
    ///
    /// <para>A zero-width rect means "no field captured yet" and never ends an edit, so the
    /// frame that opens an editor resets its rect to <c>default</c>.</para>
    /// </summary>
    internal static class EditFieldClickAway
    {
        /// <summary>Call right after the field's TextField, on every event.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void CaptureLastControl(ref Rect fieldRect)
        {
            if (Event.current.type != EventType.Repaint)
                return;
            Rect local = GUILayoutUtility.GetLastRect();
            fieldRect = AtScreenPoint(local, ParsekUiScale.GuiPointToScaledRoot(local.position));
        }

        /// <summary>True when this event is a press outside the captured field.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool IsPressOutside(Rect fieldRect)
        {
            return Event.current.type == EventType.MouseDown
                && EndsEdit(fieldRect, ParsekUiScale.GuiPointToScaledRoot(Event.current.mousePosition));
        }

        /// <summary>
        /// The press test of an edit whose commit changes which controls the window draws (the
        /// editor's own line goes, or a new name re-sorts the rows). Unity has already laid out
        /// the pass that delivers the press, so a commit there draws another set of controls than
        /// its Layout counted (GUIClip error). Call once per pass before the rows draw: the press
        /// queues, and the next Layout pass answers true. A commit queued for another edit than
        /// <paramref name="editKey"/> (null: none open) is dropped.
        /// </summary>
        internal static bool TakeCommitOnLayout(ref string queuedKey, string editKey, Rect fieldRect)
            => TakeCommitOnLayout(ref queuedKey, editKey, Event.current.type,
                editKey != null && IsPressOutside(fieldRect));

        internal static bool TakeCommitOnLayout(
            ref string queuedKey, string editKey, EventType type, bool pressedOutside)
        {
            if (editKey == null || queuedKey != editKey)
                queuedKey = null;
            if (pressedOutside)
                queuedKey = editKey;
            if (type != EventType.Layout || queuedKey == null)
                return false;
            queuedKey = null;
            return true;
        }

        internal static Rect AtScreenPoint(Rect local, Vector2 screenPoint)
            => new Rect(screenPoint.x, screenPoint.y, local.width, local.height);

        internal static bool EndsEdit(Rect fieldRect, Vector2 press)
            => fieldRect.width > 0f && !fieldRect.Contains(press);
    }
}
