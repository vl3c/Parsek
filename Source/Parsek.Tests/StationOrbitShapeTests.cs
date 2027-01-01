using System;
using System.Collections.Generic;
using Xunit;
using D = Parsek.Tests.StationMeetingDiagnosticTests;
using M = Parsek.Tests.StationMeetingPointTests;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests
{
    // The orbit a waiting route tells the player to put its station back on, and the one the station is on
    // (owner, 2027-01-01; todo ROUTE-HOLD-SAYS-THE-EXPECTED-ORBIT).
    public class StationOrbitShapeTests
    {
        private static OrbitSegment Orbit(double apKm, double peKm, double inclination, double node, double argument)
        {
            double ra = M.KerbinRadius + apKm * 1000.0, rp = M.KerbinRadius + peKm * 1000.0;
            return new OrbitSegment
            {
                bodyName = "Kerbin", semiMajorAxis = (ra + rp) / 2.0, eccentricity = (ra - rp) / (ra + rp),
                inclination = inclination, longitudeOfAscendingNode = node, argumentOfPeriapsis = argument,
                meanAnomalyAtEpoch = 0.5, epoch = 1000.0, startUT = 1000.0, endUT = 5000.0,
            };
        }

        private static StationMeetingPoint MetOn(OrbitSegment e, double ut = 2000.0)
        {
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(e, M.KerbinMu, out TwoBodyOrbit o));
            o.GetStateAtUT(ut, out Vector3d place, out Vector3d velocity);
            return new StationMeetingPoint
            {
                BodyName = e.bodyName, UT = ut, Inertial = place, HasVelocity = true, InertialVelocity = velocity,
                BodyGravParameter = M.KerbinMu, BodyRadius = M.KerbinRadius,
            };
        }

        private static string Expected(in StationMeetingPoint meeting)
        {
            StationOrbitShape r = StationOrbitMatch.RecordedOrbit(meeting, M.KerbinMu, M.KerbinRadius);
            return StationOrbitShape.Describe(r, r, false);
        }

        // catches: an angle read in another frame than stock's, which sends the player to a wrong plane; a number left out
        // that alone keeps the route waiting, or shown where it says nothing.
        [Theory]
        [InlineData(152.1, 148.9, 0.1, 77.0, 120.0, "Ap 152.1 km, Pe 148.9 km, inclination 0.1\u00B0")]
        [InlineData(152.1, 148.9, 51.6, 77.0, 120.0, "Ap 152.1 km, Pe 148.9 km, inclination 51.6\u00B0, LAN 77.0\u00B0")]
        [InlineData(900.0, 148.9, 51.6, 77.0, 120.0,
            "Ap 900.0 km, Pe 148.9 km, inclination 51.6\u00B0, LAN 77.0\u00B0, argument of Pe 120.0\u00B0")]
        [InlineData(900.0, 148.9, 0.2, 300.0, 120.0,
            "Ap 900.0 km, Pe 148.9 km, inclination 0.2\u00B0, LAN + argument of Pe 60.0\u00B0")]
        [InlineData(900.0, 148.9, 179.8, 300.0, 120.0,
            "Ap 900.0 km, Pe 148.9 km, inclination 179.8\u00B0, LAN - argument of Pe 180.0\u00B0")]
        public void ExpectedOrbit_IsTheRecordedOneInStocksNumbers(
            double ap, double pe, double inclination, double node, double argument, string text)
        {
            OrbitSegment e = Orbit(ap, pe, inclination, node, argument);
            StationMeetingPoint meeting = MetOn(e);
            Assert.Equal(text, Expected(meeting));
            // The station put back by these numbers reads the same.
            StationOrbitShape recorded = StationOrbitMatch.RecordedOrbit(meeting, M.KerbinMu, M.KerbinRadius);
            Assert.Equal(text, StationOrbitShape.Describe(StationOrbitShape.Live(D.LiveStation(e)), recorded, false));
        }

        // catches: the orbit at the dock named where the recordings leave the station on another; an orbit named from a place
        // alone or from one that hits the ground.
        [Fact]
        public void ExpectedOrbit_IsTheOneTheRecordingsLeaveItOn_AndOnlyARealOrbit()
        {
            StationMeetingPoint meeting = MetOn(Orbit(150.0, 150.0, 0.0, 0.0, 0.0));
            StationMeetingPoint left = MetOn(Orbit(155.0, 150.0, 0.0, 0.0, 0.0), 3000.0);
            meeting.HasLeft = true;
            meeting.LeftUT = 3000.0;
            meeting.LeftInertial = left.Inertial;
            meeting.LeftVelocity = left.InertialVelocity;
            Assert.StartsWith("Ap 155.0 km, Pe 150.0 km", Expected(meeting));

            meeting.LeftVelocity *= 0.5;
            Assert.Null(Expected(meeting));
            meeting.LeftVelocity *= 4.0;
            Assert.Null(Expected(meeting));
            meeting.HasLeft = meeting.HasVelocity = false;
            Assert.Null(Expected(meeting));
        }

        // catches: a station at another body, or on the surface, whose route does not say where it belongs; a station in place
        // that is given an expected orbit, which would put it on the route's row.
        [Fact]
        public void Classify_NamesTheExpectedOrbitForEveryStationThatIsOff()
        {
            OrbitSegment e = Orbit(150.0, 150.0, 0.0, 0.0, 0.0);
            StationMeetingPoint meeting = MetOn(e);
            Assert.False(StationOrbitMatch.Classify(meeting, D.StationGuid, D.LiveStation(e)).ExpectedOrbit.Known);
            Assert.False(StationOrbitMatch.Classify(meeting, D.StationGuid, default(StationLiveOrbit)).ExpectedOrbit.Known);

            StationOrbitMatchResult moved = StationOrbitMatch.Classify(
                meeting, D.StationGuid, D.LiveStation(Orbit(250.0, 240.0, 0.0, 0.0, 0.0)));
            Assert.Equal(StationOrbitClass.Moved, moved.Class);
            Assert.Equal(150000.0, moved.ExpectedOrbit.ApoapsisMeters, 1);
            Assert.Equal(240000.0, moved.OrbitNow.PeriapsisMeters, 1);

            OrbitSegment mun = e;
            mun.bodyName = "Mun";
            StationLiveOrbit away = D.LiveStation(mun);
            away.BodyGravParameter = 6.5138398e10;
            away.BodyRadius = 200000.0;
            StationOrbitMatchResult other = StationOrbitMatch.Classify(meeting, D.StationGuid, away);
            Assert.Equal(StationOrbitClass.OtherBody, other.Class);
            Assert.Equal("Ap 150.0 km, Pe 150.0 km round Kerbin, inclination 0.0\u00B0",
                StationOrbitShape.Describe(other.ExpectedOrbit, other.ExpectedOrbit, true));
            Assert.Contains(" km round Mun, inclination ", StationOrbitShape.Describe(other.OrbitNow, other.ExpectedOrbit, false));
            // Without the recorded body's own numbers the other body's are not used.
            meeting.BodyGravParameter = 0.0;
            Assert.False(StationOrbitMatch.Classify(meeting, D.StationGuid, away).ExpectedOrbit.Known);

            StationLiveOrbit landed = D.LiveStation(e);
            landed.OnSurface = true;
            StationOrbitMatchResult down = StationOrbitMatch.Classify(meeting, D.StationGuid, landed);
            Assert.Equal(StationOrbitClass.NotAnOrbit, down.Class);
            Assert.True(down.ExpectedOrbit.Known);
            Assert.False(down.OrbitNow.Known);
        }

        // catches: a low orbit round another body, which is no stable orbit before it is another body, named without its body
        // beside the recorded one.
        [Fact]
        public void ALowOrbitRoundAnotherBody_NamesBothBodies()
        {
            OrbitSegment low = Orbit(150.0, 150.0, 0.0, 0.0, 0.0);
            StationMeetingPoint meeting = MetOn(low);
            low.bodyName = "Mun";
            low.semiMajorAxis = 230000.0;
            low.eccentricity = 0.2;
            StationLiveOrbit live = D.LiveStation(low);
            live.BodyGravParameter = 6.5138398e10;
            live.BodyRadius = 200000.0;
            live.BodyHasAtmosphere = false;
            live.BodyAtmosphereDepth = 0.0;
            StationOrbitMatchResult r = StationOrbitMatch.Classify(meeting, D.StationGuid, live);
            Assert.Equal(StationOrbitClass.NotAnOrbit, r.Class);
            string line = StationLoopCancel.FormatMatch(r, true, meeting);
            Assert.Contains(" expectedOrbit='Ap 150.0 km, Pe 150.0 km round Kerbin, inclination 0.0\u00B0'", line);
            Assert.Contains(" orbitNow='Ap 76.0 km, Pe -16.0 km round Mun, inclination 0.0\u00B0'", line);
        }

        // catches: a route that waits while the two orbits read the same, so the player cannot tell what to change: the plane, the
        // long axis, or both are turned, and the text leaves the angle out.
        [Theory]
        [InlineData(150.0, 150.0)]
        [InlineData(155.0, 149.0)]
        [InlineData(300.0, 100.0)]
        [InlineData(2000.0, 100.0)]
        [InlineData(12000.0, 100.0)]
        public void AWaitingRoute_NeverReadsTheSameOrbitTwice(double ap, double pe)
        {
            int moved = 0;
            for (double inclination = 0.0; inclination < 5.0; inclination = Math.Max(0.02, inclination * 1.15))
            for (int turned = 1; turned <= 3; turned++)
            for (int place = 0; place < 12; place++)
            {
                OrbitSegment e = Orbit(ap, pe, inclination, 77.0, 120.0), live = e;
                StationMeetingPoint meeting = MetOn(e, 2000.0 + place * Math.PI / 6.0 * Math.Sqrt(Math.Pow(e.semiMajorAxis, 3.0) / M.KerbinMu));
                if (turned != 2)
                    live.longitudeOfAscendingNode += 180.0;
                // The Pe stays where it is when only the plane is turned.
                if (turned != 3)
                    live.argumentOfPeriapsis += 180.0;
                StationOrbitMatchResult r = StationOrbitMatch.Classify(meeting, D.StationGuid, D.LiveStation(live));
                if (r.Class == StationOrbitClass.Match)
                    continue;
                moved++;
                Assert.NotEqual(StationOrbitShape.Describe(r.ExpectedOrbit, r.ExpectedOrbit, false),
                    StationOrbitShape.Describe(r.OrbitNow, r.ExpectedOrbit, false));
            }
            Assert.True(moved > 20, moved.ToString());
        }

        private static StationLoopReading Reading() => new StationLoopReading
        {
            StationName = "Station Alpha", HowFarOff = "20.0 km off, the ship can follow it up to 6.5 km",
            Class = StationOrbitClass.Moved,
            Expected = new StationOrbitShape
            {
                Known = true, BodyName = "Kerbin", ApoapsisMeters = 152100.0, PeriapsisMeters = 148900.0, InclinationDegrees = 0.3,
            },
        };

        // catches: the hover or the detail lines without the orbit the route expects (owner, 2027-01-01).
        [Fact]
        public void HoverAndDetailLines_SayTheExpectedOrbitAndTheOneNow()
        {
            StationLoopReading r = Reading();
            const string orbitNow = "Ap 172.1 km, Pe 150.9 km, inclination 0.3\u00B0";
            const string held = "Held: station moved off its orbit";
            const string expected = held + " (20.0 km off, the ship can follow it up to 6.5 km)."
                + " Expected orbit: Ap 152.1 km, Pe 148.9 km, inclination 0.3\u00B0.";
            string whole = expected + " Now: Ap 172.1 km, Pe 150.9 km, inclination 0.3\u00B0.";
            Assert.Equal(whole, LogisticsHoldPresentation.StationOrbitHover(held, r, orbitNow, whole.Length));
            Assert.Equal(expected, LogisticsHoldPresentation.StationOrbitHover(held, r, orbitNow, whole.Length - 1));

            LogisticsHoldPresentation.StationOrbitLines(r, orbitNow, out string line, out string now);
            Assert.Equal("Expected orbit of Station Alpha: Ap 152.1 km, Pe 148.9 km, inclination 0.3\u00B0.", line);
            Assert.Equal("Its orbit now: Ap 172.1 km, Pe 150.9 km, inclination 0.3\u00B0.", now);

            r.Expected = default(StationOrbitShape);
            Assert.Null(LogisticsHoldPresentation.StationOrbitHover(held, r, orbitNow, 218));
            LogisticsHoldPresentation.StationOrbitLines(r, orbitNow, out line, out now);
            Assert.Null(line);
            Assert.Null(now);
        }

        // catches: the longest hover cut by the Logistics window's one-line strip.
        [Fact]
        public void Hover_FitsTheLogisticsStripAtItsLongest()
        {
            int budget = TooltipEchoBox.BudgetChars(LogisticsWindowUI.DefaultWindowWidth, TooltipEchoBox.SingleLine);
            StationLoopReading r = Reading();
            r.HowFarOff = "1234 km off, the ship can follow it up to 1234 km";
            r.Expected = new StationOrbitShape
            {
                Known = true, BodyName = "Kerbin", ApoapsisMeters = 83456000.0, PeriapsisMeters = 83456000.0, InclinationDegrees = 123.4,
                NodeDegrees = 123.4, PeriapsisDegrees = 123.4, NodeCounts = true, PeriapsisCounts = true,
            };
            string text = LogisticsHoldPresentation.StationOrbitHover(
                "Held: " + LogisticsHoldClauses.CompactDestinationStationMoved, r, r.ExpectedOrbit, budget);
            Assert.Contains("argument of Pe 123.4", text);
            Assert.True(text.Length <= budget, text.Length + " over " + budget + ": " + text);
        }
    }
}
