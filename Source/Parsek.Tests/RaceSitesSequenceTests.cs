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

        /// <summary>The step that refuses, after leaving half its work; with <see cref="Throws"/>
        /// it throws.</summary>
        internal string Fails;
        internal bool Throws;

        public string AddGround(IReadOnlyList<SiteRow> sites)
        {
            Steps.Add("add-ground");
            Assert.Empty(Ground);
            Ground.AddRange(Fails == "add-ground" ? sites.Take(1).Select(s => s.Slot) : sites.Select(s => s.Slot));
            return Outcome("add-ground");
        }

        public void RemoveGround()
        {
            Steps.Add("remove-ground");
            Ground.Clear();
            Outcome("remove-ground");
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
        [InlineData(0)]
        [InlineData(2)]
        public void Apply_ThenRestore_LeavesNothing(int home)
        {
            SitesOutcome o = Run(Stock, Race(home));
            Assert.True(o.Standing.SameAs(Race(home)));
            Assert.Null(o.FailedStep);
            Assert.Equal(new[] { 1, 2, 3 }, kerbin.Ground);
            Assert.Equal(new[] { "add-ground" }, kerbin.Steps);

            o = Run(Race(home), Stock);
            Assert.True(o.Standing.IsStock);
            Assert.Null(o.FailedStep);
            Assert.Empty(kerbin.Ground);
            Assert.Equal(new[] { "remove-ground" }, kerbin.Steps);
        }

        [Fact]
        public void AnotherRace_StartsFromStock()
        {
            Run(Stock, Race(2));
            Assert.True(Run(Race(2), Race(1)).Standing.SameAs(Race(1)));
            Assert.Equal(new[] { "remove-ground", "add-ground" }, kerbin.Steps);
            Assert.Equal(new[] { 1, 2, 3 }, kerbin.Ground);
        }

        [Theory]
        [InlineData(false, "refused add-ground")]
        [InlineData(true, "InvalidOperationException: broke add-ground")]
        public void AFailedApply_TakesBackWhatItLeft(bool throws, string reason)
        {
            kerbin.Fails = "add-ground";
            kerbin.Throws = throws;
            SitesOutcome o = Run(Stock, Race(2));
            Assert.True(o.Standing.IsStock);
            Assert.Equal("add-ground", o.FailedStep);
            Assert.Equal(reason, o.Reason);
            Assert.Empty(kerbin.Ground);
        }

        /// <summary>A restore that breaks is reported and does not go on to build another race on
        /// top of what is left.</summary>
        [Fact]
        public void AFailedRestore_IsReported_AndNothingIsBuiltOnIt()
        {
            Run(Stock, Race(2));
            kerbin.Fails = "remove-ground";
            kerbin.Throws = true;
            SitesOutcome o = Run(Race(2), Race(1));
            Assert.True(o.Standing.IsStock);
            Assert.Equal("remove-ground", o.FailedStep);
            Assert.Equal(new[] { "remove-ground" }, kerbin.Steps);
        }
    }

    /// <summary>
    /// The placement numbers of the sites. The expected values are the ones spike S4b computed on its
    /// own and flew on 2026-12-22 (the space center stood right at all three), from the stock patch
    /// at (157000, -3000, -570000), angle 220, offset 0.
    /// </summary>
    public class SitePlacementMathTests
    {
        private static SiteRow Site(int slot) => SiteTable.Get(RaceFormat.SiteTableKerbinEquator1)[slot];

        [Theory]
        [InlineData(0, 157000.0, -570000.0, -140.0, 0.0)]
        [InlineData(1, -170286.672, 566172.6, 41.34, 69.0)]
        [InlineData(2, 559552.438, 190918.969, -46.56, 454.0)]
        [InlineData(3, -563114.5, -180141.813, 132.34, 610.0)]
        public void ThePatchOfASite(int slot, double x, double z, double angle, double rise)
        {
            SitePlacementMath.TurnEast(157000.0, -570000.0, Site(slot).LongitudeShift, out double tx, out double tz);
            Assert.InRange(tx, x - 0.1, x + 0.1);
            Assert.InRange(tz, z - 0.1, z + 0.1);
            Assert.Equal(angle, SitePlacementMath.PatchAngle(220.0, Site(slot)), 6);
            Assert.Equal(rise, Site(slot).HeightAboveStockMeters, 9);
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

        [Fact]
        public void TheCentre_HasNoDirection()
        {
            SitePlacementMath.LatLonOf(0.0, 0.0, 0.0, out double lat, out double lon);
            Assert.True(double.IsNaN(lat) && double.IsNaN(lon));
        }
    }
}
