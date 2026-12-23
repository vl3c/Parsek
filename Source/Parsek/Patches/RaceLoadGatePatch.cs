using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// Turns back the load of a race save that cannot be played on this Kerbin
    /// (<see cref="ParsekRaceBoot.AllowsStart"/>), before any of its scenes exist: on stock ground the
    /// vessels at its home site could be destroyed. Decompiled KSP 1.12.5: every way into a saved game
    /// sets <c>HighLogic.CurrentGame</c> and calls <c>Game.Start</c>, which asks for the first scene. A
    /// scene request cannot be turned back: <c>HighLogic.LoadScene</c> fires its event and then loads
    /// the scene anyway. Spike S4a flew it: the main menu goes on, and another save loads.
    /// </summary>
    [HarmonyPatch(typeof(Game), nameof(Game.Start))]
    internal static class RaceLoadGatePatch
    {
        static bool Prefix(Game __instance) => ParsekRaceBoot.AllowsStart(__instance);
    }
}
