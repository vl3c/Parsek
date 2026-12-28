using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using KSP.UI.Screens.Flight;

namespace Parsek.Patches
{
    /// <summary>
    /// Stock's altimeter, vertical speed gauge, navball and its speed in a far watch and a Mission
    /// Rewatch (design-far-watch.md 12.1). They read the active vessel (decompiled 1.12.5:
    /// <c>altitude</c> or <c>radarAltitude</c>, <c>verticalSpeed</c>, <c>srf_velocity</c> or
    /// <c>obt_velocity</c> and their speeds), which there is the camera drone, held at least 20 m
    /// above the ground and without the ship's downward speed there. While each one draws, the drone
    /// has the watched ship's values. The navball's turn is the drone's own, which is the ship's.
    /// A near watch keeps the player's own ship active, and the gauges show that ship as ever.
    /// </summary>
    [HarmonyPatch]
    internal static class FarWatchGaugePatch
    {
        internal const string Tag = "FarWatch";

        internal static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.DeclaredMethod(typeof(AltitudeTumbler), "LateUpdate");
            yield return AccessTools.DeclaredMethod(typeof(VerticalSpeedGauge), "LateUpdate");
            yield return AccessTools.DeclaredMethod(typeof(SpeedDisplay), "LateUpdate");
            yield return AccessTools.DeclaredMethod(typeof(NavBall), "Update");
        }

        static void Prefix(out LentVesselFields __state)
        {
            __state = default(LentVesselFields);
            if (ParsekGameModeGate.CheckInert("FarWatchGaugePatch.Prefix")) return; // S9 game-mode gate
            if (!CameraDrone.IsActive() || !LentVesselFields.TryRead(out WatchedShipReadings ship)) return;
            __state = LentVesselFields.Lend(FlightGlobals.ActiveVessel, ship);
        }

        static Exception Finalizer(Exception __exception, object __instance, LentVesselFields __state)
        {
            __state.GiveBack();
            if (__exception == null && __state.Drone != null && __instance is AltitudeTumbler altimeter)
                LogShown(altimeter, __state.Drone);
            return __exception;
        }

        // What the gauges show beside what the camera itself does.
        private static void LogShown(AltitudeTumbler altimeter, Vessel drone)
        {
            LentVesselFields.TryRead(out WatchedShipReadings ship);
            // Keyed by the source, so a changed one prints at once.
            ParsekLog.VerboseRateLimited(Tag, "watch-gauges-" + ship.From, () =>
            {
                SpeedDisplay speed = SpeedDisplay.Instance;
                return string.Format(CultureInfo.InvariantCulture,
                    "gauges show the watched ship: altimeter={0:F1} mode={1} shipAlt={2:F1} shipHeight={3:F1} vertical={4:F1} {5} speed='{6}' throttle={7:F2} onSurface={8} from={9} cameraAlt={10:F1} cameraVertical={11:F1}",
                    altimeter.tumbler != null ? altimeter.tumbler.Value : double.NaN, altimeter.CurrentMode,
                    ship.Altitude, ship.HeightAboveSurface, ship.VerticalSpeed,
                    FlightGlobals.speedDisplayMode, speed != null && speed.textSpeed != null ? speed.textSpeed.text : "",
                    LentVesselFields.Throttle() ?? double.NaN, ship.OnSurface, ship.From,
                    drone.altitude, drone.verticalSpeed);
            }, 5.0);
        }
    }

    /// <summary>
    /// Stock's throttle gauge reads the active vessel's <c>ctrlState.mainThrottle</c>; the camera
    /// drone has no engine. The watched ship's throttle stands there while the gauge draws, as on the
    /// cabin view's lever.
    /// </summary>
    [HarmonyPatch(typeof(ThrottleGauge), "LateUpdate")]
    internal static class FarWatchThrottleGaugePatch
    {
        internal struct Lent
        {
            internal FlightCtrlState Controls;
            internal float Own;
        }

        static void Prefix(out Lent __state)
        {
            __state = default(Lent);
            if (ParsekGameModeGate.CheckInert("FarWatchThrottleGaugePatch.Prefix")) return; // S9 game-mode gate
            if (!CameraDrone.IsActive()) return;
            FlightCtrlState controls = FlightGlobals.ActiveVessel.ctrlState;
            float? throttle = LentVesselFields.Throttle();
            if (controls == null || !throttle.HasValue) return;
            __state = new Lent { Controls = controls, Own = controls.mainThrottle };
            controls.mainThrottle = throttle.Value;
        }

        static Exception Finalizer(Exception __exception, Lent __state)
        {
            if (__state.Controls != null) __state.Controls.mainThrottle = __state.Own;
            return __exception;
        }
    }
}
