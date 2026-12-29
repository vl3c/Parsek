using System;
using System.Globalization;
using System.Runtime.CompilerServices;
using HarmonyLib;
using KSP.UI;
using UnityEngine;
using UnityEngine.UI;

namespace Parsek.Patches
{
    /// <summary>
    /// The stock Alarm Clock's fire dialog has a Jump button that switches to the alarm's
    /// vessel (GC-13). Decompiled <c>AlarmClockMessageDialog.OnJump</c> (KSP 1.12.5): in FLIGHT
    /// it calls <c>FlightGlobals.SetActiveVessel(alarm.Vessel)</c>; in any other scene it calls
    /// <c>GamePersistence.SaveGame("persistent", ...)</c> and then
    /// <c>FlightDriver.StartAndFocusVessel("persistent", FlightGlobals.Vessels.IndexOf(alarm.Vessel))</c>,
    /// the same save-and-index switch as the Tracking Station's Fly. <c>Spawn</c> shows the
    /// button whenever the alarm's pid is a live vessel other than the active one.
    ///
    /// <para>
    /// None of Parsek's switch patches sits on that path, so the Prefix routes it through
    /// the same rules as the stock controls it imitates:
    /// a ghost map vessel is never flown (an alarm set on a ghost's orbit node);
    /// during a Re-Fly session only the session's vessels are reachable
    /// (<see cref="ReFlySwitchGate"/>, design section 2.12 Rule 3);
    /// in FLIGHT the switch takes the map Switch-To gates
    /// (<see cref="MapFocusObjectOnSelectPatch.PrepareOwnedVesselSwitch"/>: the pre-switch
    /// Merge / Discard dialog and the intent arm), because stock switches with the same
    /// <c>SetActiveVessel</c>;
    /// outside FLIGHT a vessel a committed future flight holds is not flown
    /// (<see cref="ClaimedVesselDisposalGate"/>, the Fly gate of the Tracking Station and the
    /// KSC marker, owner ruling 2026-11-30; in FLIGHT the flight load already ghosted it, so
    /// stock shows no Jump for it);
    /// outside FLIGHT the ghosts are stripped from the live list before stock's
    /// <c>IndexOf</c> + save (the saved file never holds them, so a ghost ahead of the target
    /// would land the player in the wrong vessel) and the scene's Fly intent is armed, as the
    /// Tracking Station and KSC marker Fly patches do.
    /// </para>
    ///
    /// <para>
    /// The <c>Spawn</c> Postfix hides the button for an alarm the Prefix would refuse (stock's
    /// own way of saying the button does not apply), so the mark and the block read the same
    /// predicate.
    /// </para>
    /// </summary>
    [HarmonyPatch(typeof(AlarmClockMessageDialog), "OnJump")]
    internal static class AlarmJumpSwitchPatch
    {
        internal const string Tag = "AlarmJump";
        internal const string IntentLabel = "Alarm Jump";

        internal enum JumpDecision
        {
            LeaveToStock,
            RefuseGhost,
            RefuseReFly,
            /// <summary>Outside FLIGHT, the vessel is held by a committed future flight
            /// (todo FLY-GATE-CLAIMED-VESSEL): the Jump is the same save-and-index Fly as the
            /// Tracking Station's, which is greyed for it.</summary>
            RefuseClaimed,
        }

        /// <summary>Pure: what a Jump to the alarm's vessel may do.</summary>
        internal static JumpDecision Decide(bool targetIsGhost, bool reFlyRefused, bool claimedHeld = false)
        {
            if (targetIsGhost) return JumpDecision.RefuseGhost;
            if (reFlyRefused) return JumpDecision.RefuseReFly;
            if (claimedHeld) return JumpDecision.RefuseClaimed;
            return JumpDecision.LeaveToStock;
        }

        /// <summary>
        /// Pure: the Fly intent a non-FLIGHT Jump arms, mirroring the scene's own Fly control.
        /// False for a scene with no Fly intent (the editor, the main menu).
        /// </summary>
        internal static bool TryMapSceneToIntent(
            GameScenes scene, out StockActionType action, out StockActionSourceScene source)
        {
            switch (scene)
            {
                case GameScenes.TRACKSTATION:
                    action = StockActionType.TrackingStationFly;
                    source = StockActionSourceScene.TrackingStation;
                    return true;
                case GameScenes.SPACECENTER:
                    action = StockActionType.KscMarkerFly;
                    source = StockActionSourceScene.SpaceCenter;
                    return true;
                default:
                    action = StockActionType.TrackingStationFly;
                    source = StockActionSourceScene.TrackingStation;
                    return false;
            }
        }

        internal static AlarmTypeBase ReadAlarm(AlarmClockMessageDialog dialog)
        {
            if (dialog == null) return null;
            try
            {
                return Traverse.Create(dialog).Field("alarm").GetValue<AlarmTypeBase>();
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, $"Alarm read failed: {ex.GetType().Name}: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// The live decision for <paramref name="targetPid"/>. Outside FLIGHT
        /// (<paramref name="inFlight"/> false) a <paramref name="target"/> a committed future
        /// flight holds is refused by the Fly gate's own predicate
        /// (<see cref="ClaimedVesselDisposalGate.IsHeldLive"/>); <paramref name="claiming"/> is
        /// its chain.
        /// </summary>
        internal static JumpDecision DecideLive(uint targetPid, Vessel target, bool inFlight, bool log,
            out GhostChain claiming)
        {
            bool live = target != null;
            return DecideLive(targetPid, live, live ? ClaimedVesselDisposalGate.LiveGuidOf(target) : null,
                inFlight, log, out claiming);
        }

        /// <summary>
        /// <see cref="DecideLive(uint, Vessel, bool, bool, out GhostChain)"/> over the target's
        /// launch guid; <paramref name="targetIsLive"/> false skips the claimed-vessel check.
        /// </summary>
        internal static JumpDecision DecideLive(uint targetPid, bool targetIsLive, string targetGuid,
            bool inFlight, bool log, out GhostChain claiming)
        {
            return DecideLive(targetPid, targetIsLive, targetGuid, inFlight, log,
                ReFlySwitchGate.PathAlarmJump, "Alarm Jump", out claiming);
        }

        /// <summary>
        /// The same decision for another stock switch of the alarm's shape (the debug console's
        /// <c>/switch</c>, <see cref="ConsoleSwitchCommandPatch"/>): <paramref name="reFlyPath"/>
        /// names it to the Re-Fly gate and <paramref name="site"/> to the claimed-vessel check.
        /// </summary>
        internal static JumpDecision DecideLive(uint targetPid, bool targetIsLive, string targetGuid,
            bool inFlight, bool log, string reFlyPath, string site, out GhostChain claiming)
        {
            claiming = null;
            bool ghost = GhostMapPresence.IsGhostOrDroneVessel(targetPid);
            bool refused = !ghost
                && ReFlySwitchGate.IsRefused(targetPid, reFlyPath, log);
            bool held = !ghost && !refused && !inFlight && targetIsLive
                && ClaimedVesselDisposalGate.IsHeldLive(targetPid, targetGuid, site, out claiming);
            return Decide(ghost, refused, held);
        }

        static bool Prefix(AlarmClockMessageDialog __instance, out Guid __state)
        {
            __state = default(Guid);
            if (ParsekGameModeGate.CheckInert("AlarmJumpSwitchPatch.Prefix")) return true; // S9 game-mode gate

            AlarmTypeBase alarm = ReadAlarm(__instance);
            Vessel target = alarm != null ? alarm.Vessel : null;
            if (target == null)
                return true; // stock logs its own "Vessel reference is null" and returns

            uint pid = target.persistentId;
            bool inFlight = HighLogic.LoadedSceneIsFlight;
            // In FLIGHT the shared Switch-To gates run the Re-Fly refusal (and log it) below.
            JumpDecision decision = DecideLive(pid, target, inFlight, !inFlight, out GhostChain claiming);
            if (decision == JumpDecision.RefuseGhost)
            {
                ParsekLog.Info(Tag,
                    $"Jump refused: alarm vessel is a ghost map vessel pid={pid} " +
                    $"name='{target.vesselName}' scene={HighLogic.LoadedScene}");
                return false;
            }
            if (!inFlight && decision == JumpDecision.RefuseReFly)
                return false;
            if (decision == JumpDecision.RefuseClaimed)
            {
                ClaimedVesselDisposalGate.LogBlocked("Alarm Jump (" + HighLogic.LoadedScene + ")",
                    pid, target.vesselName, claiming);
                return false;
            }

            if (inFlight)
            {
                bool runStock = MapFocusObjectOnSelectPatch.PrepareOwnedVesselSwitch(
                    target, ReFlySwitchGate.PathAlarmJump, IntentLabel, out __state);
                ParsekLog.Info(Tag,
                    $"Jump in FLIGHT targetPid={pid} runStock={runStock} " +
                    $"intentArmed={__state != Guid.Empty}");
                return runStock;
            }

            PrepareNonFlightSwitch(pid, IntentLabel);
            return true;
        }

        /// <summary>
        /// The non-FLIGHT half of a stock alarm switch (the dialog's Jump, the Alarm Clock app's
        /// Switch To): both save and fly by <c>FlightGlobals.Vessels.IndexOf</c>, like the
        /// Tracking Station's Fly, so the ghosts leave the live list first and the scene's Fly
        /// intent is armed for the target. <paramref name="label"/> names the control in the log.
        /// Returns the armed intent's id, or empty.
        /// </summary>
        internal static Guid PrepareNonFlightSwitch(uint pid, string label)
        {
            GhostMapPresence.RemoveAllGhostVesselsBeforeStockFly(pid);

            StockActionType action;
            StockActionSourceScene source;
            var scenario = ParsekScenario.Instance;
            if (!TryMapSceneToIntent(HighLogic.LoadedScene, out action, out source))
            {
                ParsekLog.Info(Tag,
                    $"{label} from scene={HighLogic.LoadedScene} targetPid={pid}: ghosts stripped, no Fly intent for this scene");
                return Guid.Empty;
            }
            if (scenario == null)
            {
                ParsekLog.Warn(Tag,
                    $"{label} intent not armed: ParsekScenario.Instance is null targetPid={pid}");
                return Guid.Empty;
            }
            var marker = new StockActionIntentMarker
            {
                IntentId = Guid.NewGuid(),
                Action = action,
                TargetVesselPersistentId = pid,
                SourceScene = source,
                CapturedRealtime = Time.realtimeSinceStartup,
                CapturedUT = Planetarium.fetch != null ? Planetarium.GetUniversalTime() : 0.0,
                ProcessSessionId = ParsekProcess.ProcessSessionId,
            };
            scenario.ArmStockActionIntent(marker);
            ParsekLog.Info(Tag,
                $"{label} intent armed: intentId={marker.IntentId:D} action={marker.Action} " +
                $"targetPid={pid} sourceScene={marker.SourceScene} " +
                $"capturedUT={marker.CapturedUT.ToString("R", CultureInfo.InvariantCulture)}");
            return marker.IntentId;
        }

        static void Postfix(Guid __state)
        {
            // Only a FLIGHT Jump hands back an intent id; a non-FLIGHT Jump leaves the scene,
            // and its marker lives as long as that FLIGHT load, like a TS Fly marker.
            if (__state == Guid.Empty) return;
            MapFocusObjectOnSelectPatch.ClearUnconsumedIntent(__state, IntentLabel);
        }
    }

    /// <summary>
    /// Hides the alarm dialog's Jump button for an alarm whose Jump
    /// <see cref="AlarmJumpSwitchPatch"/> would refuse (stock already hides it when the
    /// vessel is not live or is the active one).
    /// </summary>
    [HarmonyPatch(typeof(AlarmClockMessageDialog), "Spawn")]
    internal static class AlarmJumpButtonMarkPatch
    {
        static void Postfix(AlarmClockMessageDialog __result)
        {
            if (ParsekGameModeGate.CheckInert("AlarmJumpButtonMarkPatch.Postfix")) return; // S9 game-mode gate
            if (__result == null) return;
            AlarmTypeBase alarm = AlarmJumpSwitchPatch.ReadAlarm(__result);
            if (alarm == null || alarm.vesselId == 0u) return;

            // Mission Rewatch (design-mission-rewatch.md 2): a Jump switches vessels, which a
            // rewatch never does, so it is hidden for every alarm (the press is refused too).
            bool rewatch = RewatchMissionOnly.GreysAlarmSwitch(RewatchMapFocusGate.VisitTreeId() != null, true);
            var decision = rewatch
                ? AlarmJumpSwitchPatch.JumpDecision.LeaveToStock
                : AlarmJumpSwitchPatch.DecideLive(alarm.vesselId, alarm.Vessel,
                    HighLogic.LoadedSceneIsFlight, false, out _);
            if (!rewatch && decision == AlarmJumpSwitchPatch.JumpDecision.LeaveToStock) return;

            try
            {
                Component button = Traverse.Create(__result).Field("jumpButton").GetValue<Component>();
                if (button != null)
                    button.gameObject.SetActive(false);
                if (rewatch)
                    ParsekLog.Info(RewatchDecisions.Tag,
                        $"Alarm Jump hidden alarmVesselPid={alarm.vesselId} buttonFound={button != null}: " +
                        "no vessel switch in a rewatch");
                else
                    ParsekLog.Info(AlarmJumpSwitchPatch.Tag,
                        $"Jump button hidden: decision={decision} alarmVesselPid={alarm.vesselId} " +
                        $"buttonFound={button != null}");
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(AlarmJumpSwitchPatch.Tag,
                    $"Jump button hide failed: {ex.GetType().Name}: {ex.Message} alarmVesselPid={alarm.vesselId}");
            }
        }
    }

    /// <summary>
    /// The Alarm Clock app's Switch To button (todo FLY-GATE-CLAIMED-VESSEL). Decompiled
    /// <c>KSP.UI.AlarmClockUIFrame.OnSwitchTo</c> (KSP 1.12.5): in FLIGHT it calls
    /// <c>FlightGlobals.SetActiveVessel(selectedAlarm.Vessel)</c>; in any other scene it calls
    /// <c>GamePersistence.SaveGame("persistent", ...)</c> and then
    /// <c>FlightDriver.StartAndFocusVessel("persistent", FlightGlobals.Vessels.IndexOf(selectedAlarm.Vessel))</c>,
    /// the alarm dialog's non-FLIGHT Jump. So outside FLIGHT it takes the Jump's rules
    /// (<see cref="AlarmJumpSwitchPatch.DecideLive(uint, Vessel, bool, bool, out GhostChain)"/>:
    /// a ghost map vessel, a vessel the Re-Fly session does not own and a vessel a committed
    /// future flight holds are refused) and, when it proceeds, the Jump's ghost strip and Fly
    /// intent (<see cref="AlarmJumpSwitchPatch.PrepareNonFlightSwitch"/>). The FLIGHT branch is
    /// left to stock: a held vessel is already ghosted there.
    /// </summary>
    internal static class AlarmAppSwitchTo
    {
        internal const string Label = "Alarm app Switch To";

        /// <summary>The mark's tooltip surface name (the GC-2 surface family).</summary>
        internal const string Surface = "Claimed vessel Alarm app Switch To";

        /// <summary>Seconds a mark decision is reused while the same alarm stays selected
        /// and the committed list does not change (stock re-enables the button every frame;
        /// the held check walks every committed tree).</summary>
        internal const float RecheckSeconds = 1f;

        private static readonly AccessTools.FieldRef<AlarmClockUIFrame, AlarmTypeBase> SelectedAlarmRef =
            AccessTools.FieldRefAccess<AlarmClockUIFrame, AlarmTypeBase>("selectedAlarm");

        internal static AlarmTypeBase ReadSelectedAlarm(AlarmClockUIFrame frame)
        {
            if (frame == null) return null;
            try
            {
                return SelectedAlarmRef(frame);
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(AlarmJumpSwitchPatch.Tag, "alarm-app-selected-read-failed",
                    $"Alarm app selectedAlarm read failed: {ex.GetType().Name}: {ex.Message}");
                return null;
            }
        }

        /// <summary>Pure: true when Switch To is refused (and its button greyed) for the decision.</summary>
        internal static bool Refuses(AlarmJumpSwitchPatch.JumpDecision decision)
            => decision != AlarmJumpSwitchPatch.JumpDecision.LeaveToStock;

        /// <summary>
        /// Pure: whether the mark must decide again: nothing cached, another alarm vessel, a
        /// changed committed list, the recheck interval passed, or the clock went back.
        /// </summary>
        internal static bool NeedsReevaluation(bool cached, uint cachedPid, int cachedVersion, float cachedAt,
            uint pid, int version, float now)
        {
            if (!cached) return true;
            if (cachedPid != pid || cachedVersion != version) return true;
            return now < cachedAt || now - cachedAt >= RecheckSeconds;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static float ReadRealtimeCore() => Time.realtimeSinceStartup;
    }

    /// <summary>The Alarm Clock app's Switch To click-block outside FLIGHT (see <see cref="AlarmAppSwitchTo"/>).</summary>
    [HarmonyPatch(typeof(AlarmClockUIFrame), "OnSwitchTo")]
    internal static class AlarmAppSwitchToPatch
    {
        static bool Prefix(AlarmClockUIFrame __instance)
        {
            if (ParsekGameModeGate.CheckInert("AlarmAppSwitchToPatch.Prefix")) return true; // S9 game-mode gate
            if (__instance == null || HighLogic.LoadedSceneIsFlight) return true;

            AlarmTypeBase alarm = AlarmAppSwitchTo.ReadSelectedAlarm(__instance);
            Vessel target = alarm != null ? alarm.Vessel : null;
            if (target == null)
                return true; // stock logs its own "Vessel reference is null" and returns

            uint pid = target.persistentId;
            AlarmJumpSwitchPatch.JumpDecision decision =
                AlarmJumpSwitchPatch.DecideLive(pid, target, false, true, out GhostChain claiming);
            switch (decision)
            {
                case AlarmJumpSwitchPatch.JumpDecision.RefuseGhost:
                    ParsekLog.Info(AlarmJumpSwitchPatch.Tag,
                        $"{AlarmAppSwitchTo.Label} refused: alarm vessel is a ghost map vessel pid={pid} " +
                        $"name='{target.vesselName}' scene={HighLogic.LoadedScene}");
                    return false;
                case AlarmJumpSwitchPatch.JumpDecision.RefuseReFly:
                    return false; // ReFlySwitchGate logged the refusal
                case AlarmJumpSwitchPatch.JumpDecision.RefuseClaimed:
                    ClaimedVesselDisposalGate.LogBlocked(
                        AlarmAppSwitchTo.Label + " (" + HighLogic.LoadedScene + ")",
                        pid, target.vesselName, claiming);
                    return false;
            }

            AlarmJumpSwitchPatch.PrepareNonFlightSwitch(pid, AlarmAppSwitchTo.Label);
            return true;
        }
    }

    /// <summary>
    /// The mark paired with <see cref="AlarmAppSwitchToPatch"/>: stock's
    /// <c>EnableActionButtons</c> (every frame while an alarm is selected) makes Switch To
    /// interactable for any alarm with a vessel; outside FLIGHT it is greyed again for an
    /// alarm whose Switch To would be refused, with the hold sentence on its tooltip for a
    /// held vessel (a ghost or a Re-Fly refusal is greyed alone, as the dialog's Jump is hidden
    /// alone).
    /// </summary>
    [HarmonyPatch(typeof(AlarmClockUIFrame), "EnableActionButtons")]
    internal static class AlarmAppSwitchToMarkPatch
    {
        private static bool cacheValid;
        private static uint cachedPid;
        private static int cachedVersion;
        private static float cachedAt;
        private static AlarmJumpSwitchPatch.JumpDecision cachedDecision;
        private static GhostChain cachedClaiming;

        static void Postfix(AlarmClockUIFrame __instance)
        {
            if (ParsekGameModeGate.CheckInert("AlarmAppSwitchToMarkPatch.Postfix")) return; // S9 game-mode gate
            if (__instance == null) return;
            Button button = __instance.switchToAlarmButton;
            if (button == null) return;

            // Mission Rewatch (design-mission-rewatch.md 2): Switch To switches vessels, which a
            // rewatch never does; greyed for every alarm with a vessel, the reason on its tooltip.
            if (RewatchMapFocusGate.VisitTreeId() != null)
            {
                AlarmTypeBase selected = AlarmAppSwitchTo.ReadSelectedAlarm(__instance);
                bool grey = RewatchMissionOnly.GreysAlarmSwitch(true, selected != null && selected.vesselId != 0u);
                if (grey)
                {
                    button.interactable = false;
                    ParsekLog.VerboseRateLimited(RewatchDecisions.Tag, "alarm-app-switch-greyed",
                        $"{AlarmAppSwitchTo.Label} greyed alarmVesselPid={selected.vesselId}: no vessel switch in a rewatch", 5.0);
                }
                StockUiReasonTooltip.Sync(button, grey, grey ? CameraDroneIdentity.NotWhileRewatchingText : null,
                    __instance, AlarmAppSwitchTo.Surface);
                return;
            }

            AlarmTypeBase alarm = HighLogic.LoadedSceneIsFlight ? null : AlarmAppSwitchTo.ReadSelectedAlarm(__instance);
            if (alarm == null || alarm.vesselId == 0u)
            {
                StockUiReasonTooltip.Sync(button, false, null, __instance, AlarmAppSwitchTo.Surface);
                return;
            }

            uint pid = alarm.vesselId;
            int version = RecordingStore.StateVersion;
            float now = AlarmAppSwitchTo.ReadRealtimeCore();
            if (AlarmAppSwitchTo.NeedsReevaluation(cacheValid, cachedPid, cachedVersion, cachedAt, pid, version, now))
            {
                bool wasRefused = cacheValid && cachedPid == pid && AlarmAppSwitchTo.Refuses(cachedDecision);
                Vessel target = alarm.Vessel;
                cachedDecision = AlarmJumpSwitchPatch.DecideLive(pid, target, false, false, out cachedClaiming);
                cacheValid = true;
                cachedPid = pid;
                cachedVersion = version;
                cachedAt = now;
                if (AlarmAppSwitchTo.Refuses(cachedDecision) && !wasRefused)
                {
                    if (cachedDecision == AlarmJumpSwitchPatch.JumpDecision.RefuseClaimed)
                        ClaimedVesselDisposalGate.LogBlocked(AlarmAppSwitchTo.Label + " (greyed)",
                            pid, target != null ? target.vesselName : alarm.vesselName, cachedClaiming);
                    else
                        ParsekLog.Info(AlarmJumpSwitchPatch.Tag,
                            $"{AlarmAppSwitchTo.Label} greyed: decision={cachedDecision} alarmVesselPid={pid}");
                }
            }

            bool refused = AlarmAppSwitchTo.Refuses(cachedDecision);
            if (refused)
                button.interactable = false;
            string why = cachedDecision == AlarmJumpSwitchPatch.JumpDecision.RefuseClaimed
                ? ClaimedVesselDisposalGate.HoldSentence(cachedClaiming)
                : null;
            StockUiReasonTooltip.Sync(button, why != null, why, __instance, AlarmAppSwitchTo.Surface);
        }
    }

    /// <summary>Stock greys Switch To with no alarm selected; the hold reason goes with it.</summary>
    [HarmonyPatch(typeof(AlarmClockUIFrame), "DisableActionButtons")]
    internal static class AlarmAppSwitchToClearPatch
    {
        static void Postfix(AlarmClockUIFrame __instance)
        {
            if (__instance == null || __instance.switchToAlarmButton == null) return;
            StockUiReasonTooltip.Sync(__instance.switchToAlarmButton, false, null, __instance,
                AlarmAppSwitchTo.Surface);
        }
    }
}
