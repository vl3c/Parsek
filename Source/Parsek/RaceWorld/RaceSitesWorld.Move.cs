using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using CommNet;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// This file: the working space center itself, stock's own object with everything on it, stood at
    /// another site and back.
    ///
    /// <para>Only the three numbers stock places it by are changed. Stock places it from them again
    /// whenever it starts Kerbin's terrain (<c>PQSCity.OnPostSetup</c>), so the next scene builds
    /// around the new place, and writing the old numbers back puts it back to the bit (spike S4b).
    /// What stock keeps besides them is copies of the place, each read once: the space center's own
    /// latitude and longitude, the launch points', and those of its ground stations. They are read
    /// again here and, because launch points come and go with their scene, once more in the
    /// built scene.</para>
    /// </summary>
    internal sealed partial class RaceSitesWorld
    {
        // The log-tag gate reads a tag in the file that uses it.
        private const string MoveTag = "RaceSites";
        private const string CityName = "KSC";

        // The moved space center and its stock numbers; no city while it stands at the stock place.
        private PQSCity city;
        private Vector3 stockRadial;
        private double stockRadiusOffset;
        private float stockFinalAngle;

        // The space center moved, here or back, and no built scene has read its places since.
        private bool placesStale;

        public string MoveHome(SiteRow home)
        {
            CelestialBody world = FlightGlobals.GetHomeBody();
            PQS sphere = world != null ? world.pqsController : null;
            PQSCity found = FindCity(sphere);
            if (found == null)
                return "no-space-center";
            // Any other way of placing it does not follow the three numbers.
            if (!found.repositionToSphere || found.repositionToSphereSurface || !found.reorientToSphere
                || found.randomizeOnSphere || found.reorientInitialUp != Vector3.up)
                return "space-center-placed-another-way";

            city = found;
            stockRadial = found.repositionRadial;
            stockRadiusOffset = found.repositionRadiusOffset;
            stockFinalAngle = found.reorientFinalAngle;

            SitePlacementMath.TurnEast(stockRadial.x, stockRadial.z, home.LongitudeShift, out double x, out double z);
            PlaceCity(new Vector3((float)x, stockRadial.y, (float)z), stockRadiusOffset + home.HeightAboveStockMeters,
                (float)SitePlacementMath.CityAngle(stockFinalAngle, home));
            return null;
        }

        public void MoveHomeBack()
        {
            if (city == null)
                return;
            PlaceCity(stockRadial, stockRadiusOffset, stockFinalAngle);
            city = null;
        }

        private void PlaceCity(Vector3 radial, double radiusOffset, float finalAngle)
        {
            placesStale = true;
            // First of all the numbers: with them right, the next terrain start puts right what
            // breaks below.
            city.repositionRadial = radial;
            city.repositionRadiusOffset = radiusOffset;
            city.reorientFinalAngle = finalAngle;
            // The Tracking Station and the editors start no terrain.
            city.Orientate();
            ParsekLog.Verbose(MoveTag, string.Format(CultureInfo.InvariantCulture,
                "Space center placed: radial={0:F1},{1:F1},{2:F1} offset={3:F2} angle={4:F4}",
                radial.x, radial.y, radial.z, radiusOffset, finalAngle));
            ReadPlaces(city, "request");
        }

        public void RereadPlaces(string scene)
        {
            // While it is away, in every scene: stock reads some of them again on its own, and a
            // launch point it could not find then stays unset.
            if (!placesStale && city == null)
                return;
            CelestialBody world = FlightGlobals.GetHomeBody();
            PQSCity standing = city != null ? city : FindCity(world != null ? world.pqsController : null);
            if (standing != null && ReadPlaces(standing, scene))
                placesStale = false;
        }

        /// <summary>Reads every copy of the place again; false when a launch point has no object yet.</summary>
        private static bool ReadPlaces(PQSCity standing, string when)
        {
            int read = 0, missing = 0;
            PSystemSetup setup = PSystemSetup.Instance;
            if (setup != null)
                foreach (PSystemSetup.SpaceCenterFacility facility in setup.SpaceCenterFacilityLaunchSites)
                    foreach (PSystemSetup.SpaceCenterFacility.SpawnPoint point in facility.spawnPoints)
                    {
                        // Stock marks a point it cannot find as having no place.
                        if (facility.facilityTransform == null
                            || facility.facilityTransform.Find(point.spawnTransformURL) == null)
                        {
                            missing++;
                            continue;
                        }
                        point.SetSpawnPointLatLonAlt();
                        read++;
                    }

            SpaceCenter center = SpaceCenter.Instance;
            // Stock's own reader; it does nothing else.
            if (center != null)
                center.Start();

            int stations = 0;
            foreach (CommNetHome station in standing.GetComponentsInChildren<CommNetHome>(true))
            {
                ReadStation(station);
                stations++;
            }
            ParsekLog.Verbose(MoveTag, string.Format(CultureInfo.InvariantCulture,
                "Places read: when={0} launchPoints={1} missing={2} stations={3} center={4}", when, read, missing, stations,
                center != null ? center.Latitude.ToString("F4", CultureInfo.InvariantCulture) + ","
                    + center.Longitude.ToString("F4", CultureInfo.InvariantCulture) : "none"));
            return missing == 0 && read > 0;
        }

        // Stock reads a ground station's place when a network is built (CommNetHome.CreateNode) and
        // keeps it in fields only its own class can reach.
        private static void ReadStation(CommNetHome station)
        {
            CelestialBody world = station.GetComponentInParent<CelestialBody>();
            Transform at = station.nodeTransform != null ? station.nodeTransform : station.transform;
            world.GetLatLonAlt(at.position, out double latitude, out double longitude, out double altitude);
            WriteStation(station, "lat", latitude);
            WriteStation(station, "lon", longitude);
            WriteStation(station, "alt", altitude);
        }

        private static void WriteStation(CommNetHome station, string name, double value)
        {
            FieldInfo field = typeof(CommNetHome).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            if (field == null)
                throw new MissingFieldException(nameof(CommNetHome), name);
            field.SetValue(station, value);
        }

        public bool LowerCamera(double meters)
        {
            SpaceCenterCamera2 camera = UnityEngine.Object.FindObjectOfType<SpaceCenterCamera2>();
            // It has a view only once its own Start has run, which sets the height.
            if (camera == null || camera.GetCameraTransform() == null)
                return false;
            camera.altitudeInitial -= (float)meters;
            camera.ResetCamera();
            // Its own update does not run while a dialog holds the camera, as the one after a
            // recovery does, and would leave the view up there until the player closes it.
            MethodInfo place = typeof(SpaceCenterCamera2).GetMethod("UpdateTransform",
                BindingFlags.Instance | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
            if (place != null)
                place.Invoke(camera, null);
            Vector3 at = camera.transform.localPosition;
            ParsekLog.Info(MoveTag, string.Format(CultureInfo.InvariantCulture,
                "Space Center camera lowered: by={0:F1} to={1:F2} at={2:F1},{3:F1},{4:F1} placed={5}",
                meters, camera.altitudeInitial, at.x, at.y, at.z, place != null));
            return true;
        }

        private static PQSCity FindCity(PQS sphere)
        {
            if (sphere != null)
                foreach (PQSCity candidate in sphere.GetComponentsInChildren<PQSCity>(true))
                    if (candidate.name == CityName)
                        return candidate;
            return null;
        }
    }
}
