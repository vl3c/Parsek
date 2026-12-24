using System;
using System.Collections.Generic;
using Parsek.Reaim;
using Xunit;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;

namespace Parsek.Tests
{
    /// <summary>
    /// What turns with a real station and what does not (<see cref="LaunchStation"/> for a start,
    /// <see cref="StationLap"/> for an arrival): each answer is held against where the station itself goes.
    /// </summary>
    public class StationTurnTests
    {
        private const double Mu = 3.5316e12, PassUT = 5000.0;

        private static BodyRotation Planet => new BodyRotation
        {
            BodyName = "Kerbin", Radius = 6e5, GravParameter = Mu, RotationPeriod = 21549.425, InitialRotationDeg = 90.0, Rotates = true,
        };

        private static OrbitSegment Orbit(double tilt, double stretch) => new OrbitSegment
        {
            bodyName = "Kerbin", semiMajorAxis = 8e5, eccentricity = stretch, inclination = tilt,
            longitudeOfAscendingNode = 40.0, argumentOfPeriapsis = 70.0, meanAnomalyAtEpoch = 1.1, epoch = 123.0,
            startUT = 0.0, endUT = 1e9,
        };

        private static double Lap => 2.0 * Math.PI * Math.Sqrt(8e5 * 8e5 * 8e5 / Mu);

        private static Vector3d At(in OrbitSegment orbit, double ut)
        {
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(orbit, Mu, out var path));
            return path.GetPositionAtUT(ut);
        }

        // The arrival's place at the dock, turned about the axis the reading names.
        private static Vector3d Turned(LaunchTurnAxis axis, in OrbitSegment orbit, Vector3d at, double degrees)
            => TrajectoryMath.AxisTurn.About(axis == null ? new Vector3d(0.0, 0.0, 1.0)
                : TrajectoryMath.AxisTurn.OrbitNormal(orbit.inclination, orbit.longitudeOfAscendingNode), degrees).Rotate(at);

        // ------------------------------------------------------------------ an arrival

        // catches: a station that is faster where it is lower met on an even clock; one flown against the planet's turn
        // met on the other side; a tilted one turned about the pole.
        [Theory]
        [InlineData(0.0, 0.0, false)]
        [InlineData(180.0, 0.0, false)]
        [InlineData(0.0, 0.02, true)]
        [InlineData(180.0, 0.02, true)]
        [InlineData(30.0, 0.0, true)]
        [InlineData(30.0, 0.02, true)]
        [InlineData(120.0, 0.02, true)]
        public void TheClockOfATurnedArrival_IsWhenTheStationIsThere(double tilt, double stretch, bool aboutItsOwnOrbit)
        {
            OrbitSegment orbit = Orbit(tilt, stretch);
            StationLap lap = StationLap.TryRead(orbit, Planet, PassUT);
            Assert.Equal(aboutItsOwnOrbit, lap.Axis != null);
            Assert.InRange(lap.MissShare, 0.0, StationLap.MaxMissShare);
            Vector3d at = At(orbit, PassUT);
            for (double turn = -170.0; turn < 180.0; turn += 35.0)
            {
                Vector3d ship = Turned(lap.Axis, orbit, at, turn), station = At(orbit, PassUT + lap.ClockDegrees(turn) / 360.0 * Lap);
                // Over the same place: what is left is the height the stretched orbit has there.
                Assert.InRange(Vector3d.Angle(ship, station), 0.0, 1e-5);
                Assert.InRange((ship - station).magnitude / at.magnitude, 0.0, lap.MissShare * 1.05 + 1e-9);
                Assert.Equal(0.0, OrbitArrivalTurn.Wrap180(lap.PathDegrees(lap.ClockDegrees(turn)) - turn), 6);
            }
            Assert.Equal(0.0, lap.ClockDegrees(0.0));
            Assert.Equal(0.0, lap.PathDegrees(double.NaN));
        }

        [Fact]
        public void AStationOnAStretchedOrbit_StraysTooFarFromTheTurn()
        {
            Assert.True(StationLap.TryRead(Orbit(0.0, 0.06), Planet, PassUT).MissShare > StationLap.MaxMissShare);
            Assert.Null(StationLap.TryRead(Orbit(0.0, 1.2), Planet, PassUT));
            Assert.Null(StationLap.TryRead(Orbit(0.0, 0.0), Planet, double.NaN));
        }

        // catches: a run under way restarted because the live orbit was read a little off, or going on to a station
        // that was moved round its own orbit.
        [Fact]
        public void TheSameOrbit_IsKnownAgain_ThroughTheNoiseOfAReading()
        {
            StationLap Read(OrbitSegment o, double ut = PassUT) => StationLap.TryRead(o, Planet, ut);
            OrbitSegment orbit = Orbit(30.0, 0.02), noisy = orbit, moved = orbit;
            noisy.eccentricity += 1e-8;
            noisy.meanAnomalyAtEpoch += 1e-7;
            moved.meanAnomalyAtEpoch += 0.1;
            Assert.True(StationLap.Same(Read(orbit), Read(noisy)));
            Assert.True(StationLap.Same(null, null));
            Assert.False(StationLap.Same(Read(orbit), null));
            Assert.False(StationLap.Same(null, Read(orbit)));
            Assert.False(StationLap.Same(Read(orbit), Read(moved)));
            Assert.False(StationLap.Same(Read(orbit), Read(Orbit(30.0, 0.01))));
            Assert.False(StationLap.Same(Read(Orbit(0.0, 0.0)), Read(Orbit(180.0, 0.0))));
        }

        // ------------------------------------------------------------------ a start

        [Theory]
        [InlineData(0.0, 0.0, false, false)]
        [InlineData(30.0, 0.0, false, true)]
        [InlineData(0.0, 0.03, true, false)]
        [InlineData(150.0, 0.0, true, false)]
        public void AStart_TurnsWithARoundOrbit_AndLeavesOnWholeLapsOfAnyOther(
            double tilt, double stretch, bool wholeLaps, bool aboutItsOwnOrbit)
        {
            LaunchStation station = LaunchStation.TryRead(7u, "g", "Depot", Orbit(tilt, stretch), Planet, Lap, PassUT - 12.0, PassUT);
            Assert.Equal(wholeLaps, station.WholeLapsOnly);
            Assert.Equal(aboutItsOwnOrbit, station.Axis != null);
            Assert.Equal(12.0, station.LateSeconds, 9);
            Assert.Equal(wholeLaps && stretch > 0.0, station.MissShare > LaunchStation.MaxMissShare);
        }

        [Fact]
        public void AStart_WithNoOrbitToRead_IsNone()
        {
            Assert.Null(LaunchStation.TryRead(7u, "g", "Depot", Orbit(0.0, 1.2), Planet, Lap, PassUT, PassUT));
            Assert.Null(LaunchStation.TryRead(7u, "g", "Depot", Orbit(0.0, 0.0), Planet, 0.0, PassUT, PassUT));
            Assert.Null(LaunchStation.TryRead(7u, "g", "Depot", Orbit(0.0, 0.0), Planet, Lap, PassUT, double.NaN));
        }

        // catches: a ship leaving a station round a moon when the station is back but the moon has gone on, or the
        // other way round.
        [Theory]
        [InlineData(3000.0, 138984.4, 0.0)]
        [InlineData(3000.0, 138984.4, 700.0)]
        [InlineData(9000.0, 1077310.5, -40.0)]
        public void AStartAtAStationRoundAMoon_GoesWhenBothHaveTurnedByTheSameAngle(double lap, double moonLap, double late)
        {
            LaunchStation station = LaunchStation.TryRead(
                7u, "g", "Depot", Orbit(0.0, 0.0), Planet, lap, PassUT - late, PassUT);
            MoonGroundSteps steps = station.StepsWithItsMoon(moonLap, w => 0.0, ut => default(MoonTurnAnswer));
            Assert.Equal(station.TurnStepSeconds(moonLap), steps.StepSeconds);
            for (int n = 0; n < 5; n++)
            {
                double shift = steps.LateSeconds + n * steps.StepSeconds;
                Assert.Equal(0.0, Math.IEEERemainder((shift - late) / lap - shift / moonLap, 1.0), 9);
            }
        }

        // catches: a whole lap counted from the recorded undock of a station that stands late.
        [Fact]
        public void TheWholeLapsOfALateStation_AreCountedFromWhereItIs()
        {
            var orbits = new MoonOrbits(1000.0, 0.0, 300.0);
            Assert.Equal(2300.0, orbits.Nearest(2000.0));
            Assert.Equal(1300.0, orbits.Nearest(1790.0));
            Assert.Equal(2000.0, new MoonOrbits(1000.0).Nearest(2000.0));
        }

        // ------------------------------------------------------------------ the axis of the solve

        // catches: the way in to a tilted station aimed at a turn about the pole.
        [Fact]
        public void ATurnAboutAnAxis_ReadsBackAsTheBearingAboutIt()
        {
            Vector3d axis = TrajectoryMath.AxisTurn.OrbitNormal(30.0, 40.0).xzy, v = new Vector3d(3.0, 1.0, -2.0);
            Assert.True(OrbitArrivalTurn.TryBearing(axis, v, out double before, out double tilt));
            Vector3d turned = OrbitArrivalTurn.RotateAbout(axis, v, 25.0);
            Assert.True(OrbitArrivalTurn.TryBearing(axis, turned, out double after, out double same));
            Assert.Equal(25.0, OrbitArrivalTurn.Wrap180(after - before), 9);
            Assert.Equal(tilt, same, 9);
            Assert.Equal(v.magnitude, turned.magnitude, 9);
            Assert.InRange((OrbitArrivalTurn.RotateAboutPole(v, 25.0) - OrbitArrivalTurn.RotateAbout(Vector3d.zero, v, 25.0)).magnitude, 0.0, 1e-12);
            Assert.False(OrbitArrivalTurn.TryBearing(axis, axis * 2.0, out _, out _));
        }
    }
}
