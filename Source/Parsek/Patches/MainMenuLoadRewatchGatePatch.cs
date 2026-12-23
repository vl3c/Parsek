using System;
using HarmonyLib;

namespace Parsek
{
    /// <summary>
    /// The main menu's Load of a save that a crashed rewatch left and that is not put back yet
    /// (<see cref="RewatchPutBackGate"/>, design-mission-rewatch.md 6.4). Decompiled KSP 1.12.5
    /// <c>MainMenu</c>: <c>LoadGame</c> opens the dialog with <c>OnLoadDialogFinished(string)</c>
    /// as its callback and sets the input lock <c>loadGameDialog</c>; the callback removes the lock,
    /// reads the save, and (<c>OnLoadDialogPipelineFinished</c>) writes <c>persistent.sfs</c> before
    /// it asks for the scene. So the scene gate alone would come after that write. A refusal does
    /// what stock does for a save it cannot read: the lock goes, a message shows, the menu stays.
    /// The game-mode gate is not asked: no game is loaded here, and the put-back is due whatever
    /// mode the save has.
    /// </summary>
    [HarmonyPatch(typeof(MainMenu), "OnLoadDialogFinished", new Type[] { typeof(string) })]
    internal static class MainMenuLoadRewatchGatePatch
    {
        internal const string LoadDialogLockId = "loadGameDialog";

        static bool Prefix(string __0)
        {
            bool allow;
            try
            {
                allow = string.IsNullOrEmpty(__0) || RewatchHooks.CallAllowMenuLoad(__0);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("Rewatch", "menu load check threw " + ex.GetType().Name + ": " + ex.Message + "; left to stock");
                return true;
            }
            if (!allow)
                InputLockManager.RemoveControlLock(LoadDialogLockId);
            return allow;
        }
    }
}
