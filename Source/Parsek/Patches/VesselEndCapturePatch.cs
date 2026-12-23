using System;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// In a race save, notes a vessel stock destroys outside any recording (plan R3E-13). Decompiled
    /// KSP 1.12.5: <c>Vessel.Die</c> is where stock takes a lost vessel out of the game, loaded
    /// (<c>Part.Die</c> of its root part) or not (<c>Vessel.CheckKill</c>). A scene unload, a quit, a
    /// load, a docking, a recovery and the Tracking Station's delete destroy the vessel object
    /// without it, so they never come here; <c>onVesselDestroy</c> fires for all of them.
    ///
    /// <para>Nothing in stock calls <c>Vessel.Die</c> only for a loss: a boarding kerbal, a picked up
    /// flag or part and an expired asteroid go the same way. <see cref="VesselEndCaptureDecision"/>
    /// tells them apart.</para>
    ///
    /// <para>The facts are read before the body and the row is written after it: a mod that recovers
    /// the vessel inside <c>Die</c> has written its recovery row by then.</para>
    /// </summary>
    [HarmonyPatch(typeof(Vessel), nameof(Vessel.Die))]
    internal static class VesselEndCapturePatch
    {
        static void Prefix(Vessel __instance, out VesselEndFacts __state)
        {
            __state = null;
            if (!FactCapture.Armed || ReferenceEquals(__instance, null))
                return;
            try
            {
                __state = VesselEndCapture.Gather(__instance);
            }
            catch (Exception ex)
            {
                LogFailure("gather", ex);
            }
        }

        static void Postfix(Vessel __instance, VesselEndFacts __state)
        {
            if (__state == null)
                return;
            try
            {
                VesselEndCapture.Report(__instance, __state);
            }
            catch (Exception ex)
            {
                LogFailure("report", ex);
            }
        }

        // Stock's own destruction must go on whatever the capture does.
        private static void LogFailure(string step, Exception ex)
        {
            ParsekLog.Warn(FactCapture.Tag, "Vessel end not recorded: " + step + " failed: " + ex);
        }
    }
}
