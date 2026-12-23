using System;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Tab in a Mission Rewatch's map view (owner request 2026-12-04,
    /// docs/dev/design-mission-rewatch.md 12 item 6): stock's Tab cycling is off for the visit,
    /// and a double-click or Focus View on the watched ghost's body is allowed, so without this
    /// the camera stays on the planet. Tab puts it back on the watched vessel: the ghost's map
    /// vessel while its icon shows, else the drone, which stands at the ghost; the map focus
    /// restore then moves it onto the icon once the icon shows again. Runs from the watch
    /// camera's LateUpdate, the frame stock's own Tab would have run in.
    /// </summary>
    internal partial class WatchModeController
    {
        private void HandleRewatchTabRecenter()
        {
            if (!ReadTabKeyDownCore())
                return;
            RecenterRewatchMapCamera("Tab");
        }

        /// <summary>
        /// Tab's body (the key, or the seam's <c>Rewatch op=probe check=maptab</c>): answers where
        /// the camera went, <see cref="RewatchTabRecenterTarget.None"/> when it stayed.
        /// </summary>
        internal RewatchTabRecenterTarget RecenterRewatchMapCamera(string via)
        {
            bool inVisitFlight = CameraDroneIdentity.RewatchNoShip
                && RewatchHooks.CallVisitMissionTreeId() != null;
            bool mapViewEnabled = MapView.MapIsEnabled;
            bool cameraControlsUnlocked = InputLockManager.IsUnlocked(ControlTypes.CAMERACONTROLS);
            PlanetariumCamera camera = PlanetariumCamera.fetch;

            Vessel ghostVessel = null;
            uint ghostPid = watchedRecordingIndex >= 0
                ? GhostMapPresence.GetGhostVesselPidForRecording(watchedRecordingIndex)
                : 0u;
            if (ghostPid != 0)
                ghostVessel = GhostMapPresence.FindGhostMapVesselByPid(ghostPid);
            string ghostReason = ClassifyMapFocusRestore(
                ghostPid,
                hasGhostVessel: ghostVessel != null,
                hasMapObject: ghostVessel != null && ghostVessel.mapObject != null,
                hasPlanetariumCamera: camera != null,
                ghostIconHidden: ghostPid != 0 && GhostMapPresence.ShouldDrawNonProtoMarkerForGhost(ghostPid));

            Vessel active = GetActiveVesselSafe();
            Vessel drone = active != null && CameraDroneIdentity.IsDrone(active.persistentId, active.id)
                ? active : null;

            RewatchTabRecenterTarget choice = RewatchMissionOnly.DecideTabRecenter(
                inVisitFlight, mapViewEnabled, tabPressed: true, cameraControlsUnlocked,
                watching: watchedRecordingIndex >= 0 && camera != null,
                ghostIconReady: ghostReason == "ready",
                droneHasMapObject: drone != null && drone.mapObject != null);
            if (choice == RewatchTabRecenterTarget.None)
            {
                if (inVisitFlight && mapViewEnabled)
                    ParsekLog.Verbose(RewatchDecisions.Tag,
                        $"Map Tab: no recenter (rec=#{watchedRecordingIndex} cameraControls=" +
                        $"{(cameraControlsUnlocked ? "unlocked" : "locked")} ghost={ghostReason} " +
                        $"drone={(drone != null ? "yes" : "no")} via={via})");
                return choice;
            }

            MapObject from = camera.target;
            MapObject to = choice == RewatchTabRecenterTarget.WatchedGhost ? ghostVessel.mapObject : drone.mapObject;
            MapCameraZoom.SetTargetKeepingZoom(camera, to, "rewatch-tab");
            if (choice == RewatchTabRecenterTarget.Drone)
            {
                // The icon is hidden (the trajectory line shows the ghost): the restore moves the
                // camera onto the icon once it shows again.
                pendingMapFocusRestore = true;
                ensureGhostOrbitRenderersAttempted = false;
            }
            ParsekLog.Info(RewatchDecisions.Tag,
                $"Map Tab: camera back on the watched vessel rec=#{watchedRecordingIndex} " +
                $"target={choice} ({DescribeMapObject(to)}) from={DescribeMapObject(from)}" +
                (choice == RewatchTabRecenterTarget.Drone ? $" ghost={ghostReason}" : "") + $" via={via}");
            return choice;
        }

        private static string DescribeMapObject(MapObject mo)
        {
            if (mo == null) return "(none)";
            if (mo.vessel != null) return mo.vessel.vesselName ?? "(vessel)";
            if (mo.celestialBody != null) return mo.celestialBody.bodyName ?? "(body)";
            return mo.name ?? "(object)";
        }

        // Unity input read kept out of the caller's frame (mono / Release JIT ECall rule).
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ReadTabKeyDownCore()
        {
            try
            {
                return Input.GetKeyDown(KeyCode.Tab);
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
