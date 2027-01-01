using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// The rivals' filter buttons (multiplayer design 7.7) in stock's own question: the private
    /// <c>MapViewFiltering.checkAgainstFilter</c> is behind every orbit line, map icon and line under the mouse, and
    /// behind the Tracking Station's rows (decompiled KSP 1.12.5: <c>OrbitRenderer</c>, <c>OrbitRendererBase</c>,
    /// <c>OrbitTargeter</c>, <c>SpaceTracking.ConstructUIList</c>). So a rival's ship shows when both its type's
    /// button and its player's are on. Stock never hides the target in flight; neither does this.
    /// </summary>
    [HarmonyPatch(typeof(MapViewFiltering), "checkAgainstFilter")]
    internal static class RivalMapFilterPatch
    {
        static void Postfix(Vessel v, ref bool __result)
        {
            if (__result && GhostMapVessels.IsForeignFilteredOut(v.persistentId) && !IsTheTarget(v))
                __result = false;
        }

        private static bool IsTheTarget(Vessel v)
        {
            return FlightGlobals.ActiveVessel != null && FlightGlobals.fetch.VesselTarget != null
                && FlightGlobals.fetch.VesselTarget.GetVessel() == v;
        }
    }
}
