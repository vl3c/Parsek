using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The way over of a ship whose recorded time stands ahead (<see cref="PathCrossOver"/>), and which of its orbits it
    /// waits on.</summary>
    [Collection("Sequential")]
    public class PathCrossOverTests : IDisposable
    {
        private const double Mu = 3.5316e12, Axis = 700000.0, From = 1200.0, Stands = 2000.0, Until = 2600.0;

        private static readonly double Lap = 2.0 * Math.PI * Math.Sqrt(Axis * Axis * Axis / Mu);

        private static readonly TrajectoryMath.BoundaryFrame.BodyRotation Kerbin = new TrajectoryMath.BoundaryFrame.BodyRotation
        {
            BodyName = "Kerbin", Radius = 600000.0, GravParameter = Mu, RotationPeriod = 21549.425, Rotates = true,
        };

        public PathCrossOverTests() => ParsekLog.SuppressLogging = true;

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private static OrbitSegment Orbit(double startUT, double endUT, double axis = Axis) => new OrbitSegment
        {
            startUT = startUT, endUT = endUT, semiMajorAxis = axis, eccentricity = 0.001, inclination = 5.0, epoch = 1000.0, bodyName = "Kerbin",
        };

        private static Vector3d At(List<OrbitSegment> orbits, double headUT, double lead)
        {
            foreach (OrbitSegment s in orbits)
                if (headUT >= s.startUT && headUT <= s.endUT)
                {
                    Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(s, Mu, out BallisticExtrapolator.TwoBodyOrbit o));
                    return o.GetPositionAtUT(headUT + lead);
                }
            throw new InvalidOperationException("no orbit at " + headUT);
        }

        private static PathCrossOver.Ask WaitsForLaps(List<OrbitSegment> orbits, double degrees, double stretch)
        {
            Vector3d now = At(orbits, From, 0.0);
            return new PathCrossOver.Ask
            {
                Orbits = orbits, Body = Kerbin, FromUT = From, UntilUT = Until, StandsAtUT = Stands, Now = now,
                Drawn = TrajectoryMath.AxisTurn.About(new Vector3d(0.3, 0.2, 1.0).normalized, degrees).Rotate(now) * stretch,
            };
        }

        // catches: a ship that is a lap ahead of its recorded time at the end of the wait and back at the lap's start on another
        // orbit the moment after, or that jumps onto its new path where the way over ends.
        [Theory]
        [InlineData(0.5, 1.0)]
        [InlineData(-2.0, 1.004)]
        public void AWaitOfWholeLaps_IsWaitedBesideTheNewPathAndGoneOverAfter(double degrees, double stretch)
        {
            var orbits = new List<OrbitSegment> { Orbit(1000.0, 4000.0) };
            PathCrossOver.Ask ask = WaitsForLaps(orbits, degrees, stretch);
            PathCrossOver path = PathCrossOver.TryMake(ask, out string reason);
            Assert.True(path != null, reason);
            List<OrbitSegment> over = path.OrbitsOf(orbits);

            Assert.InRange((At(over, From, 0.0) - ask.Drawn).magnitude, 0.0, 1.0);
            Vector3d atTheStand = At(over, Stands, 0.0);
            Assert.InRange((At(over, Stands, 3.0 * Lap) - atTheStand).magnitude, 0.0, 1.0);
            Assert.InRange((At(over, Stands + 1e-5, 0.0) - atTheStand).magnitude, 0.0, 1.0);
            Assert.InRange((At(over, Until - 1e-6, 0.0) - At(orbits, Until, 0.0)).magnitude, 0.0, 1.0);
            Assert.InRange((At(over, Until + 1.0, 0.0) - At(orbits, Until + 1.0, 0.0)).magnitude, 0.0, 1e-3);
            for (double ut = From; ut < Until + 20.0; ut += 1.0)
                Assert.InRange((At(over, ut, 0.0) - 2.0 * At(over, ut + 1.0, 0.0) + At(over, ut + 2.0, 0.0)).magnitude, 0.0, 200.0);
        }

        // catches: laps through the ground or the air for a ship that was drawn well above its new path.
        [Fact]
        public void AWaitBesideThePathThatWouldComeTooLow_IsRefused()
            => Assert.Null(PathCrossOver.TryMake(WaitsForLaps(new List<OrbitSegment> { Orbit(1000.0, 4000.0) }, 0.0, 1.05), out _));

        [Fact]
        public void AWaitOfWholeLaps_IsTheSameFromTheSave()
        {
            var orbits = new List<OrbitSegment> { Orbit(1000.0, 4000.0) };
            PathCrossOver path = PathCrossOver.TryMake(WaitsForLaps(orbits, 1.0, 1.0), out _);
            var node = new ConfigNode("WAY");
            path.SaveInto(node);
            PathCrossOver again = PathCrossOver.TryLoad(node, orbits, Kerbin, out string reason);
            Assert.True(again != null, reason);
            Assert.Equal(path.Describe(), again.Describe());
            foreach (double ut in new[] { From, 1700.0, Stands, 2300.0, Until })
                Assert.InRange((At(again.OrbitsOf(orbits), ut, 0.0) - At(path.OrbitsOf(orbits), ut, 0.0)).magnitude, 0.0, 1e-3);
        }

        // catches: one coast up to the end of a wait for a ship that burns before it, drawn on the orbit from before the burn.
        [Fact]
        public void ABurnOrAStretchOfSamplesBeforeTheWait_IsNotOneOrbit()
        {
            bool OneOrbit(double leadAtTheEnd, out bool wholeLaps, params OrbitSegment[] orbits) => BesideStationPaths.IsOnOneOrbit(
                new GhostMapPresence.DrawnShip { BodyName = "Kerbin", HeadUT = From, Orbits = new List<OrbitSegment>(orbits) }, Mu, Stands, leadAtTheEnd, out wholeLaps);

            Assert.True(OneOrbit(2.0 * Lap, out bool laps, Orbit(1000.0, 4000.0)));
            Assert.True(laps);
            Assert.True(OneOrbit(0.4 * Lap, out laps, Orbit(1000.0, 1500.0), Orbit(1500.0, 4000.0)));
            Assert.False(laps);
            // At the edge of a planet's reach the orbits round two bodies share an instant.
            OrbitSegment round = Orbit(Stands, 4000.0, 0.9 * Axis);
            round.bodyName = "Mun";
            Assert.True(OneOrbit(0.4 * Lap, out laps, round, Orbit(1000.0, Stands)));
            Assert.False(laps);
            Assert.False(OneOrbit(2.0 * Lap, out _, Orbit(1000.0, 1500.0), Orbit(1530.0, 4000.0)));
            Assert.False(OneOrbit(2.0 * Lap, out _, Orbit(1000.0, 1500.0), Orbit(1500.0, 4000.0, 1.01 * Axis)));
        }
    }
}
