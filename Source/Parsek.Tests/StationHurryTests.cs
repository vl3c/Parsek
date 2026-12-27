using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The clock of a looped ship that meets its station a little early or late (multiplayer R7-12).</summary>
    public class StationHurryTests
    {
        private static List<StationHurry> Of(params double[] v)
            => Enumerable.Range(0, v.Length / 3).Select(i => new StationHurry { Seconds = v[3 * i], FromUT = v[3 * i + 1], UntilUT = v[3 * i + 2] }).ToList();

        /// <summary>The game brings its own ships to a station with the same step; the shared part of the code may not name it.</summary>
        [Fact]
        public void ItsStep_IsTheOneOfTheApproach()
        {
            for (int i = -5; i <= 105; i++)
                Assert.Equal(LoopStationAnchor.Smoothstep(i / 100.0), StationHurry.Eased(i / 100.0), 12);
        }

        [Fact]
        public void WhatItGains_StaysUntilItIsTakenBack()
        {
            List<StationHurry> of = Of(-8, 100, 200, 8, 500, 600);
            Assert.Equal(new[] { 0.0, 0.0, -4.0, -8.0, -8.0, -4.0, 0.0, 0.0 }, new[] { 0.0, 100, 150, 200, 400, 550, 600, 9000 }.Select(ut => Math.Round(StationHurry.At(of, ut), 9)));
            Assert.Equal(0.0, StationHurry.At(null, 150));
        }

        [Theory]
        [InlineData(-8.0)]
        [InlineData(8.0)]
        [InlineData(-63.0)] // about as slow as a ship may get
        [InlineData(63.0)]
        public void WhenItIsThere_IsTheOtherWayRound(double seconds)
        {
            const double launch = 4.3e7;
            List<StationHurry> of = Of(seconds, launch + 100, launch + 200, -seconds, launch + 500, launch + 600);
            Assert.True(of.TrueForAll(h => h.IsFlown));
            double before = double.NegativeInfinity;
            for (double ut = launch; ut < launch + 700; ut += 3.7)
            {
                double clock = ut + StationHurry.At(of, ut);
                Assert.True(clock > before);
                before = clock;
                Assert.InRange(StationHurry.WhenAt(of, clock) - ut, -1e-5, 1e-5);
            }
            Assert.Equal(launch + 50, StationHurry.WhenAt(of, launch + 50));
            Assert.Equal(123.4, StationHurry.WhenAt(null, 123.4));
        }

        [Theory]
        [InlineData(63.0, 100, true)]
        [InlineData(64.0, 100, false)]
        [InlineData(-64.0, 100, false)]
        [InlineData(0.1, 0, false)]
        [InlineData(0.1, -5, false)]
        public void AClockThatStandsStill_IsNotFlown(double seconds, double lasts, bool isFlown)
            => Assert.Equal(isFlown, new StationHurry { Seconds = seconds, FromUT = 1000, UntilUT = 1000 + lasts }.IsFlown);

        /// <summary>The error of a line between two dates is never larger than it says.</summary>
        [Fact]
        public void HowFarItCurves_HoldsEverywhere()
        {
            List<StationHurry> of = Of(-8, 0, 60);
            double worst = 0.0;
            for (double from = 0; from <= 50; from += 0.5)
                worst = Math.Max(worst, Math.Abs(StationHurry.At(of, from + 5) - 0.5 * (StationHurry.At(of, from) + StationHurry.At(of, from + 10))));
            Assert.InRange(worst, 0.7 * of[0].Curves(10), of[0].Curves(10));
        }
    }
}
