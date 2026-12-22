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

        /// <summary>PROVISIONAL: stock's Runway27 spawn point (RACE-0's reading, longitude
        /// -74.4927) moved out by the 0.0055 degrees the west threshold lies outside the Runway
        /// spawn point. Spike S4a's footprint dump has the measured strip.</summary>
        internal const double StockRunwayEndLatitude = -0.0502;
        internal const double StockRunwayEndLongitude = -74.4872;

        /// <summary>PROVISIONAL, as the runway end.</summary>
        internal const double RunwayHalfWidthMeters = 35.0;

        internal const double PadAreaRadiusMeters = 100.0;
        internal const double RunwayAreaMarginMeters = 50.0;

        internal readonly int Slot;

        /// <summary>The centre of the footprint, midway between the pad and the runway.</summary>
        internal readonly double CentreLatitude;
        internal readonly double CentreLongitude;

        /// <summary>The natural ground height the site is flattened at.</summary>
        internal readonly double GroundHeightMeters;

        internal readonly double PadLatitude;
        internal readonly double PadLongitude;

        /// <summary>The runway's west threshold, and its east end.</summary>
        internal readonly double RunwayThresholdLatitude;
        internal readonly double RunwayThresholdLongitude;
        internal readonly double RunwayEndLatitude;
        internal readonly double RunwayEndLongitude;

        /// <summary>The pad circle and the runway strip, each with its margin (design 7.3); the
        /// only definition of a race's launch areas. Test with
        /// <see cref="LaunchAreaGeometry.Contains"/>.</summary>
        internal readonly IReadOnlyList<LaunchArea> LaunchAreas;

        internal SiteRow(int slot, double centreLongitude, double groundHeightMeters)
        {
            double shift = centreLongitude - StockCentreLongitude;
            Slot = slot;
            CentreLatitude = StockCentreLatitude;
            CentreLongitude = centreLongitude;
            GroundHeightMeters = groundHeightMeters;
            PadLatitude = HomeSpaceCenter.StockPadLatitude;
            PadLongitude = Shifted(HomeSpaceCenter.StockPadLongitude, shift);
            RunwayThresholdLatitude = HomeSpaceCenter.StockRunwayThresholdLatitude;
            RunwayThresholdLongitude = Shifted(HomeSpaceCenter.StockRunwayThresholdLongitude, shift);
            RunwayEndLatitude = StockRunwayEndLatitude;
            RunwayEndLongitude = Shifted(StockRunwayEndLongitude, shift);
            LaunchAreas = new[]
            {
                LaunchArea.Circle(PadLatitude, PadLongitude, PadAreaRadiusMeters),
                LaunchArea.Strip(RunwayThresholdLatitude, RunwayThresholdLongitude,
                    RunwayEndLatitude, RunwayEndLongitude,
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
    /// </summary>
    internal static class SiteTable
    {
        /// <summary>
        /// Rows by slot. Sites 1 to 3 are PROVISIONAL: the terrain survey's three spots, where
        /// spikes S4b and S5 flew the moved space center. Spike S1b's fine scan picks the final
        /// ones.
        /// </summary>
        private static readonly SiteRow[] KerbinEquator1 =
        {
            new SiteRow(0, SiteRow.StockCentreLongitude, 66.0),
            new SiteRow(1, 106.7, 135.0),
            new SiteRow(2, 18.8, 520.0),
            new SiteRow(3, -162.3, 676.0),
        };

        /// <summary>The rows of a table, indexed by slot; null for an id this build does not know.</summary>
        internal static IReadOnlyList<SiteRow> Get(string siteTableId)
            => siteTableId == RaceFormat.SiteTableKerbinEquator1 ? KerbinEquator1 : null;
    }
}
