using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// HullcamVDS (todo HULLCAM-CAMERAS-IN-WATCH): what Parsek reads off the installed mod's
    /// parts, and the place it computes against the one the mod itself puts the camera at. Every
    /// cell skips without the mod.
    /// </summary>
    public class HullcamInGameTests
    {
        private const string Category = "HullcamCameras";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private static Type CameraType()
        {
            Type type = AccessTools.TypeByName(HullcamBridge.CameraTypeName);
            if (type == null) InGameAssert.Skip("HullcamVDS is not installed");
            return type;
        }

        private static int CountCameras(Part part, Type cameraType)
        {
            int count = 0;
            for (int i = 0; part.Modules != null && i < part.Modules.Count; i++)
                if (cameraType.IsInstanceOfType(part.Modules[i])) count++;
            return count;
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every camera of every loaded part that carries HullcamVDS cameras is read with a lens and a direction that can be shown")]
        public void EveryCameraPartIsRead()
        {
            Type cameraType = CameraType();
            var bridge = new HullcamBridge();
            int parts = 0, cameras = 0, seated = 0, filtered = 0;
            foreach (AvailablePart info in PartLoader.LoadedPartsList)
            {
                Part prefab = info != null ? info.partPrefab : null;
                int expected = prefab != null ? CountCameras(prefab, cameraType) : 0;
                if (expected == 0) continue;
                parts++;
                List<WatchMountedCamera> read = bridge.CamerasOfPart(info.name);
                InGameAssert.AreEqual(expected, read != null ? read.Count : 0, info.name + ": cameras read");
                foreach (WatchMountedCamera camera in read)
                {
                    string what = info.name + " '" + camera.Name + "'";
                    cameras++;
                    InGameAssert.IsTrue(!string.IsNullOrEmpty(camera.Name) && !camera.Name.StartsWith("#"), what + ": its name reads");
                    InGameAssert.IsTrue(camera.FovMax > 0f && camera.FovMax < 180f && camera.FovMin > 0f,
                        string.Format(IC, "{0}: lens {1:F1}..{2:F1}", what, camera.FovMin, camera.FovMax));
                    InGameAssert.IsTrue(camera.NearClip > 0f, what + ": near clip above zero");
                    // Four of the mod's cameras give an up side along their view line; the mod and
                    // Parsek ask the same LookRotation for the roll, so only a view line is needed.
                    InGameAssert.IsTrue(camera.Forward.sqrMagnitude > 0f, what + ": it looks somewhere");
                    if (camera.Filter != 0) filtered++;
                    if (camera.TransformName.Length == 0) continue;
                    seated++;
                    InGameAssert.IsTrue(prefab.FindModelTransform(camera.TransformName) != null, what + ": its transform '" + camera.TransformName + "' is on the model");
                }
            }
            InGameAssert.IsTrue(parts > 0, "the mod is loaded and no part carries its camera");
            ParsekLog.Info("TestRunner", string.Format(IC,
                "HullcamCameras read: parts={0} cameras={1} onNamedTransform={2} filtered={3}", parts, cameras, seated, filtered));
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "The mod's own view from a camera on the flown ship stands where Parsek places the same camera, and Parsek's release gives the flight camera back")]
        public IEnumerator TheModsOwnViewStandsWhereParsekPlacesIt()
        {
            Type cameraType = CameraType();
            Vessel ship = FlightGlobals.ActiveVessel;
            if (ship == null || ship.packed || ship.isEVA) InGameAssert.Skip("needs a flown, unpacked ship");
            Part part = ship.parts.Find(p => CountCameras(p, cameraType) > 0);
            if (part == null) InGameAssert.Skip("the flown ship has no HullcamVDS camera");
            PartModule module = null;
            for (int i = 0; module == null; i++)
                if (cameraType.IsInstanceOfType(part.Modules[i])) module = part.Modules[i];

            var bridge = new HullcamBridge();
            WatchMountedCamera camera = bridge.CamerasOfPart(part.partInfo.name)[0];
            Transform parentBefore = FlightCamera.fetch.transform.parent;
            AccessTools.Method(cameraType, "ActivateCamera").Invoke(module, null);
            try
            {
                for (int i = 0; i < 10; i++) yield return null;
                yield return new WaitForEndOfFrame();
                Transform shown = FlightCamera.fetch.transform;
                WatchModeController.MountedPose(part.transform, camera, out Vector3 position, out Quaternion rotation);
                float offM = Vector3.Distance(shown.position, position);
                float turnDeg = Quaternion.Angle(shown.rotation, rotation);
                float fov = FlightCamera.fetch.mainCamera.fieldOfView;
                ParsekLog.Info("TestRunner", string.Format(IC,
                    "HullcamCameras pose: part={0} camera='{1}' offM={2:F4} turnDeg={3:F3} fov={4:F1} parsekFov={5:F1}",
                    part.partInfo.name, camera.Name, offM, turnDeg, fov, camera.FovMax));
                InGameAssert.IsTrue(shown.parent != parentBefore, "the mod took the camera");
                InGameAssert.IsTrue(offM < 0.01f, string.Format(IC, "place off by {0:F4} m", offM));
                InGameAssert.IsTrue(turnDeg < 0.1f, string.Format(IC, "turned by {0:F3} degrees", turnDeg));
                InGameAssert.IsTrue(Math.Abs(fov - camera.FovMax) < 0.1f, string.Format(IC, "lens {0:F1}, Parsek {1:F1}", fov, camera.FovMax));
            }
            finally
            {
                bridge.ReleaseLiveCamera("in-game test");
            }
            yield return null;
            InGameAssert.IsTrue(FlightCamera.fetch.transform.parent == parentBefore, "the flight camera is back on its own parent");
        }
    }
}
