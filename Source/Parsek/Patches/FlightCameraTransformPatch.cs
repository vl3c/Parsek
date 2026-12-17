using System;
using System.Reflection;
using HarmonyLib;

namespace Parsek
{
    /// <summary>
    /// After stock's <c>FlightCamera.UpdateCameraTransform</c> wrote the camera pivot for this
    /// frame: the watch camera's roll ease turns it about the line of sight
    /// (<see cref="WatchModeController.OnStockCameraTransformWritten"/>). Stock writes the pivot
    /// from its frame and angles every frame, so the roll never adds up. Inert outside a watch.
    /// </summary>
    [HarmonyPatch]
    internal static class FlightCameraTransformPatch
    {
        static MethodBase TargetMethod()
        {
            return AccessTools.Method(typeof(FlightCamera), "UpdateCameraTransform");
        }

        static void Postfix(FlightCamera __instance)
        {
            if (ParsekGameModeGate.CheckInert("FlightCameraTransformPatch.Postfix")) return; // S9 game-mode gate
            try
            {
                ParsekFlight flight = ParsekFlight.Instance;
                if (flight != null)
                    flight.OnStockCameraTransformWritten(__instance);
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited("CameraFollow", "camera-transform-patch-threw",
                    "watch camera roll ease threw " + ex.GetType().Name + "; stock's view applies", 5.0);
            }
        }
    }
}
