using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Parsek.Patches
{
    /// <summary>
    /// Reports every IMGUI text field draw to <see cref="ImguiTextFieldFocus"/>, so the Esc
    /// key can tell a field that really has the keyboard from a stale
    /// <c>GUIUtility.keyboardControl</c>. Every public <c>GUI</c> / <c>GUILayout</c> text
    /// field, text area and password field ends in the internal 8-argument
    /// <c>GUI.DoTextField(Rect, int id, GUIContent, bool multiline, int maxLength, GUIStyle,
    /// string secureText, char maskChar)</c> (UnityEngine.IMGUIModule, KSP 1.12.5). An
    /// observer only: it changes nothing the field does, and runs on non-Parsek fields too
    /// (a focused field anywhere means the player is typing).
    /// </summary>
    [HarmonyPatch]
    internal static class ImguiTextFieldFocusPatch
    {
        static MethodBase TargetMethod()
        {
            return AccessTools.Method(typeof(GUI), "DoTextField", new[]
            {
                typeof(Rect), typeof(int), typeof(GUIContent), typeof(bool), typeof(int),
                typeof(GUIStyle), typeof(string), typeof(char),
            });
        }

        static void Postfix(int id)
        {
            ImguiTextFieldFocus.NoteTextFieldDrawn(id, GUIUtility.keyboardControl, Time.frameCount);
        }
    }
}
