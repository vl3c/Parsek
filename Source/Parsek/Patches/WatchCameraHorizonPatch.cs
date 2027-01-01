using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Before stock's <c>FlightCamera.updateFoR</c> takes this frame's frame of reference: while the
    /// camera is on a watched ghost the horizon is the ghost's, not the active vessel's
    /// (<see cref="WatchModeController.TurnStockFrameToGhostHorizon"/>, design-far-watch.md 7.7).
    /// The virtual <c>updateFoR</c> is patched and not <c>GetCameraFoR</c>, whose few instructions
    /// the JIT may inline into its callers. Inert outside a watch.
    /// </summary>
    [HarmonyPatch]
    internal static class WatchCameraHorizonPatch
    {
        static MethodBase TargetMethod()
        {
            return AccessTools.Method(typeof(FlightCamera), "updateFoR", new[] { typeof(Quaternion), typeof(float) });
        }

        static void Prefix(FlightCamera __instance, ref Quaternion FoR)
        {
            if (ParsekGameModeGate.CheckInert("WatchCameraHorizonPatch.Prefix")) return; // S9 game-mode gate
            try
            {
                ParsekFlight flight = ParsekFlight.Instance;
                if (flight != null)
                    flight.TurnStockFrameToGhostHorizon(__instance, ref FoR);
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited("CameraFollow", "camera-horizon-patch-threw",
                    "watch camera horizon threw " + ex.GetType().Name + "; the active vessel's horizon applies", 5.0);
            }
        }
    }
}
