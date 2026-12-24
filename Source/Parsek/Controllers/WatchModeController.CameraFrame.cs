using System;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The near watch's camera frame (design-far-watch.md 7.7, owner 2026-12-13: "all this
    /// applies to regular watch mode also"). Stock's AUTO camera reads its frame from the active
    /// vessel, which in a near watch is the player's ship, so Free and Horizon showed the same
    /// frame, the ship's (planet-level on the ground, star-fixed in orbit). While a near watch
    /// watches a ghost, the frame follows the watch camera mode, the far watch's rule: Horizon
    /// the planet-level frame (FREE), Free the star-fixed frame (ORBITAL), except near the
    /// ground at the ghost, where Free keeps the planet-level frame as stock does. A frame
    /// change under the camera writes the view in the new frame with no blend; a watch camera
    /// mode change (V, or stock's rule on the ghost) applies the new frame at once and eases the
    /// view from the one on screen to the mode's over stock's blend time
    /// (<see cref="WatchCameraModeEase"/>; the up direction through <see cref="WatchCameraRollEase"/>).
    /// </summary>
    internal partial class WatchModeController
    {
        private bool nearFrameHoldActive;
        private bool nearFrameReleasing; // the watch exit reads stock's own AUTO mode
        private bool nearFreeNearGround;
        private bool nearFrameCarryPending;
        private bool nearFrameCarryEasesRoll; // a near-ground flip under the watch, not its start
        private string lastNearHeldKey;
        private FlightCamera.Modes nearHeldMode;
        private bool nearForLerpLookedUp;
        private FieldInfo nearForLerpField;
        // The near watch's mode ease under way and the camera target it belongs to.
        private WatchCameraEaseState nearModeEase;
        private Transform nearModeEaseTarget;

        /// <summary>Pure: the near watch holds the camera frame while it watches a ghost from the
        /// player's ship (the active vessel) and no far watch runs (that one holds the drone's).</summary>
        internal static bool NearWatchHoldsFrame(bool watchingGhost, bool farWatchRunning, bool vesselIsActive)
        {
            return watchingGhost && !farWatchRunning && vesselIsActive;
        }

        /// <summary>
        /// The active vessel's AUTO mode for <c>FlightCamera.GetAutoModeForVessel</c> during a near
        /// watch (from <see cref="FarWatchCameraFramePatch"/>); stock's
        /// <paramref name="stockMode"/> anywhere else.
        /// </summary>
        internal FlightCamera.Modes ResolveNearWatchAutoMode(Vessel v, FlightCamera.Modes stockMode)
        {
            bool farRunning = host != null && host.IsFarWatchRunningForWatch;
            if (nearFrameReleasing || !NearWatchHoldsFrame(IsWatchingGhost, farRunning, v != null && v.isActiveVessel))
            {
                if (nearFrameHoldActive && v != null && v.isActiveVessel)
                {
                    ParsekLog.Info("CameraFollow", "Watch camera frame released to stock: autoMode=" + stockMode
                        + (farRunning ? " (far watch running)" : " (no ghost watched)"));
                    nearFrameHoldActive = false;
                    nearFrameCarryPending = false;
                    lastNearHeldKey = null;
                }
                return stockMode;
            }
            double height = ReadWatchPivotHeightAboveGround();
            bool starting = !nearFrameHoldActive;
            bool near = FarWatchCameraCarry.IsNearGroundForFree(height, starting ? false : nearFreeNearGround);
            if (!starting && near != nearFreeNearGround)
            {
                ParsekLog.Info("CameraFollow", string.Format(CultureInfo.InvariantCulture,
                    "Watch camera Free near the ground: nearGround={0} heightM={1:F0} mode={2}",
                    near, height, currentCameraMode));
            }
            nearFreeNearGround = near;
            nearFrameHoldActive = true;
            FlightCamera.Modes held = ResolveNearHeldMode();
            string key = currentCameraMode + ">" + held;
            if (key != lastNearHeldKey)
            {
                bool frameChanges = starting ? stockMode != held : held != nearHeldMode;
                if (frameChanges)
                {
                    nearFrameCarryPending = true;
                    nearFrameCarryEasesRoll = !starting;
                }
                ParsekLog.Info("CameraFollow", "Watch camera frame held: mode=" + currentCameraMode
                    + " autoMode=" + held + " stockAutoMode=" + stockMode + " start=" + starting
                    + " carry=" + frameChanges);
                lastNearHeldKey = key;
                nearHeldMode = held;
            }
            return held;
        }

        private FlightCamera.Modes ResolveNearHeldMode()
        {
            FlightCamera.Modes held;
            FarWatchCameraCarry.TryResolveHeldAutoMode(true, true, true, currentCameraMode, nearFreeNearGround, out held);
            return held;
        }

        /// <summary>
        /// Once per watch frame: when the held frame changed under the camera (the watch began, the
        /// ghost came near the ground or left it) and stock started its frame blend, the view on
        /// screen is written in the new frame with no blend.
        /// </summary>
        private void TickNearWatchFrameCarry()
        {
            if (!nearFrameCarryPending)
                return;
            FlightCamera cam = FlightCamera.fetch;
            if (!nearFrameHoldActive || cam == null || cam.mode != FlightCamera.Modes.AUTO)
            {
                nearFrameCarryPending = false;
                return;
            }
            if (cam.autoMode != nearHeldMode)
                return; // stock has not read the held mode yet
            nearFrameCarryPending = false;
            if (ReadNearForLerp(cam) >= 1f)
                return; // a camera carry already wrote the view in this frame
            // The ease's angles are the old frame's; the carried view is the set point, as in the
            // far watch's TryWriteCarriedView.
            StopNearModeEase("carry", log: true);
            Transform pivot = cam.GetPivot();
            if (pivot == null)
                return;
            if (nearFrameCarryEasesRoll)
                ArmWatchCameraRoll("near-ground");
            float p, h;
            bool applied = WriteNearWatchViewInHeldFrame(cam, cam.transform.position - pivot.position, out p, out h);
            ParsekLog.Info("CameraFollow", string.Format(CultureInfo.InvariantCulture,
                "Watch camera frame carried the view into the held frame: autoMode={0} pitch={1:F1} hdg={2:F1} applied={3}",
                nearHeldMode, p * Mathf.Rad2Deg, h * Mathf.Rad2Deg, applied));
        }

        /// <summary>The camera offset from its pivot before a mode change, for <see cref="PlaceNearWatchViewAfterModeChange"/>.</summary>
        private bool TryReadNearWatchViewOffset(out Vector3 offset)
        {
            offset = Vector3.zero;
            FlightCamera cam = FlightCamera.fetch;
            Transform pivot = cam != null ? cam.GetPivot() : null;
            if (pivot == null || ReadMapViewEnabledCore())
                return false;
            offset = cam.transform.position - pivot.position;
            return true;
        }

        /// <summary>
        /// The view an automatic mode change keeps: the direction the camera's angles give in the
        /// frame stock last read. The camera's own place is no guide with the map open (stock parks
        /// it) or in the frame of a segment hand-over (the re-target turned the pivot by the two
        /// targets' rotations until stock writes it again).
        /// </summary>
        private bool TryReadNearHeldViewDirection(FlightCamera cam, out Vector3 direction)
        {
            direction = Vector3.zero;
            if (!nearFrameHoldActive || cam.mode != FlightCamera.Modes.AUTO)
                return false;
            direction = FarWatchCameraCarry.ViewBeforeModeChange(true, Vector3.zero,
                FlightGlobals.GetFoR(cam.autoMode == FlightCamera.Modes.ORBITAL ? FoRModes.OBT_ABS : FoRModes.SRF_NORTH),
                cam.camPitch, cam.camHdg);
            return true;
        }

        /// <summary>
        /// After a watch camera mode change (V, or stock's rule on the ghost) in a near watch: the
        /// frame of the new mode is applied at once with no frame blend; a mode the player had used
        /// eases from the view on screen (<paramref name="viewOffset"/>, read before the change) to
        /// the angles just restored for it, one used for the first time keeps the view on screen.
        /// With <paramref name="carryView"/> (an automatic change) the view on screen is kept
        /// whatever was saved; only the part outside stock's pitch range eases. With
        /// <paramref name="cut"/> (a switch to another ship) the restored angles apply at once.
        /// </summary>
        private void PlaceNearWatchViewAfterModeChange(bool remembered, bool hasViewOffset, Vector3 viewOffset,
            WatchCameraMode fromMode, string context, bool carryView = false, bool cut = false)
        {
            if (!nearFrameHoldActive || (host != null && host.IsFarWatchRunningForWatch))
                return;
            FlightCamera cam = FlightCamera.fetch;
            if (cam == null || cam.mode != FlightCamera.Modes.AUTO)
                return;
            RefreshNearGroundForFree();
            FlightCamera.Modes held = ResolveNearHeldMode();
            FlightCamera.Modes before = nearHeldMode;
            nearHeldMode = held;
            lastNearHeldKey = currentCameraMode + ">" + held;
            nearFrameCarryPending = false;
            float p = cam.camPitch, h = cam.camHdg;
            bool applied;
            bool eased = false;
            if (remembered || !hasViewOffset)
            {
                cam.autoMode = held;
                SetNearForLerpDone(cam);
                applied = true;
                if (hasViewOffset && !cut)
                    eased = TryStartNearModeEase(cam, viewOffset, fromMode, context);
            }
            else
            {
                applied = WriteNearWatchViewInHeldFrame(cam, viewOffset, out p, out h);
                float inRange = FarWatchCameraCarry.ClampPitchRad(p, cam.minPitch, cam.maxPitch);
                if (carryView && applied && inRange != p)
                {
                    p = cam.camPitch = inRange;
                    eased = TryStartNearModeEase(cam, viewOffset, fromMode, context);
                }
            }
            ParsekLog.Info("CameraFollow", string.Format(CultureInfo.InvariantCulture,
                "Watch camera frame follows the mode: context={0} mode={1} autoMode={2}>{3} view={4} pitch={5:F1} hdg={6:F1} applied={7} eased={8} cut={9}",
                context, currentCameraMode, before, held,
                remembered ? "remembered" : (!hasViewOffset ? "as-is" : (carryView ? "carried" : "on-screen")),
                p * Mathf.Rad2Deg, h * Mathf.Rad2Deg, applied, eased, cut));
        }

        /// <summary>
        /// Before the watch switches to another ship (7.7, a cut): a mode ease under way, near or
        /// far, is finished at the view it was going to, so the next ship starts from that view and
        /// no ease runs on over it.
        /// </summary>
        private void SettleModeEaseForGhostSwitch()
        {
            FlightCamera cam = FlightCamera.fetch;
            float p, h;
            if (cam != null && TryGetModeEaseTarget(currentCameraMode, out p, out h))
            {
                cam.camPitch = p;
                cam.camHdg = h;
            }
            StopNearModeEase("ghost-switch", log: true);
            if (host != null)
                host.SettleFarWatchModeEaseForGhostSwitch();
        }

        /// <summary>
        /// After the watch switched to another ship with the mode kept: a held frame that differs
        /// at the new ship (Free near the ground against Free in space) applies now, with the line
        /// of sight kept and no roll ease. A mode change follows at the ship's first reading.
        /// </summary>
        private void PlaceViewForGhostSwitch()
        {
            if (host != null && host.IsFarWatchRunningForWatch)
            {
                host.PlaceFarWatchViewForGhostSwitch();
                return;
            }
            FlightCamera cam = FlightCamera.fetch;
            Vector3 sight;
            if (cam == null || !TryReadNearHeldViewDirection(cam, out sight))
                return;
            RefreshNearGroundForFree();
            FlightCamera.Modes held = ResolveNearHeldMode();
            if (held == nearHeldMode)
                return;
            nearHeldMode = held;
            lastNearHeldKey = currentCameraMode + ">" + held;
            nearFrameCarryPending = false;
            float p, h;
            bool applied = WriteNearWatchViewInHeldFrame(cam, sight, out p, out h);
            ParsekLog.Info("CameraFollow", string.Format(CultureInfo.InvariantCulture,
                "Watch camera frame set for the new ghost: rec=#{0} mode={1} autoMode={2} pitch={3:F1} hdg={4:F1} applied={5}",
                watchedRecordingIndex, currentCameraMode, held, p * Mathf.Rad2Deg, h * Mathf.Rad2Deg, applied));
        }

        /// <summary>
        /// Starts the near watch's mode ease: from the view on screen read in the held frame to the
        /// angles the camera holds now (the new mode's). False when the two are the same view or
        /// the view cannot be read; the camera then keeps the new mode's angles.
        /// </summary>
        private bool TryStartNearModeEase(FlightCamera cam, Vector3 viewOffset, WatchCameraMode fromMode, string context)
        {
            Quaternion frame = FlightGlobals.GetFoR(nearHeldMode == FlightCamera.Modes.ORBITAL
                ? FoRModes.OBT_ABS : FoRModes.SRF_NORTH);
            float startPitch, startHdg, dist;
            if (!FarWatchCameraCarry.TryDecomposeOffset(frame, viewOffset, out startPitch, out startHdg, out dist))
                return false;
            float endPitch = cam.camPitch, endHdg = cam.camHdg;
            if (WatchCameraModeEase.IsNegligible(startPitch, startHdg, endPitch, endHdg))
                return false;
            float sharpness = cam.orientationSharpness;
            nearModeEase = WatchCameraModeEase.Start(RealtimeNow(), WatchCameraModeEase.EaseSeconds(sharpness),
                fromMode, currentCameraMode, startPitch, startHdg, endPitch, endHdg, context);
            nearModeEaseTarget = cam.Target;
            WatchCameraModeEase.HoldPitchRange(ref nearModeEase, cam);
            cam.camPitch = startPitch;
            cam.camHdg = startHdg;
            ParsekLog.Info("CameraFollow", WatchCameraModeEase.FormatStartLine(nearModeEase, sharpness, false));
            return true;
        }

        /// <summary>
        /// Once per watch frame: the near watch's mode ease writes this frame's angles, and stops
        /// (keeping the view where it is) when the watch, the frame hold, the mode or the target
        /// changed under it, the player turns the camera, or something else turned it.
        /// </summary>
        private void TickNearModeEase()
        {
            if (!nearModeEase.Active)
                return;
            FlightCamera cam = FlightCamera.fetch;
            string stop = null;
            if (cam == null)
                stop = "no-camera";
            else if (!IsWatchingGhost)
                stop = "watch-ended";
            else if (host != null && host.IsFarWatchRunningForWatch)
                stop = "far-watch";
            else if (!nearFrameHoldActive || cam.mode != FlightCamera.Modes.AUTO)
                stop = "frame-released";
            else if (currentCameraMode != nearModeEase.ToMode)
                stop = "mode-changed";
            else if (WatchCameraInput.IsPlayerTurning())
                stop = "player-input";
            else if (WatchCameraModeEase.MovedByOther(nearModeEase, cam.camPitch, cam.camHdg))
                stop = cam.Target != nearModeEaseTarget ? "retarget" : "moved";
            else if (cam.Target != nearModeEaseTarget)
            {
                // The next segment took over (ResumeModeEaseAfterTransfer kept the view).
                nearModeEaseTarget = cam.Target;
                ParsekLog.Info("CameraFollow", WatchCameraModeEase.FormatContinuedLine(nearModeEase, RealtimeNow(), false));
            }
            if (stop != null)
            {
                StopNearModeEase(stop, log: true);
                return;
            }
            float now = RealtimeNow();
            float p, h;
            bool done = WatchCameraModeEase.Tick(ref nearModeEase, now, out p, out h);
            WatchCameraModeEase.HoldPitchRange(ref nearModeEase, cam);
            cam.camPitch = p;
            cam.camHdg = h;
            if (done)
            {
                WatchCameraModeEase.ReleasePitchRange(ref nearModeEase);
                nearModeEaseTarget = null;
                ParsekLog.Verbose("CameraFollow", WatchCameraModeEase.FormatDoneLine(nearModeEase, now, false));
            }
        }

        /// <summary>What a segment transfer keeps of a mode ease under way: the camera's angles at
        /// the transfer, and the near watch's ease itself (the far watch's lives in its controller).</summary>
        private struct WatchModeEaseCarry
        {
            public bool Active;
            public float PitchRad, HdgRad;
            public WatchCameraEaseState NearEase;
            public Transform NearTarget;
        }

        /// <summary>
        /// Before a segment transfer: takes the near watch's ease out of the watch, so the exit and
        /// the re-target do not end it, and reads the angles the camera has now.
        /// </summary>
        private WatchModeEaseCarry TakeModeEaseForTransfer()
        {
            var carry = default(WatchModeEaseCarry);
            FlightCamera cam = FlightCamera.fetch;
            float p, h;
            if (cam == null || !TryGetModeEaseTarget(currentCameraMode, out p, out h))
                return carry;
            carry.Active = true;
            carry.PitchRad = cam.camPitch;
            carry.HdgRad = cam.camHdg;
            carry.NearEase = nearModeEase;
            carry.NearTarget = nearModeEaseTarget;
            nearModeEase.Active = false;
            return carry;
        }

        /// <summary>
        /// After the transfer's re-target: the camera gets the angles back that it had and the
        /// ease goes on from them. The next tick finds the new target and logs the continued line.
        /// </summary>
        private void ResumeModeEaseAfterTransfer(WatchModeEaseCarry carry)
        {
            FlightCamera cam = FlightCamera.fetch;
            if (!carry.Active || cam == null)
                return;
            cam.camPitch = carry.PitchRad;
            cam.camHdg = carry.HdgRad;
            if (!carry.NearEase.Active)
                return;
            nearModeEase = carry.NearEase;
            nearModeEaseTarget = carry.NearTarget;
        }

        private void StopNearModeEase(string reason, bool log)
        {
            if (!nearModeEase.Active)
                return;
            nearModeEase.Active = false;
            WatchCameraModeEase.ReleasePitchRange(ref nearModeEase);
            nearModeEaseTarget = null;
            if (log)
                ParsekLog.Info("CameraFollow", WatchCameraModeEase.FormatStoppedLine(nearModeEase, RealtimeNow(), reason, false));
        }

        /// <summary>
        /// The angles a mode ease under way (the near watch's, else the far watch's) is going to
        /// for mode <paramref name="mode"/>: the view that mode keeps.
        /// </summary>
        private bool TryGetModeEaseTarget(WatchCameraMode mode, out float pitchRad, out float hdgRad)
        {
            pitchRad = hdgRad = 0f;
            if (nearModeEase.Active && nearModeEase.ToMode == mode)
            {
                pitchRad = nearModeEase.ToPitch;
                hdgRad = nearModeEase.ToHdg;
                return true;
            }
            return host != null && host.TryGetFarWatchModeEaseTarget(mode, out pitchRad, out hdgRad);
        }

        private bool WriteNearWatchViewInHeldFrame(FlightCamera cam, Vector3 offset, out float pitchRad, out float hdgRad)
        {
            pitchRad = cam.camPitch;
            hdgRad = cam.camHdg;
            cam.autoMode = nearHeldMode;
            SetNearForLerpDone(cam);
            Quaternion frame = FlightGlobals.GetFoR(nearHeldMode == FlightCamera.Modes.ORBITAL
                ? FoRModes.OBT_ABS : FoRModes.SRF_NORTH);
            float dist;
            if (!FarWatchCameraCarry.TryDecomposeOffset(frame, offset, out pitchRad, out hdgRad, out dist))
                return false;
            cam.camPitch = pitchRad;
            cam.camHdg = hdgRad;
            return true;
        }

        /// <summary>
        /// At a mode change the near-ground answer is read again for the ghost the camera is on
        /// now: after a step to another ghost the last one is the old ghost's, and stock's next
        /// read would flip the frame under the ease just started.
        /// </summary>
        private void RefreshNearGroundForFree()
        {
            double height = ReadWatchPivotHeightAboveGround();
            bool near = FarWatchCameraCarry.IsNearGroundForFree(height, nearFreeNearGround);
            if (near == nearFreeNearGround)
                return;
            nearFreeNearGround = near;
            ParsekLog.Info("CameraFollow", string.Format(CultureInfo.InvariantCulture,
                "Watch camera Free near the ground: nearGround={0} heightM={1:F0} mode={2} at=mode-change",
                near, height, currentCameraMode));
        }

        /// <summary>
        /// The near watch gives the camera back to the ship: the frame hold ends, the camera gets
        /// stock's own AUTO mode for the active vessel and its frame blend is finished, so the
        /// saved angles written next stay. Stock's LateUpdate starts a blend when the AUTO mode
        /// changes and then reads the angles back from where the camera stands, every frame of it.
        /// </summary>
        private void ReleaseNearFrameForExit(FlightCamera cam, Vessel active, string context)
        {
            if (cam == null || active == null || cam.mode != FlightCamera.Modes.AUTO
                || (host != null && host.IsFarWatchRunningForWatch)) // its hand-back places the ship's camera
                return;
            FlightCamera.Modes before = cam.autoMode;
            nearFrameReleasing = true;
            try
            {
                cam.autoMode = FlightCamera.GetAutoModeForVessel(active);
            }
            finally
            {
                nearFrameReleasing = false;
            }
            SetNearForLerpDone(cam);
            ParsekLog.Info("CameraFollow", "Watch camera frame given back before the saved angles: autoMode="
                + before + ">" + cam.autoMode + " context=" + (context ?? "(none)"));
        }

        /// <summary>The flight camera pivot's world rotation; false with no camera.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TryReadCameraPivotRotation(out Quaternion rotation)
        {
            FlightCamera cam = FlightCamera.fetch;
            Transform pivot = cam != null ? cam.GetPivot() : null;
            rotation = pivot != null ? pivot.rotation : Quaternion.identity;
            return pivot != null;
        }

        /// <summary>
        /// Puts the pivot's world rotation back after a re-target: stock re-parents the pivot onto
        /// the new target and turns it by the difference of the two targets' rotations until its
        /// next LateUpdate, and the new ghost's first reading, earlier in that frame, reads the
        /// view on screen from it.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void WriteCameraPivotRotation(Quaternion rotation)
        {
            FlightCamera cam = FlightCamera.fetch;
            Transform pivot = cam != null ? cam.GetPivot() : null;
            if (pivot != null)
                pivot.rotation = rotation;
        }

        /// <summary>Height of the camera pivot (the ghost) above the ground or sea below it; NaN when unknown.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double ReadWatchPivotHeightAboveGround()
        {
            FlightCamera cam = FlightCamera.fetch;
            Transform pivot = cam != null ? cam.GetPivot() : null;
            if (pivot == null)
                return double.NaN;
            Vector3d pos = pivot.position;
            CelestialBody body = FlightGlobals.getMainBody(pos);
            if (body == null)
                return double.NaN;
            double alt = body.GetAltitude(pos);
            double ground = body.pqsController != null
                ? body.TerrainAltitude(body.GetLatitude(pos), body.GetLongitude(pos), true)
                : 0.0;
            if (body.ocean && ground < 0.0)
                ground = 0.0;
            return alt - ground;
        }

        private float ReadNearForLerp(FlightCamera cam)
        {
            FieldInfo f = NearForLerpField();
            try { return f != null ? (float)f.GetValue(cam) : 0f; }
            catch (Exception) { return 0f; }
        }

        private void SetNearForLerpDone(FlightCamera cam)
        {
            FieldInfo f = NearForLerpField();
            try { if (f != null) f.SetValue(cam, 1f); }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited("CameraFollow", "watch-forlerp-threw",
                    "watch camera frame blend write threw " + ex.GetType().Name + ": " + ex.Message, 5.0);
            }
        }

        private FieldInfo NearForLerpField()
        {
            if (!nearForLerpLookedUp)
            {
                nearForLerpLookedUp = true;
                nearForLerpField = typeof(FlightCamera).GetField("FoRlerp",
                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (nearForLerpField == null)
                    ParsekLog.Warn("CameraFollow", "stock FlightCamera.FoRlerp not found; the watch camera may blend frames");
            }
            return nearForLerpField;
        }
    }
}
