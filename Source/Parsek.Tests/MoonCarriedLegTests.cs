using System;
using System.Linq;
using Parsek.Reaim;
using Xunit;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests
{
    /// <summary>
    /// The way between a station of a moon and one of its planet, before the flight goes on to another planet
    /// (<see cref="MoonCarriedTurn"/>, <see cref="MoonCarriedLeg"/>, <see cref="ClimbStayOrbit.Between"/>,
    /// docs/dev/route-and-loop-rules.md section 9), on made-up orbits round Kerbin and the Mun.
    /// </summary>
    public class MoonCarriedLegTests
    {
        private const double KerbinMu = StationMeetingPointTests.KerbinMu, MunMu = 6.5138398e10, Tau = 2.0 * Math.PI;
        private const double LeavesUT = 5000.0, CrossesUT = 11000.0, DocksUT = 38000.0, MunReach = 2429559.1;

        private static StationLiveOrbit Round(string body, double mu, double a, double phase, double e = 0.0, double tilt = 0.0) => new StationLiveOrbit
        {
            Found = true, LaunchGuid = "g", Packed = true, BodyGravParameter = mu, BodyRadius = body == "Mun" ? 200000.0 : 600000.0,
            Elements = new OrbitSegment
            {
                bodyName = body, semiMajorAxis = a, eccentricity = e, inclination = tilt, longitudeOfAscendingNode = 30.0,
                meanAnomalyAtEpoch = phase, epoch = 0.0,
            },
        };

        private static BodyRotation Kerbin => StationMeetingPointTests.Bodies("Kerbin").Value;

        private static BodyRotation Mun => new BodyRotation { BodyName = "Mun", GravParameter = MunMu, Rotates = true, RotationPeriod = 138984.38 };

        private static MoonCarriedTurn Turn(double e = 0.0, double tilt = 0.0)
            => MoonCarriedTurn.TryRead(Round("Mun", KerbinMu, 12e6, 1.7, e, tilt), Mun, Kerbin, CrossesUT, MunReach);

        private static Vector3d At(in StationLiveOrbit s, double ut)
        {
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(s.Elements, s.BodyGravParameter, out TwoBodyOrbit orbit));
            return orbit.GetPositionAtUT(ut);
        }

        private static StationOverhead Passes(StationLiveOrbit s, double ut, MoonCarriedTurn turn, double lead)
        {
            StationOverhead passes = StationOverhead.TryBuild(new StationMeetingPoint { BodyName = s.Elements.bodyName, UT = ut, Inertial = At(s, ut) },
                s, turn.TurnsAs, 0.0, 20.0, lead, out string why, turnRadians: turn.Radians);
            Assert.True(passes != null, why);
            return passes;
        }

        // catches: a turn by the moon's average way round where its orbit is stretched, one that runs on past whole laps, and
        // one that goes the wrong way for a moon that goes round backwards.
        [Theory]
        [InlineData(0.0, 0.0)]
        [InlineData(0.2, 0.0)]
        [InlineData(0.0, 180.0)]
        [InlineData(0.05, 176.0)]
        public void ThePath_IsTurnedAsFarAsTheMoonHasGoneRound(double e, double tilt)
        {
            StationLiveOrbit moon = Round("Mun", KerbinMu, 12e6, 1.7, e, tilt);
            MoonCarriedTurn turn = Turn(e, tilt);
            double lap = Tau * Math.Sqrt(Math.Pow(12e6, 3) / KerbinMu);
            Assert.Equal(tilt > 90.0 ? -lap : lap, turn.TurnsAs.RotationPeriod, 3);
            foreach (double later in new[] { 0.0, 0.1 * lap, 0.77 * lap, 9.4 * lap, 250.0 * lap })
            {
                Vector3d there = At(moon, CrossesUT + later), turned = StationOverhead.Turned(At(moon, CrossesUT), turn.Radians(later));
                Assert.InRange(Math.Abs(Math.IEEERemainder(Math.Atan2(there.y, there.x) - Math.Atan2(turned.y, turned.x), Tau)), 0.0, 1e-9);
                Assert.Equal((there - turned).magnitude / MunReach, turn.MissShare(later), 9);
                if (e == 0.0)
                    Assert.InRange(turn.MissShare(later), 0.0, 1e-6);
            }
        }

        [Fact]
        public void AMoonOrACrossingThatCannotBeRead_GivesNoTurn()
        {
            StationLiveOrbit moon = Round("Mun", KerbinMu, 12e6, 1.7);
            Assert.Null(MoonCarriedTurn.TryRead(moon, Mun, Kerbin, double.NaN, MunReach));
            Assert.Null(MoonCarriedTurn.TryRead(moon, Mun, Kerbin, CrossesUT, 0.0));
            moon.Found = false;
            Assert.Null(MoonCarriedTurn.TryRead(moon, Mun, Kerbin, CrossesUT, MunReach));
        }

        // catches: a launch that finds one of the two stations somewhere else, one after the instant asked for, a later one that
        // was passed over, and a longest wait that is told too short.
        [Fact]
        public void EveryLaunch_FindsBothStationsOnTheTurnedPath_AndIsTheLastOne()
        {
            MoonCarriedTurn turn = Turn();
            StationLiveOrbit low = Round("Mun", MunMu, 230e3, 0.4), home = Round("Kerbin", KerbinMu, 800e3, 2.2);
            StationOverhead leaves = Passes(low, LeavesUT, turn, 0.0), docks = Passes(home, DocksUT, turn, DocksUT - LeavesUT);
            var leg = new MoonCarriedLeg(leaves, docks, 20.0, turn);
            Assert.InRange(leg.LongestGapSeconds, leg.MeanGapSeconds, 5e6);
            for (int i = 0; i < 80; i++)
            {
                double asked = 3e7 + i * 1234567.0, launch = leg.LastBefore(asked);
                Assert.InRange(asked - launch, 0.0, leg.LongestGapSeconds);
                Vector3d left = StationOverhead.Turned(At(low, LeavesUT), turn.Radians(launch)), met = StationOverhead.Turned(At(home, DocksUT), turn.Radians(launch));
                Assert.InRange((At(low, LeavesUT + launch) - left).magnitude, 0.0, 5.0);
                // As late as the coast to it can make up: twenty seconds of its lap.
                Assert.InRange((At(home, DocksUT + launch) - met).magnitude, 0.0, 60e3);
                Assert.Equal(launch, leg.LastBefore(launch + 1.0), 3);
                double before = leg.LastBefore(launch - 1.0);
                Assert.InRange(launch - before, 1.0, leg.LongestGapSeconds);
            }
        }

        // catches: a line-up seen only once in the time read taken for one that comes round, and the moon left out of it.
        [Fact]
        public void WithAMoonThatIsHardlyEverInPlace_ThereIsNoLongestWait_OrAFarLongerOne()
        {
            StationLiveOrbit low = Round("Mun", MunMu, 230e3, 0.4), home = Round("Kerbin", KerbinMu, 800e3, 2.2);
            double Longest(MoonCarriedTurn turn)
                => new MoonCarriedLeg(Passes(low, LeavesUT, turn, 0.0), Passes(home, DocksUT, turn, DocksUT - LeavesUT), 20.0, turn).LongestGapSeconds;
            Assert.True(Longest(Turn(0.0, 6.0)) > 5.0 * Longest(Turn()));
        }

        // Docked with a station that is gone: the ship is where it docked, and where the station would be when it leaves.
        // catches: a step at the dock or at the undock, also where no orbit goes through both places near the station's own.
        [Theory]
        [InlineData(13426.0, 5e-2)]
        [InlineData(61017.0, 2.3e-2)]
        [InlineData(378125.0, -5e-2)]
        [InlineData(54356.0, 6e-3)]
        public void BesideAStationThatIsGone_TheWaitTakesUpWhatItWasOff(double waits, double offRadians)
        {
            OrbitSegment recorded = Round("Kerbin", KerbinMu, 800e3, 2.2).Elements, drawn = recorded;
            drawn.meanAnomalyAtEpoch += offRadians;
            drawn.startUT = DocksUT;
            drawn.endUT = DocksUT + 4000.0;
            OrbitSegment stay = ClimbStayOrbit.Between(recorded, drawn, DocksUT, DocksUT + waits, KerbinMu);
            Assert.Equal(drawn.startUT, stay.startUT);
            Assert.Equal(drawn.endUT, stay.endUT);
            StationLiveOrbit On(OrbitSegment o) => new StationLiveOrbit { Elements = o, BodyGravParameter = KerbinMu };
            Assert.InRange((At(On(stay), DocksUT) - At(On(recorded), DocksUT)).magnitude, 0.0, 100.0);
            Assert.InRange((At(On(stay), DocksUT + waits) - At(On(drawn), DocksUT + waits)).magnitude, 0.0, 100.0);
            Assert.InRange(stay.semiMajorAxis, 790e3, 810e3);
        }

        // catches: a docked ship flung round the planet to make up some kilometres in a few seconds.
        [Fact]
        public void WithNoTimeToTakeItUp_TheShipStaysOnTheStationsOwnOrbit()
        {
            OrbitSegment recorded = Round("Kerbin", KerbinMu, 800e3, 2.2).Elements, drawn = recorded;
            drawn.meanAnomalyAtEpoch += 0.05;
            OrbitSegment stay = ClimbStayOrbit.Between(recorded, drawn, DocksUT, DocksUT + 12.0, KerbinMu);
            Assert.InRange(stay.semiMajorAxis, 790e3, 810e3);
            Assert.InRange(stay.eccentricity, 0.0, 0.01);
        }

        // catches: the wait drawn beside a real station that is met a little off its turned place, and the two mixed up.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheDockedShip_IsOnTheStationsOwnOrbit_UnlessThatIsGone(bool gone)
        {
            MoonCarriedTurn turn = Turn();
            OrbitSegment station = Round("Kerbin", KerbinMu, 800e3, 2.2).Elements;
            var live = new StationLiveOrbit { Elements = station, BodyGravParameter = KerbinMu };
            // Some seconds before the station is at its turned place.
            double OffAt(double shift) => (At(live, DocksUT + shift) - StationOverhead.Turned(At(live, DocksUT), turn.Radians(shift))).magnitude;
            double launch = Enumerable.Range(0, 5000).Select(i => 7.0e6 + i).First(shift => OffAt(shift) < 40e3), undock = launch + 40e3;
            Assert.InRange(OffAt(launch), 20e3, 40e3);
            var climb = new ClimbToStation(Kerbin, DocksUT, DocksUT + 3990.0, DocksUT + 4000.0, 0.0, 1e6, 1e5, 0.0, _ => launch, station,
                carried: turn, stationAsRecorded: gone);
            OrbitSegment stay = climb.StayOrbitOf(undock).Value;
            Vector3d Drawn(double recordedUT)
            {
                Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(stay, KerbinMu, out TwoBodyOrbit orbit));
                return StationOverhead.Turned(orbit.GetPositionAtUT(recordedUT), climb.TurnDegrees(undock) * Math.PI / 180.0);
            }
            Vector3d turned = StationOverhead.Turned(At(live, DocksUT), turn.Radians(launch));
            Assert.InRange((Drawn(DocksUT) - (gone ? turned : At(live, DocksUT + launch))).magnitude, 0.0, 200.0);
            double leaves = DocksUT + 4000.0 + undock - launch;
            Assert.InRange((Drawn(leaves) - At(live, leaves + launch)).magnitude, 0.0, 200.0);
        }
    }
}
