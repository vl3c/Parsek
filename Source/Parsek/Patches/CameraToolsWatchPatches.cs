using System;
using System.Reflection;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// Camera Tools Continued during a watch (docs/dev/design-far-watch.md 7.10). Its keys are
    /// plain Unity key reads that no input lock stops, so its entry points are patched:
    /// <c>CameraActivate()</c> starts only while the camera drone is the active vessel, and
    /// <c>RevertCamera()</c> leaves the view on the watched ship. The chase camera's own step is
    /// patched for its aim point. When the mod is not loaded,
    /// Prepare answers false and Harmony skips the class without an error.
    /// </summary>
    internal static class CameraToolsWatchGuard
    {
        internal static MethodBase Target(string method)
        {
            return CameraToolsBridge.FindMethod(AccessTools.TypeByName(CameraToolsBridge.TypeName), method);
        }

        internal static bool CanPatch(string method)
        {
            if (AccessTools.TypeByName(CameraToolsBridge.TypeName) == null) return false;
            if (Target(method) != null) return true;
            ParsekLog.Warn(CameraToolsBridge.Tag, "Camera Tools is loaded but " + method
                + " was not found: its camera and a watch can disturb each other");
            return false;
        }

        private static ParsekFlight WatchingFlight(string method)
        {
            if (ParsekGameModeGate.CheckInert("CameraTools." + method)) return null; // S9 game-mode gate
            ParsekFlight flight = ParsekFlight.Instance;
            return flight != null && flight.HoldsFlightCameraForWatch ? flight : null;
        }

        internal static bool AllowActivate()
        {
            ParsekFlight flight = WatchingFlight(CameraToolsBridge.ActivateMethod);
            if (flight == null) return true;
            if (!CameraToolsRules.MayRun(true, CameraDrone.Is(FlightGlobals.ActiveVessel), CameraToolsBridge.Shared.IsUsable))
            {
                ParsekLog.InfoRateLimited(CameraToolsBridge.Tag, "blocked",
                    "Camera Tools stays off: the watch is near the player's ship", 10.0);
                return false;
            }
            flight.OnCameraToolsStarting();
            return true;
        }

        internal static bool AllowRevert()
        {
            FlightCamera camera = FlightCamera.fetch;
            ParsekFlight flight = WatchingFlight(CameraToolsBridge.RevertMethod);
            if (!CameraToolsRules.MayRevert(flight != null, CameraToolsBridge.Shared.IsActive, IsFlightView(),
                    camera == null || camera.updateActive))
                return false;
            if (flight != null) flight.OnCameraToolsReverting();
            return true;
        }

        private static bool IsFlightView()
        {
            return CameraManager.Instance != null
                && CameraManager.Instance.currentCameraMode == CameraManager.CameraMode.Flight;
        }

        internal static void AfterRevert()
        {
            ParsekFlight flight = WatchingFlight(CameraToolsBridge.RevertMethod);
            // Over the map the mod only takes a note.
            if (flight != null && IsFlightView()) flight.OnCameraToolsReverted();
        }

        internal static void BeforeChaseStep()
        {
            ParsekFlight flight = WatchingFlight(CameraToolsBridge.ChaseStepMethod);
            if (flight != null) flight.OnCameraToolsChaseStep();
        }
    }

    [HarmonyPatch]
    internal static class CameraToolsActivateWatchPatch
    {
        static bool Prepare() => CameraToolsWatchGuard.CanPatch(CameraToolsBridge.ActivateMethod);
        static MethodBase TargetMethod() => CameraToolsWatchGuard.Target(CameraToolsBridge.ActivateMethod);
        static bool Prefix() => CameraToolsWatchGuard.AllowActivate();
    }

    [HarmonyPatch]
    internal static class CameraToolsChaseWatchPatch
    {
        static bool Prepare() => CameraToolsWatchGuard.CanPatch(CameraToolsBridge.ChaseStepMethod);
        static MethodBase TargetMethod() => CameraToolsWatchGuard.Target(CameraToolsBridge.ChaseStepMethod);
        static void Prefix() => CameraToolsWatchGuard.BeforeChaseStep();
    }

    [HarmonyPatch]
    internal static class CameraToolsRevertWatchPatch
    {
        static bool Prepare() => CameraToolsWatchGuard.CanPatch(CameraToolsBridge.RevertMethod);
        static MethodBase TargetMethod() => CameraToolsWatchGuard.Target(CameraToolsBridge.RevertMethod);
        static bool Prefix(out bool __state) => __state = CameraToolsWatchGuard.AllowRevert();
        static void Postfix(bool __state) { if (__state) CameraToolsWatchGuard.AfterRevert(); }
    }
}
