using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// Prefix on the private <c>Vessel.updateSituation</c> (decompiled KSP 1.12.5: the only
    /// site in Assembly-CSharp that fires <c>GameEvents.onVesselSituationChange</c>). For a
    /// ghost map vessel the situation is written from <see cref="GhostMapSituationPolicy"/>
    /// to both <c>situation</c> and <c>lastSituation</c> and the stock body is skipped, so a
    /// ghost never announces a situation change and no stock milestone or contract goal reads
    /// one. Every other vessel, the far-watch camera drone included, runs stock unchanged.
    /// </summary>
    [HarmonyPatch(typeof(Vessel), "updateSituation")]
    internal static class GhostMapSituationPatch
    {
        static bool Prefix(Vessel __instance, ref Vessel.Situations ___lastSituation)
        {
            long frameCostT0 = FrameCostProbe.Begin();
            try
            {
                if (ParsekGameModeGate.CheckInert("GhostMapSituationPatch.Prefix")) return true; // S9 game-mode gate
                if ((object)__instance == null)
                    return true;
                if (GhostMapSituationPolicy.TryOwnSituation(__instance,
                        ShouldOwnSituation(__instance.persistentId), ref ___lastSituation, "updateSituation"))
                    return false; // skip stock: nothing announced for a ghost
                return true;
            }
            finally
            {
                FrameCostProbe.End(FrameCostSection.VesselPatches, frameCostT0);
            }
        }

        /// <summary>True when the vessel is a ghost map vessel whose situation Parsek owns.</summary>
        internal static bool ShouldOwnSituation(uint persistentId)
        {
            return GhostMapPresence.IsGhostMapVessel(persistentId);
        }
    }
}
