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

        internal static Rect AtScreenPoint(Rect local, Vector2 screenPoint)
            => new Rect(screenPoint.x, screenPoint.y, local.width, local.height);

        internal static bool EndsEdit(Rect fieldRect, Vector2 press)
            => fieldRect.width > 0f && !fieldRect.Contains(press);
    }
}
