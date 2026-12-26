using System;
using Xunit;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests
{
    public class LowOrbitWaitTests
    {
        private const double KerbinMu = 3.5316e12, KerbinDay = 21549.425183089825, GroundRate = 2.0 * Math.PI / KerbinDay;

        // Whatever the turn asked for and wherever on the lap the ship leaves, it finds a wait within the longest one, and that ends
        // at its place turned by as much, with no sharper corner than the limit.
        [Theory]
        [InlineData(0.0, 0.0, 0.0, 1.05)]
        [InlineData(0.0, 0.5, 0.0, 3.0)]
        [InlineData(0.0, 1.0, 0.0, 4.0)]
        [InlineData(0.02, 2.0, 0.0, 9.0)]
        [InlineData(0.02, 2.0, 180.0, 9.0)]
        public void EveryTurn_IsWaitedOut(double eccentricity, double tilt, double backwards, double mostLaps)
        {
            for (double leavesAt = 0.0; leavesAt < 360.0; leavesAt += 15.0)
                for (double periapsisAt = 0.0; periapsisAt < 360.0; periapsisAt += eccentricity > 0.0 ? 90.0 : 360.0)
                {
                    LowOrbitWait low = Leaving(7e5, eccentricity, Math.Abs(backwards - tilt), leavesAt, periapsisAt);
                    double most = low.MostSeconds(GroundRate);
                    Assert.InRange(most, 0.0, 1.15 * mostLaps * low.LapSeconds);
                    for (double asked = 0.0; asked < 360.0; asked += 4.0)
                    {
                        string at = leavesAt + " " + periapsisAt + " " + asked;
                        double behind = asked * Math.PI / 180.0;
                        Assert.True(low.TryWaitOutTurn(behind, GroundRate, 1e-3, out double turn, out LadderCircling wait), at);
                        if (wait == null)
                            continue;
                        Assert.InRange(wait.Seconds, 1e-3, most);
                        Assert.Equal(behind + GroundRate * wait.Seconds, turn, 9);
                        Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(wait.Orbit, KerbinMu, out TwoBodyOrbit circle));
                        circle.GetStateAtUT(wait.Orbit.startUT, out Vector3d from, out _);
                        circle.GetStateAtUT(wait.Orbit.startUT + wait.Seconds, out Vector3d to, out _);
                        double c = Math.Cos(turn), s = Math.Sin(turn);
                        var there = new Vector3d(c * from.x - s * from.y, s * from.x + c * from.y, from.z);
                        Assert.True((to - there).magnitude < 1.0, at + " off by " + (to - there).magnitude);
                    }
                }
        }

        // catches: a wait that runs off to nowhere where what the ship waits for goes round faster than the ship.
        [Theory]
        [InlineData(3.0, 0.0)]
        [InlineData(1.5, 1.0)]
        [InlineData(-1.5, 1.0)]
        public void WhatGoesRoundFaster_IsWaitedForToo(double timesAsFast, double tilt)
        {
            LowOrbitWait low = Leaving(9e5, 0.0, tilt, 40.0, 0.0);
            double rate = timesAsFast * 2.0 * Math.PI / low.LapSeconds;
            for (double asked = 0.0; asked < 6.2; asked += 0.1)
            {
                double seconds = low.SecondsFor(asked, rate);
                Assert.InRange(seconds, 0.0, 1.05 * 2.0 * Math.PI / Math.Abs(low.Rate - rate));
                // About half a lap round, a tilted orbit has no way to the place.
                if (tilt > 0.0 && Math.Abs(Math.IEEERemainder(asked + rate * seconds, 2.0 * Math.PI)) > Math.PI - 0.08)
                    continue;
                Assert.InRange(Math.Abs(Math.IEEERemainder(low.TurnAfter(seconds) - asked - rate * seconds, 2.0 * Math.PI)), 0.0, 1e-6);
            }
        }

        // Near the height at which it stands above one place the ship would wait for months.
        [Fact]
        public void HighUp_TheWaitHasNoBound()
        {
            LowOrbitWait low = Leaving(3.453e6, 0.0, 0.0, 0.0, 0.0);
            Assert.True(low.MostSeconds(GroundRate) > 100.0 * low.LapSeconds);
        }

        private static LowOrbitWait Leaving(double radius, double eccentricity, double inclination, double leavesAt, double periapsisAt)
        {
            double lap = 2.0 * Math.PI * Math.Sqrt(radius * radius * radius / KerbinMu);
            return LowOrbitWait.AtTheEndOf(new OrbitSegment
            {
                bodyName = "Kerbin", semiMajorAxis = radius, eccentricity = eccentricity, inclination = inclination,
                argumentOfPeriapsis = leavesAt - periapsisAt, meanAnomalyAtEpoch = periapsisAt * Math.PI / 180.0, epoch = lap, startUT = 0.0, endUT = lap,
            }, 0u, KerbinMu);
        }
    }
}
