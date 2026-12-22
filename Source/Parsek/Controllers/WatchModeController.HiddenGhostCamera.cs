using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    // The watch camera and a ghost that is not drawn yet. Stock parents the flight camera's pivot
    // under a Transform target (decompiled FlightCamera.SetTarget: pivot.SetParent(target, false)),
    // and the game's AudioListener hangs under that camera. A fresh ghost stays inactive until its
    // first placed frame, so a camera put under it goes off with it: no sound and no flight view
    // for that frame, heard as a beep at every EVA exit and board of a rewatch
    // (todo REWATCH-EVA-BLEEP). The camera waits on the cycle bridge anchor, an active object at
    // the hidden target's pose, and UpdateWatchCamera rebinds it once the ghost is shown.
    internal partial class WatchModeController
    {
        internal const string HiddenGhostBridgeName = "ParsekWatchHiddenGhostBridge";

        /// <summary>The bridge line (pinned by MRW-12). <paramref name="cameraOn"/> is the state after the move. Pure.</summary>
        internal static string FormatHiddenGhostBridgeLine(
            string context, int watchedIndex, string recordingId, string targetName, bool cameraOn)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Watch camera waits beside a hidden ghost: context={0} rec=#{1} id={2} target='{3}' cameraOn={4}",
                context ?? "(none)", watchedIndex, recordingId ?? "null", targetName ?? "null", cameraOn);
        }

        /// <summary>
        /// Points the watch camera at a ghost's camera target, or at the bridge anchor on the
        /// target's pose while the ghost is hidden. Every ghost target goes through here.
        /// </summary>
        // Not inlined: every line is a Unity read or a stock camera call.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void AimCameraAtGhostTarget(FlightCamera camera, Transform target, string context)
        {
            if (target.gameObject.activeInHierarchy)
            {
                camera.SetTargetTransform(target);
                return;
            }

            // The new anchor takes the camera before the old one goes.
            GameObject previous = watchCycleBridgeAnchor;
            watchCycleBridgeAnchor = new GameObject(HiddenGhostBridgeName);
            watchCycleBridgeAnchor.transform.position = target.position;
            watchCycleBridgeAnchor.transform.rotation = target.rotation;
            camera.SetTargetTransform(watchCycleBridgeAnchor.transform);
            DestroyCameraAnchorObject(previous, WatchCameraDoomedKind.CycleBridge, "hidden-ghost-bridge");

            ParsekLog.InfoRateLimited("CameraFollow",
                "hidden-ghost-bridge:" + watchedRecordingIndex.ToString(CultureInfo.InvariantCulture) + ":" + context,
                FormatHiddenGhostBridgeLine(context, watchedRecordingIndex, watchedRecordingId,
                    target.name, IsCameraPivotOn(camera)),
                2.0);
        }

        /// <summary>
        /// The logged <c>cameraOn</c>: the pivot the camera and the listener hang under is active.
        /// Never the camera's own object: stock switches that off for the map view and moves the
        /// listener onto the pivot (decompiled CameraManager.SetCameraMap: DisableCamera(false),
        /// then gameObject.SetActive(false)).
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsCameraPivotOn(FlightCamera camera)
        {
            Transform pivot = camera.transform.parent;
            return pivot != null && pivot.gameObject.activeInHierarchy;
        }

        /// <summary>True when the camera may ride this ghost: it has a pivot and is shown.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool CanCameraRideGhost(GhostPlaybackState state)
        {
            return state != null && state.cameraPivot != null
                && state.cameraPivot.gameObject.activeInHierarchy;
        }

        /// <summary>
        /// Once per watch frame, after the bridge was resolved: a watched ghost that was hidden with
        /// the camera under it gives the camera to the bridge, and the bridge follows the hidden
        /// ghost, which is still placed every frame.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void KeepCameraOnWhileGhostHidden(FlightCamera camera, GhostPlaybackState state)
        {
            if (CanCameraRideGhost(state))
                return;
            Transform target = camera.Target;
            if (target == null)
                return;
            if (IsUnityObjectAvailable(watchCycleBridgeAnchor) && target == watchCycleBridgeAnchor.transform)
            {
                Transform follow = GetWatchTarget(state.cameraPivot);
                target.position = follow.position;
                target.rotation = follow.rotation;
                return;
            }
            if (state.ghost == null || !target.IsChildOf(state.ghost.transform))
                return;
            // Stock clamps the zoom to 75..400 m on a Transform target.
            float distance = camera.Distance;
            AimCameraAtGhostTarget(camera, target, "ghost-hidden");
            camera.SetDistance(distance);
        }

        /// <summary>
        /// The end hold returns before the watch frame's own check, and an end spawn's countdown
        /// hides the held ghost with the camera under it: the same check runs on the hold's frame.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void KeepCameraOnDuringEndHold()
        {
            FlightCamera camera = GetFlightCameraSafe();
            if (camera == null || object.ReferenceEquals(host, null) || host.Engine == null
                || !host.Engine.TryGetGhostState(watchedRecordingIndex, out GhostPlaybackState state)
                || state == null || state.cameraPivot == null)
                return;
            ResolveWatchCycleBridgeAnchor(camera, state);
            KeepCameraOnWhileGhostHidden(camera, state);
        }

        /// <summary>True when the camera is on this target, or waits on the bridge for its hidden ghost.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool IsCameraOnGhostTarget(Transform actualTarget, Transform expectedTarget)
        {
            return expectedTarget != null && (actualTarget == expectedTarget
                || (actualTarget != null && IsUnityObjectAvailable(watchCycleBridgeAnchor)
                    && actualTarget == watchCycleBridgeAnchor.transform));
        }
    }
}
