using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace Parsek
{
    /// <summary>
    /// Refuses every stock save between a rewatch's put-back and the return's load
    /// (design-mission-rewatch.md 6.3): the folder holds the career again while the rewound game
    /// is still in memory. Normally no save falls there; another mod can hold the return's load
    /// for seconds, and stock's Space Center buildings save "persistent" before they ask for
    /// their scene.
    ///
    /// <para>Decompiled KSP 1.12.5 <c>GamePersistence</c>: every <c>SaveGame</c> by name ends in the
    /// four-argument overload, which refreshes the game (<c>Game.Updated</c>) and calls the
    /// <c>Game</c> one; <c>Game</c> and <c>GameBackup</c> write the file. An empty string is what
    /// stock itself answers when a scenario forbids the save.</para>
    /// </summary>
    [HarmonyPatch]
    internal static class RewatchReturnSavePatch
    {
        private const string Tag = "Rewatch";

        static IEnumerable<MethodBase> TargetMethods() => ResolveTargets();

        internal static List<MethodBase> ResolveTargets()
        {
            return AccessTools.GetDeclaredMethods(typeof(GamePersistence))
                .Where(m => m.Name == "SaveGame" && m.ReturnType == typeof(string))
                .Cast<MethodBase>().ToList();
        }

        [HarmonyPriority(Priority.First)]
        static bool Prefix(string saveFileName, ref string __result)
        {
            if (ParsekGameModeGate.CheckInert("RewatchReturnSavePatch.Prefix")) return true; // S9 game-mode gate
            if (!RewatchHooks.CallRefusesSaves())
                return true;
            __result = string.Empty;
            ParsekLog.InfoRateLimited(Tag, "return-save-refused-" + saveFileName,
                "Save refused name=" + saveFileName
                + " state=Returning: the save folder is already put back and the game in memory is the visit's", 5.0);
            return false;
        }
    }
}
