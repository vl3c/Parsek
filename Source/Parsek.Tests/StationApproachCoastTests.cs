using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Reaim;
using Xunit;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests
{
    // The last coast before a dock, aimed for each launch at the place the station has then (StationApproachCoast).
    // The ship here: a circular parking orbit, a burn, a long coast up to the station, a braking burn, the approach.
    [Collection("Sequential")]
    public class StationApproachCoastTests : IDisposable
    {
        private const double Burn = 1000.0, Meeting = 2200.0, Dock = 2300.0, CoastEnd = 2100.0;
        private const double StationAltitude = 200000.0;
        private static readonly BodyRotation Kerbin = StationMeetingPointTests.Kerbin;
        private readonly List<string> logLines = new List<string>();
        private readonly TwoBodyOrbit parking, coast, station;

        public StationApproachCoastTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            double r = Kerbin.Radius + 100000.0, v = Math.Sqrt(Kerbin.GravParameter / r);
            Assert.True(TwoBodyOrbit.TryCreate(new Vector3d(r, 0, 0), new Vector3d(0, v, 0), Kerbin.GravParameter, Burn, out parking));
            Assert.True(TwoBodyOrbit.TryCreate(new Vector3d(r, 0, 0), new Vector3d(0, v + 60.0, 0), Kerbin.GravParameter, Burn, out coast));
            coast.GetStateAtUT(Meeting, out Vector3d at, out _);
            station = Circular(at, 0.0);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        // A circular orbit through a point at the meeting, its plane tilted there by so many degrees.
        private static TwoBodyOrbit Circular(Vector3d at, double tiltDeg)
        {
            double speed = Math.Sqrt(Kerbin.GravParameter / at.magnitude), tilt = tiltDeg * Math.PI / 180.0;
            Vector3d along = Vector3d.Cross(new Vector3d(0, 0, 1), at.normalized);
            Vector3d v = speed * (Math.Cos(tilt) * along + Math.Sin(tilt) * new Vector3d(0, 0, 1));
            Assert.True(TwoBodyOrbit.TryCreate(at, v, Kerbin.GravParameter, Meeting, out TwoBodyOrbit orbit));
            return orbit;
        }

        private static OrbitSegment Segment(in TwoBodyOrbit orbit, double from, double to)
            => BallisticExtrapolator.CreateSegmentStoredFrame(orbit, "Kerbin", from, to);

        private static TrajectoryPoint Sample(Vector3d place, double ut)
        {
            Assert.True(TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(place, Kerbin, ut, out double lat, out double lon, out double alt));
            return new TrajectoryPoint { ut = ut, latitude = lat, longitude = lon, altitude = alt, bodyName = "Kerbin" };
        }

        private static Vector3d PlaceOf(TrajectoryPoint p) => TrajectoryMath.BoundaryFrame.BodyFixedCartesian(
            p.latitude, p.longitude + TrajectoryMath.BoundaryFrame.RotationAngleDegAt(Kerbin, p.ut), p.altitude, Kerbin.Radius);

        // The ship's recording: orbits to the end of the coast, samples through the braking burn, then beside the station.
        private Recording Ship()
        {
            var rec = new Recording { RecordingId = "ship" };
            rec.OrbitSegments.Add(Segment(parking, 100.0, Burn));
            rec.OrbitSegments.Add(Segment(coast, Burn, CoastEnd));
            var burn = new List<TrajectoryPoint>();
            var beside = new List<TrajectoryPoint>();
            for (double ut = CoastEnd; ut <= Dock; ut += 10.0)
                (ut <= Meeting ? burn : beside).Add(Sample(coast.GetPositionAtUT(Math.Min(ut, Meeting))
                    + (ut > Meeting ? station.GetPositionAtUT(ut) - station.GetPositionAtUT(Meeting) : Vector3d.zero), ut));
            rec.Points.AddRange(burn);
            rec.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.OrbitalCheckpoint, startUT = 100.0, endUT = CoastEnd,
                checkpoints = new List<OrbitSegment>(rec.OrbitSegments), frames = new List<TrajectoryPoint>(),
            });
            rec.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute, startUT = CoastEnd, endUT = Meeting, frames = new List<TrajectoryPoint>(burn),
            });
            rec.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative, startUT = Meeting, endUT = Dock,
                frames = new List<TrajectoryPoint> { new TrajectoryPoint { ut = Meeting, latitude = 1.0, bodyName = "Kerbin" } },
                bodyFixedFrames = beside,
            });
            return rec;
        }

        private static LoopStationApproachPlan Plan(double rampStart = 1500.0) => new LoopStationApproachPlan
        {
            Mode = StationApproachMode.LiveApproach, CarrierIndex = 0, CarrierRecordingId = "ship",
            RampStartUT = rampStart, MeetingUT = Meeting, HandOverEndUT = Meeting + 40.0, DockUT = Dock,
        };

        private StationApproachCoast Build(
            in TwoBodyOrbit live, out string reason, LoopStationApproachPlan plan = null, RecordingTree tree = null,
            double fromUT = 100.0, Recording ship = null)
        {
            station.GetStateAtUT(Meeting, out Vector3d p, out Vector3d v);
            var meeting = new StationMeetingPoint { BodyName = "Kerbin", UT = Meeting, Inertial = p, HasVelocity = true, InertialVelocity = v };
            var reading = new StationLiveOrbit
            {
                Found = true, Elements = Segment(live, Meeting, Meeting + 1.0), BodyRadius = Kerbin.Radius,
                BodyGravParameter = Kerbin.GravParameter, BodyHasAtmosphere = true, BodyAtmosphereDepth = 70000.0,
            };
            return StationApproachCoast.TryBuild(plan ?? Plan(), meeting, reading, Kerbin, ship ?? Ship(), fromUT, tree, out reason);
        }

        private double LoggedCost() => double.Parse(System.Text.RegularExpressions.Regex.Match(
            logLines.Last(l => l.Contains("coast(s), ")), @"coast\(s\), ([0-9.]+)m/s").Groups[1].Value, CultureInfo.InvariantCulture);

        private Vector3d At(double ut)
        {
            station.GetStateAtUT(ut, out Vector3d p, out _);
            return p;
        }

        private static Vector3d PlaceAt(IEnumerable<OrbitSegment> segments, double ut)
        {
            OrbitSegment s = segments.First(x => ut >= x.startUT && ut <= x.endUT);
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(s, Kerbin.GravParameter, out TwoBodyOrbit orbit));
            return orbit.GetPositionAtUT(ut);
        }

        [Fact]
        public void AStationWhereItWasRecorded_NeedsNoOtherCoast()
        {
            StationApproachCoast coasts = Build(station, out string reason);
            Assert.True(coasts != null, reason);
            Assert.Null(coasts.ForLaunch(0.0, 0.0, leftoverSeconds: 0.0));
        }

        // catches: a friend's ship shown on its recorded way to the station when the launch also begins a way down after a wait.
        [Fact]
        public void TheApproachIsFound_BehindAWayDown()
        {
            StationApproachCoast.AimedApproach launch = Build(station, out _).ForLaunch(50000.0, 0.0, leftoverSeconds: 6.0);
            Assert.NotNull(launch);
            IAimedLaunch down = LoopRules.WayDownCoastTests.WayDownAfter(launch);
            Assert.NotSame(launch, down);
            Assert.Same(launch, StationApproachCoast.AimedApproach.Of(down));
            Assert.Same(launch, StationApproachCoast.AimedApproach.Of(launch));
            Assert.Null(StationApproachCoast.AimedApproach.Of(LoopRules.WayDownCoastTests.WayDownAfter(null)));
            Assert.Null(StationApproachCoast.AimedApproach.Of(null));
        }

        [Theory]
        [InlineData(0.0, 6.0)] // the ship is late: the station has flown on
        [InlineData(0.0, -6.0)]
        [InlineData(0.3, 0.0)] // the station's orbit is tilted since
        [InlineData(0.3, 4.0)]
        public void TheShipEndsItsCoastAsFarFromTheStationAsItWasRecorded(double tiltDeg, double leftover)
        {
            TwoBodyOrbit now = Circular(At(Meeting) + new Vector3d(0, 0, tiltDeg * 5000.0), tiltDeg);
            StationApproachCoast coasts = Build(now, out string reason);
            Assert.True(coasts != null, reason);
            StationApproachCoast.AimedApproach launch = coasts.ForLaunch(50000.0, 0.0, leftoverSeconds: leftover);
            Assert.NotNull(launch);
            Assert.True(launch.OnTime);
            Assert.InRange(LoggedCost(), 0.0, StationApproachCoast.MaxCostMetersPerSecond);

            Recording ship = Ship();
            IPlaybackTrajectory aimed = launch.AimedTrajectory(ship, 50000.0);
            Assert.NotSame(ship, aimed);
            // A tilted orbit is nearest to the meeting point some metres before it.
            double close = tiltDeg > 0.0 ? 10.0 : 1.0;
            // Off the recorded coast the ship starts where it was, and ends beside the station of now.
            double start = aimed.OrbitSegments.Skip(1).First(s => s.startUT > Burn - 1.0).startUT;
            Assert.True((PlaceAt(aimed.OrbitSegments, start) - PlaceAt(ship.OrbitSegments, start)).magnitude < 1.0);
            Vector3d recorded = coast.GetPositionAtUT(CoastEnd) - station.GetPositionAtUT(CoastEnd);
            Assert.True((PlaceAt(aimed.OrbitSegments, CoastEnd) - now.GetPositionAtUT(CoastEnd + leftover) - recorded).magnitude < close);
            // The burn and the approach are flown as recorded, beside that station.
            for (int s = 1; s < 3; s++)
            {
                List<TrajectoryPoint> was = s == 1 ? ship.TrackSections[1].frames : ship.TrackSections[2].bodyFixedFrames;
                List<TrajectoryPoint> isNow = s == 1 ? aimed.TrackSections[1].frames : aimed.TrackSections[2].bodyFixedFrames;
                Assert.Equal(was.Count, isNow.Count);
                for (int i = 0; i < was.Count; i++)
                {
                    double ut = was[i].ut;
                    Vector3d beside = PlaceOf(was[i]) - station.GetPositionAtUT(ut);
                    Assert.True((PlaceOf(isNow[i]) - now.GetPositionAtUT(ut + leftover) - beside).magnitude < close, "at " + ut);
                }
            }
            // Metres beside the station are not places: they stay as they are.
            Assert.Equal(1.0, aimed.TrackSections[2].frames[0].latitude);
            Assert.Equal(aimed.TrackSections[1].frames.Select(p => p.latitude), aimed.Points.Select(p => p.latitude));
            Assert.Equal(aimed.OrbitSegments.Count, aimed.TrackSections[0].checkpoints.Count);
            Assert.Contains(logLines, l => l.Contains("[StationApproach]") && l.Contains("coast to the station: rec=ship") && l.Contains("on time"));
        }

        [Theory]
        [InlineData(3.0)]
        [InlineData(10.0)]
        [InlineData(-10.0)]
        public void AStationTheFlightItselfPushedAfterTheDock_IsReachedOnTheOrbitItHasNow(double push)
        {
            station.GetStateAtUT(Dock + 100.0, out Vector3d p, out Vector3d v);
            Assert.True(TwoBodyOrbit.TryCreate(p, v + push * v.normalized, Kerbin.GravParameter, Dock + 100.0, out TwoBodyOrbit now));
            StationApproachCoast coasts = Build(now, out string reason);
            Assert.True(coasts != null, reason);
            StationApproachCoast.AimedApproach launch = coasts.ForLaunch(50000.0, 0.0, leftoverSeconds: 0.0);
            Assert.True(launch != null && launch.OnTime);

            Assert.True(StationOrbitMatch.TryNearestPoint(now, At(Meeting), out double at, out _, out _));
            double pass = StationOrbitMatch.PassUTNearest(now, at, Meeting);
            Recording ship = Ship();
            IPlaybackTrajectory aimed = launch.AimedTrajectory(ship, 50000.0);
            Vector3d recorded = coast.GetPositionAtUT(CoastEnd) - station.GetPositionAtUT(CoastEnd);
            Assert.True((PlaceAt(aimed.OrbitSegments, CoastEnd) - now.GetPositionAtUT(pass + CoastEnd - Meeting) - recorded).magnitude < 1.0);
        }

        [Fact]
        public void TheRecordingItselfIsNeverChanged()
        {
            Recording ship = Ship(), same = Ship();
            StationApproachCoast coasts = Build(Circular(At(Meeting), 0.3), out _, ship: ship);
            Assert.NotSame(ship, coasts.ForLaunch(50000.0, 0.0, 3.0).AimedTrajectory(ship, 50000.0));
            Assert.Equal(same.Points.Select(p => p.longitude), ship.Points.Select(p => p.longitude));
            Assert.Equal(same.OrbitSegments.Select(s => s.semiMajorAxis), ship.OrbitSegments.Select(s => s.semiMajorAxis));
            Assert.Equal(same.TrackSections[2].bodyFixedFrames.Select(p => p.altitude), ship.TrackSections[2].bodyFixedFrames.Select(p => p.altitude));
            Assert.Equal(same.TrackSections[0].checkpoints.Select(s => s.inclination), ship.TrackSections[0].checkpoints.Select(s => s.inclination));
        }

        // The map line is built from the samples of the recording it is handed, and kept by a hash of their times:
        // both have to be the launch's own, or the burn and the approach stay where the recorded flight had them.
        [Fact]
        public void TheMapGetsTheBurnAndTheApproachOfTheLaunch()
        {
            Recording ship = Ship();
            StationApproachCoast coasts = Build(Circular(At(Meeting), 0.3), out _, ship: ship);
            StationApproachCoast.AimedApproach launch = coasts.ForLaunch(50000.0, 0.0, 3.0);
            IPlaybackTrajectory flown = launch.AimedTrajectory(ship, 50000.0);
            Recording drawn = launch.DrawnRecording(ship, 50000.0);
            Assert.NotSame(ship, drawn);
            Assert.Same(flown.Points, drawn.Points);
            Assert.Same(flown.OrbitSegments, drawn.OrbitSegments);
            Assert.Same(flown.TrackSections, drawn.TrackSections);
            Assert.Equal(ship.RecordingId, drawn.RecordingId);
            Assert.Same(drawn, launch.DrawnRecording(drawn, 50000.0));
            Assert.Equal(0L, ship.ViewPathKey);

            long recorded = Parsek.Display.GhostTrajectoryPolylineRenderer.ComputeContentHash(ship);
            long first = Parsek.Display.GhostTrajectoryPolylineRenderer.ComputeContentHash(drawn);
            Assert.NotEqual(recorded, first);
            Assert.Equal(first, Parsek.Display.GhostTrajectoryPolylineRenderer.ComputeContentHash(launch.DrawnRecording(ship, 50000.0)));
            Assert.NotEqual(first, Parsek.Display.GhostTrajectoryPolylineRenderer.ComputeContentHash(
                coasts.ForLaunch(90000.0, 0.0, 3.0).DrawnRecording(ship, 90000.0)));
        }

        [Fact]
        public void TwoCoastsOfOneSizeAndNode_HaveTwoDigests()
        {
            OrbitSegment a = Segment(coast, Burn, CoastEnd), b = a, c = a;
            b.inclination += 0.3;
            c.meanAnomalyAtEpoch += 0.01;
            ulong of = GhostMapPresence.OrbitListDigest(new List<OrbitSegment> { a });
            Assert.NotEqual(of, GhostMapPresence.OrbitListDigest(new List<OrbitSegment> { b }));
            Assert.NotEqual(of, GhostMapPresence.OrbitListDigest(new List<OrbitSegment> { c }));
        }

        [Fact]
        public void ATurnedLaunchAimsAtTheStationFromItsTurnedPath()
        {
            // The planet and the flight have turned by a quarter; the station's orbit has not.
            double offset = Kerbin.RotationPeriod * 7.25;
            TwoBodyOrbit now = Circular(At(Meeting), 0.0);
            StationApproachCoast.AimedApproach launch = Build(now, out _).ForLaunch(offset, turnedSeconds: offset, leftoverSeconds: 5.0);
            Assert.NotNull(launch);
            Vector3d end = PlaceAt(launch.AimedTrajectory(Ship(), offset).OrbitSegments, CoastEnd);
            // Turned back, the station of a circular orbit stands where it was recorded, five seconds on.
            Vector3d recorded = coast.GetPositionAtUT(CoastEnd) - station.GetPositionAtUT(CoastEnd);
            Assert.True((end - station.GetPositionAtUT(CoastEnd + 5.0) - recorded).magnitude < 1.0);
        }

        [Fact]
        public void TooLateForTheCoasts_TheApproachTakesUpWhatItCan()
        {
            StationApproachCoast coasts = Build(station, out _);
            // 80 s are 170 km along the orbit: no coast of 100 m/s reaches that.
            StationApproachCoast.AimedApproach launch = coasts.ForLaunch(50000.0, 0.0, 80.0);
            Assert.True(launch == null || (!launch.OnTime && LoggedCost() <= StationApproachCoast.MaxCostMetersPerSecond));
        }

        [Fact]
        public void TheSameLaunchIsWorkedOutOnce()
        {
            StationApproachCoast coasts = Build(station, out _);
            StationApproachCoast.AimedApproach launch = coasts.ForLaunch(50000.0, 0.0, 6.0);
            Assert.Same(launch, coasts.ForLaunch(50000.0, 0.0, 6.0));
            Recording ship = Ship();
            Assert.Same(launch.AimedTrajectory(ship, 50000.0), launch.AimedTrajectory(ship, 50000.0));
            Assert.NotSame(launch, coasts.ForLaunch(90000.0, 0.0, 6.0));
        }

        [Fact]
        public void AShipThatDroppedSomethingOnTheWay_IsAimedFromThereOn()
        {
            var tree = new RecordingTree { Id = "t" };
            tree.BranchPoints.Add(new BranchPoint { Id = "bp", UT = 1500.0, ParentRecordingIds = new List<string> { "ship" } });
            tree.BranchPoints.Add(new BranchPoint { Id = "other", UT = 1700.0, ParentRecordingIds = new List<string> { "another" } });
            StationApproachCoast.AimedApproach launch = Build(station, out _, tree: tree).ForLaunch(50000.0, 0.0, 3.0);
            Recording ship = Ship();
            IPlaybackTrajectory aimed = launch.AimedTrajectory(ship, 50000.0);
            for (double ut = 200.0; ut < 1500.0; ut += 100.0)
                Assert.True((PlaceAt(aimed.OrbitSegments, ut) - PlaceAt(ship.OrbitSegments, ut)).magnitude < 1.0, "at " + ut);
            Assert.True((PlaceAt(aimed.OrbitSegments, 2050.0) - PlaceAt(ship.OrbitSegments, 2050.0)).magnitude > 1000.0);
        }

        [Fact]
        public void NoCoastIsAimedForAStationThatIsNotThere_OrNotInOrbit()
        {
            LoopStationApproachPlan plan = Plan();
            plan.AsRecorded = true;
            Assert.Null(Build(station, out string reason, plan));
            Assert.Contains("real station", reason);
            plan = Plan();
            plan.IsStartDock = true;
            Assert.Null(Build(station, out _, plan));
            Assert.Null(Build(station, out reason, fromUT: Meeting));
            Assert.Contains("beside the station", reason);
            Assert.Null(Build(station, out reason, fromUT: CoastEnd));
            Assert.Contains("no coast", reason);
        }

        // A ship aimed at a moon first, then at the station round it.
        private sealed class Moon : IAimedLaunch
        {
            public TrajectoryMath.AxisTurn? TiltAt(string bodyName) => null;
            public OrbitSegment? OrbitLeftOn(string recordingId, double waitUT) => null;

            internal readonly List<OrbitSegment> Coast = new List<OrbitSegment>();

            public bool TryGetAimedSegments(string recordingId, List<OrbitSegment> recorded, double offsetSeconds,
                out List<OrbitSegment> segments, out List<OrbitSegment> coasts)
            {
                segments = new List<OrbitSegment>(recorded);
                coasts = Coast;
                return true;
            }

            public IPlaybackTrajectory AimedTrajectory(IPlaybackTrajectory recorded, double offsetSeconds) => recorded;
            public Recording DrawnRecording(Recording recorded, double offsetSeconds) => recorded;
        }

        // catches: either of the two aims lost, and a new path, so a new map line, on every frame.
        [Fact]
        public void AfterAMoon_BothAimsAreFlown()
        {
            StationApproachCoast coasts = Build(station, out _);
            IStationCoastLaunch launch = coasts.ForLaunch(1000.0, 1000.0, 6.0);
            Assert.NotNull(launch);
            Assert.Same(launch, launch.After(null));
            Recording ship = Ship();
            var moon = new Moon();
            moon.Coast.Add(ship.OrbitSegments[0]);
            IAimedLaunch both = launch.After(moon);
            Assert.Same(both, launch.After(moon));
            Assert.NotSame(both, launch.After(new Moon()));

            Assert.True(launch.TryGetAimedSegments("ship", ship.OrbitSegments, 1000.0, out List<OrbitSegment> alone, out List<OrbitSegment> own));
            both = launch.After(moon);
            Assert.True(both.TryGetAimedSegments("ship", ship.OrbitSegments, 1000.0, out List<OrbitSegment> segments, out List<OrbitSegment> flown));
            Assert.Equal(alone, segments);
            Assert.Equal(moon.Coast.Concat(own), flown);
            Assert.True(both.TryGetAimedSegments("ship", ship.OrbitSegments, 1000.0, out List<OrbitSegment> again, out _));
            Assert.Same(segments, again);
            // A recording that does not dock is the moon's alone.
            Assert.True(both.TryGetAimedSegments("other", ship.OrbitSegments, 1000.0, out _, out flown));
            Assert.Same(moon.Coast, flown);
            Assert.Equal(launch.AimedTrajectory(ship, 1000.0).OrbitSegments, both.AimedTrajectory(ship, 1000.0).OrbitSegments);
            Assert.Equal(launch.DrawnRecording(ship, 1000.0).OrbitSegments, both.DrawnRecording(ship, 1000.0).OrbitSegments);
        }

        [Fact]
        public void AnotherRecordingIsLeftAlone()
        {
            StationApproachCoast.AimedApproach launch = Build(station, out _).ForLaunch(50000.0, 0.0, 6.0);
            var other = Ship();
            other.RecordingId = "station";
            Assert.Same(other, launch.AimedTrajectory(other, 50000.0));
            Assert.False(launch.TryGetAimedSegments("station", other.OrbitSegments, 50000.0, out _, out _));
        }
    }
}
