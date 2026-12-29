using System;
using System.Reflection;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// The "Jump to Ship" button of the mod Kerbal Alarm Clock, read from version 3.14.2.7. Its
    /// alarm window calls <c>JumpToVessel(vessel)</c>. In flight that stores the ship in the
    /// private static <c>vesselToJumpTo</c>, and the mod's next <c>RepeatingWorker</c> calls
    /// <c>FlightGlobals.SetActiveVessel</c>. In any other scene it saves the game, loads that
    /// save and calls <c>FlightDriver.StartAndFocusVessel(game, index)</c> with the index of the
    /// ship in the live <c>FlightGlobals.Vessels</c>, which holds the ghosts the save leaves out.
    /// No Parsek switch rule sits on either path, so both take those of the stock alarm dialog's
    /// Jump (<see cref="AlarmJumpSwitchPatch"/>), which switches in the same two ways.
    /// </summary>
    internal static class KerbalAlarmClockSwitch
    {
        internal const string Tag = "KerbalAlarmClock";
        internal const string Label = "Kerbal Alarm Clock Jump to Ship";
        internal const string ClockTypeName = "KerbalAlarmClock.KerbalAlarmClock";
        internal const string PendingFieldName = "vesselToJumpTo";
        internal const string WorkerMethodName = "RepeatingWorker";
        internal const string JumpMethodName = "JumpToVessel";

        internal static readonly Type Clock = AccessTools.TypeByName(ClockTypeName);
        private static readonly AccessTools.FieldRef<Vessel> Pending = ResolvePending(Clock);

        /// <summary>The ship the mod's next <c>RepeatingWorker</c> will switch to; null for none.</summary>
        internal static Vessel PendingTarget
        {
            get => Pending();
            set => Pending() = value;
        }

        internal static bool Known =>
            Pending != null && ResolveWorker(Clock) != null && ResolveJump(Clock) != null;

        internal static AccessTools.FieldRef<Vessel> ResolvePending(Type clock)
        {
            FieldInfo field = clock != null ? AccessTools.DeclaredField(clock, PendingFieldName) : null;
            return field != null && field.IsStatic && field.FieldType == typeof(Vessel)
                ? AccessTools.StaticFieldRefAccess<Vessel>(field)
                : null;
        }

        internal static MethodInfo ResolveWorker(Type clock)
        {
            return clock != null ? AccessTools.DeclaredMethod(clock, WorkerMethodName, Type.EmptyTypes) : null;
        }

        internal static MethodInfo ResolveJump(Type clock)
        {
            MethodInfo jump = clock != null
                ? AccessTools.DeclaredMethod(clock, JumpMethodName, new[] { typeof(Vessel) })
                : null;
            return jump != null && jump.ReturnType == typeof(bool) ? jump : null;
        }
    }

    /// <summary>
    /// The button in FLIGHT: reads the stored ship at the start of the mod's worker, like
    /// <see cref="KerbalEngineerSwitchPatch"/>. When the mod is not loaded, Prepare answers false
    /// and Harmony skips the class without an error.
    /// </summary>
    [HarmonyPatch]
    internal static class KerbalAlarmClockSwitchPatch
    {
        static bool Prepare(MethodBase original)
        {
            if (KerbalAlarmClockSwitch.Clock == null) return false;
            bool known = KerbalAlarmClockSwitch.Known;
            if (original != null) return known; // Harmony's second call, for the found method
            if (known)
                ParsekLog.Info(KerbalAlarmClockSwitch.Tag,
                    "Kerbal Alarm Clock found: version=" + KerbalAlarmClockSwitch.Clock.Assembly.GetName().Version);
            else
                ParsekLog.Warn(KerbalAlarmClockSwitch.Tag,
                    "Kerbal Alarm Clock has another shape than the version read: its Jump to Ship button skips the switch rules");
            return known;
        }

        static MethodBase TargetMethod() => KerbalAlarmClockSwitch.ResolveWorker(KerbalAlarmClockSwitch.Clock);

        static void Prefix(out Guid __state)
        {
            __state = Guid.Empty;
            Vessel target = KerbalAlarmClockSwitch.PendingTarget;
            if (target == null) return;
            if (ParsekGameModeGate.CheckInert("KerbalAlarmClockSwitchPatch.Prefix")) return; // S9 game-mode gate
            if (!HighLogic.LoadedSceneIsFlight) return;

            uint pid = target.persistentId;
            KerbalEngineerSwitch.PressPath route =
                KerbalEngineerSwitch.DecideLive(target, ReFlySwitchGate.PathKerbalAlarmClock);
            bool modSwitches = route == KerbalEngineerSwitch.PressPath.LeaveToMod;
            try
            {
                if (route == KerbalEngineerSwitch.PressPath.FlightGates)
                    modSwitches = MapFocusObjectOnSelectPatch.PrepareOwnedVesselSwitch(
                        target, ReFlySwitchGate.PathKerbalAlarmClock, KerbalAlarmClockSwitch.Label, out __state);
            }
            finally
            {
                // Also when a gate throws: a ship left stored would be switched to on the next run.
                if (!modSwitches)
                    KerbalAlarmClockSwitch.PendingTarget = null;
            }
            ParsekLog.Info(KerbalAlarmClockSwitch.Tag,
                $"{KerbalAlarmClockSwitch.Label} targetPid={pid} route={route} modSwitches={modSwitches} " +
                $"intentArmed={__state != Guid.Empty}");
        }

        static void Postfix(Guid __state)
        {
            if (__state == Guid.Empty) return;
            MapFocusObjectOnSelectPatch.ClearUnconsumedIntent(__state, KerbalAlarmClockSwitch.Label);
        }
    }

    /// <summary>
    /// The button outside FLIGHT (Tracking Station, Space Center): refused for a ghost, for a ship
    /// outside a Re-Fly and for a ship a committed future flight holds; else the ghosts leave the
    /// live list before the mod reads the index, and the scene's Fly intent is armed.
    /// </summary>
    [HarmonyPatch]
    internal static class KerbalAlarmClockJumpPatch
    {
        static bool Prepare(MethodBase original)
            => KerbalAlarmClockSwitch.Clock != null && KerbalAlarmClockSwitch.Known;

        static MethodBase TargetMethod() => KerbalAlarmClockSwitch.ResolveJump(KerbalAlarmClockSwitch.Clock);

        static bool Prefix(Vessel __0, ref bool __result, out Guid __state)
        {
            __state = Guid.Empty;
            if (__0 == null || HighLogic.LoadedSceneIsFlight) return true;
            if (ParsekGameModeGate.CheckInert("KerbalAlarmClockJumpPatch.Prefix")) return true; // S9 game-mode gate

            uint pid = __0.persistentId;
            AlarmJumpSwitchPatch.JumpDecision decision = AlarmJumpSwitchPatch.DecideLive(
                pid, true, ClaimedVesselDisposalGate.LiveGuidOf(__0), false, true,
                ReFlySwitchGate.PathKerbalAlarmClock, KerbalAlarmClockSwitch.Label, out GhostChain claiming);
            ParsekLog.Info(KerbalAlarmClockSwitch.Tag,
                $"{KerbalAlarmClockSwitch.Label} targetPid={pid} scene={HighLogic.LoadedScene} decision={decision}");
            if (decision == AlarmJumpSwitchPatch.JumpDecision.RefuseClaimed)
                ClaimedVesselDisposalGate.LogBlocked(
                    KerbalAlarmClockSwitch.Label + " (" + HighLogic.LoadedScene + ")", pid, __0.vesselName, claiming);
            if (decision != AlarmJumpSwitchPatch.JumpDecision.LeaveToStock)
            {
                __result = false;
                return false;
            }

            __state = AlarmJumpSwitchPatch.PrepareNonFlightSwitch(pid, KerbalAlarmClockSwitch.Label);
            return true;
        }

        static void Postfix(bool __result, Guid __state)
        {
            // The mod answers false when it could not back up, save or load: no flight follows.
            if (__result || __state == Guid.Empty) return;
            MapFocusObjectOnSelectPatch.ClearUnconsumedIntent(__state, KerbalAlarmClockSwitch.Label);
        }
    }
}
