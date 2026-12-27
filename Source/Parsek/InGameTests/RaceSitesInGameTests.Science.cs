using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Science at the player's own site (multiplayer R2-09, design 7.3). Stock names the place a craft stands
    /// at after the tag of the shape it stands on (decompiled KSP 1.12.5, <c>Part.LandedCollisionChecks</c>,
    /// <c>Part.OnTriggerEnter</c>), and an experiment takes that name for its biome before it asks the
    /// biome map (<c>ModuleScienceExperiment</c>). The tags ride the space center's own shapes, so its pad
    /// and its grounds keep their names wherever it stands, and a scenery copy, on which <c>CopiesPresent</c>
    /// finds no tag and no trigger, gives none. What only the map answers, such as flying low over the
    /// space center, is the site's own ground.
    /// </summary>
    public partial class RaceSitesInGameTests
    {
        [InGameTest(Category = "RaceSitesFlight", Scene = GameScenes.FLIGHT,
            Description = "In a race save a craft on the launch pad and on the grounds of the player's own site is at "
                + "'LaunchPad' and at 'KSC', as at the stock space center.")]
        public IEnumerator HomeMiniBiomes()
        {
            if (!RaceGate.HasRaceMark)
            {
                InGameAssert.Skip("requires a race save");
                yield break;
            }
            CelestialBody world = FlightGlobals.GetHomeBody();
            yield return WaitForCraft();
            Vessel craft = FlightGlobals.ActiveVessel;
            InGameAssert.IsTrue(craft != null && !craft.packed && craft.LandedOrSplashed, "a landed craft");
            // How far the craft's own point lies above what it stands on.
            float below = 0f;
            Vector3 up = ((Vector3)(craft.GetWorldPos3D() - world.position)).normalized;
            foreach (RaycastHit hit in Physics.RaycastAll(craft.GetWorldPos3D(), -up, 100f, 1 << 15))
                if (below == 0f || hit.distance < below)
                    below = hit.distance;
            InGameAssert.IsTrue(below > 0f, "the ground under the craft");

            world.GetLatLonAlt(LaunchPad.spawnPoints[0].GetSpawnPointTransform().position,
                out double padLatitude, out double padLongitude, out double padAltitude);
            double off = LaunchAreaGeometry.SurfaceDistanceMeters(padLatitude, padLongitude,
                HomeSite.PadLatitude, HomeSite.PadLongitude, world.Radius);
            InGameAssert.IsTrue(off < LaunchPointBesideMeters, "the launch pad is " + F(off) + " m from the player's own site");
            yield return SetDown(craft, padLatitude, padLongitude, padAltitude + below);
            string onPad = PlaceName(world, craft, "pad");

            InGameAssert.IsTrue(FindGrounds(world, padLatitude, padLongitude, padAltitude,
                out double latitude, out double longitude, out double altitude), "level ground of the space center near the pad");
            yield return SetDown(craft, latitude, longitude, altitude + below);
            string onGrounds = PlaceName(world, craft, "grounds");

            InGameAssert.AreEqual("LaunchPad", onPad, "the place of a craft on the home pad");
            InGameAssert.AreEqual("KSC", onGrounds, "the place of a craft on the home site's grounds");
        }

        private static string PlaceName(CelestialBody world, Vessel craft, string where)
        {
            InGameAssert.IsTrue(craft != null && craft.LandedOrSplashed, "the craft stands on the " + where);
            string name = Vessel.GetLandedAtString(craft.landedAt);
            ParsekLog.Info(Tag, "HomeMiniBiomes: home=" + HomeSite.SiteSlot + " " + where + " landedAt='" + craft.landedAt + "' biome='"
                + name + "' map='" + ScienceUtil.GetExperimentBiome(world, craft.latitude, craft.longitude) + "' parts=" + craft.parts.Count);
            return name;
        }

        /// <summary>The level place nearest to the pad whose ground stock calls "KSC".</summary>
        private static bool FindGrounds(CelestialBody world, double padLatitude, double padLongitude, double padAltitude,
            out double latitude, out double longitude, out double altitude)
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
            ParsekLog.Info(Tag, "HomeMiniBiomes: ground tags within " + F(reach) + " m of the pad: " + string.Join(" ", counts.ToArray())
                + " chosen=" + F(nearest) + " m away");
            return nearest < double.MaxValue;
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
