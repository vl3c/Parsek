namespace Parsek
{
    /// <summary>
    /// Whether an IMGUI text field really has the keyboard, for the Esc key
    /// (<see cref="ParsekEscapeClose"/>). <c>GUIUtility.keyboardControl</c> alone is not
    /// enough: it keeps the id of a field that is no longer drawn (a rename that ended, a
    /// window that closed) and other controls can hold it, so read alone it made the
    /// first Esc of a session "leave a text field" that was not there (ESC-1's first
    /// flight). Every IMGUI text field funnels through one internal Unity call, which a
    /// Harmony postfix (<c>ImguiTextFieldFocusPatch</c>) reports here with the field's id;
    /// a field counts as focused when it was drawn within <see cref="MaxFrameAge"/> frames
    /// with the keyboard on its own id.
    /// </summary>
    internal static class ImguiTextFieldFocus
    {
        /// <summary>The Esc check runs in Update, before the frame's OnGUI: the newest
        /// field draw it can see is last frame's; one frame of slack on top.</summary>
        internal const int MaxFrameAge = 2;

        private static int lastFocusedDrawFrame = int.MinValue;
        private static int lastFocusedId;

        /// <summary>A text field with control id <paramref name="id"/> drew while the
        /// keyboard was on <paramref name="keyboardControl"/>.</summary>
        internal static void NoteTextFieldDrawn(int id, int keyboardControl, int frame)
        {
            if (id == 0 || id != keyboardControl)
                return;
            lastFocusedDrawFrame = frame;
            lastFocusedId = id;
        }

        /// <summary>
        /// Pure: a text field holds the keyboard now when the keyboard is on the id of a
        /// field drawn focused within <see cref="MaxFrameAge"/> frames.
        /// </summary>
        internal static bool IsFocused(int keyboardControl, int frame)
        {
            if (keyboardControl == 0 || keyboardControl != lastFocusedId)
                return false;
            int age = frame - lastFocusedDrawFrame;
            return age >= 0 && age <= MaxFrameAge;
        }

        internal static void ResetForTesting()
        {
            lastFocusedDrawFrame = int.MinValue;
            lastFocusedId = 0;
        }
    }
}
