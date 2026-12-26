using System;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>Where the flight camera goes when the object it sits under is about to be destroyed.</summary>
    internal enum WatchCameraRescueTarget
    {
        /// <summary>The camera is not under the doomed object: nothing to do.</summary>
        NotNeeded,
        /// <summary>The active vessel in Vessel mode (the drone during a far watch, else the ship).</summary>
        ActiveVessel,
        /// <summary>The vessel the watch was entered from (a near watch's ship).</summary>
        SavedVessel,
        /// <summary>No vessel to target: stock's target-none, which unparents the pivot.</summary>
        Unparent,
    }

    /// <summary>The kind of Parsek-owned object the camera can sit under.</summary>
    internal enum WatchCameraDoomedKind
    {
        HoldAnchor,
        CycleBridge,
        Ghost,
    }

    // Camera rescue before a destroy (design-far-watch.md 7.5, FW-14 2026-11-28_1736).
    //
    // Stock FlightCamera in Transform mode parents its pivot under the target
    // (FlightCamera.SetTarget: pivot.SetParent(target, false)) and, unlike the Vessel and Part
    // modes, subscribes no destroy rescue. Unity's Object.Destroy runs at the end of the frame and
    // takes every child with it, so a hold anchor, a cycle bridge or a ghost destroyed while the
    // camera still sits under it destroys the camera: FlightCamera.fetch goes null and stock throws
    // every frame after. Every destroy of such an object therefore checks first and, when the
    // camera is under it, moves the camera to a Vessel-mode target (which has stock's own destroy
    // rescue) or, with no vessel, to stock's target-none, which unparents the pivot.
    internal partial class WatchModeController
    {
        /// <summary>
        /// The rescue target for a camera under a doomed object. While the camera drone exists the
        /// active vessel is the only safe target (the drone while it has focus, the ship otherwise;
        /// the saved vessel can be the drone). Pure.
        /// </summary>
        internal static WatchCameraRescueTarget ChooseCameraRescueTarget(
            bool cameraUnderDoomed, bool droneExists, bool activeVesselUsable, bool savedVesselUsable)
        {
            if (!cameraUnderDoomed)
                return WatchCameraRescueTarget.NotNeeded;
            if (droneExists)
                return activeVesselUsable ? WatchCameraRescueTarget.ActiveVessel : WatchCameraRescueTarget.Unparent;
            if (savedVesselUsable)
                return WatchCameraRescueTarget.SavedVessel;
            if (activeVesselUsable)
                return WatchCameraRescueTarget.ActiveVessel;
            return WatchCameraRescueTarget.Unparent;
        }

        /// <summary>The rescue log line (pinned by lanes; see design-far-watch.md 16.2). Pure.</summary>
        internal static string FormatCameraRescueLine(
            WatchCameraDoomedKind kind, string objectName, WatchCameraRescueTarget target,
            int watchedIndex, bool droneExists, string context, bool stillUnder)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "camera moved off a doomed object before its destroy kind={0} object='{1}' target={2} watched=#{3} drone={4} context={5} stillUnder={6}",
                kind, objectName ?? "(null)", target, watchedIndex, droneExists, context ?? "(none)", stillUnder);
        }

        /// <summary>
        /// The engine's hook, raised just before a ghost's GameObject is destroyed on any path
        /// (a slot destroy, an overlap copy's end, a visual unload or rebuild, the teardown).
        /// </summary>
        internal void HandleGhostObjectDestroying(GhostPlaybackState state)
        {
            if (state == null || !IsUnityObjectAvailable(state.ghost))
                return;
            MoveCameraOffBeforeDestroy(state.ghost, WatchCameraDoomedKind.Ghost,
                "ghost-destroy cycle=" + state.loopCycleIndex.ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>
        /// Moves the flight camera off <paramref name="doomed"/> when it sits under it. Returns the
        /// target chosen (NotNeeded when the camera was elsewhere). Never throws: a failure is
        /// logged and the destroy goes on, as it would have without the check.
        /// </summary>
        private WatchCameraRescueTarget MoveCameraOffBeforeDestroy(
            GameObject doomed, WatchCameraDoomedKind kind, string context)
        {
            try
            {
                return MoveCameraOffBeforeDestroyCore(doomed, kind, context);
            }
            catch (System.Security.SecurityException)
            {
                return WatchCameraRescueTarget.NotNeeded;
            }
            catch (MethodAccessException)
            {
                return WatchCameraRescueTarget.NotNeeded;
            }
            catch (MissingMethodException)
            {
                return WatchCameraRescueTarget.NotNeeded;
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited("CameraFollow", "camera-rescue-failed",
                    string.Format(CultureInfo.InvariantCulture,
                        "camera rescue before a destroy FAILED kind={0} context={1} ({2}: {3})",
                        kind, context ?? "(none)", ex.GetType().Name, ex.Message),
                    5.0);
                return WatchCameraRescueTarget.NotNeeded;
            }
        }

        // Not inlined: every line is a Unity read or a stock camera call.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private WatchCameraRescueTarget MoveCameraOffBeforeDestroyCore(
            GameObject doomed, WatchCameraDoomedKind kind, string context)
        {
            if (!IsUnityObjectAvailable(doomed))
                return WatchCameraRescueTarget.NotNeeded;
            FlightCamera cam = GetFlightCameraSafe();
            if (!IsUnityObjectAvailable(cam))
                return WatchCameraRescueTarget.NotNeeded;
            Transform doomedRoot = doomed.transform;
            bool under = IsCameraUnder(cam, doomedRoot);
            bool droneExists = CameraDroneIdentity.Exists;
            Vessel active = GetActiveVesselSafe();
            bool activeUsable = active != null && active.gameObject != null && active.gameObject.activeInHierarchy;
            bool savedUsable = savedCameraVessel != null && savedCameraVessel.gameObject != null
                && savedCameraVessel.gameObject.activeInHierarchy;
            WatchCameraRescueTarget target = ChooseCameraRescueTarget(under, droneExists, activeUsable, savedUsable);
            switch (target)
            {
                case WatchCameraRescueTarget.NotNeeded:
                    return target;
                case WatchCameraRescueTarget.ActiveVessel:
                    cam.SetTargetVessel(active);
                    break;
                case WatchCameraRescueTarget.SavedVessel:
                    cam.SetTargetVessel(savedCameraVessel);
                    break;
                default:
                    cam.SetTargetTransform(null);
                    break;
            }
            bool stillUnder = IsCameraUnder(cam, doomedRoot);
            string line = FormatCameraRescueLine(kind, doomed.name, target, watchedRecordingIndex,
                droneExists, context, stillUnder);
            // An anchor the watch itself placed is an expected rescue (the hold ended with no copy to
            // follow); a ghost destroyed with the camera under it means a path left it there.
            if (stillUnder)
                ParsekLog.Error("CameraFollow", line);
            else if (kind == WatchCameraDoomedKind.Ghost)
                ParsekLog.Warn("CameraFollow", line);
            else
                ParsekLog.Info("CameraFollow", line);
            return target;
        }

        // Stock's pivot counts by itself: while a mod holds the camera elsewhere (Camera Tools), the
        // pivot still follows the watch target, and stock's camera is as lost without it.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsCameraUnder(FlightCamera cam, Transform root)
        {
            Transform pivot = cam.GetPivot();
            return cam.transform.IsChildOf(root) || (pivot != null && pivot.IsChildOf(root));
        }

        /// <summary>
        /// Destroys an anchor object the watch placed, moving the camera off it first. The caller
        /// has already dropped its field, so a replacement can be targeted before the old one goes.
        /// </summary>
        private void DestroyCameraAnchorObject(GameObject anchor, WatchCameraDoomedKind kind, string context)
        {
            if (!IsUnityObjectAvailable(anchor))
                return;
            MoveCameraOffBeforeDestroy(anchor, kind, context);
            DestroyUnityObjectSafe(anchor);
        }
    }
}
