using System;
using System.Collections.Generic;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    // Todo ROUTE-APPROACH-ANCHORED-TO-START-STATION: a route ship whose approach is recorded
    // against the start station (it undocked from A and flew to B) is re-anchored onto the
    // destination: the plan carries the run's frames in B's own frame, the hand-over blends the
    // ordinary draw (against A) onto live B, and the final stretch docks at live B's port.
    public partial class StationApproachPlanTests
    {
        // ------------------------------------------------------------------
        // Pure pieces
        // ------------------------------------------------------------------

        // Fails if: the re-anchored stretches do not split the run in thirds from its start (or
        // the window start when later), or the hand-over drops under 20 s.
        [Fact]
        public void ReanchoredStretches_ThirdsOfTheRun_HandOverNeverUnder20s()
        {
            Assert.True(LoopStationAnchor.ComputeReanchoredStretches(400.0, 100.0, 700.0, out double e, out double h));
            Assert.Equal(500.0, e, 9);
            Assert.Equal(600.0, h, 9);

            // The window starts after the run: the thirds are counted from the window.
            Assert.True(LoopStationAnchor.ComputeReanchoredStretches(400.0, 490.0, 700.0, out e, out h));
            Assert.Equal(560.0, e, 9);
            Assert.Equal(630.0, h, 9);

            // A short run keeps a 20 s hand-over, never past the dock.
            Assert.True(LoopStationAnchor.ComputeReanchoredStretches(100.0, 0.0, 130.0, out e, out h));
            Assert.Equal(110.0, e, 9);
            Assert.Equal(130.0, h, 9);
            Assert.True(LoopStationAnchor.ComputeReanchoredStretches(100.0, 0.0, 190.0, out e, out h));
            Assert.Equal(130.0, e, 9);
            Assert.Equal(160.0, h, 9);

            Assert.False(LoopStationAnchor.ComputeReanchoredStretches(700.0, 0.0, 700.0, out _, out _));
            Assert.False(LoopStationAnchor.ComputeReanchoredStretches(double.NaN, 0.0, 700.0, out _, out _));
        }

        // Fails if: the frames are not moved into the station's frame by the recorder's own
        // contract (offset Inverse(q) * (p - s), rotation Inverse(q) * r), or a field other than
        // the pose is lost.
        [Fact]
        public void ReanchorFrames_MovesEachFrameIntoTheStationsFrame()
        {
            // The station sits 100 m along X's +x, turned 90 degrees about +y.
            var stationOffset = new Vector3d(100.0, 0.0, 0.0);
            Quaternion stationRotation = new Quaternion(0f, (float)Math.Sin(Math.PI / 4.0), 0f, (float)Math.Cos(Math.PI / 4.0));
            var frames = new List<TrajectoryPoint>
            {
                new TrajectoryPoint { ut = 10.0, latitude = 100.0, longitude = 0.0, altitude = 5.0,
                    rotation = stationRotation, bodyName = "Kerbin", funds = 7.0 },
                new TrajectoryPoint { ut = 20.0, latitude = 0.0, longitude = 3.0, altitude = 0.0,
                    rotation = new Quaternion(0f, 0f, 0f, 1f), bodyName = "Kerbin" },
            };

            List<TrajectoryPoint> moved = LoopStationAnchor.ReanchorFrames(frames, stationOffset, stationRotation);

            Assert.Equal(2, moved.Count);
            // 5 m along X's +z from the station: a +90 degree yaw takes the station's +x to X's
            // -z, so Inverse(q) * (0, 0, 5) = (-5, 0, 0).
            Vector3d first = new Vector3d(moved[0].latitude, moved[0].longitude, moved[0].altitude);
            Assert.True((first - new Vector3d(-5.0, 0.0, 0.0)).magnitude < 1e-4, first.ToString());
            // Same attitude as the station: identity in its frame.
            Assert.True(Math.Abs(Math.Abs(moved[0].rotation.w) - 1.0) < 1e-5, moved[0].rotation.ToString());
            Assert.Equal(10.0, moved[0].ut);
            Assert.Equal(7.0, moved[0].funds);
            Assert.Equal("Kerbin", moved[0].bodyName);
            // (-100, 3, 0) from the station turned into its frame: (0, 3, -100).
            Vector3d second = new Vector3d(moved[1].latitude, moved[1].longitude, moved[1].altitude);
            Assert.True((second - new Vector3d(0.0, 3.0, -100.0)).magnitude < 1e-3, second.ToString());
            // The input is not changed.
            Assert.Equal(100.0, frames[0].latitude);

            // The station at X itself: the frames are kept.
            List<TrajectoryPoint> same = LoopStationAnchor.ReanchorFrames(frames, Vector3d.zero, Quaternion.identity);
            Assert.Equal(frames[1].longitude, same[1].longitude, 6);
            Assert.Empty(LoopStationAnchor.ReanchorFrames(null, Vector3d.zero, Quaternion.identity));
        }

        // Fails if: a re-anchored plan's runtime is kept across a rebuild that changed its frames'
        // source, or a plain plan reads as re-anchored.
        [Fact]
        public void ReanchoredPlan_IsSameApproach_ComparesTheReanchor()
        {
            LoopStationApproachPlan plain = EnginePlan();
            LoopStationApproachPlan re = ReanchoredEnginePlan();
            Assert.False(plain.IsReanchored);
            Assert.True(re.IsReanchored);
            Assert.False(plain.IsSameApproach(re));
            Assert.True(re.IsSameApproach(ReanchoredEnginePlan()));
            LoopStationApproachPlan other = ReanchoredEnginePlan();
            other.ReanchoredFrom = "pid 1";
            Assert.False(re.IsSameApproach(other));
            Assert.Contains(" reanchoredFrom=recording stationA via docked stack merged reanchoredFrames=11", re.Describe());
            Assert.DoesNotContain("reanchored", plain.Describe());

            LoopStationApproachFrame frame = LoopStationAnchor.ComputeFrame(re, 1120.0, 5.0);
            Assert.True(frame.IsReanchored);
            Assert.False(LoopStationAnchor.ComputeFrame(plain, 1120.0, 5.0).IsReanchored);
        }

        // ------------------------------------------------------------------
        // Through the engine
        // ------------------------------------------------------------------

        // Recorded against "stationA" (an in-tree anchor recording): the ship closes from 300 m
        // to 2 m of the destination in the destination's frame (the re-anchored frames).
        private static LoopStationApproachPlan ReanchoredEnginePlan()
        {
            LoopStationApproachPlan plan = EnginePlan();
            plan.SectionStartUT = 1000.0;
            var frames = new List<TrajectoryPoint>();
            for (int k = 0; k <= 10; k++)
            {
                double ut = 1100.0 + 10.0 * k;
                frames.Add(Offset(ut, 300.0 + (PortOffset.x - 300.0) * k / 10.0, 0.0));
            }
            plan.ReanchoredFrames = frames;
            plan.ReanchoredFrom = "recording stationA via docked stack merged";
            return plan;
        }

        private static MockTrajectory InTreeAnchoredCarrier(double sectionEndUT = 1200.0)
        {
            MockTrajectory t = Traj("carrier", 1000.0, 1200.0);
            var frames = new List<TrajectoryPoint>();
            for (int k = 0; k <= 10; k++)
                frames.Add(Offset(1000.0 + (sectionEndUT - 1000.0) * k / 10.0, 50.0 + 10.0 * k, 0.0));
            t.TrackSections = new List<TrackSection>
            {
                new TrackSection
                {
                    referenceFrame = ReferenceFrame.Relative,
                    anchorVesselId = 2710512000u,
                    anchorRecordingId = "stationA",
                    startUT = 1000.0,
                    endUT = sectionEndUT,
                    frames = frames,
                },
            };
            return t;
        }

        // Fails if: a re-anchored plan's hand-over or final frame goes to the foreign-anchored
        // body-fixed draw (which refuses an in-tree section, leaving the ship against A), skips
        // the ordinary draw it blends from, or does not end on the live station's port.
        [Fact]
        public void Reanchored_HandOverAndFinal_BlendTheOrdinaryDrawOntoTheLiveStation()
        {
            var positioner = new FakeStationPositioner
            {
                LiveStationPosition = new Vector3d(500.0, 0.0, 0.0),
                OrdinaryPosition = new Vector3d(-800.0, 0.0, 0.0),
            };
            LoopStationApproachPlan plan = ReanchoredEnginePlan();
            Assert.True(UnitSet(BiasedSchedule(), plan).TryGetUnitForMember(0, out GhostPlaybackLogic.LoopUnit unit));
            GhostPlaybackEngine engine = NewEngine(positioner, UnitSet(BiasedSchedule(), plan));
            MockTrajectory carrier = InTreeAnchoredCarrier();

            // A lead frame is the ordinary draw alone.
            Assert.True(DrawCarrier(engine, carrier, unit, 1050.0, out LoopStationApproachFrame lead));
            Assert.Equal(StationApproachStretch.Lead, lead.Stretch);
            Assert.Empty(positioner.ReanchoredDraws);

            Assert.True(DrawCarrier(engine, carrier, unit, 1120.0, out LoopStationApproachFrame handOver));
            Assert.Equal(StationApproachStretch.HandOver, handOver.Stretch);
            Assert.Single(positioner.ReanchoredDraws);
            Assert.True(positioner.ReanchoredDraws[0].Weight > 0.0 && positioner.ReanchoredDraws[0].Weight < 1.0);
            // Between where the ordinary draw put it and where the live station's frame does.
            Assert.True(positioner.DrawnPosition.x > positioner.OrdinaryPosition.x
                && positioner.DrawnPosition.x < positioner.LiveStationPosition.x + 300.0,
                positioner.DrawnPosition.ToString());
            Assert.Empty(positioner.Draws);

            Assert.True(DrawCarrier(engine, carrier, unit, 1199.9, out LoopStationApproachFrame final));
            Assert.Equal(StationApproachStretch.Final, final.Stretch);
            Assert.Equal(1.0, positioner.ReanchoredDraws[positioner.ReanchoredDraws.Count - 1].Weight);
            Vector3d port = positioner.LiveStationPosition + PortOffset;
            Assert.True((positioner.DrawnPosition - port).magnitude < 0.5,
                "drawn " + positioner.DrawnPosition + " port " + port);
            Assert.Empty(positioner.Draws);

            // The station goes: the rest of the cycle keeps the ordinary draw (weight 0).
            positioner.StationLive = false;
            Assert.True(DrawCarrier(engine, carrier, unit, 1175.0, out _));
            Assert.True(engine.StationApproachRuntimeForTesting["carrier"].StationLost);
            positioner.StationLive = true;
            Assert.True(DrawCarrier(engine, carrier, unit, 1180.0, out _));
            Assert.Equal(0.0, positioner.ReanchoredDraws[positioner.ReanchoredDraws.Count - 1].Weight);
            Assert.True((positioner.DrawnPosition - positioner.OrdinaryPosition).magnitude < 1e-6,
                positioner.DrawnPosition.ToString());
        }

        // catches: a load onto the station minutes before the dock. The ship's model takes some frames to build, and the first
        // reading that failed left the ship 9 km from the station until its next launch (IR-16, 2026-12-25_0211).
        [Fact]
        public void Reanchored_AFrameWithoutAPose_DoesNotLoseTheStation()
        {
            var positioner = new FakeStationPositioner
            {
                LiveStationPosition = new Vector3d(500.0, 0.0, 0.0),
                OrdinaryPosition = new Vector3d(-800.0, 0.0, 0.0),
                PoseNotReadYet = true,
            };
            LoopStationApproachPlan plan = ReanchoredEnginePlan();
            Assert.True(UnitSet(BiasedSchedule(), plan).TryGetUnitForMember(0, out GhostPlaybackLogic.LoopUnit unit));
            GhostPlaybackEngine engine = NewEngine(positioner, UnitSet(BiasedSchedule(), plan));
            MockTrajectory carrier = InTreeAnchoredCarrier();
            Assert.True(DrawCarrier(engine, carrier, unit, 1175.0, out _));
            Assert.False(engine.StationApproachRuntimeForTesting["carrier"].StationLost);
            Assert.DoesNotContain(ApproachLines(), l => l.Contains("station lost mid-cycle"));

            positioner.PoseNotReadYet = false;
            Assert.True(DrawCarrier(engine, carrier, unit, 1199.9, out _));
            Assert.Equal(1.0, positioner.ReanchoredDraws[positioner.ReanchoredDraws.Count - 1].Weight);
            Assert.True((positioner.DrawnPosition - positioner.LiveStationPosition - PortOffset).magnitude < 0.5, positioner.DrawnPosition.ToString());
        }

        // Fails if: a re-anchored final frame past the run's last piece (it may end up to 1 s
        // before the dock) falls back to the ordinary draw against the vessel the run was
        // recorded on, leaving the live station's port in the last second before the dock.
        [Fact]
        public void Reanchored_PastTheRunsEnd_FinalFrameStaysOnTheLiveStationsPort()
        {
            var positioner = new FakeStationPositioner
            {
                LiveStationPosition = new Vector3d(500.0, 0.0, 0.0),
                OrdinaryPosition = new Vector3d(-800.0, 0.0, 0.0),
            };
            LoopStationApproachPlan plan = ReanchoredEnginePlan();
            plan.SectionEndUT = 1199.5;
            Assert.True(UnitSet(BiasedSchedule(), plan).TryGetUnitForMember(0, out GhostPlaybackLogic.LoopUnit unit));
            GhostPlaybackEngine engine = NewEngine(positioner, UnitSet(BiasedSchedule(), plan));
            MockTrajectory carrier = InTreeAnchoredCarrier(1199.5);

            Assert.True(DrawCarrier(engine, carrier, unit, 1199.9, out LoopStationApproachFrame final));
            Assert.Equal(StationApproachStretch.Final, final.Stretch);
            Assert.Single(positioner.ReanchoredDraws);
            Vector3d port = positioner.LiveStationPosition + PortOffset;
            Assert.True((positioner.DrawnPosition - port).magnitude < 0.5,
                "drawn " + positioner.DrawnPosition + " port " + port);
        }

        // Fails if: a ship recorded on its own path up to the dock is not taken onto the live station, is not drawn on its
        // own path first (nothing to blend from), or an Absolute section takes a plan that was not turned round.
        [Fact]
        public void TurnedRound_TheShipsOwnPathIsBlendedOntoTheLiveStation()
        {
            var positioner = new FakeStationPositioner
            {
                LiveStationPosition = new Vector3d(500.0, 0.0, 0.0),
                OrdinaryPosition = new Vector3d(-800.0, 0.0, 0.0),
            };
            MockTrajectory carrier = InTreeAnchoredCarrier();
            TrackSection own = carrier.TrackSections[0];
            own.referenceFrame = ReferenceFrame.Absolute;
            own.anchorRecordingId = null;
            own.anchorVesselId = 0u;
            carrier.TrackSections[0] = own;
            carrier.Points = own.frames;
            LoopStationApproachPlan plan = ReanchoredEnginePlan();
            GhostPlaybackEngine engine = NewEngine(positioner, UnitSet(BiasedSchedule(), plan));
            Assert.True(UnitSet(BiasedSchedule(), plan).TryGetUnitForMember(0, out GhostPlaybackLogic.LoopUnit unit));
            DrawCarrier(engine, carrier, unit, 1199.9, out _);
            Assert.Empty(positioner.ReanchoredDraws);

            LoopStationApproachPlan turned = ReanchoredEnginePlan();
            turned.IsTurnedRound = true;
            Assert.Equal("turnedRound False -> True", plan.FirstDifference(turned));
            engine = NewEngine(positioner, UnitSet(BiasedSchedule(), turned));
            Assert.True(UnitSet(BiasedSchedule(), turned).TryGetUnitForMember(0, out unit));
            positioner.OwnPathDraws = 0;

            Assert.True(DrawCarrier(engine, carrier, unit, 1120.0, out LoopStationApproachFrame handOver));
            Assert.Equal(StationApproachStretch.HandOver, handOver.Stretch);
            Assert.Equal(1, positioner.OwnPathDraws);
            Assert.InRange(Assert.Single(positioner.ReanchoredDraws).Weight, 0.01, 0.99);

            Assert.True(DrawCarrier(engine, carrier, unit, 1199.9, out _));
            Assert.Equal(1.0, positioner.ReanchoredDraws[1].Weight);
            Assert.True((positioner.DrawnPosition - positioner.LiveStationPosition - PortOffset).magnitude < 0.5, positioner.DrawnPosition.ToString());

            // The station goes: the ship stays on its own path.
            positioner.StationLive = false;
            Assert.True(DrawCarrier(engine, carrier, unit, 1175.0, out _));
            Assert.True((positioner.DrawnPosition - positioner.OrdinaryPosition).magnitude < 1e-6, positioner.DrawnPosition.ToString());
        }
    }
}
