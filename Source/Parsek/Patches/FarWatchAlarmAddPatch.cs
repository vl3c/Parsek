using System;
using HarmonyLib;
using KSP.UI;

namespace Parsek
{
    /// <summary>
    /// The stock Alarm Clock's add pane during a far watch (design-far-watch.md 12.1, owner ruling
    /// D1). While the camera drone is the active vessel, stock's <c>AlarmClockScenario.AvailableVessel</c>
    /// is the drone, so an alarm added for "this vessel" would be bound to the drone and deleted
    /// with it. Decompiled KSP 1.12.5 <c>KSP.UI.AlarmClockUIAddPane</c>: the private
    /// <c>LateUpdate</c> sets <c>addAlarmButton.interactable</c> to the current alarm's
    /// <c>CanSetAlarm(displayMode)</c> every frame and, when that is false, shows stock's own
    /// reason line <c>alarmAddWarning</c> with <c>CannotSetAlarmText()</c>; the private
    /// <c>AddAlarm</c> (the button's click) adds <c>currentAlarmObject</c>, whose
    /// <c>vesselId</c> <c>SetupAddAlarm</c> took from the available vessel. Both fields are
    /// private (<c>currentAlarmObject</c>, <c>displayMode</c>; <c>AlarmUIDisplayMode.Add</c> = 0).
    /// The mark: a Postfix on <c>LateUpdate</c> greys the Add button and puts
    /// "Stop watching first ([ or ])" on that reason line (after stock's own reason when stock
    /// refuses too) for an alarm type whose <c>RequiresVessel()</c> is true, in Add mode.
    /// The click-block: a Prefix on <c>AddAlarm</c> reading the same predicate. Editing an
    /// existing alarm is left to stock (an edit keeps the alarm's own vessel).
    /// </summary>
    [HarmonyPatch(typeof(AlarmClockUIAddPane), "LateUpdate")]
    internal static class FarWatchAlarmAddGreyPatch
    {
        static void Postfix(AlarmClockUIAddPane __instance)
        {
            if (ParsekGameModeGate.CheckInert("FarWatchAlarmAddGreyPatch.Postfix")) return; // S9 game-mode gate
            try
            {
                string typeName;
                if (!FarWatchAlarmAddPane.IsBlocked(__instance, out typeName))
                    return;
                if (__instance.addAlarmButton != null)
                    __instance.addAlarmButton.interactable = false;
                if (__instance.alarmAddWarning != null)
                {
                    bool stockShowing = __instance.alarmAddWarning.gameObject.activeSelf;
                    __instance.alarmAddWarning.text = FarWatchAlarmAddBlock.BuildWarningText(stockShowing,
                        __instance.alarmAddWarning.text, RewatchHooks.CallIsRunning());
                    __instance.alarmAddWarning.gameObject.SetActive(true);
                }
                ParsekLog.VerboseRateLimited("FarWatch", "alarm-add-greyed",
                    "alarm add button greyed during the far watch type=" + typeName, 5.0);
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited("FarWatch", "alarm-add-grey-threw",
                    "alarm add grey threw " + ex.GetType().Name + ": " + ex.Message, 30.0);
            }
        }
    }

    [HarmonyPatch(typeof(AlarmClockUIAddPane), "AddAlarm")]
    internal static class FarWatchAlarmAddClickPatch
    {
        static bool Prefix(AlarmClockUIAddPane __instance)
        {
            if (ParsekGameModeGate.CheckInert("FarWatchAlarmAddClickPatch.Prefix")) return true; // S9 game-mode gate
            string typeName;
            bool blocked;
            try
            {
                blocked = FarWatchAlarmAddPane.IsBlocked(__instance, out typeName);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("FarWatch", "alarm add click check threw " + ex.GetType().Name + "; left to stock");
                return true;
            }
            return FarWatchAlarmAddBlock.RunStockAdd(blocked, typeName);
        }
    }

    /// <summary>The live read of the add pane both patches share (one predicate for mark and block).</summary>
    internal static class FarWatchAlarmAddPane
    {
        private static readonly AccessTools.FieldRef<AlarmClockUIAddPane, AlarmTypeBase> CurrentAlarmRef =
            ResolveRef<AlarmTypeBase>("currentAlarmObject");
        private static readonly AccessTools.FieldRef<AlarmClockUIAddPane, AlarmUIDisplayMode> DisplayModeRef =
            ResolveRef<AlarmUIDisplayMode>("displayMode");

        private static AccessTools.FieldRef<AlarmClockUIAddPane, T> ResolveRef<T>(string field)
        {
            try
            {
                if (AccessTools.Field(typeof(AlarmClockUIAddPane), field) == null)
                {
                    ParsekLog.Warn("FarWatch", "alarm add pane field missing: " + field + "; the far-watch alarm block is off");
                    return null;
                }
                return AccessTools.FieldRefAccess<AlarmClockUIAddPane, T>(field);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("FarWatch", "alarm add pane field " + field + " lookup threw " + ex.GetType().Name
                    + "; the far-watch alarm block is off");
                return null;
            }
        }

        /// <summary>Whether the pane's Add is blocked now, and the alarm type's name for the log.</summary>
        internal static bool IsBlocked(AlarmClockUIAddPane pane, out string typeName)
        {
            typeName = "(none)";
            if (pane == null || CurrentAlarmRef == null || DisplayModeRef == null)
                return false;
            ParsekFlight f = ParsekFlight.Instance;
            bool running = f != null && f.FarWatch != null && f.FarWatch.IsRunning;
            if (!running)
                return false;
            AlarmTypeBase alarm = CurrentAlarmRef(pane);
            if (alarm == null)
                return false;
            typeName = alarm.GetType().Name;
            return FarWatchAlarmAddBlock.ShouldBlock(running, true, alarm.RequiresVessel(),
                DisplayModeRef(pane) == AlarmUIDisplayMode.Add);
        }
    }

    /// <summary>Pure halves of the far-watch alarm-add block (design-far-watch.md 12.1).</summary>
    internal static class FarWatchAlarmAddBlock
    {
        /// <summary>
        /// The one predicate the greyed Add button and its click-block read: a far watch runs
        /// (the drone may be the available vessel), the pane holds an alarm of a vessel-bound
        /// type (<c>RequiresVessel()</c>) and is adding, not editing.
        /// </summary>
        internal static bool ShouldBlock(bool farWatchRunning, bool hasAlarm, bool requiresVessel, bool addMode)
        {
            return farWatchRunning && hasAlarm && requiresVessel && addMode;
        }

        /// <summary>
        /// The reason line's text: ours alone, or after stock's own reason when stock shows one
        /// this frame (stock rewrites the line every frame it refuses, so this never repeats).
        /// In a Mission Rewatch the reason is the rewatch's own: no key ends its watch there
        /// ([ ] step through the mission's vessels; owner ruling 2026-12-09 22:50Z).
        /// </summary>
        internal static string BuildWarningText(bool stockReasonShowing, string stockText, bool rewatching = false)
        {
            string ours = rewatching ? RewatchHooks.NotWhileRewatchingText : FarWatchShipSafety.StopWatchingFirstHoverText;
            if (!stockReasonShowing || string.IsNullOrEmpty(stockText))
                return ours;
            if (stockText.IndexOf(ours, StringComparison.Ordinal) >= 0)
                return stockText;
            return stockText + "\n" + ours;
        }

        /// <summary>Whether stock's AddAlarm runs; refused (and logged) while blocked.</summary>
        internal static bool RunStockAdd(bool blocked, string typeName)
        {
            if (!blocked)
                return true;
            ParsekLog.InfoRateLimited("FarWatch", "alarm-add-refused-" + (typeName ?? "(none)"),
                "alarm add refused during the far watch type=" + (typeName ?? "(none)") + " (stop watching first)", 5.0);
            return false;
        }
    }
}
