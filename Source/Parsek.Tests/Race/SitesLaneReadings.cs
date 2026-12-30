using System.Collections.Generic;
using System.Linq;
using Parsek.TestCommands;

namespace Parsek.Tests.Race
{
    /// <summary>
    /// What <c>ListHandles kind=sites</c> writes at a race's site or over stock Kerbin, for the tests of the
    /// SITES lanes: the game's own formatter over the values the flights of 2026-12-23 measured, turned and
    /// raised by <see cref="SiteTable"/>.
    /// </summary>
    internal static class SitesLaneReadings
    {
        internal const string Table = RaceFormat.SiteTableKerbinEquator1;
        internal static readonly IReadOnlyList<SiteRow> Rows = SiteTable.Get(Table);

        /// <summary>How far the pad's launch point lies above the first level's in the fully built one.</summary>
        internal const double FullPadMeters = 4.8;

        // The point the stock KSC is placed and turned by (stock's own radial, RaceSitesSequenceTests).
        private const double OriginLatitude = -0.0969, OriginLongitude = -74.6003;

        // The natural ground at the sample points in a single-player game.
        private static readonly double[] StockGround = { 64.785, 64.785, 60.363, 99.860, 540.066, 744.205 };

        // The space center is lifted flat, so higher up its points lie at smaller angles from its origin:
        // a metre at the runway of site 3, more than the lanes' windows allow for.
        private static double Lifted(double degrees, double origin, SiteRow home)
        {
            const double groundRadius = 600066.0;
            return origin + (degrees - origin) * groundRadius / (groundRadius + home.HeightAboveStockMeters);
        }

        // The stock KSC with its first buildings, as SITES-1 measured it at site 0.
        private static LaunchSitePointRow Point(SiteRow home, string name, string editor, double lat, double lon, double alt,
            string point = null)
            => new LaunchSitePointRow
            {
                SiteName = name, PointName = point ?? name, Facility = true, Editor = editor, Source = SitePointSource.Cache,
                Latitude = Lifted(lat, OriginLatitude, home),
                Longitude = SitePlacementMath.LongitudeEast(Lifted(lon, OriginLongitude, home), home.LongitudeShift),
                Altitude = alt + home.HeightAboveStockMeters,
            };

        /// <param name="kopernicus">The space center object where Kopernicus stands it.</param>
        /// <param name="race">False: stock Kerbin, whose home is site 0 and whose ground is natural elsewhere.</param>
        internal static SitesReading Reading(SiteRow home, bool race = true, bool fullyBuilt = false, bool kopernicus = false)
        {
            double lon = SitePlacementMath.LongitudeEast(Lifted(TestCommandSitesCheck.StockSpaceCenterLongitude, OriginLongitude, home), home.LongitudeShift);
            double latitude = Lifted(TestCommandSitesCheck.StockSpaceCenterLatitude, OriginLatitude, home);
            double altitude = TestCommandSitesCheck.StockSpaceCenterAltitude;
            if (kopernicus)
            {
                // As RACE-62 read it at site 1 under Outer Planets Mod (run 2026-12-30_0004), turned to the others.
                latitude = -0.0969099;
                lon = SitePlacementMath.LongitudeEast(106.7396082, home.LongitudeShift - Rows[1].LongitudeShift);
                altitude = 111.798 - Rows[1].HeightAboveStockMeters;
            }
            return new SitesReading
            {
                BodyName = "Kerbin", SpaceCenterFound = true, SpaceCenterLatitude = latitude, SpaceCenterLongitude = lon,
                SpaceCenterAltitude = altitude + home.HeightAboveStockMeters,
                RecoveryFound = true, RecoveryLatitude = latitude, RecoveryLongitude = lon,
                LaunchSites = new List<LaunchSitePointRow>
                {
                    Point(home, "Runway", "SPH", -0.0489043, -74.7101549, 68.98),
                    Point(home, "Runway", "SPH", -0.05022, -74.49266, 68.77, "Runway27"),
                    Point(home, "LaunchPad", "VAB", -0.0972078, -74.5576803, 67.70 + (fullyBuilt ? FullPadMeters : 0.0)),
                },
                Samples = TestCommandSitesReadback.SamplePoints.Select((p, i) => new TerrainSampleRow
                {
                    Name = p.Name, Latitude = p.Latitude, Longitude = p.Longitude, Measured = true,
                    Height = race && i > 2 ? 64.785 + Rows[i - 2].HeightAboveStockMeters : StockGround[i],
                }).ToList(),
            };
        }

        /// <param name="tolerance">Above 0: the lane's step also compares the reading with the home's row.</param>
        internal static void Write(SiteRow home, bool race = true, bool fullyBuilt = false, double tolerance = 0.0, bool kopernicus = false)
        {
            SitesReading reading = Reading(home, race, fullyBuilt, kopernicus);
            List<KeyValuePair<string, string>> payload = TestCommandSitesReadback.BuildPayload(reading);
            TestCommandSitesCheck.AddTo(payload, reading, tolerance > 0.0 ? home.SiteSlot : -1, tolerance);
            foreach (string line in TestCommandSitesReadback.LogLines(payload, ListHandlesKind.Sites)
                .Concat(TestCommandSitesCheck.LogLines(payload, ListHandlesKind.Sites)))
                ParsekLog.Info("TestCommands", line);
        }
    }
}
