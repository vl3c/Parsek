using System;
using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Shows another view on stock's flight cameras for the picture alone. The pose and lens are
    /// written after the frame's camera logic and taken back before the next frame's, so stock's
    /// orbit camera and every Parsek rule that reads it (mode eases, far-watch carries, the exit
    /// restore) run on their own values the whole time. Stock's FlightCamera.LateUpdate also
    /// needs that: it eases from the camera's current local position.
    /// </summary>
    internal sealed class WatchMountedCameraRig
    {
        private struct SavedLens
        {
            public Camera Camera;
            public float Fov;
            public float NearClip;
        }

        private readonly List<SavedLens> lenses = new List<SavedLens>();
        private Transform saved;
        private Vector3 savedPosition;
        private Quaternion savedRotation;
        private FXDepthCamera reentryDepth;

        internal bool Applied { get; private set; }

        /// <summary>Puts the picture at a world pose; false when stock's camera is not there.</summary>
        internal bool Apply(Vector3 position, Quaternion rotation, float fov, float nearClip)
        {
            FlightCamera flightCamera = FlightCamera.fetch;
            if (flightCamera == null || flightCamera.mainCamera == null) return false;
            if (!Applied)
            {
                saved = flightCamera.transform;
                savedPosition = saved.localPosition;
                savedRotation = saved.localRotation;
                lenses.Clear();
                for (int i = 0; flightCamera.cameras != null && i < flightCamera.cameras.Length; i++)
                    SaveLens(flightCamera.cameras[i]);
                ScaledCamera scaled = ScaledCamera.Instance;
                if (scaled != null)
                {
                    SaveLens(scaled.cam);
                    SaveLens(scaled.galaxyCamera);
                }
                // Stock's reentry cameras take FlightCamera.FieldOfView, the orbit camera's lens.
                SaveLens(FXCamera.Instance != null ? FXCamera.Instance.GetComponent<Camera>() : null);
                if (reentryDepth == null)
                    reentryDepth = flightCamera.GetComponentInChildren<FXDepthCamera>(true);
                SaveLens(reentryDepth != null ? reentryDepth.depthCamera : null);
                Applied = true;
            }
            saved.position = position;
            saved.rotation = rotation;
            for (int i = 0; i < lenses.Count; i++)
                lenses[i].Camera.fieldOfView = fov;
            flightCamera.mainCamera.nearClipPlane = nearClip;
            PlaceScaledCamera();
            return true;
        }

        /// <summary>
        /// The planets' and the sky's cameras for the pose on the flight camera now: the two lines
        /// of stock's ScaledCamera.LateUpdate, which ran before the pose was written. The sky's
        /// camera keeps its turn against the planets' one.
        /// </summary>
        private static void PlaceScaledCamera()
        {
            ScaledCamera scaled = ScaledCamera.Instance;
            if (scaled == null || !scaled.tgtRef) return;
            Transform planets = scaled.transform;
            Transform sky = scaled.galaxyCamera != null ? scaled.galaxyCamera.transform : null;
            bool turnSky = sky != null && !sky.IsChildOf(planets);
            Quaternion skyTurn = turnSky ? Quaternion.Inverse(planets.rotation) * sky.rotation : Quaternion.identity;
            planets.position = ScaledSpace.LocalToScaledSpace(scaled.tgtRef.position);
            planets.localRotation = scaled.tgtRef.rotation;
            if (turnSky)
                sky.rotation = planets.rotation * skyTurn;
        }

        private void SaveLens(Camera camera)
        {
            if (camera == null) return;
            for (int i = 0; i < lenses.Count; i++)
                if (lenses[i].Camera == camera) return;
            lenses.Add(new SavedLens { Camera = camera, Fov = camera.fieldOfView, NearClip = camera.nearClipPlane });
        }

        /// <summary>Puts stock's own pose and lens back; nothing when they are in place.</summary>
        internal void Restore()
        {
            if (!Applied) return;
            Applied = false;
            if (saved != null)
            {
                saved.localPosition = savedPosition;
                saved.localRotation = savedRotation;
            }
            saved = null;
            for (int i = 0; i < lenses.Count; i++)
            {
                Camera camera = lenses[i].Camera;
                if (camera == null) continue;
                camera.fieldOfView = lenses[i].Fov;
                camera.nearClipPlane = lenses[i].NearClip;
            }
            lenses.Clear();
            PlaceScaledCamera();
        }
    }

    /// <summary>Takes the mounted view back before any other script's first step of a frame.</summary>
    [DefaultExecutionOrder(-10000)]
    internal sealed class WatchMountedCameraFrameStart : MonoBehaviour
    {
        internal Action Run;

        private void FixedUpdate() { if (Run != null) Run(); }

        private void Update() { if (Run != null) Run(); }
    }

    /// <summary>
    /// Writes the mounted view after the frame's camera and ghost placement, and ahead of the
    /// replayed reentry flames' cameras (GhostAeroFxRenderer, order 10000), which copy its lens.
    /// </summary>
    [DefaultExecutionOrder(9000)]
    internal sealed class WatchMountedCameraFrameEnd : MonoBehaviour
    {
        internal Action Run;

        private void LateUpdate() { if (Run != null) Run(); }
    }
}
