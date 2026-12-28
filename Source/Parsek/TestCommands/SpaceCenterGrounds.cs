using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.TestCommands
{
    /// <summary>Finds the space center's own ground beside the launch pad, for tests that set a craft down there. The shapes
    /// have to be loaded, so a flight has to be near.</summary>
    internal static class SpaceCenterGrounds
    {
        /// <summary>The level place nearest to the pad whose ground stock calls "KSC", wherever the space center stands.</summary>
        /// <param name="seen">For the log: the tags of the ground around the pad and how far the place is.</param>
        internal static bool TryFind(CelestialBody world, double padLatitude, double padLongitude, double padAltitude,
            out double latitude, out double longitude, out double altitude, out string seen)
        {
            const double step = 40.0, reach = 1000.0, half = 6.0;
            double degreesPerMeter = 180.0 / (Math.PI * world.Radius);
            var tags = new SortedDictionary<string, int>(StringComparer.Ordinal);
            double nearest = double.MaxValue;
            latitude = longitude = altitude = double.NaN;
            for (double north = -reach; north <= reach; north += step)
                for (double east = -reach; east <= reach; east += step)
                {
                    double la = padLatitude + north * degreesPerMeter, lo = padLongitude + east * degreesPerMeter;
                    string tag = GroundTag(world, la, lo, padAltitude, out double at);
                    if (tag == null)
                        continue;
                    tags.TryGetValue(tag, out int n);
                    tags[tag] = n + 1;
                    double meters = Math.Sqrt(north * north + east * east);
                    if (meters < 80.0 || meters >= nearest || Vessel.GetLandedAtString(tag) != "KSC")
                        continue;
                    bool level = true;
                    foreach (double[] beside in new[] { new[] { half, 0.0 }, new[] { -half, 0.0 }, new[] { 0.0, half }, new[] { 0.0, -half } })
                        level &= GroundTag(world, la + beside[0] * degreesPerMeter, lo + beside[1] * degreesPerMeter, padAltitude,
                            out double besideAt) == tag && Math.Abs(besideAt - at) < 0.1;
                    if (!level)
                        continue;
                    nearest = meters;
                    latitude = la;
                    longitude = lo;
                    altitude = at;
                }
            var counts = new List<string>();
            foreach (KeyValuePair<string, int> tag in tags)
                counts.Add(tag.Key + "=" + tag.Value);
            bool found = nearest < double.MaxValue;
            seen = "ground tags within " + reach.ToString("F0", CultureInfo.InvariantCulture) + " m of the pad: " + string.Join(" ", counts.ToArray())
                + " chosen=" + (found ? nearest.ToString("F1", CultureInfo.InvariantCulture) + " m away" : "none");
            return found;
        }

        private static string GroundTag(CelestialBody world, double latitude, double longitude, double padAltitude, out double altitude)
        {
            altitude = double.NaN;
            Vector3 from = world.GetWorldSurfacePosition(latitude, longitude, padAltitude + 200.0);
            Vector3 down = ((Vector3)(world.position - (Vector3d)from)).normalized;
            if (!Physics.Raycast(from, down, out RaycastHit hit, 400f, 1 << 15))
                return null;
            altitude = world.GetAltitude(hit.point);
            return hit.collider.tag;
        }
    }
}
