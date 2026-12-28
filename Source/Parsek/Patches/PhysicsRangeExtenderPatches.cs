using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>What the three patches on Physics Range Extender share.</summary>
    internal static class PhysicsRangeExtenderCompat
    {
        internal static readonly PhysicsRangeExtenderHold Hold = new PhysicsRangeExtenderHold();

        /// <summary>
        /// The camera is away from the player's ship: a far watch with its start and its return until
        /// the ship rests again, and a Mission Rewatch from its first to its last scene load.
        /// </summary>
        internal static bool CameraIsAway()
        {
            if (ParsekGameModeGate.CheckInert("PhysicsRangeExtender")) return false; // S9 game-mode gate
            ParsekFlight flight = ParsekFlight.Instance;
            return (flight != null && flight.FarWatchHoldsPlayerShip) || CameraDroneIdentity.Exists
                || RewatchHooks.CallIsRunning();
        }

        internal static List<MethodBase> Resolve(Type type, params string[] names)
        {
            var found = new List<MethodBase>();
            if (type == null) return found;
            foreach (MethodInfo m in AccessTools.GetDeclaredMethods(type))
                if (Array.IndexOf(names, m.Name) >= 0) found.Add(m);
            return found;
        }

        internal static bool Prepare(string typeName, string what, params string[] names)
        {
            Type type = AccessTools.TypeByName(typeName);
            if (type == null) return false;
            if (Resolve(type, names).Count > 0) return true;
            ParsekLog.Warn(PhysicsRangeExtenderHold.Tag,
                "Physics Range Extender is loaded but " + typeName + "." + string.Join("/", names) + " was not found: " + what);
            return false;
        }

        /// <summary>Tells the recorders which ships the mod lifts now and which it let go of.</summary>
        internal static void PublishHeldShips()
        {
            List<uint> released = BorrowedFocus.SetHeldShips(
                Hold.ReadQueuedShips(PhysicsRangeExtenderHold.ReadQueuedPid));
            ParsekFlight flight = ParsekFlight.Instance;
            if (released == null || flight == null) return;
            for (int i = 0; i < released.Count; i++)
                flight.OnShipReleasedByMod(released[i]);
        }
    }

    /// <summary>
    /// The mod's steps that write load ranges, skipped while the camera is away
    /// (<see cref="PhysicsRangeExtenderHold"/>). When the mod is not loaded, Prepare answers false
    /// and Harmony skips the class without an error.
    /// </summary>
    [HarmonyPatch]
    internal static class PhysicsRangeExtenderRangePatch
    {
        static bool Prepare() => PhysicsRangeExtenderCompat.Prepare(PhysicsRangeExtenderHold.MainTypeName,
            "its long range stays on during a far watch", PhysicsRangeExtenderHold.RangeStepNames);

        static IEnumerable<MethodBase> TargetMethods() => PhysicsRangeExtenderCompat.Resolve(
            AccessTools.TypeByName(PhysicsRangeExtenderHold.MainTypeName), PhysicsRangeExtenderHold.RangeStepNames);

        static bool Prefix()
        {
            return !PhysicsRangeExtenderCompat.CameraIsAway();
        }
    }

    /// <summary>
    /// The mod's frame step: the range goes off or comes back here, once a frame.
    /// </summary>
    [HarmonyPatch]
    internal static class PhysicsRangeExtenderFramePatch
    {
        static bool Prepare() => PhysicsRangeExtenderCompat.Prepare(PhysicsRangeExtenderHold.MainTypeName,
            "its long range stays on during a far watch", PhysicsRangeExtenderHold.FrameStepName);

        static MethodBase TargetMethod() => AccessTools.DeclaredMethod(
            AccessTools.TypeByName(PhysicsRangeExtenderHold.MainTypeName), PhysicsRangeExtenderHold.FrameStepName, Type.EmptyTypes);

        static bool Prefix(object __instance)
        {
            bool wasOff = PhysicsRangeExtenderCompat.Hold.RangeIsOff;
            bool run = PhysicsRangeExtenderCompat.Hold.AllowFrameStep(__instance, PhysicsRangeExtenderCompat.CameraIsAway());
            if (!run && !wasOff) PhysicsRangeExtenderCompat.PublishHeldShips();
            return run;
        }
    }

    /// <summary>
    /// The mod's ground step, the only place where it takes the focus for a far landed ship: what
    /// happens inside it is the mod's doing and not the player's (<see cref="BorrowedFocus"/>).
    /// </summary>
    [HarmonyPatch]
    internal static class PhysicsRangeExtenderGroundPatch
    {
        static bool Prepare() => PhysicsRangeExtenderCompat.Prepare(PhysicsRangeExtenderHold.TerrainTypeName,
            "its focus jumps read as ship switches", PhysicsRangeExtenderHold.GroundStepName);

        static MethodBase TargetMethod() => AccessTools.DeclaredMethod(
            AccessTools.TypeByName(PhysicsRangeExtenderHold.TerrainTypeName), PhysicsRangeExtenderHold.GroundStepName, Type.EmptyTypes);

        static bool Prefix(out bool __state)
        {
            __state = !PhysicsRangeExtenderCompat.CameraIsAway();
            if (!__state) return false;
            PhysicsRangeExtenderCompat.PublishHeldShips();
            BorrowedFocus.BeginStep();
            return true;
        }

        static void Finalizer(object __instance, bool __state)
        {
            if (!__state) return;
            Vessel keptFocus = BorrowedFocus.EndStep(PhysicsRangeExtenderHold.IsAliveShip(
                PhysicsRangeExtenderCompat.Hold.ReadFocusedShip(__instance)));
            PhysicsRangeExtenderCompat.PublishHeldShips();
            ParsekFlight flight = ParsekFlight.Instance;
            if (!ReferenceEquals(keptFocus, null) && flight != null)
                flight.OnVesselSwitchComplete(keptFocus);
        }
    }

    /// <summary>
    /// The mod moves the near clip plane out by the player's ship. While a replay is watched the
    /// picture is not his ship's, so the plane is stock's and then Parsek's own cameras' to set.
    /// </summary>
    [HarmonyPatch]
    internal static class PhysicsRangeExtenderClipPatch
    {
        /// <summary>The value the mod itself goes back to (<c>_initialClippingPlane</c>).</summary>
        internal const float StockNearClip = 0.21f;
        private static bool held;

        static bool Prepare() => PhysicsRangeExtenderCompat.Prepare(PhysicsRangeExtenderHold.MainTypeName,
            "it may cut off a watched ship close to the camera", PhysicsRangeExtenderHold.ClipStepName);

        static MethodBase TargetMethod() => AccessTools.DeclaredMethod(
            AccessTools.TypeByName(PhysicsRangeExtenderHold.MainTypeName), PhysicsRangeExtenderHold.ClipStepName, Type.EmptyTypes);

        static bool Prefix()
        {
            ParsekFlight flight = ParsekFlight.Instance;
            bool watching = flight != null && flight.HoldsFlightCameraForWatch;
            if (watching && !held)
            {
                float before = ResetNearClip();
                ParsekLog.Info(PhysicsRangeExtenderHold.Tag, "Near clip plane left to the watch: was="
                    + before.ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
            }
            held = watching;
            return !watching;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float ResetNearClip()
        {
            FlightCamera camera = FlightCamera.fetch;
            if (camera == null || camera.mainCamera == null) return float.NaN;
            float before = camera.mainCamera.nearClipPlane;
            camera.mainCamera.nearClipPlane = StockNearClip;
            return before;
        }
    }
}
