using System;
using System.Globalization;
using HarmonyLib;
using KSP.UI.Screens.Mapview.MapContextMenuOptions;

namespace Parsek
{
    /// <summary>
    /// The live half of the Mission Rewatch map rule (docs/dev/design-mission-rewatch.md 2 and
    /// 8 row 2; owner ruling 2026-12-01 18:14Z: no focus on other bodies or vessels by Tab or a
    /// double-click): classifies a map focus target and asks the pure
    /// <see cref="RewatchMissionOnly.DecideMapFocus"/>. Everything is allowed outside the visit.
    /// </summary>
    // It reads the ghost registry, the committed list and the far watch only through
    // RewatchHooks (installed by the rewatch session), so it references nothing in the type knot.
    internal static class RewatchMapFocusGate
    {
        private static readonly AccessTools.FieldRef<FocusObject, Vessel> FocusVesselRef =
            AccessTools.FieldRefAccess<FocusObject, Vessel>("vessel");
        private static readonly AccessTools.FieldRef<FocusObject, CelestialBody> FocusBodyRef =
            AccessTools.FieldRefAccess<FocusObject, CelestialBody>("celestialBody");

        /// <summary>The rewatched mission's tree while the visit is in its flight, else null.</summary>
        internal static string VisitTreeId()
        {
            return CameraDroneIdentity.RewatchNoShip ? RewatchHooks.CallVisitMissionTreeId() : null;
        }

        /// <summary>Whether a ghost recording index is a vessel of the rewatched mission.</summary>
        internal static bool IsMissionRecordingIndex(string visitTreeId, int recordingIndex)
        {
            string tree = recordingIndex >= 0 ? RewatchHooks.CallRecordingTreeIdAt(recordingIndex) : null;
            return tree != null && RewatchMissionOnly.IsMember(visitTreeId, tree);
        }

        internal static RewatchMapFocusKind ClassifyVessel(string visitTreeId, Vessel v)
        {
            if (v == null)
                return RewatchMapFocusKind.None;
            if (CameraDroneIdentity.IsDrone(v.persistentId, v.id))
                return RewatchMapFocusKind.Drone;
            int idx = RewatchHooks.CallGhostRecordingIndexForPid(v.persistentId);
            if (idx == RewatchHooks.NotAGhostMapVessel)
                return RewatchMapFocusKind.RealVessel;
            return IsMissionRecordingIndex(visitTreeId, idx)
                ? RewatchMapFocusKind.MissionGhost : RewatchMapFocusKind.OtherGhost;
        }

        internal static RewatchMapFocusKind ClassifyBody(CelestialBody body)
        {
            if (body == null)
                return RewatchMapFocusKind.None;
            string watched = RewatchHooks.CallWatchedBodyName();
            return watched != null && string.Equals(body.bodyName, watched, StringComparison.Ordinal)
                ? RewatchMapFocusKind.WatchedBody : RewatchMapFocusKind.OtherBody;
        }

        internal static RewatchMapFocusKind Classify(string visitTreeId, MapObject tgt)
        {
            if (tgt == null)
                return RewatchMapFocusKind.None;
            if (tgt.vessel != null)
                return ClassifyVessel(visitTreeId, tgt.vessel);
            if (tgt.celestialBody != null)
                return ClassifyBody(tgt.celestialBody);
            return RewatchMapFocusKind.OtherBody;
        }

        internal static string Describe(MapObject tgt)
        {
            if (tgt == null) return "(none)";
            if (tgt.vessel != null) return tgt.vessel.vesselName ?? "(vessel)";
            if (tgt.celestialBody != null) return tgt.celestialBody.bodyName ?? "(body)";
            return tgt.name ?? "(object)";
        }

        /// <summary>
        /// The map ghost menu's Focus for a ghost recording: greyed in the visit for a ghost of
        /// another mission (the focus itself is refused by the camera rule).
        /// </summary>
        internal static bool RefusesGhostFocus(int recordingIndex)
        {
            string tree = VisitTreeId();
            if (tree == null)
                return false;
            RewatchMapFocusKind kind = IsMissionRecordingIndex(tree, recordingIndex)
                ? RewatchMapFocusKind.MissionGhost : RewatchMapFocusKind.OtherGhost;
            return RewatchMissionOnly.DecideMapFocus(true, kind, false, false) == RewatchMapFocusStep.Refuse;
        }

        /// <summary>
        /// A stock map menu Focus entry (<see cref="FocusObject"/>) in the visit: Switch To on a
        /// real craft, the Tracking Station focus of an unowned object (it saves and loads the
        /// Tracking Station), and Focus View on a body other than the watched ghost's are refused.
        /// </summary>
        internal static bool RefusesFocusObject(FocusObject option, out string target)
        {
            target = "(none)";
            string tree = VisitTreeId();
            if (tree == null || option == null)
                return false;
            Vessel v = null;
            CelestialBody body = null;
            try
            {
                v = FocusVesselRef(option);
                body = FocusBodyRef(option);
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(RewatchDecisions.Tag, "focus-object-read-failed",
                    "Map menu Focus read failed: " + ex.GetType().Name + ": " + ex.Message);
                return false;
            }
            RewatchMapFocusKind kind = v != null ? ClassifyVessel(tree, v) : ClassifyBody(body);
            target = v != null ? (v.vesselName ?? "(vessel)") : (body != null ? body.bodyName : "(none)");
            // A real vessel's entry switches or loads the Tracking Station: never a camera move.
            if (kind == RewatchMapFocusKind.RealVessel)
                return true;
            return RewatchMissionOnly.DecideMapFocus(true, kind, false, false) == RewatchMapFocusStep.Refuse;
        }
    }

    /// <summary>
    /// The map camera's focus in a rewatch (owner ruling 2026-12-01 18:14Z): stock's Tab /
    /// Shift-Tab and double-click focus (both in <c>PlanetariumCamera.LateUpdate</c>), the body
    /// menu's Focus View and every other caller end in <c>SetTarget(MapObject)</c> (the string,
    /// index and body overloads call it). A focus the rule refuses keeps the current target and
    /// logs one rate-limited line. No input lock is used: MAP_UI would kill every map node click
    /// and CAMERACONTROLS the orbit and zoom.
    /// </summary>
    [HarmonyPatch(typeof(PlanetariumCamera), nameof(PlanetariumCamera.SetTarget), new[] { typeof(MapObject) })]
    internal static class RewatchMapFocusPatch
    {
        static bool Prefix(PlanetariumCamera __instance, MapObject tgt)
        {
            if (ParsekGameModeGate.CheckInert("RewatchMapFocusPatch.Prefix")) return true; // S9 game-mode gate
            string tree = RewatchMapFocusGate.VisitTreeId();
            if (tree == null || tgt == null || __instance == null)
                return true;
            MapObject current = __instance.target;
            bool sameAsCurrent = current == tgt;
            bool currentGone = current == null
                || (current.vessel != null && current.vessel.state == Vessel.State.DEAD);
            RewatchMapFocusKind kind = RewatchMapFocusGate.Classify(tree, tgt);
            if (RewatchMissionOnly.DecideMapFocus(true, kind, sameAsCurrent, currentGone) == RewatchMapFocusStep.Allow)
                return true;
            string name = RewatchMapFocusGate.Describe(tgt);
            ParsekLog.InfoRateLimited(RewatchDecisions.Tag, "map-focus-refused-" + name,
                string.Format(CultureInfo.InvariantCulture,
                    "Map focus refused target={0} kind={1} current={2}: a rewatch stays on the mission",
                    name, kind, RewatchMapFocusGate.Describe(current)), 2.0);
            return false;
        }
    }

    /// <summary>
    /// The stock map menu's Focus entry in a rewatch, greyed through stock's own enabled
    /// condition (<c>MapContextMenuOption.OnCheckEnabled</c>) with the reason on the entry's own
    /// tooltip (D1): Switch To on a real craft, the Tracking Station focus of an unowned object,
    /// Focus View on another body. The click-block on the same predicate is the first check of
    /// <see cref="Patches.MapFocusObjectOnSelectPatch"/>'s prefix.
    /// </summary>
    [HarmonyPatch(typeof(FocusObject), "OnCheckEnabled")]
    internal static class RewatchFocusObjectMarkPatch
    {
        static void Postfix(FocusObject __instance, ref bool __result)
        {
            if (ParsekGameModeGate.CheckInert("RewatchFocusObjectMarkPatch.Postfix")) return; // S9 game-mode gate
            if (__instance == null)
                return;
            bool refused = RewatchMapFocusGate.RefusesFocusObject(__instance, out string target);
            if (refused)
            {
                __result = false;
                __instance.tooltipText = CameraDroneIdentity.NotWhileRewatchingText;
                ParsekLog.VerboseRateLimited(RewatchDecisions.Tag, "focus-object-greyed-" + target,
                    "Map menu Focus greyed target=" + target + ": " + CameraDroneIdentity.NotWhileRewatchingText, 5.0);
            }
            else if (string.Equals(__instance.tooltipText, CameraDroneIdentity.NotWhileRewatchingText, StringComparison.Ordinal))
            {
                __instance.tooltipText = string.Empty;
            }
        }
    }

    /// <summary>
    /// The Alarm Clock scenario is frozen in a rewatch flight (design-far-watch.md 15: alarms
    /// are off in a rewatch). The rewound save's alarms would otherwise fire: drop the warp,
    /// pause the game and offer a Jump that switches vessels. Nothing an alarm would do may
    /// happen in the visit, and the save folder is put back on leaving.
    /// </summary>
    [HarmonyPatch(typeof(AlarmClockScenario), "Update")]
    internal static class RewatchAlarmFreezePatch
    {
        static bool Prefix()
        {
            if (ParsekGameModeGate.CheckInert("RewatchAlarmFreezePatch.Prefix")) return true; // S9 game-mode gate
            if (RewatchMapFocusGate.VisitTreeId() == null)
                return true;
            ParsekLog.InfoRateLimited(RewatchDecisions.Tag, "alarms-frozen",
                "Alarms frozen in the rewatch flight: AlarmClockScenario.Update skipped", 60.0);
            return false;
        }
    }
}
