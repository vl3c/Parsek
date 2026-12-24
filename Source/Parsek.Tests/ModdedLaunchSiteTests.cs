using System;
using System.Collections.Generic;
using System.Reflection;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Launch sites mods add (Kerbal Konstructs) and a space center a mod moved (KSC Switcher):
    /// parked flights are put away on them, their names are recorded, and a supply route may start
    /// from one on another world. Design: docs/parsek-flight-recorder-design.md 13.1,
    /// docs/parsek-logistics-supply-routes-design.md "Launch sites".
    /// </summary>
    [Collection("Sequential")]
    public class ModdedLaunchSiteTests : IDisposable
    {
        private const double KerbinRadius = 600000.0;
        private const double MunRadius = 200000.0;
        private const double Excl = SpawnCollisionDetector.DefaultKscExclusionRadiusMeters;
        private readonly List<string> logLines = new List<string>();

        public ModdedLaunchSiteTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            ResetSeams();
            LaunchSiteRegistry.ReaderForTesting = () => new List<LaunchSiteRegistry.Entry>
            {
                new LaunchSiteRegistry.Entry { Name = "Mun Pad", BodyName = "Mun" },
                new LaunchSiteRegistry.Entry { Name = "Black_Krags", BodyName = "Kerbin" },
            };
        }

        public void Dispose()
        {
            ResetSeams();
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static void ResetSeams()
        {
            LaunchSiteRegistry.ResetForTesting();
            LiveHomeSpaceCenter.ResetForTesting();
            LaunchSiteExclusionZones.ResetForTesting();
            LaunchSiteOnlyGhost.ResetForTesting();
            HomeWorld.HomeBodyNameOverrideForTesting = null;
            HomeWorld.ResetResolvedForTesting();
            LiveVesselSnapshot.BodyResolverForTesting = null;
            VesselSpawner.ResetMaterializedSourceVesselExistsOverrideForTesting();
        }

        private static readonly LaunchSiteCircle MunPad = new LaunchSiteCircle
        {
            SiteName = "Mun Pad", BodyName = "Mun", Kind = KscExclusionZone.Pad,
            Latitude = 5.0, Longitude = 20.0, Source = "runtime",
        };

        private static readonly LaunchSiteCircle KerbinPad = new LaunchSiteCircle
        {
            SiteName = "Black_Krags", BodyName = null, Kind = KscExclusionZone.Pad,
            Latitude = 11.0, Longitude = -87.0, Source = "runtime",
        };

        private static double Degrees(double meters, double radius) => meters / (radius * Math.PI / 180.0);

        // ---------------- which sites the game has ----------------

        [Theory]
        [InlineData("Mun Pad", "Mun")]
        [InlineData("Black_Krags", "Kerbin")]
        [InlineData("Black Krags", "Kerbin")]      // the form a recording stores
        [InlineData("LaunchPad", "Kerbin")]
        [InlineData("Launch Pad", "Kerbin")]
        [InlineData("Woomerang Launch Site", "Kerbin")]
        [InlineData("Removed Site", null)]
        [InlineData("", null)]
        [InlineData(null, null)]
        public void TryGetBody_ByInternalAndShownName(string site, string expected)
        {
            Assert.Equal(expected != null, LaunchSiteRegistry.TryGetBody(site, out string body));
            Assert.Equal(expected, body);
        }

        [Theory]
        [InlineData("Mun Pad", "Mun", true)]
        [InlineData("Launch Pad", "Mun", false)]    // left over from an earlier launch at the KSC
        [InlineData("Mun Pad", "Minmus", false)]
        [InlineData("Removed Site", "Mun", true)]   // the site pack is gone; the flight still started there
        [InlineData("Launch Pad", "Kerbin", true)]
        [InlineData("Mun Pad", "Kerbin", true)]     // the home world takes any name, as before
        [InlineData(null, "Mun", false)]
        [InlineData("Mun Pad", null, false)]
        public void IsLaunchSiteStart_OnAnyBody(string site, string body, bool expected)
        {
            Assert.Equal(expected, LaunchSiteRegistry.IsLaunchSiteStart(site, body));
        }

        [Theory]
        [InlineData("Mun Pad", "Mun", "Mun Pad")]
        [InlineData("Mun Pad", "Minmus", null)]
        [InlineData("Black_Krags", "Kerbin", "Black_Krags")]
        [InlineData("KSC_Crawlerway", "Kerbin", null)]
        public void ResolveLandedAtLaunchSite_KnowsRegisteredSites(string landedAt, string body, string expected)
        {
            Assert.Equal(expected,
                FlightRecorder.ResolveLandedAtLaunchSite(Vessel.Situations.LANDED, landedAt, body));
            Assert.Null(FlightRecorder.ResolveLandedAtLaunchSite(Vessel.Situations.FLYING, landedAt, body));
        }

        // ---------------- circles per body ----------------

        // catches: a site's circle applied to every body, so a ship parked at the same latitude and
        // longitude of another world is put away.
        [Fact]
        public void ClassifyOnBody_ACircleCountsOnItsOwnBodyOnly()
        {
            var circles = new List<LaunchSiteCircle> { KerbinPad, MunPad };
            LaunchSiteZoneHit At(string body, bool home, LaunchSiteCircle c, double radius)
                => LaunchSiteExclusionZones.ClassifyOnBody(
                    body, home, c.Latitude, c.Longitude + Degrees(20.0, radius), radius, Excl, circles);

            Assert.Equal("Mun Pad", At("Mun", false, MunPad, MunRadius).SiteName);
            Assert.Equal("Black_Krags", At("Kerbin", true, KerbinPad, KerbinRadius).SiteName);
            Assert.False(At("Minmus", false, MunPad, MunRadius).IsHit);
            Assert.False(At("Kerbin", true, MunPad, KerbinRadius).IsHit);
            Assert.False(At("Mun", false, KerbinPad, MunRadius).IsHit);
        }

        [Fact]
        public void ClassifyOnBody_TheKscPairIsOnTheHomeWorldOnly()
        {
            HomeSpaceCenter home = HomeSpaceCenter.Stock;
            Assert.True(LaunchSiteExclusionZones.ClassifyOnBody(
                "Kerbin", true, home.PadLatitude, home.PadLongitude, KerbinRadius, Excl, null).IsKsc);
            Assert.False(LaunchSiteExclusionZones.ClassifyOnBody(
                "Mun", false, home.PadLatitude, home.PadLongitude, MunRadius, Excl, null).IsHit);
        }

        [Fact]
        public void HasSiteOnBody_HomeWorldAlways_OthersOnlyWithACircle()
        {
            var circles = new List<LaunchSiteCircle> { KerbinPad, MunPad };
            Assert.True(LaunchSiteExclusionZones.HasSiteOnBody(null, "Kerbin", true));
            Assert.True(LaunchSiteExclusionZones.HasSiteOnBody(circles, "Mun", false));
            Assert.False(LaunchSiteExclusionZones.HasSiteOnBody(circles, "Minmus", false));
            Assert.False(LaunchSiteExclusionZones.HasSiteOnBody(null, "Mun", false));
        }

        [Theory]
        // The site list's own pad / runway rows count until a mod moved the KSC, because stock never
        // refreshes the position it stored there; the facility list's never do.
        [InlineData("LaunchPad", true, false, false, true)]
        [InlineData("LaunchPad", true, false, true, false)]
        [InlineData("Runway", true, false, true, false)]
        [InlineData("LaunchPad", true, true, false, false)]
        [InlineData("Runway", true, true, true, false)]
        [InlineData("Black_Krags", true, true, true, true)]
        [InlineData("Desert_Airfield", true, false, true, true)]
        [InlineData("LaunchPad", false, true, false, true)]
        public void TakesOwnCircle_LeavesTheKscPairToTheHomeCenter(
            string site, bool onHome, bool fromFacilities, bool kscMoved, bool expected)
        {
            Assert.Equal(expected,
                LaunchSiteExclusionZones.TakesOwnCircle(site, onHome, fromFacilities, kscMoved));
        }

        [Theory]
        [InlineData(TerminalState.Landed, false, 20.0, true)]
        [InlineData(TerminalState.Landed, false, 80.0, false)]
        [InlineData(TerminalState.Orbiting, false, 20.0, false)]
        [InlineData(TerminalState.Landed, true, 20.0, false)]
        public void Retirement_OnAnotherWorld_FollowsTheSameRules(
            TerminalState terminal, bool eva, double metersOff, bool expected)
        {
            LaunchSiteZoneHit hit = SpawnCollisionDetector.DecideLaunchSiteEndOfFlightRetirement(
                terminal, eva, false, MunPad.Latitude, MunPad.Longitude + Degrees(metersOff, MunRadius),
                MunRadius, new List<LaunchSiteCircle> { MunPad }, bodyName: "Mun");
            Assert.Equal(expected, hit.IsHit);
        }

        private static CelestialBody Body(string name, double radius, bool home)
        {
            CelestialBody body = TestBodyRegistry.CreateBody(name, radius, 6.5e10);
            FieldInfo field = typeof(CelestialBody).GetField("isHomeWorld");
            field.SetValue(body, home);
            return body;
        }

        private static Recording Parked(string id, uint pid, string body, double lat, double lon)
        {
            var rec = new Recording
            {
                RecordingId = id, TreeId = "tree-" + id, VesselName = "Parked", VesselPersistentId = pid,
                TerminalStateValue = TerminalState.Landed,
                TerminalPosition = new SurfacePosition { body = body, latitude = lat, longitude = lon },
            };
            rec.Points.Add(new TrajectoryPoint { ut = 100, bodyName = body, latitude = lat, longitude = lon });
            rec.Points.Add(new TrajectoryPoint { ut = 200, bodyName = body, latitude = lat, longitude = lon });
            rec.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute,
                environment = SegmentEnvironment.SurfaceStationary,
                startUT = 100, endUT = 200,
            });
            return rec;
        }

        private static void InstallBodiesAndCircles()
        {
            CelestialBody kerbin = Body("Kerbin", KerbinRadius, true);
            CelestialBody mun = Body("Mun", MunRadius, false);
            LiveVesselSnapshot.BodyResolverForTesting = (string name, out CelestialBody body) =>
            {
                body = name == "Kerbin" ? kerbin : name == "Mun" ? mun : null;
                return !ReferenceEquals(body, null);
            };
            VesselSpawner.SetMaterializedSourceVesselExistsOverrideForTesting(pid => false);
            LaunchSiteExclusionZones.MakingHistoryInstalledOverrideForTesting = () => false;
            LaunchSiteExclusionZones.RuntimeAltSiteReaderForTesting =
                () => new List<LaunchSiteCircle> { KerbinPad, MunPad };
        }

        [Fact]
        public void Evaluate_ParkedOnAMunSite_IsPutAway_AndElsewhereOnTheMunIsNot()
        {
            InstallBodiesAndCircles();
            VesselSpawner.KscRetirementDecision onPad = VesselSpawner.EvaluateKscEndOfFlightRetirement(
                Parked("a", 11u, "Mun", MunPad.Latitude, MunPad.Longitude));
            Assert.Equal(KscExclusionZone.Pad, onPad.Zone);
            Assert.False(onPad.IsKsc);
            Assert.Equal("Mun Pad", onPad.SiteName);

            Assert.Equal(KscExclusionZone.None, VesselSpawner.EvaluateKscEndOfFlightRetirement(
                Parked("b", 12u, "Mun", MunPad.Latitude + 1.0, MunPad.Longitude)).Zone);
        }

        // The rest of the pad rule: a ship that never left the site shows no replay either.
        [Fact]
        public void GhostOfAShipThatNeverLeftAMunSite_IsHidden()
        {
            InstallBodiesAndCircles();
            Recording stayed = Parked("stay", 21u, "Mun", MunPad.Latitude, MunPad.Longitude);
            Recording away = Parked("away", 22u, "Mun", MunPad.Latitude + 1.0, MunPad.Longitude);
            var trees = new List<RecordingTree>();
            foreach (Recording rec in new[] { stayed, away })
            {
                var tree = new RecordingTree { Id = rec.TreeId, TreeName = rec.VesselName };
                tree.Recordings[rec.RecordingId] = rec;
                trees.Add(tree);
            }
            HashSet<string> hidden = LaunchSiteOnlyGhost.ComputeHiddenRecordingIds(
                trees, VesselSpawner.EvaluateKscEndOfFlightRetirement,
                name => name == "Mun" ? (double?)MunRadius : name == "Kerbin" ? KerbinRadius : (double?)null,
                new List<LaunchSiteCircle> { KerbinPad, MunPad }, logChanges: true);
            Assert.Equal(new[] { "stay" }, hidden);
        }

        // ---------------- a moved space center ----------------

        private static LiveHomeSpaceCenter.Reading ReadingAt(
            double padLat, double padLon, double runwayLat, double runwayLon)
            => new LiveHomeSpaceCenter.Reading
            {
                PadLatitude = padLat, PadLongitude = padLon,
                RunwayLatitude = runwayLat, RunwayLongitude = runwayLon, BodyRadius = KerbinRadius,
            };

        private static LiveHomeSpaceCenter.Reading StockReading(double metersOff = 0.0)
            => ReadingAt(HomeSpaceCenter.StockPadLatitude + Degrees(metersOff, KerbinRadius),
                HomeSpaceCenter.StockPadLongitude,
                HomeSpaceCenter.StockRunwayStartLatitude, HomeSpaceCenter.StockRunwayStartLongitude);

        [Theory]
        [InlineData(0.0)]
        [InlineData(100.0)]
        [InlineData(499.0)]
        public void Resolve_NearTheStockSpot_IsStockItself(double metersOff)
        {
            Assert.Same(HomeSpaceCenter.Stock,
                LiveHomeSpaceCenter.Resolve(StockReading(metersOff), HomeSpaceCenter.Stock, 1));
        }

        [Fact]
        public void Resolve_NoPad_KeepsThePreviousCenter()
        {
            HomeSpaceCenter previous = new HomeSpaceCenter(1, 2, 3, 4, 5);
            Assert.Same(previous, LiveHomeSpaceCenter.Resolve(
                ReadingAt(double.NaN, 0, 0, 0), previous, 6));
        }

        [Fact]
        public void Resolve_NoRunway_LeavesItsCircleEmpty()
        {
            HomeSpaceCenter moved = LiveHomeSpaceCenter.Resolve(
                ReadingAt(28.6, -80.6, double.NaN, double.NaN), HomeSpaceCenter.Stock, 1);
            Assert.Equal(1, moved.Version);
            Assert.True(double.IsNaN(moved.RunwayStartLatitude));
            LiveHomeSpaceCenter.CurrentOverrideForTesting = () => moved;
            Assert.Equal(KscExclusionZone.Pad, SpawnCollisionDetector.ClassifyKscExclusionZone(
                28.6, -80.6, KerbinRadius, Excl));
            Assert.Equal(KscExclusionZone.None, SpawnCollisionDetector.ClassifyKscExclusionZone(
                HomeSpaceCenter.StockRunwayStartLatitude, HomeSpaceCenter.StockRunwayStartLongitude,
                KerbinRadius, Excl));
        }

        // catches: float noise in a re-read raising a new version every frame (every keyed cache
        // would then rebuild every frame), and a version reused after a move back and forth.
        [Fact]
        public void Apply_NewVersionPerMove_NoneForNoise_AndNeverReused()
        {
            HomeSpaceCenter first = LiveHomeSpaceCenter.Apply(ReadingAt(28.6, -80.6, 28.65, -80.7));
            Assert.Equal(1, first.Version);
            Assert.Same(first, LiveHomeSpaceCenter.Apply(
                ReadingAt(28.6 + Degrees(1.0, KerbinRadius), -80.6, 28.65, -80.7)));
            Assert.Same(HomeSpaceCenter.Stock, LiveHomeSpaceCenter.Apply(StockReading()));
            Assert.Equal(2, LiveHomeSpaceCenter.Apply(ReadingAt(28.6, -80.6, 28.65, -80.7)).Version);

            List<string> lines = logLines.FindAll(l => l.Contains("[HomeSpaceCenter]"));
            Assert.Equal(3, lines.Count);
            Assert.Contains("Home space center moved: pad=28.6000,-80.6000 runway=28.6500,-80.7000 version=1 was=0",
                lines[0]);
            Assert.Contains("at the stock position", lines[1]);
        }

        // The readings of lane SITES-1 at sites 1 to 3 (first-level runway), then the same after an upgrade.
        // catches: the circle moving with the runway's level, or a new version at each upgrade.
        [Theory]
        [InlineData(106.6298540, -0.0489099, 181.34)]
        [InlineData(18.7299265, -0.0489406, 93.44)]
        [InlineData(-166.6300327, -0.0489563, -91.92)]
        public void TurnedStockKsc_TakesTheFullRunwaysStart_AtEveryLevel(double runwayLon, double runwayLat, double turned)
        {
            HomeSpaceCenter first = LiveHomeSpaceCenter.Apply(
                ReadingAt(-0.0972078, -74.5576803 + turned, runwayLat, runwayLon));
            Assert.InRange(LaunchAreaGeometry.WrappedDeltaLongitudeDegrees(first.TurnedEastDegrees, turned), -0.001, 0.001);
            Assert.True(LaunchAreaGeometry.SurfaceDistanceMeters(first.RunwayStartLatitude, first.RunwayStartLongitude,
                HomeSpaceCenter.StockRunwayStartLatitude, HomeSpaceCenter.StockRunwayStartLongitude + turned,
                KerbinRadius) < 5.0);
            Assert.Same(first, LiveHomeSpaceCenter.Apply(
                ReadingAt(-0.0972078, -74.5576803 + turned, -0.048600, -74.724472 + turned)));
        }

        // A mod's space center at stock's latitude but facing another way, and one without a runway reading.
        [Theory]
        [InlineData(-0.0972, 20.0, -0.0300, 19.85)]
        [InlineData(-0.0972, 20.0, double.NaN, double.NaN)]
        [InlineData(28.6, -80.6, 28.65, -80.7)]
        public void MovedOtherwise_IsNotTurned(double padLat, double padLon, double runwayLat, double runwayLon)
        {
            HomeSpaceCenter moved = LiveHomeSpaceCenter.Resolve(
                ReadingAt(padLat, padLon, runwayLat, runwayLon), HomeSpaceCenter.Stock, 1);
            Assert.True(double.IsNaN(moved.TurnedEastDegrees));
            Assert.Equal(runwayLat, moved.RunwayStartLatitude);
            Assert.Equal(runwayLon, moved.RunwayStartLongitude);
        }

        // catches: the circles staying at the old spot after a move, the KSC Switcher gap.
        [Fact]
        public void KscCircles_FollowTheMovedSpaceCenter()
        {
            HomeSpaceCenter moved = LiveHomeSpaceCenter.Apply(ReadingAt(28.6, -80.6, 28.65, -80.7));
            LiveHomeSpaceCenter.CurrentOverrideForTesting = () => moved;
            KscExclusionZone At(double lat, double lon)
                => SpawnCollisionDetector.ClassifyKscExclusionZone(lat, lon, KerbinRadius, Excl);

            Assert.Equal(KscExclusionZone.Pad, At(28.6, -80.6));
            Assert.Equal(KscExclusionZone.Runway, At(28.65, -80.7));
            Assert.Equal(KscExclusionZone.None,
                At(HomeSpaceCenter.StockPadLatitude, HomeSpaceCenter.StockPadLongitude));
        }

        [Theory]
        [InlineData(0.0, 0.0)]
        [InlineData(-0.0972, -74.5575)]
        [InlineData(28.6, -80.6)]
        [InlineData(-45.0, 179.5)]
        public void SphereLocalToLatLon_InvertsStocksSurfaceAxes(double lat, double lon)
        {
            double a = lat * Math.PI / 180.0, o = lon * Math.PI / 180.0;
            LiveHomeSpaceCenter.SphereLocalToLatLon(
                KerbinRadius * Math.Cos(a) * Math.Cos(o), KerbinRadius * Math.Sin(a),
                KerbinRadius * Math.Cos(a) * Math.Sin(o), out double lat2, out double lon2);
            Assert.Equal(lat, lat2, 9);
            Assert.Equal(lon, lon2, 9);
        }

        [Fact]
        public void SphereLocalToLatLon_TheCentreHasNone()
        {
            LiveHomeSpaceCenter.SphereLocalToLatLon(0, 0, 0, out double lat, out double lon);
            Assert.True(double.IsNaN(lat) && double.IsNaN(lon));
        }

        // ---------------- supply routes from a site on another world ----------------

        [Fact]
        public void IsKscOriginRecording_ALaunchSiteOnAnotherWorldCounts_ALeftoverNameDoesNot()
        {
            Assert.True(RouteAnalysisEngine.IsKscOriginRecording(
                new Recording { StartBodyName = "Mun", LaunchSiteName = "Mun Pad" }));
            Assert.False(RouteAnalysisEngine.IsKscOriginRecording(
                new Recording { StartBodyName = "Mun", LaunchSiteName = "Launch Pad" }));
            Assert.False(RouteAnalysisEngine.IsKscOriginRecording(
                new Recording { StartBodyName = "Mun", LaunchSiteName = null }));
        }

        [Theory]
        [InlineData("Kerbin", "Launch Pad", "KSC", "KSC (Launch Pad)")]
        [InlineData("Mun", "Mun Pad", "Mun Pad", "Mun Pad")]
        public void OriginLabels_NameTheSite_OffTheHomeWorld(
            string body, string site, string shortName, string dialogName)
        {
            var id = new RouteCreationFormatters.RouteOriginIdentity
            {
                Kind = RouteCreationFormatters.RouteOriginKind.Ksc, BodyName = body, LaunchSiteName = site,
            };
            Assert.Equal(shortName, RouteCreationFormatters.FormatOriginName(id, false, "-"));
            Assert.Equal(dialogName, RouteCreationFormatters.FormatOriginName(id, true, "-"));
            Assert.Equal(shortName, LogisticsRoutePresentation.FormatOriginShort(
                true, false, RouteCreationFormatters.OffWorldSiteName(id)));
        }

        [Fact]
        public void OriginSiteName_RoundTrips_AndIsAbsentForTheKsc()
        {
            Route Build(string id) => new Generators.RouteFixtureBuilder().WithId(id).WithKscOrigin(true)
                .WithOrigin(new RouteEndpoint { BodyName = "Mun", IsSurface = true })
                .WithStop(new RouteStop
                {
                    Endpoint = new RouteEndpoint { BodyName = "Mun", IsSurface = true, VesselPersistentId = 7u },
                    ConnectionKind = RouteConnectionKind.DockingPort,
                    DeliveryManifest = new Dictionary<string, double> { { "Ore", 75.0 } },
                }).Build();

            Route ksc = Build("ksc");
            var node = new ConfigNode("ROUTE");
            ksc.SerializeInto(node);
            Assert.False(node.HasValue("originSiteName"));
            Assert.Null(Route.DeserializeFrom(node).OriginSiteName);

            Route mun = Build("mun");
            mun.OriginSiteName = "Mun Pad";
            var munNode = new ConfigNode("ROUTE");
            mun.SerializeInto(munNode);
            Assert.Equal("Mun Pad", Route.DeserializeFrom(munNode).OriginSiteName);
        }
    }
}
