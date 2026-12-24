using System;
using System.Reflection;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// HullcamVDS never takes the flight camera while a ghost is watched. Its next / previous
    /// camera keys, its part menu's Activate Camera and its per-step camera placement
    /// (<c>CycleCamera(int)</c>, <c>Activate()</c>, <c>UpdateCamera()</c>, version 0.2.2.6) all
    /// parent stock's FlightCamera to a part of a real ship and switch its update off. A watch
    /// moves that camera's parent to the ghost, so the real part would be moved with it. The keys
    /// carry no input lock group, so an input lock does not stop them. In a watch the ship's
    /// cameras are V's (<see cref="WatchModeController"/>). When the mod is not loaded, Prepare
    /// answers false and Harmony skips the class without an error.
    /// </summary>
    internal static class HullcamWatchGuard
    {
        internal static readonly string[] Methods = { "CycleCamera", "Activate", "UpdateCamera" };

        internal static MethodBase Resolve(Type cameraType, string method)
        {
            if (cameraType == null) return null;
            return AccessTools.DeclaredMethod(cameraType, method,
                method == "CycleCamera" ? new[] { typeof(int) } : Type.EmptyTypes);
        }

        internal static bool CanPatch(string method)
        {
            Type cameraType = AccessTools.TypeByName(HullcamBridge.CameraTypeName);
            if (cameraType == null) return false;
            if (Resolve(cameraType, method) != null) return true;
            ParsekLog.Warn(HullcamBridge.Tag, "HullcamVDS is loaded but " + method
                + " was not found: its own view can take the camera during a watch");
            return false;
        }

        internal static MethodBase Target(string method)
        {
            return Resolve(AccessTools.TypeByName(HullcamBridge.CameraTypeName), method);
        }

        /// <summary>The prefix answer: false (skip the mod's method) while a ghost is watched.</summary>
        internal static bool Allow(string method)
        {
            if (ParsekGameModeGate.CheckInert("Hullcam." + method)) return true; // S9 game-mode gate
            ParsekFlight flight = ParsekFlight.Instance;
            if (flight == null || !flight.HoldsFlightCameraForWatch) return true;
            ParsekLog.VerboseRateLimited(HullcamBridge.Tag, "blocked-" + method,
                "HullcamVDS " + method + " skipped: a watch holds the flight camera", 10.0);
            return false;
        }
    }

    [HarmonyPatch]
    internal static class HullcamCycleCameraWatchPatch
    {
        static bool Prepare() => HullcamWatchGuard.CanPatch("CycleCamera");
        static MethodBase TargetMethod() => HullcamWatchGuard.Target("CycleCamera");
        static bool Prefix() => HullcamWatchGuard.Allow("CycleCamera");
    }

    [HarmonyPatch]
    internal static class HullcamActivateWatchPatch
    {
        static bool Prepare() => HullcamWatchGuard.CanPatch("Activate");
        static MethodBase TargetMethod() => HullcamWatchGuard.Target("Activate");
        static bool Prefix() => HullcamWatchGuard.Allow("Activate");
    }

    [HarmonyPatch]
    internal static class HullcamUpdateCameraWatchPatch
    {
        static bool Prepare() => HullcamWatchGuard.CanPatch("UpdateCamera");
        static MethodBase TargetMethod() => HullcamWatchGuard.Target("UpdateCamera");
        static bool Prefix() => HullcamWatchGuard.Allow("UpdateCamera");
    }
}
