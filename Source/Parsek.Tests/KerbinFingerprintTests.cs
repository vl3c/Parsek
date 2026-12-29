using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>Which Kerbin a race runs on (multiplayer R2-02, design 7.2 and 7.3, case 24).</summary>
    public class KerbinFingerprintTests
    {
        internal static KerbinReading Stock() => new KerbinReading
        {
            HasTerrain = true,
            RadiusMeters = 600000.0,
            RotationSeconds = 21549.425183089825,
            GravParameter = 3.5316e12,
            HasSpaceCenter = true,
            SpaceCenterX = 157000.0,
            SpaceCenterY = -1000.0,
            SpaceCenterZ = -570000.0,
            // As the game holds it, a float.
            SpaceCenterRise = 42.7f,
            SpaceCenterAngle = -15.0,
            Heights = KerbinFingerprint.Points.Select(p => p.HeightMeters).ToArray(),
        };

        private static string Changed(Action<KerbinReading> change)
        {
            KerbinReading kerbin = Stock();
            change(kerbin);
            return KerbinFingerprint.FindDifference(kerbin);
        }

        [Fact]
        public void StockKerbin_HasNoDifference_NorHasAnotherMachinesRounding()
        {
            Assert.Null(KerbinFingerprint.FindDifference(Stock()));
            Assert.Null(Changed(k => k.Heights = k.Heights.Select(h => h + 0.01).ToArray()));
            Assert.Null(Changed(k => k.GravParameter *= 1.000001));
        }

        [Fact]
        public void EachDifference_HasItsOwnWords_InAnyCulture()
        {
            CultureInfo before = Thread.CurrentThread.CurrentCulture;
            Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            try
            {
                Assert.Equal("mod:KSCSwitcher", Changed(k => k.PlanetMod = "KSCSwitcher"));
                Assert.Equal("no-terrain", Changed(k => { k.HasTerrain = false; k.Heights = null; }));
                Assert.Equal("radius:600100.5", Changed(k => k.RadiusMeters = 600100.5));
                Assert.Equal("rotation:21600", Changed(k => k.RotationSeconds = 21600.0));
                Assert.Equal("gravity:3000000000000", Changed(k => k.GravParameter = 3e12));
                Assert.Equal("no-space-center", Changed(k => k.HasSpaceCenter = false));
                Assert.Equal("space-center:157000,-1000,-570000,60.5,-15", Changed(k => k.SpaceCenterRise = 60.5));
                Assert.StartsWith("space-center:", Changed(k => k.SpaceCenterX = -157000.0));
                Assert.StartsWith("space-center:", Changed(k => k.SpaceCenterY = 0.0));
                Assert.StartsWith("space-center:", Changed(k => k.SpaceCenterZ = 570000.0));
                Assert.StartsWith("space-center:", Changed(k => k.SpaceCenterAngle = 0.0));
                Assert.Equal("height:45.29,136.11=9000.5", Changed(k => k.Heights[2] = 9000.5));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = before;
            }
        }

        [Fact]
        public void EveryPointCounts_AndANumberThatIsNone()
        {
            for (int i = 0; i < KerbinFingerprint.Points.Length; i++)
            {
                Assert.StartsWith("height:", Changed(k => k.Heights[i] += 1.5));
                Assert.StartsWith("height:", Changed(k => k.Heights[i] -= 1.5));
                Assert.StartsWith("height:", Changed(k => k.Heights[i] = double.NaN));
            }
            Assert.Equal("radius:NaN", Changed(k => k.RadiusMeters = double.NaN));
        }

        [Theory]
        [InlineData("KSCSwitcher", true)]
        [InlineData("kscswitcher", true)]
        // What a planet pack makes of Kerbin is measured (R7-17).
        [InlineData("Kopernicus", false)]
        [InlineData("KerbalKonstructs", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void PlanetMods(string assembly, bool expected)
        {
            Assert.Equal(expected, KerbinFingerprint.IsPlanetMod(assembly));
        }

        /// <summary>A race lays flat ground, which answers height queries near its site and may answer
        /// them on the opposite side of Kerbin. The pad is the one point on such ground.</summary>
        [Fact]
        public void ThePoints_LieOffEveryFlatGround_ExceptThePad()
        {
            Assert.Equal(HomeSpaceCenter.StockPadLongitude, KerbinFingerprint.Points[0].Longitude);
            foreach (KerbinFingerprint.GroundPoint p in KerbinFingerprint.Points.Skip(1))
                foreach (SiteRow site in SiteTable.Get(RaceFormat.SiteTableKerbinEquator1))
                {
                    Assert.True(LaunchAreaGeometry.SurfaceDistanceMeters(p.Latitude, p.Longitude,
                        site.CentreLatitude, site.CentreLongitude, 600000.0) > 15000.0, p.Latitude + " at site " + site.SiteSlot);
                    Assert.True(LaunchAreaGeometry.SurfaceDistanceMeters(p.Latitude, p.Longitude,
                        -site.CentreLatitude, site.CentreLongitude + 180.0, 600000.0) > 15000.0, p.Latitude + " opposite site " + site.SiteSlot);
                }
        }
    }
}
