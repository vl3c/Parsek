using System;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Camera Tools Continued in a far watch and a Mission Rewatch (owner decision 2026-12-24,
    /// docs/dev/design-far-watch.md 7.10). The mod films the active vessel, which is there the
    /// camera drone on the watched ship. What is left to do here: the camera's place is taken from
    /// the replayed ship, and a camera standing in the world is held by the planet, because the
    /// mod cannot see the drone's shifts of the scene's origin
    /// (<c>FarWatchController.RecentreOriginOnDrone</c>).
    /// </summary>
    internal partial class WatchModeController
    {
        private readonly CameraToolsBridge cameraTools = CameraToolsBridge.Shared;

        private bool toolsOn;
        private CameraToolsMode toolsMode;
        // A camera standing in the world: the ship's centre as the hold last read it (stationary)
        // or the mod's anchor at the last picture (ground path), from the planet's centre.
        private bool toolsStandingHeld;
        private CelestialBody toolsBody;
        private Vector3d toolsFromPlanet;
        private double toolsHeldUT;
        private double toolsElapsedBefore;
        // Where a stationary camera hangs under the mod's anchor, as a double and as it was last
        // set. A float that far from the ship drops part of every frame's step, always to the same
        // side, so the place is never read back from the camera unless something else moved it.
        private Vector3d toolsCameraPlace;
        private Vector3 toolsCameraSet;
        // The camera from the ship when it was put there, for the next lap or the next ship.
        private bool toolsPlaceKnown;
        private Vector3 toolsPlaceFromShip;
        // Where a stationary camera was put, from the planet's centre in the scene's axes. They turn
        // with the planet low down and stand still high up, and the mod's camera with them.
        private Vector3d toolsPlaceFromPlanet;
        private float toolsLowestShipM;
        // The watch view under the mod's camera, read as the mod is about to end.
        private float toolsViewDistance;
        private FlightCamera.Modes toolsViewMode;

        /// <summary>
        /// The mod gives stock's camera back before a watch starts and before the active vessel
        /// changes to or from the drone, so every camera hand-over reads stock's own camera.
        /// </summary>
        internal void ReleaseCameraTools(string context)
        {
            ReleaseCameraToolsCore(cameraTools, context);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ReleaseCameraToolsCore(CameraToolsBridge bridge, string context)
        {
            bridge.Release(context);
        }

        /// <summary>The mod's camera is about to start on the drone.</summary>
        internal void OnCameraToolsStarting()
        {
            DropMountedCamera("camera-tools");
            EnsureCameraToolsFrameHook();
            Vessel drone = FlightGlobals.ActiveVessel;
            // An aim at the player's own ship from before the watch is meant for the ship on screen.
            Part aim = cameraTools.AimPart;
            if (aim != null && aim.vessel != drone && drone != null)
                cameraTools.AimPart = drone.rootPart;
            GhostPlaybackState state = FindWatchedGhostState();
            // The mod's automatic fly-by stands clear by the ship's size; the drone is one part.
            cameraTools.ShipRadius = WatchedShipRadius(state);
            toolsStandingHeld = false;
            toolsPlaceKnown = false;
        }

        /// <summary>
        /// The path window's first key is about to be taken with the mod's camera off. The mod reads
        /// the camera's place in the drone's axes and a path is shown in the replayed ship's, so the
        /// camera is put by the drone as it stands by the ship.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal void OnCameraToolsFirstKey()
        {
            GhostPlaybackState state = FindWatchedGhostState();
            Vessel drone = FlightGlobals.ActiveVessel;
            if (state == null || state.ghost == null || drone == null || FlightCamera.fetch == null) return;
            Transform camera = FlightCamera.fetch.transform;
            Transform ship = state.ghost.transform;
            Quaternion turn = drone.transform.rotation * Quaternion.Inverse(ship.rotation);
            camera.SetPositionAndRotation(drone.transform.position + turn * (camera.position - ship.position),
                turn * camera.rotation);
        }

        /// <summary>
        /// The mod is about to give the camera back with the zoom and mode it found. The watch went
        /// on underneath, so its own of now are kept for the view after.
        /// </summary>
        internal void OnCameraToolsReverting()
        {
            FlightCamera camera = FlightCamera.fetch;
            if (camera == null) return;
            toolsViewDistance = camera.Distance;
            toolsViewMode = camera.mode;
        }

        /// <summary>
        /// The mod gave the camera back by pointing it at the active vessel. The watch camera goes
        /// on round the watched ship.
        /// </summary>
        internal void OnCameraToolsReverted()
        {
            GhostPlaybackState state = FindWatchedGhostState();
            FlightCamera camera = FlightCamera.fetch;
            if (camera != null) camera.mode = toolsViewMode;
            Transform target = state == null ? null
                : GetWatchTarget(state.cameraPivot) ?? (state.ghost != null ? state.ghost.transform : null);
            if (camera == null || target == null) return;
            // Stock clamps the zoom to 75..400 m on a Transform target.
            AimCameraAtGhostTarget(camera, target, "camera-tools-off");
            camera.SetDistanceImmediate(toolsViewDistance);
            camera.pivotTranslateSharpness = 0f;
        }

        /// <summary>For the seam: the mod's keys, with its window's fly-by and aim buttons.</summary>
        internal bool PressCameraToolsForSeam(string what, out string answer)
        {
            bool known = cameraTools.PressForSeam(what, FlightGlobals.ActiveVessel);
            answer = cameraTools.IsActive ? "on" : "off";
            return known;
        }

        /// <summary>V while the mod's camera shows: back to the watch view under it.</summary>
        private bool TryLeaveCameraTools()
        {
            if (!toolsOn) return false;
            ReleaseCameraTools("v-key");
            ParsekLog.ScreenMessage(currentCameraMode == WatchCameraMode.HorizonLocked
                ? "Camera: Horizon Locked" : "Camera: Free", 2f);
            return true;
        }

        /// <summary>
        /// The object the watch camera is driven by. Stock's camera hangs under stock's pivot,
        /// except while Camera Tools holds it under its own anchor; the pivot is then still the
        /// one to drive, so the watch view is in place when the mod lets go.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private Transform WatchCameraParent(FlightCamera camera)
        {
            if (camera == null) return null;
            Transform parent = camera.transform.parent;
            Transform pivot = camera.GetPivot();
            return parent != pivot && parent != null && parent == cameraTools.Anchor ? pivot : parent;
        }

        private void EnsureCameraToolsFrameHook()
        {
            if (host == null) return;
            GameObject owner = host.gameObject;
            if (owner.GetComponent<CameraToolsFrameStart>() == null)
                owner.AddComponent<CameraToolsFrameStart>().Run = HoldCameraToolsBeforeItsStep;
        }

        /// <summary>
        /// Before the mod's own step of the frame: the ship's movement since the last picture is
        /// read against the planet and a standing camera is left behind by it. Any origin shift
        /// since then, and the mod's own correction for the shifts it did see, are replaced by that.
        /// </summary>
        private void HoldCameraToolsBeforeItsStep()
        {
            if (!toolsStandingHeld) return;
            Vessel drone = FlightGlobals.ActiveVessel;
            if (watchedRecordingIndex < 0 || !cameraTools.IsActive || !CameraDrone.Is(drone) || toolsBody == null
                || !IsCameraToolsHolding())
            {
                toolsStandingHeld = false;
                return;
            }
            CameraToolsMode mode = cameraTools.Mode;
            if (mode != toolsMode)
            {
                toolsStandingHeld = false;
                return;
            }
            double ut = Planetarium.GetUniversalTime();
            double elapsed = ut - toolsHeldUT;
            Vector3d drift = mode == CameraToolsMode.Stationary ? CameraToolsDriftVelocity(drone, ut, elapsed) : Vector3d.zero;
            Vector3d held = CameraToolsRules.StandingPoint(toolsBody.position, toolsFromPlanet, drift * elapsed);
            if (mode == CameraToolsMode.GroundPath)
            {
                Transform anchor = cameraTools.Anchor;
                if (anchor != null) anchor.position = held;
                return;
            }
            Vector3d centre = drone.CoM;
            double moved = (centre - held).magnitude;
            // As the warp slows down the ship may have moved for the time of the frame before.
            double flown = Math.Max(elapsed, toolsElapsedBefore);
            toolsElapsedBefore = elapsed;
            if (CameraToolsRules.IsJump(moved, Math.Max(drone.obt_speed, drone.srfSpeed), flown))
            {
                ReplaceCameraToolsAfterJump(drone, moved);
                return;
            }
            // The camera is moved here and the mod is told the ship did not move, because its own
            // step is limited per physics tick.
            Transform camera = FlightCamera.fetch.transform;
            Vector3d passing = (toolsBody.inverseRotation ? drone.srf_velocity : drone.obt_velocity) - drift;
            Vector3 step = CameraToolsRules.StandingStep(centre - held, cameraTools.SpeedLimit, drone.srfSpeed, passing.magnitude);
            toolsCameraPlace = CameraToolsRules.KeptPlace(toolsCameraPlace, toolsCameraSet, camera.localPosition)
                - (Vector3d)cameraTools.Anchor.InverseTransformVector(step);
            toolsCameraSet = toolsCameraPlace;
            camera.localPosition = toolsCameraSet;
            cameraTools.LastShipCentre = centre;
            // Read with the planet in the same moment: an origin shift before the picture moves one
            // of them alone.
            toolsFromPlanet = centre - toolsBody.position;
            toolsHeldUT = ut;
        }

        /// <summary>
        /// Before the mod's own step of the chase camera. It aims at a point of the scene that
        /// trails the ship, and corrects that point only for the origin shifts it sees, so the
        /// point is put back where it was from the ship: from the anchor, which was the ship then.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal void OnCameraToolsChaseStep()
        {
            Vessel drone = FlightGlobals.ActiveVessel;
            Transform anchor = cameraTools.Anchor;
            if (!toolsOn || toolsMode != CameraToolsMode.Chase || anchor == null || !CameraDrone.Is(drone)) return;
            cameraTools.ChaseAim = (Vector3)drone.CoM + (cameraTools.ChaseAim - anchor.position);
        }

        /// <summary>The mod's "maintain velocity": the camera flies on as the ship flew when it
        /// was put there. An orbital velocity loses the scene's turn in the rotating frame.</summary>
        private Vector3d CameraToolsDriftVelocity(Vessel drone, double ut, double elapsed)
        {
            if (elapsed <= 0.0 || !cameraTools.KeepsVelocity) return Vector3d.zero;
            bool orbit = cameraTools.UsesOrbit;
            Vector3d velocity = orbit
                ? cameraTools.StartOrbit.getOrbitalVelocityAtUT(ut - 0.5 * elapsed).xzy
                : cameraTools.StartVelocity;
            if ((orbit || IsInOrbitForTheMod(drone.situation)) && toolsBody.inverseRotation)
                velocity -= toolsBody.getRFrmVel(drone.CoM);
            return velocity;
        }

        // The mod starts from the orbital velocity in these situations, else from the surface one.
        private static bool IsInOrbitForTheMod(Vessel.Situations situation)
        {
            return situation == Vessel.Situations.ORBITING || situation == Vessel.Situations.SUB_ORBITAL
                || situation == Vessel.Situations.ESCAPING;
        }

        // The next lap of a loop or a step to another ship: the camera is put by the ship there as
        // it was put by this one, else it would stand where nothing flies any more.
        private void ReplaceCameraToolsAfterJump(Vessel drone, double moved)
        {
            toolsStandingHeld = false;
            if (toolsPlaceKnown && FlightCamera.fetch != null)
            {
                Vector3 place = drone.CoM + toolsPlaceFromShip;
                FlightCamera.fetch.transform.position = place;
                cameraTools.PresetPlace = place;
            }
            ParsekLog.Info(CameraToolsBridge.Tag, string.Format(CultureInfo.InvariantCulture,
                "Camera Tools camera placed again: rec=#{0} movedKm={1:F1}", watchedRecordingIndex, moved / 1000.0));
            cameraTools.Activate("ship-jump");
        }

        /// <summary>
        /// After the ghosts are placed and the watch camera is driven. The drone stands a little
        /// off the replayed ship, and well above one near the ground, so the picture is taken from
        /// the replayed ship itself.
        /// </summary>
        internal void TickCameraTools()
        {
            bool on = watchedRecordingIndex >= 0 && IsCameraToolsHolding();
            if (on != toolsOn)
            {
                toolsOn = on;
                toolsStandingHeld = false;
                toolsLowestShipM = float.MaxValue;
                ParsekLog.Info(CameraToolsBridge.Tag, string.Format(CultureInfo.InvariantCulture,
                    on ? "Camera Tools films the watched ship: rec=#{0} mode={1}" : "Camera Tools camera over: rec=#{0}",
                    watchedRecordingIndex, on ? cameraTools.Mode : CameraToolsMode.Stationary));
            }
            if (on) DriveCameraTools();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool IsCameraToolsHolding()
        {
            if (!cameraTools.IsActive || !CameraDrone.Is(FlightGlobals.ActiveVessel)) return false;
            Transform anchor = cameraTools.Anchor;
            return anchor != null && FlightCamera.fetch != null && FlightCamera.fetch.transform.parent == anchor;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void DriveCameraTools()
        {
            Vessel drone = FlightGlobals.ActiveVessel;
            Transform camera = FlightCamera.fetch.transform;
            Transform anchor = cameraTools.Anchor;
            GhostPlaybackState state = FindWatchedGhostState();
            Transform ship = state != null && state.ghost != null && state.ghost.activeInHierarchy ? state.cameraPivot : null;
            toolsMode = cameraTools.Mode;
            switch (toolsMode)
            {
                case CameraToolsMode.Chase:
                    if (ship == null) break;
                    // The mod's aim point goes with its anchor.
                    cameraTools.ChaseAim += ship.position - anchor.position;
                    anchor.position = ship.position;
                    KeepCameraToolsOverGround(camera, drone.mainBody);
                    break;
                case CameraToolsMode.Path:
                    if (ship == null) break;
                    anchor.SetPositionAndRotation(state.ghost.transform.position, state.ghost.transform.rotation);
                    break;
                case CameraToolsMode.Stationary:
                    Part aim = cameraTools.AimPart;
                    if (ship != null && aim != null && aim.vessel == drone)
                        camera.rotation = Quaternion.LookRotation(ship.position - camera.position, camera.up);
                    break;
            }
            if (CameraToolsRules.StandsInTheWorld(toolsMode))
            {
                bool stationary = toolsMode == CameraToolsMode.Stationary;
                if (!stationary || !toolsStandingHeld || toolsBody != drone.mainBody)
                {
                    Vector3d held = stationary ? cameraTools.LastShipCentre : anchor.position;
                    toolsBody = drone.mainBody;
                    toolsFromPlanet = held - toolsBody.position;
                    toolsHeldUT = Planetarium.GetUniversalTime();
                    toolsCameraPlace = toolsCameraSet = camera.localPosition;
                    toolsElapsedBefore = 0.0;
                    toolsStandingHeld = true;
                }
                if (!toolsPlaceKnown)
                {
                    toolsPlaceKnown = true;
                    toolsPlaceFromShip = camera.position - drone.CoM;
                    toolsPlaceFromPlanet = camera.position - toolsBody.position;
                }
            }
            LogCameraToolsPicture(camera, ship, drone.mainBody);
        }

        // The mod keeps its chase camera 5 m over the ground from the drone's height, and the
        // drone stands above a ship near the ground.
        private static void KeepCameraToolsOverGround(Transform camera, CelestialBody body)
        {
            const double Clearance = 5.0;
            Vector3d at = camera.position;
            double height = body.GetAltitude(at);
            if (height > 15000.0 || body.pqsController == null) return;
            double ground = body.TerrainAltitude(body.GetLatitude(at), body.GetLongitude(at), !body.ocean);
            if (height < ground + Clearance)
                camera.position += (Vector3)(FlightGlobals.getUpAxis(body, at) * (ground + Clearance - height));
        }

        /// <summary>
        /// What the picture shows, once a second: the camera's distance from the ship, how far off
        /// the middle of the picture the ship is, and how far a stationary camera strayed from the
        /// place it was put at (-1 for the other modes).
        /// </summary>
        private void LogCameraToolsPicture(Transform camera, Transform ship, CelestialBody body)
        {
            float distance = ship != null ? Vector3.Distance(camera.position, ship.position) : -1f;
            if (distance >= 0f) toolsLowestShipM = Math.Min(toolsLowestShipM, distance);
            if (!ParsekLog.IsVerboseEnabled) return;
            Vector3d at = camera.position;
            double stray = toolsMode == CameraToolsMode.Stationary && toolsPlaceKnown
                ? (at - body.position - toolsPlaceFromPlanet).magnitude : -1.0;
            ParsekLog.VerboseRateLimited(CameraToolsBridge.Tag, "picture", string.Format(CultureInfo.InvariantCulture,
                "Camera Tools picture: rec=#{0} mode={1} ut={2:F2} shipM={3:F1} nearestShipM={4:F1} shipOffDeg={5:F2} strayM={6:F1} altM={7:F1} fov={8:F1}",
                watchedRecordingIndex, toolsMode, Planetarium.GetUniversalTime(), distance, toolsLowestShipM,
                ship != null ? Vector3.Angle(camera.forward, ship.position - camera.position) : -1f,
                stray, body.GetAltitude(at), FlightCamera.fetch.FieldOfView), 1.0);
        }

        // Half the ship's length as its parts stand, near enough for a fly-by's side distance.
        private static float WatchedShipRadius(GhostPlaybackState state)
        {
            const float PartReach = 1.5f;
            if (state == null || state.ghost == null || state.cameraPivot == null) return PartReach;
            Transform parts = GhostVisualBuilder.GetGhostPartContainer(state.ghost.transform);
            float farthest = 0f;
            for (int i = 0; parts != null && i < parts.childCount; i++)
            {
                Transform part = parts.GetChild(i);
                if (part.gameObject.activeSelf)
                    farthest = Math.Max(farthest, Vector3.Distance(part.position, state.cameraPivot.position));
            }
            return farthest + PartReach;
        }
    }

    /// <summary>Runs ahead of the mod's own <c>Update</c> (order 0), after the frame's physics.</summary>
    [DefaultExecutionOrder(-9000)]
    internal sealed class CameraToolsFrameStart : MonoBehaviour
    {
        internal Action Run;

        private void Update() { if (Run != null) Run(); }
    }
}
