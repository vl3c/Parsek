using System;
using System.Collections.Generic;
using System.Globalization;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Parsek on a calendar a mod installed (KSPUtil.dateTimeFormatter replaced: Kronometer,
    /// RSS DateTimeFormatter), and unchanged on stock's two.
    /// </summary>
    [Collection("Sequential")]
    public class ModdedCalendarTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public ModdedCalendarTests()
        {
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekTimeFormat.ResetForTesting();
            ParsekTimeFormat.KerbinTimeOverrideForTesting = true;
        }

        public void Dispose()
        {
            ParsekTimeFormat.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        /// <summary>
        /// A mod's formatter. It counts in (possibly fractional) seconds and hands out the
        /// whole-second lengths the interface has room for.
        /// </summary>
        internal sealed class FakeFormatter : IDateTimeFormatter
        {
            internal double MinuteLength = 60, HourLength = 3600, DayLength = 21600, YearLength = 9201600;
            internal int FirstYear = 1;
            internal bool ThrowOnLengths;
            internal Func<double, string> DateText;

            private int Length(double v) => ThrowOnLengths ? throw new InvalidOperationException("boom") : (int)v;
            public int Minute => Length(MinuteLength);
            public int Hour => Length(HourLength);
            public int Day => Length(DayLength);
            public int Year => Length(YearLength);

            public string PrintDateCompact(double time, bool includeTime, bool includeSeconds = false)
            {
                if (DateText != null) return DateText(time);
                double years = Math.Floor(time / YearLength);
                double rest = time - years * YearLength;
                double days = Math.Floor(rest / DayLength);
                rest -= days * DayLength;
                double hours = Math.Floor(rest / HourLength);
                rest -= hours * HourLength;
                double minutes = Math.Floor(rest / MinuteLength);
                return string.Format(CultureInfo.InvariantCulture, "Y{0}, D{1:00}, {2}:{3:00}",
                    years + FirstYear, days + 1, hours, minutes);
            }

            public string PrintTimeLong(double time) => throw new NotSupportedException();
            public string PrintTimeStamp(double time, bool days = false, bool years = false) => throw new NotSupportedException();
            public string PrintTimeStampCompact(double time, bool days = false, bool years = false) => throw new NotSupportedException();
            public string PrintTime(double time, int valuesOfInterest, bool explicitPositive) => throw new NotSupportedException();
            public string PrintTime(double time, int valuesOfInterest, bool explicitPositive, bool logEnglish) => throw new NotSupportedException();
            public string PrintTimeCompact(double time, bool explicitPositive) => throw new NotSupportedException();
            public string PrintDateDelta(double time, bool includeTime, bool includeSeconds, bool useAbs) => throw new NotSupportedException();
            public string PrintDateDeltaCompact(double time, bool includeTime, bool includeSeconds, bool useAbs) => throw new NotSupportedException();
            public string PrintDateDeltaCompact(double time, bool includeTime, bool includeSeconds, bool useAbs, int interestedPlaces) => throw new NotSupportedException();
            public string PrintDate(double time, bool includeTime, bool includeSeconds = false) => throw new NotSupportedException();
            public string PrintDateNew(double time, bool includeTime) => throw new NotSupportedException();
        }

        private static FakeFormatter Install(double day, double year, double hour = 3600, double minute = 60)
        {
            var f = new FakeFormatter { DayLength = day, YearLength = year, HourLength = hour, MinuteLength = minute };
            ParsekTimeFormat.FormatterOverrideForTesting = f;
            return f;
        }

        private static FakeFormatter Install24hPack() => Install(86400, 400 * 86400);

        // 5 h 59 m 9 s days, and a year that ends 1944 s into its 427th day.
        private const int OddDay = 21549;
        private const int OddYear = 426 * OddDay + 1944;
        private static FakeFormatter InstallOddPack() => Install(OddDay, OddYear);

        // ---- stock ----

        // catches: the stock readings drifting from what they were before calendar mods.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Stock_ReadsAsTheFixedCalendarDid(bool kerbin)
        {
            ParsekTimeFormat.KerbinTimeOverrideForTesting = kerbin;
            long day = kerbin ? 21600 : 86400, year = (kerbin ? 426 : 365) * day;
            Assert.False(ParsekTimeFormat.Calendar.FromMod);
            Assert.Equal(day, ParsekTimeFormat.SecsPerDay);
            Assert.Equal(year, ParsekTimeFormat.SecsPerYear);

            var random = new Random(7);
            var spans = new List<double> { 0, 29.5, 59.4, 59.5, 60, 89.5, 90, 3599.5, 3600, day - 30, day - 1, day,
                day + 1, year - 30, year - 1, year, year + 1, 3 * year + 2 * day + 3661 };
            for (int i = 0; i < 4000; i++)
                spans.Add(Math.Pow(10, random.NextDouble() * 9));
            foreach (double seconds in spans)
            {
                // The arithmetic ParsekTimeFormat had up to 1.0.5.
                long t = (long)seconds;
                string full = (t / year > 0 ? t / year + "y " : "") + (t / day % (year / day) > 0 ? t / day % (year / day) + "d " : "")
                    + (t / 3600 % (day / 3600) > 0 ? t / 3600 % (day / 3600) + "h " : "")
                    + (t / 60 % 60 > 0 ? t / 60 % 60 + "m " : "") + (t % 60 > 0 ? t % 60 + "s" : "");
                Assert.Equal(full.Trim(), ParsekTimeFormat.FormatDurationFull(seconds));

                long mins = (long)Math.Round(seconds / 60.0, MidpointRounding.AwayFromZero);
                bool underMinute = Math.Round(seconds, MidpointRounding.AwayFromZero) < 60;
                ParsekTimeFormat.SplitSpanToMinutes(seconds, out long y, out long d, out long h, out long m, out _);
                Assert.Equal(underMinute ? 0 : mins, y * (year / 60) + d * (day / 60) + h * 60 + m);
                Assert.True(d < year / day && h < day / 3600 && m < 60);
            }
        }

        // catches: the Mission Profile's durations off the calendar its Time column counts in.
        [Fact]
        public void Profile_FollowsTheGamesCalendar_StockOrMod()
        {
            double span = 4 * 86400 + 7200 + 5;
            Assert.Equal("16d 2h", ProfileLabels.Duration(span));
            ParsekTimeFormat.KerbinTimeOverrideForTesting = false;
            Assert.Equal("4d 2h", ProfileLabels.Duration(span));
            Install24hPack();
            Assert.Equal("4d 2h", ProfileLabels.Duration(span));
            Assert.Equal("2y 1d", ProfileLabels.Duration(801.0 * 86400));
        }

        // ---- a 24 h day pack ----

        [Fact]
        public void DayPack_EveryReadingFollowsIt()
        {
            Install24hPack();
            Assert.Equal("23h 0m", ParsekTimeFormat.FormatDuration(23 * 3600));
            Assert.Equal("1d 1h", ParsekTimeFormat.FormatDuration(90000));
            Assert.Equal("1y 2d", ParsekTimeFormat.FormatDuration(402.0 * 86400));
            Assert.Equal("1y 1d 7h", ParsekTimeFormat.FormatDurationFull(401.0 * 86400 + 7 * 3600));
            Assert.Equal("T- 1d 1h", ParsekTimeFormat.FormatCountdown(90000));
            Assert.Equal("1 day and 1 hour", ParsekTimeFormat.FormatSpanWords(90000));
            Assert.Equal("~1.5d", MissionsWindowUI.FormatPeriodCompact(1.5 * 86400));
            Assert.Equal("T+3d 1:02:03", RewatchDecisions.FormatMissionClock(3 * 86400 + 3723));

            Assert.True(RouteCadence.TryParseDurationText("1y 1d 7h", out double typed));
            Assert.Equal(401.0 * 86400 + 7 * 3600, typed);

            Assert.True(TimeRangeFilterLogic.TryResolvePresetRange("This Year", 450.0 * 86400, out double min, out double max));
            Assert.Equal(400.0 * 86400, min);
            Assert.Equal(800.0 * 86400, max);
            Assert.True(TimeRangeFilterLogic.TryResolvePresetRange("Last Day", 86400 * 5, out min, out _));
            Assert.Equal(86400.0 * 4, min);

            Assert.Equal(400.0 * 86400 + 86400 + 7 * 3600, WarpToTimeMath.ComputeTargetUT(2, 2, 7, 0));
        }

        // ---- a day that is no whole number of hours, a year that is no whole number of days ----

        [Fact]
        public void OddPack_PartsAlwaysAddUp()
        {
            InstallOddPack();
            Assert.Equal("5h 59m", ParsekTimeFormat.FormatDuration(OddDay - 1));
            Assert.Equal("1d", ParsekTimeFormat.FormatDuration(OddDay));
            Assert.Equal("426d", ParsekTimeFormat.FormatDuration(OddYear - 1));
            Assert.Equal("1y", ParsekTimeFormat.FormatDuration(OddYear));
            Assert.Equal("1 day", ParsekTimeFormat.FormatSpanWords(OddDay));
            Assert.Equal("1 year", ParsekTimeFormat.FormatSpanWords(OddYear));
            Assert.Equal("426d 32m", ParsekTimeFormat.FormatSpanShort(OddYear - 5));
            Assert.Equal("5h 59m", ParsekTimeFormat.FormatSpanShort(OddDay - 1));

            var random = new Random(11);
            for (int i = 0; i < 2000; i++)
            {
                long seconds = 1 + (long)Math.Pow(10, random.NextDouble() * 9);
                Assert.True(RouteCadence.TryParseDurationText(ParsekTimeFormat.FormatDurationFull(seconds), out double back));
                Assert.Equal((double)seconds, back);
                ParsekTimeFormat.SplitSpanToMinutes(seconds, out long y, out long d, out long h, out long m, out long s);
                Assert.InRange(y * (double)OddYear + d * (double)OddDay + h * 3600 + m * 60 + s - seconds, -60, 60);
            }
        }

        // catches: a formatter's own hour and minute lengths ignored beside its day.
        [Fact]
        public void CustomHourAndMinute_AreFollowedEverywhere()
        {
            Install(day: 40000, year: 4000000, hour: 4000, minute: 100);
            Assert.Equal("99s", ParsekTimeFormat.FormatDuration(99));
            Assert.Equal("1m 5s", ParsekTimeFormat.FormatDuration(105));
            Assert.Equal("1h 2m", ParsekTimeFormat.FormatDuration(4200));
            Assert.Equal("1h 2m 3s", ParsekTimeFormat.FormatDurationFull(4203));
            Assert.Equal("1 hour and 2 minutes", ParsekTimeFormat.FormatSpanWords(4203));
            Assert.Equal("1h 2m", ProfileLabels.Duration(4203));
            Assert.Equal("T+1:02:03", StructureTimeFormatter.FormatElapsed(4203, ParsekTimeFormat.Calendar));
            Assert.Equal("1:02:03", FarWatchDecisions.FormatMinutesSeconds(4203));
            Assert.Equal("~1.5h", MissionsWindowUI.FormatPeriodCompact(6000));
            Assert.Equal(1.5, ParsekUI.ConvertFromSeconds(6000, LoopTimeUnit.Hour));
            Assert.Equal(200.0, ParsekUI.ConvertToSeconds(2, LoopTimeUnit.Min));
            Assert.True(RouteCadence.TryParseDurationText("1h 2min", out double typed));
            Assert.Equal(4200.0, typed);
            Assert.Equal(4200.0, WarpToTimeMath.ComputeTargetUT(1, 1, 1, 2));
        }

        // ---- a formatter that cannot be used ----

        [Theory]
        [InlineData(0, 9201600)]
        [InlineData(-21600, 9201600)]
        [InlineData(21600, 0)]
        [InlineData(21600, -1)]
        [InlineData(21600, 21599)]
        public void BadLengths_FallBackToThePlayersStockCalendar(int day, int year)
        {
            Install(day, year);
            Assert.Equal(GameCalendar.StockKerbin, ParsekTimeFormat.Calendar);
            ParsekTimeFormat.KerbinTimeOverrideForTesting = false;
            Assert.Equal(GameCalendar.StockEarth, ParsekTimeFormat.Calendar);
            Assert.Equal(86400.0, WarpToTimeMath.ComputeTargetUT(1, 2, 0, 0));
        }

        [Fact]
        public void ThrowingFormatter_FallsBack_AndWarnsOnce()
        {
            var f = Install24hPack();
            f.ThrowOnLengths = true;
            Assert.Equal("1d", ParsekTimeFormat.FormatDuration(21600));
            Assert.Equal("1d", ParsekTimeFormat.FormatDuration(21600));
            Assert.Single(logLines, l => l.Contains("[WARN][Calendar]")
                && l.Contains("stock lengths used") && l.Contains("error=InvalidOperationException"));
        }

        // catches: a warning swallowed because the read lengths match the never-logged state.
        [Fact]
        public void AllZeroFormatter_Warns()
        {
            Install(0, 0, 0, 0);
            Assert.Equal(GameCalendar.StockKerbin, ParsekTimeFormat.Calendar);
            Assert.Single(logLines, l => l.Contains("[Calendar]") && l.Contains("day=0 year=0"));
        }

        [Fact]
        public void BadHourAlone_KeepsTheDayAndYear()
        {
            Install(day: 50000, year: 5000000, hour: 0, minute: 0);
            GameCalendar cal = ParsekTimeFormat.Calendar;
            Assert.True(cal.FromMod);
            Assert.Equal(new[] { 60, 3600, 50000, 5000000 }, new[] { cal.Minute, cal.Hour, cal.Day, cal.Year });
        }

        [Fact]
        public void UsableModCalendar_IsLoggedOnce_AndAgainWhenItChanges()
        {
            Install24hPack();
            ParsekTimeFormat.FormatDuration(5);
            ParsekTimeFormat.FormatDuration(5);
            Assert.Single(logLines, l => l.Contains("[INFO][Calendar]") && l.Contains("day=86400"));
            InstallOddPack();
            ParsekTimeFormat.FormatDuration(5);
            Assert.Single(logLines, l => l.Contains("[INFO][Calendar]") && l.Contains("day=21549"));
        }

        // ---- Warp to time is the inverse of the printed date ----

        private static void AssertWarpLandsOn(FakeFormatter f, int year, int day, int hour, int minute)
        {
            double ut = WarpToTimeMath.ComputeTargetUT(year, day, hour, minute);
            Assert.Equal(string.Format(CultureInfo.InvariantCulture, "Y{0}, D{1:00}, {2}:{3:00}", year, day, hour, minute),
                f.PrintDateCompact(ut, true));
        }

        [Theory]
        [InlineData(1, 1, 0, 0)]
        [InlineData(1, 426, 5, 58)]
        [InlineData(1, 427, 0, 31)]
        [InlineData(37, 12, 3, 7)]
        public void WarpToTime_OddPack_LandsOnThePrintedDate(int year, int day, int hour, int minute)
            => AssertWarpLandsOn(InstallOddPack(), year, day, hour, minute);

        // catches: the whole-second lengths drifting minutes off a formatter that counts in
        // fractions, late in a long career.
        [Theory]
        [InlineData(1, 1, 0, 0)]
        [InlineData(100, 1, 0, 0)]
        [InlineData(100, 400, 5, 30)]
        [InlineData(250, 200, 2, 15)]
        public void WarpToTime_FractionalLengths_LandsOnThePrintedDate(int year, int day, int hour, int minute)
            => AssertWarpLandsOn(Install(21549.425, 9203544.68), year, day, hour, minute);

        // catches: a pack that numbers its first year 1951 sending the warp 1950 years on.
        [Fact]
        public void WarpToTime_ACalendarThatStartsAtAnotherYear_LandsOnThePrintedDate()
        {
            FakeFormatter f = Install24hPack();
            f.FirstYear = 1951;
            AssertWarpLandsOn(f, 1951, 1, 0, 0);
            AssertWarpLandsOn(f, 1953, 12, 4, 30);
            // A year before the first one is not a moment the game has: the plain sum stands.
            Assert.Equal(0.0, WarpToTimeMath.ComputeTargetUT(1, 1, 0, 0));
        }

        [Fact]
        public void WarpToTime_HourOverflow_StillRollsOver()
        {
            Install24hPack();
            Assert.Equal(86400.0 + 6 * 3600, WarpToTimeMath.ComputeTargetUT(1, 1, 30, 0));
        }

        // catches: a print that is no year / day / hour / minute (months, or a formatter that
        // throws) moving the target.
        [Fact]
        public void WarpToTime_UnreadablePrint_KeepsThePlainSum()
        {
            FakeFormatter f = Install24hPack();
            double expected = 40.0 * 86400;
            f.DateText = _ => "1951-02-10 00:00";
            Assert.Equal(expected, WarpToTimeMath.ComputeTargetUT(1, 41, 0, 0));
            f.DateText = ut => string.Format(CultureInfo.InvariantCulture, "Y1, {0} Feb, 0:00", 1 + (int)(ut / 86400) % 30);
            Assert.Equal(expected, WarpToTimeMath.ComputeTargetUT(1, 41, 0, 0));
            f.DateText = _ => throw new InvalidOperationException();
            Assert.Equal(expected, WarpToTimeMath.ComputeTargetUT(1, 41, 0, 0));
            f.DateText = _ => null;
            Assert.Equal(expected, WarpToTimeMath.ComputeTargetUT(1, 41, 0, 0));
        }

        // The form is decompiled stock's (PrintDateCompact), so the reader fits the real text.
        [Theory]
        [InlineData("Y1, D05, 2:14", true, 1, 5, 2, 14)]
        [InlineData("A12, T426, 14:05", true, 12, 426, 14, 5)]
        [InlineData("Y1, D05", false, 0, 0, 0, 0)]
        [InlineData("Y1, D05, 2:14:09", false, 0, 0, 0, 0)]
        [InlineData("", false, 0, 0, 0, 0)]
        public void TryReadPrintedDate_NeedsExactlyFourNumbers(string text, bool ok, int y, int d, int h, int m)
        {
            Assert.Equal(ok, WarpToTimeMath.TryReadPrintedDate(text, out int ry, out int rd, out int rh, out int rm));
            if (ok)
                Assert.Equal(new[] { y, d, h, m }, new[] { ry, rd, rh, rm });
        }

        // ---- the headless read, and what the caches compare ----

        [Fact]
        public void NoOverride_ReadsAStockCalendarWithoutThrowing()
        {
            ParsekTimeFormat.ResetForTesting();
            Assert.False(ParsekTimeFormat.Calendar.FromMod);
        }

        // catches: a cached date text surviving a calendar change that keeps the lengths.
        [Fact]
        public void AModWithStockLengths_IsStillAnotherCalendar()
        {
            GameCalendar stock = ParsekTimeFormat.Calendar;
            Install(21600, 9201600);
            Assert.NotEqual(stock, ParsekTimeFormat.Calendar);
            Assert.NotEqual(stock.GetHashCode(), ParsekTimeFormat.Calendar.GetHashCode());
        }

        // catches: an open Route History keeping its Time cells after the calendar changed.
        [Fact]
        public void RouteHistorySignature_MovesWithTheCalendar()
        {
            int before = LogisticsWindowUI.RouteHistorySignature(null, out _);
            Assert.Equal(before, LogisticsWindowUI.RouteHistorySignature(null, out _));
            Install24hPack();
            Assert.NotEqual(before, LogisticsWindowUI.RouteHistorySignature(null, out _));
        }
    }
}
