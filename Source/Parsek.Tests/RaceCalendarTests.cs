using System.Globalization;
using System.Threading;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The race file's calendar and the date rule (multiplayer R4-01, design 6.6).</summary>
    public class RaceCalendarTests
    {
        private static GameCalendar Pack(int minute, int hour, int day, int year)
        {
            GameCalendar calendar;
            Assert.True(GameCalendar.TryFromMod(minute, hour, day, year, out calendar));
            return calendar;
        }

        [Fact]
        public void StockCalendars_AreNamed_AlsoWhenAModKeepsTheirLengths()
        {
            Assert.Equal("KERBIN", RaceCalendar.Write(GameCalendar.StockKerbin));
            Assert.Equal("EARTH", RaceCalendar.Write(GameCalendar.StockEarth));
            Assert.Equal("KERBIN", RaceCalendar.Write(Pack(60, 3600, 21600, 9201600)));
            Assert.Equal("EARTH", RaceCalendar.Write(Pack(60, 3600, 86400, 31536000)));

            GameCalendar read;
            Assert.True(RaceCalendar.TryRead("KERBIN", out read));
            Assert.Equal(GameCalendar.StockKerbin, read);
            Assert.True(RaceCalendar.TryRead("EARTH", out read));
            Assert.Equal(GameCalendar.StockEarth, read);
        }

        [Theory]
        [InlineData(60, 3600, 36000, 15768000)]
        [InlineData(50, 5000, 21600, 9201600)]
        // A day that is no whole number of hours, a year that is no whole number of days.
        [InlineData(60, 3600, 88643, 59355072)]
        [InlineData(1, 1, 1, int.MaxValue)]
        public void APlanetPacksLengths_ComeBackWhole_InAnyCulture(int minute, int hour, int day, int year)
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                foreach (string culture in new[] { "en-US", "de-DE", "ar-SA", "fa-IR" })
                {
                    Thread.CurrentThread.CurrentCulture = new CultureInfo(culture);
                    string text = RaceCalendar.Write(Pack(minute, hour, day, year));
                    Assert.Equal(minute + " " + hour + " " + day + " " + year, text);
                    GameCalendar read;
                    Assert.True(RaceCalendar.TryRead(text, out read));
                    Assert.Equal(Pack(minute, hour, day, year), read);
                }
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("kerbin")]
        [InlineData("MARS")]
        [InlineData("60 3600 36000")]
        [InlineData("60 3600 36000 15768000 1")]
        [InlineData("60  3600 36000 15768000")]
        [InlineData("60 3600 36000.5 15768000")]
        [InlineData("60 3600 -36000 15768000")]
        [InlineData("60 3600 036000 15768000")]
        [InlineData("60 3600 36000 99999999999")]
        // No unit may be longer than the next one, and none may be zero.
        [InlineData("60 3600 36000 35999")]
        [InlineData("60 3600 3599 15768000")]
        [InlineData("0 3600 36000 15768000")]
        // Stock's lengths have a name.
        [InlineData("60 3600 21600 9201600")]
        public void OtherTexts_AreRefused(string text)
        {
            GameCalendar read;
            string reason;
            Assert.False(RaceCalendar.TryRead(text, out read));
            Assert.False(RaceCalendar.TryAcceptDateRule("SECOND", text, out reason));
            Assert.Equal("calendar-unknown", reason);
        }

        [Fact]
        public void TheDateRule_AsksTheUnitFirst()
        {
            string reason;
            Assert.True(RaceCalendar.TryAcceptDateRule("SECOND", "60 3600 36000 15768000", out reason));
            Assert.Null(reason);
            foreach (string unit in new[] { "second", "DAY", null })
            {
                Assert.False(RaceCalendar.TryAcceptDateRule(unit, "MARS", out reason));
                Assert.Equal("date-unit-not-second", reason);
            }
        }

        [Theory]
        [InlineData(60, 3600, 86400, 31536000, "EARTH")]
        [InlineData(60, 3600, 36000, 15768000, "60 3600 36000 15768000")]
        public void ANewRace_CarriesTheCreatorsCalendar(int minute, int hour, int day, int year, string text)
        {
            RaceInstall install = RaceCreatePlanTests.Install();
            install.Calendar = Pack(minute, hour, day, year);
            RaceCreatePlan plan;
            string reason;
            Assert.True(RaceCreatePlan.TryBuild(RaceCreatePlanTests.Request(), install, out plan, out reason), reason);
            RaceManifest race;
            Assert.True(RaceManifestCodec.TryReadRace(RaceCreatePlanTests.Parse(plan.RaceFile), out race, out reason), reason);
            Assert.Equal(text, race.Calendar);
            Assert.Equal(text, plan.Link.Calendar);
        }

        [Fact]
        public void DatesAreEqual_InTheSameWholeSecond()
        {
            Assert.True(RaceCalendar.SameSecond(43300, 43300.999));
            Assert.False(RaceCalendar.SameSecond(43300.999, 43301));
            Assert.True(RaceCalendar.SameSecond(0, 0.5));
            foreach (double ut in new[] { 0, 0.1, 1e12 })
                Assert.True(RaceCalendar.IsValidDate(ut));
            foreach (double ut in new[] { -0.1, double.NaN, double.PositiveInfinity, double.NegativeInfinity })
                Assert.False(RaceCalendar.IsValidDate(ut));
        }
    }
}
