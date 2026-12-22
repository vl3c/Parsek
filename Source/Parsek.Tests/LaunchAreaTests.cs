using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The one launch-area shape test (<see cref="LaunchAreaGeometry"/>): the wrapped longitude
    /// difference, the circle the 50 m end-of-flight rule calls, and the strip. The circle is
    /// compared, answer for answer and distance bit for bit, with a frozen copy of the
    /// arithmetic the rule used before the shape test existed.
    /// </summary>
    [Collection("Sequential")]
    public class LaunchAreaTests
    {
        private const double KerbinRadius = 600000.0;
        private const double MetersPerDegree = KerbinRadius * Math.PI / 180.0;
        private static readonly double[] Turns = { 0.0, -360.0, 360.0, -720.0 };

        // ---------------- the longitude wrap ----------------

        [Theory]
        [InlineData(2.0, 0.0, 2.0)]
        [InlineData(-179.0, 179.0, 2.0)]
        [InlineData(179.0, -179.0, -2.0)]
        [InlineData(-434.5, -74.5, 0.0)]
        [InlineData(180.0, 0.0, 180.0)]
        [InlineData(-180.0, 0.0, 180.0)]
        [InlineData(540.0, 0.0, 180.0)]
        [InlineData(-720.25, 0.0, -0.25)]
        public void WrappedDelta_IsInHalfOpenRange(double lon1, double lon2, double expected)
        {
            Assert.Equal(expected, LaunchAreaGeometry.WrappedDeltaLongitudeDegrees(lon1, lon2), 9);
        }

        [Fact]
        public void WrappedDelta_NonFinite_IsNaN()
        {
            Assert.True(double.IsNaN(LaunchAreaGeometry.WrappedDeltaLongitudeDegrees(double.NaN, 0.0)));
            Assert.True(double.IsNaN(LaunchAreaGeometry.WrappedDeltaLongitudeDegrees(double.PositiveInfinity, 0.0)));
        }

        // catches: the wrap changing any distance whose longitudes are already within 180
        // degrees of each other (every decision on an unwound longitude must stay identical).
        [Fact]
        public void SurfaceDistance_EqualsTheUnwrappedDistanceBitForBit_WithinHalfTurn()
        {
            int checkedCount = 0;
            for (double lat = -80.0; lat <= 80.0; lat += 7.3)
            {
                for (double lon = -254.5; lon <= 105.4; lon += 3.7)
                {
                    AssertSameBits(
                        SpawnCollisionDetector.SurfaceDistance(
                            lat, lon, HomeSpaceCenter.StockPadLatitude,
                            HomeSpaceCenter.StockPadLongitude, KerbinRadius),
                        LaunchAreaGeometry.SurfaceDistanceMeters(
                            lat, lon, HomeSpaceCenter.StockPadLatitude,
                            HomeSpaceCenter.StockPadLongitude, KerbinRadius),
                        lat, lon);
                    checkedCount++;
                }
            }
            Assert.True(checkedCount > 1000);
        }

        // ---------------- the circle against the frozen rule ----------------

        // catches: any answer of the 50 m rule moving. Around the pad, the runway threshold and
        // the four other stock sites: a 240 m square every 3 m, plus every degree of a ring
        // that straddles the 50 m edge in 5 mm steps, each at four windings of the longitude.
        [Fact]
        public void LaunchSiteRule_AnswersAsBefore_OnADenseGridAroundEveryStockSite()
        {
            IList<LaunchSiteCircle> alt = LaunchSiteExclusionZones.FallbackAltSiteCircles;
            var centres = new List<double[]>
            {
                new[] { HomeSpaceCenter.StockPadLatitude, HomeSpaceCenter.StockPadLongitude },
                new[] { HomeSpaceCenter.StockRunwayThresholdLatitude, HomeSpaceCenter.StockRunwayThresholdLongitude },
            };
            foreach (LaunchSiteCircle c in alt)
                centres.Add(new[] { c.Latitude, c.Longitude });

            foreach (double[] centre in centres)
            {
                int inside = 0, outside = 0;
                foreach (double turn in Turns)
                {
                    for (int n = -40; n <= 40; n++)
                        for (int e = -40; e <= 40; e++)
                            Count(CompareAt(centre, e * 3.0, n * 3.0, turn, alt), ref inside, ref outside);
                    for (int deg = 0; deg < 360; deg++)
                    {
                        double sin = Math.Sin(deg * Math.PI / 180.0), cos = Math.Cos(deg * Math.PI / 180.0);
                        for (int k = -3; k <= 3; k++)
                        {
                            double r = 50.0 + k * 0.005;
                            Count(CompareAt(centre, r * sin, r * cos, turn, alt), ref inside, ref outside);
                        }
                    }
                }
                Assert.True(inside > 3000, "inside=" + inside);
                Assert.True(outside > 10000, "outside=" + outside);
            }
        }

        // The rest of the planet, date line and poles included, at a radius wide enough to hit.
        [Fact]
        public void LaunchSiteRule_AnswersAsBefore_OverTheWholePlanet()
        {
            IList<LaunchSiteCircle> alt = LaunchSiteExclusionZones.FallbackAltSiteCircles;
            int inside = 0, outside = 0;
            for (double lat = -90.0; lat <= 90.0; lat += 1.5)
                for (double lon = -550.0; lon <= 550.0; lon += 1.7)
                {
                    Count(CompareRule(lat, lon, KerbinRadius, 60000.0, alt), ref inside, ref outside);
                    CompareRule(lat, lon, KerbinRadius, 50.0, alt);
                }
            Assert.True(inside > 100 && outside > 10000, "inside=" + inside + " outside=" + outside);
        }

        [Fact]
        public void LaunchSiteRule_AnswersAsBefore_OnDegenerateInputs()
        {
            IList<LaunchSiteCircle> alt = LaunchSiteExclusionZones.FallbackAltSiteCircles;
            double lat0 = HomeSpaceCenter.StockPadLatitude, lon0 = HomeSpaceCenter.StockPadLongitude;
            double[] odd = { double.NaN, double.PositiveInfinity, double.NegativeInfinity, 0.0, -1.0, 1e300 };
            foreach (double v in odd)
            {
                CompareRule(v, lon0, KerbinRadius, 50.0, alt);
                CompareRule(lat0, v, KerbinRadius, 50.0, alt);
                CompareRule(lat0, lon0, v, 50.0, alt);
                CompareRule(lat0, lon0, KerbinRadius, v, alt);
                CompareRule(alt[0].Latitude, alt[0].Longitude, v, 50.0, alt);
            }
            CompareRule(alt[0].Latitude, alt[0].Longitude, KerbinRadius, 50.0, null);
        }

        // The recorded end positions the harness lanes are built on (pad-runway-pair save).
        [Theory]
        [InlineData(-0.097207801750065659, -74.557674910757655, true)]   // EX-1: parked on the pad
        [InlineData(-0.048684738931822846, -74.724506116829559, false)]  // LF-1 / LF-2: 59.7 m from the threshold
        public void StockCircles_AtTheLanesEndPositions(double lat, double lon, bool expected)
        {
            bool pad = LaunchAreaGeometry.Contains(
                LaunchArea.Circle(HomeSpaceCenter.StockPadLatitude, HomeSpaceCenter.StockPadLongitude, 50.0),
                lat, lon, KerbinRadius);
            bool runway = LaunchAreaGeometry.Contains(
                LaunchArea.Circle(HomeSpaceCenter.StockRunwayThresholdLatitude,
                    HomeSpaceCenter.StockRunwayThresholdLongitude, 50.0),
                lat, lon, KerbinRadius);
            Assert.Equal(expected, pad);
            Assert.False(runway);
        }

        // ---------------- the strip ----------------

        // A 1000 m strip due east along the equator, 30 m half-width, 50 m margin: the
        // straight sides end at 80 m, the ends at -50 / 1050 m, and the corners are rounded.
        [Theory]
        [InlineData(0.0, 0.0, true)]
        [InlineData(500.0, 0.0, true)]
        [InlineData(1000.0, 0.0, true)]
        [InlineData(1049.9, 0.0, true)]
        [InlineData(1050.1, 0.0, false)]
        [InlineData(-49.9, 0.0, true)]
        [InlineData(-50.1, 0.0, false)]
        [InlineData(500.0, 79.9, true)]
        [InlineData(500.0, 80.1, false)]
        [InlineData(500.0, -79.9, true)]
        [InlineData(500.0, -80.1, false)]
        [InlineData(1035.0, 65.0, true)]    // corner excess 35, 35 = 49.5 m
        [InlineData(1036.0, 66.0, false)]   // corner excess 36, 36 = 50.9 m
        [InlineData(-36.0, -66.0, false)]
        public void Strip_Contains(double eastMeters, double northMeters, bool expected)
        {
            foreach (double startLon in new[] { -74.73, 179.997, -180.0 })
            {
                LaunchArea strip = Strip(0.0, startLon, 0.0, startLon + 1000.0 / MetersPerDegree);
                foreach (double turn in Turns)
                    Assert.Equal(expected, LaunchAreaGeometry.Contains(
                        strip, northMeters / MetersPerDegree,
                        startLon + eastMeters / MetersPerDegree + turn, KerbinRadius));
            }
        }

        // catches: the end longitude read unwrapped (the strip would span the whole planet).
        [Fact]
        public void Strip_StoredAcrossTheDateLine_IsTheShortWay()
        {
            double half = 500.0 / MetersPerDegree;
            LaunchArea strip = Strip(0.0, 180.0 - half, 0.0, -180.0 + half);
            Assert.True(LaunchAreaGeometry.Contains(strip, 0.0, 180.0, KerbinRadius));
            Assert.True(LaunchAreaGeometry.Contains(strip, 0.0, -180.0 + half, KerbinRadius));
            Assert.False(LaunchAreaGeometry.Contains(strip, 0.0, 0.0, KerbinRadius));
            Assert.False(LaunchAreaGeometry.Contains(strip, 0.0, 179.0, KerbinRadius));
        }

        // catches: the east axis not scaled by the latitude, and a swapped along / across axis.
        [Fact]
        public void Strip_DiagonalAtHighLatitude()
        {
            const double lat0 = 60.0, lon0 = 20.0;
            double eastPerDegree = MetersPerDegree * Math.Cos(lat0 * Math.PI / 180.0);
            // Heading north-east, 1000 m long.
            double leg = 1000.0 / Math.Sqrt(2.0);
            LaunchArea strip = Strip(lat0, lon0, lat0 + leg / MetersPerDegree, lon0 + leg / eastPerDegree);
            Func<double, double, bool> at = (along, right) =>
            {
                double e = (along + right) / Math.Sqrt(2.0), n = (along - right) / Math.Sqrt(2.0);
                return LaunchAreaGeometry.Contains(
                    strip, lat0 + n / MetersPerDegree, lon0 + e / eastPerDegree, KerbinRadius);
            };
            Assert.True(at(0.0, 0.0));
            Assert.True(at(1049.0, 0.0));
            Assert.False(at(1051.0, 0.0));
            Assert.True(at(500.0, 79.0));
            Assert.False(at(500.0, 81.0));
            Assert.False(at(500.0, -81.0));
            Assert.False(at(-51.0, 0.0));
        }

        [Fact]
        public void Contains_DegenerateInputs_AreOutside()
        {
            LaunchArea strip = Strip(0.0, 10.0, 0.0, 10.1);
            LaunchArea circle = LaunchArea.Circle(0.0, 10.0, 50.0);
            foreach (LaunchArea area in new[] { strip, circle })
            {
                Assert.True(LaunchAreaGeometry.Contains(area, 0.0, 10.0, KerbinRadius));
                Assert.False(LaunchAreaGeometry.Contains(area, double.NaN, 10.0, KerbinRadius));
                Assert.False(LaunchAreaGeometry.Contains(area, 0.0, double.NaN, KerbinRadius));
                Assert.False(LaunchAreaGeometry.Contains(area, 0.0, double.PositiveInfinity, KerbinRadius));
                Assert.False(LaunchAreaGeometry.Contains(area, 0.0, 10.0, double.NaN));
                Assert.False(LaunchAreaGeometry.Contains(area, 0.0, 10.0, 0.0));
                Assert.False(LaunchAreaGeometry.Contains(area, 0.0, 10.0, -1.0));
            }
            Assert.False(LaunchAreaGeometry.Contains(Strip(0.0, 10.0, 0.0, 10.0), 0.0, 10.0, KerbinRadius));
            Assert.False(LaunchAreaGeometry.Contains(Strip(0.0, 10.0, double.NaN, 10.1), 0.0, 10.0, KerbinRadius));
        }

        // ---------------- helpers ----------------

        private static LaunchArea Strip(double lat0, double lon0, double lat1, double lon1)
            => new LaunchArea(LaunchAreaKind.Strip, lat0, lon0, lat1, lon1, 30.0, 50.0);

        private static void Count(bool hit, ref int inside, ref int outside)
        {
            if (hit) inside++;
            else outside++;
        }

        private static void AssertSameBits(double expected, double actual, double lat, double lon)
        {
            if (BitConverter.DoubleToInt64Bits(expected) != BitConverter.DoubleToInt64Bits(actual))
                Assert.Fail("distance moved at lat=" + lat.ToString("R") + " lon=" + lon.ToString("R")
                    + ": " + expected.ToString("R") + " -> " + actual.ToString("R"));
        }

        private static bool CompareAt(
            double[] centre, double eastMeters, double northMeters, double turn, IList<LaunchSiteCircle> alt)
        {
            double lat = centre[0] + northMeters / MetersPerDegree;
            double lon = centre[1]
                + eastMeters / (MetersPerDegree * Math.Cos(centre[0] * Math.PI / 180.0)) + turn;
            AssertSameBits(
                FrozenDistance(lat, lon, centre[0], centre[1], KerbinRadius),
                LaunchAreaGeometry.SurfaceDistanceMeters(lat, lon, centre[0], centre[1], KerbinRadius),
                lat, lon);
            return CompareRule(
                lat, lon, KerbinRadius, SpawnCollisionDetector.DefaultKscExclusionRadiusMeters, alt);
        }

        private static bool CompareRule(
            double lat, double lon, double bodyRadius, double radius, IList<LaunchSiteCircle> alt)
        {
            LaunchSiteZoneHit before = FrozenClassify(lat, lon, bodyRadius, radius, alt);
            LaunchSiteZoneHit now = LaunchSiteExclusionZones.ClassifyOnBody("Kerbin", true, lat, lon, bodyRadius, radius, alt);
            if (before.Kind != now.Kind || before.SiteName != now.SiteName || before.IsKsc != now.IsKsc)
                Assert.Fail("answer moved at lat=" + lat.ToString("R") + " lon=" + lon.ToString("R")
                    + " body=" + bodyRadius.ToString("R") + " radius=" + radius.ToString("R")
                    + ": " + before.Kind + "/" + before.SiteName + " -> " + now.Kind + "/" + now.SiteName);
            KscExclusionZone ksc = SpawnCollisionDetector.ClassifyKscExclusionZone(lat, lon, bodyRadius, radius);
            Assert.True(ksc == (before.IsKsc ? before.Kind : KscExclusionZone.None));
            return now.IsHit;
        }

        // Frozen: the arithmetic of the launch-site rule as it stood before LaunchAreaGeometry
        // (SpawnCollisionDetector.WrapLongitudeDeltaDegrees / LaunchSiteSurfaceDistance /
        // ClassifyKscExclusionZone and the loop of LaunchSiteExclusionZones.Classify). Never
        // edit it to follow a production change.
        private static double FrozenWrap(double deltaDegrees)
        {
            if (deltaDegrees > -180.0 && deltaDegrees <= 180.0)
                return deltaDegrees;
            if (double.IsNaN(deltaDegrees) || double.IsInfinity(deltaDegrees))
                return double.NaN;
            double wrapped = deltaDegrees % 360.0;
            if (wrapped > 180.0)
                wrapped -= 360.0;
            else if (wrapped <= -180.0)
                wrapped += 360.0;
            return wrapped;
        }

        private static double FrozenDistance(
            double lat1, double lon1, double lat2, double lon2, double bodyRadius)
        {
            double dLat = (lat1 - lat2) * Math.PI / 180.0;
            double dLon = FrozenWrap(lon1 - lon2) * Math.PI / 180.0;
            double avgLat = (lat1 + lat2) * 0.5 * Math.PI / 180.0;
            double dx = dLon * Math.Cos(avgLat) * bodyRadius;
            double dy = dLat * bodyRadius;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        private static LaunchSiteZoneHit FrozenClassify(
            double latitude, double longitude, double bodyRadius, double radius, IList<LaunchSiteCircle> alt)
        {
            if (double.IsNaN(latitude) || double.IsNaN(longitude)
                || double.IsNaN(bodyRadius) || bodyRadius <= 0.0)
                return LaunchSiteZoneHit.None;
            if (FrozenDistance(latitude, longitude, -0.0972, -74.5575, bodyRadius) < radius)
                return new LaunchSiteZoneHit { Kind = KscExclusionZone.Pad, SiteName = "KSC", IsKsc = true };
            if (FrozenDistance(latitude, longitude, -0.0502, -74.7300, bodyRadius) < radius)
                return new LaunchSiteZoneHit { Kind = KscExclusionZone.Runway, SiteName = "KSC", IsKsc = true };
            if (alt == null)
                return LaunchSiteZoneHit.None;
            for (int i = 0; i < alt.Count; i++)
            {
                LaunchSiteCircle c = alt[i];
                if (c.Kind == KscExclusionZone.None)
                    continue;
                if (FrozenDistance(latitude, longitude, c.Latitude, c.Longitude, bodyRadius) < radius)
                    return new LaunchSiteZoneHit { Kind = c.Kind, SiteName = c.SiteName, IsKsc = false };
            }
            return LaunchSiteZoneHit.None;
        }
    }
}
