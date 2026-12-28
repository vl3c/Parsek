using System;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// <see cref="StockOrbitLimits"/> against the two loops of stock's <c>Orbit</c> that have no
    /// iteration cap, transcribed from the decompiled class (KSP 1.12.5) with a counter added.
    /// </summary>
    public class StockOrbitLimitsTests
    {
        private const double Mu = 3.5316e12;
        private const int GivenUp = 5000;

        // Orbit.solveEccentricAnomalyStd.
        private static int StandardSteps(double M, double ecc, out double solved)
        {
            double num = 1.0;
            solved = M + ecc * Math.Sin(M) + 0.5 * ecc * ecc * Math.Sin(2.0 * M);
            int steps = 0;
            while (Math.Abs(num) > 1e-7 && steps < GivenUp)
            {
                double num3 = solved - ecc * Math.Sin(solved);
                num = (M - num3) / (1.0 - ecc * Math.Cos(solved));
                solved += num;
                steps++;
            }
            return steps;
        }

        // Orbit.solveEccentricAnomalyHyp.
        private static int HyperbolicSteps(double M, double ecc, out double solved)
        {
            double num = 1.0;
            double num2 = 2.0 * M / ecc;
            solved = Math.Log(Math.Sqrt(num2 * num2 + 1.0) + num2);
            int steps = 0;
            while (Math.Abs(num) > 1e-7 && steps < GivenUp)
            {
                num = (ecc * Math.Sinh(solved) - solved - M) / (ecc * Math.Cosh(solved) - 1.0);
                solved -= num;
                steps++;
            }
            return steps;
        }

        private static bool IsNumber(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

        private static OrbitSegment Orbit(double e, double a, double meanAnomaly = 0.0) => new OrbitSegment
        {
            eccentricity = e, semiMajorAxis = a, meanAnomalyAtEpoch = meanAnomaly, bodyName = "Kerbin",
        };

        [Fact]
        public void EveryAcceptedOrbit_IsSolvedInAFewSteps()
        {
            var random = new Random(11);
            for (int i = 0; i < 200000; i++)
            {
                double e = random.NextDouble() * 0.8;
                double M = (random.NextDouble() * 2.0 - 1.0) * Math.Pow(10.0, random.NextDouble() * 6.0);
                Assert.True(StockOrbitLimits.CanSolve(Orbit(e, 7e5, M), Mu));
                Assert.InRange(StandardSteps(M, e, out double solved), 1, 6);
                Assert.True(IsNumber(solved));

                e = 1.0 + StockOrbitLimits.MinAboveParabola * Math.Pow(10.0, random.NextDouble() * 17.0);
                M = random.Next(2) == 0 ? Math.Pow(10.0, random.NextDouble() * 47.0 - 30.0)
                    : -e * Math.Pow(10.0, random.NextDouble() * 36.0 - 30.0);
                Assert.True(StockOrbitLimits.CanSolve(Orbit(e, -1.0, M), 0.0));
                Assert.InRange(HyperbolicSteps(M, e, out solved), 1, 400);
                Assert.True(IsNumber(solved), "e=" + e + " M=" + M);
            }
        }

        // A fast pass of a light moon, over all the time it may be asked for.
        [Fact]
        public void AFastPassOfALightMoon_IsSolvedInAFewSteps()
        {
            var random = new Random(12);
            for (int i = 0; i < 20000; i++)
            {
                double a = -Math.Pow(10.0, -6.0 * random.NextDouble());
                double e = 1.0 + Math.Pow(10.0, random.NextDouble() * 8.0) / -a;
                double M = (random.Next(2) == 0 ? 1.0 : -1.0) * e * Math.Pow(10.0, random.NextDouble() * 12.0 - 6.0);
                if (M < -1e6 * e || -a * (e + Math.Abs(M)) > StockOrbitLimits.MaxReachMeters)
                    continue;
                Assert.True(StockOrbitLimits.CanSolve(Orbit(e, a, M), 0.0), "e=" + e + " a=" + a + " M=" + M);
                Assert.InRange(HyperbolicSteps(M, e, out double solved), 1, 60);
                Assert.True(IsNumber(solved), "e=" + e + " M=" + M);
            }
        }

        [Fact]
        public void WhatStockNeverSolves_IsRefused()
        {
            // Each is an orbit stock loops on, or ends without a number.
            int endless = 0;
            for (int i = 0; i < 2000; i++)
                if (StandardSteps(i * 0.003 - 3.0, -100.0, out _) == GivenUp)
                    endless++;
            Assert.True(endless > 0);
            endless = 0;
            for (int i = 0; i < 2000; i++)
                if (StandardSteps(1e12 + i * 0.37, 0.7, out _) == GivenUp)
                    endless++;
            Assert.True(endless > 0);
            HyperbolicSteps(1e-5, 1.0 + 1e-12, out double solved);
            Assert.False(IsNumber(solved));
            HyperbolicSteps(-1e9, 1.5, out solved);
            Assert.False(IsNumber(solved));

            Assert.False(StockOrbitLimits.CanSolve(Orbit(-100.0, 7e5), Mu));
            Assert.False(StockOrbitLimits.CanSolve(Orbit(0.7, 7e5, 1e12), Mu));
            Assert.False(StockOrbitLimits.CanSolve(Orbit(1.0 + 1e-12, -7e5, 1e-5), Mu));
            Assert.False(StockOrbitLimits.CanSolve(Orbit(1.5, -7e5, -1e9), Mu));
        }

        [Theory]
        [InlineData(0.0, 7e5, true)]
        [InlineData(0.9948, 3e5, true)]
        [InlineData(0.99999941, 3e5, true)]
        [InlineData(2016.0, -19.9, true)]
        [InlineData(34761.18, -0.719, true)]
        [InlineData(2.0, -0.719, false)]
        [InlineData(1e9, -1e-7, false)]
        [InlineData(-1e-12, 7e5, false)]
        [InlineData(1.0, 7e5, false)]
        [InlineData(1.0, -7e5, false)]
        [InlineData(1.0 - 1e-12, 7e5, false)]
        [InlineData(0.5, -7e5, false)]
        [InlineData(1.5, 7e5, false)]
        [InlineData(0.5, 0.0, false)]
        [InlineData(1.5, 0.0, false)]
        [InlineData(double.NaN, 7e5, false)]
        [InlineData(0.5, double.NaN, false)]
        public void TheShapeOfTheOrbit(double e, double a, bool solved)
            => Assert.Equal(solved, StockOrbitLimits.CanSolve(Orbit(e, a), Mu));

        [Fact]
        public void AnOpenOrbit_IsJudgedOverTheTimeItIsAskedFor()
        {
            OrbitSegment open = Orbit(1.5, -1.0);
            open.epoch = 1e6;
            open.startUT = 0.0;
            open.endUT = 2e6;
            Assert.False(StockOrbitLimits.CanSolve(open, Mu));
            open.startUT = 1e6;
            Assert.True(StockOrbitLimits.CanSolve(open, Mu));
            open.meanAnomalyAtEpoch = double.NaN;
            Assert.False(StockOrbitLimits.CanSolve(open, Mu));
        }

        // Vectors are floats once they are placed: past about 1e19 m a length is infinite.
        [Theory]
        [InlineData(1.5, -7e5, 1e6, true)]
        [InlineData(1e18, -1e18, 0.0, false)]
        [InlineData(1.5, -1e6, 1e13, false)]
        [InlineData(1.5, -1e6, double.PositiveInfinity, false)]
        public void AnOpenOrbit_StaysWhereItCanBePlaced(double e, double a, double meanAnomaly, bool solved)
            => Assert.Equal(solved, StockOrbitLimits.CanSolve(Orbit(e, a, meanAnomaly), Mu));

        [Fact]
        public void AnglesStockUnwindsTurnByTurn_AreBounded()
        {
            OrbitSegment orbit = Orbit(0.1, 7e5);
            orbit.longitudeOfAscendingNode = 1e18;
            Assert.False(StockOrbitLimits.CanSolve(orbit, Mu));
            orbit = Orbit(0.1, 7e5);
            orbit.argumentOfPeriapsis = double.NaN;
            Assert.False(StockOrbitLimits.CanSolve(orbit, Mu));
        }
    }
}
