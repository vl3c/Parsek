using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// A rewatch's lost watch comes back to the same ship (design-mission-rewatch.md 14.1 rule 8),
    /// so it comes back to the same view: what a segment transfer carries is kept at the watch's
    /// end and used by the entry the lost-watch retry makes, in place of the fresh entry's framing.
    /// </summary>
    internal partial class WatchModeController
    {
        private struct LostWatchView
        {
            public bool Valid;
            public string RecordingId;
            public WatchCameraTransitionState Camera; // target-relative; its mode and V override
            public bool SuppressAutoMode;
            public WatchOrbitClass OrbitClass;
            public string OrbitClassBody;
            public WatchOrbitClassHold OrbitClassHold;
            public bool ModeCheckPending;
            public bool HasFree, HasHorizonLocked;
            public WatchCameraTransitionState Free, HorizonLocked;
        }

        // Kept at a rewatch's watch end, dropped when any watch starts.
        private LostWatchView lostWatchView;
        private bool enteringForLostWatch;

        /// <summary>The watch ends in a rewatch and not for another ghost: its view is kept for the lost-watch retry.</summary>
        private void NoteViewForLostWatch()
        {
            if (exitingForWatchSwitch)
                return;
            lostWatchView = TakeViewForLostWatch();
        }

        /// <summary>
        /// The view of the running watch, for the lost-watch retry; nothing outside a rewatch. A switch takes it
        /// before its exit and keeps it only when the new watch did not start.
        /// </summary>
        private LostWatchView TakeViewForLostWatch()
        {
            if (ReferenceEquals(host, null) || !host.IsRewatchForWatch)
                return default(LostWatchView);
            RememberCurrentWatchCameraState(); // a mode ease under way keeps the view it is going to
            if (!TryGetRememberedWatchCameraState(currentCameraMode, out WatchCameraTransitionState camera))
                return default(LostWatchView);
            camera.Mode = currentCameraMode;
            camera.UserModeOverride = userModeOverride;
            return new LostWatchView
            {
                Valid = true,
                RecordingId = watchedRecordingId,
                Camera = camera,
                SuppressAutoMode = suppressAutoModeAfterChainTransfer,
                OrbitClass = watchOrbitClass,
                OrbitClassBody = watchOrbitClassBody,
                OrbitClassHold = watchOrbitClassHold,
                ModeCheckPending = watchOrbitModeCheckPending,
                HasFree = hasRememberedFreeCameraState,
                Free = rememberedFreeCameraState,
                HasHorizonLocked = hasRememberedHorizonLockedCameraState,
                HorizonLocked = rememberedHorizonLockedCameraState,
            };
        }

        /// <summary>The lost watch's view on the ghost it was found on again, as a segment transfer applies its own.</summary>
        private bool ApplyLostWatchView(GhostPlaybackState state, LostWatchView view)
        {
            watchOrbitClass = view.OrbitClass;
            watchOrbitClassBody = view.OrbitClassBody;
            watchOrbitClassHold = view.OrbitClassHold;
            watchOrbitModeCheckPending = view.ModeCheckPending;
            suppressAutoModeAfterChainTransfer = view.SuppressAutoMode;
            hasRememberedFreeCameraState = view.HasFree;
            rememberedFreeCameraState = view.Free;
            hasRememberedHorizonLockedCameraState = view.HasHorizonLocked;
            rememberedHorizonLockedCameraState = view.HorizonLocked;
            bool applied = TryApplySwitchedWatchCameraState(state,
                ResolveSwitchCameraStateForGhost(view.Camera, state, preserveMode: true), logContext: "lost-watch-apply");
            if (applied)
                host.PlaceFarWatchLostWatchView();
            ParsekLog.Info("CameraFollow", string.Format(CultureInfo.InvariantCulture,
                "Watch camera view kept over a lost watch: from={0} to={1} mode={2} pitch={3:F1} hdg={4:F1} distance={5:F1} orbitClass={6} applied={7}",
                view.RecordingId ?? "null", watchedRecordingId ?? "null", currentCameraMode,
                view.Camera.Pitch, view.Camera.Heading, view.Camera.Distance, view.OrbitClass, applied));
            return applied;
        }
    }
}
