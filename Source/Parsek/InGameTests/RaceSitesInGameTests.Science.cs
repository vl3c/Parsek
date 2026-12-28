using System;
using System.Collections;
using Parsek.TestCommands;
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

            bool found = SpaceCenterGrounds.TryFind(world, padLatitude, padLongitude, padAltitude,
                out double latitude, out double longitude, out double altitude, out string seen);
            ParsekLog.Info(Tag, "HomeMiniBiomes: " + seen);
            InGameAssert.IsTrue(found, "level ground of the space center near the pad");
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
    }
}
