using System;
using System.Collections.Generic;
using UnityEngine;
using Xunit;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;

namespace Parsek.Tests
{
    /// <summary>The way in to a station for a recording that has none beside the ship (<see cref="StationApproachGuide"/>).</summary>
    [Collection("Sequential")]
    public class StationApproachGuideTests
    {
        private const double Mu = 3.5316e12, DockUT = 5000.0, WindowStart = 1000.0;

        private static BodyRotation? Bodies(string name) => name != "Kerbin" ? (BodyRotation?)null : new BodyRotation
        {
            BodyName = "Kerbin", Radius = 6e5, GravParameter = Mu, RotationPeriod = 21549.425, InitialRotationDeg = 90.0, Rotates = true,
        };

        private static OrbitSegment Orbit(double sma, double tilt, double stretch, double mean) => new OrbitSegment
        {
            bodyName = "Kerbin", semiMajorAxis = sma, eccentricity = stretch, inclination = tilt,
            longitudeOfAscendingNode = 40.0, argumentOfPeriapsis = 70.0, meanAnomalyAtEpoch = mean, epoch = DockUT,
            startUT = WindowStart, endUT = DockUT,
        };

        private static BallisticExtrapolator.TwoBodyOrbit Path(OrbitSegment orbit)
        {
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(orbit, Mu, out var path));
            return path;
        }

        // A ship that coasts up to the station on an orbit of its own and meets it at the dock.
        private static Recording Ship(OrbitSegment orbit, string body = "Kerbin")
        {
            orbit.bodyName = body;
            return new Recording
            {
                RecordingId = "ship",
                TrackSections = new List<TrackSection>
                {
                    new TrackSection
                    {
                        referenceFrame = ReferenceFrame.OrbitalCheckpoint, startUT = WindowStart, endUT = DockUT,
                        checkpoints = new List<OrbitSegment> { orbit },
                    },
                },
            };
        }

        private static LoopStationApproachPlan Plan() => new LoopStationApproachPlan
        {
            Mode = StationApproachMode.TimingOnly, StationPid = 7u, CarrierIndex = 0,
            RampStartUT = 3000.0, MeetingUT = DockUT, DockUT = DockUT,
        };

        // catches: a place beside the station that is not the recorded one wherever on its orbit the station is, for
        // either sense of the orbit.
        [Theory]
        [InlineData(0.0)]
        [InlineData(65.0)]
        [InlineData(180.0)]
        public void TheFrames_PutTheShipBesideTheStationAsItWas(double tilt)
        {
            OrbitSegment station = Orbit(8e5, tilt, 0.02, 1.1), ship = Orbit(7.9e5, tilt, 0.005, 1.1);
            LoopStationApproachPlan plan = Plan();
            Assert.True(StationApproachGuide.TryApply(plan, Ship(ship), WindowStart, station, DockUT, Bodies));
            Assert.Equal(StationApproachMode.LiveApproach, plan.Mode);
            Assert.True(plan.IsReanchored && plan.FramesAlongOrbit);
            Assert.InRange(plan.MeetingUT, plan.RampStartUT, plan.HandOverEndUT);
            Assert.InRange(DockUT - plan.HandOverEndUT, 60.0, 1000.0);

            Vector3d atDock = Path(ship).GetPositionAtUT(DockUT) - Path(station).GetPositionAtUT(DockUT);
            foreach (double ut in new[] { plan.MeetingUT, plan.HandOverEndUT, DockUT - 30.0, DockUT })
            {
                Assert.True(LoopStationAnchor.TryInterpolateRelativeOffset(plan.ReanchoredFrames, ut, out Vector3d along, out _));
                Path(station).GetStateAtUT(ut, out Vector3d at, out Vector3d speed);
                Assert.True(OrbitAxes.TryOutOf(at, speed, along, out Vector3d offset));
                Vector3d recorded = Path(ship).GetPositionAtUT(ut) - at;
                Assert.InRange((offset - recorded).magnitude, 0.0, atDock.magnitude + 5.0);
            }
            LoopStationApproachFrame dock = LoopStationAnchor.ComputeFrame(plan, DockUT, 0.0);
            Assert.True(dock.FramesAlongOrbit && dock.IsLiveStretch);
            Assert.Equal(1.0, dock.Weight);
            Assert.True(LoopStationAnchor.TryInterpolateRelativeOffset(plan.ReanchoredFrames, DockUT, out Vector3d end, out _));
            Assert.InRange(end.magnitude, 0.0, 1e-6);
        }

        // catches: another reading of the same live orbit, a moment later, taken for another approach.
        [Fact]
        public void ASlightlyOtherReading_IsTheSameApproach()
        {
            OrbitSegment ship = Orbit(7.9e5, 0.0, 0.005, 1.1);
            LoopStationApproachPlan first = Plan(), next = Plan();
            Assert.True(StationApproachGuide.TryApply(first, Ship(ship), WindowStart, Orbit(8e5, 0.0, 0.02, 1.1), DockUT, Bodies));
            Assert.True(StationApproachGuide.TryApply(next, Ship(ship), WindowStart, Orbit(8e5 + 3.0, 0.0, 0.0201, 1.1001), DockUT + 0.05, Bodies));
            Assert.Null(first.FirstDifference(next));
            Assert.NotNull(first.FirstDifference(Plan()));
        }

        // catches: a plan half changed when the ship's own path does not reach the dock, lies at another body or is the
        // recorded station's.
        [Fact]
        public void WithoutAPlaceOfItsOwn_ThePlanStaysAsItWas()
        {
            OrbitSegment station = Orbit(8e5, 0.0, 0.02, 1.1), ship = Orbit(7.9e5, 0.0, 0.005, 1.1);
            LoopStationApproachPlan recorded = Plan();
            recorded.AsRecorded = true;
            Assert.False(StationApproachGuide.TryApply(recorded, Ship(ship), WindowStart, station, DockUT, Bodies));
            foreach (Recording none in new[] { null, new Recording(), Ship(ship, "Mun") })
            {
                LoopStationApproachPlan plan = Plan();
                Assert.False(StationApproachGuide.TryApply(plan, none, WindowStart, station, DockUT, Bodies));
                Assert.Null(plan.FirstDifference(Plan()));
            }
        }

        // A flight that has the station relative to the ship: its last seconds, turned round, end the way in.
        // catches: a slide of kilometres onto the station in those seconds, a leap where they begin, the ship in the hull at
        // the dock or turned the wrong way there.
        [Theory]
        [InlineData(0f)]
        [InlineData(140f)]
        public void WithTheStationBesideItAtTheEnd_TheWayInLeadsToThat(float hullTurn)
        {
            const double From = DockUT - 30.0;
            OrbitSegment station = Orbit(8e5, 0.0, 0.02, 1.1), ship = Orbit(7.9e5, 0.0, 0.005, 1.1);
            Quaternion facing = new Quaternion(0f, 1f, 0f, 0f);
            var beside = new List<TrajectoryPoint>();
            for (double ut = From; ut <= DockUT; ut += 1.0)
                beside.Add(new TrajectoryPoint { ut = ut, latitude = 3.0, altitude = 2.0 * (DockUT - ut), rotation = facing, bodyName = "Kerbin" });
            LoopStationApproachPlan plan = Plan();
            plan.Mode = StationApproachMode.LiveApproach;
            plan.IsTurnedRound = true;
            plan.MeetingUT = From;
            plan.RampStartUT = From - 2000.0;
            plan.SectionIndex = 0;
            plan.LastSectionIndex = 1;
            plan.ReanchoredFrames = beside;
            plan.ReanchoredFrom = "station recording x turned round";
            Assert.True(StationApproachGuide.TryApply(plan, Ship(ship), WindowStart, station, DockUT, Bodies));
            Assert.Same(beside, plan.BesideFrames);
            Assert.True(plan.FramesAlongOrbit && !plan.IsTurnedRound && plan.SectionIndex == -1 && plan.RunLastSectionIndex == -1);
            Assert.Equal(2000.0, plan.MeetingUT - plan.RampStartUT, 6);
            Assert.Equal("its own path, then station recording x turned round", plan.ReanchoredFrom);
            Assert.False(StationApproachGuide.Guides(plan));
            Assert.NotNull(plan.FirstDifference(Plan()));

            float half = hullTurn * Mathf.PI / 360f;
            var hull = new Quaternion(0f, (float)Math.Sin(half), 0f, (float)Math.Cos(half));
            Vector3d Place(double ut, out Quaternion turned)
            {
                LoopStationApproachFrame frame = LoopStationAnchor.ComputeFrame(plan, ut, 0.0);
                Assert.Equal(-1, frame.SectionIndex);
                Path(station).GetStateAtUT(ut, out Vector3d at, out Vector3d speed);
                Assert.True(LoopStationAnchor.TryResolveAlongOrbit(frame, at, speed, hull, Quaternion.identity, out Vector3d offset, out turned));
                return offset;
            }
            for (double ut = From; ut <= DockUT; ut += 5.0)
                Assert.InRange((Place(ut, out _) - new Vector3d(3.0, 0.0, 2.0 * (DockUT - ut))).magnitude, 0.0, 1e-3);
            Place(DockUT, out Quaternion docked);
            Assert.True(Math.Abs(Quaternion.Dot(docked, facing)) > 0.9999f);
            Assert.InRange((Place(From, out _) - Place(From - 0.1, out _)).magnitude, 0.0, 3.0);
            // Far out the ship is where its own path has it.
            Vector3d far = Place(plan.ReanchoredFrames[0].ut, out _);
            plan.BesideFrames = null;
            Assert.InRange((far - Place(plan.ReanchoredFrames[0].ut, out _)).magnitude, 0.0, 1e-6);
        }

        [Fact]
        public void AxesOfNoOrbit_AreRefused()
        {
            Assert.False(OrbitAxes.TryInto(Vector3d.zero, new Vector3d(1.0, 0.0, 0.0), Vector3d.zero, out _));
            Assert.False(OrbitAxes.TryOutOf(new Vector3d(5.0, 0.0, 0.0), new Vector3d(1.0, 0.0, 0.0), Vector3d.zero, out _));
        }
    }
}
