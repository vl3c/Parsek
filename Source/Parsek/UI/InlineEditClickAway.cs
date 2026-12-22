using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The click-outside-to-commit rule of one inline text field in a window's scrolled table.
    ///
    /// <para><b>One coordinate space.</b> A rect read inside a scroll view is in the scrolled
    /// content's coordinates, while the window tests the click before the scroll view opens, in
    /// the window's own. Both sides are therefore compared as scaled-root points
    /// (<see cref="ParsekUiScale.GuiPointToScaledRoot"/>).</para>
    ///
    /// <para><b>The commit waits for the Layout pass.</b> Closing a rename editor or re-sorting
    /// the rows by the new name changes which controls the window draws. Unity has already laid
    /// out the pass that delivers the click, so a commit there hands later groups another
    /// control's entry ("Mismatched LayoutGroup", then GUIClip errors from the scroll view left
    /// open). <see cref="TakeCommit(string)"/> queues on the click and answers on the next
    /// Layout pass.</para>
    /// </summary>
    internal sealed class InlineEditClickAway
    {
        // Scaled-root rect of the field as last painted; zero width while none has been.
        private Rect fieldRect;

        // The edit the queued commit belongs to; null when none is queued.
        private string queuedKey;

        /// <summary>True between a click outside the field and the Layout pass that commits.</summary>
        internal bool IsQueued => queuedKey != null;

        /// <summary>Records the field just drawn. Only a Repaint pass has its real rect.</summary>
        internal void RecordLastControl()
        {
            if (Event.current == null || Event.current.type != EventType.Repaint)
                return;
            Rect rect = GUILayoutUtility.GetLastRect();
            RecordField(new Rect(ParsekUiScale.GuiPointToScaledRoot(rect.position), rect.size));
        }

        internal void RecordField(Rect scaledRootRect)
        {
            fieldRect = scaledRootRect;
        }

        /// <summary>Forgets the field and any queued commit (the edit ended).</summary>
        internal void Reset()
        {
            fieldRect = default;
            queuedKey = null;
        }

        /// <summary>True when the current event is a click outside the recorded field. For a
        /// field whose commit changes no drawn control, which may commit at once.</summary>
        internal bool IsClickOutside()
        {
            return Event.current.type == EventType.MouseDown
                && IsOutside(ParsekUiScale.GuiPointToScaledRoot(Event.current.mousePosition));
        }

        internal bool IsOutside(Vector2 scaledRootPoint)
        {
            return fieldRect.width > 0f && !fieldRect.Contains(scaledRootPoint);
        }

        /// <summary>
        /// Call once per pass, before the rows draw. True on the Layout pass after a click
        /// outside the field, for the edit named <paramref name="editKey"/> (null: no edit is
        /// open). A commit queued for another edit is dropped, never applied to this one.
        /// </summary>
        internal bool TakeCommit(string editKey)
        {
            return TakeCommit(editKey, Event.current.type, editKey != null && IsClickOutside());
        }

        internal bool TakeCommit(string editKey, EventType type, bool clickedOutside)
        {
            if (editKey == null)
            {
                queuedKey = null;
                return false;
            }
            if (clickedOutside)
            {
                queuedKey = editKey;
                return false;
            }
            if (type != EventType.Layout || queuedKey == null)
                return false;
            bool due = string.Equals(queuedKey, editKey, System.StringComparison.Ordinal);
            queuedKey = null;
            return due;
        }
    }
}
