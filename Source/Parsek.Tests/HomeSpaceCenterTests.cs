using Xunit;

namespace Parsek.Tests
{
    // Sequential: LaunchSiteWrapAndCacheTests replaces Current while it runs.
    [Collection("Sequential")]
    public class HomeSpaceCenterTests
    {
        [Fact]
        public void Current_IsStock()
        {
            Assert.Same(HomeSpaceCenter.Stock, LiveHomeSpaceCenter.Current);
        }

        [Fact]
        public void Stock_VersionIsZero()
        {
            Assert.Equal(0, HomeSpaceCenter.Stock.Version);
        }

        [Fact]
        public void Stock_FieldsEqualTheStockConstants()
        {
            HomeSpaceCenter stock = HomeSpaceCenter.Stock;
            Assert.Equal(HomeSpaceCenter.StockPadLatitude, stock.PadLatitude);
            Assert.Equal(HomeSpaceCenter.StockPadLongitude, stock.PadLongitude);
            Assert.Equal(HomeSpaceCenter.StockRunwayStartLatitude, stock.RunwayStartLatitude);
            Assert.Equal(HomeSpaceCenter.StockRunwayStartLongitude, stock.RunwayStartLongitude);
        }

        [Fact]
        public void Stock_FieldsEqualTheSpawnCollisionDetectorConstants()
        {
            HomeSpaceCenter stock = HomeSpaceCenter.Stock;
            Assert.Equal(SpawnCollisionDetector.KscPadLatitude, stock.PadLatitude);
            Assert.Equal(SpawnCollisionDetector.KscPadLongitude, stock.PadLongitude);
            Assert.Equal(SpawnCollisionDetector.KscRunwayLatitude, stock.RunwayStartLatitude);
            Assert.Equal(SpawnCollisionDetector.KscRunwayLongitude, stock.RunwayStartLongitude);
        }

        [Fact]
        public void Stock_ValuesAreTheStockKscPositions()
        {
            // The literal stock positions, so a change to the constants themselves reds here
            // and not only in the equality cells above.
            Assert.Equal(-0.0972, HomeSpaceCenter.StockPadLatitude);
            Assert.Equal(-74.5575, HomeSpaceCenter.StockPadLongitude);
            Assert.Equal(-0.048685, HomeSpaceCenter.StockRunwayStartLatitude);
            Assert.Equal(-74.724506, HomeSpaceCenter.StockRunwayStartLongitude);
        }

        [Fact]
        public void ClassifyKscExclusionZone_ReadsTheHomeCenterPositions()
        {
            const double kerbinRadius = 600000.0;
            HomeSpaceCenter home = LiveHomeSpaceCenter.Current;
            Assert.Equal(KscExclusionZone.Pad,
                SpawnCollisionDetector.ClassifyKscExclusionZone(
                    home.PadLatitude, home.PadLongitude, kerbinRadius,
                    SpawnCollisionDetector.DefaultKscExclusionRadiusMeters));
            Assert.Equal(KscExclusionZone.Runway,
                SpawnCollisionDetector.ClassifyKscExclusionZone(
                    home.RunwayStartLatitude, home.RunwayStartLongitude, kerbinRadius,
                    SpawnCollisionDetector.DefaultKscExclusionRadiusMeters));
        }
    }
}
