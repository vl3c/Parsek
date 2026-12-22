using System;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Follows the running game's space center: where the KSC launch pad and runway spawn points
    /// stand on the home world now. KSC Switcher moves the whole KSC on a loaded game and again
    /// when the player picks another site, and a planet pack places it elsewhere for good; both
    /// move the scenery the spawn points hang on, so the position is read from there.
    ///
    /// <para>The stock latitude / longitude cached on a spawn point is not used: stock refreshes it
    /// only when the building changes level (<c>PSystemSetup.onUpgradeableObjLevelChange</c>,
    /// decompiled KSP 1.12.5), so it keeps the old spot after a move. The spawn transform is
    /// composed up to the planet's surface sphere instead (a frame fixed to the planet), which
    /// stays accurate to centimetres wherever the floating origin is.</para>
    ///
    /// <para>While both points are within <see cref="KeepStockWithinMeters"/> of the stock
    /// constants the answer is <see cref="HomeSpaceCenter.Stock"/> itself, so an unmoved KSC behaves
    /// exactly as before. Read at most once per frame; headless it is always stock.</para>
    /// </summary>
    internal static class LiveHomeSpaceCenter
    {
        internal const string Tag = "HomeSpaceCenter";

        /// <summary>
        /// A pad and runway this close to the stock constants are the unmoved KSC. Wider than the
        /// 50 m circles because the runway constant sits tens of metres from the spawn point.
        /// </summary>
        internal const double KeepStockWithinMeters = 500.0;

        /// <summary>A re-read that moved less than this is the same position (float noise).</summary>
        internal const double SamePositionMeters = 2.0;

        /// <summary>Frames to wait after a read that found no spawn point.</summary>
        private const int RetryFrames = 60;

        private static HomeSpaceCenter current = HomeSpaceCenter.Stock;
        private static int lastVersion;
        private static int nextReadFrame = int.MinValue;

        /// <summary>One read of the game: degrees on the home world, NaN when not found.</summary>
        internal struct Reading
        {
            public double PadLatitude;
            public double PadLongitude;
            public double RunwayLatitude;
            public double RunwayLongitude;
            public double BodyRadius;
        }

        /// <summary>Test seam: replaces <see cref="Current"/>.</summary>
        internal static Func<HomeSpaceCenter> CurrentOverrideForTesting;

        /// <summary>The home space center in effect: where the game's own pad and runway are.</summary>
        internal static HomeSpaceCenter Current
        {
            get
            {
                Func<HomeSpaceCenter> provider = CurrentOverrideForTesting;
                return provider != null ? provider() : Read();
            }
        }

        private static HomeSpaceCenter Read()
        {
            PSystemSetup setup = PSystemSetup.Instance;
            if (object.ReferenceEquals(setup, null))
                return current;
            int frame = ReadFrameCountCore();
            // A frame count behind the last one is a new process or a reset; read again.
            if (frame < nextReadFrame && nextReadFrame - frame <= RetryFrames)
                return current;
            if (!TryReadGameCore(setup, out Reading reading))
            {
                nextReadFrame = frame + RetryFrames;
                return current;
            }
            nextReadFrame = frame + 1;
            Apply(reading);
            return current;
        }

        /// <summary>Takes one reading: updates <c>current</c> and logs when the position changed.</summary>
        internal static HomeSpaceCenter Apply(Reading reading)
        {
            HomeSpaceCenter resolved = Resolve(reading, current, lastVersion + 1);
            if (object.ReferenceEquals(resolved, current))
                return current;
            if (resolved.Version > lastVersion)
                lastVersion = resolved.Version;
            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                "Home space center {0}: pad={1:F4},{2:F4} runway={3:F4},{4:F4} version={5} was={6}",
                resolved.Version == 0 ? "at the stock position" : "moved",
                resolved.PadLatitude, resolved.PadLongitude,
                resolved.RunwayThresholdLatitude, resolved.RunwayThresholdLongitude,
                resolved.Version, current.Version));
            current = resolved;
            return current;
        }

        /// <summary>
        /// Pure: the home space center for one reading. No pad position keeps
        /// <paramref name="previous"/>; a missing runway leaves that circle empty (NaN is inside
        /// no circle) on a moved KSC and is ignored on an unmoved one.
        /// </summary>
        internal static HomeSpaceCenter Resolve(Reading r, HomeSpaceCenter previous, int newVersion)
        {
            if (double.IsNaN(r.PadLatitude) || double.IsNaN(r.PadLongitude)
                || double.IsNaN(r.BodyRadius) || r.BodyRadius <= 0.0)
                return previous;
            bool haveRunway = !double.IsNaN(r.RunwayLatitude) && !double.IsNaN(r.RunwayLongitude);
            if (IsWithin(r, HomeSpaceCenter.Stock, haveRunway, KeepStockWithinMeters))
                return HomeSpaceCenter.Stock;
            bool previousHasRunway = !double.IsNaN(previous.RunwayThresholdLatitude);
            if (previous.Version != 0 && previousHasRunway == haveRunway
                && IsWithin(r, previous, haveRunway, SamePositionMeters))
                return previous;
            return new HomeSpaceCenter(
                r.PadLatitude, r.PadLongitude,
                haveRunway ? r.RunwayLatitude : double.NaN,
                haveRunway ? r.RunwayLongitude : double.NaN,
                newVersion);
        }

        private static bool IsWithin(Reading r, HomeSpaceCenter home, bool withRunway, double meters)
        {
            double pad = LaunchAreaGeometry.SurfaceDistanceMeters(
                r.PadLatitude, r.PadLongitude, home.PadLatitude, home.PadLongitude, r.BodyRadius);
            if (!(pad < meters))
                return false;
            if (!withRunway)
                return true;
            double runway = LaunchAreaGeometry.SurfaceDistanceMeters(
                r.RunwayLatitude, r.RunwayLongitude,
                home.RunwayThresholdLatitude, home.RunwayThresholdLongitude, r.BodyRadius);
            return runway < meters;
        }

        /// <summary>
        /// Pure: latitude / longitude of a point in the surface sphere's own frame, the inverse of
        /// stock's <c>CelestialBody.GetRelSurfaceNVector</c> axes (y is the pole, x is longitude 0,
        /// z is longitude 90 east). NaN for the centre.
        /// </summary>
        internal static void SphereLocalToLatLon(
            double x, double y, double z, out double latitude, out double longitude)
        {
            double r = Math.Sqrt(x * x + y * y + z * z);
            if (!(r > 0.0) || double.IsInfinity(r))
            {
                latitude = double.NaN;
                longitude = double.NaN;
                return;
            }
            latitude = Math.Asin(Math.Max(-1.0, Math.Min(1.0, y / r))) * 180.0 / Math.PI;
            longitude = Math.Atan2(z, x) * 180.0 / Math.PI;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int ReadFrameCountCore() => Time.frameCount;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TryReadGameCore(PSystemSetup setup, out Reading reading)
        {
            reading = new Reading
            {
                PadLatitude = double.NaN, PadLongitude = double.NaN,
                RunwayLatitude = double.NaN, RunwayLongitude = double.NaN,
                BodyRadius = double.NaN,
            };
            PSystemSetup.SpaceCenterFacility[] facilities = setup.SpaceCenterFacilities;
            if (facilities == null)
                return false;
            for (int i = 0; i < facilities.Length; i++)
            {
                PSystemSetup.SpaceCenterFacility f = facilities[i];
                if (f == null)
                    continue;
                bool pad = string.Equals(f.name, "LaunchPad", StringComparison.Ordinal);
                if (!pad && !string.Equals(f.name, "Runway", StringComparison.Ordinal))
                    continue;
                if (f.hostBody == null || !f.hostBody.isHomeWorld
                    || !TryReadFirstSpawnPoint(f, out double lat, out double lon))
                    continue;
                reading.BodyRadius = f.hostBody.Radius;
                if (pad)
                {
                    reading.PadLatitude = lat;
                    reading.PadLongitude = lon;
                }
                else
                {
                    reading.RunwayLatitude = lat;
                    reading.RunwayLongitude = lon;
                }
            }
            return !double.IsNaN(reading.PadLatitude);
        }

        private static bool TryReadFirstSpawnPoint(
            PSystemSetup.SpaceCenterFacility facility, out double latitude, out double longitude)
        {
            latitude = double.NaN;
            longitude = double.NaN;
            if (facility.spawnPoints == null || facility.spawnPoints.Length == 0
                || facility.spawnPoints[0] == null)
                return false;
            return TryReadSpawnPoint(facility, facility.spawnPoints[0], out latitude, out longitude);
        }

        /// <summary>
        /// Latitude / longitude of a facility's spawn point, summed up from the transforms below its
        /// planet's surface sphere. Never read off <c>Transform.position</c> (nor off the position a
        /// spawn point stores, which is read off it): world positions are floats from the floating
        /// origin, one step is 1 to 2 km at Duna's distance, and a mod registers its sites at the
        /// main menu, with the origin at the KSC. False when the spawn point is not built under
        /// that sphere.
        /// </summary>
        internal static bool TryReadSpawnPoint(
            PSystemSetup.SpaceCenterFacility facility, PSystemSetup.SpaceCenterFacility.SpawnPoint spawnPoint,
            out double latitude, out double longitude)
        {
            latitude = double.NaN;
            longitude = double.NaN;
            if (facility.facilityTransform == null || facility.facilityPQS == null)
                return false;
            Transform sphere = facility.facilityPQS.transform;
            Transform t = spawnPoint.GetSpawnPointTransform();
            if (t == null)
                return false;
            // Every step below the surface sphere is a few kilometres at most, so only the last
            // addition carries the planet's radius.
            Vector3d p = Vector3d.zero;
            while (t != null && t != sphere)
            {
                Vector3 scaled = Vector3.Scale(t.localScale, (Vector3)p);
                p = (Vector3d)t.localPosition + (Vector3d)(t.localRotation * scaled);
                t = t.parent;
            }
            if (t == null)
                return false;
            SphereLocalToLatLon(p.x, p.y, p.z, out latitude, out longitude);
            return !double.IsNaN(latitude);
        }

        internal static void ResetForTesting()
        {
            CurrentOverrideForTesting = null;
            current = HomeSpaceCenter.Stock;
            lastVersion = 0;
            nextReadFrame = int.MinValue;
        }
    }
}
