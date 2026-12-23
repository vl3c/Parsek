using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// One site of a race: where its space center's fixed points are on Kerbin (degrees), how high
    /// its flat ground is (metres above sea level) and which areas count as its launch areas.
    /// Every site is the stock KSC turned about Kerbin's axis, so its points are the stock ones at
    /// the same latitude with the longitude shifted.
    /// </summary>
    internal sealed class SiteRow
    {
        internal const double StockCentreLatitude = -0.074;
        internal const double StockCentreLongitude = -74.64;
        internal const double StockGroundHeightMeters = 66.0;

        /// <summary>The two ends of the runway's own surface, measured in the game (spike S4a). Its
        /// west end lies some 100 m outside the threshold that <see cref="HomeSpaceCenter"/>
        /// names.</summary>
        internal const double StockRunwayWestLatitude = -0.0485;
        internal const double StockRunwayWestLongitude = -74.7395;
        internal const double StockRunwayEastLatitude = -0.0503;
        internal const double StockRunwayEastLongitude = -74.4774;

        /// <summary>Half the paved strip, an estimate; the solid surface around it is 190 m
        /// wide.</summary>
        internal const double RunwayHalfWidthMeters = 35.0;

        internal const double PadAreaRadiusMeters = 100.0;
        internal const double RunwayAreaMarginMeters = 50.0;

        internal readonly int Slot;

        /// <summary>The centre of the footprint, midway between the pad and the runway.</summary>
        internal readonly double CentreLatitude;
        internal readonly double CentreLongitude;

        /// <summary>The natural ground height the site is flattened at.</summary>
        internal readonly double GroundHeightMeters;

        /// <summary>The turn about Kerbin's axis, degrees east, and the rise that take the stock KSC
        /// here; see <see cref="SitePlacementMath"/>.</summary>
        internal readonly double LongitudeShift;
        internal readonly double HeightAboveStockMeters;

        internal readonly double PadLatitude;
        internal readonly double PadLongitude;

        /// <summary>The runway's west threshold, where stock sets a plane down.</summary>
        internal readonly double RunwayThresholdLatitude;
        internal readonly double RunwayThresholdLongitude;

        /// <summary>The pad circle and the runway strip, each with its margin (design 7.3); the
        /// only definition of a race's launch areas. Test with
        /// <see cref="LaunchAreaGeometry.Contains"/>.</summary>
        internal readonly IReadOnlyList<LaunchArea> LaunchAreas;

        /// <summary>What the grass plates under the buildings are multiplied by, per channel, so that
        /// they match the ground here as they match the stock KSC's (measured on daylight pictures, the
        /// faint difference stock has kept); all 1 at the stock KSC. Looks only.</summary>
        internal readonly float GrassRed;
        internal readonly float GrassGreen;
        internal readonly float GrassBlue;

        internal bool HasGrassTint => GrassRed != 1f || GrassGreen != 1f || GrassBlue != 1f;

        internal SiteRow(int slot, double centreLongitude, double groundHeightMeters,
            float grassRed = 1f, float grassGreen = 1f, float grassBlue = 1f)
        {
            GrassRed = grassRed;
            GrassGreen = grassGreen;
            GrassBlue = grassBlue;
            double shift = LaunchAreaGeometry.WrappedDeltaLongitudeDegrees(centreLongitude, StockCentreLongitude);
            Slot = slot;
            CentreLatitude = StockCentreLatitude;
            CentreLongitude = centreLongitude;
            GroundHeightMeters = groundHeightMeters;
            LongitudeShift = shift;
            HeightAboveStockMeters = groundHeightMeters - StockGroundHeightMeters;
            PadLatitude = HomeSpaceCenter.StockPadLatitude;
            PadLongitude = Shifted(HomeSpaceCenter.StockPadLongitude, shift);
            RunwayThresholdLatitude = HomeSpaceCenter.StockRunwayThresholdLatitude;
            RunwayThresholdLongitude = Shifted(HomeSpaceCenter.StockRunwayThresholdLongitude, shift);
            LaunchAreas = new[]
            {
                LaunchArea.Circle(PadLatitude, PadLongitude, PadAreaRadiusMeters),
                LaunchArea.Strip(StockRunwayWestLatitude, Shifted(StockRunwayWestLongitude, shift),
                    StockRunwayEastLatitude, Shifted(StockRunwayEastLongitude, shift),
                    RunwayHalfWidthMeters, RunwayAreaMarginMeters),
            };
        }

        private static double Shifted(double longitude, double shift)
            => LaunchAreaGeometry.WrappedDeltaLongitudeDegrees(longitude + shift, 0.0);
    }

    /// <summary>
    /// The site tables a race can name (<c>RaceLink.SiteTableId</c>, design 7.3): plain data every
    /// game of a race must agree on. Once a build with a table is released its rows are frozen: a
    /// changed site is a new table id, because vessels stand on the old one.
    /// The grass tint alone may change: nothing stands on it.
    /// </summary>
    internal static class SiteTable
    {
        /// <summary>
        /// Rows by slot, sites 1 to 3 at their natural ground height. Picked by spike S1b's fine scan
        /// (docs/dev/plans/multiplayer/r0-spikes.md): the footprint is dry and the step at the edge of
        /// the levelled ground is small, at site 2 as small as that plateau allows.
        /// </summary>
        private static readonly SiteRow[] KerbinEquator1 =
        {
            new SiteRow(0, SiteRow.StockCentreLongitude, SiteRow.StockGroundHeightMeters),
            new SiteRow(1, 106.7, 135.0, 0.56f, 0.71f, 0.56f),
            new SiteRow(2, 18.8, 520.0, 0.69f, 0.72f, 0.60f),
            new SiteRow(3, -166.56, 716.0, 0.59f, 0.73f, 0.63f),
        };

        /// <summary>The rows of a table, indexed by slot; null for an id this build does not know.</summary>
        internal static IReadOnlyList<SiteRow> Get(string siteTableId)
            => siteTableId == RaceFormat.SiteTableKerbinEquator1 ? KerbinEquator1 : null;
    }
}
