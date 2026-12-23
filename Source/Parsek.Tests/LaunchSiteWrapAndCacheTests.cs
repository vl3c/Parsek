using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Two single-player launch-site fixes (multiplayer plan r0b-prep-small P1-02 / P1-04,
    /// owner answer "Fix both"): the launch-site circles wrap the longitude difference, so a
    /// flight that ends parked on the pad with a wound stored longitude (-434.5 is -74.5) is
    /// retired; and a first runtime read of the stock launch sites that missed a site (filled
    /// from the fallback table) is not kept for the process. Also when a kept read is dropped:
    /// the home space center's version changed, or the game returned to the main menu.
    /// </summary>
    [Collection("Sequential")]
    public class LaunchSiteWrapAndCacheTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private const double KerbinRadius = 600000.0;

        public LaunchSiteWrapAndCacheTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            LaunchSiteExclusionZones.ResetForTesting();
            LaunchSiteExclusionZones.MakingHistoryInstalledOverrideForTesting = () => true;
            LiveHomeSpaceCenter.CurrentOverrideForTesting = null;

            var kerbin = TestBodyRegistry.CreateBody("Kerbin", KerbinRadius, 3.5316e12);
            FieldInfo field = typeof(CelestialBody).GetField("isHomeWorld");
            field.SetValue(kerbin, true);
            LiveVesselSnapshot.BodyResolverForTesting = (string name, out CelestialBody body) =>
            {
                body = name == "Kerbin" ? kerbin : null;
                return !ReferenceEquals(body, null);
            };
            VesselSpawner.SetMaterializedSourceVesselExistsOverrideForTesting(pid => false);
        }

        public void Dispose()
        {
            LiveVesselSnapshot.BodyResolverForTesting = null;
            VesselSpawner.ResetMaterializedSourceVesselExistsOverrideForTesting();
            LaunchSiteExclusionZones.ResetForTesting();
            LiveHomeSpaceCenter.CurrentOverrideForTesting = null;
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ---------------- the longitude wrap (the arithmetic itself: LaunchAreaTests) ----

        [Theory]
        [InlineData(-360.0)]
        [InlineData(360.0)]
        [InlineData(-720.0)]
        public void KscClassify_WoundPadLongitude_IsPad(double turns)
        {
            Assert.Equal(KscExclusionZone.Pad, SpawnCollisionDetector.ClassifyKscExclusionZone(
                SpawnCollisionDetector.KscPadLatitude,
                SpawnCollisionDetector.KscPadLongitude + turns,
                KerbinRadius, SpawnCollisionDetector.DefaultKscExclusionRadiusMeters));
            Assert.Equal(KscExclusionZone.Runway, SpawnCollisionDetector.ClassifyKscExclusionZone(
                SpawnCollisionDetector.KscRunwayLatitude,
                SpawnCollisionDetector.KscRunwayLongitude + turns,
                KerbinRadius, SpawnCollisionDetector.DefaultKscExclusionRadiusMeters));
        }

        [Fact]
        public void Classify_WoundAltSiteLongitude_HitsThatSite()
        {
            var desert = LaunchSiteExclusionZones.FallbackAltSiteCircles[0];
            LaunchSiteZoneHit hit = LaunchSiteExclusionZones.ClassifyOnBody("Kerbin", true, 
                desert.Latitude, desert.Longitude - 360.0, KerbinRadius,
                SpawnCollisionDetector.DefaultKscExclusionRadiusMeters,
                LaunchSiteExclusionZones.FallbackAltSiteCircles);
            Assert.True(hit.IsHit);
            Assert.Equal("Desert_Launch_Site", hit.SiteName);
            Assert.False(hit.IsKsc);
        }

        // catches: the date-line case; the Woomerang pad at +136 and a point at -224 are the
        // same place.
        [Fact]
        public void Classify_AcrossDateLine_HitsWoomerang()
        {
            var woomerang = LaunchSiteExclusionZones.FallbackAltSiteCircles[2];
            LaunchSiteZoneHit hit = LaunchSiteExclusionZones.ClassifyOnBody("Kerbin", true, 
                woomerang.Latitude, woomerang.Longitude - 360.0, KerbinRadius,
                SpawnCollisionDetector.DefaultKscExclusionRadiusMeters,
                LaunchSiteExclusionZones.FallbackAltSiteCircles);
            Assert.Equal("Woomerang_Launch_Site", hit.SiteName);
        }

        // catches: the reported bug - a flight that ends parked on the KSC pad, stored with
        // a longitude wound past the date line, spawned on the pad instead of retiring.
        [Fact]
        public void TryRetire_KscPad_WoundLongitude_Retires()
        {
            double woundLon = SpawnCollisionDetector.KscPadLongitude - 360.0;
            var rec = MakeParked("rec-ksc-pad-wound", SpawnCollisionDetector.KscPadLatitude, woundLon);

            VesselSpawner.KscRetirementDecision decision = VesselSpawner.EvaluateKscEndOfFlightRetirement(rec);
            Assert.True(decision.Retire);
            Assert.Equal(KscExclusionZone.Pad, decision.Zone);
            Assert.True(VesselSpawner.TryRetireEndedFlightAtKsc(rec, 11));
            Assert.True(VesselSpawner.IsSettledAsKscRetirement(rec));
        }

        [Fact]
        public void TryRetire_WoundLongitudeAwayFromPad_StillSpawns()
        {
            // One turn wound and 2 km east of the pad: an ordinary landing.
            double woundLon = SpawnCollisionDetector.KscPadLongitude - 360.0 + MetersToDegrees(2000.0);
            var rec = MakeParked("rec-ksc-field-wound", SpawnCollisionDetector.KscPadLatitude, woundLon);

            Assert.False(VesselSpawner.EvaluateKscEndOfFlightRetirement(rec).Retire);
            Assert.False(VesselSpawner.TryRetireEndedFlightAtKsc(rec, 12));
            Assert.False(rec.VesselSpawned);
        }

        // ---------------- the partial first read ----------------

        [Theory]
        [InlineData(0, 0, false)]
        [InlineData(0, 4, false)]
        [InlineData(2, 4, false)]
        [InlineData(5, 1, false)]
        [InlineData(6, 0, true)]
        [InlineData(2, 0, true)]
        public void ShouldCacheRuntimeRead_Table(int runtime, int fallback, bool expected)
        {
            Assert.Equal(expected, LaunchSiteExclusionZones.ShouldCacheRuntimeRead(runtime, fallback));
        }

        // catches: a first read made before the Making History sites were built freezing
        // their fallback coordinates for the process.
        [Fact]
        public void GetAltSiteCircles_PartialThenFullRead_CachesTheFullRead()
        {
            int reads = 0;
            List<LaunchSiteCircle> partial = KscOnly();
            List<LaunchSiteCircle> full = KscOnly();
            full.AddRange(RuntimeAltSites());
            LaunchSiteExclusionZones.RuntimeAltSiteReaderForTesting = () =>
            {
                reads++;
                return reads == 1 ? partial : full;
            };

            IList<LaunchSiteCircle> first = LaunchSiteExclusionZones.GetAltSiteCircles();
            Assert.Equal(4, CountSource(first, "fallback"));
            Assert.Contains(logLines, l => l.Contains("[LaunchSiteZones]")
                && l.Contains("partial read: runtime=2 fallback=4")
                && l.Contains("missing=Desert_Launch_Site,Desert_Airfield,Woomerang_Launch_Site,Island_Airfield"));

            IList<LaunchSiteCircle> second = LaunchSiteExclusionZones.GetAltSiteCircles();
            Assert.Equal(2, reads);
            Assert.Equal(0, CountSource(second, "fallback"));
            Assert.Equal(6, second.Count);
            Assert.Contains(logLines, l => l.Contains("[LaunchSiteZones]")
                && l.Contains("Launch-site retirement circles resolved: runtime=6 fallback=0"));

            IList<LaunchSiteCircle> third = LaunchSiteExclusionZones.GetAltSiteCircles();
            Assert.Equal(2, reads);
            Assert.Same(second, third);
        }

        [Fact]
        public void GetAltSiteCircles_FullFirstRead_CachesAtOnce()
        {
            int reads = 0;
            List<LaunchSiteCircle> full = KscOnly();
            full.AddRange(RuntimeAltSites());
            LaunchSiteExclusionZones.RuntimeAltSiteReaderForTesting = () => { reads++; return full; };

            IList<LaunchSiteCircle> first = LaunchSiteExclusionZones.GetAltSiteCircles();
            IList<LaunchSiteCircle> second = LaunchSiteExclusionZones.GetAltSiteCircles();
            Assert.Equal(1, reads);
            Assert.Same(first, second);
            Assert.DoesNotContain(logLines, l => l.Contains("partial read"));
        }

        [Fact]
        public void GetAltSiteCircles_WithoutMakingHistory_KscOnlyReadCaches()
        {
            LaunchSiteExclusionZones.MakingHistoryInstalledOverrideForTesting = () => false;
            int reads = 0;
            LaunchSiteExclusionZones.RuntimeAltSiteReaderForTesting = () => { reads++; return KscOnly(); };

            IList<LaunchSiteCircle> first = LaunchSiteExclusionZones.GetAltSiteCircles();
            IList<LaunchSiteCircle> second = LaunchSiteExclusionZones.GetAltSiteCircles();
            Assert.Equal(1, reads);
            Assert.Same(first, second);
            Assert.Equal(0, CountSource(first, "fallback"));
        }

        [Fact]
        public void GetAltSiteCircles_PartialReadsKeepRereading()
        {
            int reads = 0;
            LaunchSiteExclusionZones.RuntimeAltSiteReaderForTesting = () => { reads++; return KscOnly(); };

            LaunchSiteExclusionZones.GetAltSiteCircles();
            LaunchSiteExclusionZones.GetAltSiteCircles();
            LaunchSiteExclusionZones.GetAltSiteCircles();
            Assert.Equal(3, reads);
            Assert.DoesNotContain(logLines, l => l.Contains("Launch-site retirement circles resolved"));
        }

        // ---------------- when a kept read is dropped ----------------

        // catches: circles read for one home space center surviving a move to another, and a
        // drop that does not re-key the cache (every later read would then drop again).
        [Fact]
        public void GetAltSiteCircles_HomeVersionChange_DropsOnceAndRereads()
        {
            int reads = 0;
            LaunchSiteExclusionZones.RuntimeAltSiteReaderForTesting = () => { reads++; return FullRead(); };

            IList<LaunchSiteCircle> stock = LaunchSiteExclusionZones.GetAltSiteCircles();
            Assert.Same(stock, LaunchSiteExclusionZones.GetAltSiteCircles());
            Assert.Equal(1, reads);
            Assert.Empty(CacheDropLines());

            HomeSpaceCenter moved = StockPositionsAtVersion(7);
            LiveHomeSpaceCenter.CurrentOverrideForTesting = () => moved;
            IList<LaunchSiteCircle> second = LaunchSiteExclusionZones.GetAltSiteCircles();
            Assert.NotSame(stock, second);
            Assert.Same(second, LaunchSiteExclusionZones.GetAltSiteCircles());
            Assert.Equal(2, reads);
            string line = Assert.Single(CacheDropLines());
            Assert.Contains("[VERBOSE][LaunchSiteZones]", line);
            Assert.Contains("launch-site circle cache dropped reason=home-version old=0 new=7", line);

            // The mirror: back to the stock center, the moved center's circles go too.
            LiveHomeSpaceCenter.CurrentOverrideForTesting = null;
            LaunchSiteExclusionZones.GetAltSiteCircles();
            LaunchSiteExclusionZones.GetAltSiteCircles();
            Assert.Equal(3, reads);
            Assert.Contains("old=7 new=0", CacheDropLines()[1]);
            Assert.Equal(2, CacheDropLines().Count);
        }

        [Fact]
        public void InvalidateCachedCircles_DropsTheKeptRead_AndLogsOnce()
        {
            int reads = 0;
            LaunchSiteExclusionZones.RuntimeAltSiteReaderForTesting = () => { reads++; return FullRead(); };

            LaunchSiteExclusionZones.InvalidateCachedCircles("main-menu");
            Assert.Empty(CacheDropLines());

            LaunchSiteExclusionZones.GetAltSiteCircles();
            LaunchSiteExclusionZones.InvalidateCachedCircles("main-menu");
            LaunchSiteExclusionZones.InvalidateCachedCircles("main-menu");
            string line = Assert.Single(CacheDropLines());
            Assert.Contains("[VERBOSE][LaunchSiteZones]", line);
            Assert.Contains("launch-site circle cache dropped reason=main-menu had=6", line);

            LaunchSiteExclusionZones.GetAltSiteCircles();
            Assert.Equal(2, reads);
        }

        // catches: the drop moved off the main-menu branch, where it would re-read the stock
        // sites at every scene change, or a second caller added on another path.
        [Fact]
        public void InvalidateCachedCircles_IsCalledOnce_InTheMainMenuBranch()
        {
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "Parsek"));
            string source = SourceScanText.StripCommentsAndMaskLiterals(SourceTextCache.ReadAllText(
                Path.Combine(root, "Controllers", "ParsekScenario.SceneTransitions.cs")));
            const string call = "LaunchSiteExclusionZones.InvalidateCachedCircles(";
            int site = source.IndexOf(call, StringComparison.Ordinal);
            Assert.True(site >= 0, "the main-menu drop is gone");
            Assert.True(source.IndexOf(call, site + 1, StringComparison.Ordinal) < 0, "more than one drop");

            int handler = source.IndexOf(
                "private void OnMainMenuTransition(GameScenes newScene)", StringComparison.Ordinal);
            Assert.True(handler >= 0);
            int gate = source.IndexOf("if (newScene == GameScenes.MAINMENU)", handler, StringComparison.Ordinal);
            Assert.True(gate > handler);
            string branch = SourceScanText.BraceMatchedBlock(source, source.IndexOf('{', gate));
            Assert.Contains(call, branch);
        }

        // ---------------- helpers ----------------

        private List<string> CacheDropLines()
            => logLines.FindAll(l => l.Contains("launch-site circle cache dropped"));

        private static List<LaunchSiteCircle> FullRead()
        {
            List<LaunchSiteCircle> full = KscOnly();
            full.AddRange(RuntimeAltSites());
            return full;
        }

        // The stock positions under another version: a test outside this collection that reads
        // Current meanwhile still gets the stock answers.
        private static HomeSpaceCenter StockPositionsAtVersion(int version)
            => new HomeSpaceCenter(
                HomeSpaceCenter.StockPadLatitude, HomeSpaceCenter.StockPadLongitude,
                HomeSpaceCenter.StockRunwayThresholdLatitude, HomeSpaceCenter.StockRunwayThresholdLongitude,
                version);

        private static double MetersToDegrees(double meters)
            => meters / (KerbinRadius * Math.PI / 180.0);

        private static int CountSource(IList<LaunchSiteCircle> circles, string source)
        {
            int n = 0;
            for (int i = 0; i < circles.Count; i++)
                if (circles[i].Source == source) n++;
            return n;
        }

        private static List<LaunchSiteCircle> KscOnly()
        {
            return new List<LaunchSiteCircle>
            {
                new LaunchSiteCircle { SiteName = "LaunchPad", Kind = KscExclusionZone.Pad,
                    Latitude = SpawnCollisionDetector.KscPadLatitude,
                    Longitude = SpawnCollisionDetector.KscPadLongitude, Source = "runtime" },
                new LaunchSiteCircle { SiteName = "Runway", Kind = KscExclusionZone.Runway,
                    Latitude = SpawnCollisionDetector.KscRunwayLatitude,
                    Longitude = SpawnCollisionDetector.KscRunwayLongitude, Source = "runtime" },
            };
        }

        private static List<LaunchSiteCircle> RuntimeAltSites()
        {
            var list = new List<LaunchSiteCircle>();
            foreach (LaunchSiteCircle c in LaunchSiteExclusionZones.FallbackAltSiteCircles)
            {
                list.Add(new LaunchSiteCircle
                {
                    SiteName = c.SiteName, Kind = c.Kind,
                    Latitude = c.Latitude + 0.0001, Longitude = c.Longitude + 0.0001,
                    Source = "runtime",
                });
            }
            return list;
        }

        private static Recording MakeParked(string id, double lat, double lon)
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("sit", "LANDED");
            snapshot.AddValue("lat", lat.ToString("R", CultureInfo.InvariantCulture));
            snapshot.AddValue("lon", lon.ToString("R", CultureInfo.InvariantCulture));
            snapshot.AddValue("alt", "70");
            var rec = new Recording
            {
                RecordingId = id,
                VesselName = "Pad Rig",
                VesselSnapshot = snapshot,
                GhostVisualSnapshot = snapshot,
                TerminalStateValue = TerminalState.Landed,
                ExplicitStartUT = 100.0,
                ExplicitEndUT = 200.0,
                CrewEndStatesResolved = true,
            };
            rec.Points.Add(new TrajectoryPoint { ut = 100.0, latitude = lat, longitude = lon, altitude = 70.0, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = 200.0, latitude = lat, longitude = lon, altitude = 70.0, bodyName = "Kerbin" });
            return rec;
        }
    }
}
