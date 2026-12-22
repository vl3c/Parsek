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

        /// <summary>The provisional rows (the spots spikes S4b and S5 flew); S1b replaces them.</summary>
        [Theory]
        [InlineData(1, 106.7, 135.0)]
        [InlineData(2, 18.8, 520.0)]
        [InlineData(3, -162.3, 676.0)]
        public void OtherSites_AreTheStockLayoutTurnedAboutTheAxis(int slot, double centreLongitude, double height)
        {
            SiteRow s = Rows[0], r = Rows[slot];
            Assert.Equal(centreLongitude, r.CentreLongitude);
            Assert.Equal(height, r.GroundHeightMeters);
            Assert.Equal(s.CentreLatitude, r.CentreLatitude);
            Assert.Equal(s.PadLatitude, r.PadLatitude);
            Assert.Equal(s.RunwayThresholdLatitude, r.RunwayThresholdLatitude);
            Assert.Equal(s.RunwayEndLatitude, r.RunwayEndLatitude);
            Assert.Equal(s.PadLongitude - s.CentreLongitude, r.PadLongitude - r.CentreLongitude, 9);
            Assert.Equal(s.RunwayThresholdLongitude - s.CentreLongitude, r.RunwayThresholdLongitude - r.CentreLongitude, 9);
            Assert.Equal(s.RunwayEndLongitude - s.CentreLongitude, r.RunwayEndLongitude - r.CentreLongitude, 9);
        }

        [Fact]
        public void PointsPastTheDateLine_AreWrapped()
        {
            var r = new SiteRow(3, 179.95, 0.0);
            Assert.Equal(-179.9675, r.PadLongitude, 9);
            Assert.Equal(179.86, r.RunwayThresholdLongitude, 9);
            Assert.Equal(-179.8972, r.RunwayEndLongitude, 9);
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
                    Assert.Equal(own, InAnArea(r, other.RunwayEndLatitude, other.RunwayEndLongitude));
                    Assert.Equal(own, InAnArea(r, other.RunwayEndLatitude,
                        0.5 * (other.RunwayThresholdLongitude + other.RunwayEndLongitude)));
                }
                // The middle of the space center, between the pad and the runway, is no launch area.
                Assert.False(InAnArea(r, r.CentreLatitude, r.CentreLongitude));
                // Stock's Runway27 spawn point (RACE-0's reading) lies on the strip.
                Assert.True(InAnArea(Rows[0], -0.05022, -74.49267));
            }
        }

        private static bool InAnArea(SiteRow row, double latitude, double longitude)
            => row.LaunchAreas.Any(a => LaunchAreaGeometry.Contains(a, latitude, longitude, KerbinRadius));
    }
}
