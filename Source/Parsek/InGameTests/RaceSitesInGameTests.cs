using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Live proof of the race's space centers (multiplayer R2-03 to R2-07, design 7.3): the flat ground of
    /// the four sites, the working space center and the scenery copies in a race save, and stock Kerbin in a
    /// single-player save after one. The xUnit suite proves the decision, the order of the steps and the
    /// placement numbers; only the real game proves the ground and the buildings. <c>RaceSites</c> is hosted
    /// by RACE-9, <c>RaceSitesFlight</c> by RACE-10, <c>RaceSitesStock</c> by SITES-2.
    /// </summary>
    public partial class RaceSitesInGameTests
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

        /// <summary>Points of the stock KSC's footprint; the first <see cref="LevelPoints"/> are where
        /// stock's patch alone makes the ground.</summary>
        private static readonly double[][] Footprint =
        {
            new[] { HomeSpaceCenter.StockPadLatitude, HomeSpaceCenter.StockPadLongitude },
            new[] { HomeSpaceCenter.StockRunwayThresholdLatitude, HomeSpaceCenter.StockRunwayThresholdLongitude },
            new[] { SiteRow.StockCentreLatitude, SiteRow.StockCentreLongitude },
            new[] { SiteRow.StockRunwayWestLatitude, SiteRow.StockRunwayWestLongitude },
            new[] { -0.0494, -74.6085 },
            new[] { -0.0502, -74.5000 },
            new[] { SiteRow.StockRunwayEastLatitude, SiteRow.StockRunwayEastLongitude },
            new[] { -0.074, -74.60 },
            new[] { -0.085, -74.62 },
            new[] { -0.0972, -74.58 },
        };
        private const int LevelPoints = 3;

        private static string F(double v) => v.ToString("F2", CultureInfo.InvariantCulture);

        [InGameTest(Category = "RaceSites", Scene = GameScenes.SPACECENTER,
            Description = "In a race save the ground of sites 1 to 3 is the stock KSC's own ground, raised to "
                + "each site's height, under the pad, the runway's west end and the centre; nowhere in the "
                + "footprint does it reach the launch points; and no site's patch answers on the far side of Kerbin.")]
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

            LogFarGround(terrain);
            var stock = new double[Footprint.Length];
            for (int i = 0; i < Footprint.Length; i++)
                stock[i] = Height(terrain, Direction(Footprint[i][0], Footprint[i][1], 0.0));
            var problems = new List<string>();
            foreach (SiteRow site in Rows)
            {
                var heights = new List<string>();
                for (int i = 0; i < Footprint.Length; i++)
                {
                    double here = Height(terrain, Direction(Footprint[i][0], Footprint[i][1], site.LongitudeShift));
                    double off = here - stock[i] - site.HeightAboveStockMeters;
                    heights.Add(F(here) + "(" + F(off) + ")");
                    // Elsewhere stock's patch lets some of the natural ground through.
                    if (i < LevelPoints && Math.Abs(off) > 0.5)
                        problems.Add("site " + site.Slot + " point " + i + " is " + F(off) + " m off the stock KSC's ground, raised");
                    if (here > site.GroundHeightMeters + 1.0)
                        problems.Add("site " + site.Slot + " point " + i + ": the ground, " + F(here) + " m, reaches the paving");
                }
                ParsekLog.Info(Tag, "PatchHeights: slot=" + site.Slot + " " + string.Join(" ", heights.ToArray()));
            }
            foreach (RaceSitePatch patch in patches)
                CheckOneSided(terrain, patch);
            InGameAssert.IsTrue(problems.Count == 0, string.Join("; ", problems.ToArray()));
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
                    new[] { -1.52, -71.91 }, new[] { 2.0, 18.8 }, new[] { 6.0, 106.7 }, new[] { -5.0, -162.3 },
                })
                heights.Add(Height(terrain, Direction(p[0], p[1], 0.0)).ToString("R", CultureInfo.InvariantCulture));
            ParsekLog.Info(Tag, "FarGround: " + string.Join(" ", heights.ToArray()));
        }

        // How far a launch point may lie above its site's ground: it grows with the building's level.
        private const double LaunchPointAboveGround = 10.0;

        // How far a launch point may lie beside the pad's middle and the runway's middle line: two
        // kilometres apart, so a turn that is a quarter of a degree wrong shows.
        private const double LaunchPointBesideMeters = 10.0;

        private const double CameraAboveSpaceCenterMeters = 459.0;

        /// <summary>
        /// The working space center stands at <paramref name="site"/>: its two launch points, 2 km apart,
        /// their height, and the places stock remembers of the space center and its ground stations. What it
        /// remembers of the launch points is only logged: it is from the first load, before the
        /// buildings had their level, and up to 150 m off in every game.
        /// </summary>
        private static void CheckHome(SiteRow site)
        {
            CelestialBody world = FlightGlobals.GetHomeBody();
            CheckLaunchPoints(world, "LaunchPad", site, LaunchArea.Circle(site.PadLatitude, site.PadLongitude,
                LaunchPointBesideMeters));
            CheckLaunchPoints(world, "Runway", site, LaunchArea.Strip(
                SiteRow.StockRunwayWestLatitude, SiteRow.StockRunwayWestLongitude + site.LongitudeShift,
                SiteRow.StockRunwayEastLatitude, SiteRow.StockRunwayEastLongitude + site.LongitudeShift,
                0.0, LaunchPointBesideMeters));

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
            // The same at every site when the camera hangs where stock hangs it: 458 to 460 m in a scene's
            // opening view, over the stock KSC and over all three race sites (flown 2026-12-23). Zoom or
            // turn the view first and this fails.
            double above = world.GetAltitude(camera.GetCameraTransform().position) - world.GetAltitude(city.transform.position);
            ParsekLog.Info(Tag, "CheckHome: slot=" + site.Slot + " cameraAboveSpaceCenter=" + F(above)
                + " altitudeInitial=" + F(camera.altitudeInitial));
            InGameAssert.IsTrue(Math.Abs(above - CameraAboveSpaceCenterMeters) < 20.0,
                "the opening view of the Space Center hangs " + F(above) + " m over it");
        }

        private static double StationField(CommNet.CommNetHome station, string name)
            => (double)typeof(CommNet.CommNetHome).GetField(name, System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.NonPublic).GetValue(station);

        private static void CheckLaunchPoints(CelestialBody world, string name, SiteRow site, LaunchArea area)
        {
            PSystemSetup.SpaceCenterFacility facility = PSystemSetup.Instance.SpaceCenterFacilityLaunchSites
                .Find(f => f.facilityName == name);
            InGameAssert.IsTrue(facility != null, "the launch facility " + name);
            foreach (PSystemSetup.SpaceCenterFacility.SpawnPoint point in facility.spawnPoints)
            {
                Vector3d live = point.GetSpawnPointTransform().position;
                world.GetLatLonAlt(live, out double latitude, out double longitude, out double altitude);
                string at = latitude.ToString("F5", CultureInfo.InvariantCulture) + ","
                    + longitude.ToString("F5", CultureInfo.InvariantCulture) + " altitude=" + F(altitude);
                ParsekLog.Info(Tag, "CheckHome: slot=" + site.Slot + " " + point.name + " at=" + at + " remembered="
                    + point.latitude.ToString("F5", CultureInfo.InvariantCulture) + ","
                    + point.longitude.ToString("F5", CultureInfo.InvariantCulture) + " altitude=" + F(point.altitude));
                InGameAssert.IsTrue(LaunchAreaGeometry.Contains(area, latitude, longitude, world.Radius),
                    point.name + " is beside its place: " + at);
                InGameAssert.IsTrue(altitude > site.GroundHeightMeters
                    && altitude < site.GroundHeightMeters + LaunchPointAboveGround,
                    point.name + " is not on the ground at " + F(site.GroundHeightMeters) + " m: " + at);
            }
        }

        private static void CheckPlace(CelestialBody world, string what, double latitude, double longitude, Vector3d live)
        {
            double stale = LaunchAreaGeometry.SurfaceDistanceMeters(latitude, longitude,
                world.GetLatitude(live), world.GetLongitude(live), world.Radius);
            ParsekLog.Info(Tag, "CheckHome: " + what + " remembered " + F(stale) + " m off");
            InGameAssert.IsTrue(stale < 2.0, what + ": stock remembers a place " + F(stale) + " m off");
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

        [InGameTest(Category = "RaceSites", Scene = GameScenes.SPACECENTER,
            Description = "In a race save a scenery copy of the space center stands at every site but the player's: "
                + "shapes and no behaviour of stock's, its launch pad at the table's place, and a ray at the ground "
                + "finds the pad's surface as it finds the real one's.")]
        public void CopiesPresent()
        {
            if (!RaceGate.HasRaceMark)
            {
                InGameAssert.Skip("requires a race save");
                return;
            }
            CheckCopies();
        }

        [InGameTest(Category = "RaceSitesFlight", Scene = GameScenes.FLIGHT,
            Description = "The same in flight.")]
        public void CopiesPresentInFlight()
        {
            if (!RaceGate.HasRaceMark)
            {
                InGameAssert.Skip("requires a race save");
                return;
            }
            CheckCopies();
        }

        private static SiteRow HomeSite => Rows[RaceGate.CurrentLink.SiteSlot];

        private static PSystemSetup.SpaceCenterFacility LaunchPad => PSystemSetup.Instance.SpaceCenterFacilityLaunchSites
            .Find(f => f.facilityName == "LaunchPad");

        private static GameObject Copy(int slot)
        {
            // Kerbin's terrain is the parent of the copies as of the real one.
            Transform copy = Terrain().transform.Find(RaceScenery.NamePrefix + slot);
            return copy != null ? copy.gameObject : null;
        }

        private static Transform CopyLaunchPoint(GameObject copy)
        {
            PSystemSetup.SpaceCenterFacility pad = LaunchPad;
            Transform copyPad = copy.transform.Find(PathUnder(pad.facilityTransform,
                SpaceCenter.Instance.GetComponentInParent<PQSCity>().transform));
            Transform point = copyPad != null ? copyPad.Find(pad.spawnPoints[0].spawnTransformURL) : null;
            InGameAssert.IsTrue(point != null, copy.name + "'s launch point");
            return point;
        }

        private static void CheckCopies()
        {
            CelestialBody world = FlightGlobals.GetHomeBody();
            SiteRow home = HomeSite;
            InGameAssert.AreEqual(3, Terrain().GetComponentsInChildren<RaceSceneryCopy>(true).Length, "scenery copies");
            InGameAssert.IsTrue(Copy(home.Slot) == null, "a copy stands where the working space center does");
            Vector2d real = CheckPadSurface(world, null, LaunchPad.spawnPoints[0].GetSpawnPointTransform(), home);
            foreach (SiteRow site in Rows)
            {
                if (site == home)
                    continue;
                GameObject copy = Copy(site.Slot);
                InGameAssert.IsTrue(copy != null && copy.activeInHierarchy, "the copy at site " + site.Slot);
                foreach (Component c in copy.GetComponentsInChildren<Component>(true))
                {
                    var solid = c as Collider;
                    InGameAssert.IsTrue(c is RaceSceneryCopy
                        || SceneryStripPolicy.Keeps(c.GetType().Name, solid != null && solid.isTrigger),
                        "the copy kept a " + c.GetType().Name + " on " + c.name);
                    InGameAssert.IsTrue(c.CompareTag("Untagged"), c.name + " is tagged " + c.tag);
                }
                InGameAssert.IsTrue(copy.GetComponent<RaceSceneryCopy>().RendererCount > 100
                    && copy.GetComponentsInChildren<Collider>().Length > 100, "the copy has the space center's shapes");

                Vector2d copied = CheckPadSurface(world, copy.transform, CopyLaunchPoint(copy), site);
                double off = LaunchAreaGeometry.SurfaceDistanceMeters(copied.x, copied.y, real.x,
                    SitePlacementMath.LongitudeEast(real.y, site.LongitudeShift - home.LongitudeShift), world.Radius);
                ParsekLog.Info(Tag, "Copies: " + copy.name + "'s launch point is " + F(off) + " m from the real one's, turned");
                InGameAssert.IsTrue(off < 1.0, copy.name + "'s launch point is " + F(off) + " m from the real one's, turned");
            }
        }

        private static IEnumerator WaitForCraft()
        {
            float deadline = Time.realtimeSinceStartup + 60f;
            while ((FlightGlobals.ActiveVessel == null || FlightGlobals.ActiveVessel.packed) && Time.realtimeSinceStartup < deadline)
                yield return null;
        }

        /// <summary>Stock's own Set Position cheat, the craft's own altitude being the one given, and a wait
        /// until it stands still.</summary>
        private static IEnumerator SetDown(Vessel craft, double latitude, double longitude, double altitude)
        {
            CelestialBody world = FlightGlobals.GetHomeBody();
            // Stock adds the height of its own ground to the one it is given. Eased down at a tenth of the
            // weight: a small rocket dropped from a metre tips over and loses a fin (spike S5).
            double ground = Height(Terrain(), world.GetRelSurfaceNVector(latitude, longitude));
            // An inclination of 0 lays a rocket on its side: 90 stands it on its tail.
            FlightGlobals.fetch.SetVesselPosition(world.flightGlobalsIndex, latitude, longitude,
                Math.Max(0.1, altitude + 0.3 - ground), 90.0, 90.0, true, true);
            // The craft is packed at first, and still lands from its last pose for a few frames.
            yield return new WaitForSecondsRealtime(3f);
            float deadline = Time.realtimeSinceStartup + 60f;
            while (craft != null && (craft.packed || !craft.LandedOrSplashed || craft.srfSpeed > 0.3)
                && Time.realtimeSinceStartup < deadline)
                yield return null;
            yield return new WaitForSecondsRealtime(4f);
        }

        [InGameTest(Category = "RaceSitesFlight", Scene = GameScenes.FLIGHT,
            Description = "The active craft, put onto the launch pad of each copy in turn by stock's own Set Position, "
                + "stands there whole, sees the copy drawn, and is not at the space center.")]
        public IEnumerator CraftStandsOnEachCopy()
        {
            if (!RaceGate.HasRaceMark)
            {
                InGameAssert.Skip("requires a race save");
                yield break;
            }
            CelestialBody world = FlightGlobals.GetHomeBody();
            yield return WaitForCraft();
            Vessel craft = FlightGlobals.ActiveVessel;
            InGameAssert.IsTrue(craft != null && !craft.packed && craft.LandedOrSplashed, "a craft on the launch pad");
            int parts = craft.parts.Count;
            double stands = craft.altitude - world.GetAltitude(LaunchPad.spawnPoints[0].GetSpawnPointTransform().position);
            foreach (SiteRow site in Rows)
            {
                if (site == HomeSite)
                    continue;
                GameObject copy = Copy(site.Slot);
                InGameAssert.IsTrue(copy != null, "the copy at site " + site.Slot);
                world.GetLatLonAlt(CopyLaunchPoint(copy).position, out double latitude, out double longitude, out double altitude);
                yield return SetDown(craft, latitude, longitude, altitude + stands);
                InGameAssert.IsTrue(craft != null && craft.state != Vessel.State.DEAD, "the craft survives the copy at site " + site.Slot);
                double over = craft.altitude - altitude - stands;
                bool drawn = false;
                foreach (Renderer r in copy.GetComponentsInChildren<Renderer>())
                    drawn |= r.enabled;
                ParsekLog.Info(Tag, "CraftStandsOnEachCopy: slot=" + site.Slot + " situation=" + craft.situation + " overPad=" + F(over)
                    + " parts=" + craft.parts.Count + "/" + parts + " landedAt='" + craft.landedAt + "' drawn=" + drawn
                    + " biome=" + ScienceUtil.GetExperimentBiome(world, craft.latitude, craft.longitude));
                // Scratch flight branch only.
                for (int k = 0; k < 2; k++)
                {
                    FlightCamera.CamHdg = k * Mathf.PI;
                    FlightCamera.CamPitch = 0.25f;
                    FlightCamera.fetch.SetDistance(150f);
                    yield return new WaitForSecondsRealtime(1.5f);
                    ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(KSPUtil.ApplicationRootPath,
                        TestCommands.TestCommandCaptureScreenshot.RelativePathFor("home" + HomeSite.Slot + "-copy" + site.Slot + "-" + k)));
                    yield return new WaitForSecondsRealtime(1f);
                }
                InGameAssert.IsTrue(craft.LandedOrSplashed && Math.Abs(over) < 3.0 && craft.parts.Count == parts,
                    "the craft stands whole on the copy at site " + site.Slot + ": " + F(over) + " m over the pad, "
                    + craft.parts.Count + " of " + parts + " parts");
                InGameAssert.IsTrue(string.IsNullOrEmpty(craft.landedAt), "the craft is at '" + craft.landedAt + "' on a copy");
                InGameAssert.IsTrue(drawn, "the copy at site " + site.Slot + " is not drawn from its own pad");
            }
        }

        private static string PathUnder(Transform t, Transform root)
        {
            string path = t.name;
            for (t = t.parent; t != null && t != root; t = t.parent)
                path = t.name + "/" + path;
            return path;
        }

        /// <summary>The launch point of a copy (null: of the real space center) at its site's pad, and the surface under it as a ray at
        /// the ground layer sees it, which is how Parsek finds the ground for a spawn or a dust cloud.</summary>
        private static Vector2d CheckPadSurface(CelestialBody world, Transform copy, Transform point, SiteRow site)
        {
            world.GetLatLonAlt(point.position, out double latitude, out double longitude, out double altitude);
            double beside = LaunchAreaGeometry.SurfaceDistanceMeters(latitude, longitude,
                site.PadLatitude, site.PadLongitude, world.Radius);
            Vector3 up = ((Vector3)(point.position - world.position)).normalized;
            string whose = copy != null ? copy.name : "stock";
            double surface = double.NaN;
            string hitName = "nothing";
            float nearest = float.MaxValue;
            foreach (RaycastHit hit in Physics.RaycastAll(point.position + up * 30f, -up, 100f, 1 << 15))
                if (hit.distance < nearest && (copy == null || hit.collider.transform.IsChildOf(copy)))
                {
                    nearest = hit.distance;
                    hitName = hit.collider.name;
                    surface = world.GetAltitude(hit.point);
                }
            ParsekLog.Info(Tag, "Copies: " + whose + " slot=" + site.Slot + " launchPointBeside=" + F(beside)
                + " altitude=" + F(altitude) + " surface=" + F(surface) + " hit=" + hitName);
            InGameAssert.IsTrue(beside < LaunchPointBesideMeters, whose + "'s launch point is " + F(beside) + " m from the pad of site " + site.Slot);
            InGameAssert.IsTrue(Math.Abs(surface - altitude) < 5.0, whose + "'s pad surface lies at " + F(surface)
                + " m, its launch point at " + F(altitude));
            InGameAssert.IsTrue(altitude > site.GroundHeightMeters
                && altitude < site.GroundHeightMeters + LaunchPointAboveGround,
                whose + "'s launch point is not on the ground at " + F(site.GroundHeightMeters) + " m: " + F(altitude));
            return new Vector2d(latitude, longitude);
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
            Description = "This Kerbin is the stock one a race needs: its size, turn and gravity, the place of the "
                + "space center, and the ground heights at the launch pad and at eight points far from every site.")]
        public void KerbinIsStock()
        {
            if (RaceGate.HasRaceMark)
            {
                InGameAssert.Skip("requires a single-player save");
                return;
            }
            KerbinReading kerbin = new RaceSitesWorld().ReadKerbin();
            ParsekLog.Info(Tag, "KerbinIsStock: " + KerbinFingerprint.Describe(kerbin));
            InGameAssert.IsTrue(KerbinFingerprint.FindDifference(kerbin) == null,
                "a race would refuse this Kerbin: " + KerbinFingerprint.FindDifference(kerbin));
        }

        [InGameTest(Category = "RaceSitesStock", Scene = GameScenes.SPACECENTER,
            Description = "A single-player save has no scenery copy of the space center, whatever was played before it.")]
        public void NoCopiesWhenStock()
        {
            if (RaceGate.HasRaceMark)
            {
                InGameAssert.Skip("requires a single-player save");
                return;
            }
            InGameAssert.AreEqual(0, Terrain().GetComponentsInChildren<RaceSceneryCopy>(true).Length, "scenery copies of a race");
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
