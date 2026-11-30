using HarmonyLib;
using KSP.UI.Screens;

namespace Parsek.Patches
{
    /// <summary>
    /// Keeps an Esc that closed a Parsek window from also reaching stock. Both stock Esc
    /// readers act on the key's release inside their Update (decompiled, KSP 1.12.5):
    /// <c>PauseMenu.Update</c> opens the flight pause menu on <c>GameSettings.PAUSE.GetKeyUp()</c>,
    /// and <c>UISpaceCenter.Update</c> on <c>GetKeyUp(Escape)</c> closes an open building
    /// screen or else opens the Space Center pause menu. Each prefix skips that Update on
    /// exactly the release frame of a press Parsek used (<see cref="ParsekEscapeRouter"/>);
    /// every other frame stock runs untouched.
    /// </summary>
    [HarmonyPatch(typeof(PauseMenu), "Update")]
    internal static class PauseMenuEscapeSwallowPatch
    {
        static bool Prefix()
        {
            // Every frame: the swallow test (two key reads when idle) goes first, so the
            // game-mode gate is read only on a release frame Parsek would keep.
            if (!ParsekEscapeRouter.ShouldSwallowStockEscape("PauseMenu.Update")) return true;
            if (ParsekGameModeGate.CheckInert("PauseMenuEscapeSwallowPatch.Prefix")) return true; // S9 game-mode gate
            return false;
        }
    }

    /// <summary>The Space Center half of <see cref="PauseMenuEscapeSwallowPatch"/>.</summary>
    [HarmonyPatch(typeof(UISpaceCenter), "Update")]
    internal static class SpaceCenterEscapeSwallowPatch
    {
        static bool Prefix()
        {
            // Every frame: the swallow test (two key reads when idle) goes first, so the
            // game-mode gate is read only on a release frame Parsek would keep.
            if (!ParsekEscapeRouter.ShouldSwallowStockEscape("UISpaceCenter.Update")) return true;
            if (ParsekGameModeGate.CheckInert("SpaceCenterEscapeSwallowPatch.Prefix")) return true; // S9 game-mode gate
            return false;
        }
    }
}
