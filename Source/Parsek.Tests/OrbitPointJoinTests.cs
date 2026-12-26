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
            BodyName = "Kerbin", Radius = 600000.0, GravParameter = 3.5316e12, RotationPeriod = 21549.425,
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

        [Fact]
        public void NearAPlanet_ARecordedCoastIsDrawnAsStored_AndAnEndedShipIsJoined()
        {
            OrbitSegment orbit = LowOrbit(Split, Split + 1000.0);
            var aside = new Vector3d(3.0, -2.0, 1.0);
            Recording rec = Flight(Points(orbit, Split - 20.0, Split, 0.0, aside), Rails(orbit));
            Assert.False(Build(orbit, rec).Active);
            Recording ended = Flight(Points(orbit, Split - 20.0, Split, 0.0, aside));
            OrbitPointJoin join = Build(orbit, ended, pastEnd: true);
            Assert.True(join.HasStart, join.StartNote);
            // Once round the planet it is still as far aside, not thousands of metres along.
            double period = 2.0 * Math.PI * Math.Sqrt(Math.Pow(orbit.semiMajorAxis, 3.0) / Kerbin.GravParameter);
            State(orbit, Split + period, out Vector3d stored, out _);
            Assert.InRange((Drawn(orbit, join, Split + period) - stored).magnitude, 3.7, 3.8);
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
            Assert.Contains("rawOrbitPos + e.orbitJoinOffset + orbitContinuityOffset", Read("ParsekFlightPlaybackHost.cs"));
            Assert.Contains("Positioner.PastEndJoinOffset(rec, segment, orbit, body, pos, evalUT)", Read("FarWatchController.Gaps.cs"));
        }
    }
}
