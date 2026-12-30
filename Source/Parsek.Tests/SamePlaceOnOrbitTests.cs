using System;
using Xunit;

namespace Parsek.Tests
{
    public class SamePlaceOnOrbitTests
    {
        private static OrbitSegment Orbit(double inc, double node, double low, double mean, double e = 0.0001, double sma = 700000)
            => new OrbitSegment
            {
                bodyName = "Kerbin", semiMajorAxis = sma, eccentricity = e, inclination = inc, longitudeOfAscendingNode = node,
                argumentOfPeriapsis = low, meanAnomalyAtEpoch = mean * Math.PI / 180.0, epoch = 1000,
            };

        private static bool Same(OrbitSegment a, OrbitSegment b)
        {
            bool same = SamePlaceOnOrbit.IsSame(a, b, 1e-3, 0.1, 0.1);
            Assert.Equal(same, SamePlaceOnOrbit.IsSame(b, a, 1e-3, 0.1, 0.1));
            return same;
        }

        // catches: angles held one by one, or added up: near the equator the node, near a circle the low point goes round
        [Theory]
        [InlineData(0.01, 40, -40, 0)]
        [InlineData(20, 0, 40, -40)]
        [InlineData(179.99, 40, 40, 0)]
        [InlineData(20, 0, 0, 360)]
        [InlineData(20, 0, 0, 0.05)]
        [InlineData(20, 0.05, 0, 0)]
        public void TheSamePlaceByOtherAngles_IsTheSame(double inc, double node, double low, double mean)
            => Assert.True(Same(Orbit(inc, 10, 20, 0.001), Orbit(inc, 10 + node, 20 + low, 0.001 + mean)));

        [Theory]
        [InlineData(20, 0.2, 0, 0)]
        [InlineData(20, 0, 0.2, 0)]
        [InlineData(20, 0, 0, 0.2)]
        [InlineData(179.99, 0.2, -0.2, 0)]
        public void AnotherPlace_IsAnother(double inc, double node, double low, double mean)
            => Assert.False(Same(Orbit(inc, 10, 20, 30), Orbit(inc, 10 + node, 20 + low, 30 + mean)));

        // catches: a long ellipse turned in its plane, which leaves the angles' sum as it was
        [Fact]
        public void AnEllipseThatIsTurned_IsAnother()
            => Assert.False(Same(Orbit(20, 10, 20, 0, 0.5), Orbit(20, 10, 23, -3, 0.5)));

        [Theory]
        [InlineData(1.2, 0.0, true)]
        [InlineData(1.2, 0.01, true)]
        [InlineData(1.2, 5.0, false)]
        [InlineData(40.0, 0.0, true)]
        public void AnEscapePath_IsComparedByPlaceToo(double e, double mean, bool same)
            => Assert.Equal(same, Same(Orbit(20, 10, 20, -300, e, -700000), Orbit(20, 10, 20, -300 + mean, e, -700000)));

        [Theory]
        [InlineData(double.NaN)]
        [InlineData(double.PositiveInfinity)]
        [InlineData(1e300)]
        public void WhatIsNoOrbit_IsNeverTheSameAndEnds(double bad)
        {
            Assert.False(Same(Orbit(20, 10, 20, 30), Orbit(20, 10, 20, 30, bad)));
            Assert.False(Same(Orbit(20, 10, 20, 30), Orbit(20, 10, 20, 30, 0.0001, bad)));
            Assert.False(Same(Orbit(20, 10, 20, 30, 1.2, -700000), Orbit(20, 10, 20, bad, 1.2, -700000)));
        }

        [Fact]
        public void AnotherPlanetOrDate_IsAnother()
        {
            OrbitSegment a = Orbit(20, 10, 20, 30), b = a, c = a;
            b.bodyName = "Mun";
            c.epoch += 1;
            Assert.True(Same(a, a));
            Assert.False(Same(a, b));
            Assert.False(Same(a, c));
        }
    }
}
