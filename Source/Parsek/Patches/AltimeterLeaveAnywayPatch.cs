using HarmonyLib;
using KSP.UI.Screens;

namespace Parsek
{
    /// <summary>
    /// "Leave Anyway" in the dialog the altimeter's Space Center (and Recover) button opens while
    /// the kerbal hangs on a ladder. Decompiled KSP 1.12.5
    /// (<c>AltimeterSliderButtons.drawExitWithoutSaveOptions</c>): the button calls
    /// <c>HighLogic.LoadScene</c> without a save, as the pause menu's quit without saving does, but
    /// fires no <c>onSceneConfirmExit</c>, so <see cref="NoSaveSceneExit"/> would read it as a saved
    /// exit and keep a flight the world went back behind. The note is set here instead of firing
    /// stock's event, which other mods listen to. In a game without reverts the same button saves
    /// first, and that save takes the note back.
    /// </summary>
    [HarmonyPatch(typeof(AltimeterSliderButtons), "drawExitWithoutSaveOptions")]
    internal static class AltimeterLeaveAnywayPatch
    {
        static void Postfix(DialogGUIBase[] __result)
        {
            if (ParsekGameModeGate.CheckInert("AltimeterLeaveAnywayPatch.Postfix")) return; // S9 game-mode gate
            ParsekLog.Info(NoSaveSceneExit.LogTag,
                $"Altimeter leave-anyway dialog: buttons watched={WatchButtons(__result)}");
        }

        /// <summary>Notes the exit before each button's own stock code runs. Returns the count.</summary>
        internal static int WatchButtons(DialogGUIBase[] options)
        {
            int watched = 0;
            foreach (DialogGUIBase option in options ?? new DialogGUIBase[0])
            {
                if (!(option is DialogGUIButton button) || button.onOptionSelected == null)
                    continue;
                Callback stock = button.onOptionSelected;
                button.onOptionSelected = () =>
                {
                    NoSaveSceneExit.NoteConfirmExitNow();
                    stock();
                };
                watched++;
            }
            return watched;
        }
    }
}
