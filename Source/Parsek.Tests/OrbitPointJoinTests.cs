using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo PROBE-JUMPS-300M-FROM-ITS-STAGE: a stage and the probe it dropped round the Sun, the stage's recording
    /// over a few seconds after the split. Its stored orbit lies a constant small angle aside of every recorded
    /// point, as it did in the mission that showed it. All numbers are made up.
    /// </summary>
    public class OrbitPointJoinTests
    {
        private const double FirstSession = 2.1e-8, SecondSession = -2.5e-8;
        private const double Split = 150000000.0;

        private static readonly BodyRotation Sun = new BodyRotation
        {
            BodyName = "Sun", Radius = 261600000.0, GravParameter = 1.1723327948324908e18, RotationPeriod = 432000.0,
            InitialRotationDeg = 0.0, Rotates = true,
        };

        private static readonly BodyRotation Kerbin = new BodyRotation
        {
            BodyName = "Kerbin", Radius = 600000.0, GravParameter = 3.5316e12, RotationPeriod = 21549.425183089825,
            InitialRotationDeg = 90.0, Rotates = true,
        };

        private static UnrecordedCoastBridge.BridgeBody? Bodies(string name)
            => name == "Sun" ? new UnrecordedCoastBridge.BridgeBody { Rotation = Sun }
                : name == "Kerbin" ? new UnrecordedCoastBridge.BridgeBody { Rotation = Kerbin }
                : (UnrecordedCoastBridge.BridgeBody?)null;

        private static BodyRotation Of(string name) => Bodies(name).Value.Rotation;

        private static OrbitSegment SunOrbit(double startUT, double endUT) => new OrbitSegment
        {
            bodyName = "Sun", startUT = startUT, endUT = endUT, epoch = Split - 20000.0, meanAnomalyAtEpoch = 0.03,
            semiMajorAxis = 3.98e10, eccentricity = 0.659, inclination = 0.4, longitudeOfAscendingNode = 284.0,
            argumentOfPeriapsis = 0.7,
        };

        private static OrbitSegment LowOrbit(double startUT, double endUT) => new OrbitSegment
        {
            bodyName = "Kerbin", startUT = startUT, endUT = endUT, epoch = Split, meanAnomalyAtEpoch = 1.0,
            semiMajorAxis = 700000.0, eccentricity = 0.01, inclination = 5.0, longitudeOfAscendingNode = 20.0,
            argumentOfPeriapsis = 30.0,
        };

        private static void State(OrbitSegment orbit, double ut, out Vector3d position, out Vector3d velocity)
        {
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                orbit, Of(orbit.bodyName).GravParameter, out BallisticExtrapolator.TwoBodyOrbit conic));
            conic.GetStateAtUT(ut, out position, out velocity);
        }

        // A recorded sample of a ship that flies this orbit, turned aside by an angle and moved by some metres.
        private static TrajectoryPoint Sample(OrbitSegment orbit, double ut, double angle, Vector3d moved = default(Vector3d))
        {
            State(orbit, ut, out Vector3d p, out _);
            p += moved;
            double c = Math.Cos(angle), s = Math.Sin(angle);
            Assert.True(TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(
                new Vector3d(p.x * c - p.y * s, p.x * s + p.y * c, p.z), Of(orbit.bodyName), ut,
                out double lat, out double lon, out double alt));
            return new TrajectoryPoint { ut = ut, bodyName = orbit.bodyName, latitude = lat, longitude = lon, altitude = alt };
        }

        private static Vector3d Place(TrajectoryPoint point)
        {
            BodyRotation body = Of(point.bodyName);
            Assert.True(UnrecordedCoastBridge.TryLiftPosition(point, body,
                (lat, lon, alt) => UnrecordedCoastBridge.SurfaceYup(lat, lon, alt, body.Radius), out Vector3d place));
            return place;
        }

        private static Vector3d Drawn(OrbitSegment orbit, OrbitPointJoin join, double ut)
        {
            State(orbit, ut, out Vector3d position, out Vector3d velocity);
            return position + OrbitPointJoin.ToFrame(join.OffsetAt(ut), position, velocity);
        }

        private static TrackSection Points(OrbitSegment orbit, double startUT, double endUT, double angle,
            Vector3d moved = default(Vector3d), bool relative = false)
        {
            var frames = new List<TrajectoryPoint>();
            for (int i = 0; i <= 10; i++)
                frames.Add(Sample(orbit, startUT + (endUT - startUT) * i / 10.0, angle, moved));
            var section = new TrackSection
            {
                startUT = startUT, endUT = endUT, environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = relative ? ReferenceFrame.Relative : ReferenceFrame.Absolute,
                checkpoints = new List<OrbitSegment>(),
            };
            if (relative)
            {
                // Metres from the ship it was recorded beside, never degrees.
                section.frames = frames.Select(f => new TrajectoryPoint { ut = f.ut, bodyName = f.bodyName, latitude = 300.0 }).ToList();
                section.bodyFixedFrames = frames;
            }
            else
                section.frames = frames;
            return section;
        }

        private static TrackSection Rails(params OrbitSegment[] orbits) => new TrackSection
        {
            startUT = orbits[0].startUT, endUT = orbits[orbits.Length - 1].endUT, environment = SegmentEnvironment.ExoBallistic,
            referenceFrame = ReferenceFrame.OrbitalCheckpoint, checkpoints = orbits.ToList(), frames = new List<TrajectoryPoint>(),
        };

        private static Recording Flight(params TrackSection[] sections)
        {
            var rec = new Recording { RecordingId = "r", VesselName = "Stage", TrackSections = sections.ToList() };
            rec.ExplicitStartUT = sections[0].startUT;
            rec.ExplicitEndUT = sections[sections.Length - 1].endUT;
            return rec;
        }

        private static OrbitPointJoin Build(OrbitSegment orbit, Recording rec, bool pastEnd = false, Recording next = null)
        {
            Assert.True(OrbitPointJoin.TryBuild(orbit, new OrbitJoinRequest { Rec = rec, PastEnd = pastEnd, Next = next },
                Bodies, out OrbitPointJoin join));
            return join;
        }

        /// <summary>The report: the probe leaves at 1 m/s, the stage's recording ends 10 s later, and the probe goes on
        /// in points. Without the join the stage stands 280 m away from then on.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AStagePastItsEnd_StaysBesideTheProbeItDropped(bool relative)
        {
            OrbitSegment orbit = SunOrbit(Split - 10000.0, Split - 30.0);
            var kick = new Vector3d(0.4, -0.3, 0.2);
            Recording stage = Flight(Points(orbit, Split, Split + 10.0, FirstSession, kick, relative));
            OrbitPointJoin join = Build(orbit, stage, pastEnd: true);
            Assert.True(join.HasStart, join.StartNote);
            for (double t = 10.0; t <= 40.0; t += 5.0)
            {
                Vector3d probe = Place(Sample(orbit, Split + t, FirstSession, kick + new Vector3d(0.0, 0.0, t)));
                State(orbit, Split + t, out Vector3d stored, out _);
                Assert.InRange((stored - probe).magnitude, 250.0, 320.0);
                Assert.InRange((Drawn(orbit, join, Split + t) - probe).magnitude, t - 0.02, t + 0.02);
            }
        }

        [Fact]
        public void ACoastBetweenPoints_MeetsBothEnds_EachInItsOwnSession()
        {
            OrbitSegment orbit = SunOrbit(Split, Split + 280000.0);
            Recording rec = Flight(Points(orbit, Split - 20.0, Split, FirstSession), Rails(orbit),
                Points(orbit, orbit.endUT, orbit.endUT + 20.0, SecondSession));
            OrbitPointJoin join = Build(orbit, rec);
            Assert.True(join.HasStart && join.HasEnd, join.StartNote + " " + join.EndNote);
            Assert.InRange((Drawn(orbit, join, orbit.startUT) - Place(rec.TrackSections[0].frames[10])).magnitude, 0.0, 0.01);
            Assert.InRange((Drawn(orbit, join, orbit.endUT) - Place(rec.TrackSections[2].frames[0])).magnitude, 0.0, 0.01);
            Vector3d half = join.OffsetAt((orbit.startUT + orbit.endUT) / 2.0);
            Assert.InRange((half - (join.StartOffset + join.EndOffset) * 0.5).magnitude, 0.0, 0.01);
        }

        /// <summary>A flight picked up again starts on two short orbits before its first point: both are drawn where
        /// that point will be, and the coast that leads to it arrives there.</summary>
        [Fact]
        public void TheOrbitsBeforeAFirstPoint_AndTheCoastToThem_MeetIt()
        {
            OrbitSegment first = SunOrbit(Split + 5000.0, Split + 5000.3), second = SunOrbit(Split + 5000.3, Split + 5001.0);
            Recording next = Flight(Rails(first), Rails(second), Points(second, second.endUT, second.endUT + 20.0, SecondSession));
            OrbitPointJoin opening = Build(first, next);
            Assert.False(opening.HasStart);
            Assert.True(opening.HasEnd, opening.EndNote);
            OrbitSegment orbit = SunOrbit(Split - 10000.0, Split - 30.0);
            Recording rec = Flight(Points(orbit, Split, Split + 10.0, FirstSession));
            OrbitPointJoin coast = Build(orbit, rec, pastEnd: true, next: next);
            Assert.True(coast.HasStart && coast.HasEnd, coast.StartNote + " " + coast.EndNote);
            Assert.InRange((Drawn(orbit, coast, Split + 10.0) - Place(rec.TrackSections[0].frames[10])).magnitude, 0.0, 0.01);
            Assert.InRange((Drawn(orbit, coast, first.startUT) - Drawn(first, opening, first.startUT)).magnitude, 0.0, 0.5);
            Assert.InRange((Drawn(second, Build(second, next), second.endUT) - Place(next.TrackSections[2].frames[0])).magnitude, 0.0, 0.01);
        }

        [Fact]
        public void ARecordingThatEndsOnItsOwnOrbit_GoesOnWithoutAStep()
        {
            OrbitSegment orbit = SunOrbit(Split, Split + 9000.0);
            Recording rec = Flight(Points(orbit, Split - 20.0, Split, FirstSession), Rails(orbit));
            Recording next = Flight(Points(orbit, Split + 20000.0, Split + 20010.0, SecondSession));
            Vector3d own = Drawn(orbit, Build(orbit, rec), orbit.endUT);
            Vector3d coast = Drawn(orbit, Build(orbit, rec, pastEnd: true, next: next), orbit.endUT);
            Assert.InRange((own - coast).magnitude, 0.0, 0.001);
            Assert.InRange((own - Place(Sample(orbit, orbit.endUT, FirstSession))).magnitude, 0.0, 1.0);
        }

        // A point of a ship whose root part sits this far from its centre of mass along the orbit's axes: the centre of
        // mass flies the orbit, the point is the root's (todo REPLAY-STEPS-BETWEEN-POINTS-AND-ORBIT).
        private static TrajectoryPoint RootOf(OrbitSegment orbit, double ut, Vector3d root)
        {
            State(orbit, ut, out Vector3d position, out Vector3d velocity);
            return Sample(orbit, ut, 0.0, OrbitPointJoin.ToFrame(root, position, velocity));
        }

        private static TrackSection RootPoints(OrbitSegment orbit, double startUT, double endUT, Vector3d root)
        {
            TrackSection section = Points(orbit, startUT, endUT, 0.0);
            section.frames = section.frames.Select(p => RootOf(orbit, p.ut, root)).ToList();
            return section;
        }

        private static double OffRoot(OrbitSegment orbit, OrbitPointJoin join, double ut, Vector3d root)
            => (Drawn(orbit, join, ut) - Place(RootOf(orbit, ut, root))).magnitude;

        /// <summary>A station 11 m long below its root part, low over Kerbin: drawn on the stored orbit it stepped 11 m
        /// at both ends of every coast.</summary>
        [Fact]
        public void NearAPlanet_ACoastIsDrawnAtTheRootPart_NotAtTheCentreOfMass()
        {
            OrbitSegment orbit = LowOrbit(Split, Split + 1000.0);
            var root = new Vector3d(0.4, 11.2, 0.1);
            Recording rec = Flight(RootPoints(orbit, Split - 20.0, Split, root), Rails(orbit),
                RootPoints(orbit, orbit.endUT, orbit.endUT + 20.0, root));
            OrbitPointJoin join = Build(orbit, rec);
            Assert.True(join.HasStart && join.HasEnd, join.StartNote + " " + join.EndNote);
            Assert.InRange(OffRoot(orbit, default(OrbitPointJoin), orbit.startUT, root), 11.0, 11.4);
            for (double t = 0.0; t <= 1000.0; t += 125.0)
                Assert.InRange(OffRoot(orbit, join, Split + t, root), 0.0, 0.01);
        }

        /// <summary>The ship was turned round, or dropped a stage, where the coast ends: both ends meet their points.</summary>
        [Fact]
        public void NearAPlanet_AShipThatIsTurnedAtTheEnd_MeetsBothEnds()
        {
            OrbitSegment orbit = LowOrbit(Split, Split + 1000.0);
            Vector3d ahead = new Vector3d(0.0, 8.0, 0.0), behind = new Vector3d(1.0, -6.0, 0.0);
            OrbitPointJoin join = Build(orbit, Flight(RootPoints(orbit, Split - 20.0, Split, ahead), Rails(orbit),
                RootPoints(orbit, orbit.endUT, orbit.endUT + 20.0, behind)));
            Assert.InRange(OffRoot(orbit, join, orbit.startUT, ahead), 0.0, 0.01);
            Assert.InRange(OffRoot(orbit, join, orbit.endUT, behind), 0.0, 0.01);
        }

        [Fact]
        public void NearAPlanet_AShipPastItsEnd_GoesOnWithoutAStep()
        {
            OrbitSegment orbit = LowOrbit(Split, Split + 1000.0);
            var root = new Vector3d(0.4, 11.2, 0.1);
            // Ended on its own orbit, and ended in points.
            Recording onOrbit = Flight(RootPoints(orbit, Split - 20.0, Split, root), Rails(orbit));
            Assert.InRange(OffRoot(orbit, Build(orbit, onOrbit), orbit.endUT, root), 0.0, 0.01);
            Assert.InRange(OffRoot(orbit, Build(orbit, onOrbit, pastEnd: true), orbit.endUT, root), 0.0, 0.01);
            OrbitPointJoin join = Build(orbit, Flight(RootPoints(orbit, Split - 20.0, Split, root)), pastEnd: true);
            // Once round the planet it is still as far aside, not thousands of metres along.
            double period = 2.0 * Math.PI * Math.Sqrt(Math.Pow(orbit.semiMajorAxis, 3.0) / Kerbin.GravParameter);
            Assert.InRange(OffRoot(orbit, join, Split, root), 0.0, 0.01);
            Assert.InRange(OffRoot(orbit, join, Split + period, root), 0.0, 0.01);
        }

        /// <summary>No ship is that long: the jump is the recording's.</summary>
        [Fact]
        public void NearAPlanet_AGapLongerThanAShip_IsLeftAlone()
        {
            OrbitSegment orbit = LowOrbit(Split, Split + 1000.0);
            Assert.True(Build(orbit, Flight(RootPoints(orbit, Split - 20.0, Split, new Vector3d(0.0, 45.0, 0.0)), Rails(orbit))).Active);
            OrbitPointJoin join = Build(orbit, Flight(RootPoints(orbit, Split - 20.0, Split, new Vector3d(0.0, 60.0, 0.0)), Rails(orbit)));
            Assert.False(join.Active);
            Assert.StartsWith("refused:60.0", join.StartNote);
        }

        /// <summary>In a Re-Fly the recorded points are drawn moved onto the stored orbit, so the orbit stays; far out
        /// it is joined as ever.</summary>
        [Fact]
        public void PointsMovedOntoTheOrbit_KeepTheStoredOrbitNearAPlanet()
        {
            OrbitSegment low = LowOrbit(Split, Split + 1000.0), far = SunOrbit(Split, Split + 9000.0);
            Recording near = Flight(RootPoints(low, Split - 20.0, Split, new Vector3d(0.0, 11.0, 0.0)), Rails(low));
            Assert.True(OrbitPointJoin.TryBuild(low, new OrbitJoinRequest { Rec = near, PointsMoved = true }, Bodies, out OrbitPointJoin join));
            Assert.False(join.Active);
            Recording sun = Flight(Points(far, Split - 20.0, Split, FirstSession), Rails(far));
            Assert.True(OrbitPointJoin.TryBuild(far, new OrbitJoinRequest { Rec = sun, PointsMoved = true }, Bodies, out join));
            Assert.True(join.HasStart, join.StartNote);
        }

        /// <summary>A ship recorded beside a station that is on rails is placed from the station's root part, where its
        /// ghost is drawn: its offset was measured from there.</summary>
        [Fact]
        public void AnAnchorOnRails_TakesTheJoinItsGhostIsDrawnWith()
        {
            OrbitSegment orbit = LowOrbit(Split, Split + 1000.0);
            var root = new Vector3d(0.4, 11.2, 0.1);
            Recording station = Flight(RootPoints(orbit, Split - 20.0, Split, root), Rails(orbit));
            OrbitPointJoin join = AnchorOrbitJoins.Of(station, orbit, false, Bodies);
            Assert.InRange(OffRoot(orbit, join, Split + 500.0, root), 0.0, 0.01);
            // In a Re-Fly that moves the station's points its ghost stays on the stored orbit, and so does the anchor.
            Assert.False(AnchorOrbitJoins.Of(station, orbit, true, Bodies).Active);
            Assert.True(AnchorOrbitJoins.Of(station, orbit, false, Bodies).Active);
            // Still being flown: the points after the coast are read when they are there.
            var turned = new Vector3d(0.0, -5.0, 0.0);
            station.TrackSections.Add(RootPoints(orbit, orbit.endUT, orbit.endUT + 20.0, turned));
            Assert.InRange(OffRoot(orbit, AnchorOrbitJoins.Of(station, orbit, false, Bodies), orbit.endUT, turned), 0.0, 0.01);
            Assert.False(AnchorOrbitJoins.Of(null, orbit, false, Bodies).Active);
            Assert.False(AnchorOrbitJoins.Of(Flight(Rails(orbit)), orbit, false, name => null).Active);
        }

        /// <summary>The committed station flights, every coast round Kerbin that touches recorded points: the ship steps
        /// metres there on the stored orbit, and not at all as it is drawn.</summary>
        [Fact]
        public void TheCoastsOfTheStationFlights_MeetTheirPoints()
        {
            ParsekLog.SuppressLogging = true;
            var stored = new List<double>();
            foreach (string flight in new[] { "bdock-recorded", "station-direct-recorded", "station-stay-recorded" })
                foreach (string file in FixtureCorpus.DistinctByContent(Directory.GetFiles(
                    Path.Combine(FixtureCorpus.HarnessSavesRoot(), flight), "*.prec", SearchOption.AllDirectories)))
                    CollectSteps(file, stored);
            Assert.InRange(stored.Count, 10, int.MaxValue);
            Assert.InRange(stored.Max(), 1.0, OrbitPointJoin.ShipReachMeters);
        }

        private static void CollectSteps(string file, List<double> stored)
        {
            var rec = new Recording();
            if (!RecordingSidecarStore.TryProbeTrajectorySidecar(file, out TrajectorySidecarProbe probe) || !probe.Supported)
                return;
            RecordingSidecarStore.DeserializeTrajectorySidecar(file, probe, rec);
            for (int i = 0; i < rec.TrackSections.Count; i++)
            {
                TrackSection coast = rec.TrackSections[i];
                if (coast.referenceFrame != ReferenceFrame.OrbitalCheckpoint || coast.checkpoints == null) continue;
                for (int side = 0; side < 2 && coast.checkpoints.Count > 0; side++)
                {
                    int next = side == 0 ? i - 1 : i + 1;
                    if (next < 0 || next >= rec.TrackSections.Count) continue;
                    TrackSection beside = rec.TrackSections[next];
                    List<TrajectoryPoint> frames = beside.referenceFrame == ReferenceFrame.Relative ? beside.bodyFixedFrames
                        : beside.referenceFrame == ReferenceFrame.Absolute ? beside.frames : null;
                    OrbitSegment orbit = coast.checkpoints[side == 0 ? 0 : coast.checkpoints.Count - 1];
                    if (frames == null || frames.Count == 0 || orbit.bodyName != "Kerbin") continue;
                    TrajectoryPoint point = frames[side == 0 ? frames.Count - 1 : 0];
                    if (point.bodyName != "Kerbin" || Math.Abs(point.ut - (side == 0 ? orbit.startUT : orbit.endUT)) > 1e-3) continue;
                    OrbitPointJoin join = Build(orbit, rec);
                    string where = Path.GetFileName(file) + " section " + i + ": " + join.StartNote + " " + join.EndNote;
                    Assert.True(side == 0 ? join.HasStart : join.HasEnd, where);
                    double drawn = (Drawn(orbit, join, point.ut) - Place(point)).magnitude;
                    Assert.True(drawn < 0.01, where);
                    stored.Add((Drawn(orbit, default(OrbitPointJoin), point.ut) - Place(point)).magnitude);
                }
            }
        }

        [Fact]
        public void PointsThatAreNotOfThisCoast_AreLeftAlone()
        {
            OrbitSegment orbit = SunOrbit(Split, Split + 9000.0);
            // Four times the largest angle ever seen, and more.
            Assert.False(Build(orbit, Flight(Points(orbit, Split - 20.0, Split, 2e-7), Rails(orbit))).Active);
            Assert.StartsWith("refused:", Build(orbit, Flight(Points(orbit, Split - 20.0, Split, 2e-7), Rails(orbit))).StartNote);
            Assert.False(Build(orbit, Flight(Points(orbit, Split - 40.0, Split - 20.0, FirstSession), Rails(orbit))).Active);
            Assert.False(Build(orbit, Flight(Points(LowOrbit(0, 0), Split - 20.0, Split, 0.0), Rails(orbit))).Active);
            Assert.False(Build(orbit, new Recording()).Active);
            OrbitSegment unknown = orbit;
            unknown.bodyName = "Nowhere";
            Assert.False(OrbitPointJoin.TryBuild(unknown, new OrbitJoinRequest { Rec = Flight(Rails(orbit)) }, Bodies, out _));
        }

        /// <summary>The next loop of the same flight: the stage is drawn on by an orbit the loop adds behind its end.</summary>
        [Fact]
        public void AnOrbitALoopAddsBehindTheEnd_IsJoinedToo()
        {
            OrbitSegment orbit = SunOrbit(Split - 10000.0, Split - 30.0);
            Recording rec = Flight(Points(orbit, Split, Split + 10.0, FirstSession));
            OrbitSegment tail = orbit;
            tail.startUT = Split + 10.0;
            tail.endUT = Split + 5000.0;
            tail.isPredicted = true;
            rec.Tail = new DrawnTail(rec, tail.startUT, tail.endUT, new[] { tail });
            OrbitPointJoin join = Build(tail, rec);
            Assert.True(join.HasStart, join.StartNote);
            Assert.InRange((Drawn(tail, join, Split + 10.0) - Place(rec.TrackSections[0].frames[10])).magnitude, 0.0, 0.01);
        }

        /// <summary>Todo REPLAY-TAIL-IN-TWO-PIECES-STEPS: the predicted way of a falling stage is stored as two orbits, the
        /// second from the edge of the air. Both are drawn at the root part, and so is an orbit a loop adds behind them.</summary>
        [Fact]
        public void APredictedWayInTwoOrbits_IsMovedAsOne()
        {
            OrbitSegment first = LowOrbit(Split, Split + 160.0), second = LowOrbit(Split + 160.0, Split + 400.0);
            first.isPredicted = second.isPredicted = true;
            var root = new Vector3d(0.4, 11.2, 0.1);
            Recording rec = Flight(RootPoints(first, Split - 20.0, Split, root));
            rec.OrbitSegments = new List<OrbitSegment> { first, second };
            rec.ExplicitEndUT = second.endUT;
            foreach (double ut in new[] { second.startUT, second.endUT })
                Assert.InRange(OffRoot(second, Build(second, rec), ut, root), 0.0, 0.01);
            Vector3d step = Drawn(second, Build(second, rec), second.startUT) - Drawn(first, Build(first, rec), first.endUT);
            Assert.InRange(step.magnitude, 0.0, 0.01);

            OrbitSegment tail = LowOrbit(second.endUT, second.endUT + 500.0);
            tail.isPredicted = true;
            Assert.InRange(OffRoot(tail, Build(tail, rec, pastEnd: true), tail.startUT, root), 0.0, 0.01);
            rec.Tail = new DrawnTail(rec, tail.startUT, tail.endUT, new[] { tail });
            Assert.InRange(OffRoot(tail, Build(tail, rec), tail.startUT, root), 0.0, 0.01);
        }

        /// <summary>A predicted orbit that does not touch the next one, or goes round another body, is another way.</summary>
        [Theory]
        [InlineData(10.0, "Kerbin")]
        [InlineData(0.0, "Sun")]
        public void APredictedOrbitThatIsNotOfThisWay_JoinsNothing(double gap, string body)
        {
            OrbitSegment first = LowOrbit(Split, Split + 160.0 - gap), second = LowOrbit(Split + 160.0, Split + 400.0);
            first.isPredicted = second.isPredicted = true;
            first.bodyName = body;
            Recording rec = Flight(RootPoints(LowOrbit(Split, Split + 160.0), Split - 20.0, Split, new Vector3d(0.4, 11.2, 0.1)));
            rec.OrbitSegments = new List<OrbitSegment> { first, second };
            Assert.False(Build(second, rec).Active);
        }

        /// <summary>The recording that showed it: 11.75 m on its first predicted orbit, and none on the second.</summary>
        [Fact]
        public void TheStageThatShowedTheTwoPieces_HasNoStepBetweenThem()
        {
            const string id = "a76c38394cbd4f7b9053d656fc80d134";
            RecordingTree tree = FixtureCorpus.HarnessScenarioNode("refly-autopilot-recorded").GetNodes("RECORDING_TREE")
                .Select(RecordingTree.Load).First(t => t.Recordings.ContainsKey(id));
            Recording rec = tree.Recordings[id];
            Assert.True(RecordingSidecarStore.LoadTrajectorySidecarForTesting(Path.Combine(FixtureCorpus.HarnessSavesRoot(),
                "refly-autopilot-recorded", "Parsek", "Recordings", id + ".prec"), rec));
            List<OrbitSegment> way = rec.OrbitSegments.Where(s => s.isPredicted).ToList();
            Assert.Equal(2, way.Count);
            Vector3d before = Build(way[0], rec).OffsetAt(way[0].endUT), after = Build(way[1], rec).OffsetAt(way[1].startUT);
            Assert.InRange(before.magnitude, 11.0, 12.5);
            Assert.InRange((after - before).magnitude, 0.0, 0.01);
        }

        // ------------------------------------------------------------------ another player's flight (todo MP-RIVAL-ORBIT-JOIN)

        private static RivalFlight Rival(Recording rec, OrbitSegment? left = null)
        {
            RivalFlightHeader header = RivalFlightFlattenTests.HeaderOf(rec);
            if (left.HasValue)
            {
                OrbitSegment on = left.Value;
                header.TerminalStateValue = TerminalState.Orbiting;
                header.LeftoverUntilUT = on.endUT;
                header.TerminalOrbitBody = on.bodyName;
                header.TerminalOrbitSemiMajorAxis = on.semiMajorAxis;
                header.TerminalOrbitEccentricity = on.eccentricity;
                header.TerminalOrbitInclination = on.inclination;
                header.TerminalOrbitLAN = on.longitudeOfAscendingNode;
                header.TerminalOrbitArgumentOfPeriapsis = on.argumentOfPeriapsis;
                header.TerminalOrbitMeanAnomalyAtEpoch = on.meanAnomalyAtEpoch;
                header.TerminalOrbitEpoch = on.epoch;
            }
            var flight = new RivalFlight(header);
            Assert.True(flight.AttachPayload(new RivalFlightPayload
            {
                Points = rec.TrackSections.Where(s => s.frames != null).SelectMany(s => s.frames).ToList(), TrackSections = rec.TrackSections.ToList(),
                OrbitSegments = rec.TrackSections.SelectMany(s => s.checkpoints ?? new List<OrbitSegment>()).ToList(),
            }, Bodies, out string reason), reason);
            return flight;
        }

        private static OrbitPointJoin Build(OrbitSegment orbit, RivalFlight flight)
        {
            Assert.True(OrbitPointJoin.TryBuild(orbit, new OrbitJoinRequest { Rec = flight }, Bodies, out OrbitPointJoin join));
            return join;
        }

        [Fact]
        public void ARivalsCoast_IsJoinedAsTheOwnOne_AndSoIsTheSameFlightAtAnotherDate()
        {
            OrbitSegment orbit = SunOrbit(Split, Split + 280000.0);
            Recording rec = Flight(Points(orbit, Split - 20.0, Split, FirstSession), Rails(orbit),
                Points(orbit, orbit.endUT, orbit.endUT + 20.0, SecondSession));
            OrbitPointJoin own = Build(orbit, rec);
            RivalFlight flight = Rival(rec);
            OrbitPointJoin his = Build(flight.OrbitSegments.Single(), flight);
            Assert.True(his.HasStart && his.HasEnd);
            Assert.InRange(his.StartOffset.magnitude, 250.0, 2000.0);
            // By distance: stock's Vector3d.Equals says false for every other Vector3d, and Assert.Equal asks it.
            Assert.InRange((his.StartOffset - own.StartOffset).magnitude, 0.0, 1e-3);
            Assert.InRange((his.EndOffset - own.EndOffset).magnitude, 0.0, 1e-3);

            // Whole turns of the Sun later the ground is under the same stars.
            RivalFlight again = flight.MovedCopy(new RivalMove { Seconds = 10 * Sun.RotationPeriod, ShownFromUT = double.NegativeInfinity, ShownUntilUT = double.PositiveInfinity }, Bodies);
            OrbitPointJoin later = Build(again.OrbitSegments.Single(), again);
            Assert.InRange((later.StartOffset - own.StartOffset).magnitude, 0.0, 1.0);
            Assert.InRange((later.EndOffset - own.EndOffset).magnitude, 0.0, 1.0);
        }

        /// <summary>What a rival left stays where its last sample was, as an own ship past its end does.</summary>
        [Fact]
        public void WhatARivalLeftOnAnOrbit_StaysAtItsLastPoint()
        {
            OrbitSegment orbit = SunOrbit(Split, Split + 90000.0);
            Recording rec = Flight(Points(orbit, Split - 20.0, Split, FirstSession));
            RivalFlight flight = Rival(rec, orbit);
            OrbitSegment left = flight.OrbitSegments.Single();
            Assert.Equal(orbit.endUT, left.endUT);
            OrbitPointJoin join = Build(left, flight);
            Assert.InRange((Drawn(left, join, Split) - Place(rec.TrackSections[0].frames[10])).magnitude, 0.0, 0.01);
            Assert.InRange((Build(orbit, rec, pastEnd: true).StartOffset - join.StartOffset).magnitude, 0.0, 1e-3);
            Assert.True(join.HasStart && !join.HasEnd, join.StartNote + " / " + join.EndNote);
            Assert.InRange((join.OffsetAt(orbit.endUT) - join.StartOffset).magnitude, 0.0, 1e-6);
        }

        /// <summary>Past the end the limit is wider, where the last point is near: only for what was left, not for an orbit that was flown.</summary>
        [Fact]
        public void OnlyWhatWasLeft_IsPastTheEndOfARivalsFlight()
        {
            OrbitSegment flown = LowOrbit(Split, Split + 600.0), left = LowOrbit(Split + 620.0, Split + 9000.0);
            var far = new Vector3d(300.0, 0.0, 0.0);
            RivalFlight flight = Rival(Flight(Points(flown, Split - 20.0, Split, 0.0, far), Rails(flown), Points(flown, Split + 600.0, Split + 620.0, 0.0, far)), left);
            Assert.Equal(2, flight.OrbitSegments.Count);
            IOrbitsJoinPoints joins = flight;
            Assert.Equal(Split + 620.0, joins.LastFlownUT);
            Assert.False(joins.IsPastItsEnd(flight.OrbitSegments[0]));
            Assert.True(joins.IsPastItsEnd(flight.OrbitSegments[1]));
            Assert.False(Build(flight.OrbitSegments[0], flight).Active);
            Assert.InRange(Build(flight.OrbitSegments[1], flight).StartOffset.magnitude, 299.0, 301.0);
        }

        /// <summary>Every reader of the place of a ghost on its orbit takes the join, or the camera, the distance and
        /// the late re-place would each show the ship somewhere else.</summary>
        [Fact]
        public void EveryReaderOfAnOrbitPlaceTakesTheJoin()
        {
            string dir = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek", "Controllers"));
            string Read(string name) => SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(dir, name)).Replace("\r\n", "\n"));
            int Count(string text, string of) => text.Split(new[] { of }, StringSplitOptions.None).Length - 1;
            // The one placement, the place query, the tail query and the segment query; the framed checkpoint.
            Assert.Equal(4, Count(Read("ParsekFlightGhostPositioner.Orbit.cs"), "OrbitJoinOffset(\n") + Count(Read("ParsekFlightGhostPositioner.Orbit.cs"), "OrbitJoinOffset(OrbitJoinOf(traj)")
                + Count(Read("ParsekFlightGhostPositioner.Orbit.cs"), "OrbitJoinOffset(new OrbitJoinRequest"));
            Assert.Equal(1, Count(Read("ParsekFlightGhostPositioner.Checkpoint.cs"), "OrbitJoinOffset(OrbitJoinOf(traj)"));
            // A rival's flight is no Recording: cast to one, it would silently get no join.
            Assert.Equal(2, Count(Read("ParsekFlightGhostPositioner.Orbit.cs"), "new OrbitJoinRequest {"));
            Assert.Equal(2, Count(Read("ParsekFlightGhostPositioner.Orbit.cs"), "raj as IOrbitsJoinPoints, PastEnd = true, Next = next }"));
            Assert.Contains("=> new OrbitJoinRequest { Rec = traj as IOrbitsJoinPoints };", Read("ParsekFlightGhostPositioner.OrbitJoin.cs"));
            Assert.Contains("rawOrbitPos + e.orbitJoinOffset + orbitContinuityOffset", Read("ParsekFlightPlaybackHost.cs"));
            Assert.Contains("Positioner.PastEndJoinOffset(rec, segment, orbit, body, pos, evalUT)", Read("FarWatchController.Gaps.cs"));
            Assert.Contains("request.PointsMoved = anchorCount > 0 && Rendering.RenderSessionState.HasAnchors(request.Rec.RecordingId)",
                Read("ParsekFlightGhostPositioner.OrbitJoin.cs"));
            // An anchor on rails: flight draws it where its ghost is, the recorders measure from its root part.
            Assert.Contains("orbitalCheckpointPoseResolver: TryResolveDrawnCheckpointAnchorPose,", Read("ParsekFlight.TimelinePlayback.cs"));
            foreach (string recorder in new[] { "FlightRecorder.RelativeAnchors.cs", "BackgroundRecorder.RelativeAnchors.cs" })
                Assert.Contains("orbitalCheckpointPoseResolver: ParsekFlight.TryResolveRootCheckpointAnchorPose)", Read("../Recording/" + recorder));
        }
    }
}
