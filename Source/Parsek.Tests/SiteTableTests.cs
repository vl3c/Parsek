using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The race's site table (multiplayer R2-01, design 7.3).</summary>
    public class SiteTableTests
    {
        private const double KerbinRadius = 600000.0;

        private static IReadOnlyList<SiteRow> Rows => SiteTable.Get(RaceFormat.SiteTableKerbinEquator1);

        /// <summary>Stock's two runway launch points as measured in game lie within 10 m of the table's
        /// middle line, which is how the in-game check reads a turned space center.</summary>
        [Theory]
        [InlineData(-0.048910, -74.710144)]
        [InlineData(-0.050335, -74.506422)]
        public void TheRunwaysMiddleLine_PassesTheLaunchPoints(double latitude, double longitude)
        {
            LaunchArea line = LaunchArea.Strip(SiteRow.StockRunwayWestLatitude, SiteRow.StockRunwayWestLongitude,
                SiteRow.StockRunwayEastLatitude, SiteRow.StockRunwayEastLongitude, 0.0, 10.0);
            Assert.True(LaunchAreaGeometry.Contains(line, latitude, longitude, 600000.0));
            Assert.False(LaunchAreaGeometry.Contains(line, latitude + 0.002, longitude, 600000.0));
        }

        [Fact]
        public void OneRowPerSeat_AndAnUnknownIdHasNone()
        {
            Assert.Equal(Enumerable.Range(0, RaceLinkCodec.MaxSiteSlot + 1), Rows.Select(r => r.Slot));
            Assert.Null(SiteTable.Get("kerbin-equator-2"));
            Assert.Null(SiteTable.Get(null));
        }

        [Fact]
        public void Site0_IsTheStockSpaceCenter_BitForBit()
        {
            SiteRow r = Rows[0];
            HomeSpaceCenter stock = HomeSpaceCenter.Stock;
            Assert.Equal(stock.PadLatitude, r.PadLatitude);
            Assert.Equal(stock.PadLongitude, r.PadLongitude);
            Assert.Equal(stock.RunwayThresholdLatitude, r.RunwayThresholdLatitude);
            Assert.Equal(stock.RunwayThresholdLongitude, r.RunwayThresholdLongitude);
            Assert.Equal(-74.64, r.CentreLongitude);
            Assert.Equal(66.0, r.GroundHeightMeters);
        }

        /// <summary>The rows spike S1b's scan of 2026-12-23 settled.</summary>
        [Theory]
        [InlineData(1, 106.7, 135.0)]
        [InlineData(2, 18.8, 520.0)]
        [InlineData(3, -166.56, 716.0)]
        public void OtherSites_AreTheStockLayoutTurnedAboutTheAxis(int slot, double centreLongitude, double height)
        {
            SiteRow s = Rows[0], r = Rows[slot];
            Assert.Equal(centreLongitude, r.CentreLongitude);
            Assert.Equal(height, r.GroundHeightMeters);
            Assert.Equal(s.CentreLatitude, r.CentreLatitude);
            Assert.Equal(s.PadLatitude, r.PadLatitude);
            Assert.Equal(s.RunwayThresholdLatitude, r.RunwayThresholdLatitude);
            Assert.Equal(Strip(s).Latitude, Strip(r).Latitude);
            Assert.Equal(Strip(s).EndLatitude, Strip(r).EndLatitude);
            Assert.Equal(s.PadLongitude - s.CentreLongitude, r.PadLongitude - r.CentreLongitude, 9);
            Assert.Equal(s.RunwayThresholdLongitude - s.CentreLongitude, r.RunwayThresholdLongitude - r.CentreLongitude, 9);
            Assert.Equal(Strip(s).Longitude - s.CentreLongitude, Strip(r).Longitude - r.CentreLongitude, 9);
            Assert.Equal(Strip(s).EndLongitude - s.CentreLongitude, Strip(r).EndLongitude - r.CentreLongitude, 9);
        }

        /// <summary>The stock KSC keeps stock's grass; the ground everywhere else is darker.</summary>
        [Fact]
        public void GrassTint_DarkensEverySiteButStocks()
        {
            foreach (SiteRow r in SiteTable.Get(RaceFormat.SiteTableKerbinEquator1))
            {
                Assert.Equal(r.Slot != 0, r.HasGrassTint);
                foreach (float channel in new[] { r.GrassRed, r.GrassGreen, r.GrassBlue })
                    Assert.InRange(channel, r.Slot == 0 ? 1f : 0.5f, r.Slot == 0 ? 1f : 0.8f);
            }
        }

        [Fact]
        public void PointsPastTheDateLine_AreWrapped()
        {
            var r = new SiteRow(3, 179.95, 0.0);
            Assert.Equal(-179.9675, r.PadLongitude, 9);
            Assert.Equal(179.86, r.RunwayThresholdLongitude, 9);
            Assert.Equal(179.8505, Strip(r).Longitude, 9);
            Assert.Equal(-179.8874, Strip(r).EndLongitude, 9);
            Assert.True(InAnArea(r, r.RunwayThresholdLatitude, 180.0));
        }

        [Fact]
        public void LaunchAreas_HoldTheSitesOwnPadAndWholeRunway_AndNoOtherSites()
        {
            foreach (SiteRow r in Rows)
            {
                foreach (SiteRow other in Rows)
                {
                    bool own = r == other;
                    Assert.Equal(own, InAnArea(r, other.PadLatitude, other.PadLongitude));
                    Assert.Equal(own, InAnArea(r, other.RunwayThresholdLatitude, other.RunwayThresholdLongitude));
                    LaunchArea strip = Strip(other);
                    Assert.Equal(own, InAnArea(r, strip.Latitude, strip.Longitude));
                    Assert.Equal(own, InAnArea(r, strip.EndLatitude, strip.EndLongitude));
                    Assert.Equal(own, InAnArea(r, 0.5 * (strip.Latitude + strip.EndLatitude),
                        0.5 * (strip.Longitude + strip.EndLongitude)));
                }
                // The middle of the space center, between the pad and the runway, is no launch area.
                Assert.False(InAnArea(r, r.CentreLatitude, r.CentreLongitude));
                // Stock's Runway27 spawn point (RACE-0's reading) lies on the strip.
                Assert.True(InAnArea(Rows[0], -0.05022, -74.49267));
            }
        }

        /// <summary>The strip reaches the margin past each end and the half width plus the margin to
        /// each side: the two lengths swapped would still pass at the sides, but not at the ends.</summary>
        [Fact]
        public void TheRunwayStrip_ReachesItsMarginPastTheEnds_AndHalfWidthPlusMarginToTheSides()
        {
            const double degreesPerMeter = 180.0 / (System.Math.PI * KerbinRadius);
            foreach (SiteRow r in Rows)
            {
                LaunchArea strip = Strip(r);
                double north = strip.EndLatitude - strip.Latitude;
                double east = strip.EndLongitude - strip.Longitude;
                double length = System.Math.Sqrt(north * north + east * east);
                north *= degreesPerMeter / length;
                east *= degreesPerMeter / length;
                foreach (double sign in new[] { -1.0, 1.0 })
                {
                    double lat = sign < 0 ? strip.Latitude : strip.EndLatitude;
                    double lon = sign < 0 ? strip.Longitude : strip.EndLongitude;
                    Assert.True(InAnArea(r, lat + sign * 48.0 * north, lon + sign * 48.0 * east));
                    Assert.False(InAnArea(r, lat + sign * 52.0 * north, lon + sign * 52.0 * east));
                    Assert.True(InAnArea(r, lat + sign * 83.0 * east, lon - sign * 83.0 * north));
                    Assert.False(InAnArea(r, lat + sign * 87.0 * east, lon - sign * 87.0 * north));
                }
            }
        }

        private static LaunchArea Strip(SiteRow row) => row.LaunchAreas.Single(a => a.Kind == LaunchAreaKind.Strip);

        private static bool InAnArea(SiteRow row, double latitude, double longitude)
            => row.LaunchAreas.Any(a => LaunchAreaGeometry.Contains(a, latitude, longitude, KerbinRadius));
    }
}
