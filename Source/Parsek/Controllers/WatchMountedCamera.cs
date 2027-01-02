using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// One camera mounted on a part of the watched ghost: a place, a view direction and a lens,
    /// all relative to the part (docs/dev/design-far-watch.md, "Cameras mounted on the watched
    /// ship"). Which mod or stock feature it came from does not matter to the watch.
    /// </summary>
    internal sealed class WatchMountedCamera
    {
        /// <summary>The <see cref="ModuleIndex"/> of a cabin view, which belongs to no module.</summary>
        internal const int CabinModuleIndex = -1;
        /// <summary>The <see cref="ModuleIndex"/> of the view through the eyes of a kerbal outside a ship.</summary>
        internal const int EyesModuleIndex = -2;

        /// <summary>The part's persistentId in the snapshot the ghost was built from.</summary>
        internal uint PartPid;
        /// <summary>The camera module's place among the part's modules (one part can carry two).</summary>
        internal int ModuleIndex;
        internal string PartName;
        internal string Name;
        /// <summary>The model transform the camera sits on, or empty for the part itself.</summary>
        internal string TransformName = "";
        /// <summary>The pose of <see cref="TransformName"/> in the part prefab, for a ghost whose
        /// model has no transform of that name.</summary>
        internal Vector3 TransformPosition = Vector3.zero;
        internal Quaternion TransformRotation = Quaternion.identity;
        internal Vector3 Position = Vector3.zero;
        internal Vector3 Forward = Vector3.forward;
        internal Vector3 Up = Vector3.up;
        internal float FovMin = 60f;
        internal float FovMax = 60f;
        /// <summary>The lens the view opens with; 0 is <see cref="FovMax"/>.</summary>
        internal float FovStart;
        internal float ZoomStep = 1.25f;
        internal float NearClip = 0.1f;
        /// <summary>The picture filter the camera's mod draws over its view; 0 is none.</summary>
        internal int Filter;
        /// <summary>The cabin this view looks out of, or null for a camera on the hull. A cabin's
        /// pose, lens and picture come from <see cref="WatchCabinView"/>.</summary>
        internal GhostCabinSpec Cabin;
        /// <summary>Whose eyes the view uses, in a cabin or outside, by his own name
        /// (<see cref="CrewOwnNames"/>); null for a camera on the hull.</summary>
        internal string Kerbal;
        /// <summary>The part is a kerbal outside a ship and the view is his own. The pose comes from
        /// <see cref="WatchKerbalView"/>.</summary>
        internal bool IsEyes => ModuleIndex == EyesModuleIndex;

        // The ends of InternalCamera's zoom, in shares of its lens at rest.
        private const float ZoomInShare = 0.333f;
        private const float ZoomOutShare = 2f;

        /// <summary>A kerbal's view opens with this lens and zooms as stock's IVA does.</summary>
        internal WatchMountedCamera WithEyeLens(float atRest)
        {
            FovStart = atRest;
            FovMin = atRest * ZoomInShare;
            FovMax = atRest * ZoomOutShare;
            return this;
        }

        internal bool SameCameraAs(WatchMountedCamera other)
        {
            return other != null && other.PartPid == PartPid && other.ModuleIndex == ModuleIndex
                && string.Equals(other.Kerbal, Kerbal, StringComparison.Ordinal)
                && (Cabin == null || other.Cabin == null || Cabin.Viewer == other.Cabin.Viewer);
        }

        public override string ToString()
        {
            return string.Format(CultureInfo.InvariantCulture, "'{0}' part={1} pid={2} module={3}",
                Name, PartName, PartPid, ModuleIndex);
        }
    }

    /// <summary>What one V press does while a ghost is watched.</summary>
    internal enum WatchCameraKeyStep
    {
        /// <summary>Free to Horizon, or Horizon to Free when the ship has no camera.</summary>
        ToggleMode,
        /// <summary>To the mounted camera the decision names.</summary>
        MountedCamera,
        /// <summary>From the last mounted camera back to Free.</summary>
        BackToFree
    }

    /// <summary>What the picture shows this frame while a mounted camera is chosen.</summary>
    internal enum WatchMountedCameraView
    {
        Show,
        /// <summary>The normal watch view for now; the choice stays.</summary>
        Suspend,
        /// <summary>The normal watch view, and the choice is dropped.</summary>
        Drop
    }

    /// <summary>Pure rules of the mounted cameras (no Unity call that needs a running game).</summary>
    internal static class WatchMountedCameraRules
    {
        /// <summary>Frames a chosen camera may be missing from a drawn ghost before the choice is
        /// dropped: a ghost is rebuilt over a few frames at a loop restart or a hand-over.</summary>
        internal const int MissingFramesBeforeDrop = 5;

        /// <summary>
        /// The V order: Free, Horizon, each mounted camera in turn, Free. <paramref name="chosen"/>
        /// is the chosen camera's place among the <paramref name="count"/> usable ones, -1 for none.
        /// </summary>
        internal static WatchCameraKeyStep NextKeyStep(bool horizon, int chosen, int count, out int next)
        {
            next = -1;
            if (chosen >= 0)
            {
                if (chosen + 1 >= count)
                    return WatchCameraKeyStep.BackToFree;
                next = chosen + 1;
                return WatchCameraKeyStep.MountedCamera;
            }
            if (!horizon || count <= 0)
                return WatchCameraKeyStep.ToggleMode;
            next = 0;
            return WatchCameraKeyStep.MountedCamera;
        }

        /// <summary>
        /// Whether the chosen camera's view is on screen. The map and the cabin view and a ghost
        /// not drawn only suspend it. A part that left the ship (staged off, destroyed) or a ship
        /// that never had it drops it.
        /// </summary>
        internal static WatchMountedCameraView DecideView(bool flightView, bool ghostDrawn,
            bool cameraOnShip, int missingFrames, out string reason)
        {
            reason = null;
            if (!flightView)
                reason = "not-flight-view";
            else if (!ghostDrawn)
                reason = "ghost-not-drawn";
            else if (!cameraOnShip)
            {
                reason = "camera-not-on-ship";
                if (missingFrames >= MissingFramesBeforeDrop)
                    return WatchMountedCameraView.Drop;
            }
            return reason == null ? WatchMountedCameraView.Show : WatchMountedCameraView.Suspend;
        }

        /// <summary>One zoom step of the lens, kept between the camera's own limits.</summary>
        internal static float ZoomedFov(float fov, int direction, WatchMountedCamera camera)
        {
            float step = camera.ZoomStep > 1f ? camera.ZoomStep : 1.25f;
            if (direction > 0) fov /= step;
            else if (direction < 0) fov *= step;
            float min = Math.Min(camera.FovMin, camera.FovMax);
            float max = Math.Max(camera.FovMin, camera.FovMax);
            return Math.Max(min, Math.Min(max, fov));
        }

        /// <summary>The message after a V press: "Camera: NavCam", or "Camera: NavCam (2 of 4)".</summary>
        internal static string ChosenMessage(string name, int index, int count)
        {
            string head = "Camera: " + (name ?? "");
            return count > 1
                ? string.Format(CultureInfo.InvariantCulture, "{0} ({1} of {2})", head, index + 1, count)
                : head;
        }

        /// <summary>
        /// The chosen camera's place on the ship: the same one, or for a kerbal's eyes the kerbal himself,
        /// in another seat of the same part first, then anywhere on the ship.
        /// </summary>
        internal static int IndexOf(IList<WatchMountedCamera> cameras, WatchMountedCamera camera)
        {
            if (cameras == null || camera == null) return -1;
            for (int i = 0; i < cameras.Count; i++)
                if (cameras[i].SameCameraAs(camera))
                    return i;
            if (string.IsNullOrEmpty(camera.Kerbal)) return -1;
            int elsewhere = -1;
            for (int i = 0; i < cameras.Count; i++)
            {
                if (!string.Equals(cameras[i].Kerbal, camera.Kerbal, StringComparison.Ordinal)) continue;
                if (cameras[i].PartPid == camera.PartPid) return i;
                if (elsewhere < 0) elsewhere = i;
            }
            return elsewhere;
        }

        /// <summary>
        /// The cameras of a ship in the order of its parts: <paramref name="camerasOfPart"/> gives
        /// the ones of a part by name (null or empty for none) and each gets the part's id.
        /// </summary>
        internal static List<WatchMountedCamera> ReadShipCameras(ConfigNode snapshot,
            Func<string, string> partNameOf, Func<string, IList<WatchMountedCamera>> camerasOfPart)
            => ReadShipCameras(snapshot, partNameOf, (name, part) => camerasOfPart(name));

        /// <summary>The same, for cameras that hang on what the snapshot says of the part.</summary>
        internal static List<WatchMountedCamera> ReadShipCameras(ConfigNode snapshot,
            Func<string, string> partNameOf, Func<string, ConfigNode, IList<WatchMountedCamera>> camerasOfPart)
        {
            var found = new List<WatchMountedCamera>();
            ConfigNode[] parts = snapshot != null ? snapshot.GetNodes("PART") : null;
            for (int i = 0; parts != null && i < parts.Length; i++)
            {
                uint pid;
                if (!uint.TryParse(parts[i].GetValue("persistentId"), NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out pid) || pid == 0)
                    continue;
                string name = partNameOf(parts[i].GetValue("name") ?? parts[i].GetValue("part"));
                IList<WatchMountedCamera> cameras = string.IsNullOrEmpty(name) ? null : camerasOfPart(name, parts[i]);
                for (int c = 0; cameras != null && c < cameras.Count; c++)
                {
                    cameras[c].PartPid = pid;
                    cameras[c].PartName = name;
                    found.Add(cameras[c]);
                }
            }
            return found;
        }
    }
}
