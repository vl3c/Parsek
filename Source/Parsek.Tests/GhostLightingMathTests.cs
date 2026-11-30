using Parsek.InGameTests;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The pure half of the ghost lighting check (lane LGT-1).</summary>
    public class GhostLightingMathTests
    {
        private static byte[] Fill(int pixels, byte r, byte g, byte b)
        {
            var a = new byte[pixels * 4];
            for (int i = 0; i < a.Length; i += 4) { a[i] = r; a[i + 1] = g; a[i + 2] = b; a[i + 3] = 255; }
            return a;
        }

        [Fact]
        public void TryMeasure_CountsOnlyPixelsThatHideTheClear()
        {
            // 100 object pixels (grey 100 over both clears) and 100 empty ones (black / white).
            byte[] black = new byte[200 * 4];
            byte[] white = new byte[200 * 4];
            for (int p = 0; p < 200; p++)
            {
                int o = p * 4;
                bool obj = p < 100;
                byte bv = obj ? (byte)100 : (byte)0;
                byte wv = obj ? (byte)100 : (byte)255;
                black[o] = black[o + 1] = black[o + 2] = bv;
                white[o] = white[o + 1] = white[o + 2] = wv;
            }
            Assert.True(GhostLightingMath.TryMeasure(black, white, out int covered, out double luma));
            Assert.Equal(100, covered);
            Assert.Equal(100.0, luma, 6);
        }

        [Fact]
        public void TryMeasure_ADarkObjectStillCounts()
        {
            Assert.True(GhostLightingMath.TryMeasure(Fill(80, 2, 3, 1), Fill(80, 4, 3, 2), out int covered, out double luma));
            Assert.Equal(80, covered);
            Assert.True(luma < 3.0);
        }

        [Fact]
        public void TryMeasure_RefusesTooFewPixelsAndMismatchedBuffers()
        {
            Assert.False(GhostLightingMath.TryMeasure(Fill(10, 50, 50, 50), Fill(10, 50, 50, 50), out _, out _));
            Assert.False(GhostLightingMath.TryMeasure(Fill(100, 0, 0, 0), Fill(99, 0, 0, 0), out _, out _));
            Assert.False(GhostLightingMath.TryMeasure(null, Fill(100, 0, 0, 0), out _, out _));
        }

        [Theory]
        [InlineData(120.0, 120.0, true)]
        [InlineData(120.0, 145.0, true)]
        [InlineData(120.0, 160.0, false)]
        [InlineData(120.0, 90.0, false)]
        [InlineData(3.0, 6.5, true)]     // both near black: the absolute slack decides
        [InlineData(3.0, 40.0, false)]   // a lit ghost against a dark vessel
        public void Matches_RatioPlusSlack(double real, double ghost, bool expected)
        {
            Assert.Equal(expected, GhostLightingMath.Matches(real, ghost));
        }

        [Fact]
        public void DayAndNightThresholds()
        {
            Assert.True(GhostLightingMath.IsDay(0.5));
            Assert.False(GhostLightingMath.IsDay(0.1));
            Assert.True(GhostLightingMath.IsNight(-0.5));
            Assert.False(GhostLightingMath.IsNight(-0.1));
            Assert.False(GhostLightingMath.Matches(double.NaN, 1.0));
        }

        [Fact]
        public void TryMeasureMasked_ReadsTheImageOnlyInsideTheMask()
        {
            byte[] black = new byte[200 * 4], white = new byte[200 * 4], image = new byte[200 * 4];
            for (int p = 0; p < 200; p++)
            {
                int o = p * 4;
                bool obj = p < 100;
                black[o] = black[o + 1] = black[o + 2] = obj ? (byte)50 : (byte)0;
                white[o] = white[o + 1] = white[o + 2] = obj ? (byte)50 : (byte)255;
                byte v = obj ? (byte)90 : (byte)240;   // the screen: object at 90, bright sky elsewhere
                image[o] = image[o + 1] = image[o + 2] = v;
            }
            Assert.True(GhostLightingMath.TryMeasureMasked(black, white, image, out int covered, out double luma));
            Assert.Equal(100, covered);
            Assert.Equal(90.0, luma, 6);
            Assert.False(GhostLightingMath.TryMeasureMasked(black, white, new byte[10], out _, out _));
        }

        [Theory]
        [InlineData(84.7, 84.6, false)]  // a popup over the vessel reads the same with it gone
        [InlineData(84.7, 6.0, true)]    // a lit vessel against black space
        [InlineData(3.5, 3.0, true)]     // a dark vessel against black space is a real reading
        [InlineData(double.NaN, 3.0, false)]
        public void SilhouetteVisible_RejectsACoveredSilhouette(double withVessel, double empty, bool expected)
        {
            Assert.Equal(expected, GhostLightingMath.SilhouetteVisible(withVessel, empty));
        }

        [Fact]
        public void NightDotFor_FollowsTheHorizonDipWithAltitude()
        {
            // On the ground the horizon is level: the fixed night threshold holds.
            Assert.Equal(GhostLightingMath.NightDot, GhostLightingMath.NightDotFor(600000.0, 0.0), 9);
            // 100 km over Kerbin the horizon dips 31 degrees: -sin(acos(600/700)) - 0.15.
            double expected = -System.Math.Sqrt(1.0 - (6.0 / 7.0) * (6.0 / 7.0)) - GhostLightingMath.ShadowMargin;
            Assert.Equal(expected, GhostLightingMath.NightDotFor(600000.0, 100000.0), 9);
            Assert.True(GhostLightingMath.IsNight(-0.7, GhostLightingMath.NightDotFor(600000.0, 100000.0)));
            Assert.False(GhostLightingMath.IsNight(-0.5, GhostLightingMath.NightDotFor(600000.0, 100000.0)));
            Assert.Equal(GhostLightingMath.NightDot, GhostLightingMath.NightDotFor(0.0, 1000.0), 9);
        }
    }
}
