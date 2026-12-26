using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Keeps an open text field focused when a Layout adds or drops controls drawn before it.
    /// IMGUI numbers the controls in draw order and remembers only the number of the focused
    /// one, so the field would go deaf, or another field would answer in its place.
    ///
    /// <para>Use: <see cref="Seen"/> after the field on every event; on the Layout that changes
    /// the controls <see cref="Take"/> before the next field, then <see cref="GiveBack"/> right
    /// after the open field.</para>
    /// </summary>
    internal struct MovingFieldFocus
    {
        // The number the field had when it was last seen focused; 0 for none.
        private int controlId;
        private bool taken;
        private int cursor;
        private int select;

        internal void Seen(string controlName)
        {
            if (GUI.GetNameOfFocusedControl() == controlName)
                controlId = GUIUtility.keyboardControl;
        }

        /// <summary>Until the field draws with its new number, no other may answer to the old one.</summary>
        internal void Take()
        {
            if (controlId == 0 || GUIUtility.keyboardControl != controlId)
                return;
            var editor = (TextEditor)GUIUtility.GetStateObject(typeof(TextEditor), controlId);
            cursor = editor.cursorIndex;
            select = editor.selectIndex;
            GUIUtility.keyboardControl = 0;
            taken = true;
        }

        internal void GiveBack(string controlName)
        {
            if (!taken)
                return;
            taken = false;
            GUI.FocusControl(controlName);
            if (GUIUtility.keyboardControl == 0)
                return;
            // A field that gains the focus selects its whole text, and the next key would
            // replace it. Its first OnFocus runs here, so the caret set after it stays.
            var editor = (TextEditor)GUIUtility.GetStateObject(typeof(TextEditor), GUIUtility.keyboardControl);
            editor.OnFocus();
            editor.cursorIndex = cursor;
            editor.selectIndex = select;
        }

        /// <summary>Before the first control of a pass: a field that was not drawn is not waited for.</summary>
        internal void BeginPass() => taken = false;

        /// <summary>The edit ended: its number may go to another field, which would open its edit.</summary>
        internal void End()
        {
            if (controlId != 0 && GUIUtility.keyboardControl == controlId)
                GUIUtility.keyboardControl = 0;
            controlId = 0;
            taken = false;
        }
    }
}
