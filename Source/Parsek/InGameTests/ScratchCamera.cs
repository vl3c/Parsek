using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>Scratch flight branch only, never merged: where the Space Center camera's carrier stands
    /// around a change from one Space Center to another. Changes nothing.</summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public class ScratchCamera : MonoBehaviour
    {
        private const string Tag = "ScratchCamera";
        private static Transform pivot;
        private int framesLeft;
        private int frame;

        public void Start()
        {
            DontDestroyOnLoad(gameObject);
            GameEvents.onGameSceneLoadRequested.Add(OnRequest);
            GameEvents.onLevelWasLoaded.Add(OnLoaded);
        }

        public void OnDestroy()
        {
            GameEvents.onGameSceneLoadRequested.Remove(OnRequest);
            GameEvents.onLevelWasLoaded.Remove(OnLoaded);
        }

        private void OnRequest(GameScenes scene)
        {
            Write("request " + scene, true);
            frame = 0;
            framesLeft = 3;
        }

        private void OnLoaded(GameScenes scene)
        {
            Write("loaded " + scene, true);
            frame = 0;
            framesLeft = scene == GameScenes.SPACECENTER ? 40 : 0;
        }

        public void LateUpdate()
        {
            if (framesLeft <= 0)
                return;
            framesLeft--;
            Write("frame " + ++frame, frame == 12);
        }

        private static void Write(string when, bool all)
        {
            CelestialBody world = FlightGlobals.GetHomeBody();
            if (world == null || world.pqsController == null)
                return;
            var camera = FindObjectOfType<SpaceCenterCamera2>();
            if (camera != null && camera.transform.parent != null)
                pivot = camera.transform.parent;
            PQSCity city = null;
            foreach (PQSCity c in world.pqsController.GetComponentsInChildren<PQSCity>(true))
                if (c.name == "KSC")
                    city = c;
            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                "{0}: f={1} ut={2:F1} bodyAngle={3:F4} inverse={4} locked={5} camera={6} camLocal={7} view={8} | pivot {9} | city {10} up={11:F3}",
                when, Time.frameCount, Planetarium.fetch != null ? Planetarium.GetUniversalTime() : -1.0, world.rotationAngle, world.inverseRotation,
                InputLockManager.IsLocked(ControlTypes.CAMERACONTROLS), camera != null,
                camera != null ? camera.transform.localPosition.ToString("F1") : "-",
                camera != null && camera.GetCameraTransform() != null
                    ? Place(world, camera.GetCameraTransform().position) + camera.GetCameraTransform().localPosition.ToString("F1") : "-",
                pivot != null ? Describe(world, pivot, city) : "none", city != null ? Place(world, city.transform.position) : "none",
                city != null ? Vector3.Angle(city.transform.up, world.GetSurfaceNVector(world.GetLatitude(city.transform.position),
                    world.GetLongitude(city.transform.position))) : -1f));
            if (!all)
                return;
            foreach (SurfaceObject o in Resources.FindObjectsOfTypeAll<SurfaceObject>())
                ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                    "{0}: surfaceObject '{1}' popped={2} remembers={3:F5},{4:F5},{5:F1} parts={6} {7}", when, Path(o.transform), o.IsPopped,
                    o.latitude, o.longitude, o.altitude, o.GetComponentsInChildren<Renderer>(true).Length, Describe(world, o.transform, city)));
        }

        private static string Describe(CelestialBody world, Transform t, PQSCity city)
        {
            Vector3 normal = world.GetSurfaceNVector(world.GetLatitude(t.position), world.GetLongitude(t.position));
            return "'" + Path(t) + "' at " + Place(world, t.position) + " tilt=" + Vector3.Angle(t.up, normal).ToString("F3", CultureInfo.InvariantCulture)
                + " local=" + t.localPosition.ToString("F1")
                + (city != null ? " inCity=" + city.transform.InverseTransformPoint(t.position).ToString("F1") : "");
        }

        private static string Place(CelestialBody world, Vector3d at)
        {
            world.GetLatLonAlt(at, out double latitude, out double longitude, out double altitude);
            return string.Format(CultureInfo.InvariantCulture, "{0:F5},{1:F5},{2:F1}", latitude, longitude, altitude);
        }

        private static string Path(Transform t)
        {
            var names = new List<string>();
            for (; t != null; t = t.parent)
                names.Insert(0, t.name);
            return string.Join("/", names.ToArray());
        }
    }
}
