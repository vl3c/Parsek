using System;
using System.Linq;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>How a number reads, and that it is rounded to that before it is shared (multiplayer R9-02).</summary>
    public class StatUnitsTests
    {
        private static readonly GameCalendar Kerbin = GameCalendar.StockKerbin;

        /// <summary>What the row's name says already is left out in a narrow column; a length or a weight never loses its unit.</summary>
        [Fact]
        public void TheShortForm_LeavesOutTheLongWordsOnly()
        {
            Assert.Equal("123,457", StatUnits.Show(StatUnit.Funds, 123456.5, Kerbin, isShort: true));
            Assert.Equal("24.0", StatUnits.Show(StatUnit.Science, 24, Kerbin, isShort: true));
            foreach (StatUnit unit in Enum.GetValues(typeof(StatUnit)).Cast<StatUnit>().Except(new[] { StatUnit.Funds, StatUnit.Science }))
                Assert.Equal(StatUnits.Show(unit, 50, Kerbin), StatUnits.Show(unit, 50, Kerbin, isShort: true));
        }

        [Theory]
        [InlineData("Count", 0, "0")]
        [InlineData("Count", 1234, "1,234")]
        [InlineData("Distance", 0.4, "0 m")]
        [InlineData("Distance", -0.4, "0 m")]
        [InlineData("Distance", 6620.4, "6,620 m")]
        [InlineData("Distance", -12.6, "-13 m")]
        [InlineData("Distance", 9999.4, "9,999 m")]
        [InlineData("Distance", 9999.7, "10.0 km")]
        [InlineData("Distance", 123456, "123.5 km")]
        [InlineData("Distance", 999960, "1.00 Mm")]
        [InlineData("Distance", 84159271, "84.16 Mm")]
        [InlineData("Distance", 68773560320, "68.77 Gm")]
        [InlineData("Speed", 3.14, "3.1 m/s")]
        [InlineData("Speed", 99.96, "100 m/s")]
        [InlineData("Speed", 2246.6, "2,247 m/s")]
        [InlineData("Mass", 0.0125, "0.013 t")]
        [InlineData("Mass", 45.678, "45.68 t")]
        [InlineData("Mass", 1234.56, "1,234.6 t")]
        [InlineData("Funds", 123456.5, "123,457 funds")]
        [InlineData("GForce", 11.26, "11.3 g")]
        [InlineData("Temperature", 4.25, "4.3 K")]
        [InlineData("Temperature", 1400.4, "1,400 K")]
        [InlineData("Pressure", 101.325, "101.3 kPa")]
        [InlineData("Pressure", 0.0068, "0.007 kPa")]
        [InlineData("Percent", 99.94, "99.9%")]
        [InlineData("Percent", 100, "100.0%")]
        [InlineData("Force", 215.26, "215.3 kN")]
        [InlineData("Force", 12345.6, "12,346 kN")]
        [InlineData("Gravity", 9.807, "9.81 m/s2")]
        [InlineData("Science", 24.04, "24.0 science")]
        [InlineData("Duration", 0, "0 s")]
        [InlineData("Duration", 59.5, "1 min")]
        [InlineData("Duration", 200.4, "3 min 20 s")]
        [InlineData("Duration", 3599.6, "1 h")]
        [InlineData("Duration", 7800, "2 h 10 min")]
        [InlineData("Duration", 21599, "1 day")]
        [InlineData("Duration", 21600 * 4 + 7300, "4 days 2 h")]
        [InlineData("Duration", 21600 * 9 + 21000, "10 days")]
        [InlineData("Duration", 21600.0 * 12 + 10000, "12 days")]
        [InlineData("Duration", 21600.0 * 4321.6, "4,322 days")]
        [InlineData("Duration", -5, "0 s")]
        [InlineData("Date", 0, "Day 1, 0:00:00")]
        [InlineData("Date", 21600 * 11 + 3661.9, "Day 12, 1:01:01")]
        public void ANumber_ReadsAsThis_InEveryCulture(string unit, double value, string text)
        {
            var of = (StatUnit)Enum.Parse(typeof(StatUnit), unit);
            StandingDigestTests.UnderOddCulture(() => Assert.Equal(text, StatUnits.Show(of, value, Kerbin)));
            Assert.Equal(text, StatUnits.Show(of, value, default(GameCalendar)));
        }

        [Fact]
        public void ALengthOfTime_IsInTheGamesOwnDays()
        {
            Assert.Equal("1 day 1 h", StatUnits.Show(StatUnit.Duration, 90000, GameCalendar.StockEarth));
            Assert.Equal("4 days 1 h", StatUnits.Show(StatUnit.Duration, 90000, Kerbin));
        }

        /// <summary>Two numbers that read the same are the same, and one that was rounded stays as it is: every PC compares what is shown.</summary>
        [Fact]
        public void WhatReadsTheSame_IsTheSame()
        {
            GameCalendar odd;
            Assert.True(GameCalendar.TryFromMod(50, 3100, 50001, 9000000, out odd));
            var random = new Random(5);
            double[] near = { 10, 60, 100, 3600, 1e4, 21600, 216000, 1e6, 1e9 };
            double[] values = Enumerable.Range(0, 3000).Select(i => i % 2 == 0 ? Math.Pow(10, random.NextDouble() * 15 - 3)
                : near[i % near.Length] * (1 + (random.NextDouble() - 0.5) * 1e-3)).ToArray();
            foreach (GameCalendar calendar in new[] { Kerbin, GameCalendar.StockEarth, odd })
            {
                foreach (StatUnit unit in Enum.GetValues(typeof(StatUnit)))
                {
                    double[] rounded = Array.ConvertAll(values, v => StatUnits.Round(unit, v, calendar));
                    for (int i = 0; i < values.Length; i++)
                    {
                        Assert.Equal(rounded[i], StatUnits.Round(unit, rounded[i], calendar));
                        Assert.Equal(StatUnits.Show(unit, values[i], calendar), StatUnits.Show(unit, rounded[i], calendar));
                    }
                    Assert.All(rounded.GroupBy(r => StatUnits.Show(unit, r, calendar)), same => Assert.Single(same.Distinct()));
                }
            }
        }
    }
}
