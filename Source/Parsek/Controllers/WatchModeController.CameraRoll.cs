using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The live half of <see cref="WatchCameraRollEase"/>, near and far watch alike: the roll goes
    /// onto stock's camera pivot right after stock wrote it
    /// (<see cref="FlightCameraTransformPatch"/>), so every camera that copies the flight camera
    /// later in the frame (the scaled space one) shows the same view.
    /// </summary>
    internal partial class WatchModeController
    {
        private WatchCameraRollEaseState rollEase;
        // The view on screen as the last stock camera write left it, the roll included.
        private bool shownViewValid;
        private int shownViewFrame;
        private Vector3 shownViewForward, shownViewUp;

        /// <summary>
        /// The held frame changes under the camera now with the line of sight kept: the up
        /// direction eases from the one on screen. A roll under way goes on from where it is.
        /// </summary>
        internal void ArmWatchCameraRoll(string context)
        {
            StopWatchCameraRoll("replaced");
            FlightCamera cam = FlightCamera.fetch;
            if (cam == null || !shownViewValid
                || ReadRollFrameCore() - shownViewFrame > WatchCameraRollEase.MaxSampleAgeFrames)
            {
                ParsekLog.Verbose("CameraFollow", "Watch camera roll ease skipped: no view on screen to ease from context=" + context);
                return;
            }
            rollEase = WatchCameraRollEase.Arm(shownViewForward, shownViewUp, RealtimeNow(),
                WatchCameraModeEase.EaseSeconds(cam.orientationSharpness), context);
        }

        /// <summary>
        /// The same from a view the caller kept: the far watch sees an SOI change only after stock
        /// may have written this frame's camera with the new body's up.
        /// </summary>
        internal void ArmWatchCameraRoll(string context, Vector3 fromForward, Vector3 fromUp, float seconds)
        {
            StopWatchCameraRoll("replaced");
            rollEase = WatchCameraRollEase.Arm(fromForward, fromUp, RealtimeNow(), seconds, context);
        }

        private void StopWatchCameraRoll(string reason)
        {
            if (rollEase.Active)
                ParsekLog.Info("CameraFollow", WatchCameraRollEase.FormatEndLine(rollEase, RealtimeNow(), reason,
                    host != null && host.IsFarWatchRunningForWatch));
            rollEase = default(WatchCameraRollEaseState);
        }

        /// <summary>A roll taken over a watch switch goes on while the view is the same, else it ends here.</summary>
        private void ResumeWatchCameraRoll(WatchCameraRollEaseState carried, bool viewKept)
        {
            rollEase = carried;
            if (!viewKept)
                StopWatchCameraRoll("switch-view-lost");
        }

        /// <summary>After stock's <c>FlightCamera.UpdateCameraTransform</c>: adds the roll left and keeps the view shown.</summary>
        internal void OnStockCameraTransformWritten(FlightCamera cam)
        {
            Transform pivot = IsWatchingGhost && cam != null ? cam.GetPivot() : null;
            if (pivot == null)
            {
                shownViewValid = false;
                StopWatchCameraRoll("no-watch");
                return;
            }
            bool begins = rollEase.Pending;
            float viewJumpDeg = 0f;
            if (begins)
            {
                string skip = WatchCameraRollEase.Begin(ref rollEase, pivot.forward, pivot.up, out viewJumpDeg);
                if (skip != null)
                    ParsekLog.Info("CameraFollow", WatchCameraRollEase.FormatEndLine(rollEase, RealtimeNow(), skip,
                        host != null && host.IsFarWatchRunningForWatch));
            }
            if (rollEase.Active)
            {
                pivot.rotation = pivot.rotation * WatchCameraRollEase.Roll(WatchCameraRollEase.Tick(ref rollEase, RealtimeNow()));
                bool far = host != null && host.IsFarWatchRunningForWatch;
                if (begins)
                    ParsekLog.Info("CameraFollow", WatchCameraRollEase.FormatStartLine(rollEase, viewJumpDeg,
                        WatchCameraRollEase.AngleDeg(rollEase.FromUp, pivot.up), far));
                else if (!rollEase.Active)
                    ParsekLog.Info("CameraFollow", WatchCameraRollEase.FormatEndLine(rollEase, RealtimeNow(), "done", far));
            }
            shownViewValid = true;
            shownViewFrame = ReadRollFrameCore();
            shownViewForward = pivot.forward;
            shownViewUp = pivot.up;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static int ReadRollFrameCore()
        {
            return Time.frameCount;
        }
    }
}
