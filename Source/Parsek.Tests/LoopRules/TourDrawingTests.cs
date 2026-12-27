using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>Where the flight view and the map draw the ships of a tour beside the one that flies it, at the moments the
    /// tour has no turned part of the flight for them.</summary>
    [Collection("Sequential")]
    public class TourDrawingTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;

        public TourDrawingTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
            ParsekFlight.LookRotationOverrideForTesting = TrajectoryMath.PureLookRotation;
            ParsekFlight.AngleAxisOverrideForTesting = TrajectoryMath.PureAngleAxis;
        }

        public void Dispose()
        {
            ParsekFlight.LookRotationOverrideForTesting = null;
            ParsekFlight.AngleAxisOverrideForTesting = null;
            world.Dispose();
            LoopFlight.ResetProduct();
        }

        private static TrajectoryPoint On(string body, double ut, double lat, double lon, double altitude)
            => new TrajectoryPoint
            {
                ut = ut, bodyName = body, latitude = lat, longitude = lon, altitude = altitude, rotation = Quaternion.identity,
                recordedGroundClearance = double.NaN,
            };

        // The ship of the flight down on Duna, and one that came off it there and stays.
        private LoopFlight WithAShipLeftOnDuna(bool stoodInTheBackground, out Recording left)
        {
            ForgedFlight f = ForgedFlights.Make(world, "kerbin-duna-and-back");
            f.PutInStore();
            Recording ship = f.Committed.OrderBy(r => r.StartUT).Last(r => r.TrackSections.Any(s => s.environment == SegmentEnvironment.SurfaceStationary
                && s.frames.Count > 0 && s.frames[0].bodyName == "Duna"));
            TrackSection stood = ship.TrackSections.Last(s => s.environment == SegmentEnvironment.SurfaceStationary && s.frames[0].bodyName == "Duna");
            double from = stood.startUT, until = stood.startUT + 0.5 * (stood.endUT - stood.startUT);
            TrajectoryPoint at = stood.frames[0];
            var frames = new List<TrajectoryPoint>
            {
                On("Duna", from, at.latitude, at.longitude + 0.01, at.altitude), On("Duna", until, at.latitude, at.longitude + 0.01, at.altitude),
            };
            left = new Recording
            {
                RecordingId = "left", VesselName = "Left", VesselPersistentId = 778u,
                RecordedVesselGuid = Guid.NewGuid().ToString("N"), StartBodyName = "Duna",
                StartSituation = "Landed", TerminalStateValue = TerminalState.Landed, ExplicitStartUT = from, ExplicitEndUT = until,
                Points = new List<TrajectoryPoint>(frames),
            };
            if (stoodInTheBackground)
                left.SurfacePos = new SurfacePosition { body = "Duna", latitude = at.latitude, longitude = at.longitude + 0.01, altitude = at.altitude };
            left.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.SurfaceStationary, referenceFrame = ReferenceFrame.Absolute, startUT = from, endUT = until,
                frames = frames, checkpoints = new List<OrbitSegment>(),
            });
            return LoopedWith(f, ship, left);
        }

        // The tour with another ship that comes off its own one when its recording starts.
        private LoopFlight LoopedWith(ForgedFlight f, Recording ship, Recording other)
        {
            var bp = new BranchPoint { Id = "leaves", UT = other.StartUT, Type = other.IsDebris ? BranchPointType.JointBreak : BranchPointType.Undock };
            other.TreeId = f.Tree.Id;
            other.ParentBranchPointId = bp.Id;
            bp.ParentRecordingIds.Add(ship.RecordingId);
            bp.ChildRecordingIds.Add(other.RecordingId);
            f.Tree.BranchPoints.Add(bp);
            f.Tree.Recordings[other.RecordingId] = other;
            RecordingStore.AddRecordingWithTreeForTesting(other);
            LoopFlight flight = LoopFlight.FromStore(world, "with " + other.VesselName).Loop();
            Assert.Null(flight.Refusal);
            Assert.True(flight.Unit.DrawsEachLaunch, "not a tour");
            return flight;
        }

        // catches: the map turning a ship that stands on Duna by the whole time since it was recorded, once the ship of the
        // tour is on its way home, while the flight view leaves it where it stands (mission 48 of the career: 561 km).
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AShipLeftOnTheGround_StandsThere_WhereverTheTourIs(bool stoodInTheBackground)
        {
            LoopFlight flight = WithAShipLeftOnDuna(stoodInTheBackground, out Recording left);
            int member = flight.Committed.FindIndex(r => r.RecordingId == "left");
            var probe = new ReplayProbe(flight);
            int after = 0;
            foreach (LaunchTable.Launch launch in LaunchTable.First(flight.Unit, 2))
                for (int n = 0; n < 200; n++)
                {
                    double live = launch.UT + (launch.EndUT - launch.UT) * (n + 0.37) / 200.0;
                    var shown = new List<ProbeGhost>();
                    probe.Member(member, live, shown);
                    if (shown.Count == 0)
                        continue;
                    ProbeGhost g = Assert.Single(shown);
                    string when = g.ReplayUT.ToString("F0", IC) + " of " + left.EndUT.ToString("F0", IC);
                    Assert.True(g.Placed, "not drawn at " + when + ": " + g.Reason);
                    Assert.True(probe.Map(member, live, out ProbeGhost map) && map.Placed, "not on the map at " + when + ": " + map.Reason);
                    world.StandAt(live, "Duna");
                    TrajectoryPoint p = left.Points[0];
                    Vector3d stood = world["Duna"].GetWorldSurfacePosition(p.latitude, p.longitude, p.altitude).xzy + world.BodyPos("Duna", live);
                    Assert.True((g.Pos - stood).magnitude < 5.0, "drawn " + (g.Pos - stood).magnitude.ToString("F0", IC) + " m off at " + when);
                    Assert.True((map.Pos - stood).magnitude < 5.0, "on the map " + (map.Pos - stood).magnitude.ToString("F0", IC) + " m off at " + when);
                    if (g.ReplayUT > left.EndUT + 1e5)
                        after++;
                }
            Assert.True(after > 20, after + " places after the tour left Duna");
        }

        // ------------------------------------------------------------------ beside the ship of the tour

        private static readonly Quaternion Still = new Quaternion(0f, 0f, 0f, 1f);

        // A sample over the ground of a ship on an orbit.
        private TrajectoryPoint OnTheOrbit(in OrbitSegment orbit, double ut)
        {
            Vector3d at = world.OrbitPos(orbit, ut), zero = world.SurfaceOffset(orbit.bodyName, 0.0, 0.0, 0.0, ut);
            return On(orbit.bodyName, ut, Math.Asin(at.z / at.magnitude) * 180.0 / Math.PI,
                (Math.Atan2(at.y, at.x) - Math.Atan2(zero.y, zero.x)) * 180.0 / Math.PI, at.magnitude - world.Row(orbit.bodyName).Radius);
        }

        // Recorded beside the ship of the tour and all but in its place, a sample a second up to "sampledTo".
        private TrackSection Beside(Recording ship, in OrbitSegment orbit, double from, double to, double sampledTo)
        {
            var s = new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic, referenceFrame = ReferenceFrame.Relative, source = TrackSectionSource.Active,
                startUT = from, endUT = to, anchorRecordingId = ship.RecordingId, sampleRateHz = 1f,
                frames = new List<TrajectoryPoint>(), bodyFixedFrames = new List<TrajectoryPoint>(), checkpoints = new List<OrbitSegment>(),
            };
            int count = (int)Math.Ceiling(sampledTo - from);
            for (int i = 0; i <= count; i++)
            {
                double ut = from + (sampledTo - from) * i / count;
                s.bodyFixedFrames.Add(OnTheOrbit(orbit, ut));
                TrajectoryPoint offset = On(orbit.bodyName, ut, 0.0, 0.0, 0.0);
                offset.rotation = Still;
                s.frames.Add(offset);
            }
            return s;
        }

        // catches: a ship that was recorded beside another one of the flight, itself recorded as an orbit, drawn at the other
        // one's recorded place on the other side of Duna, where its own samples end before the section does and in the moment
        // between two such sections (mission 48 of the career: 846 km for up to 1.3 s).
        [Theory]
        [InlineData(1.26)]
        [InlineData(8.0)]
        public void AShipBesideTheShipOfTheTour_StaysThere_PastItsLastSample(double unsampled)
        {
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, Stop.Ground("Kerbin", -0.0972, -74.5577),
                Stop.FlyBy("Eve", 120e3), Stop.Orbit("Duna", 80e3, 3));
            f.PutInStore();
            Recording ship = f.Committed.First(r => r.OrbitSegments.Any(IsRoundDuna));
            OrbitSegment orbit = ship.OrbitSegments.First(IsRoundDuna);
            double from = orbit.endUT - 1000.0, joint = from + 60.0, on = joint + 0.04, to = on + 60.0;
            var lander = new Recording
            {
                RecordingId = "lander", VesselName = "Lander", VesselPersistentId = ship.VesselPersistentId, RecordedVesselGuid = ship.RecordedVesselGuid,
                StartBodyName = "Duna", StartSituation = "Orbiting", TerminalStateValue = TerminalState.Orbiting, ExplicitStartUT = from, ExplicitEndUT = to,
            };
            lander.TrackSections.Add(Beside(ship, orbit, from, joint, joint - unsampled));
            lander.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic, referenceFrame = ReferenceFrame.Absolute, startUT = joint, endUT = on,
                frames = new List<TrajectoryPoint> { OnTheOrbit(orbit, joint), OnTheOrbit(orbit, on) }, checkpoints = new List<OrbitSegment>(),
            });
            lander.TrackSections.Add(Beside(ship, orbit, on, to, to - 0.5));
            foreach (TrackSection s in lander.TrackSections)
                lander.Points.AddRange(s.bodyFixedFrames ?? s.frames);
            LoopFlight flight = LoopedWith(f, ship, lander);

            int its = flight.Committed.FindIndex(r => r.RecordingId == "lander"), carrier = flight.Committed.FindIndex(r => r.RecordingId == ship.RecordingId);
            var probe = new ReplayProbe(flight);
            foreach (LaunchTable.Launch launch in LaunchTable.First(flight.Unit, 2))
            {
                double atTheJoint = WhenAt(flight, launch, carrier, joint);
                Assert.InRange(TurnAt(flight, launch, joint), 5.0, 355.0);
                for (double after = -unsampled - 2.0; after < 3.0; after += 0.02)
                {
                    double live = atTheJoint + after;
                    ProbeGhost lands = Only(probe, its, live), stays = Only(probe, carrier, live);
                    string when = after.ToString("F2", IC) + " s from the joint";
                    Assert.True(lands.Placed, "not drawn " + when + ": " + lands.Reason);
                    Assert.True((lands.Pos - stays.Pos).magnitude < 20.0,
                        (lands.Pos - stays.Pos).magnitude.ToString("F0", IC) + " m from the other ship " + when);
                }
            }
        }

        private static bool IsRoundDuna(OrbitSegment s) => s.bodyName == "Duna" && s.eccentricity < 0.9 && s.endUT - s.startUT > 1000.0;

        // How far the launch turns what was flown then, 0 to 360.
        private static double TurnAt(LoopFlight flight, LaunchTable.Launch launch, double ut)
        {
            OrbitSegment recorded = flight.Committed.SelectMany(r => r.OrbitSegments).First(s => IsRoundDuna(s) && s.startUT <= ut && s.endUT > ut);
            int member = flight.Committed.FindIndex(r => r.OrbitSegments.Contains(recorded));
            OrbitSegment flown = flight.Unit.PathOf(launch.Cycle).OrbitsOf(member, flight.Committed[member].OrbitSegments).First(s => s.startUT <= ut && s.endUT > ut);
            return ((flown.longitudeOfAscendingNode - recorded.longitudeOfAscendingNode) % 360.0 + 360.0) % 360.0;
        }

        // The live time a launch shows a recording at a recorded time.
        private static double WhenAt(LoopFlight flight, LaunchTable.Launch launch, int member, double ut)
        {
            Recording rec = flight.Committed[member];
            double Shown(double live) => GhostPlaybackLogic.ResolveTrackingStationSampleUT(member, rec.StartUT, rec.EndUT, live, flight.Units, out bool hidden) is double at
                && !hidden ? at : double.NaN;
            for (double live = launch.UT; live < launch.EndUT; live += 30.0)
            {
                double now = Shown(live);
                if (!(now <= ut) || !(Shown(live + 30.0) > ut))
                    continue;
                double there = live + ut - now;
                Assert.Equal(ut, Shown(there), 3);
                return there;
            }
            throw new InvalidOperationException("launch " + launch.Cycle.ToString(IC) + " never shows " + ut.ToString("R", IC));
        }

        private static ProbeGhost Only(ReplayProbe probe, int member, double live)
        {
            var shown = new List<ProbeGhost>();
            probe.Member(member, live, shown);
            return Assert.Single(shown);
        }
    }
}
