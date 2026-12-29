using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// The mod Easy Vessel Switch, read from version 2.3. While its switch key is held (left Alt by
    /// default), a click on a part calls <c>FlightGlobals.ForceSetActiveVessel</c> for the part's
    /// ship, the call of stock's <c>[</c> / <c>]</c> keys. So the click takes the gates of those keys
    /// (<see cref="VesselCycleReFlySwitchPatch"/>), except that in a watch, which the keys only
    /// leave, it switches after the watch has ended: the call inside the mod's own method is
    /// replaced by <see cref="Switch"/>, and no other caller of the stock method is touched.
    /// While its focus key is held (O by default), a click moves the camera to a part, which a
    /// watch does not allow.
    /// </summary>
    internal static class EasyVesselSwitch
    {
        internal const string Tag = "EasyVesselSwitch";
        internal const string ControllerTypeName = "EasyVesselSwitch.Controller";
        internal const string SwitchClickMethod = "HandleVesselSelection";
        internal const string FocusClickMethod = "HandleCameraFocusSelection";

        private static readonly MethodInfo StockSwitch = AccessTools.Method(
            typeof(FlightGlobals), nameof(FlightGlobals.ForceSetActiveVessel), new[] { typeof(Vessel) });

        internal static MethodBase Resolve(Type controller, string method)
        {
            return controller != null
                ? AccessTools.DeclaredMethod(controller, method, Type.EmptyTypes)
                : null;
        }

        internal static bool CanPatch(string method, string withoutIt)
        {
            Type controller = AccessTools.TypeByName(ControllerTypeName);
            if (controller == null) return false;
            if (Resolve(controller, method) != null) return true;
            WarnOtherShape(method, withoutIt);
            return false;
        }

        private static void WarnOtherShape(string method, string withoutIt)
        {
            ParsekLog.Warn(Tag, "Easy Vessel Switch has another shape than the version read (" + method + "): " + withoutIt);
        }

        /// <summary>Points the mod's switch call at <see cref="Switch"/>.</summary>
        internal static IEnumerable<CodeInstruction> ReplaceSwitchCall(IEnumerable<CodeInstruction> instructions)
        {
            var code = new List<CodeInstruction>(instructions);
            int replaced = 0;
            for (int i = 0; i < code.Count; i++)
            {
                if (!code[i].Calls(StockSwitch)) continue;
                code[i].operand = AccessTools.Method(typeof(EasyVesselSwitch), nameof(Switch));
                replaced++;
            }
            if (replaced == 0)
                WarnOtherShape(SwitchClickMethod, "its click switches ships without the switch rules");
            return code;
        }

        /// <summary>Where one click goes.</summary>
        internal enum ClickRoute
        {
            /// <summary>Stock's own switch runs. A ghost (<see cref="GhostVesselForceSwitchPatch"/>) and
            /// a click during a far watch or a Mission Rewatch (<see cref="CameraDroneSwitchTokenPatch"/>)
            /// are taken there.</summary>
            StockSwitch,
            /// <summary>The ship is not the Re-Fly session's (<see cref="ReFlySwitchGate"/>).</summary>
            RefuseReFly,
            /// <summary>Vessel switching is locked, which stops stock's keys too (the ship waits for
            /// its ground after a far watch).</summary>
            RefuseLocked,
            /// <summary>The recording left behind is decided first
            /// (<see cref="MapFocusObjectOnSelectPatch.TryTakePreSwitch"/>).</summary>
            PreSwitch,
        }

        /// <summary>Pure: the route of one click. Each question is asked only when the one before
        /// it leaves the click open, because the last two act: a watch ends, the last can switch by
        /// itself.</summary>
        internal static ClickRoute Decide(
            bool takenByAnotherPatch, Func<bool> reFlyRefuses, Func<bool> lockedAfterTheWatch, Func<bool> preSwitchTakes)
        {
            if (takenByAnotherPatch) return ClickRoute.StockSwitch;
            if (reFlyRefuses()) return ClickRoute.RefuseReFly;
            if (lockedAfterTheWatch()) return ClickRoute.RefuseLocked;
            return preSwitchTakes() ? ClickRoute.PreSwitch : ClickRoute.StockSwitch;
        }

        /// <summary>In place of <c>FlightGlobals.ForceSetActiveVessel</c> in the mod's click.</summary>
        internal static bool Switch(Vessel target)
        {
            if (target == null || ParsekGameModeGate.CheckInert("EasyVesselSwitch.Switch")) // S9 game-mode gate
                return FlightGlobals.ForceSetActiveVessel(target);

            uint pid = target.persistentId;
            bool watchEnded = false;
            var take = MapFocusObjectOnSelectPatch.PreSwitchTake.NotTaken;
            ClickRoute route = Decide(
                CameraDroneIdentity.Exists || GhostMapPresence.IsGhostOrDroneVessel(pid),
                () => ReFlySwitchGate.IsRefused(pid, ReFlySwitchGate.PathEasyVesselSwitch),
                () =>
                {
                    watchEnded = EndNearWatch();
                    return InputLockManager.IsLocked(ControlTypes.VESSEL_SWITCHING);
                },
                () =>
                {
                    take = MapFocusObjectOnSelectPatch.TryTakePreSwitch(target, cycleSwitch: true);
                    return take != MapFocusObjectOnSelectPatch.PreSwitchTake.NotTaken;
                });
            ParsekLog.Info(Tag, $"Easy Vessel Switch click targetPid={pid} route={route} preSwitch={take} watchEnded={watchEnded}");
            return route == ClickRoute.StockSwitch && FlightGlobals.ForceSetActiveVessel(target);
        }

        /// <summary>A switch first ends the watch, near as far (design-far-watch.md 8.5): the near watch
        /// has no camera drone, so no other patch does it, and its end gives its input locks back.</summary>
        private static bool EndNearWatch()
        {
            ParsekFlight flight = ParsekFlight.Instance;
            if (flight == null || !flight.IsWatchingGhost) return false;
            flight.ExitWatchMode(endReason: WatchEndWarp.ReasonPlayerStop);
            return true;
        }

        /// <summary>The focus click's prefix answer: false (skip it) while a ghost is watched.</summary>
        internal static bool AllowFocusClick()
        {
            if (ParsekGameModeGate.CheckInert("EasyVesselSwitch.FocusClick")) return true; // S9 game-mode gate
            ParsekFlight flight = ParsekFlight.Instance;
            if (flight == null || !flight.HoldsFlightCameraForWatch) return true;
            ParsekLog.InfoRateLimited(Tag, "blocked-focus",
                "Easy Vessel Switch camera focus skipped: a watch holds the flight camera", 10.0);
            return false;
        }
    }

    [HarmonyPatch]
    internal static class EasyVesselSwitchClickPatch
    {
        static bool Prepare(MethodBase original)
        {
            if (original != null) return true; // Harmony's second call, for the found method
            if (!EasyVesselSwitch.CanPatch(EasyVesselSwitch.SwitchClickMethod,
                    "its click switches ships without the switch rules"))
                return false;
            ParsekLog.Info(EasyVesselSwitch.Tag, "Easy Vessel Switch found: version="
                + AccessTools.TypeByName(EasyVesselSwitch.ControllerTypeName).Assembly.GetName().Version);
            return true;
        }

        static MethodBase TargetMethod() => EasyVesselSwitch.Resolve(
            AccessTools.TypeByName(EasyVesselSwitch.ControllerTypeName), EasyVesselSwitch.SwitchClickMethod);

        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
            EasyVesselSwitch.ReplaceSwitchCall(instructions);
    }

    [HarmonyPatch]
    internal static class EasyVesselSwitchFocusPatch
    {
        static bool Prepare(MethodBase original)
        {
            return original != null || EasyVesselSwitch.CanPatch(EasyVesselSwitch.FocusClickMethod,
                "its camera focus can take the camera during a watch");
        }

        static MethodBase TargetMethod() => EasyVesselSwitch.Resolve(
            AccessTools.TypeByName(EasyVesselSwitch.ControllerTypeName), EasyVesselSwitch.FocusClickMethod);

        static bool Prefix() => EasyVesselSwitch.AllowFocusClick();
    }
}
