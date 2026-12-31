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
                    Assert.True(probe.Map(its, live, out ProbeGhost icon) && icon.Placed, "no map icon " + when + ": " + icon.Reason);
                    Assert.True((icon.Pos - lands.Pos).magnitude < 20.0,
                        (icon.Pos - lands.Pos).magnitude.ToString("F0", IC) + " m between the icon and the replay " + when);
                }
            }
        }

        // ------------------------------------------------------------------ dropped on the way between planets

        // catches: a stage dropped on the way between two planets never drawn, because what was recorded of it lies on the
        // recorded way (missions 35, 44 and 46 of the career). It falls behind the ship as recorded, and one step of its samples
        // holds a jump of a physics frame at the ship's speed.
        [Fact]
        public void AStageDroppedRoundTheSun_FallsFromTheShipOnItsArc()
        {
            ForgedFlight f = ForgedFlights.Make(world, "kerbin-duna-and-back");
            f.PutInStore();
            Recording ship = f.Committed.First(r => r.OrbitSegments.Any(IsRoundTheSun));
            OrbitSegment way = ship.OrbitSegments.First(IsRoundTheSun);
            double from = way.startUT + 20000.0;
            LoopFlight flight = LoopedWithAStage(f, ship, StageOff(ship, way, from), out int its, out int carrier);
            var probe = new ReplayProbe(flight);
            foreach (LaunchTable.Launch launch in LaunchTable.First(flight.Unit, 2))
            {
                double dropped = WhenAt(flight, launch, carrier, from);
                for (double after = 0.1; after < 9.9; after += 0.7)
                {
                    var shown = new List<ProbeGhost>();
                    probe.DroppedStage(its, dropped + after, shown);
                    ProbeGhost falls = Assert.Single(shown), flies = Only(probe, carrier, dropped + after), then = Only(probe, carrier, dropped + after + 60.0);
                    string when = after.ToString("F1", IC) + " s after";
                    Assert.True(falls.Placed, "not drawn " + when + ": " + falls.Reason);
                    double behind = -Vector3d.Dot(falls.Pos - flies.Pos, (then.Pos - flies.Pos).normalized), off = (falls.Pos - flies.Pos).magnitude;
                    output.WriteLine(when + ": " + behind.ToString("F2", IC) + " m behind, " + off.ToString("F2", IC) + " m off");
                    Assert.InRange(behind, 1.0 + 2.5 * after - 0.5, 1.0 + 2.5 * after + 0.5);
                    Assert.InRange(off, behind - 0.01, behind + 0.5);
                }
                Assert.True((world.OrbitPos(way, from) - Only(probe, carrier, dropped).Pos).magnitude > 1e8, "the arc is the recorded way");
            }
        }

        // catches: a stage a probe drops as it leaves its ship, gone 30 s later, for there the first of the few orbits ends that the probe leaves on.
        [Theory]
        [InlineData(20.0)]
        [InlineData(300.0)]
        public void AStageDroppedAsAProbeLeaves_FallsUntilTheArcEnds(double burnsAfter)
        {
            const double PartsUT = 213e6;
            ProbesToJool.LetGoLate(world, PartsUT, burnsAfter).PutInStore();
            LoopFlight f = LoopFlight.FromStore(world, "parts").Loop();
            Recording ship = f.Committed.First(r => r.VesselName == "Probe");
            Recording stage = StageOff(ship, ship.OrbitSegments[0], PartsUT + 1.0);
            OrbitSegment tail = ship.OrbitSegments[0];
            tail.isPredicted = true;
            tail.startUT = PartsUT + 11.0;
            stage.ExplicitEndUT = tail.endUT = PartsUT + 200000.0;
            stage.OrbitSegments.Add(tail);
            stage.LoopSyncParentIdx = f.Committed.IndexOf(ship);
            MissionTour tour = ShipsThatPartTests.ReadTour(world, out _);
            var all = new Reaim.TourLaunches(tour, tour.Plan.EndUT, 0.0);
            while (all.Count < 3)
                all.Step();
            for (int i = 0; i < 3; i++)
                Assert.Equal(tail.endUT, all.PathOf(i, 1).Of(999, stage).OrbitSegments.Last().endUT, 1);
        }

        // Ten seconds of a stage that falls behind the ship on "way", as recorded from "from" on.
        private Recording StageOff(Recording ship, OrbitSegment way, double from)
        {
            var beside = new List<TrajectoryPoint>();
            var places = new List<TrajectoryPoint>();
            for (int i = 0; i <= 50; i++)
            {
                double ut = from + i * 0.2;
                Vector3d at = world.OrbitPos(way, ut), ahead = world.OrbitVel(way, ut);
                TrajectoryPoint place = OnTheOrbit(way, ut), offset = On(way.bodyName, ut, 0.0, 0.0, -1.0 - 2.5 * (ut - from) - (i > 0 ? 150.0 : 0.0));
                place.rotation = TrajectoryMath.PureLookRotation(OverTheGround(way.bodyName, ahead, ut), OverTheGround(way.bodyName, at, ut));
                offset.rotation = Still;
                places.Add(place);
                beside.Add(offset);
            }
            var stage = new Recording
            {
                RecordingId = "stage", VesselName = "Stage", VesselPersistentId = 779u, RecordedVesselGuid = Guid.NewGuid().ToString("N"),
                IsDebris = true, ParentAnchorRecordingId = ship.RecordingId, StartBodyName = way.bodyName, TerminalStateValue = TerminalState.Orbiting,
                ExplicitStartUT = from, ExplicitEndUT = from + 10.0, Points = new List<TrajectoryPoint>(places),
            };
            stage.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic, referenceFrame = ReferenceFrame.Relative, source = TrackSectionSource.Background,
                startUT = from, endUT = from + 10.0, anchorRecordingId = ship.RecordingId, sampleRateHz = 5f,
                frames = beside, bodyFixedFrames = places, checkpoints = new List<OrbitSegment>(),
            });
            return stage;
        }

        private LoopFlight LoopedWithAStage(ForgedFlight f, Recording ship, Recording stage, out int its, out int carrier)
        {
            LoopFlight flight = LoopedWith(f, ship, stage);
            its = flight.Committed.FindIndex(r => r.RecordingId == stage.RecordingId);
            carrier = flight.Committed.FindIndex(r => r.RecordingId == ship.RecordingId);
            flight.Committed[its].LoopSyncParentIdx = carrier;
            return flight;
        }

        // catches: a stage that falls on into the space of the next planet gone from its edge on, where every other stage is drawn.
        [Theory]
        [InlineData(0.0)]
        [InlineData(45.0)]
        public void AStageDroppedBeforeAPlanet_FallsOnThere(double laterThanTheShip)
        {
            ForgedFlight f = ForgedFlights.Make(world, "kerbin-duna-and-back");
            f.PutInStore();
            Recording ship = f.Committed.First(r => r.OrbitSegments.Any(IsRoundTheSun));
            OrbitSegment way = ship.OrbitSegments.First(IsRoundTheSun);
            OrbitSegment there = f.Committed.SelectMany(r => r.OrbitSegments).Where(s => s.bodyName == "Duna").OrderBy(s => s.startUT).First();
            double from = way.endUT - 20000.0, edge = there.startUT + laterThanTheShip;
            Assert.InRange(there.startUT - way.endUT, -0.1, 0.1);
            Recording stage = StageOff(ship, way, from);
            way.startUT = from + 10.0;
            there.startUT = way.endUT = edge;
            there.endUT = edge + 5000.0;
            way.isPredicted = there.isPredicted = true;
            stage.OrbitSegments.AddRange(new[] { way, there });
            stage.ExplicitEndUT = there.endUT;
            stage.TerminalStateValue = TerminalState.Destroyed;
            LoopFlight flight = LoopedWithAStage(f, ship, stage, out int its, out int carrier);

            var probe = new ReplayProbe(flight);
            foreach (LaunchTable.Launch launch in LaunchTable.First(flight.Unit, 2))
            {
                double dropped = WhenAt(flight, launch, carrier, from);
                foreach (double ut in new[] { from + 1.0, from + 11.0, from + 10000.0, edge - 0.5, edge + 0.5, edge + 2500.0, edge + 4999.0 })
                {
                    var shown = new List<ProbeGhost>();
                    probe.DroppedStage(its, dropped + ut - from, shown);
                    string when = "launch " + launch.Cycle.ToString(IC) + ", " + (ut - edge).ToString("F1", IC) + " s from the edge";
                    ProbeGhost falls = Assert.Single(shown);
                    Assert.True(falls.Placed, "not drawn, " + when + ": " + falls.Reason);
                    var ships = new List<ProbeGhost>();
                    for (int i = 0; i < flight.Committed.Count; i++)
                        if (i != its && flight.Unit.MemberIndices.Contains(i))
                            probe.Member(i, dropped + ut - from, ships);
                    double off = ships.Where(s => s.Placed).Min(s => (s.Pos - falls.Pos).magnitude);
                    output.WriteLine(when + ": " + off.ToString("F1", IC) + " m off the ship");
                    Assert.InRange(off, 0.0, 200e3);
                }
            }
        }

        // catches: a stage dropped at a planet the tour leaves out, a weak pass, put on the arc by samples over that planet's
        // ground as if they were over the Sun's.
        [Fact]
        public void AStageDroppedInAPassThatIsLeftOut_IsNotPutOnTheArc()
        {
            ForgedFlight f = ForgedFlights.Make(world, "kerbin-past-duna-jool");
            f.PutInStore();
            Recording ship = f.Committed.First(r => r.OrbitSegments.Any(s => s.bodyName == "Duna"));
            OrbitSegment pass = ship.OrbitSegments.First(s => s.bodyName == "Duna");
            double from = 0.5 * (pass.startUT + pass.endUT);
            LoopFlight flight = LoopedWithAStage(f, ship, StageOff(ship, pass, from), out int its, out int carrier);
            var probe = new ReplayProbe(flight);
            foreach (LaunchTable.Launch launch in LaunchTable.First(flight.Unit, 2))
            {
                Assert.True(((Parsek.Reaim.TourPath)flight.Unit.PathOf(launch.Cycle)).FliesAnArcAt(ship.RecordingId, from), "the pass is flown");
                double dropped = WhenAt(flight, launch, carrier, from);
                for (double after = 0.1; after < 9.9; after += 0.7)
                {
                    var shown = new List<ProbeGhost>();
                    probe.DroppedStage(its, dropped + after, shown);
                    Assert.DoesNotContain(shown, s => s.Placed);
                }
            }
        }

        // A stage is retired where nothing was recorded of it (the coverage rule), and an orbit of the launch over such a hole
        // would draw it there.
        [Fact]
        public void AHoleInAStage_StaysAHoleOnAnArc()
        {
            TrackSection Beside(double from, double to, double sampledTo) => new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative, startUT = from, endUT = to,
                bodyFixedFrames = new List<TrajectoryPoint> { On("Sun", from, 0.0, 0.0, 0.0), On("Sun", sampledTo, 0.0, 0.0, 0.0) },
            };
            var stage = new Recording { RecordingId = "stage", IsDebris = true };
            stage.TrackSections.AddRange(new[] { Beside(100.0, 110.0, 109.5), Beside(110.3, 120.0, 114.0), Beside(125.0, 130.0, 130.0) });
            stage.OrbitSegments.Add(new OrbitSegment { bodyName = "Sun", startUT = 130.0, endUT = 200.0, isPredicted = true });
            stage.OrbitSegments.Add(new OrbitSegment { bodyName = "Sun", startUT = 300.0, endUT = 400.0 });
            Assert.Equal(new[] { new KeyValuePair<double, double>(100.0, 114.0), new KeyValuePair<double, double>(125.0, 200.0) },
                Parsek.Reaim.StageOnAnArc.Recorded(stage));
        }

        // Near an apsis and near the plane of the planets the angles of an orbit have to be good for more than an arc cosine gives.
        [Theory]
        [InlineData(0.0, 0.0)]
        [InlineData(1e-6, 1e-7)]
        [InlineData(0.3, 0.02)]
        [InlineData(3.0, 1e-4)]
        public void TheOrbitThroughAState_PassesThroughIt(double fromLowest, double tilt)
        {
            const double Mu = 1.1723328e18, Lowest = 13.5e9;
            foreach (double ecc in new[] { 0.21, 1.4 })
            {
                double anomaly = ecc > 1.0 ? fromLowest * 0.5 : fromLowest, r = Lowest * (1.0 + ecc) / (1.0 + ecc * Math.Cos(anomaly)),
                    s = Math.Sqrt(Mu / (Lowest * (1.0 + ecc)));
                Vector3d Tilted(double x, double y) => new Vector3d(x * 0.6 - y * 0.8 * Math.Cos(tilt), x * 0.8 + y * 0.6 * Math.Cos(tilt), y * Math.Sin(tilt));
                Vector3d p = Tilted(r * Math.Cos(anomaly), r * Math.Sin(anomaly)), v = Tilted(-s * Math.Sin(anomaly), s * (ecc + Math.Cos(anomaly)));
                Assert.True(Parsek.Reaim.StageOnAnArc.TryOrbit(p, v, Mu, 5e7, out OrbitSegment orbit));
                Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(orbit, Mu, out BallisticExtrapolator.TwoBodyOrbit back));
                back.GetStateAtUT(5e7, out Vector3d at, out Vector3d speed);
                Assert.True((at - p).magnitude < 0.01, "off by " + (at - p).magnitude.ToString("R", IC) + " m, e " + ecc.ToString(IC));
                Assert.True((speed - v).magnitude < 1e-4, "off by " + (speed - v).magnitude.ToString("R", IC) + " m/s, e " + ecc.ToString(IC));
            }
        }

        private static bool IsRoundTheSun(OrbitSegment s) => s.bodyName == "Sun" && s.endUT - s.startUT > 1e6;

        // A direction in the game's axes over the ground: x through longitude 0, y up the pole.
        private Vector3 OverTheGround(string body, Vector3d v, double ut)
        {
            Vector3d zero = world.SurfaceOffset(body, 0.0, 0.0, 0.0, ut).normalized;
            v = v.normalized;
            return new Vector3((float)(v.x * zero.x + v.y * zero.y), (float)v.z, (float)(v.y * zero.x - v.x * zero.y));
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
