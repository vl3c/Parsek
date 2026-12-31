using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using Xunit;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo HULL-ASIDE-IN-MID-COAST: a ghost turns about its ship's centre of mass, which stays on the recorded orbit
    /// all through a coast, and stands where the ship's root part was recorded at both ends. The ships here fly their
    /// centre of mass round Kerbin and are sampled at their root part, turned any way.
    /// </summary>
    public class GhostMassCentreTests
    {
        private const double Start = 150000000.0, Coast = 9000.0;

        private static readonly BodyRotation Kerbin = new BodyRotation
        {
            BodyName = "Kerbin", Radius = 600000.0, GravParameter = 3.5316e12, RotationPeriod = 21549.425183089825,
            InitialRotationDeg = 90.0, Rotates = true,
        };

        private static readonly BodyRotation Sun = new BodyRotation
        {
            BodyName = "Sun", Radius = 261600000.0, GravParameter = 1.1723327948324908e18, RotationPeriod = 432000.0,
            Rotates = true,
        };

        // A quarter more than one lap in 9,000 s would need a high orbit: this one goes round 4.8 times.
        private static readonly OrbitSegment Low = new OrbitSegment
        {
            bodyName = "Kerbin", startUT = Start, endUT = Start + Coast, epoch = Start, meanAnomalyAtEpoch = 1.0,
            semiMajorAxis = 700000.0, eccentricity = 0.01, inclination = 35.0, longitudeOfAscendingNode = 20.0,
            argumentOfPeriapsis = 30.0,
        };

        private static readonly Quaternion Upright = TrajectoryMath.PureAngleAxis(25f, new Vector3(1f, 0f, 0f));
        private static readonly Quaternion Turned = TrajectoryMath.PureAngleAxis(160f, new Vector3(0.6f, 0f, 0.8f));
        private static readonly Vector3 Centre = new Vector3(0.3f, -10.9f, 0.2f);

        private static UnrecordedCoastBridge.BridgeBody? Bodies(string name) => new UnrecordedCoastBridge.BridgeBody
        {
            Rotation = name == "Sun" ? Sun : Kerbin,
        };

        private static void State(OrbitSegment orbit, double ut, out Vector3d position, out Vector3d velocity)
        {
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(orbit,
                Bodies(orbit.bodyName).Value.Rotation.GravParameter, out BallisticExtrapolator.TwoBodyOrbit conic));
            conic.GetStateAtUT(ut, out position, out velocity);
        }

        // The root part of a ship turned so (as recorded: from its own axes to the ground's), its centre of mass on the orbit.
        private static TrajectoryPoint Root(OrbitSegment orbit, double ut, Quaternion turned, Vector3 centre)
        {
            BodyRotation body = Bodies(orbit.bodyName).Value.Rotation;
            State(orbit, ut, out Vector3d mass, out _);
            Assert.True(TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(mass, body, ut,
                out double lat, out double lon, out double alt));
            Vector3d root = UnrecordedCoastBridge.SurfaceYup(lat, lon, alt, body.Radius)
                - (Vector3d)TrajectoryMath.PureRotateVector(turned, centre);
            return new TrajectoryPoint
            {
                ut = ut, bodyName = orbit.bodyName, rotation = turned,
                latitude = Math.Asin(root.y / root.magnitude) * 180.0 / Math.PI,
                longitude = Math.Atan2(root.z, root.x) * 180.0 / Math.PI, altitude = root.magnitude - body.Radius,
            };
        }

        private static Vector3d Place(TrajectoryPoint point)
        {
            BodyRotation body = Bodies(point.bodyName).Value.Rotation;
            Assert.True(UnrecordedCoastBridge.TryLiftPosition(point, body,
                (lat, lon, alt) => UnrecordedCoastBridge.SurfaceYup(lat, lon, alt, body.Radius), out Vector3d place));
            return place;
        }

        private static TrackSection Points(params TrajectoryPoint[] points) => new TrackSection
        {
            startUT = points[0].ut, endUT = points[points.Length - 1].ut, environment = SegmentEnvironment.ExoBallistic,
            referenceFrame = ReferenceFrame.Absolute, frames = points.ToList(), checkpoints = new List<OrbitSegment>(),
        };

        private static TrackSection Rails(OrbitSegment orbit) => new TrackSection
        {
            startUT = orbit.startUT, endUT = orbit.endUT, environment = SegmentEnvironment.ExoBallistic,
            referenceFrame = ReferenceFrame.OrbitalCheckpoint, checkpoints = new List<OrbitSegment> { orbit },
            frames = new List<TrajectoryPoint>(),
        };

        private static OrbitPointJoin Build(OrbitSegment orbit, TrajectoryPoint? before, TrajectoryPoint? after,
            bool pointsMoved = false)
        {
            var rec = new Recording { RecordingId = "r", VesselName = "Station", TrackSections = new List<TrackSection>() };
            if (before.HasValue) rec.TrackSections.Add(Points(before.Value));
            rec.TrackSections.Add(Rails(orbit));
            if (after.HasValue) rec.TrackSections.Add(Points(after.Value));
            rec.ExplicitStartUT = rec.TrackSections[0].startUT;
            rec.ExplicitEndUT = rec.TrackSections[rec.TrackSections.Count - 1].endUT;
            Assert.True(OrbitPointJoin.TryBuild(orbit, new OrbitJoinRequest { Rec = rec, PointsMoved = pointsMoved },
                Bodies, out OrbitPointJoin join));
            return join;
        }

        // Where the join puts the centre of mass, less where the orbit has it.
        private static Vector3d OffTheOrbit(OrbitSegment orbit, OrbitPointJoin join, double ut, out Vector3d centre)
        {
            State(orbit, ut, out Vector3d position, out Vector3d velocity);
            Assert.True(join.TryMassCentre(ut, out centre, out Vector3d arm));
            return OrbitPointJoin.ToFrame(join.OffsetAt(ut) + arm, position, velocity);
        }

        /// <summary>The report: a station about 11 m from its root part to its centre of mass, turned one way at the start
        /// of the coast and another at its end. Its hull was drawn up to twice that beside the orbit in between.</summary>
        [Fact]
        public void TheCentreOfMass_StaysOnTheOrbitAllThroughACoast()
        {
            OrbitPointJoin join = Build(Low, Root(Low, Start, Upright, Centre), Root(Low, Start + Coast, Turned, Centre));
            Assert.True(join.HasStart && join.HasEnd, join.StartNote + " " + join.EndNote);
            for (double t = 0.0; t <= Coast; t += Coast / 16.0)
            {
                Assert.InRange(OffTheOrbit(Low, join, Start + t, out Vector3d centre).magnitude, 0.0, 0.01);
                Assert.InRange((centre - (Vector3d)Centre).magnitude, 0.0, 0.01);
            }
        }

        /// <summary>Drawn turned as recorded, the root part is where it was recorded: the arm is the way the ship had there
        /// from its root part to its centre of mass.</summary>
        [Fact]
        public void AtBothEnds_TheShipStandsWhereItWasRecorded()
        {
            TrajectoryPoint before = Root(Low, Start, Upright, Centre), after = Root(Low, Start + Coast, Turned, Centre);
            OrbitPointJoin join = Build(Low, before, after);
            foreach (TrajectoryPoint point in new[] { before, after })
            {
                State(Low, point.ut, out Vector3d mass, out Vector3d velocity);
                Assert.True(join.TryMassCentre(point.ut, out _, out Vector3d arm));
                Assert.InRange((mass - OrbitPointJoin.ToFrame(arm, mass, velocity) - Place(point)).magnitude, 0.0, 0.01);
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void OneEndTellsItForTheWholeCoast(bool before)
        {
            OrbitPointJoin join = before
                ? Build(Low, Root(Low, Start, Upright, Centre), null)
                : Build(Low, null, Root(Low, Start + Coast, Turned, Centre));
            Assert.InRange(OffTheOrbit(Low, join, Start + 0.4 * Coast, out Vector3d centre).magnitude, 0.0, 0.01);
            Assert.InRange((centre - (Vector3d)Centre).magnitude, 0.0, 0.01);
        }

        /// <summary>One of the two points is not where this orbit passes, so it is not the ship's shape that differs. The
        /// smaller one is taken, and past the end of a recording always the ship's own.</summary>
        [Fact]
        public void TwoEndsThatDoNotAgree_TakeOne()
        {
            Vector3 near = new Vector3(0f, 3f, 0f), far = new Vector3(0f, 14f, 0f);
            OrbitPointJoin join = Build(Low, Root(Low, Start, Upright, far), Root(Low, Start + Coast, Turned, near));
            Assert.True(join.TryMassCentre(Start + 0.5 * Coast, out Vector3d centre, out _));
            Assert.InRange((centre - (Vector3d)near).magnitude, 0.0, 0.01);
            join.PastEnd = true;
            Assert.True(join.TryMassCentre(Start + 0.5 * Coast, out centre, out _));
            Assert.InRange((centre - (Vector3d)far).magnitude, 0.0, 0.01);
            // A little fuel used or a docked pod is the same ship: the one goes over into the other.
            join = Build(Low, Root(Low, Start, Upright, near), Root(Low, Start + Coast, Turned, new Vector3(0f, 5f, 0f)));
            Assert.True(join.TryMassCentre(Start + 0.5 * Coast, out centre, out _));
            Assert.InRange((centre - new Vector3d(0.0, 4.0, 0.0)).magnitude, 0.0, 0.01);
        }

        /// <summary>A Re-Fly draws the points moved onto the orbit, root part and all. The ship's shape is known as ever,
        /// so it turns about its centre of mass, and still meets its points as they are drawn.</summary>
        [Fact]
        public void PointsMovedOntoTheOrbit_StillTellTheShape()
        {
            OrbitPointJoin join = Build(Low, Root(Low, Start, Upright, Centre), null, pointsMoved: true);
            Assert.False(join.Active);
            Assert.True(join.TryMassCentre(Start, out Vector3d centre, out Vector3d arm));
            Assert.InRange((centre - (Vector3d)Centre).magnitude, 0.0, 0.01);
            Assert.InRange(arm.magnitude, Centre.magnitude - 0.01, Centre.magnitude + 0.01);
        }

        [Fact]
        public void PointsThatDoNotTellTheShape_ChangeNothing()
        {
            // No attitude recorded.
            TrajectoryPoint bare = Root(Low, Start, Upright, Centre);
            bare.rotation = default(Quaternion);
            OrbitPointJoin join = Build(Low, bare, null);
            Assert.True(join.HasStart, join.StartNote);
            Assert.False(join.TryMassCentre(Start, out _, out _));
            // Longer than any ship: refused as a join too.
            join = Build(Low, Root(Low, Start, Upright, new Vector3(0f, 60f, 0f)), null);
            Assert.False(join.Active);
            Assert.False(join.TryMassCentre(Start, out _, out _));
            // Round the Sun the points lie a small angle beside the orbit, which is hundreds of metres there.
            OrbitSegment sun = Low;
            sun.bodyName = "Sun";
            sun.semiMajorAxis = 1.36e10;
            join = Build(sun, Root(sun, Start, Upright, Centre), null);
            Assert.True(join.HasStart, join.StartNote);
            Assert.False(join.TryMassCentre(Start, out _, out _));
            Assert.False(default(OrbitPointJoin).TryMassCentre(Start, out _, out _));
        }

        /// <summary>The committed station flights: the two ends of a coast tell one and the same ship.</summary>
        [Fact]
        public void TheCoastsOfTheStationFlights_TellOneShapeAtBothEnds()
        {
            ParsekLog.SuppressLogging = true;
            var apart = new List<double>();
            var size = new List<double>();
            foreach (string flight in new[] { "bdock-recorded", "station-direct-recorded", "station-stay-recorded" })
                foreach (string file in FixtureCorpus.DistinctByContent(Directory.GetFiles(
                    Path.Combine(FixtureCorpus.HarnessSavesRoot(), flight), "*.prec", SearchOption.AllDirectories)))
                {
                    var rec = new Recording();
                    if (!RecordingSidecarStore.TryProbeTrajectorySidecar(file, out TrajectorySidecarProbe probe) || !probe.Supported)
                        continue;
                    RecordingSidecarStore.DeserializeTrajectorySidecar(file, probe, rec);
                    foreach (OrbitSegment orbit in rec.TrackSections.Where(s => s.referenceFrame == ReferenceFrame.OrbitalCheckpoint
                        && s.checkpoints != null).SelectMany(s => s.checkpoints).Where(o => o.bodyName == "Kerbin"))
                    {
                        Assert.True(OrbitPointJoin.TryBuild(orbit, new OrbitJoinRequest { Rec = rec }, Bodies, out OrbitPointJoin join));
                        if (!join.StartTurn.Known || !join.EndTurn.Known) continue;
                        apart.Add((join.StartTurn.Centre - join.EndTurn.Centre).magnitude);
                        size.Add(join.StartTurn.Centre.magnitude);
                    }
                }
            Assert.InRange(apart.Count, 5, int.MaxValue);
            Assert.InRange(size.Max(), 1.0, OrbitPointJoin.ShipReachMeters);
            apart.Sort();
            Assert.InRange(apart[apart.Count / 2], 0.0, 0.1);
            Assert.InRange(apart.Last(), 0.0, OrbitPointJoin.MassCentreAgreesMeters);
        }

        [Fact]
        public void Shift_KeepsTheCentreWhereThePlacementHasIt()
        {
            Assert.Equal(Vector3.zero, GhostMassCentre.Shift(Vector3.zero, null, Upright, Turned));
            Assert.Equal(Vector3.zero, GhostMassCentre.Shift(Centre, null, Turned, Turned));
            // Placed turned one way, shown another: the centre stays.
            Vector3 shift = GhostMassCentre.Shift(Centre, null, Upright, Turned);
            Vector3 stays = TrajectoryMath.PureRotateVector(Upright, Centre) - TrajectoryMath.PureRotateVector(Turned, Centre);
            Assert.InRange((shift - stays).magnitude, 0f, 1e-4f);
            // An orbit placement says where the centre is, whichever way it had the ship turned.
            var arm = new Vector3(4f, -2f, 9f);
            shift = GhostMassCentre.Shift(Centre, arm, Turned, Turned);
            Assert.InRange((shift + TrajectoryMath.PureRotateVector(Turned, Centre) - arm).magnitude, 0f, 1e-4f);
            Assert.Equal(Vector3.zero, GhostMassCentre.Shift(Centre, new Vector3(float.NaN, 0f, 0f), Turned, Turned));
        }

        /// <summary>The late re-place and the placement add the same shift, else the ship twitches between the two.</summary>
        [Fact]
        public void EveryWriterOfAGhostOnAnOrbitTurnsItAboutItsCentre()
        {
            string Code(string name) => SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek", "Controllers", name))));
            foreach (string placement in new[] { "ParsekFlightGhostPositioner.Orbit.cs", "ParsekFlightGhostPositioner.Checkpoint.cs" })
            {
                Assert.Contains("TryOrbitMassCentre(", Code(placement));
                Assert.Contains("placedMassShift = massShift,", Code(placement));
            }
            Assert.Contains("targetPosition + entry.seamCarryOffset + massShift", Code("ParsekFlightPlaybackHost.cs"));
            Assert.Contains("ghost.transform.position = drawnPos + massShift", Code("ParsekFlightGhostPositioner.StationApproach.cs"));
            Assert.Contains("recorded += PlacedMassShift(state.ghost)", Code("ParsekFlightGhostPositioner.Circling.cs"));
            // The motion a carried ghost goes on with is read from two placements: the shift is no motion.
            string carry = Code("../Ghost/GhostPlaybackEngine.SeamCarry.cs");
            Assert.Contains("return ReadUnturnedPosition(state);", carry);
            Assert.Contains("SeamCarry.Offset(before, ReadUnturnedPosition(state),", carry);
        }
    }
}
