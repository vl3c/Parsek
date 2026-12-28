using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace Parsek.Patches
{
    /// <summary>
    /// The mod Haystack ReContinued, read from version 0.5.7.7: a ship list with its own Go and
    /// Terminate buttons in flight, at the Space Center and in the Tracking Station. The list is
    /// a copy of <c>FlightGlobals.Vessels</c>, Go calls <c>FlightGlobals.SetActiveVessel</c> or
    /// <c>FlightDriver.StartAndFocusVessel</c>, and Terminate repeats the steps of stock's
    /// <c>SpaceTracking.OnVesselDeleteConfirm</c>, so none of the rules Parsek puts on the stock
    /// controls is on their path. The patches below put the same rules there. In the Tracking
    /// Station Go calls stock's <c>SpaceTracking.FlyVessel</c>, which carries them already.
    /// </summary>
    internal static class Haystack
    {
        internal const string Tag = "Haystack";
        internal const string GoLabel = "Haystack Go";

        private static readonly Type Window = AccessTools.TypeByName(HaystackShape.WindowTypeName);
        internal static readonly HaystackShape Shape = Window != null
            ? new HaystackShape(Window, Inner("VesselListController"), Inner("BottomButtons"),
                Inner("ExpandedVesselInfo"), AccessTools.TypeByName(HaystackShape.UtilsTypeName))
            : null;

        private static Type Inner(string name) => Window.GetNestedType(name, BindingFlags.NonPublic | BindingFlags.Public);

        /// <summary>
        /// The Harmony <c>Prepare</c> of each patch class below: false without the mod, which
        /// skips the class without an error, and false with a warning when the mod has another
        /// shape than the version read.
        /// </summary>
        internal static bool Prepare(MethodBase original, MethodBase found, string rule)
        {
            if (Window == null) return false;
            if (original != null) return true; // Harmony's second call, for the found method
            if (found == null)
                ParsekLog.Warn(Tag, "Haystack has another shape than the version read: " + rule + " is off");
            else
                ParsekLog.Info(Tag, "Haystack found: version=" + Window.Assembly.GetName().Version + " rule=" + rule);
            return found != null;
        }
    }

    /// <summary>The members of the mod the patches use; a null one switches its patch off.</summary>
    internal sealed class HaystackShape
    {
        internal const string WindowTypeName = "HaystackReContinued.HaystackContinued";
        internal const string ListTypeName = "HaystackReContinued.HaystackContinued+VesselListController";
        internal const string ButtonsTypeName = "HaystackReContinued.HaystackContinued+BottomButtons";
        internal const string ShipInfoTypeName = "HaystackReContinued.HaystackContinued+ExpandedVesselInfo";
        internal const string UtilsTypeName = "HaystackReContinued.HSUtils";

        internal const string FilterMethod = "removeFilteredVesslesFromList";
        internal const string FetchMethod = "FetchVesselList";
        internal const string CountsField = "vesselTypeCounts";
        internal const string SwitchMethod = "SwitchToVessel";
        internal const string SpaceCenterGoMethod = "SwitchAndFly";
        internal const string GoDisabledMethod = "isFlyButtonDisabled";
        internal const string SelectedMethod = "getSelectedVessel";
        internal const string TerminateMethod = "TerminateVessel";
        internal const string DrawShipMethod = "drawVessel";
        internal const string ShipGetter = "get_currentVessel";
        internal const string DismissMethod = "OnDialogDismiss";

        internal readonly MethodInfo Filter, Fetch, Switch, SpaceCenterGo, GoDisabled, Terminate, DrawShip;
        private readonly MethodInfo selected, ship, dismiss;
        private readonly FieldInfo counts;

        internal HaystackShape(Type window, Type list, Type buttons, Type shipInfo, Type utils)
        {
            counts = Field(list, CountsField, typeof(Dictionary<string, int>));
            Filter = Method(list, FilterMethod, typeof(void), typeof(List<Vessel>));
            Fetch = counts != null ? Method(list, FetchMethod, typeof(void)) : null;
            Switch = Method(window, SwitchMethod, typeof(IEnumerator), typeof(Vessel));
            SpaceCenterGo = Method(utils, SpaceCenterGoMethod, typeof(void), typeof(Vessel));
            selected = Method(buttons, SelectedMethod, typeof(Vessel));
            GoDisabled = selected != null ? Method(buttons, GoDisabledMethod, typeof(bool)) : null;
            ship = Method(shipInfo, ShipGetter, typeof(Vessel));
            dismiss = Method(shipInfo, DismissMethod, typeof(void));
            Terminate = ship != null && dismiss != null
                ? Method(shipInfo, TerminateMethod, typeof(void)) : null;
            DrawShip = Terminate != null ? Method(shipInfo, DrawShipMethod, typeof(void)) : null;
        }

        internal Dictionary<string, int> CountsOf(object list) => (Dictionary<string, int>)counts.GetValue(list);
        internal Vessel SelectedOf(object buttons) => (Vessel)selected.Invoke(buttons, null);
        internal Vessel ShipOf(object shipInfo) => (Vessel)ship.Invoke(shipInfo, null);

        /// <summary>The mod draws no window while its confirm dialog is up; this ends that.</summary>
        internal void Dismiss(object shipInfo) => dismiss.Invoke(shipInfo, null);

        private static FieldInfo Field(Type type, string name, Type fieldType)
        {
            FieldInfo field = type != null ? AccessTools.DeclaredField(type, name) : null;
            return field != null && !field.IsStatic && field.FieldType == fieldType ? field : null;
        }

        private static MethodInfo Method(Type type, string name, Type returns, params Type[] arguments)
        {
            MethodInfo method = type != null ? AccessTools.DeclaredMethod(type, name, arguments) : null;
            return method != null && method.ReturnType == returns ? method : null;
        }
    }

    /// <summary>
    /// The list shows a replay where the Tracking Station's own list does
    /// (<see cref="GhostListHiddenTrackingListPatch"/>) and never the far-watch camera.
    /// </summary>
    internal static class HaystackList
    {
        internal static bool IsKeptOut(Vessel v)
            => !ReferenceEquals(v, null)
               && (GhostListHiddenTrackingListPatch.IsListHiddenGhost(v) || CameraDroneIdentity.IsDrone(v.persistentId, v.id));

        /// <summary>Takes one ship of <paramref name="type"/> out of the counts beside the mod's
        /// type filters. A type with no ship left has no entry, as the mod counts.</summary>
        internal static void TakeOut(Dictionary<string, int> counts, string type)
        {
            if (!counts.TryGetValue(type, out int count)) return;
            if (count > 1) counts[type] = count - 1;
            else counts.Remove(type);
        }

        [HarmonyPatch]
        internal static class FilterPatch
        {
            static bool Prepare(MethodBase original) => Haystack.Prepare(original, Haystack.Shape?.Filter, "ship list");
            static MethodBase TargetMethod() => Haystack.Shape.Filter;

            // The mod's own copy of the vessel list, never FlightGlobals.Vessels.
            static void Postfix(List<Vessel> __0)
            {
                if (__0 == null || ParsekGameModeGate.CheckInert("HaystackList.FilterPatch")) return; // S9 game-mode gate
                int removed = __0.RemoveAll(IsKeptOut);
                if (removed > 0)
                    ParsekLog.VerboseRateLimited(Haystack.Tag, "haystack-list",
                        $"Haystack list: rows={__0.Count} keptOut={removed}", 30.0);
            }
        }

        [HarmonyPatch]
        internal static class CountPatch
        {
            static bool Prepare(MethodBase original) => Haystack.Prepare(original, Haystack.Shape?.Fetch, "ship counts");
            static MethodBase TargetMethod() => Haystack.Shape.Fetch;

            static void Postfix(object __instance)
            {
                if (ParsekGameModeGate.CheckInert("HaystackList.CountPatch")) return; // S9 game-mode gate
                List<Vessel> all = FlightGlobals.Vessels;
                Dictionary<string, int> counts = all != null ? Haystack.Shape.CountsOf(__instance) : null;
                for (int i = 0; counts != null && i < all.Count; i++)
                    if (IsKeptOut(all[i]))
                        TakeOut(counts, all[i].vesselType.ToString());
            }
        }
    }

    /// <summary>
    /// The Go button. In flight it takes the rules of Kerbal Engineer's "Switch to Target"
    /// (<see cref="KerbalEngineerSwitch"/>), which switches with the same call; at the Space
    /// Center those of the alarm dialog's Jump (<see cref="AlarmJumpSwitchPatch"/>), which saves
    /// and flies by the ship's place in the live list as this button does. The button is grey
    /// where a press would be refused.
    /// </summary>
    internal static class HaystackGo
    {
        private static bool cacheValid;
        private static uint cachedPid;
        private static int cachedVersion;
        private static float cachedAt;
        private static bool cachedRefused;

        internal static bool IsRefusal(KerbalEngineerSwitch.PressPath route)
            => route == KerbalEngineerSwitch.PressPath.RefuseRewatch || route == KerbalEngineerSwitch.PressPath.RefuseReFly;

        /// <summary>Whether a press on <paramref name="target"/> is refused in this scene, asked
        /// again once a second: the button is drawn several times a frame.</summary>
        private static bool IsRefusedNow(Vessel target)
        {
            uint pid = target.persistentId;
            int version = RecordingStore.StateVersion;
            float now = AlarmAppSwitchTo.ReadRealtimeCore();
            if (!AlarmAppSwitchTo.NeedsReevaluation(cacheValid, cachedPid, cachedVersion, cachedAt, pid, version, now))
                return cachedRefused;
            bool before = cacheValid && cachedPid == pid && cachedRefused;
            cachedRefused = HighLogic.LoadedSceneIsFlight
                ? IsRefusal(KerbalEngineerSwitch.DecideLive(target, ReFlySwitchGate.PathHaystack, log: false))
                : AlarmAppSwitchTo.Refuses(AlarmJumpSwitchPatch.DecideLive(pid, true,
                    ClaimedVesselDisposalGate.LiveGuidOf(target), false, false,
                    ReFlySwitchGate.PathHaystack, Haystack.GoLabel, out _));
            cacheValid = true;
            cachedPid = pid;
            cachedVersion = version;
            cachedAt = now;
            if (cachedRefused != before)
                ParsekLog.Info(Haystack.Tag, $"{Haystack.GoLabel} grey={cachedRefused} targetPid={pid} scene={HighLogic.LoadedScene}");
            return cachedRefused;
        }

        [HarmonyPatch]
        internal static class MarkPatch
        {
            static bool Prepare(MethodBase original) => Haystack.Prepare(original, Haystack.Shape?.GoDisabled, "Go button mark");
            static MethodBase TargetMethod() => Haystack.Shape.GoDisabled;

            static void Postfix(object __instance, ref bool __result)
            {
                if (__result || ParsekGameModeGate.CheckInert("HaystackGo.MarkPatch")) return; // S9 game-mode gate
                Vessel target = Haystack.Shape.SelectedOf(__instance);
                if (target != null)
                    __result = IsRefusedNow(target);
            }
        }

        /// <summary>
        /// The mod switches from a coroutine, one physics step after the press; in flight its
        /// coroutine is replaced by one that waits the same step and asks the rules first.
        /// </summary>
        [HarmonyPatch]
        internal static class FlightPatch
        {
            static bool Prepare(MethodBase original) => Haystack.Prepare(original, Haystack.Shape?.Switch, "Go in flight");
            static MethodBase TargetMethod() => Haystack.Shape.Switch;

            static bool Prefix(Vessel __0, ref IEnumerator __result)
            {
                if (!HighLogic.LoadedSceneIsFlight) return true;
                if (ParsekGameModeGate.CheckInert("HaystackGo.FlightPatch")) return true; // S9 game-mode gate
                __result = SwitchByTheRules(__0);
                return false;
            }
        }

        private static IEnumerator SwitchByTheRules(Vessel target)
        {
            yield return new WaitForFixedUpdate();
            if (target == null || !HighLogic.LoadedSceneIsFlight) yield break; // gone since the press

            KerbalEngineerSwitch.PressPath route = KerbalEngineerSwitch.DecideLive(target, ReFlySwitchGate.PathHaystack);
            uint pid = target.persistentId;
            Guid intent = Guid.Empty;
            bool switches = route == KerbalEngineerSwitch.PressPath.LeaveToMod
                || (route == KerbalEngineerSwitch.PressPath.FlightGates
                    && MapFocusObjectOnSelectPatch.PrepareOwnedVesselSwitch(
                        target, ReFlySwitchGate.PathHaystack, Haystack.GoLabel, out intent));
            ParsekLog.Info(Haystack.Tag,
                $"{Haystack.GoLabel} targetPid={pid} route={route} modSwitches={switches} intentArmed={intent != Guid.Empty}");
            if (!switches) yield break;
            try
            {
                FlightGlobals.SetActiveVessel(target);
            }
            finally
            {
                if (intent != Guid.Empty)
                    MapFocusObjectOnSelectPatch.ClearUnconsumedIntent(intent, Haystack.GoLabel);
            }
        }

        [HarmonyPatch]
        internal static class SpaceCenterPatch
        {
            static bool Prepare(MethodBase original) => Haystack.Prepare(original, Haystack.Shape?.SpaceCenterGo, "Go at the Space Center");
            static MethodBase TargetMethod() => Haystack.Shape.SpaceCenterGo;

            static bool Prefix(Vessel __0)
            {
                Vessel target = __0;
                if (target == null || ParsekGameModeGate.CheckInert("HaystackGo.SpaceCenterPatch")) return true; // S9 game-mode gate
                // The mod refuses an unowned object with its own message: nothing to prepare.
                if (target.DiscoveryInfo.Level != DiscoveryLevels.Owned) return true;

                uint pid = target.persistentId;
                AlarmJumpSwitchPatch.JumpDecision decision = AlarmJumpSwitchPatch.DecideLive(pid, true,
                    ClaimedVesselDisposalGate.LiveGuidOf(target), false, true,
                    ReFlySwitchGate.PathHaystack, Haystack.GoLabel, out GhostChain claiming);
                ParsekLog.Info(Haystack.Tag,
                    $"{Haystack.GoLabel} scene={HighLogic.LoadedScene} targetPid={pid} decision={decision}");
                if (decision == AlarmJumpSwitchPatch.JumpDecision.RefuseClaimed)
                    ClaimedVesselDisposalGate.LogBlocked(Haystack.GoLabel, pid, target.vesselName, claiming);
                if (AlarmAppSwitchTo.Refuses(decision)) return false;

                AlarmJumpSwitchPatch.PrepareNonFlightSwitch(pid, Haystack.GoLabel);
                return true;
            }
        }
    }

    /// <summary>
    /// The Terminate button. What a terminate does to a recording is
    /// <c>ParsekScenario.OnVesselTerminated</c>'s, from the event the mod fires as stock does.
    /// Here are the ships it is not offered for: those the Tracking Station does not terminate
    /// either, and, since this button also exists in flight, the ship the player left for a watch.
    /// A refused ship has no button, as the mod does it for the ship being flown.
    /// </summary>
    internal static class HaystackTerminate
    {
        internal enum Refusal
        {
            None,
            /// <summary>A replay or the far-watch camera: no ship of the game.</summary>
            Replay,
            /// <summary>A Mission Rewatch changes nothing in the game (design-mission-rewatch.md 2).</summary>
            Rewatch,
            /// <summary>The player's own ship, which is not the active one during a far watch.</summary>
            OwnShipDuringWatch,
            /// <summary>A Re-Fly changes only its own ship (<see cref="ReFlySwitchGate"/>).</summary>
            ReFly,
            /// <summary>A committed later flight needs the ship (<see cref="ClaimedVesselDisposalGate"/>).</summary>
            Claimed,
        }

        private static bool cacheValid;
        private static uint cachedPid;
        private static int cachedVersion;
        private static float cachedAt;
        private static Refusal cachedRefusal;

        internal static Refusal Decide(bool replay, bool rewatch, bool ownShipDuringWatch, bool reFlyRefused, Func<bool> claimed)
        {
            if (replay) return Refusal.Replay;
            if (rewatch) return Refusal.Rewatch;
            if (ownShipDuringWatch) return Refusal.OwnShipDuringWatch;
            if (reFlyRefused) return Refusal.ReFly;
            return claimed() ? Refusal.Claimed : Refusal.None;
        }

        private static Refusal DecideLive(Vessel ship, out GhostChain claiming)
        {
            uint pid = ship.persistentId;
            GhostChain chain = null;
            Refusal refusal = Decide(
                GhostMapPresence.IsGhostOrDroneVessel(pid),
                RewatchMapFocusGate.VisitTreeId() != null,
                CameraDroneIdentity.Exists && pid == CameraDroneIdentity.ShipPid,
                ReFlySwitchGate.IsRefused(pid, ReFlySwitchGate.PathHaystack, false),
                () => ClaimedVesselDisposalGate.IsHeldLive(ship, "Haystack Terminate", out chain));
            claiming = chain;
            return refusal;
        }

        /// <summary>In place of the mod's <c>ship != FlightGlobals.ActiveVessel</c>, which decides
        /// whether the button is drawn. Asked again once a second.</summary>
        internal static bool ShowsButton(UnityEngine.Object ship, UnityEngine.Object active)
        {
            if (ship == active) return false;
            var vessel = ship as Vessel;
            if (vessel == null || ParsekGameModeGate.CheckInert("HaystackTerminate.ShowsButton")) return true; // S9 game-mode gate
            uint pid = vessel.persistentId;
            int version = RecordingStore.StateVersion;
            float now = AlarmAppSwitchTo.ReadRealtimeCore();
            if (AlarmAppSwitchTo.NeedsReevaluation(cacheValid, cachedPid, cachedVersion, cachedAt, pid, version, now))
            {
                Refusal before = cacheValid && cachedPid == pid ? cachedRefusal : Refusal.None;
                cachedRefusal = DecideLive(vessel, out _);
                cacheValid = true;
                cachedPid = pid;
                cachedVersion = version;
                cachedAt = now;
                if (cachedRefusal != before)
                    ParsekLog.Info(Haystack.Tag, $"Haystack Terminate button shown={cachedRefusal == Refusal.None} targetPid={pid} refusal={cachedRefusal}");
            }
            return cachedRefusal == Refusal.None;
        }

        [HarmonyPatch]
        internal static class ButtonPatch
        {
            static bool Prepare(MethodBase original) => Haystack.Prepare(original, Haystack.Shape?.DrawShip, "Terminate button mark");
            static MethodBase TargetMethod() => Haystack.Shape.DrawShip;
            static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) => ReplaceCheck(instructions);
        }

        /// <summary>Puts <see cref="ShowsButton"/> in place of the comparison with the active
        /// vessel; code without exactly one such comparison is left as it is.</summary>
        internal static List<CodeInstruction> ReplaceCheck(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo active = AccessTools.PropertyGetter(typeof(FlightGlobals), nameof(FlightGlobals.ActiveVessel));
            MethodInfo differs = AccessTools.Method(typeof(UnityEngine.Object), "op_Inequality");
            var code = new List<CodeInstruction>(instructions);
            int at = -1, found = 0;
            for (int i = 1; i < code.Count; i++)
                if (code[i].Calls(differs) && code[i - 1].Calls(active))
                {
                    at = i;
                    found++;
                }
            if (found == 1)
            {
                code[at].opcode = OpCodes.Call;
                code[at].operand = AccessTools.Method(typeof(HaystackTerminate), nameof(ShowsButton));
            }
            else
            {
                ParsekLog.Warn(Haystack.Tag, $"Haystack's Terminate button is not marked: comparisons found={found}, expected 1");
            }
            return code;
        }

        [HarmonyPatch]
        internal static class ConfirmPatch
        {
            static bool Prepare(MethodBase original) => Haystack.Prepare(original, Haystack.Shape?.Terminate, "Terminate");
            static MethodBase TargetMethod() => Haystack.Shape.Terminate;

            static bool Prefix(object __instance)
            {
                if (ParsekGameModeGate.CheckInert("HaystackTerminate.ConfirmPatch")) return true; // S9 game-mode gate
                Vessel ship = Haystack.Shape.ShipOf(__instance);
                GhostChain claiming = null;
                // The ship can go while the dialog is up: the mod would fail on it with its window hidden.
                Refusal refusal = ship != null ? DecideLive(ship, out claiming) : Refusal.None;
                bool runs = ship != null && ship != FlightGlobals.ActiveVessel && refusal == Refusal.None;
                uint pid = ship != null ? ship.persistentId : 0u;
                ParsekLog.Info(Haystack.Tag,
                    $"Haystack Terminate confirmed targetPid={pid} scene={HighLogic.LoadedScene} refusal={refusal} runs={runs}");
                if (runs) return true;
                if (refusal == Refusal.Claimed)
                    ClaimedVesselDisposalGate.LogBlocked("Haystack Terminate", pid, ship.vesselName, claiming);
                Haystack.Shape.Dismiss(__instance);
                return false;
            }
        }
    }
}
