using System;
using System.Reflection;
using HarmonyLib;

namespace Parsek
{
    /// <summary>
    /// The far watch's camera frame hold (design-far-watch.md 7.7, owner ruling 2026-11-30: the
    /// far watch keeps the player's camera mode). Stock's <c>FlightCamera.LateUpdate</c> in AUTO
    /// re-reads <c>GetAutoModeForVessel(ActiveVessel)</c> every frame and blends to a new frame
    /// when it changes; during a far watch the active vessel is the camera drone, whose orbit is
    /// the watched ghost's, so the view swung between the surface-north and the world-axes frame
    /// at orbit-kind changes and segment handoffs. For the drone the result follows the watch
    /// camera mode instead (<see cref="FarWatchController.ResolveDroneAutoMode"/>). Inert for any
    /// other vessel and outside a far watch; an exception leaves stock's result.
    /// </summary>
    [HarmonyPatch]
    internal static class FarWatchCameraFramePatch
    {
        static MethodBase TargetMethod()
        {
            return AccessTools.Method(typeof(FlightCamera), nameof(FlightCamera.GetAutoModeForVessel),
                new[] { typeof(Vessel) });
        }

        static void Postfix(Vessel v, ref FlightCamera.Modes __result)
        {
            if (ParsekGameModeGate.CheckInert("FarWatchCameraFramePatch.Postfix")) return; // S9 game-mode gate
            if (!CameraDroneIdentity.Exists)
                return;
            try
            {
                FarWatchController fw = ParsekFlight.Instance != null ? ParsekFlight.Instance.FarWatch : null;
                if (fw == null)
                    return;
                __result = fw.ResolveDroneAutoMode(v, __result);
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited("CameraFollow", "camera-frame-patch-threw",
                    "far watch camera frame patch threw " + ex.GetType().Name + "; stock's frame applies", 5.0);
            }
        }
    }
}
