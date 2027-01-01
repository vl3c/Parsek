using System;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The far watch's camera carry (design-far-watch.md 7.7): the view relative to the watched
    /// ghost is kept across the takeover (near watch -> drone) and across the hand-back when the
    /// near watch resumes on the ghost. Stock's FlightCamera reads its frame from the ACTIVE
    /// vessel, so after a switch the same camPitch / camHdg point another way; the carry writes
    /// the angles in the frame stock reads next (<see cref="FarWatchCameraCarry"/>) and stops
    /// stock's frame blend, which a changed AUTO mode would otherwise start from the old frame.
    /// </summary>
    internal sealed partial class FarWatchController
    {
        // The takeover's view, read in onVesselSwitching while the ship is still active.
        private bool switchHorizonValid;
        private Vector3 switchHorizonDir;
        private float switchCameraPitchRad, switchCameraHdgRad;

        // The hand-back's view, for the near watch that resumes on the ghost.
        private bool handbackCameraPending;
        private Vector3 handbackCameraHorizonDir;
        private float handbackCameraDistance;
        private float handbackCameraPitchRad, handbackCameraHdgRad;
        private WatchCameraMode handbackWatchMode;
        private bool handbackWatchModeOverride;
        private bool handbackWatchAutoModeHeld;
        // The hull camera, cabin seat or kerbal's eyes chosen with V, null for the normal view.
        private WatchMountedCamera carriedMountedCamera;
        private float carriedMountedFov;

        // The measured check a few frames after a carry.
        private bool cameraCheckPending;
        private int cameraCheckArmedFrame;
        // The takeover's view, held until the drone's first follow write moves its frame to the ghost.
        private bool takeoverViewHoldPending;

        /// <summary>A takeover made the drone the active vessel and it still stands beside the ship.</summary>
        internal bool IsDroneStillAtShip => takeoverViewHoldPending;
        private Vector3 cameraCheckHorizonDir;
        private string cameraCheckAt;

        // Stock's protected FlightCamera.FoRlerp, looked up once per controller: a miss is remembered.
        private FieldInfo flightCameraFoRLerp;
        private bool flightCameraFoRLerpLookedUp;

        /// <summary>
        /// The camera's offset from its pivot in the horizon of the body under the pivot (the
        /// watched ghost's), as a unit direction, and the distance.
        /// </summary>
        private bool TryReadCameraHorizon(FlightCamera cam, out Vector3 horizonDir, out float distance)
            => TryReadCameraHorizon(cam, null, out horizonDir, out distance);

        /// <summary>The same in the horizon of <paramref name="body"/>; null reads the body under the pivot.</summary>
        private bool TryReadCameraHorizon(FlightCamera cam, CelestialBody body, out Vector3 horizonDir, out float distance)
        {
            horizonDir = Vector3.zero;
            distance = 0f;
            if (cam == null)
                return false;
            Transform pivot = cam.GetPivot();
            if (pivot == null)
                return false;
            Vector3 pivotPos = pivot.position;
            Vector3 offset = WatchViewOffset(cam, pivot);
            distance = offset.magnitude;
            if (!(distance > 1e-3f))
                return false;
            Vector3 up, north, east;
            if (!TryHorizonAt(pivotPos, body ?? FlightGlobals.getMainBody((Vector3d)pivotPos), out up, out north, out east))
                return false;
            horizonDir = FarWatchCameraCarry.ToHorizon(offset / distance, up, north, east);
            return true;
        }

        /// <summary>
        /// The watch camera's offset from its pivot. While a mod holds stock's camera away from the
        /// pivot (Camera Tools, 7.10), the picture is the mod's, so the view under it comes from
        /// stock's angles and zoom.
        /// </summary>
        private Vector3 WatchViewOffset(FlightCamera cam, Transform pivot)
        {
            if (cam.transform.parent != pivot)
            {
                FarWatchCameraFrame frame = FarWatchCameraCarry.ResolveFrame(cam.mode, cam.autoMode);
                if (frame != FarWatchCameraFrame.Unsupported)
                    return FarWatchCameraCarry.ComposeDirection(
                        host.ReadWatchCameraFrame(frame != FarWatchCameraFrame.SurfaceNorth),
                        cam.camPitch, cam.camHdg) * cam.Distance;
            }
            return cam.transform.position - pivot.position;
        }

        private static bool TryHorizonAt(Vector3 pivotPos, out Vector3 up, out Vector3 north, out Vector3 east)
        {
            return TryHorizonAt(pivotPos, FlightGlobals.getMainBody((Vector3d)pivotPos), out up, out north, out east);
        }

        private static bool TryHorizonAt(Vector3 pivotPos, CelestialBody body, out Vector3 up, out Vector3 north, out Vector3 east)
        {
            up = north = east = Vector3.zero;
            if (body == null || body.bodyTransform == null)
                return false;
            return FarWatchCameraCarry.TryHorizonBasis(pivotPos, (Vector3)body.position, body.bodyTransform.up,
                out up, out north, out east);
        }

        /// <summary>The camera's offset from its pivot for a view carry (<see cref="FarWatchCameraCarry.SettledOffset"/>).</summary>
        private static Vector3 SettledCameraOffset(FlightCamera cam, Transform pivot)
            => FarWatchCameraCarry.SettledOffset(cam.transform.position - pivot.position, cam.Distance);

        /// <summary>
        /// onVesselSwitching: the takeover's view relative to the ghost, beside the world offset.
        /// Only a near watch's camera looks at the ghost here; a direct far start's camera still
        /// sits on the ship, so there is no ghost-relative view to carry or check.
        /// </summary>
        private void CaptureSwitchHorizon(FlightCamera cam)
        {
            takeoverViewHoldPending = false;
            switchCameraPitchRad = cam.camPitch;
            switchCameraHdgRad = cam.camHdg;
            float dist;
            switchHorizonValid = host.IsWatchingGhost && TryReadCameraHorizon(cam, out switchHorizonDir, out dist);
        }

        // The drone frame hold (7.7): stock's pick when the hold began, a view carry into the held
        // frame still owed, and the last logged state (the held mode, and stock's own pick).
        private bool droneFrameHoldActive;
        private FlightCamera.Modes droneFrameHoldStartFrame;
        private bool holdStartCarryPending;
        private bool holdCarryEasesRoll; // a near-ground flip under the hold, not its start
        // Free near the ground holds the horizon frame, as stock does below 2 km (IsNearGroundForFree).
        private bool freeNearGround;
        private string lastHeldDroneFrameKey;
        private string lastStockDroneFrameKey;

        // The angles the player last had in each watch camera mode during this hold (V, 7.7):
        // stock's camPitch / camHdg in the held frame (HorizonLocked the ghost's surface north,
        // Free the stars), so a mode comes back facing the way the player left it.
        private bool toggleViewFreeValid, toggleViewLockedValid;
        private float toggleViewFreePitch, toggleViewFreeHdg, toggleViewLockedPitch, toggleViewLockedHdg;

        // The still check (7.7, owner 2026-12-14: the camera moves only at a set point): the
        // angles at the last set point, the target and mode they belong to, and the frame Parsek
        // last wrote the camera's angles itself.
        private bool stillRefValid;
        private float stillRefPitch, stillRefHdg;
        private Transform stillRefTarget;
        private WatchCameraMode stillRefMode;
        private int cameraSetPointFrame = FarWatchCameraCarry.NoSetPointFrame;
        private int playerCameraInputFrame = FarWatchCameraCarry.NoSetPointFrame;

        // The far watch's mode ease under way (7.7): V or stock's rule on the ghost changed the
        // watch camera mode, the drone's frame flipped at once and the view eases in it.
        private WatchCameraEaseState modeEase;
        private Transform modeEaseTarget;

        // The watch switched to another ship (7.7): the drone, whose place gives stock the horizon,
        // reaches it only at its next follow write, so until then the picture is turned to the
        // ghost's horizon. The first such picture's view in that horizon, for the log.
        private bool ghostSwitchFramePending;
        private int ghostSwitchTurnedFrames;
        private float ghostSwitchTurnDeg;
        private Quaternion ghostSwitchFirstView;

        // The camera as the last LateUpdate left it, for a V press: the near watch's own toggle
        // restore moves the camera before the far watch sees the press.
        private bool viewSampleValid;
        private WatchCameraMode viewSampleMode;
        private float viewSamplePitch, viewSampleHdg, viewSampleDist;

        // The SOI turn (7.7): the body under the watched ghost last frame, the camera's offset from
        // its pivot then, and a turn under way.
        private string soiSwingLastBody;
        private bool soiLastOffsetValid;
        private Vector3 soiLastOffset;
        private Vector3 soiLastForward, soiLastUp; // the view then, the roll included
        private bool soiSwingActive;
        internal bool IsSoiTurnActive => soiSwingActive;
        private float soiSwingStartReal;
        private Vector3 soiSwingFrom, soiSwingTo;

        /// <summary>
        /// A new far watch starts with no frame hold, no remembered V views and no SOI turn: a hold
        /// is released only on a frame stock asks for the drone's camera mode with no ghost
        /// watched, which a lost drone or a non-AUTO camera mode never gives.
        /// </summary>
        private void ResetCameraFrameHoldState()
        {
            if (droneFrameHoldActive || soiSwingActive)
                ParsekLog.Info(CameraTag, "far watch camera frame hold reset: a new far watch started holdActive="
                    + droneFrameHoldActive + " soiTurn=" + soiSwingActive);
            droneFrameHoldActive = false;
            lastHeldDroneFrameKey = null;
            lastStockDroneFrameKey = null;
            toggleViewFreeValid = toggleViewLockedValid = false;
            viewSampleValid = false;
            holdStartCarryPending = false;
            ghostSwitchFramePending = false;
            freeNearGround = false;
            stillRefValid = false;
            soiSwingLastBody = null;
            soiLastOffsetValid = false;
            soiSwingActive = false;
            StopModeEase("new-far-watch");
        }

        /// <summary>
        /// The drone's AUTO camera mode for <c>FlightCamera.GetAutoModeForVessel</c> (7.7, the
        /// frame hold): while a far watch watches a ghost, FREE (the ghost's local horizon) in
        /// HorizonLocked and ORBITAL (fixed to the stars) in Free; else stock's own <paramref name="stockMode"/>. Logs when the hold begins or its mode changes, and when
        /// stock's own pick changes under the hold (a segment handoff, an orbit-kind change).
        /// </summary>
        internal FlightCamera.Modes ResolveDroneAutoMode(Vessel v, FlightCamera.Modes stockMode)
        {
            bool running = IsRunning;
            bool isDrone = CameraDrone.Is(v);
            if (!isDrone)
                return stockMode;
            bool watching = host.IsWatchingGhost;
            WatchCameraMode watchMode = watching ? host.WatchCameraModeForFarWatch : WatchCameraMode.Free;
            // The hold begins once the drone sits at the ghost (Following, no follow jump pending):
            // at the takeover it is still beside the ship, and a handoff jump is pending for a tick.
            if (running && watching && !droneFrameHoldActive)
            {
                if (state != FarWatchState.Following || followJumpPending)
                    return stockMode;
                freeNearGround = FarWatchCameraCarry.IsNearGroundForFree(ReadHeightForFree(v), false);
                FlightCamera.Modes startHeld;
                FarWatchCameraCarry.TryResolveHeldAutoMode(running, watching, isDrone, watchMode, freeNearGround, out startHeld);
                droneFrameHoldActive = true;
                toggleViewFreeValid = toggleViewLockedValid = false;
                viewSampleValid = false;
                droneFrameHoldStartFrame = stockMode;
                // Stock picked another frame than the held one: the view on screen is carried into
                // the held frame on the next camera tick, so the hold's start does not swing it.
                holdStartCarryPending = stockMode != startHeld;
                holdCarryEasesRoll = false;
            }
            if (droneFrameHoldActive)
            {
                double heightM = ReadHeightForFree(v);
                bool near = FarWatchCameraCarry.IsNearGroundForFree(heightM, freeNearGround);
                if (near != freeNearGround)
                {
                    freeNearGround = near;
                    ParsekLog.Info(CameraTag, string.Format(CultureInfo.InvariantCulture,
                        "far watch camera Free near the ground: nearGround={0} radarAltM={1:F0} watchMode={2}",
                        near, heightM, watchMode));
                    // In Free the frame changes here: the view on screen is carried into it.
                    if (watchMode == WatchCameraMode.Free)
                    {
                        holdCarryEasesRoll = !holdStartCarryPending && !ghostSwitchFramePending;
                        holdStartCarryPending = true;
                    }
                }
            }
            FlightCamera.Modes held;
            if (!droneFrameHoldActive
                || !FarWatchCameraCarry.TryResolveHeldAutoMode(running, watching, isDrone, watchMode, freeNearGround, out held))
            {
                if (droneFrameHoldActive)
                {
                    ParsekLog.Info(CameraTag, "far watch camera frame released to stock: autoMode=" + stockMode
                        + (running ? " (no ghost watched)" : " (far watch not running)"));
                    StopModeEase("frame-released");
                }
                droneFrameHoldActive = false;
                lastHeldDroneFrameKey = null;
                lastStockDroneFrameKey = null;
                return stockMode;
            }
            string heldKey = watchMode + ">" + held;
            if (heldKey != lastHeldDroneFrameKey)
            {
                ParsekLog.Info(CameraTag, "far watch camera frame held: watchMode=" + watchMode
                    + " autoMode=" + held + " stockAutoMode=" + stockMode
                    + " startFrame=" + droneFrameHoldStartFrame + " startCarry=" + holdStartCarryPending);
                lastHeldDroneFrameKey = heldKey;
                lastStockDroneFrameKey = stockMode.ToString();
            }
            else if (stockMode.ToString() != lastStockDroneFrameKey)
            {
                ParsekLog.VerboseRateLimited(CameraTag, "frame-kept-across-stock-change",
                    "far watch camera frame kept across a stock change: watchMode="
                    + watchMode + " autoMode=" + held + " stockAutoMode=" + lastStockDroneFrameKey + ">" + stockMode
                    + " ghost=" + host.WatchedRecordingIndex, 2.0);
                lastStockDroneFrameKey = stockMode.ToString();
            }
            return held;
        }

        /// <summary>The height <see cref="FarWatchCameraCarry.HeightForFree"/> gives for the drone and the watched ghost.</summary>
        private double ReadHeightForFree(Vessel drone)
        {
            GhostPlaybackState ghost = host.WatchedGhostStateForFarWatch(host.WatchedRecordingIndex);
            CelestialBody body = drone.mainBody;
            if (ghost == null || body == null
                || !string.Equals(ghost.lastInterpolatedBodyName, body.bodyName, StringComparison.Ordinal))
                return drone.radarAltitude;
            double maxTerrain = body.pqsController != null
                ? body.pqsController.radiusMax - body.pqsController.radius : 0.0;
            return FarWatchCameraCarry.HeightForFree(drone.radarAltitude, ghost.lastInterpolatedAltitude, maxTerrain);
        }

        /// <summary>
        /// A watch camera mode change (a V press, or stock's rule on the ghost) during a far watch
        /// that holds the drone's frame (7.7, owner 2026-12-13): the held frame follows the mode
        /// (HorizonLocked the ghost's horizon, Free the stars), and each mode keeps its own angles
        /// in its frame. The frame flips at once and the view eases from the one on screen to the
        /// new mode's angles over stock's blend time (owner 2026-12-14 21:24Z,
        /// <see cref="WatchCameraModeEase"/>). The angles the player leaves (as the last
        /// LateUpdate left them: the near watch's toggle restore has moved the camera by now) are
        /// kept for mode <paramref name="from"/>; mode <paramref name="to"/> gets the angles the
        /// player last had in it, else the view on screen read in its frame (Free) or that view's
        /// bearing at <see cref="FarWatchCameraCarry.ToggleDefaultElevationDeg"/> (HorizonLocked,
        /// <see cref="FarWatchCameraCarry.ToggleTargetAngles"/>). The zoom stays the player's.
        /// With <paramref name="carryView"/> (stock's rule on the ghost, owner report 2026-12-21)
        /// the view on screen stays whatever <paramref name="to"/> had saved, and only the part of
        /// it outside stock's pitch range eases. With <paramref name="cut"/> (the watch just
        /// switched to another ship) nothing eases: the angles apply at once.
        /// False (nothing written) outside a held far watch.
        /// </summary>
        internal bool ApplyWatchCameraModeToggle(WatchCameraMode from, WatchCameraMode to, bool carryView, bool cut)
        {
            if (!IsRunning || !droneFrameHoldActive || !host.IsWatchingGhost)
                return false;
            FlightCamera cam = FlightCamera.fetch;
            Vessel active = FlightGlobals.ActiveVessel;
            if (cam == null || active == null || !CameraDrone.Is(active))
                return false;
            // The frame the view on screen is held in, before the read below may flip it.
            FlightCamera.Modes heldBefore;
            FarWatchCameraCarry.TryResolveHeldAutoMode(true, true, true, from, freeNearGround, out heldBefore);
            // The held frame of mode `to` (the near watch has switched the mode by now).
            FlightCamera.Modes autoFor = FlightCamera.GetAutoModeForVessel(active);
            FarWatchCameraFrame toFrame = FarWatchCameraCarry.ResolveFrame(cam.mode, autoFor);
            if (toFrame == FarWatchCameraFrame.Unsupported)
            {
                ParsekLog.Info(CameraTag, "far watch camera mode toggle: the camera mode has no frame the carry models; stock's angles kept mode="
                    + cam.mode + " autoMode=" + autoFor + " to=" + to);
                return false;
            }
            if (soiSwingActive)
            {
                soiSwingActive = false;
                ParsekLog.Info(CameraTag, "far watch camera SOI turn stopped: the watch camera mode changed");
            }
            bool sampled = viewSampleValid && viewSampleMode == from;
            float fromPitch = sampled ? viewSamplePitch : cam.camPitch;
            float fromHdg = sampled ? viewSampleHdg : cam.camHdg;
            float dist = sampled ? viewSampleDist : cam.Distance;
            float shownPitch = fromPitch, shownHdg = fromHdg;
            // A mode ease under way: the mode left keeps the view it was going to.
            if (modeEase.Active && modeEase.ToMode == from)
            {
                fromPitch = modeEase.ToPitch;
                fromHdg = modeEase.ToHdg;
            }
            StopModeEase("mode-changed");
            if (from == WatchCameraMode.HorizonLocked)
            {
                toggleViewLockedValid = true;
                toggleViewLockedPitch = fromPitch;
                toggleViewLockedHdg = fromHdg;
            }
            else
            {
                toggleViewFreeValid = true;
                toggleViewFreePitch = fromPitch;
                toggleViewFreeHdg = fromHdg;
            }
            bool remembered = to == WatchCameraMode.HorizonLocked ? toggleViewLockedValid : toggleViewFreeValid;
            // No view kept for `to` yet: the view on screen, read in `to`'s frame. Free keeps it
            // as it is; HorizonLocked keeps its bearing and looks down at the body.
            Transform pivot = cam.GetPivot();
            Vector3 lastOffset = soiLastOffsetValid ? soiLastOffset
                : (pivot != null ? cam.transform.position - pivot.position : Vector3.zero);
            if (carryView)
                lastOffset = FarWatchCameraCarry.ViewBeforeModeChange(host.IsMapViewOnForFarWatch, lastOffset,
                    host.ReadWatchCameraFrame(heldBefore == FlightCamera.Modes.ORBITAL),
                    shownPitch, shownHdg);
            float onScreenPitch = cam.camPitch, onScreenHdg = cam.camHdg, onScreenDist;
            bool viewRead = FarWatchCameraCarry.TryDecomposeOffset(
                host.ReadWatchCameraFrame(toFrame != FarWatchCameraFrame.SurfaceNorth),
                lastOffset, out onScreenPitch, out onScreenHdg, out onScreenDist);
            bool onScreen = !remembered && viewRead;
            float toPitch, toHdg;
            FarWatchCameraCarry.ToggleTargetAngles(remembered,
                to == WatchCameraMode.HorizonLocked ? toggleViewLockedPitch : toggleViewFreePitch,
                to == WatchCameraMode.HorizonLocked ? toggleViewLockedHdg : toggleViewFreeHdg,
                onScreenHdg, out toPitch, out toHdg);
            if (!remembered && onScreen && to == WatchCameraMode.Free)
                toPitch = onScreenPitch;
            bool carried = carryView && viewRead;
            if (carried)
            {
                toPitch = FarWatchCameraCarry.ClampPitchRad(onScreenPitch, cam.minPitch, cam.maxPitch);
                toHdg = onScreenHdg;
            }
            if (cam.mode == FlightCamera.Modes.AUTO && cam.autoMode != autoFor)
                cam.autoMode = autoFor;
            // Stock blends between frames when its AUTO mode changes; the angles are written for
            // the new frame, so the frame blend is skipped and the view eases in the new frame
            // from the one on screen to the new mode's angles instead.
            SetFrameBlendDone(cam);
            // The read above may have flipped the near-ground frame (the first frame on another
            // ghost): the view is written for that frame here, so no carry may stop the ease.
            holdStartCarryPending = false;
            bool eased = !cut && viewRead && !WatchCameraModeEase.IsNegligible(onScreenPitch, onScreenHdg, toPitch, toHdg);
            float sharpness = cam.orientationSharpness;
            if (eased)
            {
                modeEase = WatchCameraModeEase.Start(ReadRealtimeCore(), WatchCameraModeEase.EaseSeconds(sharpness),
                    from, to, onScreenPitch, onScreenHdg, toPitch, toHdg, host.WatchCameraModeChangeByPlayerForFarWatch ? "toggle" : "orbit");
                modeEaseTarget = cam.Target;
                WatchCameraModeEase.HoldPitchRange(ref modeEase, cam);
                cam.camPitch = onScreenPitch;
                cam.camHdg = onScreenHdg;
            }
            else
            {
                cam.camPitch = toPitch;
                cam.camHdg = toHdg;
            }
            MarkCameraSetPoint();
            if (dist > 0f && !float.IsNaN(dist) && !float.IsInfinity(dist))
                cam.SetDistance(dist);
            viewSampleValid = false;
            ParsekLog.Info(CameraTag, string.Format(CultureInfo.InvariantCulture,
                "far watch camera mode toggle: from={0} to={1} frame={9} view={2} fromSource={3} fromPitch={4:F1} fromHdg={5:F1} toPitch={6:F1} toHdg={7:F1} dist={8:F1} applied=True eased={10} cut={11}",
                from, to, carried ? "carried" : (remembered ? "remembered" : (onScreen ? "on-screen" : "default")), sampled ? "last-frame" : "camera",
                fromPitch * Mathf.Rad2Deg, fromHdg * Mathf.Rad2Deg, toPitch * Mathf.Rad2Deg, toHdg * Mathf.Rad2Deg, dist,
                FarWatchCameraCarry.FrameToken(toFrame), eased, cut));
            if (eased)
                ParsekLog.Info(CameraTag, WatchCameraModeEase.FormatStartLine(modeEase, sharpness, true));
            return true;
        }

        /// <summary>Before the watch switches to another ship: a mode ease under way counts as done
        /// (the near watch has written its last angles), and the mode keeps the view it was going to.</summary>
        internal void SettleModeEaseForGhostSwitch()
        {
            if (!modeEase.Active)
                return;
            if (viewSampleValid && viewSampleMode == modeEase.ToMode)
            {
                viewSamplePitch = modeEase.ToPitch;
                viewSampleHdg = modeEase.ToHdg;
            }
            StopModeEase("ghost-switch");
            MarkCameraSetPoint();
        }

        /// <summary>
        /// The watch is on another ship, the drone not yet (7.7, owner 2026-12-23: the camera is
        /// right from the first picture, nothing turns). An SOI turn is for the ghost flying into
        /// another body's space, not for a switch to a ship that is there. In Free, a held frame
        /// that differs at the new ship (near the ground against in space) applies now with the
        /// line of sight kept.
        /// </summary>
        internal void PlaceViewForGhostSwitch()
        {
            FlightCamera cam = FlightCamera.fetch;
            Vessel active = FlightGlobals.ActiveVessel;
            if (!IsRunning || !droneFrameHoldActive || cam == null || active == null || !CameraDrone.Is(active))
                return;
            bool soiTurnDropped = soiSwingActive;
            soiSwingActive = false;
            soiSwingLastBody = null;
            ghostSwitchFramePending = true;
            ghostSwitchTurnedFrames = 0;
            Vector3 sight = FarWatchCameraCarry.ComposeDirection(
                host.ReadWatchCameraFrame(cam.autoMode == FlightCamera.Modes.ORBITAL),
                cam.camPitch, cam.camHdg);
            FlightCamera.GetAutoModeForVessel(active); // reads the new ship's height, may flip the held frame
            bool frameChanged = holdStartCarryPending;
            if (frameChanged)
            {
                holdStartCarryPending = false;
                FarWatchCameraFrame frame;
                string autoMode;
                float p, h, d;
                TryWriteCarriedView(cam, active, sight * cam.Distance, out frame, out autoMode, out p, out h, out d);
            }
            MarkCameraSetPoint();
            ParsekLog.Info(CameraTag, string.Format(CultureInfo.InvariantCulture,
                "far watch camera set for the new ghost: rec=#{0} mode={1} autoMode={2} frameChanged={3} soiTurnDropped={4} pitch={5:F1} hdg={6:F1}",
                host.WatchedRecordingIndex, host.WatchCameraModeForFarWatch, cam.autoMode, frameChanged, soiTurnDropped,
                cam.camPitch * Mathf.Rad2Deg, cam.camHdg * Mathf.Rad2Deg));
        }

        /// <summary>
        /// Right after stock's <c>FlightCamera.UpdateCameraTransform</c>. Stock composes the
        /// horizon view in <c>FlightGlobals.GetFoR(SRF_NORTH)</c>, whose up is the active vessel's
        /// (decompiled 1.12.5). After a switch to another ship the drone is still at the last one
        /// for a picture or more, up to half a planet away, so the pivot is turned from the drone's
        /// horizon to the ghost's until the two agree. The stars Free holds are the same anywhere.
        /// </summary>
        internal void TurnPivotToGhostFrame(FlightCamera cam, Transform pivot)
        {
            if (!ghostSwitchFramePending || takeoverViewHoldPending) // held: stock was given the ghost's horizon already
                return;
            Vessel active = FlightGlobals.ActiveVessel;
            if (!IsRunning || !droneFrameHoldActive || !host.IsWatchingGhost || active == null || !CameraDrone.Is(active)
                || cam.mode != FlightCamera.Modes.AUTO)
            {
                ghostSwitchFramePending = false;
                return;
            }
            Quaternion atDrone = FlightGlobals.GetFoR(FoRModes.SRF_NORTH);
            Quaternion atGhost = FlightGlobals.GetFoR(FoRModes.SRF_NORTH, pivot);
            float turnDeg = FarWatchCameraCarry.AngleBetweenDeg(atDrone * Vector3.up, atGhost * Vector3.up);
            bool arrived = !(turnDeg > FarWatchCameraCarry.GhostSwitchFrameDeg);
            if (cam.autoMode != FlightCamera.Modes.FREE)
            {
                // The stars: nothing to turn, but the new ghost's first reading may still bring
                // the horizon before the drone is there.
                ghostSwitchFramePending = !arrived;
                return;
            }
            if (!arrived)
                pivot.rotation = atGhost * Quaternion.Inverse(atDrone) * pivot.rotation;
            Quaternion view = Quaternion.Inverse(atGhost) * pivot.rotation;
            if (!arrived)
            {
                if (ghostSwitchTurnedFrames++ == 0)
                {
                    ghostSwitchFirstView = view;
                    ghostSwitchTurnDeg = turnDeg;
                }
                return;
            }
            ghostSwitchFramePending = false;
            ParsekLog.Info(CameraTag, string.Format(CultureInfo.InvariantCulture,
                "far watch camera drone at the new ghost: rec=#{0} turnedFrames={1} turnDeg={2:F1} viewStepDeg={3}",
                host.WatchedRecordingIndex, ghostSwitchTurnedFrames, ghostSwitchTurnedFrames > 0 ? ghostSwitchTurnDeg : turnDeg,
                ghostSwitchTurnedFrames > 0
                    ? Quaternion.Angle(ghostSwitchFirstView, view).ToString("F1", CultureInfo.InvariantCulture) : "none"));
        }

        /// <summary>
        /// The watch's entry framing was written again in another mode by the ghost's first class
        /// reading: the held frame of that mode applies at once with no blend and no ease, no
        /// mode keeps a view from before it, and a rewatch still under its curtain writes the pad
        /// framing again (which also counts the curtain's frames from here).
        /// </summary>
        internal void PlaceEntryView()
        {
            StopModeEase("entry-framing");
            toggleViewFreeValid = toggleViewLockedValid = false;
            viewSampleValid = false;
            FlightCamera cam = FlightCamera.fetch;
            Vessel active = FlightGlobals.ActiveVessel;
            if (cam == null || active == null || !CameraDrone.Is(active))
                return;
            if (cam.mode == FlightCamera.Modes.AUTO)
                cam.autoMode = FlightCamera.GetAutoModeForVessel(active);
            SetFrameBlendDone(cam);
            holdStartCarryPending = false;
            MarkCameraSetPoint();
            if (rewatchPadFramed && !curtainLifted)
                ApplyRewatchPadFraming();
        }

        /// <summary>
        /// The rewatch found its lost watch again and wrote the view it had before (design 7.7):
        /// the frame hold starts here with no blend and no carry over that view, and the two modes
        /// keep the angles the player left them at.
        /// </summary>
        internal void PlaceLostWatchView()
        {
            FlightCamera cam = FlightCamera.fetch;
            Vessel active = FlightGlobals.ActiveVessel;
            if (cam == null || active == null || !CameraDrone.Is(active))
                return;
            bool freeValid = toggleViewFreeValid, lockedValid = toggleViewLockedValid;
            FlightCamera.Modes held = FlightCamera.GetAutoModeForVessel(active); // starts the hold, which clears them
            toggleViewFreeValid = freeValid;
            toggleViewLockedValid = lockedValid;
            if (cam.mode == FlightCamera.Modes.AUTO)
                cam.autoMode = held;
            SetFrameBlendDone(cam);
            holdStartCarryPending = false;
            MarkCameraSetPoint();
        }

        /// <summary>
        /// Writes the view <paramref name="worldOffset"/> from the pivot as stock's angles in the
        /// frame the camera reads next for <paramref name="active"/>, the vessel that now holds
        /// focus. False when the mode has no frame the carry models (the caller falls back).
        /// </summary>
        private bool TryWriteCarriedView(FlightCamera cam, Vessel active, Vector3 worldOffset,
            out FarWatchCameraFrame frame, out string autoMode, out float pitchRad, out float hdgRad, out float dist)
        {
            pitchRad = hdgRad = dist = 0f;
            FlightCamera.Modes autoFor = FlightCamera.GetAutoModeForVessel(active);
            autoMode = autoFor.ToString();
            frame = FarWatchCameraCarry.ResolveFrame(cam.mode, autoFor);
            if (frame == FarWatchCameraFrame.Unsupported)
                return false;
            // Stock resets its frame blend when the AUTO mode changes (LateUpdate: lastFoR =
            // frameOfReference; FoRlerp = 0), which would swing the view from the old vessel's
            // frame; the carried angles are written for the new frame, so the blend is skipped
            // the way stock's own setModeImmediate does.
            if (cam.mode == FlightCamera.Modes.AUTO && cam.autoMode != autoFor)
                cam.autoMode = autoFor;
            SetFrameBlendDone(cam);
            StopModeEase("carry");
            Quaternion f = host.ReadWatchCameraFrame(frame != FarWatchCameraFrame.SurfaceNorth);
            if (!FarWatchCameraCarry.TryDecomposeOffset(f, worldOffset, out pitchRad, out hdgRad, out dist))
                return false;
            cam.camPitch = pitchRad;
            cam.camHdg = hdgRad;
            cam.SetDistance(dist);
            MarkCameraSetPoint();
            return true;
        }

        private void SetFrameBlendDone(FlightCamera cam)
        {
            try
            {
                if (!flightCameraFoRLerpLookedUp)
                {
                    flightCameraFoRLerpLookedUp = true;
                    flightCameraFoRLerp = typeof(FlightCamera).GetField("FoRlerp",
                        BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                    if (flightCameraFoRLerp == null)
                        ParsekLog.Warn(CameraTag, "stock FlightCamera.FoRlerp not found; the camera carry may blend frames");
                }
                if (flightCameraFoRLerp != null)
                    flightCameraFoRLerp.SetValue(cam, 1f);
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(CameraTag, "camera-carry-forlerp-threw",
                    "camera carry frame blend write threw " + ex.GetType().Name + ": " + ex.Message, 5.0);
            }
        }

        /// <summary>
        /// The takeover's placement (7.1 step 6), after watch mode re-targeted the ghost: the world
        /// offset captured in onVesselSwitching (the same instant, so the same view relative to
        /// the ghost) written in the drone's frame. Falls back to stock's own placement, which
        /// decomposes against the frame of the vessel that just lost focus, for an unmodelled mode.
        /// </summary>
        private void PlaceSwitchCameraCarried(FlightCamera cam, Transform pivot)
        {
            Vessel active = drone;
            FarWatchCameraFrame frame = FarWatchCameraFrame.Unsupported;
            string autoMode = "none";
            float p = 0f, h = 0f, d = 0f;
            // The drone still sits beside the ship at the switch; its first follow write moves it,
            // and with it the frame, to the ghost. Until then the horizon is read at the ghost, as
            // the near watch does, so the picture does not lean for those frames. The view is
            // written again after that write and the check waits for it (a direct far start is
            // placed after that write already).
            takeoverViewHoldPending = followGhost && followJumpPending;
            bool applied = active != null
                && TryWriteCarriedView(cam, active, switchCameraOffset, out frame, out autoMode, out p, out h, out d);
            if (!applied)
            {
                cam.SetCamCoordsFromPosition(pivot.position + switchCameraOffset);
                MarkCameraSetPoint();
                p = cam.camPitch;
                h = cam.camHdg;
                d = switchCameraOffset.magnitude;
            }
            float hp = 0f, hh = 0f;
            if (switchHorizonValid)
                FarWatchCameraCarry.HorizonAngles(switchHorizonDir, out hp, out hh);
            takeoverViewHoldPending = applied && followGhost && followJumpPending;
            ParsekLog.Info(CameraTag, FarWatchCameraCarry.FormatCarryLine("takeover", cam.mode.ToString(), autoMode, frame,
                host.WatchCameraModeNameForFarWatch, switchCameraPitchRad, switchCameraHdgRad, p, h, d, hp, hh, applied)
                + " viewFrom=" + (switchHorizonValid ? "ghost" : "ship")
                + " heldToFirstWrite=" + (takeoverViewHoldPending ? "True" : "False"));
            if (switchHorizonValid && !takeoverViewHoldPending)
                ArmCameraCheck("takeover", switchHorizonDir);
        }

        /// <summary>Before the drone's first follow write (<paramref name="firstWrite"/>): the camera's offset from its pivot, while the takeover's view is held.</summary>
        private bool TryReadViewBeforeDroneJump(bool firstWrite, out Vector3 offset)
        {
            offset = Vector3.zero;
            if (!firstWrite || !takeoverViewHoldPending)
                return false;
            FlightCamera cam = FlightCamera.fetch;
            Transform pivot = cam != null ? cam.GetPivot() : null;
            if (pivot == null)
            {
                takeoverViewHoldPending = false;
                return false;
            }
            offset = SettledCameraOffset(cam, pivot);
            return offset.sqrMagnitude > 1e-6f;
        }

        /// <summary>
        /// After the drone's first follow write: the view held by <see cref="TryReadViewBeforeDroneJump"/>
        /// (<paramref name="held"/>) written in the drone's frame at the ghost (the write moved the
        /// frame <paramref name="droneMoveM"/> metres), so the takeover keeps the view the near watch had.
        /// </summary>
        private void ReplaceViewAfterDroneJump(bool held, Vector3 offset, double droneMoveM)
        {
            if (!held)
                return;
            takeoverViewHoldPending = false;
            FlightCamera cam = FlightCamera.fetch;
            if (cam == null || drone == null)
                return;
            FarWatchCameraFrame frame;
            string autoMode;
            float p, h, d;
            float beforeP = cam.camPitch, beforeH = cam.camHdg;
            bool applied = TryWriteCarriedView(cam, drone, offset, out frame, out autoMode, out p, out h, out d);
            ParsekLog.Info(CameraTag, string.Format(ic,
                "far watch camera carry at the first follow write: frame={0} beforePitchDeg={1} beforeHdgDeg={2} afterPitchDeg={3} afterHdgDeg={4} distM={5} droneMoveM={6} applied={7}",
                FarWatchCameraCarry.FrameToken(frame), (beforeP * Mathf.Rad2Deg).ToString("F1", ic),
                (beforeH * Mathf.Rad2Deg).ToString("F1", ic), (p * Mathf.Rad2Deg).ToString("F1", ic),
                (h * Mathf.Rad2Deg).ToString("F1", ic), d.ToString("F1", ic), droneMoveM.ToString("F1", ic),
                applied ? "True" : "False"));
            if (switchHorizonValid)
                ArmCameraCheck("takeover", switchHorizonDir);
        }

        /// <summary>
        /// BeginHandoverBack, before watch mode exits: the view relative to the followed ghost and
        /// the watch camera mode, for a near watch that resumes on the ghost after the teardown.
        /// </summary>
        private void CaptureHandbackCamera()
        {
            handbackCameraPending = false;
            carriedMountedCamera = null;
            if (!followGhost || !host.IsWatchingGhost)
                return;
            // Only the watch that goes on by itself keeps the view; a ghost the player picked starts anew.
            if (endReason == FarWatchEndReason.GhostNearShip)
                carriedMountedCamera = host.ReadMountedCameraForFarWatch(out carriedMountedFov);
            FlightCamera cam = FlightCamera.fetch;
            if (cam == null)
                return;
            if (!TryReadCameraHorizon(cam, out handbackCameraHorizonDir, out handbackCameraDistance))
                return;
            handbackCameraPitchRad = cam.camPitch;
            handbackCameraHdgRad = cam.camHdg;
            handbackWatchMode = host.WatchCameraModeForFarWatch;
            handbackWatchModeOverride = host.WatchCameraUserOverrideForFarWatch;
            handbackWatchAutoModeHeld = host.WatchCameraAutoModeHeldForFarWatch;
            handbackCameraPending = true;
        }

        private void DropCameraCarry(string why)
        {
            if (handbackCameraPending || cameraCheckPending)
                ParsekLog.Verbose(CameraTag, "far watch camera carry dropped: " + (why ?? "(none)"));
            handbackCameraPending = false;
            carriedMountedCamera = null;
            cameraCheckPending = false;
            switchHorizonValid = false;
            takeoverViewHoldPending = false;
        }

        /// <summary>
        /// After the hand-back's near watch resumed on recording <paramref name="idx"/>: the far
        /// watch's view relative to the ghost and its watch camera mode go onto the near watch,
        /// written in the ship's frame (the ghost has moved since the capture, so the view is
        /// carried relative to the ghost's horizon, not as a world direction).
        /// </summary>
        private void ApplyHandbackCameraToResumedWatch(int idx, Vessel shipNow)
        {
            if (!handbackCameraPending)
                return;
            handbackCameraPending = false;
            FlightCamera cam = FlightCamera.fetch;
            if (cam == null || shipNow == null || !host.IsWatchingGhost || host.WatchedRecordingIndex != idx)
            {
                ParsekLog.Verbose(CameraTag, "far watch camera carry at=hand-back skipped: the near watch did not resume on the ghost");
                return;
            }
            host.ApplyCarriedWatchCameraModeForFarWatch(handbackWatchMode, handbackWatchModeOverride,
                handbackWatchAutoModeHeld);
            Transform pivot = cam.GetPivot();
            Vector3 up, north, east;
            FarWatchCameraFrame frame = FarWatchCameraFrame.Unsupported;
            string autoMode = "none";
            float p = 0f, h = 0f, d = 0f;
            bool applied = false;
            if (pivot != null && TryHorizonAt(pivot.position, out up, out north, out east))
            {
                Vector3 offset = FarWatchCameraCarry.FromHorizon(handbackCameraHorizonDir, up, north, east) * handbackCameraDistance;
                applied = TryWriteCarriedView(cam, shipNow, offset, out frame, out autoMode, out p, out h, out d);
            }
            float hp, hh;
            FarWatchCameraCarry.HorizonAngles(handbackCameraHorizonDir, out hp, out hh);
            ParsekLog.Info(CameraTag, FarWatchCameraCarry.FormatCarryLine("hand-back", cam.mode.ToString(), autoMode, frame,
                host.WatchCameraModeNameForFarWatch, handbackCameraPitchRad, handbackCameraHdgRad, p, h,
                applied ? d : handbackCameraDistance, hp, hh, applied));
            if (applied)
                ArmCameraCheck("hand-back", handbackCameraHorizonDir);
        }

        /// <summary>
        /// After the watch started again on row <paramref name="idx"/> by itself (the hand-back's near
        /// watch, or the far watch on the mission's next copy): the view the player had chosen with V (a
        /// hull camera, a kerbal's eyes) goes on in it (7.8, 7.12).
        /// </summary>
        private void ResumeCarriedMountedCamera(int idx)
        {
            WatchMountedCamera camera = carriedMountedCamera;
            carriedMountedCamera = null;
            if (camera != null && host.IsWatchingGhost && host.WatchedRecordingIndex == idx)
                host.ResumeMountedCameraForFarWatch(camera, carriedMountedFov);
        }

        private void ArmCameraCheck(string at, Vector3 horizonDir)
        {
            cameraCheckPending = true;
            cameraCheckAt = at;
            cameraCheckHorizonDir = horizonDir;
            cameraCheckArmedFrame = ReadFrameCountCore();
        }

        /// <summary>
        /// LateUpdate: a few frames after a carry, the view the camera shows relative to the ghost
        /// against the carried one (<c>deltaDeg</c>), measured from the camera stock placed.
        /// </summary>
        /// <summary>
        /// The hold's start (7.7): when stock had picked the star-fixed frame for the drone, the
        /// view on screen is written again in the held horizon frame with no frame blend, so the
        /// hold does not swing it. Once per hold.
        /// </summary>
        private void TickHoldStartCarry()
        {
            if (!holdStartCarryPending)
                return;
            holdStartCarryPending = false;
            if (!IsRunning || !droneFrameHoldActive || !host.IsWatchingGhost)
                return;
            FlightCamera cam = FlightCamera.fetch;
            Transform pivot = cam != null ? cam.GetPivot() : null;
            Vessel active = FlightGlobals.ActiveVessel;
            if (pivot == null || active == null || !CameraDrone.Is(active))
                return;
            if (holdCarryEasesRoll)
                host.ArmWatchCameraRollForFarWatch("near-ground");
            Vector3 offset = SettledCameraOffset(cam, pivot);
            FarWatchCameraFrame frame;
            string autoMode;
            float p, h, d;
            bool applied = TryWriteCarriedView(cam, active, offset, out frame, out autoMode, out p, out h, out d);
            ParsekLog.Info(CameraTag, string.Format(CultureInfo.InvariantCulture,
                "far watch camera frame hold carried the view into the held frame: startFrame={0} frame={1} autoMode={2} pitch={3:F1} hdg={4:F1} dist={5:F1} applied={6}",
                droneFrameHoldStartFrame, FarWatchCameraCarry.FrameToken(frame), autoMode,
                p * Mathf.Rad2Deg, h * Mathf.Rad2Deg, d, applied));
        }

        /// <summary>
        /// Once per frame after the watch camera (7.7, owner 2026-12-13): when the watched ghost
        /// enters another body's SOI during a held far watch, the camera turns over
        /// <see cref="FarWatchCameraCarry.SoiSwingSeconds"/> from the view of the last frame
        /// before the change (the held frame's up flips to the new body at the change, so the
        /// angles on screen this frame may already point elsewhere) to the same bearing at
        /// <see cref="FarWatchCameraCarry.SoiSwingElevationDeg"/> above the ghost's new horizon,
        /// so the new body is in view behind and below the ghost. The zoom stays the player's.
        /// Off outside a held far watch.
        /// </summary>
        private void TickSoiCameraSwing()
        {
            if (!IsRunning || !droneFrameHoldActive || !host.IsWatchingGhost)
            {
                if (soiSwingActive)
                    ParsekLog.Info(CameraTag, "far watch camera SOI turn stopped: the hold ended");
                soiSwingLastBody = null;
                soiSwingActive = false;
                return;
            }
            FlightCamera cam = FlightCamera.fetch;
            Transform pivot = cam != null ? cam.GetPivot() : null;
            if (pivot == null)
                return;
            // The horizon on screen is that of the body the ghost is played back in, which a looped
            // ghost can enter seconds after its position lies in that body's sphere (6.3 step 2):
            // the turn starts with it. With no current reading the last body stands.
            CelestialBody body = host.WatchedGhostBodyForFarWatch
                ?? (soiSwingLastBody != null ? FlightGlobals.GetBodyByName(soiSwingLastBody) : null);
            if (body == null)
                return;
            string bodyName = body.bodyName;
            if (soiSwingLastBody == null)
            {
                soiSwingLastBody = bodyName;
                return;
            }
            if (!string.Equals(bodyName, soiSwingLastBody, StringComparison.Ordinal))
            {
                string fromBody = soiSwingLastBody;
                soiSwingLastBody = bodyName;
                Vector3 up, north, east;
                Vector3 dir;
                float dist;
                string source;
                if (soiLastOffsetValid && TryHorizonAt(pivot.position, body, out up, out north, out east))
                {
                    dist = soiLastOffset.magnitude;
                    dir = FarWatchCameraCarry.ToHorizon(soiLastOffset / dist, up, north, east);
                    source = "last-frame";
                }
                else if (TryReadCameraHorizon(cam, body, out dir, out dist))
                {
                    source = "camera";
                }
                else
                {
                    ParsekLog.Info(CameraTag, "far watch camera SOI turn skipped: no horizon at the pivot from="
                        + fromBody + " to=" + bodyName);
                    return;
                }
                StopModeEase("soi-turn");
                // Horizon holds the ghost's horizon, whose up is the new body's from this frame on:
                // the picture levels over the turn. The stars Free holds do not flip.
                if (soiLastOffsetValid && host.WatchCameraModeForFarWatch == WatchCameraMode.HorizonLocked)
                    host.ArmWatchCameraRollForFarWatch("soi-turn", soiLastForward, soiLastUp,
                        FarWatchCameraCarry.SoiSwingSeconds);
                soiSwingActive = true;
                soiSwingStartReal = ReadRealtimeCore();
                soiSwingFrom = dir;
                soiSwingTo = FarWatchCameraCarry.RaiseToElevation(dir, FarWatchCameraCarry.SoiSwingElevationDeg);
                float fp, fh, tp, th;
                FarWatchCameraCarry.HorizonAngles(soiSwingFrom, out fp, out fh);
                FarWatchCameraCarry.HorizonAngles(soiSwingTo, out tp, out th);
                ParsekLog.Info(CameraTag, string.Format(CultureInfo.InvariantCulture,
                    "far watch camera SOI turn: from={0} to={1} fromHorizonPitch={2:F1} fromHorizonHdg={3:F1} toHorizonPitch={4:F1} toHorizonHdg={5:F1} dist={6:F1} seconds={7:F1} viewFrom={8} ghost={9}",
                    fromBody, bodyName, fp, fh, tp, th, dist, FarWatchCameraCarry.SoiSwingSeconds, source, host.WatchedRecordingIndex));
            }
            if (!soiSwingActive)
                return;
            float t = (ReadRealtimeCore() - soiSwingStartReal) / FarWatchCameraCarry.SoiSwingSeconds;
            Vector3 h = FarWatchCameraCarry.SoiSwingDir(soiSwingFrom, soiSwingTo, t);
            Vector3 u, n, e;
            Vessel active = FlightGlobals.ActiveVessel;
            if (active == null || !CameraDrone.Is(active) || !TryHorizonAt(pivot.position, body, out u, out n, out e))
                return;
            float zoom = cam.Distance > 0f ? cam.Distance : (cam.transform.position - pivot.position).magnitude;
            Vector3 world = FarWatchCameraCarry.FromHorizon(h, u, n, e) * zoom;
            FarWatchCameraFrame frame;
            string autoMode;
            float p, hd, d;
            bool applied = TryWriteCarriedView(cam, active, world, out frame, out autoMode, out p, out hd, out d);
            if (t >= 1f || !applied)
            {
                soiSwingActive = false;
                ParsekLog.Info(CameraTag, "far watch camera SOI turn done: body=" + bodyName + " applied=" + applied
                    + " frame=" + FarWatchCameraCarry.FrameToken(frame) + " autoMode=" + autoMode);
            }
        }

        internal void SampleCameraCarry()
        {
            TickHoldStartCarry();
            TickSoiCameraSwing();
            TickModeEase();
            SampleCameraView();
            TickStillCheck();
            if (!cameraCheckPending)
                return;
            int frames = ReadFrameCountCore() - cameraCheckArmedFrame;
            if (frames < FarWatchCameraCarry.CheckDelayFrames)
                return;
            cameraCheckPending = false;
            FlightCamera cam = FlightCamera.fetch;
            Vector3 dir;
            float dist;
            if (!TryReadCameraHorizon(cam, out dir, out dist))
            {
                ParsekLog.Info(CameraTag, "far watch camera carry check: at=" + cameraCheckAt + " unreadable");
                return;
            }
            float hp, hh;
            FarWatchCameraCarry.HorizonAngles(dir, out hp, out hh);
            ParsekLog.Info(CameraTag, FarWatchCameraCarry.FormatCheckLine(cameraCheckAt, frames, hp, hh, dist,
                FarWatchCameraCarry.AngleBetweenDeg(dir, cameraCheckHorizonDir)));
        }

        /// <summary>
        /// The camera's angles and zoom as this LateUpdate leaves them, for the next V press, and
        /// its offset from the pivot, for the next SOI change.
        /// </summary>
        private void SampleCameraView()
        {
            FlightCamera cam = FlightCamera.fetch;
            Transform pivot = cam != null ? cam.GetPivot() : null;
            if (!IsRunning || !droneFrameHoldActive || !host.IsWatchingGhost || pivot == null)
            {
                viewSampleValid = false;
                soiLastOffsetValid = false;
                return;
            }
            viewSampleValid = true;
            viewSampleMode = host.WatchCameraModeForFarWatch;
            viewSamplePitch = cam.camPitch;
            viewSampleHdg = cam.camHdg;
            viewSampleDist = cam.Distance;
            soiLastOffset = WatchViewOffset(cam, pivot);
            soiLastOffsetValid = soiLastOffset.sqrMagnitude > 1e-6f;
            soiLastForward = pivot.forward;
            soiLastUp = pivot.up;
        }

        /// <summary>
        /// Once per frame: the far watch's mode ease writes this frame's angles (each write a set
        /// point), and stops, keeping the view where it is, when the hold, the watch or the target
        /// changed under it, the player turns the camera, or something else turned it.
        /// </summary>
        private void TickModeEase()
        {
            if (!modeEase.Active)
                return;
            FlightCamera cam = FlightCamera.fetch;
            string stop = null;
            if (cam == null)
                stop = "no-camera";
            else if (!IsRunning || !droneFrameHoldActive || !host.IsWatchingGhost)
                stop = "hold-ended";
            else if (host.WatchCameraModeForFarWatch != modeEase.ToMode)
                stop = "mode-changed";
            else if (WatchCameraInput.IsPlayerTurning())
                stop = "player-input";
            else if (WatchCameraModeEase.MovedByOther(modeEase, cam.camPitch, cam.camHdg))
                stop = cam.Target != modeEaseTarget ? "retarget" : "moved";
            else if (cam.Target != modeEaseTarget)
            {
                // The next recorded segment took over mid-ease with the view kept: the ease goes
                // on, or the camera would stay part way between the two views.
                modeEaseTarget = cam.Target;
                ParsekLog.Info(CameraTag, WatchCameraModeEase.FormatContinuedLine(modeEase, ReadRealtimeCore(), true));
            }
            if (stop != null)
            {
                StopModeEase(stop);
                cameraSetPointFrame = FarWatchCameraCarry.SetPointFrameAfterModeEaseStop(
                    stop == "moved", cameraSetPointFrame, ReadFrameCountCore());
                return;
            }
            float now = ReadRealtimeCore();
            float p, h;
            bool done = WatchCameraModeEase.Tick(ref modeEase, now, out p, out h);
            WatchCameraModeEase.HoldPitchRange(ref modeEase, cam);
            cam.camPitch = p;
            cam.camHdg = h;
            MarkCameraSetPoint();
            if (done)
            {
                WatchCameraModeEase.ReleasePitchRange(ref modeEase);
                modeEaseTarget = null;
                ParsekLog.Verbose(CameraTag, WatchCameraModeEase.FormatDoneLine(modeEase, now, true));
            }
        }

        private void StopModeEase(string reason)
        {
            if (!modeEase.Active)
                return;
            modeEase.Active = false;
            WatchCameraModeEase.ReleasePitchRange(ref modeEase);
            modeEaseTarget = null;
            ParsekLog.Info(CameraTag, WatchCameraModeEase.FormatStoppedLine(modeEase, ReadRealtimeCore(), reason, true));
        }

        /// <summary>The angles the mode ease under way is going to for <paramref name="mode"/>; false with none.</summary>
        internal bool TryGetModeEaseTarget(WatchCameraMode mode, out float pitchRad, out float hdgRad)
        {
            pitchRad = hdgRad = 0f;
            if (!modeEase.Active || modeEase.ToMode != mode)
                return false;
            pitchRad = modeEase.ToPitch;
            hdgRad = modeEase.ToHdg;
            return true;
        }

        /// <summary>
        /// The map closed and the watch wrote the view back, in the held frame of now. A carry the
        /// near-ground flip of stock's map exit asked for would read the view from a camera stock
        /// just parked 150 km out, and take that for the zoom.
        /// </summary>
        internal void NoteViewPlacedAfterMap()
        {
            holdStartCarryPending = false;
            MarkCameraSetPoint();
        }

        /// <summary>Parsek wrote the camera's angles this frame: a set point, not a drift.</summary>
        private void MarkCameraSetPoint()
        {
            cameraSetPointFrame = ReadFrameCountCore();
        }

        /// <summary>
        /// True while the player turns or zooms the camera: a mouse button held (stock orbits the
        /// camera on a right or middle drag), the wheel, or a stock camera key. A player's turn is
        /// a set point, so the still check reads only motion nobody asked for.
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static bool ReadPlayerCameraInputCore()
        {
            return WatchCameraInput.IsPlayerTurningOrZooming();
        }

        /// <summary>
        /// The still check (7.7, owner 2026-12-14): once set, the held far watch's camera keeps its
        /// angles in the held frame until a set point (a V press, an automatic mode switch and its
        /// ease, a new target, the SOI turn, a carry Parsek writes, a frame of the player's camera
        /// input; <see cref="FarWatchCameraCarry.IsStillCheckSetPoint"/>). A turn of more than
        /// <see cref="FarWatchCameraCarry.StillDriftDeg"/> from the last set point with none
        /// between is logged and becomes the new
        /// reference.
        /// </summary>
        private void TickStillCheck()
        {
            FlightCamera cam = FlightCamera.fetch;
            if (!IsRunning || !droneFrameHoldActive || !host.IsWatchingGhost || cam == null)
            {
                stillRefValid = false;
                return;
            }
            WatchCameraMode mode = host.WatchCameraModeForFarWatch;
            int frame = ReadFrameCountCore();
            if (ReadPlayerCameraInputCore())
                playerCameraInputFrame = frame;
            bool setPoint = FarWatchCameraCarry.IsStillCheckSetPoint(stillRefValid, soiSwingActive,
                holdStartCarryPending, modeEase.Active, frame - playerCameraInputFrame <= 1, frame, cameraSetPointFrame,
                cam.Target != stillRefTarget || mode != stillRefMode);
            if (!setPoint)
            {
                float dPitch = (cam.camPitch - stillRefPitch) * Mathf.Rad2Deg;
                float dHdg = (cam.camHdg - stillRefHdg) * Mathf.Rad2Deg;
                if (!FarWatchCameraCarry.IsStillDrift(dPitch, dHdg))
                {
                    // Stock's terrain lift raises the pitch for good; measure from there.
                    if (cam.camPitch > stillRefPitch)
                        stillRefPitch = cam.camPitch;
                    return;
                }
                ParsekLog.InfoRateLimited(CameraTag, "still-drift", string.Format(CultureInfo.InvariantCulture,
                    "far watch camera moved with no set point: dPitchDeg={0:F1} dHdgDeg={1:F1} mode={2} ghost={3}",
                    dPitch, dHdg, mode, host.WatchedRecordingIndex), 2.0);
            }
            stillRefValid = true;
            stillRefPitch = cam.camPitch;
            stillRefHdg = cam.camHdg;
            stillRefTarget = cam.Target;
            stillRefMode = mode;
        }
    }
}
