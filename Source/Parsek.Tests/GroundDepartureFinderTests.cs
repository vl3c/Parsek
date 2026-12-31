using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// When a ship parked beside a player on the ground leaves before it becomes real (flight recorder
    /// design 14.5, "Surface case").
    /// </summary>
    public class GroundDepartureFinderTests
    {
        private const double Radius = 600000.0;
        private const double MetersPerDegree = 10471.976;

        private static TrajectoryPoint At(double ut, double meters, double altitude = 70.0, string body = "Kerbin")
            => new TrajectoryPoint
            {
                ut = ut, latitude = 0.0, longitude = -74.0 + meters / MetersPerDegree, altitude = altitude, bodyName = body,
            };

        private static TrackSection Section(SegmentEnvironment environment, params TrajectoryPoint[] frames)
            => new TrackSection
            {
                environment = environment, referenceFrame = ReferenceFrame.Absolute,
                startUT = frames[0].ut, endUT = frames[frames.Length - 1].ut, frames = new List<TrajectoryPoint>(frames),
            };

        private static Recording Flight(double start, double end, TerminalState terminal, params TrackSection[] sections)
        {
            return new Recording
            {
                RecordingId = "r" + start, ExplicitStartUT = start, ExplicitEndUT = end, TerminalStateValue = terminal,
                EndpointBodyName = "Kerbin", TrackSections = new List<TrackSection>(sections),
            };
        }

        private static bool Find(double now, out ShipDeparture departure, params Recording[] flights)
            => GroundDepartureFinder.TryFind(flights, now, "Kerbin", Radius, out departure);

        private static TrackSection LiftOffAt(double ut) => Section(SegmentEnvironment.Atmospheric,
            At(ut, 0, 71), At(ut + 2, 0, 90), At(ut + 5, 10, 400));

        [Fact]
        public void AParkedShipThatTakesOff_LeavesWhenItLastStood()
        {
            Assert.True(Find(100, out ShipDeparture d, Flight(0, 900, TerminalState.Orbiting,
                Section(SegmentEnvironment.SurfaceStationary, At(0, 0), At(3, 0), At(500, 0)),
                Section(SegmentEnvironment.SurfaceMobile, At(500, 0), At(502, 0.4)), LiftOffAt(502))));
            Assert.Equal(502.0, d.DepartureUT);
            Assert.Equal(DepartureKind.Orbit, d.Kind);
        }

        // The usual case: it landed on one flight and leaves on the next, hours later.
        [Fact]
        public void BetweenTwoFlightsItStands_AlsoWithTheFirstOneOver()
        {
            Recording lands = Flight(0, 200, TerminalState.Landed,
                Section(SegmentEnvironment.SurfaceMobile, At(150, 0), At(200, 8)));
            Recording leaves = Flight(5000, 5300, TerminalState.Orbiting, LiftOffAt(5010));
            Assert.True(Find(100, out ShipDeparture before, lands, leaves));
            Assert.True(Find(300, out ShipDeparture after, lands, leaves));
            Assert.True(Find(300, out ShipDeparture alone, leaves));
            Assert.Equal(5010.0, after.DepartureUT);
            Assert.Equal(5010.0, alone.DepartureUT);
            // It rolled 8 m on the way: no departure.
            Assert.Equal(5010.0, before.DepartureUT, 0);
        }

        [Fact]
        public void ARoverThatDrivesOff_LeavesForAnotherPlace()
        {
            Assert.True(Find(100, out ShipDeparture d, Flight(0, 900, TerminalState.Landed,
                Section(SegmentEnvironment.SurfaceStationary, At(0, 0), At(400, 0)),
                Section(SegmentEnvironment.SurfaceMobile, At(401, 3), At(405, 30), At(410, 80), At(900, 4000)))));
            Assert.Equal(401.0, d.DepartureUT);
            Assert.Equal(DepartureKind.OtherPlace, d.Kind);
        }

        // Settling and rocking on its wheels is no departure, and a few metres that end in a new stand are not either.
        [Fact]
        public void SmallMovesAreNoDeparture()
        {
            TrackSection rocks = Section(SegmentEnvironment.SurfaceMobile, At(200, 0), At(210, 2), At(220, 0));
            Assert.False(Find(100, out _, Flight(0, 300, TerminalState.Landed, rocks)));

            Assert.True(Find(100, out ShipDeparture d, Flight(0, 900, TerminalState.Orbiting,
                Section(SegmentEnvironment.SurfaceMobile, At(200, 0), At(210, 20)),
                Section(SegmentEnvironment.SurfaceStationary, At(210, 20), At(600, 20)), LiftOffAt(601))));
            // The second between the two sections it still stood.
            Assert.Equal(601.0, d.DepartureUT);
        }

        [Fact]
        public void AShipOnTheMoveNow_LeavesNow()
        {
            Assert.True(Find(405, out ShipDeparture d, Flight(0, 900, TerminalState.Landed,
                Section(SegmentEnvironment.SurfaceMobile, At(400, 0), At(405, 40), At(410, 80), At(420, 160)))));
            Assert.Equal(405.0, d.DepartureUT);
        }

        [Fact]
        public void ACoastWithNoRecordedPlace_IsADeparture()
        {
            TrackSection coast = new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic, referenceFrame = ReferenceFrame.OrbitalCheckpoint,
                startUT = 400, endUT = 900,
            };
            Recording rec = Flight(0, 900, TerminalState.Landed,
                Section(SegmentEnvironment.SurfaceStationary, At(0, 0), At(400, 0)), coast);
            rec.EndpointBodyName = "Mun";
            Assert.True(Find(100, out ShipDeparture d, rec));
            Assert.Equal(400.0, d.DepartureUT);
            Assert.Equal(DepartureKind.OtherBody, d.Kind);
            Assert.Equal("Mun", d.Destination);
        }

        [Fact]
        public void WithNothingRecordedAhead_NothingIsKnown()
        {
            Assert.False(Find(100, out _));
            Assert.False(GroundDepartureFinder.TryFind(null, 100, "Kerbin", Radius, out _));
        }
    }
}
