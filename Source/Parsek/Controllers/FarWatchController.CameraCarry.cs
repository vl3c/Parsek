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

        // The measured check a few frames after a carry.
        private bool cameraCheckPending;
        private int cameraCheckArmedFrame;
        // The takeover's view, held until the drone's first follow write moves its frame to the ghost.
        private bool takeoverViewHoldPending;
        private Vector3 cameraCheckHorizonDir;
        private string cameraCheckAt;

        // Stock's protected FlightCamera.FoRlerp, looked up once per controller: a miss is remembered.
        private FieldInfo flightCameraFoRLerp;
        private bool flightCameraFoRLerpLookedUp;

        /// <summary>
        /// The camera's offset from its pivot in the horizon of the body under the pivot (the
        /// watched ghost's), as a unit direction, and the distance.
        /// </summary>
        private static bool TryReadCameraHorizon(FlightCamera cam, out Vector3 horizonDir, out float distance)
        {
            horizonDir = Vector3.zero;
            distance = 0f;
            if (cam == null)
                return false;
            Transform pivot = cam.GetPivot();
            if (pivot == null)
                return false;
            Vector3 pivotPos = pivot.position;
            Vector3 offset = cam.transform.position - pivotPos;
            distance = offset.magnitude;
            if (!(distance > 1e-3f))
                return false;
            Vector3 up, north, east;
            if (!TryHorizonAt(pivotPos, out up, out north, out east))
                return false;
            horizonDir = FarWatchCameraCarry.ToHorizon(offset / distance, up, north, east);
            return true;
        }

        private static bool TryHorizonAt(Vector3 pivotPos, out Vector3 up, out Vector3 north, out Vector3 east)
        {
            up = north = east = Vector3.zero;
            CelestialBody body = FlightGlobals.getMainBody((Vector3d)pivotPos);
            if (body == null || body.bodyTransform == null)
                return false;
            return FarWatchCameraCarry.TryHorizonBasis(pivotPos, (Vector3)body.position, body.bodyTransform.up,
                out up, out north, out east);
        }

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

        // The drone frame hold (7.7): stock's pick and the watch camera mode when the hold began,
        // and the last logged state (the held mode, and stock's own pick).
        private bool droneFrameHoldActive;
        private FlightCamera.Modes droneFrameHoldStartFrame;
        private WatchCameraMode droneFrameHoldStartWatchMode;
        private string lastHeldDroneFrameKey;
        private string lastStockDroneFrameKey;

        // The view the player last had in each watch camera mode during this hold (V, 7.7), as a
        // unit direction from the ghost to the camera in the ghost's horizon basis, and the distance.
        private bool toggleViewFreeValid, toggleViewLockedValid;
        private Vector3 toggleViewFreeDir, toggleViewLockedDir;

        // The view hold's last write: the mode, stock's angles, the frame and horizon they were
        // written against, and the camera target, so the next frame can read the player's turn.
        private bool viewHoldWritten;
        private WatchCameraMode viewHoldMode;
        private float viewHoldWrotePitch, viewHoldWroteHdg;
        private Quaternion viewHoldWroteFrame;
        private Vector3 viewHoldUp, viewHoldNorth, viewHoldEast;
        private Transform viewHoldTarget;

        // The SOI turn (7.7): the body under the watched ghost last frame, and a turn under way.
        private string soiSwingLastBody;
        private bool soiSwingActive;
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
            viewHoldWritten = false;
            viewHoldTarget = null;
            soiSwingLastBody = null;
            soiSwingActive = false;
        }

        private bool HasModeView(WatchCameraMode mode)
        {
            return mode == WatchCameraMode.HorizonLocked ? toggleViewLockedValid : toggleViewFreeValid;
        }

        private Vector3 ModeView(WatchCameraMode mode)
        {
            return mode == WatchCameraMode.HorizonLocked ? toggleViewLockedDir : toggleViewFreeDir;
        }

        private void SetModeView(WatchCameraMode mode, Vector3 horizonDir)
        {
            if (mode == WatchCameraMode.HorizonLocked)
            {
                toggleViewLockedValid = true;
                toggleViewLockedDir = horizonDir;
            }
            else
            {
                toggleViewFreeValid = true;
                toggleViewFreeDir = horizonDir;
            }
        }

        /// <summary>
        /// The view hold (7.7, owner 2026-12-13: keep the same camera angle relative to the
        /// planet). Stock keeps its angles fixed in its frame, the stars in ORBITAL, so the ground
        /// turned under a still camera as the ghost orbited, fastest under warp. While a far watch
        /// holds the drone's frame, each watch camera mode keeps one view relative to the ghost's
        /// horizon (east, up, north). Every Update, before stock's LateUpdate applies the mouse,
        /// the hold reads what the player turned since its last write (stock's angles against the
        /// frame and horizon they were written in; not across a camera re-target, which writes
        /// compensated angles of its own) and writes that view again in the drone's current
        /// frame. The zoom stays stock's.
        /// </summary>
        internal void TickCameraViewHold()
        {
            if (!IsRunning || !droneFrameHoldActive || !host.IsWatchingGhost)
            {
                viewHoldWritten = false;
                return;
            }
            FlightCamera cam = FlightCamera.fetch;
            Transform pivot = cam != null ? cam.GetPivot() : null;
            Vessel active = FlightGlobals.ActiveVessel;
            if (pivot == null || active == null || !CameraDrone.Is(active))
            {
                viewHoldWritten = false;
                return;
            }
            WatchCameraMode mode = host.WatchCameraModeForFarWatch;
            if (viewHoldWritten && mode == viewHoldMode && cam.Target == viewHoldTarget)
            {
                if (FarWatchCameraCarry.CameraAnglesMoved(viewHoldWrotePitch, viewHoldWroteHdg, cam.camPitch, cam.camHdg))
                {
                    Vector3 turned = FarWatchCameraCarry.ToHorizon(
                        FarWatchCameraCarry.ComposeOffsetDir(viewHoldWroteFrame, cam.camPitch, cam.camHdg),
                        viewHoldUp, viewHoldNorth, viewHoldEast);
                    SetModeView(mode, turned);
                    float tp, th;
                    FarWatchCameraCarry.HorizonAngles(turned, out tp, out th);
                    ParsekLog.VerboseRateLimited(CameraTag, "view-hold-turned", string.Format(CultureInfo.InvariantCulture,
                        "far watch camera view turned by the player: mode={0} horizonPitch={1:F1} horizonHdg={2:F1}",
                        mode, tp, th), 1.0);
                }
            }
            else if (viewHoldWritten && mode == viewHoldMode)
            {
                ParsekLog.Verbose(CameraTag, "far watch camera view kept across a camera re-target: mode=" + mode);
            }
            if (!HasModeView(mode))
            {
                Vector3 dir;
                float dist;
                if (!TryReadCameraHorizon(cam, out dir, out dist))
                {
                    viewHoldWritten = false;
                    return;
                }
                SetModeView(mode, dir);
                float sp, sh;
                FarWatchCameraCarry.HorizonAngles(dir, out sp, out sh);
                ParsekLog.Info(CameraTag, string.Format(CultureInfo.InvariantCulture,
                    "far watch camera view hold started: mode={0} horizonPitch={1:F1} horizonHdg={2:F1} ghost={3}",
                    mode, sp, sh, host.WatchedRecordingIndex));
            }
            WriteHeldView(cam, active, pivot, mode);
        }

        /// <summary>
        /// Writes mode <paramref name="mode"/>'s view in the drone's frame at the current horizon
        /// and records the write for the next frame's read. False (nothing recorded) when the
        /// pivot has no horizon or the camera mode has no modelled frame.
        /// </summary>
        private bool WriteHeldView(FlightCamera cam, Vessel active, Transform pivot, WatchCameraMode mode)
        {
            Vector3 up, north, east;
            if (!TryHorizonAt(pivot.position, out up, out north, out east))
            {
                viewHoldWritten = false;
                return false;
            }
            Vector3 world = FarWatchCameraCarry.FromHorizon(ModeView(mode), up, north, east);
            FarWatchCameraFrame frame;
            string autoMode;
            float p, h, d;
            Quaternion f;
            if (!TryWriteView(cam, active, world, false, out frame, out autoMode, out p, out h, out d, out f))
            {
                viewHoldWritten = false;
                return false;
            }
            viewHoldWritten = true;
            viewHoldMode = mode;
            viewHoldWrotePitch = cam.camPitch;
            viewHoldWroteHdg = cam.camHdg;
            viewHoldWroteFrame = f;
            viewHoldUp = up;
            viewHoldNorth = north;
            viewHoldEast = east;
            viewHoldTarget = cam.Target;
            return true;
        }

        /// <summary>
        /// The drone's AUTO camera mode for <c>FlightCamera.GetAutoModeForVessel</c> (7.7, the
        /// frame hold): while a far watch watches a ghost, the frame stock picked when the hold
        /// began, flipped by each watch camera mode change (V) since; else stock's own
        /// <paramref name="stockMode"/>. Logs when the hold begins or its mode changes, and when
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
                droneFrameHoldActive = true;
                toggleViewFreeValid = toggleViewLockedValid = false;
                droneFrameHoldStartFrame = stockMode;
                droneFrameHoldStartWatchMode = watchMode;
            }
            FlightCamera.Modes held;
            if (!droneFrameHoldActive || !FarWatchCameraCarry.TryResolveHeldAutoMode(running, watching, isDrone,
                    droneFrameHoldStartFrame, droneFrameHoldStartWatchMode, watchMode, out held))
            {
                if (droneFrameHoldActive)
                {
                    ParsekLog.Info(CameraTag, "far watch camera frame released to stock: autoMode=" + stockMode
                        + (running ? " (no ghost watched)" : " (far watch not running)"));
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
                    + " startFrame=" + droneFrameHoldStartFrame + " startWatchMode=" + droneFrameHoldStartWatchMode);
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

        /// <summary>
        /// A V press during a far watch that holds the drone's frame (7.7): the frame flips, and
        /// stock would keep the camera's angles in the new frame, which points the view somewhere
        /// unrelated. The view the player leaves is kept for mode <paramref name="from"/>, and
        /// mode <paramref name="to"/> gets the view the player last had in it, else the current
        /// bearing raised above the ghost's horizon so the body it orbits is in view below it
        /// (<see cref="FarWatchCameraCarry.ToggleTargetHorizonDir"/>), written in the new frame
        /// with no frame blend. False (nothing written) outside a held far watch.
        /// </summary>
        internal bool ApplyWatchCameraModeToggle(WatchCameraMode from, WatchCameraMode to)
        {
            if (!IsRunning || !droneFrameHoldActive || !host.IsWatchingGhost)
                return false;
            FlightCamera cam = FlightCamera.fetch;
            Vessel active = FlightGlobals.ActiveVessel;
            Transform pivot = cam != null ? cam.GetPivot() : null;
            if (pivot == null || active == null || !CameraDrone.Is(active))
                return false;
            if (soiSwingActive)
            {
                soiSwingActive = false;
                ParsekLog.Info(CameraTag, "far watch camera SOI turn stopped: V pressed");
            }
            // The view hold kept the view of the mode being left up to the last frame; the camera
            // already carries the near watch's toggle restore here, so it is read only when the
            // hold has not started.
            if (!HasModeView(from))
            {
                Vector3 seen;
                float seenDist;
                if (!TryReadCameraHorizon(cam, out seen, out seenDist))
                {
                    ParsekLog.Info(CameraTag, "far watch camera mode toggle: no horizon at the pivot; stock's angles kept to=" + to);
                    return false;
                }
                SetModeView(from, seen);
            }
            Vector3 currentDir = ModeView(from);
            bool remembered = HasModeView(to);
            Vector3 rememberedDir = ModeView(to);
            Vector3 h = FarWatchCameraCarry.ToggleTargetHorizonDir(remembered, rememberedDir, currentDir);
            SetModeView(to, h);
            bool applied = WriteHeldView(cam, active, pivot, to);
            float fromPitch, fromHdg, toPitch, toHdg;
            FarWatchCameraCarry.HorizonAngles(currentDir, out fromPitch, out fromHdg);
            FarWatchCameraCarry.HorizonAngles(h, out toPitch, out toHdg);
            ParsekLog.Info(CameraTag, string.Format(CultureInfo.InvariantCulture,
                "far watch camera mode toggle: from={0} to={1} view={2} fromHorizonPitch={3:F1} fromHorizonHdg={4:F1} toHorizonPitch={5:F1} toHorizonHdg={6:F1} applied={7}",
                from, to, remembered ? "remembered" : "default", fromPitch, fromHdg, toPitch, toHdg, applied));
            return applied;
        }

        /// <summary>
        /// Writes the view <paramref name="worldOffset"/> from the pivot as stock's angles in the
        /// frame the camera reads next for <paramref name="active"/>, the vessel that now holds
        /// focus. False when the mode has no frame the carry models (the caller falls back).
        /// </summary>
        private bool TryWriteCarriedView(FlightCamera cam, Vessel active, Vector3 worldOffset,
            out FarWatchCameraFrame frame, out string autoMode, out float pitchRad, out float hdgRad, out float dist)
        {
            Quaternion f;
            return TryWriteView(cam, active, worldOffset, true, out frame, out autoMode, out pitchRad, out hdgRad, out dist, out f);
        }

        private bool TryWriteView(FlightCamera cam, Vessel active, Vector3 worldOffset, bool setDistance,
            out FarWatchCameraFrame frame, out string autoMode, out float pitchRad, out float hdgRad, out float dist,
            out Quaternion f)
        {
            pitchRad = hdgRad = dist = 0f;
            f = Quaternion.identity;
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
            f = FlightGlobals.GetFoR(frame == FarWatchCameraFrame.SurfaceNorth ? FoRModes.SRF_NORTH : FoRModes.OBT_ABS);
            if (!FarWatchCameraCarry.TryDecomposeOffset(f, worldOffset, out pitchRad, out hdgRad, out dist))
                return false;
            cam.camPitch = pitchRad;
            cam.camHdg = hdgRad;
            if (setDistance)
                cam.SetDistance(dist);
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
            bool applied = active != null
                && TryWriteCarriedView(cam, active, switchCameraOffset, out frame, out autoMode, out p, out h, out d);
            if (!applied)
            {
                cam.SetCamCoordsFromPosition(pivot.position + switchCameraOffset);
                p = cam.camPitch;
                h = cam.camHdg;
                d = switchCameraOffset.magnitude;
            }
            float hp = 0f, hh = 0f;
            if (switchHorizonValid)
                FarWatchCameraCarry.HorizonAngles(switchHorizonDir, out hp, out hh);
            // The drone still sits beside the ship at the switch; its first follow write moves it,
            // and with it the frame, to the ghost. The view is written again after that write and
            // the check waits for it (a direct far start is placed after that write already).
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
            offset = cam.transform.position - pivot.position;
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
            if (!followGhost || !host.IsWatchingGhost)
                return;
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
        /// Once per frame after the watch camera (7.7, owner 2026-12-13): when the watched ghost
        /// enters another body's SOI during a held far watch, the camera turns over
        /// <see cref="FarWatchCameraCarry.SoiSwingSeconds"/> from the view on screen to the same
        /// bearing at <see cref="FarWatchCameraCarry.SoiSwingElevationDeg"/> above the ghost's
        /// new horizon, so the new body is in view behind and below the ghost. The distance is
        /// kept. Off outside a held far watch.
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
            CelestialBody body = FlightGlobals.getMainBody((Vector3d)pivot.position);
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
                WatchCameraMode swingMode = host.WatchCameraModeForFarWatch;
                Vector3 dir;
                float dist;
                if (!TryReadCameraHorizon(cam, out dir, out dist))
                {
                    ParsekLog.Info(CameraTag, "far watch camera SOI turn skipped: no horizon at the pivot from="
                        + fromBody + " to=" + bodyName);
                    return;
                }
                if (HasModeView(swingMode))
                    dir = ModeView(swingMode);
                soiSwingActive = true;
                soiSwingStartReal = ReadRealtimeCore();
                soiSwingFrom = dir;
                soiSwingTo = FarWatchCameraCarry.RaiseToElevation(dir, FarWatchCameraCarry.SoiSwingElevationDeg);
                float fp, fh, tp, th;
                FarWatchCameraCarry.HorizonAngles(soiSwingFrom, out fp, out fh);
                FarWatchCameraCarry.HorizonAngles(soiSwingTo, out tp, out th);
                ParsekLog.Info(CameraTag, string.Format(CultureInfo.InvariantCulture,
                    "far watch camera SOI turn: from={0} to={1} fromHorizonPitch={2:F1} fromHorizonHdg={3:F1} toHorizonPitch={4:F1} toHorizonHdg={5:F1} dist={6:F1} seconds={7:F1} ghost={8}",
                    fromBody, bodyName, fp, fh, tp, th, dist, FarWatchCameraCarry.SoiSwingSeconds, host.WatchedRecordingIndex));
            }
            if (!soiSwingActive)
                return;
            float t = (ReadRealtimeCore() - soiSwingStartReal) / FarWatchCameraCarry.SoiSwingSeconds;
            WatchCameraMode mode = host.WatchCameraModeForFarWatch;
            // The view hold writes the turned view in the drone's frame from the next Update.
            SetModeView(mode, FarWatchCameraCarry.SoiSwingDir(soiSwingFrom, soiSwingTo, t));
            if (t >= 1f)
            {
                soiSwingActive = false;
                ParsekLog.Info(CameraTag, "far watch camera SOI turn done: body=" + bodyName + " mode=" + mode);
            }
        }

        internal void SampleCameraCarry()
        {
            TickSoiCameraSwing();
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
    }
}
