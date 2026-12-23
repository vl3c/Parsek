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
    /// What stock keeps besides them is copies of the place: the space center's own latitude and
    /// longitude, the launch points', and those of its ground stations. They are turned and raised by
    /// the same amount. Reading them from the objects again would be wrong in two ways: launch
    /// points have no object while a scene is changing, and in a flight near another planet the
    /// objects' positions are rounded to hundreds of metres.</para>
    /// </summary>
    internal sealed partial class RaceSitesWorld
    {
        // The log-tag gate reads a tag in the file that uses it.
        private const string MoveTag = "RaceSites";
        private const string CityName = "KSC";

        // How far from its site's centre the Space Center's camera hangs at most.
        private const double CameraReachMeters = 5000.0;

        // The moved space center and its stock numbers; no city while it stands at the stock place.
        private PQSCity city;
        private Vector3 stockRadial;
        private double stockRadiusOffset;
        private float stockFinalAngle;
        private SiteRow standingAt;

        // What rides the space center, so that the way back turns exactly what the way there did.
        private readonly List<PSystemSetup.SpaceCenterFacility.SpawnPoint> launchPoints =
            new List<PSystemSetup.SpaceCenterFacility.SpawnPoint>();
        private readonly List<CommNetHome> stations = new List<CommNetHome>();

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

            // Checked before anything changes, so the copies are turned all or not at all.
            foreach (FieldInfo field in PlaceFields)
                if (field == null)
                    return "place-copy-unreachable";

            CollectPlaces(found);
            stockRadial = found.repositionRadial;
            stockRadiusOffset = found.repositionRadiusOffset;
            stockFinalAngle = found.reorientFinalAngle;
            standingAt = home;
            // From here on there is something to put back.
            city = found;

            SitePlacementMath.TurnEast(stockRadial.x, stockRadial.z, home.LongitudeShift, out double x, out double z);
            PlaceCity(city, new Vector3((float)x, stockRadial.y, (float)z), stockRadiusOffset + home.HeightAboveStockMeters,
                (float)SitePlacementMath.CityAngle(stockFinalAngle, home), home.LongitudeShift, home.HeightAboveStockMeters);
            return null;
        }

        public void MoveHomeBack()
        {
            if (city == null)
                return;
            PQSCity moved = city;
            city = null;
            PlaceCity(moved, stockRadial, stockRadiusOffset, stockFinalAngle, -standingAt.LongitudeShift,
                -standingAt.HeightAboveStockMeters);
        }

        private void PlaceCity(PQSCity city, Vector3 radial, double radiusOffset, float finalAngle,
            double degreesEast, double metersUp)
        {
            city.repositionRadial = radial;
            city.repositionRadiusOffset = radiusOffset;
            city.reorientFinalAngle = finalAngle;
            TurnPlaces(degreesEast, metersUp);
            // Last, because stock reads some of the copies from the objects in it. Needed for the
            // Tracking Station and the editors, which start no terrain.
            city.Orientate();
            ParsekLog.Verbose(MoveTag, string.Format(CultureInfo.InvariantCulture,
                "Space center placed: radial={0:F1},{1:F1},{2:F1} offset={3:F2} angle={4:F4}",
                radial.x, radial.y, radial.z, radiusOffset, finalAngle));
        }

        // Private in stock, which writes each only from the objects.
        private static readonly FieldInfo CenterLatitude = Place(typeof(SpaceCenter), "latitude");
        private static readonly FieldInfo CenterLongitude = Place(typeof(SpaceCenter), "longitude");
        private static readonly FieldInfo CenterNormal = Place(typeof(SpaceCenter), "srfNVector");
        private static readonly FieldInfo StationLongitude = Place(typeof(CommNetHome), "lon");
        private static readonly FieldInfo StationAltitude = Place(typeof(CommNetHome), "alt");
        private static readonly FieldInfo[] PlaceFields =
            { CenterLatitude, CenterLongitude, CenterNormal, StationLongitude, StationAltitude };

        private static FieldInfo Place(Type type, string name)
            => type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);

        private void CollectPlaces(PQSCity city)
        {
            launchPoints.Clear();
            PSystemSetup setup = PSystemSetup.Instance;
            if (setup != null)
                foreach (PSystemSetup.SpaceCenterFacility facility in setup.SpaceCenterFacilityLaunchSites)
                    // A mod may list a launch site that stands elsewhere.
                    if (facility.facilityTransform != null && facility.facilityTransform.IsChildOf(city.transform))
                        launchPoints.AddRange(facility.spawnPoints);
            stations.Clear();
            stations.AddRange(city.GetComponentsInChildren<CommNetHome>(true));
        }

        private void TurnPlaces(double degreesEast, double metersUp)
        {
            foreach (PSystemSetup.SpaceCenterFacility.SpawnPoint point in launchPoints)
            {
                point.longitude = SitePlacementMath.LongitudeEast(point.longitude, degreesEast);
                point.altitude += metersUp;
            }

            SpaceCenter center = SpaceCenter.Instance;
            if (center != null && center.cb != null)
            {
                double longitude = SitePlacementMath.LongitudeEast((double)CenterLongitude.GetValue(center), degreesEast);
                CenterLongitude.SetValue(center, longitude);
                CenterNormal.SetValue(center,
                    center.cb.GetRelSurfaceNVector((double)CenterLatitude.GetValue(center), longitude));
            }

            foreach (CommNetHome station in stations)
            {
                StationLongitude.SetValue(station,
                    SitePlacementMath.LongitudeEast((double)StationLongitude.GetValue(station), degreesEast));
                StationAltitude.SetValue(station, (double)StationAltitude.GetValue(station) + metersUp);
            }
            ParsekLog.Verbose(MoveTag, string.Format(CultureInfo.InvariantCulture,
                "Places turned: east={0:F4} up={1:F1} launchPoints={2} stations={3} center={4}", degreesEast, metersUp,
                launchPoints.Count, stations.Count, center != null ? center.Latitude.ToString("F4", CultureInfo.InvariantCulture) + ","
                    + center.Longitude.ToString("F4", CultureInfo.InvariantCulture) : "none"));
        }

        public bool LowerCamera(SiteRow home)
        {
            double meters = home.HeightAboveStockMeters;
            SpaceCenterCamera2 camera = UnityEngine.Object.FindObjectOfType<SpaceCenterCamera2>();
            // It has a view only once its own Start has run, which sets the height.
            if (camera == null || camera.GetCameraTransform() == null)
                return false;
            // It hangs under the space center and takes the ground's height below itself. Until stock
            // has stood the space center at its site, that is the ground of the stock KSC.
            if (!StandsAt(camera.transform.parent, home))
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

        private static bool StandsAt(Transform part, SiteRow site)
        {
            CelestialBody body = FlightGlobals.GetHomeBody();
            PQS sphere = body != null ? body.pqsController : null;
            if (part == null || sphere == null)
                return false;
            Vector3d at = sphere.transform.InverseTransformPoint(part.position);
            SitePlacementMath.LatLonOf(at.x, at.y, at.z, out double latitude, out double longitude);
            return LaunchAreaGeometry.SurfaceDistanceMeters(latitude, longitude,
                site.CentreLatitude, site.CentreLongitude, sphere.radius) < CameraReachMeters;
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
