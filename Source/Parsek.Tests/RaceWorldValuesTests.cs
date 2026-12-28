using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The physics settings and planet values a race compares, and when two are the same (multiplayer R1-19, R1-20).</summary>
    public class RaceWorldValuesTests
    {
        [Fact]
        public void EverySettingAndCurveIsOneOfStocks()
        {
            Assert.Equal(43, RaceWorldValues.Settings.Length);
            Assert.Equal(66, RaceWorldValues.PhysicsNames.Count);
            foreach (string name in RaceWorldValues.Settings)
                Assert.Contains(WorldValuesProbe.Property(name).PropertyType, new[] { typeof(float), typeof(double), typeof(bool) });
            foreach (string name in RaceWorldValues.DragCurves)
                Assert.Equal(typeof(FloatCurve), WorldValuesProbe.Property(name).PropertyType);
            foreach (string name in RaceWorldValues.LiftCurves)
                Assert.Equal(typeof(FloatCurve), WorldValuesProbe.LiftCurveField(name).FieldType);
            Exception ex = Assert.ThrowsAny<Exception>(() => WorldValuesProbe.Property("Drag"));
            Assert.Contains("no Drag", ex.Message);
        }

        [Fact]
        public void PointsRiseAndPlanetValuesAreNine()
        {
            Assert.Equal(14, RaceWorldValues.Points.Length);
            Assert.Equal(RaceWorldValues.Points.OrderBy(p => p), RaceWorldValues.Points);
            Assert.Equal(9, RaceWorldValues.PlanetValues.Length);
        }

        [Theory]
        [InlineData(8, 8.0079, true)]
        [InlineData(8, 8.0081, false)]
        [InlineData(-7000, -7006.9, true)]
        [InlineData(-7000, -7007.1, false)]
        [InlineData(0, 0.0000009, true)]
        [InlineData(0, 0.0000011, false)]
        [InlineData(1, 0, false)]
        [InlineData(1, double.NaN, false)]
        public void NearIsATenthOfAPercent(double a, double b, bool near)
        {
            Assert.Equal(near, RaceWorldValues.Near(a, b));
            Assert.Equal(near, RaceWorldValues.Near(b, a));
        }

        [Fact]
        public void ALineReadsBackInAnyCulture()
        {
            CultureInfo before = Thread.CurrentThread.CurrentCulture;
            Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
            try
            {
                double[] values = { 0.045f, 13599840256, 0, 1.5e-7 };
                string line = RaceWorldValues.LineOf(values);
                Assert.Equal("0.045|1.359984E+10|0|1.5E-07", line);
                double[] read;
                Assert.True(RaceWorldValues.TryReadLine(line.Split('|'), 4, out read));
                Assert.All(Enumerable.Range(0, 4), i => Assert.True(RaceWorldValues.Near(values[i], read[i])));
                Assert.False(RaceWorldValues.TryReadLine(line.Split('|'), 3, out _));
                Assert.False(RaceWorldValues.TryReadLine(new[] { "NaN" }, 1, out _));
                Assert.Equal("13599840256", RaceSetupText.Value(13599840256));
                Assert.Equal("0.166", RaceSetupText.Value(0.166f));

                RaceWorldReading here = SyntheticRaceContent.World();
                here.Planets["Mun"][1] = 0.1;
                Assert.Equal("Mun's gravity (0.1, stock 0.166).", RaceSetupText.Describe(
                    RaceContentCheck.WithWorld(RaceContentDiff.None, SyntheticRaceContent.Table(), here)));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = before;
            }
        }
    }
}
