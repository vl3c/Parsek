using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Live proof of the race's space centers (multiplayer R2-03, R2-04, design 7.3): the flat ground of
    /// the four sites and the working space center in a race save, and stock Kerbin in a single-player save after one. The xUnit suite
    /// proves the decision, the order of the steps and the placement numbers; only the real terrain
    /// proves the ground. <c>RaceSites</c> is hosted by RACE-9, <c>RaceSitesStock</c> by SITES-2.
    /// </summary>
    public class RaceSitesInGameTests
    {
        private const string Tag = "RaceSitesInGame";

        private static IReadOnlyList<SiteRow> Rows => SiteTable.Get(RaceFormat.SiteTableKerbinEquator1);

        private static PQS Terrain()
        {
            CelestialBody home = FlightGlobals.GetHomeBody();
            InGameAssert.IsTrue(home != null && home.pqsController != null, "the home world's terrain");
            return home.pqsController;
        }

        /// <summary>The direction of a point in the terrain's own frame, <paramref name="shift"/>
        /// degrees farther east.</summary>
        private static Vector3d Direction(double latitude, double longitude, double shift)
        {
            double la = latitude * Math.PI / 180.0, lo = (longitude + shift) * Math.PI / 180.0;
            return new Vector3d(Math.Cos(la) * Math.Cos(lo), Math.Sin(la), Math.Cos(la) * Math.Sin(lo));
        }

        private static double Height(PQS terrain, Vector3d direction)
            => terrain.GetSurfaceHeight(direction) - terrain.radius;

        /// <summary>Nine points of the stock KSC's footprint: pad, runway, and the ground between.</summary>
        private static readonly double[][] Footprint =
        {
            new[] { HomeSpaceCenter.StockPadLatitude, HomeSpaceCenter.StockPadLongitude },
            new[] { HomeSpaceCenter.StockRunwayThresholdLatitude, HomeSpaceCenter.StockRunwayThresholdLongitude },
            new[] { SiteRow.StockRunwayWestLatitude, SiteRow.StockRunwayWestLongitude },
            new[] { SiteRow.StockRunwayEastLatitude, SiteRow.StockRunwayEastLongitude },
            new[] { -0.0494, -74.6085 },
            new[] { SiteRow.StockCentreLatitude, SiteRow.StockCentreLongitude },
            new[] { -0.074, -74.60 },
            new[] { -0.085, -74.62 },
            new[] { -0.0972, -74.58 },
        };

        private static string F(double v) => v.ToString("F2", CultureInfo.InvariantCulture);

        [InGameTest(Category = "RaceSites", Scene = GameScenes.SPACECENTER,
            Description = "In a race save the ground of sites 1 to 3 is the stock KSC's own ground, raised to "
                + "each site's height, at nine points of the footprint; the stock KSC's ground is at its "
                + "table height; and no site's patch answers on the far side of Kerbin.")]
        public void PatchHeights()
        {
            if (!RaceGate.HasRaceMark)
            {
                InGameAssert.Skip("requires a race save");
                return;
            }
            PQS terrain = Terrain();
            RaceSitePatch[] patches = terrain.GetComponentsInChildren<RaceSitePatch>(true);
            InGameAssert.AreEqual(3, patches.Length, "ground patches of the race");

            var stock = new double[Footprint.Length];
            for (int i = 0; i < Footprint.Length; i++)
            {
                stock[i] = Height(terrain, Direction(Footprint[i][0], Footprint[i][1], 0.0));
                InGameAssert.IsTrue(Math.Abs(stock[i] - Rows[0].GroundHeightMeters) < 10.0,
                    "stock KSC ground at point " + i + ": " + F(stock[i]) + " m, table " + F(Rows[0].GroundHeightMeters));
            }
            foreach (SiteRow site in Rows)
            {
                if (site.Slot == 0)
                    continue;
                double worst = 0.0;
                for (int i = 0; i < Footprint.Length; i++)
                {
                    double here = Height(terrain, Direction(Footprint[i][0], Footprint[i][1], site.LongitudeShift));
                    worst = Math.Max(worst, Math.Abs(here - stock[i] - site.HeightAboveStockMeters));
                }
                ParsekLog.Info(Tag, "PatchHeights: slot=" + site.Slot + " worst=" + F(worst) + " m centre="
                    + F(Height(terrain, Direction(site.CentreLatitude, site.CentreLongitude, 0.0))) + " m");
                InGameAssert.IsTrue(worst < 0.5, "site " + site.Slot
                    + " ground differs from the stock KSC's, raised, by up to " + F(worst) + " m");
            }
            foreach (RaceSitePatch patch in patches)
                CheckOneSided(terrain, patch);
            LogFarGround(terrain);
        }

        /// <summary>
        /// Ground far from every site, to the last bit: the same line from a race save and from a
        /// single-player save of one run proves that the patches change nothing else.
        /// </summary>
        private static void LogFarGround(PQS terrain)
        {
            var heights = new List<string>();
            foreach (double[] p in new[]
                {
                    new[] { 20.6709, -146.4968 }, new[] { 45.29, 136.11 }, new[] { -45.0, 60.0 }, new[] { 80.0, -30.0 },
                    new[] { -1.52, -71.91 }, new[] { 0.5, 18.8 }, new[] { 6.0, 106.7 }, new[] { -5.0, -162.3 },
                })
                heights.Add(Height(terrain, Direction(p[0], p[1], 0.0)).ToString("R", CultureInfo.InvariantCulture));
            ParsekLog.Info(Tag, "FarGround: " + string.Join(" ", heights.ToArray()));
        }

        // How far a launch point may lie above its site's ground: it grows with the building's level.
        private const double LaunchPointAboveGround = 10.0;

        // Stock's two launch points, measured in game (lane RACE-0). The runway's lies some 60 m inside
        // the threshold the site table names.
        private const double StockPadPointLatitude = -0.09720, StockPadPointLongitude = -74.55766;
        private const double StockRunwayPointLatitude = -0.04859, StockRunwayPointLongitude = -74.72447;

        /// <summary>
        /// The working space center stands at <paramref name="site"/>: its two launch points, 2 km apart,
        /// so a wrong turn shows, their height, and every copy of the place stock keeps.
        /// </summary>
        private static void CheckHome(SiteRow site)
        {
            CelestialBody world = FlightGlobals.GetHomeBody();
            CheckLaunchPoint(world, "LaunchPad", StockPadPointLatitude, StockPadPointLongitude, site);
            CheckLaunchPoint(world, "Runway", StockRunwayPointLatitude, StockRunwayPointLongitude, site);

            SpaceCenter center = SpaceCenter.Instance;
            CheckPlace(world, "SpaceCenter", center.Latitude, center.Longitude, center.transform.position);
            double off = LaunchAreaGeometry.SurfaceDistanceMeters(center.Latitude, center.Longitude,
                site.CentreLatitude, site.CentreLongitude, world.Radius);
            InGameAssert.IsTrue(off < 3000.0, "the space center is " + F(off) + " m from its site");

            PQSCity city = center.GetComponentInParent<PQSCity>();
            InGameAssert.IsTrue(city != null, "the space center rides the KSC object");
            foreach (CommNet.CommNetHome station in city.GetComponentsInChildren<CommNet.CommNetHome>(true))
                CheckPlace(world, "station " + station.nodeName, StationField(station, "lat"), StationField(station, "lon"),
                    station.nodeTransform.position);

            SpaceCenterCamera2 camera = UnityEngine.Object.FindObjectOfType<SpaceCenterCamera2>();
            InGameAssert.IsTrue(camera != null, "the Space Center's camera");
            // The same at every site when the camera hangs where stock hangs it.
            ParsekLog.Info(Tag, "CheckHome: slot=" + site.Slot + " cameraAboveSpaceCenter="
                + F(world.GetAltitude(camera.GetCameraTransform().position) - world.GetAltitude(city.transform.position))
                + " altitudeInitial=" + F(camera.altitudeInitial));
        }

        private static double StationField(CommNet.CommNetHome station, string name)
            => (double)typeof(CommNet.CommNetHome).GetField(name, System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.NonPublic).GetValue(station);

        private static void CheckLaunchPoint(CelestialBody world, string name, double latitude, double longitude,
            SiteRow site)
        {
            double ground = site.GroundHeightMeters;
            foreach (PSystemSetup.SpaceCenterFacility facility in PSystemSetup.Instance.SpaceCenterFacilityLaunchSites)
            {
                if (facility.facilityName != name)
                    continue;
                // The runway has one at each end.
                PSystemSetup.SpaceCenterFacility.SpawnPoint point = Array.Find(facility.spawnPoints, p => p.name == name);
                InGameAssert.IsTrue(point != null, "the launch point " + name);
                CheckPlace(world, name, point.latitude, point.longitude, point.GetSpawnPointTransform().position);
                double off = LaunchAreaGeometry.SurfaceDistanceMeters(point.latitude, point.longitude, latitude,
                    longitude + site.LongitudeShift, world.Radius);
                ParsekLog.Info(Tag, "CheckHome: " + name + " off=" + F(off) + " m altitude=" + F(point.altitude)
                    + " ground=" + F(ground));
                InGameAssert.IsTrue(off < 2.0, name + " is " + F(off) + " m from its place");
                InGameAssert.IsTrue(point.altitude > ground && point.altitude < ground + LaunchPointAboveGround, name
                    + " altitude " + F(point.altitude) + " m over ground at " + F(ground));
                return;
            }
            InGameAssert.Fail("no launch facility named " + name);
        }

        private static void CheckPlace(CelestialBody world, string what, double latitude, double longitude, Vector3d live)
        {
            double stale = LaunchAreaGeometry.SurfaceDistanceMeters(latitude, longitude,
                world.GetLatitude(live), world.GetLongitude(live), world.Radius);
            InGameAssert.IsTrue(stale < 1.0, what + ": stock remembers a place " + F(stale) + " m off");
        }

        [InGameTest(Category = "RaceSites", Scene = GameScenes.SPACECENTER,
            Description = "In a race save the working space center stands at the player's own site: pad and "
                + "runway at the table's places and heights, and every place stock remembers of it agrees.")]
        public void HomeSiteMoved()
        {
            if (!RaceGate.HasRaceMark)
            {
                InGameAssert.Skip("requires a race save");
                return;
            }
            CheckHome(Rows[RaceGate.CurrentLink.SiteSlot]);
        }

        [InGameTest(Category = "RaceSitesStock", Scene = GameScenes.SPACECENTER,
            Description = "In a single-player save the space center stands at the stock place with stock's own "
                + "placement numbers, whatever race was played before it in this process.")]
        public void StockRestored()
        {
            if (RaceGate.HasRaceMark)
            {
                InGameAssert.Skip("requires a single-player save");
                return;
            }
            CheckHome(Rows[0]);
            PQSCity city = SpaceCenter.Instance.GetComponentInParent<PQSCity>();
            InGameAssert.IsTrue(city.repositionRadial == new Vector3(157000f, -1000f, -570000f)
                    && Math.Abs(city.repositionRadiusOffset - 42.7) < 1e-4 && city.reorientFinalAngle == -15f,
                "stock's placement numbers: " + city.repositionRadial.ToString("F3") + " " + city.repositionRadiusOffset
                + " " + city.reorientFinalAngle);
        }

        // The point stock's own test would also take for the footprint's centre: the same sideways
        // offset from the patch's axis, on the far side. Shrinking the patch to a metre shows the
        // ground without it.
        private static void CheckOneSided(PQS terrain, RaceSitePatch patch)
        {
            Vector3d axis = ((Vector3d)patch.position).normalized;
            SitePlacementMath.LatLonOf(axis.x, axis.y, axis.z, out _, out double longitude);
            Vector3d near = Direction(SiteRow.StockCentreLatitude, longitude, 0.0);
            Vector3d far = (near - 2.0 * Vector3d.Dot(near, axis) * axis).normalized;
            double nearWith = Height(terrain, near), farWith = Height(terrain, far), nearWithout, farWithout;
            double radius = patch.radius;
            patch.radius = 1.0;
            try
            {
                nearWithout = Height(terrain, near);
                farWithout = Height(terrain, far);
            }
            finally
            {
                patch.radius = radius;
            }
            ParsekLog.Info(Tag, "PatchHeights: " + patch.name + " near=" + F(nearWith) + " natural=" + F(nearWithout)
                + " far=" + F(farWith) + " natural=" + F(farWithout));
            InGameAssert.IsTrue(nearWith != nearWithout, patch.name + " must be what shapes its own site");
            InGameAssert.IsTrue(farWith == farWithout, patch.name + " also answers on the far side of Kerbin: "
                + F(farWith) + " m against " + F(farWithout) + " m");
        }

        [InGameTest(Category = "RaceSitesStock", Scene = GameScenes.SPACECENTER,
            Description = "A single-player save has no race ground on Kerbin, whatever was played before it in "
                + "this process: no patch object, and other ground at the sites than a race lays there.")]
        public void NoPatchesWhenStock()
        {
            if (RaceGate.HasRaceMark)
            {
                InGameAssert.Skip("requires a single-player save");
                return;
            }
            InGameAssert.AreEqual(0, UnityEngine.Object.FindObjectsOfType<RaceSitePatch>().Length, "ground patches of a race");
            PQS terrain = Terrain();
            LogFarGround(terrain);
            double stockPad = Height(terrain, Direction(Rows[0].PadLatitude, Rows[0].PadLongitude, 0.0));
            double stockRunway = Height(terrain, Direction(Rows[0].RunwayThresholdLatitude, Rows[0].RunwayThresholdLongitude, 0.0));
            foreach (SiteRow site in Rows)
            {
                double pad = Height(terrain, Direction(site.PadLatitude, site.PadLongitude, 0.0));
                double runway = Height(terrain, Direction(site.RunwayThresholdLatitude, site.RunwayThresholdLongitude, 0.0));
                ParsekLog.Info(Tag, "NoPatchesWhenStock: slot=" + site.Slot + " pad=" + F(pad) + " runway=" + F(runway));
                if (site.Slot != 0)
                    InGameAssert.IsTrue(Math.Abs(pad - stockPad - site.HeightAboveStockMeters) > 0.5
                        || Math.Abs(runway - stockRunway - site.HeightAboveStockMeters) > 0.5,
                        "site " + site.Slot + " still has the ground a race lays there");
            }
        }
    }
}
