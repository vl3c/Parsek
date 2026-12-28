using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Category <c>RaceAnomalies</c> (multiplayer R7-15, design 7.9 "Extra entries"): only the running game knows where stock's
    /// anomalies stand. Hosted by RACE-54, which runs it in two players' saves.
    /// </summary>
    public class RaceAnomaliesInGameTests
    {
        private const string Tag = "RaceAnomalies";
        /// <summary>Stock counts an anomaly from up to 2,250 m away.</summary>
        private const double BesideMeters = 10000;

        [InGameTest(Category = "RaceAnomalies", Scene = GameScenes.SPACECENTER,
            Description = "R7-15: a race save has the seed that its race id gives, and Kerbin's green monolith stands where stock draws it with that seed")]
        public void GreenMonolithWhereTheRaceDrawsIt()
        {
            RaceLink link = RaceLinkOrSkip();
            if (link == null)
                return;
            InGameAssert.AreEqual(RaceIds.GameSeed(link.RaceId), HighLogic.CurrentGame.Seed, "the seed of the game");
            CelestialBody home = FlightGlobals.GetHomeBody();
            // On another world stock places it when that world's ground is first made; this scene only shows the draw.
            foreach (CelestialBody world in new[] { home }.Concat(home.orbitingBodies))
            {
                PQSCity green = Things(world).OfType<PQSCity>().FirstOrDefault(city => city.randomizeOnSphere);
                if (green == null)
                    continue;
                double latitude, longitude, height, drawnLatitude = 0, drawnLongitude = 0;
                world.GetLatLonAlt(green.transform.position, out latitude, out longitude, out height);
                world.GetRandomLatitudeAndLongitude(ref drawnLatitude, ref drawnLongitude, false, false, new KSPRandom(PQSCity.GetPQSCitySeed(green)));
                double off = Apart(world, latitude, longitude, drawnLatitude, drawnLongitude);
                ParsekLog.Info(Tag, "GreenMonolith: world=" + world.name + " seed=" + HighLogic.CurrentGame.Seed.ToString(CultureInfo.InvariantCulture)
                    + " drawn=" + F(drawnLatitude, "F3") + "," + F(drawnLongitude, "F3") + " stands=" + F(latitude, "F3") + "," + F(longitude, "F3")
                    + " off=" + F(off, "F0"));
                if (world == home)
                    InGameAssert.IsTrue(off < 500, "Kerbin's green monolith stands " + F(off, "F0") + " m from where this race draws it");
            }
        }

        [InGameTest(Category = "RaceAnomalies", Scene = GameScenes.SPACECENTER,
            Description = "R7-15: every anomaly of Kerbin's row is on the planet, and none of them stands beside one of the four space centers, so no player has the entry at the door")]
        public void NoAnomalyBesideASpaceCenter()
        {
            if (RaceLinkOrSkip() == null)
                return;
            CelestialBody home = FlightGlobals.GetHomeBody();
            string prefix = "POI" + home.name;
            var ids = new HashSet<string>(LadderStandard1.Rows.Single(row => row.Id == home.name + "/" + LadderAchievements.Anomaly).StockIds);
            var problems = new List<string>();
            foreach (SiteRow site in SiteTable.Get(RaceFormat.SiteTableKerbinEquator1))
            {
                string nearest = null;
                double nearestMeters = double.MaxValue;
                foreach (PQSSurfaceObject thing in Things(home))
                {
                    var city = thing as PQSCity;
                    // The green one is drawn anew in every race.
                    if (!ids.Contains(prefix + thing.gameObject.name) || (city != null && city.randomizeOnSphere))
                        continue;
                    double latitude, longitude, height;
                    home.GetLatLonAlt(thing.transform.position, out latitude, out longitude, out height);
                    double meters = Apart(home, latitude, longitude, site.PadLatitude, site.PadLongitude);
                    if (meters >= nearestMeters)
                        continue;
                    nearestMeters = meters;
                    nearest = thing.gameObject.name;
                }
                ParsekLog.Info(Tag, "NearestAnomaly: slot=" + site.SiteSlot + " name=" + nearest + " meters=" + F(nearestMeters, "F0"));
                if (nearestMeters < BesideMeters)
                    problems.Add(nearest + " is " + F(nearestMeters, "F0") + " m from the pad of site " + site.SiteSlot);
            }
            var there = new HashSet<string>(Things(home).Select(thing => prefix + thing.gameObject.name));
            problems.AddRange(ids.Where(id => !there.Contains(id)).Select(id => id + " is not on the planet"));
            InGameAssert.IsTrue(problems.Count == 0, string.Join("; ", problems.ToArray()));
        }

        private static RaceLink RaceLinkOrSkip()
        {
            RaceLink link = RaceSession.Current?.Link;
            if (link == null)
                InGameAssert.Skip("requires a race save");
            return link;
        }

        private static PQSSurfaceObject[] Things(CelestialBody world)
        {
            return world.pqsController == null ? new PQSSurfaceObject[0] : world.pqsController.GetComponentsInChildren<PQSSurfaceObject>(true);
        }

        private static double Apart(CelestialBody world, double latitude, double longitude, double otherLatitude, double otherLongitude)
        {
            return Math.Acos(Math.Min(1.0, Vector3d.Dot(world.GetRelSurfaceNVector(latitude, longitude),
                world.GetRelSurfaceNVector(otherLatitude, otherLongitude)))) * world.Radius;
        }

        private static string F(double value, string format)
        {
            return value.ToString(format, CultureInfo.InvariantCulture);
        }
    }
}
