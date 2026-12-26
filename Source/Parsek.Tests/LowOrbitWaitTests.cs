using System;
using System.Collections.Generic;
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

        // catches: a wait in a tilted orbit that ends beside the place its path goes on from, or turns the ship off its course by more
        // than 5 degrees on the way in or out. A steep orbit has one only where the ship left it at its highest or lowest place.
        [Theory]
        [InlineData(3.0, 40.0, true)]
        [InlineData(5.0, 0.0, true)]
        [InlineData(5.0, 270.0, true)]
        [InlineData(30.0, 90.0, true)]
        [InlineData(30.0, 0.0, false)]
        [InlineData(6.0, 0.0, false)]
        [InlineData(90.0, 45.0, false)]
        public void InATiltedOrbit_TheWaitEndsWhereThePathGoesOn(double tilt, double leavesAt, bool waits)
        {
            const double radius = 7e5;
            OrbitSegment flown = Orbit(radius, 0.0, tilt, leavesAt, 0.0);
            var ship = new Recording { VesselPersistentId = 7u, OrbitSegments = new List<OrbitSegment> { flown } };
            var pieces = new List<MoonTrip.Piece> { new MoonTrip.Piece { Recording = ship, FromUT = flown.startUT, ToUT = flown.endUT } };
            var kerbin = new TrajectoryMath.BoundaryFrame.BodyRotation { BodyName = "Kerbin", Rotates = true, RotationPeriod = KerbinDay, GravParameter = KerbinMu };
            LowOrbitWait low = LowOrbitWait.TryFindTilted(pieces, 7u, kerbin, double.NegativeInfinity, double.PositiveInfinity, o => true);
            // A steep orbit is refused at once: looking for a launch that can wait there took seconds.
            Assert.Equal(waits, low != null);
            if (low == null)
                return;
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(flown, KerbinMu, out TwoBodyOrbit recorded));
            recorded.GetStateAtUT(flown.endUT, out Vector3d place, out Vector3d course);
            int waited = 0;
            for (double asked = 5.0; asked < 360.0; asked += 5.0)
            {
                if (!low.TryWaitForGround(asked * Math.PI / 180.0, GroundRate, 1e-3, out LadderCircling wait) || wait == null)
                    continue;
                waited++;
                Assert.InRange(wait.Seconds, 1e-3, 4.0 * KerbinDay);
                Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(wait.Orbit, KerbinMu, out TwoBodyOrbit circle));
                circle.GetStateAtUT(wait.Orbit.startUT, out Vector3d from, out Vector3d leaves);
                circle.GetStateAtUT(wait.Orbit.startUT + wait.Seconds, out Vector3d to, out Vector3d arrives);
                double turn = asked * Math.PI / 180.0 + GroundRate * wait.Seconds;
                Assert.InRange((from - place).magnitude, 0.0, 1.0);
                Assert.InRange((to - Turned(place, turn)).magnitude, 0.0, 1.0);
                Assert.InRange(Degrees(leaves, course), 0.0, LandingWait.MaxTurnDegrees + 1e-3);
                Assert.InRange(Degrees(arrives, Turned(course, turn)), 0.0, LandingWait.MaxTurnDegrees + 1e-3);
            }
            Assert.True(waited > 40, waited.ToString());
            // One that is level is waited in at any point of its lap instead.
            ship.OrbitSegments[0] = Orbit(radius, 0.0, 1.0, leavesAt, 0.0);
            Assert.Null(LowOrbitWait.TryFindTilted(pieces, 7u, kerbin, double.NegativeInfinity, double.PositiveInfinity, o => true));
        }

        private static Vector3d Turned(Vector3d v, double radians)
            => new Vector3d(Math.Cos(radians) * v.x - Math.Sin(radians) * v.y, Math.Sin(radians) * v.x + Math.Cos(radians) * v.y, v.z);

        private static double Degrees(Vector3d a, Vector3d b)
            => Math.Atan2(Vector3d.Cross(a, b).magnitude, Vector3d.Dot(a, b)) * 180.0 / Math.PI;

        // Near the height at which it stands above one place the ship would wait for months.
        [Fact]
        public void HighUp_TheWaitHasNoBound()
        {
            LowOrbitWait low = Leaving(3.453e6, 0.0, 0.0, 0.0, 0.0);
            Assert.True(low.MostSeconds(GroundRate) > 100.0 * low.LapSeconds);
        }

        private static LowOrbitWait Leaving(double radius, double eccentricity, double inclination, double leavesAt, double periapsisAt)
            => LowOrbitWait.AtTheEndOf(Orbit(radius, eccentricity, inclination, leavesAt, periapsisAt), 0u, KerbinMu);

        // One lap that ends so far past the place where it crosses the equator northward.
        private static OrbitSegment Orbit(double radius, double eccentricity, double inclination, double leavesAt, double periapsisAt)
        {
            double lap = 2.0 * Math.PI * Math.Sqrt(radius * radius * radius / KerbinMu);
            return new OrbitSegment
            {
                bodyName = "Kerbin", semiMajorAxis = radius, eccentricity = eccentricity, inclination = inclination,
                argumentOfPeriapsis = leavesAt - periapsisAt, meanAnomalyAtEpoch = periapsisAt * Math.PI / 180.0, epoch = lap, startUT = 0.0, endUT = lap,
            };
        }
    }
}
