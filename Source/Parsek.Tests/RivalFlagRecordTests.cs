using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary><see cref="RivalFlag"/> (multiplayer R3W-23): which flags of a rival's standing are shown, and with what text.</summary>
    public class RivalFlagRecordTests
    {
        private readonly List<string> dropped = new List<string>();

        private static StandingFlag Row(double lat = 20.0, double lon = 10.0, double? pickup = null, string body = "Kerbin",
            string site = "Ana's Hill", string plaque = "Hello", string by = "Jebediah Kerman", double[] rotation = null)
        {
            return new StandingFlag
            {
                RecordingId = "r1", SiteName = site, Plaque = plaque, PlacedBy = by, FlagUrl = "Squad/Flags/orbs", BodyName = body,
                Latitude = lat, Longitude = lon, Altitude = 70.0, Rotation = rotation ?? new[] { 0.0, 0.0, 0.0, 1.0 }, UT = 100.0, PickupUT = pickup,
            };
        }

        private List<RivalFlag> Read(params StandingFlag[] rows)
        {
            return RivalFlag.Read("p1", "Ana", rows, RivalFlightFlattenTests.Body, GameCalendar.StockKerbin, dropped.Add);
        }

        [Fact]
        public void ItStandsFromItsDate_UntilItWasTakenAway_OrForGood()
        {
            List<RivalFlag> flags = Read(Row(), Row(pickup: 300.0));

            Assert.False(flags[0].StandsAt(99.9));
            Assert.True(flags[0].StandsAt(100.0));
            Assert.True(flags[0].StandsAt(1e9));
            Assert.True(flags[1].StandsAt(299.9));
            Assert.False(flags[1].StandsAt(300.0));
            Assert.Empty(dropped);
        }

        [Fact]
        public void OneInALaunchArea_OnABodyThisInstallLacks_OrOffTheMap_IsDropped()
        {
            Assert.Single(Read(Row(-0.0972, -74.5575), Row(-0.0972, 285.4425), Row(body: "Sonnah"), Row(lat: 91.0), Row()));

            Assert.Equal(new[] { "launch-area", "launch-area", "no-body", "no-place" }, dropped);
        }

        [Fact]
        public void TheLongitudeIsBroughtWithinAHalfTurn()
        {
            Assert.Equal(-74.5, Read(Row(10.0, 285.5)).Single().Longitude, 9);
        }

        [Fact]
        public void MoreThanTheLimit_AreDropped()
        {
            Assert.Equal(RivalFlag.MaxPerRival, Read(Enumerable.Repeat(Row(), RivalFlag.MaxPerRival + 2).ToArray()).Count);

            Assert.Equal(new[] { "too-many", "too-many" }, dropped);
        }

        [Theory]
        [InlineData("Hello", "Jebediah Kerman", "Hello\n\nPlanted by Jebediah Kerman\nPlayer: Ana")]
        [InlineData("", "Jebediah Kerman", "Planted by Jebediah Kerman\nPlayer: Ana")]
        [InlineData("<size=90>Big</size>\r\nTwo", "<b>Jeb", "size=90Big/size\nTwo\n\nPlanted by bJeb\nPlayer: Ana")]
        [InlineData("Hello", "", "Hello\n\nPlanted by Ana")]
        [InlineData("One\\nline", "", "One/nline\n\nPlanted by Ana")]
        public void ThePlaque_SaysWhatWasWritten_WithoutTags_ThenWhoPlantedIt_ForWhom_AndWhen(string plaque, string by, string expected)
        {
            Assert.Equal(expected + "\nDay 1, 0:01:40", Read(Row(plaque: plaque, by: by)).Single().PlaqueText);
        }

        [Theory]
        [InlineData(656045.9, "Planted by Ana\nDay 31, 2:14:05")]
        [InlineData(-1.0, "Planted by Ana")]
        public void ThePlaquesDate_IsTheRacesDayAndTime_AndLeftOutWhenItIsNone(double ut, string expected)
        {
            StandingFlag row = Row(plaque: "", by: "");
            row.UT = ut;
            Assert.Equal(expected, Read(row).Single().PlaqueText);
        }

        [Fact]
        public void TheSitesName_IsOneShortLine_AndNeverEmpty()
        {
            Assert.Equal(new[] { "A B", "Flag", new string('x', 64) },
                Read(Row(site: "A\nB"), Row(site: "<>"), Row(site: new string('x', 100))).Select(f => f.SiteName));
        }

        [Fact]
        public void TheTurn_IsOfLengthOne_AndNoneWhenTheFileHasNone()
        {
            List<RivalFlag> flags = Read(Row(rotation: new[] { 0.0, 3.0, 0.0, 4.0 }), Row(rotation: new[] { 0.0, 0.0, 0.0, 0.0 }),
                Row(rotation: new[] { 1e200, 0.0, 0.0, 0.0 }));

            Assert.Equal(new[] { 0.0, 0.6, 0.0, 0.8 }, flags[0].Rotation);
            Assert.Equal(new[] { 0.0, 0.0, 0.0, 1.0 }, flags[1].Rotation);
            Assert.Equal(new[] { 0.0, 0.0, 0.0, 1.0 }, flags[2].Rotation);
        }

        [Fact]
        public void OneDrawnGoesALittleFartherAwayThanItCame()
        {
            Assert.True(RivalFlags.IsNear(2500.0, false));
            Assert.False(RivalFlags.IsNear(2501.0, false));
            Assert.True(RivalFlags.IsNear(2700.0, true));
            Assert.False(RivalFlags.IsNear(2701.0, true));
            Assert.False(RivalFlags.IsNear(double.NaN, true));
        }

        [Fact]
        public void OneDrawnGivesWayToAMuchNearerOneOnly()
        {
            Assert.True(RivalFlags.GivesWay(100.0, 49.0));
            Assert.False(RivalFlags.GivesWay(100.0, 51.0));
            Assert.False(RivalFlags.GivesWay(100.0, 200.0));
        }
    }
}
