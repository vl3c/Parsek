using HarmonyLib;
using UnityEngine;

namespace Parsek.Patches
{
    /// <summary>The Ghost audio setting on the explosions stock plays for a ghost (<see cref="GhostExplosionVolume"/>).
    /// Does nothing in a frame without one.</summary>
    [HarmonyPatch(typeof(FXMonger), "LateUpdate")]
    internal static class FxMongerGhostVolumePatch
    {
        static void Prefix(FXMonger __instance)
        {
            if (!GhostExplosionVolume.HasGhostBlasts) return;
            if (ParsekGameModeGate.CheckInert("FxMongerGhostVolumePatch.Prefix")) return; // S9 game-mode gate
            GhostExplosionVolume.BeforeStockPlays(__instance, GhostVisualBuilder.ResolveFxMongerExplosionObjects());
        }

        static void Postfix()
        {
            if (!GhostExplosionVolume.HasPlayed) return;
            if (ParsekGameModeGate.CheckInert("FxMongerGhostVolumePatch.Postfix")) return; // S9 game-mode gate
            GhostExplosionVolume.AfterStockPlayed(GhostVisualBuilder.ResolveFxMongerExplosionObjects(),
                Mathf.Clamp01(ParsekSettings.Current?.ghostAudioVolume ?? 1f));
        }
    }
}
