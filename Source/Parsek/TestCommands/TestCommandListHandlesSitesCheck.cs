using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.TestCommands
{
    /// <summary>
    /// The optional comparison of <c>ListHandles kind=sites</c> (multiplayer T-46):
    /// <c>expectSite=&lt;slot&gt; tolerance=&lt;metres&gt;</c> measures how far the space center the
    /// game works with lies from the one <see cref="SiteTable"/> gives that slot, and answers
    /// <c>ok</c> or <c>mismatch</c> per fact. The answer stays OK either way: a lane pins the
    /// line, as it pins the <c>match=</c> of <c>kind=chains</c>.
    /// </summary>
    internal static class TestCommandSitesCheck
    {
        internal const string ExpectSiteArgKey = "expectSite";
        internal const string ToleranceArgKey = "tolerance";

        /// <summary>Either arg on a family other than <c>sites</c>.</summary>
        internal const string ExpectSiteKindMismatchReason = "expect-site-kind-mismatch";

        /// <summary><c>expectSite=</c> that is no slot of the table, or missing beside a
        /// <c>tolerance=</c>.</summary>
        internal const string ExpectSiteInvalidReason = "expect-site-invalid";

        /// <summary><c>tolerance=</c> that is missing, not a finite number or not above 0.</summary>
        internal const string ToleranceInvalidReason = "tolerance-invalid";

        /// <summary>The fact word of a check line.</summary>
        internal const string CheckFact = "check";
        internal const string OkResult = "ok";
        internal const string MismatchResult = "mismatch";

        /// <summary>What is compared, in report order: the working space center (place and height),
        /// the recovery reference point (both where stock has them or both where Kopernicus puts them), the pad's and the runway's launch points (place only, their
        /// height goes with the building's level) and the terrain height at the site's pad.</summary>
        internal static readonly string[] CheckNames = { "spaceCenter", "recovery", "pad", "runway", "ground" };

        // The stock KSC as lanes RACE-0 and SITES-1 measured it: its transform, and the terrain at the pad.
        internal const double StockSpaceCenterLatitude = -0.09175;
        internal const double StockSpaceCenterLongitude = -74.629685;
        internal const double StockSpaceCenterAltitude = 67.525;
        internal const double StockPadTerrainMeters = 64.785;

        // Kopernicus stands stock's SpaceCenter object, and with it the recovery reference point, on the
        // origin of the "KSC" city when the game starts (its Components/KSC.cs, Start), 312 m east of
        // stock's place for it. The city, pad and runway stay. The origin is stock's own radial
        // (157000, -1000, -570000) at its offset of 42.7 m.
        internal const double CityOriginLatitude = -0.09691;
        internal const double CityOriginLongitude = -74.60039;
        internal const double CityOriginAltitude = 42.7;

        private const double BodyRadiusMeters = 600000.0;

        /// <summary>
        /// Parses the two args, which come together or not at all; <paramref name="slot"/> is -1 when
        /// neither is given. Fail-closed: a comparison silently skipped would read as one that passed.
        /// </summary>
        internal static bool TryParse(string siteRaw, string toleranceRaw, ListHandlesKind kind,
            out int slot, out double tolerance, out string rejectReason)
        {
            slot = -1;
            tolerance = 0.0;
            rejectReason = null;
            if (siteRaw == null && toleranceRaw == null)
                return true;
            if (kind != ListHandlesKind.Sites)
                rejectReason = ExpectSiteKindMismatchReason;
            else if (!int.TryParse(siteRaw, NumberStyles.None, CultureInfo.InvariantCulture, out slot)
                || slot >= SiteTable.Get(RaceFormat.SiteTableKerbinEquator1).Count)
                rejectReason = ExpectSiteInvalidReason;
            else if (!double.TryParse(toleranceRaw, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out tolerance)
                || !(tolerance > 0.0) || double.IsInfinity(tolerance))
                rejectReason = ToleranceInvalidReason;
            if (rejectReason == null)
                return true;
            slot = -1;
            return false;
        }

        /// <summary>On the tolerance is inside it; a fact that could not be read (NaN) is not.</summary>
        internal static bool Within(double offMeters, double tolerance) => offMeters <= tolerance;

        /// <summary>How far each of <see cref="CheckNames"/> lies from the site's row, in metres; NaN for
        /// a fact that could not be read, all of them on another home world.</summary>
        internal static double[] Offsets(SitesReading r, SiteRow site)
        {
            var off = new[] { double.NaN, double.NaN, double.NaN, double.NaN, double.NaN };
            if (r.BodyName != SiteTable.BodyName)
                return off;
            double rise = site.HeightAboveStockMeters;
            if (r.SpaceCenterFound || r.RecoveryFound)
            {
                // One of the two places for both facts: the object on one and the reference on the other is
                // an error, so the second fact is not free to pick its own.
                double lat = r.SpaceCenterFound ? r.SpaceCenterLatitude : r.RecoveryLatitude;
                double lon = r.SpaceCenterFound ? r.SpaceCenterLongitude : r.RecoveryLongitude;
                double stockLongitude = SitePlacementMath.LongitudeEast(StockSpaceCenterLongitude, site.LongitudeShift);
                double cityLongitude = SitePlacementMath.LongitudeEast(CityOriginLongitude, site.LongitudeShift);
                bool onCity = Distance(lat, lon, CityOriginLatitude, cityLongitude)
                    < Distance(lat, lon, StockSpaceCenterLatitude, stockLongitude);
                double centreLatitude = onCity ? CityOriginLatitude : StockSpaceCenterLatitude;
                double centreLongitude = onCity ? cityLongitude : stockLongitude;
                if (r.SpaceCenterFound)
                {
                    double along = Distance(lat, lon, centreLatitude, centreLongitude);
                    double up = r.SpaceCenterAltitude - ((onCity ? CityOriginAltitude : StockSpaceCenterAltitude) + rise);
                    off[0] = Math.Sqrt(along * along + up * up);
                }
                if (r.RecoveryFound)
                    off[1] = Distance(r.RecoveryLatitude, r.RecoveryLongitude, centreLatitude, centreLongitude);
            }
            if (r.LaunchSites != null)
                foreach (LaunchSitePointRow point in r.LaunchSites)
                {
                    if (!point.Facility || point.Source == SitePointSource.None)
                        continue;
                    // By point, not by site: the runway has a second one, Runway27, at its other end.
                    if (point.PointName == "LaunchPad")
                        off[2] = Distance(point.Latitude, point.Longitude, site.PadLatitude, site.PadLongitude);
                    else if (point.PointName == "Runway")
                        off[3] = RunwayOffset(point, site);
                }
            string pad = TestCommandSitesReadback.SamplePoints[site.SiteSlot == 0 ? 0 : site.SiteSlot + 2].Name;
            if (r.Samples != null)
                foreach (TerrainSampleRow sample in r.Samples)
                    if (sample.Name == pad && sample.Measured)
                        off[4] = Math.Abs(sample.Height - (StockPadTerrainMeters + rise));
            return off;
        }

        /// <summary>Adds the comparison to a built payload; <paramref name="slot"/> -1 adds nothing.</summary>
        internal static void AddTo(List<KeyValuePair<string, string>> payload, SitesReading r, int slot, double tolerance)
        {
            if (slot < 0)
                return;
            double[] off = Offsets(r, SiteTable.Get(RaceFormat.SiteTableKerbinEquator1)[slot]);
            int mismatches = 0;
            foreach (double o in off)
                if (!Within(o, tolerance))
                    mismatches++;
            CultureInfo ic = CultureInfo.InvariantCulture;
            payload.Add(new KeyValuePair<string, string>(ExpectSiteArgKey, slot.ToString(ic)));
            payload.Add(new KeyValuePair<string, string>(ToleranceArgKey, TestCommandSitesReadback.FormatMetres(tolerance)));
            payload.Add(new KeyValuePair<string, string>("mismatches", mismatches.ToString(ic)));
            for (int i = 0; i < CheckNames.Length; i++)
            {
                string key = CheckFact + i.ToString(ic);
                payload.Add(new KeyValuePair<string, string>(key, CheckNames[i]));
                payload.Add(new KeyValuePair<string, string>(key + "off", TestCommandSitesReadback.FormatMetres(off[i])));
                payload.Add(new KeyValuePair<string, string>(key + "result", Within(off[i], tolerance) ? OkResult : MismatchResult));
            }
        }

        /// <summary>One <c>listhandles sites check index= name= site= off= tolerance= result=</c> line per
        /// compared fact, then <c>listhandles sites checked site= tolerance= mismatches=</c>, read out of the
        /// built payload; none when nothing was compared.</summary>
        internal static List<string> LogLines(IReadOnlyList<KeyValuePair<string, string>> payload, ListHandlesKind kind)
        {
            var lines = new List<string>();
            if (kind != ListHandlesKind.Sites || payload == null)
                return lines;
            var values = new Dictionary<string, string>();
            foreach (KeyValuePair<string, string> kv in payload)
                values[kv.Key] = kv.Value;
            if (!values.TryGetValue(ExpectSiteArgKey, out string site))
                return lines;
            string tolerance = values[ToleranceArgKey];
            for (int i = 0; i < CheckNames.Length; i++)
            {
                string key = CheckFact + i.ToString(CultureInfo.InvariantCulture);
                lines.Add(TestCommandSitesReadback.SitesLogLinePrefix + " " + CheckFact
                    + " index=" + i.ToString(CultureInfo.InvariantCulture) + " name=" + values[key]
                    + " site=" + site + " off=" + values[key + "off"] + " tolerance=" + tolerance
                    + " result=" + values[key + "result"]);
            }
            lines.Add(TestCommandSitesReadback.SitesLogLinePrefix + " checked site=" + site
                + " tolerance=" + tolerance + " mismatches=" + values["mismatches"]);
            return lines;
        }

        // A plane's start spot goes with the runway building's level: the nearest of the three counts.
        private static double RunwayOffset(LaunchSitePointRow point, SiteRow site)
        {
            double full = Distance(point.Latitude, point.Longitude, site.RunwayStartLatitude, site.RunwayStartLongitude);
            double first = Distance(point.Latitude, point.Longitude, HomeSpaceCenter.FirstLevelRunwayStartLatitude,
                SitePlacementMath.LongitudeEast(HomeSpaceCenter.FirstLevelRunwayStartLongitude, site.LongitudeShift));
            double second = Distance(point.Latitude, point.Longitude, HomeSpaceCenter.SecondLevelRunwayStartLatitude,
                SitePlacementMath.LongitudeEast(HomeSpaceCenter.SecondLevelRunwayStartLongitude, site.LongitudeShift));
            return Math.Min(full, Math.Min(first, second));
        }

        private static double Distance(double lat1, double lon1, double lat2, double lon2)
            => LaunchAreaGeometry.SurfaceDistanceMeters(lat1, lon1, lat2, lon2, BodyRadiusMeters);
    }
}
