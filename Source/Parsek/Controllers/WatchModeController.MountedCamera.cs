using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Parsek
{
    /// <summary>
    /// The cameras mounted on the watched ship (HullcamVDS parts, the kerbals in its cabins, then the
    /// kerbals outside), stepped through with V after Free and Horizon (owner requests 2026-12-24 and
    /// 2026-12-28, docs/dev/design-far-watch.md 7.8, 7.9 and 7.11). The normal watch camera
    /// keeps running underneath; only the picture is shown from the mounted camera
    /// (<see cref="WatchMountedCameraRig"/>), so a watch switch, the map, the watch's end and a scene
    /// change need no camera hand-back of their own.
    /// </summary>
    internal partial class WatchModeController
    {
        internal const string MountedCameraLockId = "ParsekWatchHullCamera";
        // The frame after the choice whose picture is checked against the ship's part, and logged.
        private const int MountedCheckDelayFrames = 3;

        private readonly HullcamBridge hullcam = new HullcamBridge();
        private readonly WatchCabinView cabinView = new WatchCabinView();
        private readonly WatchKerbalView kerbalView = new WatchKerbalView();
        private readonly WatchMountedCameraRig mountedRig = new WatchMountedCameraRig();
        private readonly StockVesselLabelPlacer stockLabels = new StockVesselLabelPlacer();

        // The watched ghost's cameras, read again when its ghost or snapshot is another object, or when
        // its replay passes a moment a kerbal changed seats.
        private List<WatchMountedCamera> mountedCameras = new List<WatchMountedCamera>();
        private GameObject mountedCamerasGhost;
        private ConfigNode mountedCamerasSnapshot;
        // The recorded seats they were read with: the recording's list and its entry in force.
        private List<CrewSeating> mountedCamerasSeatings;
        private int mountedCamerasSeating = -1;

        private WatchMountedCamera mountedChoice;
        private float mountedFov;
        private int mountedMissingFrames;
        private bool mountedShown;
        private string mountedSuspendReason;
        private int mountedFrame = -1;
        private int mountedRenderFrame = -1;
        private int mountedCheckFrame = -1;
        private int mountedFilter;
        private bool mountedLockHeld;

        /// <summary>The mounted camera on screen, or null while the normal watch view is.</summary>
        internal string MountedCameraNameOnScreen => mountedShown && mountedChoice != null ? mountedChoice.Name : null;

        /// <summary>For the seam: the chosen camera (shown or suspended) and how many the ship has.</summary>
        internal void ReadMountedCameraForSeam(out string name, out int index, out int count)
        {
            List<WatchMountedCamera> usable = UsableMountedCameras(FindWatchedGhostState());
            name = mountedChoice != null ? mountedChoice.Name : null;
            index = WatchMountedCameraRules.IndexOf(usable, mountedChoice);
            count = usable.Count;
        }

        /// <summary>Turns the head of the kerbal whose eyes the view uses as far as it goes; false with
        /// no such view chosen or another word than up, down, left, right, ahead.</summary>
        internal bool TryTurnHeadForSeam(string direction, out float pitch, out float yaw)
        {
            pitch = yaw = 0f;
            if (mountedChoice == null) return false;
            if (mountedChoice.IsEyes) return kerbalView.TryTurnHeadToLimit(direction, out pitch, out yaw);
            return mountedChoice.Cabin != null && cabinView.TryTurnHeadToLimit(direction, out pitch, out yaw);
        }

        /// <summary>
        /// V's step among the mounted cameras. False when this press is the plain Free / Horizon
        /// toggle, which the caller then does.
        /// </summary>
        private bool TryStepMountedCamera(GhostPlaybackState state)
        {
            List<WatchMountedCamera> usable = UsableMountedCameras(state);
            int chosen = WatchMountedCameraRules.IndexOf(usable, mountedChoice);
            bool horizon = currentCameraMode == WatchCameraMode.HorizonLocked;
            WatchCameraKeyStep step = WatchMountedCameraRules.NextKeyStep(horizon, chosen, usable.Count, out int next);
            switch (step)
            {
                case WatchCameraKeyStep.MountedCamera:
                    ChooseMountedCamera(usable, next);
                    return true;
                case WatchCameraKeyStep.BackToFree:
                    DropMountedCamera("v-key");
                    // From Horizon the toggle itself goes to Free, with its own message.
                    if (horizon)
                        return false;
                    ParsekLog.ScreenMessage("Camera: Free", 2f);
                    return true;
                default:
                    DropMountedCamera("v-key");
                    return false;
            }
        }

        private void ChooseMountedCamera(List<WatchMountedCamera> usable, int index)
        {
            mountedChoice = usable[index];
            StartKerbalFollow();
            mountedFov = mountedChoice.FovStart > 0f ? mountedChoice.FovStart : mountedChoice.FovMax;
            cabinView.ResetLook();
            kerbalView.ResetLook();
            kerbalView.ShowHead();
            if (mountedChoice.Cabin == null)
                cabinView.Close("another view");
            mountedMissingFrames = 0;
            mountedShown = false;
            mountedSuspendReason = null;
            EnsureMountedFrameHooks();
            ParsekLog.Info("CameraFollow", string.Format(CultureInfo.InvariantCulture,
                "Watch mounted camera chosen: rec=#{0} {1} index={2}/{3} fov={4:F1} fovRange={5:F1}..{6:F1} near={7:F2} filter={8} watchMode={9}",
                watchedRecordingIndex, mountedChoice, index + 1, usable.Count, mountedFov,
                mountedChoice.FovMin, mountedChoice.FovMax, mountedChoice.NearClip, mountedChoice.Filter, currentCameraMode));
            ParsekLog.ScreenMessage(WatchMountedCameraRules.ChosenMessage(mountedChoice.Name, index, usable.Count), 2f);
        }

        /// <summary>The chosen mounted camera and its lens, for the far watch's carry; null in the normal view.</summary>
        internal WatchMountedCamera ReadMountedCameraForFarWatch(out float fov)
        {
            fov = mountedFov;
            return mountedChoice;
        }

        /// <summary>
        /// A watch that started again by itself (after the far watch's hand-back, or on the mission's next
        /// copy) shows the view it had.
        /// The ghost is matched on the next picture as after any change of ghost: a kerbal is found
        /// where he is now, and a camera the ship no longer has gives the normal view back.
        /// </summary>
        internal void ResumeMountedCameraForFarWatch(WatchMountedCamera camera, float fov)
        {
            if (camera == null || watchedRecordingIndex < 0) return;
            mountedChoice = camera;
            StartKerbalFollow();
            mountedFov = fov;
            mountedMissingFrames = 0;
            mountedShown = false;
            mountedSuspendReason = null;
            EnsureMountedFrameHooks();
            ParsekLog.Info("CameraFollow", string.Format(CultureInfo.InvariantCulture,
                "Watch mounted camera carried from the far watch: rec=#{0} {1} fov={2:F1}", watchedRecordingIndex, camera, fov));
        }

        /// <summary>Back to the normal watch view with nothing chosen.</summary>
        private void DropMountedCamera(string reason)
        {
            if (mountedChoice == null) return;
            ParsekLog.Info("CameraFollow", string.Format(CultureInfo.InvariantCulture,
                "Watch mounted camera left: {0} reason={1}", mountedChoice, reason));
            mountedChoice = null;
            ResetKerbalFollow();
            HideMountedView();
            cabinView.Close(reason);
        }

        // The view goes back to the normal watch camera: pose, lens, filter and the input lock.
        private void HideMountedView()
        {
            mountedShown = false;
            mountedFrame = -1;
            mountedCheckFrame = -1;
            RestoreOrbitCameraForLogic();
            cabinView.SetShown(false);
            kerbalView.ShowHead();
            SetMountedFilter(0);
            SetMountedLock(false);
        }

        /// <summary>
        /// Puts the normal watch camera's pose back now, for code that reads the camera between
        /// the picture and the next frame (a click on a Parsek window). The picture, when this
        /// frame's is still to come, gets the mounted view again.
        /// </summary>
        internal void RestoreOrbitCameraForLogic()
        {
            if (mountedRig.Applied)
                mountedRig.Restore();
        }

        /// <summary>One of HullcamVDS's own views on the player's ship is closed before a watch
        /// reads or moves the flight camera.</summary>
        internal void ReleaseShipHullCamera(string context) => ReleaseShipHullCameraCore(hullcam, context);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ReleaseShipHullCameraCore(HullcamBridge bridge, string context)
        {
            bridge.ReleaseLiveCamera(context);
        }

        private void EnsureMountedFrameHooks()
        {
            if (host == null) return;
            GameObject owner = host.gameObject;
            if (owner.GetComponent<WatchMountedCameraFrameStart>() == null)
                owner.AddComponent<WatchMountedCameraFrameStart>().Run = RestoreOrbitCameraForLogic;
            if (owner.GetComponent<WatchMountedCameraFrameEnd>() == null)
                owner.AddComponent<WatchMountedCameraFrameEnd>().Run = TickMountedCamera;
        }

        // ---- the ship's cameras ----

        private List<WatchMountedCamera> UsableMountedCameras(GhostPlaybackState state)
        {
            RefreshMountedCameras(state);
            var usable = new List<WatchMountedCamera>();
            for (int i = 0; i < mountedCameras.Count; i++)
            {
                Transform part = FindMountedPart(state, mountedCameras[i]);
                if (part != null && (!mountedCameras[i].IsEyes || GhostKerbalHead.HasEyes(part)))
                    usable.Add(mountedCameras[i]);
            }
            return usable;
        }

        private void RefreshMountedCameras(GhostPlaybackState state)
        {
            GameObject ghost = state != null ? state.ghost : null;
            ConfigNode snapshot = state != null ? state.decoupleSnapshot : null;
            if (ghost == null || snapshot == null)
            {
                mountedCameras.Clear();
                mountedCamerasGhost = null;
                mountedCamerasSnapshot = null;
                return;
            }
            List<CrewSeating> seatings = WatchedCrewSeatings(state, out double playbackUT, out ConfigNode endSnapshot);
            int seating = CrewSeatingList.IndexAt(seatings, playbackUT);
            if (ReferenceEquals(ghost, mountedCamerasGhost) && ReferenceEquals(snapshot, mountedCamerasSnapshot)
                && ReferenceEquals(seatings, mountedCamerasSeatings) && seating == mountedCamerasSeating)
                return;
            mountedCamerasSeatings = seatings;
            mountedCamerasSeating = seating;
            mountedCamerasGhost = ghost;
            mountedCamerasSnapshot = snapshot;
            List<CrewSeating> named = CrewOwnNames.Seatings(seatings, snapshot, endSnapshot);
            int opening = CrewSeatingList.FirstReadable(named);
            mountedCameras = hullcam.IsLoaded
                ? WatchMountedCameraRules.ReadShipCameras(snapshot, GhostVisualBuilder.TryExtractPartName,
                    WatchKerbalView.ExceptOnKerbals(hullcam.CamerasOfPart))
                : new List<WatchMountedCamera>();
            int hullCameras = mountedCameras.Count;
            mountedCameras.AddRange(cabinView.ReadCabinCameras(snapshot, GhostVisualBuilder.TryExtractPartName,
                GhostCabinRules.SeatingAt(named, playbackUT, snapshot)));
            int inCabins = mountedCameras.Count - hullCameras;
            var cabins = new HashSet<uint>();
            for (int i = hullCameras; i < mountedCameras.Count; i++) cabins.Add(mountedCameras[i].PartPid);
            mountedCameras.AddRange(WatchKerbalView.ReadKerbalCameras(snapshot, GhostVisualBuilder.TryExtractPartName,
                state.vesselName, WatchCabinView.ReadRestLens(), opening >= 0 ? named[opening] : null));
            ParsekLog.Info("CameraFollow", string.Format(CultureInfo.InvariantCulture,
                "Watch mounted cameras read: rec=#{0} vessel='{1}' cameras={2} cabins={3} crewSeatings={4} inForce={5} playbackUT={6:F2} outside={7} inCabins={8}",
                watchedRecordingIndex, state.vesselName, hullCameras, cabins.Count,
                seatings != null ? seatings.Count : 0, seating, playbackUT, mountedCameras.Count - hullCameras - inCabins, inCabins));
        }

        // The recorded seats of the watched flight, the moment of it the replay shows and the ship at its end.
        private List<CrewSeating> WatchedCrewSeatings(GhostPlaybackState state, out double playbackUT, out ConfigNode endSnapshot)
        {
            playbackUT = 0;
            endSnapshot = null;
            IReadOnlyList<Recording> rows = PlaybackRows.All;
            Recording rec = watchedRecordingIndex >= 0 && watchedRecordingIndex < rows.Count
                ? rows[watchedRecordingIndex] : null;
            if (rec == null || rec.CrewSeatings == null) return null;
            playbackUT = ResolveWatchPlaybackUT(rec, state, CurrentUTNow(), watchedRecordingIndex);
            endSnapshot = rec.VesselSnapshot;
            return rec.CrewSeatings;
        }

        // The part on the ghost while it is still on the ship: a part staged off or destroyed is
        // switched off by the replay.
        private static Transform FindMountedPart(GhostPlaybackState state, WatchMountedCamera camera)
        {
            Transform part = GhostVisualBuilder.FindGhostPartTransform(state.ghost, camera.PartPid);
            return part != null && part.gameObject.activeSelf ? part : null;
        }

        private static bool IsGhostDrawnForMountedCamera(GhostPlaybackState state)
        {
            if (state == null || state.ghost == null || !state.ghost.activeInHierarchy) return false;
            Transform parts = GhostVisualBuilder.GetGhostPartContainer(state.ghost.transform);
            return parts != null && parts.gameObject.activeSelf;
        }

        // ---- the view, frame by frame ----

        private void TickMountedCamera()
        {
            if (mountedChoice == null) return;
            if (watchedRecordingIndex < 0)
            {
                DropMountedCamera("watch-over");
                return;
            }
            GhostPlaybackState state = FindWatchedGhostState();
            bool flightView = CameraManager.Instance != null
                && CameraManager.Instance.currentCameraMode == CameraManager.CameraMode.Flight
                && !MapView.MapIsEnabled;
            bool ghostDrawn = IsGhostDrawnForMountedCamera(state);
            Transform part = null;
            if (ghostDrawn)
            {
                RefreshMountedCameras(state);
                // The same camera on another ghost of the ship (the next piece of a flight, the
                // next lap of a loop) is another object with the same part and module.
                // A kerbal who moved is looked for all over the ship.
                int index = WatchMountedCameraRules.IndexOf(mountedCameras, mountedChoice);
                part = index >= 0 ? FindMountedPart(state, mountedCameras[index]) : null;
                if (part != null)
                    TakeMountedCamera(mountedCameras[index]);
                else if (KerbalIsChangingRows)
                    // The last picture stays until the ghost he goes to is there.
                    part = GhostVisualBuilder.FindGhostPartTransform(state.ghost, mountedChoice.PartPid);
                mountedMissingFrames = part != null || KerbalIsChangingRows ? 0 : mountedMissingFrames + 1;
            }
            WatchMountedCameraView view = WatchMountedCameraRules.DecideView(
                flightView, ghostDrawn, part != null, mountedMissingFrames, out string reason);
            if (view == WatchMountedCameraView.Drop)
            {
                DropMountedCamera(reason);
                return;
            }
            if (view == WatchMountedCameraView.Suspend)
            {
                if (mountedShown || mountedSuspendReason != reason)
                    ParsekLog.Verbose("CameraFollow", string.Format(CultureInfo.InvariantCulture,
                        "Watch mounted camera view waits: {0} reason={1}", mountedChoice, reason));
                mountedSuspendReason = reason;
                HideMountedView();
                return;
            }

            if (mountedChoice.Cabin != null)
            {
                if (!cabinView.Ensure(mountedChoice))
                {
                    mountedCamerasGhost = null; // read again, without this interior
                    DropMountedCamera("cabin-not-built");
                    return;
                }
                cabinView.StepLook(IsPointerOverWindow());
                cabinView.ShowReadings(state, ResolveBody(state), part);
            }
            if (mountedChoice.IsEyes)
            {
                if (!kerbalView.Ensure(part))
                {
                    DropMountedCamera("no-head");
                    return;
                }
                kerbalView.StepLook(IsPointerOverWindow());
            }
            StepMountedZoom();
            if (!WriteMountedView(part))
            {
                cabinView.SetShown(false); // no cabin over a picture that is not its own
                return;
            }
            mountedFrame = Time.frameCount;
            if (!mountedShown)
            {
                mountedShown = true;
                mountedSuspendReason = null;
                mountedCheckFrame = mountedFrame + MountedCheckDelayFrames;
                ParsekLog.Info("CameraFollow", string.Format(CultureInfo.InvariantCulture,
                    "Watch mounted camera view on: rec=#{0} {1}", watchedRecordingIndex, mountedChoice));
            }
            SetMountedLock(true);
            SetMountedFilter(mountedChoice.Filter);
            if (mountedChoice.Filter == HullcamBridge.DockingFilter)
                hullcam.HideDockingNumbers();
            stockLabels.PlaceForCurrentCamera();
        }

        // The chosen view as the ghost has it now. A kerbal who is now somewhere else looks ahead there,
        // and the view counts as newly on, with its own picture check.
        private void TakeMountedCamera(WatchMountedCamera found)
        {
            WatchMountedCamera before = mountedChoice;
            mountedChoice = found;
            if (string.IsNullOrEmpty(found.Kerbal) || found.SameCameraAs(before)) return;
            ParsekLog.Info("CameraFollow", string.Format(CultureInfo.InvariantCulture,
                "Watch mounted camera moved with the kerbal: rec=#{0} from {1} to {2}", watchedRecordingIndex, before, found));
            cabinView.ResetLook();
            kerbalView.ResetLook();
            if (found.Cabin == null)
                cabinView.Close("the kerbal is outside");
            else
                kerbalView.ShowHead();
            mountedShown = false;
        }

        /// <summary>
        /// The picture's own step, before each camera draws: the ghosts are placed once more for
        /// the picture (ParsekFlight.OnCameraPreCull), so the view is written again from them.
        /// </summary>
        internal void PlaceMountedCameraForPicture(Camera camera)
        {
            if (mountedChoice == null || !mountedShown) return;
            int frame = Time.frameCount;
            if (mountedFrame != frame) return;
            if (mountedRenderFrame != frame || !mountedRig.Applied)
            {
                mountedRenderFrame = frame;
                Transform part = FindChosenPart();
                if (part != null)
                    WriteMountedView(part);
            }
            if (mountedCheckFrame == frame && FlightCamera.fetch != null && camera == FlightCamera.fetch.mainCamera)
            {
                mountedCheckFrame = -1;
                LogMountedPictureCheck(camera);
            }
        }

        private Transform FindChosenPart()
        {
            GhostPlaybackState state = FindWatchedGhostState();
            if (state == null || state.ghost == null) return null;
            return KerbalIsChangingRows ? GhostVisualBuilder.FindGhostPartTransform(state.ghost, mountedChoice.PartPid)
                : FindMountedPart(state, mountedChoice);
        }

        private bool WriteMountedView(Transform part)
        {
            return PlaceMountedChoice(part, out Vector3 position, out Quaternion rotation)
                && mountedRig.Apply(position, rotation, mountedFov, mountedChoice.NearClip);
        }

        private bool PlaceMountedChoice(Transform part, out Vector3 position, out Quaternion rotation)
        {
            if (mountedChoice.Cabin != null)
                return cabinView.Place(part, mountedFov, out position, out rotation);
            if (mountedChoice.IsEyes)
                return kerbalView.Place(part, out position, out rotation);
            MountedPose(part, mountedChoice, out position, out rotation);
            return true;
        }

        /// <summary>The camera's world pose on a ghost part, as the mod places it on a real one:
        /// a child of the part (or of its named model transform) at the config place.</summary>
        internal static void MountedPose(Transform part, WatchMountedCamera camera, out Vector3 position, out Quaternion rotation)
        {
            Quaternion look = Quaternion.LookRotation(camera.Forward, camera.Up);
            Transform seat = camera.TransformName.Length > 0 ? FindDescendant(part, camera.TransformName) : part;
            if (seat != null)
            {
                position = seat.TransformPoint(camera.Position);
                rotation = seat.rotation * look;
                return;
            }
            position = part.TransformPoint(camera.TransformPosition + camera.TransformRotation * camera.Position);
            rotation = part.rotation * camera.TransformRotation * look;
        }

        private static Transform FindDescendant(Transform root, string name)
        {
            for (int i = 0; i < root.childCount; i++)
            {
                Transform child = root.GetChild(i);
                if (child.name == name) return child;
                Transform found = FindDescendant(child, name);
                if (found != null) return found;
            }
            return null;
        }

        private void StepMountedZoom()
        {
            int direction = ReadMountedZoomDirection();
            if (direction == 0) return;
            float fov = WatchMountedCameraRules.ZoomedFov(mountedFov, direction, mountedChoice);
            if (fov == mountedFov) return;
            mountedFov = fov;
            ParsekLog.VerboseRateLimited("CameraFollow", "watch-mounted-zoom", string.Format(CultureInfo.InvariantCulture,
                "Watch mounted camera zoom: {0} fov={1:F1}", mountedChoice, mountedFov), 1.0);
        }

        // The zoom keys and the wheel, as the mod reads them. The keys are read past the camera
        // lock this view holds itself; the wheel over a window scrolls the window.
        private static int ReadMountedZoomDirection()
        {
            if (InputFocusGuard.IsTextFieldFocused()) return 0;
            if (GameSettings.ZOOM_IN.GetKeyDown(true)) return 1;
            if (GameSettings.ZOOM_OUT.GetKeyDown(true)) return -1;
            float wheel = Input.GetAxis("Mouse ScrollWheel");
            if (wheel == 0f) return 0;
            if (IsPointerOverWindow()) return 0;
            return wheel > 0f ? 1 : -1;
        }

        private static bool IsPointerOverWindow()
        {
            Vector3 mouse = Input.mousePosition;
            return ParsekUiScale.DrawnWindowIdAt(new Vector2(mouse.x, Screen.height - mouse.y)) >= 0
                || (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject());
        }

        // The hidden watch camera must not turn or zoom while the player looks through a ship's.
        private void SetMountedLock(bool hold)
        {
            if (hold == mountedLockHeld) return;
            mountedLockHeld = hold;
            if (hold)
                InputLockManager.SetControlLock(ControlTypes.CAMERACONTROLS, MountedCameraLockId);
            else
                InputLockManager.RemoveControlLock(MountedCameraLockId);
        }

        private void SetMountedFilter(int filter)
        {
            if (filter == mountedFilter) return;
            mountedFilter = filter;
            hullcam.SetFilter(filter);
        }

        // The picture against the ship's part, read when the main camera is about to draw: the
        // planets' camera must look the same way, or the planet would show from the old view.
        private void LogMountedPictureCheck(Camera camera)
        {
            Transform part = FindChosenPart();
            if (part == null || !PlaceMountedChoice(part, out Vector3 position, out Quaternion rotation)) return;
            ScaledCamera scaled = ScaledCamera.Instance;
            float planets = scaled != null ? Quaternion.Angle(scaled.transform.rotation, rotation) : -1f;
            float sky = scaled != null && scaled.galaxyCamera != null
                ? Quaternion.Angle(scaled.galaxyCamera.transform.rotation, rotation) : -1f;
            float orbitDistance = FlightCamera.fetch.transform.parent != null
                ? Vector3.Distance(position, FlightCamera.fetch.transform.parent.position) : -1f;
            ParsekLog.Info("CameraFollow", string.Format(CultureInfo.InvariantCulture,
                "Watch mounted camera picture check: {0} posErrM={1:F3} turnErrDeg={2:F2} planetsTurnErrDeg={3:F2} skyTurnErrDeg={4:F2} fov={5:F1} near={6:F2} fromShipCentreM={7:F1}",
                mountedChoice, Vector3.Distance(camera.transform.position, position),
                Quaternion.Angle(camera.transform.rotation, rotation), planets, sky,
                camera.fieldOfView, camera.nearClipPlane, orbitDistance));
            if (mountedChoice.Cabin != null)
                ParsekLog.Info("CameraFollow", "Watch cabin picture check: " + mountedChoice + " " + cabinView.DescribePicture(camera));
            if (mountedChoice.IsEyes)
                ParsekLog.Info("CameraFollow", "Watch kerbal picture check: " + mountedChoice + " " + kerbalView.DescribePicture(part));
        }
    }
}
