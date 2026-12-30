using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests.LoopRules
{
    // The tab "Pushed station" of the route simulator works out by itself what a ship changes to meet a station that was raised or
    // pushed (tools/route-simulator/src/push.js). These are its numbers, held to the game's own coast. tools/route-simulator/check/push.js
    // holds the page to the same rows: change both.
    [Collection("Sequential")]
    public class SimulatorPushTests : IDisposable
    {
        private const double Meeting = 5000.0, LowOrbit = 80000.0, Height = 100000.0;
        private static readonly BodyRotation Kerbin = StationMeetingPointTests.Kerbin;
        private readonly List<string> logLines = new List<string>();

        public SimulatorPushTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private static TwoBodyOrbit Orbit(double radius, double speed)
        {
            Assert.True(TwoBodyOrbit.TryCreate(new Vector3d(radius, 0, 0), new Vector3d(0, speed, 0), Kerbin.GravParameter, Meeting, out TwoBodyOrbit orbit));
            return orbit;
        }

        private static OrbitSegment Segment(in TwoBodyOrbit orbit, double from, double to)
            => BallisticExtrapolator.CreateSegmentStoredFrame(orbit, "Kerbin", from, to);

        // A station at 100 km round Kerbin, met at the end of a coast up from 80 km that lasted so long; since then raised by so many
        // km, or pushed forward by so many m/s on the other side of its orbit.
        [Theory]
        [InlineData(900, 5, 0, 21.8)]
        [InlineData(900, 20, 0, 86.7)]
        [InlineData(300, 10, 0, 78.9)]
        [InlineData(300, -10, 0, 79.3)]
        [InlineData(120, 5, 0, 86.0)]
        [InlineData(900, 0, 5, 26.7)]
        [InlineData(300, 0, 5, 50.8)]
        public void TheGameChangesTheShipByWhatThePageSays(double coastSeconds, double raisedKm, double pushed, double metersPerSecond)
        {
            double mu = Kerbin.GravParameter, r = Kerbin.Radius + Height, round = Math.Sqrt(mu / r);
            TwoBodyOrbit then = Orbit(r, round), now;
            if (pushed > 0.0)
            {
                double v = round + pushed, a = 1.0 / (2.0 / r - v * v / mu), far = 2.0 * a - r;
                now = Orbit(far, r * v / far);
            }
            else
                now = Orbit(r + raisedKm * 1000.0, Math.Sqrt(mu / (r + raisedKm * 1000.0)));
            TwoBodyOrbit ship = Orbit(r, Math.Sqrt(mu * (2.0 / r - 2.0 / (r + Kerbin.Radius + LowOrbit))));
            var rec = new Recording { RecordingId = "ship" };
            rec.OrbitSegments.Add(Segment(ship, Meeting - coastSeconds, Meeting));
            then.GetStateAtUT(Meeting, out Vector3d at, out Vector3d speed);
            var meeting = new StationMeetingPoint { BodyName = "Kerbin", UT = Meeting, Inertial = at, HasVelocity = true, InertialVelocity = speed };
            var live = new StationLiveOrbit
            {
                Found = true, Elements = Segment(now, Meeting, Meeting + 1.0), BodyRadius = Kerbin.Radius, BodyGravParameter = mu,
                BodyHasAtmosphere = true, BodyAtmosphereDepth = 70000.0,
            };
            var plan = new LoopStationApproachPlan
            {
                Mode = StationApproachMode.LiveApproach, CarrierRecordingId = "ship", RampStartUT = Meeting - coastSeconds,
                MeetingUT = Meeting, HandOverEndUT = Meeting + 40.0, DockUT = Meeting + 100.0,
            };
            StationApproachCoast coast = StationApproachCoast.TryBuild(plan, meeting, live, Kerbin, rec, 0.0, null, out string reason);
            Assert.True(coast != null, reason);
            Assert.NotNull(coast.ForLaunch(0.0, 0.0, 0.0));
            double cost = double.Parse(Regex.Match(logLines.Last(l => l.Contains("coast(s), ")), @"coast\(s\), ([0-9.]+)m/s").Groups[1].Value,
                CultureInfo.InvariantCulture);
            Assert.InRange(cost, metersPerSecond - 0.1, metersPerSecond + 0.1);
        }
    }
}
