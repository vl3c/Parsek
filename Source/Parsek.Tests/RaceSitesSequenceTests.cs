using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>Kerbin as the site steps see it: what stands, and every step in order.</summary>
    internal sealed class FakeRaceSitesWorld : IRaceSitesWorld
    {
        internal readonly List<string> Steps = new List<string>();
        internal readonly List<int> Ground = new List<int>();

        internal readonly List<int> Copies = new List<int>();

        /// <summary>Where the working space center stands.</summary>
        internal int Home;
        internal readonly List<double> Lowered = new List<double>();
        internal bool CameraStands = true;

        /// <summary>The step that refuses, after leaving half its work; with <see cref="Throws"/>
        /// it throws.</summary>
        internal string Fails;
        internal bool Throws;

        internal KerbinReading Kerbin = KerbinFingerprintTests.Stock();

        public KerbinReading ReadKerbin() => Kerbin;

        public string AddGround(IReadOnlyList<SiteRow> sites)
        {
            Steps.Add("add-ground");
            Assert.Empty(Ground);
            Ground.AddRange(Fails == "add-ground" ? sites.Take(1).Select(s => s.SiteSlot) : sites.Select(s => s.SiteSlot));
            return Outcome("add-ground");
        }

        public void RemoveGround()
        {
            Steps.Add("remove-ground");
            Assert.True(Home == 0 || Fails == "move-home-back", "the space center lost its ground");
            Assert.True(Copies.Count == 0 || Fails == "destroy-copies", "a copy lost its ground");
            Ground.Clear();
            Outcome("remove-ground");
        }

        public string MoveHome(SiteRow home)
        {
            Steps.Add("move-home");
            Assert.Equal(0, Home);
            Assert.Contains(home.SiteSlot, Ground);
            Home = home.SiteSlot;
            return Outcome("move-home");
        }

        public void MoveHomeBack()
        {
            if (Home == 0)
                return;
            Steps.Add("move-home-back");
            Outcome("move-home-back");
            Home = 0;
        }

        public string BuildCopies(SiteRow home, IReadOnlyList<SiteRow> sites)
        {
            Steps.Add("build-copies");
            Assert.Equal(Home, home.SiteSlot);
            Assert.Empty(Copies);
            Copies.AddRange(sites.Take(Fails == "build-copies" ? 1 : 3).Select(s => s.SiteSlot));
            return Outcome("build-copies");
        }

        public void DestroyCopies()
        {
            Steps.Add("destroy-copies");
            Outcome("destroy-copies");
            Copies.Clear();
        }

        public bool LowerCamera(double meters)
        {
            Lowered.Add(meters);
            return CameraStands;
        }

        private string Outcome(string step)
        {
            if (Fails != step)
                return null;
            if (Throws)
                throw new InvalidOperationException("broke " + step);
            return "refused " + step;
        }
    }

    /// <summary>The steps behind a site decision (multiplayer R2-03, design 7.3).</summary>
    public class RaceSitesSequenceTests
    {
        private static readonly SitesState Stock = SitesState.Stock;

        private static SitesState Race(int slot) => new SitesState(RaceFormat.SiteTableKerbinEquator1, slot);

        private readonly FakeRaceSitesWorld kerbin = new FakeRaceSitesWorld();

        private SitesOutcome Run(SitesState from, SitesState to)
        {
            kerbin.Steps.Clear();
            return RaceSitesSequence.Run(RaceSitesPlan.Decide(from, to), kerbin);
        }

        /// <summary>Every race save gets all three grounds, the one at the stock KSC included in
        /// none: that one is stock's own.</summary>
        [Theory]
        [InlineData(0, "add-ground,build-copies", "destroy-copies,remove-ground")]
        [InlineData(2, "add-ground,move-home,build-copies", "destroy-copies,move-home-back,remove-ground")]
        public void Apply_ThenRestore_LeavesNothing(int home, string apply, string restore)
        {
            SitesOutcome o = Run(Stock, Race(home));
            Assert.True(o.Standing.SameAs(Race(home)));
            Assert.Null(o.FailedStep);
            Assert.Equal(new[] { 1, 2, 3 }, kerbin.Ground);
            Assert.Equal(home, kerbin.Home);
            Assert.Equal(new[] { 0, 1, 2, 3 }.Where(s => s != home), kerbin.Copies);
            Assert.Equal(apply, string.Join(",", kerbin.Steps));

            o = Run(Race(home), Stock);
            Assert.True(o.Standing.IsStock);
            Assert.Null(o.FailedStep);
            Assert.Empty(kerbin.Ground);
            Assert.Equal(0, kerbin.Home);
            Assert.Empty(kerbin.Copies);
            Assert.Equal(restore, string.Join(",", kerbin.Steps));
        }

        [Fact]
        public void AnotherRace_StartsFromStock()
        {
            Run(Stock, Race(2));
            Assert.True(Run(Race(2), Race(1)).Standing.SameAs(Race(1)));
            Assert.Equal("destroy-copies,move-home-back,remove-ground,add-ground,move-home,build-copies", string.Join(",", kerbin.Steps));
            Assert.Equal(new[] { 1, 2, 3 }, kerbin.Ground);
            Assert.Equal(1, kerbin.Home);
        }

        [Theory]
        [InlineData("add-ground", false, "refused add-ground")]
        [InlineData("add-ground", true, "InvalidOperationException: broke add-ground")]
        [InlineData("move-home", false, "refused move-home")]
        [InlineData("move-home", true, "InvalidOperationException: broke move-home")]
        [InlineData("build-copies", false, "refused build-copies")]
        [InlineData("build-copies", true, "InvalidOperationException: broke build-copies")]
        public void AFailedApply_TakesBackWhatItLeft(string step, bool throws, string reason)
        {
            kerbin.Fails = step;
            kerbin.Throws = throws;
            SitesOutcome o = Run(Stock, Race(2));
            Assert.True(o.Standing.IsStock);
            Assert.Equal(step, o.FailedStep);
            Assert.Equal(reason, o.Reason);
            Assert.Empty(kerbin.Ground);
            Assert.Empty(kerbin.Copies);
            Assert.Equal(0, kerbin.Home);
        }

        /// <summary>A restore that breaks is reported and does not go on to build another race on
        /// top of what is left.</summary>
        [Theory]
        [InlineData("destroy-copies")]
        [InlineData("move-home-back")]
        [InlineData("remove-ground")]
        public void AFailedRestore_IsReported_AndNothingIsBuiltOnIt(string step)
        {
            Run(Stock, Race(2));
            kerbin.Fails = step;
            kerbin.Throws = true;
            SitesOutcome o = Run(Race(2), Race(1));
            Assert.True(o.Standing.IsStock);
            Assert.Equal(step, o.FailedStep);
            Assert.Equal("destroy-copies,move-home-back,remove-ground", string.Join(",", kerbin.Steps));
            Assert.Empty(kerbin.Ground);
        }
    }

    /// <summary>
    /// The placement numbers of the sites. The expected values are the ones spike S4b computed on its
    /// own and flew on 2026-12-22 (the space center stood right at all three), from the stock patch
    /// at (157000, -3000, -570000), angle 220, offset 0. Site 3 has moved since (S1b); its values are
    /// the same turn worked out apart from this code.
    /// </summary>
    public class SitePlacementMathTests
    {
        private static SiteRow Site(int slot) => SiteTable.Get(RaceFormat.SiteTableKerbinEquator1)[slot];

        [Theory]
        [InlineData(0, 157000.0, -570000.0, -140.0, 0.0)]
        [InlineData(1, -170286.672, 566172.6, 41.34, 69.0)]
        [InlineData(2, 559552.438, 190918.969, -46.56, 454.0)]
        [InlineData(3, -574940.127, -137814.549, 128.08, 650.0)]
        public void ThePatchOfASite(int slot, double x, double z, double angle, double rise)
        {
            SitePlacementMath.TurnEast(157000.0, -570000.0, Site(slot).LongitudeShift, out double tx, out double tz);
            Assert.InRange(tx, x - 0.1, x + 0.1);
            Assert.InRange(tz, z - 0.1, z + 0.1);
            Assert.Equal(angle, SitePlacementMath.PatchAngle(220.0, Site(slot)), 6);
            Assert.Equal(rise, Site(slot).HeightAboveStockMeters, 9);
        }

        /// <summary>From the stock space center at (157000, -1000, -570000), angle -15, offset 42.7;
        /// its point is turned like the patch's.</summary>
        [Theory]
        [InlineData(0, -15.0, 42.7)]
        [InlineData(1, 163.66, 111.7)]
        [InlineData(2, -108.44, 496.7)]
        [InlineData(3, 76.92, 692.7)]
        public void TheSpaceCenterOfASite(int slot, double angle, double offset)
        {
            Assert.Equal(angle, SitePlacementMath.CityAngle(-15.0, Site(slot)), 6);
            Assert.Equal(Site(slot).CentreLongitude,
                SitePlacementMath.LongitudeEast(SiteRow.StockCentreLongitude, Site(slot).LongitudeShift), 9);
            Assert.Equal(SiteRow.StockCentreLongitude,
                SitePlacementMath.LongitudeEast(Site(slot).CentreLongitude, -Site(slot).LongitudeShift), 9);
            Assert.Equal(offset, 42.7 + Site(slot).HeightAboveStockMeters, 9);
        }

        /// <summary>Stock's camera is lowered by what the site is higher; Kopernicus' stands at the site's height already.</summary>
        [Theory]
        [InlineData(1, 0.0, 69.0)]
        [InlineData(1, -42.7, 69.0)]
        [InlineData(1, -111.7, 0.0)]
        [InlineData(3, -692.7, 0.0)]
        public void TheCamera_GoesDownOnce(int slot, double cameraHeight, double drop)
        {
            double up = Site(slot).HeightAboveStockMeters;
            Assert.Equal(drop, SitePlacementMath.CameraDrop(cameraHeight, 42.7 + up, up), 9);
        }

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        public void ATurnedPoint_IsAtTheSitesLongitude(int slot)
        {
            SiteRow s = Site(slot);
            SitePlacementMath.LatLonOf(157000.0, -3000.0, -570000.0, out double lat0, out double lon0);
            Assert.Equal(-0.290727, lat0, 5);
            Assert.Equal(-74.600388, lon0, 5);
            SitePlacementMath.TurnEast(157000.0, -570000.0, s.LongitudeShift, out double x, out double z);
            SitePlacementMath.LatLonOf(x, -3000.0, z, out double lat, out double lon);
            Assert.Equal(lat0, lat, 9);
            Assert.Equal(lon0 - SiteRow.StockCentreLongitude, lon - s.CentreLongitude, 9);
        }

        /// <summary>A copy's place is the one stock gives the real space center at that site, whichever
        /// site the space center it is taken from stands at.</summary>
        [Theory]
        [InlineData(0, 2)]
        [InlineData(1, 0)]
        [InlineData(2, 3)]
        [InlineData(3, 1)]
        public void ACopysPlace_IsTheSpaceCentersAtThatSite(int from, int to)
        {
            StandAt(Site(from), out double x, out double y, out double z);
            SitePlacementMath.ToSite(x, y, z, Site(from), Site(to), out x, out y, out z);
            StandAt(Site(to), out double wantedX, out double wantedY, out double wantedZ);
            Assert.InRange(x, wantedX - 0.01, wantedX + 0.01);
            Assert.InRange(y, wantedY - 0.01, wantedY + 0.01);
            Assert.InRange(z, wantedZ - 0.01, wantedZ + 0.01);
        }

        // PQSCity.Orientate over the numbers RaceSitesWorld.Move writes.
        private static void StandAt(SiteRow site, out double x, out double y, out double z)
        {
            SitePlacementMath.TurnEast(157000.0, -570000.0, site.LongitudeShift, out x, out z);
            double scale = (600000.0 + 42.7 + site.HeightAboveStockMeters) / System.Math.Sqrt(x * x + 1e6 + z * z);
            x *= scale;
            y = -1000.0 * scale;
            z *= scale;
        }

        [Fact]
        public void TheCentre_HasNoDirection()
        {
            SitePlacementMath.LatLonOf(0.0, 0.0, 0.0, out double lat, out double lon);
            Assert.True(double.IsNaN(lat) && double.IsNaN(lon));
        }
    }
}
