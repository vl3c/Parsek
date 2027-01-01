using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The watch camera's horizon is the watched ghost's (design-far-watch.md 7.7). Stock reads the
    /// frame of its horizon camera from the active vessel (decompiled 1.12.5
    /// <c>FlightCamera.GetCameraFoR</c>, <c>FlightGlobals.GetFoR(FoRModes)</c>), which in a near watch
    /// is the player's ship: up at the ship is not up at the ghost. 160 km apart on Minmus the two
    /// differ by more than 90 degrees, and the difference turns as the ship orbits. So the frame stock
    /// is about to use is read at the camera pivot instead (the
    /// <c>WatchCameraHorizonPatch</c>), and every Parsek reader of that frame asks
    /// <see cref="ReadWatchCameraFrame"/>, so angles are always written and read in the same frame.
    /// The stars Free holds are the same anywhere.
    /// </summary>
    internal partial class WatchModeController
    {
        internal const float GhostHorizonNoticeDeg = 1f;
        private string ghostHorizonLoggedFor;

        /// <summary>
        /// Pure: the horizon comes from the ghost while the camera is on it, unless the camera drone
        /// is the active vessel and already stands at the ghost (stock's reading is the ghost's then).
        /// </summary>
        internal static bool HorizonIsGhosts(bool watchingGhost, bool cameraOnGhost, bool droneActive, bool droneStillAtShip)
        {
            return watchingGhost && cameraOnGhost && (!droneActive || droneStillAtShip);
        }

        /// <summary>Pure: stock's camera reads its horizon frame for the view itself (never the base of a chase view).</summary>
        internal static bool IsHorizonView(FlightCamera.Modes mode, FoRModes frame)
        {
            return frame == FoRModes.SRF_NORTH && (mode == FlightCamera.Modes.AUTO || mode == FlightCamera.Modes.FREE);
        }

        /// <summary>
        /// The frame the flight camera's angles are read in: the world axes for
        /// <paramref name="stars"/>, else the horizon stock uses this frame, the ghost's or the active vessel's.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal Quaternion ReadWatchCameraFrame(bool stars)
        {
            if (stars)
                return FlightGlobals.GetFoR(FoRModes.OBT_ABS);
            Transform pivot = ReadGhostHorizonPivot(FlightCamera.fetch);
            return pivot != null
                ? FlightGlobals.GetFoR(FoRModes.SRF_NORTH, pivot)
                : FlightGlobals.GetFoR(FoRModes.SRF_NORTH);
        }

        /// <summary>The camera pivot when the horizon is the ghost's (<see cref="HorizonIsGhosts"/>), else null.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private Transform ReadGhostHorizonPivot(FlightCamera cam)
        {
            if (!IsWatchingGhost || cam == null)
                return null;
            Vessel active = FlightGlobals.ActiveVessel;
            bool droneActive = active != null && CameraDrone.Is(active);
            bool cameraOnGhost = cam.targetMode == FlightCamera.TargetMode.Transform && cam.Target != null;
            return HorizonIsGhosts(true, cameraOnGhost, droneActive,
                droneActive && host != null && host.IsFarWatchDroneStillAtShip) ? cam.GetPivot() : null;
        }

        /// <summary>
        /// Before stock's <c>FlightCamera.updateFoR</c>: the horizon frame it was given (the active
        /// vessel's) becomes the ghost's.
        /// </summary>
        internal void TurnStockFrameToGhostHorizon(FlightCamera cam, ref Quaternion frame)
        {
            Transform pivot = cam != null && IsHorizonView(cam.mode, cam.FoRMode) ? ReadGhostHorizonPivot(cam) : null;
            if (pivot == null)
                return;
            Quaternion atShip = frame;
            frame = FlightGlobals.GetFoR(FoRModes.SRF_NORTH, pivot);
            float turnDeg = FarWatchCameraCarry.AngleBetweenDeg(atShip * Vector3.up, frame * Vector3.up);
            if (!(turnDeg > GhostHorizonNoticeDeg) || ghostHorizonLoggedFor == watchedRecordingId)
                return;
            ghostHorizonLoggedFor = watchedRecordingId;
            ParsekLog.Info("CameraFollow", string.Format(CultureInfo.InvariantCulture,
                "Watch camera horizon is the ghost's, not the ship's: rec=#{0} turnDeg={1:F1} mode={2} autoMode={3}",
                watchedRecordingIndex, turnDeg, currentCameraMode, cam.autoMode));
        }

        /// <summary>
        /// Every few seconds while the horizon camera shows a ghost: how far the picture leans
        /// against the ghost's own horizon (0 when level), so a tilted picture is in the log.
        /// </summary>
        private void LogHorizonLevel(FlightCamera cam, Transform pivot)
        {
            if (!IsHorizonView(cam.mode, cam.FoRMode) || rollEase.Active || rollEase.Pending
                || (cam.mode == FlightCamera.Modes.AUTO && cam.autoMode != FlightCamera.Modes.FREE))
                return;
            Vector3 up = FlightGlobals.GetFoR(FoRModes.SRF_NORTH, pivot) * Vector3.up;
            float lean = LeanDeg(pivot.right, up);
            bool far = host != null && host.IsFarWatchRunningForWatch;
            string line = string.Format(CultureInfo.InvariantCulture,
                "Watch camera horizon check: rec=#{0} level={1} leanDeg={2:F1} mode={3} farWatch={4}",
                watchedRecordingIndex, lean < LevelToleranceDeg, lean, currentCameraMode, far);
            ParsekLog.InfoRateLimited("CameraFollow", "watch-horizon-level|" + (lean < LevelToleranceDeg) + "|" + far, line, 15.0);
        }

        internal const float LevelToleranceDeg = 2f;

        /// <summary>Pure: the angle between the picture's right-hand direction and the horizontal plane, degrees.</summary>
        internal static float LeanDeg(Vector3 right, Vector3 up)
        {
            double m = System.Math.Sqrt((double)right.sqrMagnitude * up.sqrMagnitude);
            if (!(m > 0.0))
                return 0f;
            double s = System.Math.Abs((double)right.x * up.x + (double)right.y * up.y + (double)right.z * up.z) / m;
            return (float)(System.Math.Asin(System.Math.Min(1.0, s)) * 180.0 / System.Math.PI);
        }
    }
}
