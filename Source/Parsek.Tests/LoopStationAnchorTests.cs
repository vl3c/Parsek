using System;
using System.Collections.Generic;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    // Looped station dock step 5 (todo LOOPED-DOCK-LIVE-STATION, plan sections 2.4 and 4.1): the
    // pure half of a station-locked loop's approach. The per-section live decision, the three
    // stretches (lead skew, hand-over, final) and their seams, the hand-over end, the timing-only
    // mode, and the no-plan identity every other unit rides on.
    [Collection("Sequential")]
    public class LoopStationAnchorTests : IDisposable
    {
        private const uint StationPid = 3620499050u;
        private const string StationGuid = "97813bb6fd9b462288d98258fcff0bbd";

        public LoopStationAnchorTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            VesselNameStore.ResetForTesting();
        }

        public void Dispose()
        {
            VesselNameStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // The live vessels by pid (guid text, null when unknown), resolved through the real
        // LiveStationIdentity rule.
        private sealed class Lookup : ILoopStationLiveLookup
        {
            public readonly Dictionary<uint, string> Live = new Dictionary<uint, string>();
            public int Calls;
            public LiveStationMatch ResolveLiveStation(LiveStationIdentity station, out bool pidHeldByOtherLaunch)
            {
                Calls++;
                var vessels = new List<TestLiveVessel>();
                foreach (KeyValuePair<uint, string> kv in Live)
                    vessels.Add(TestLiveVessel.Of(kv.Key, kv.Value));
                return TestLiveVesselSet.Resolve(station, vessels, out _, out pidHeldByOtherLaunch);
            }
        }

        // The recording-level form of the per-section decision: the guid the recording kept for
        // the section's anchor (FOREIGN_ANCHOR), the loop anchor for the shape test.
        private static LoopStationAnchorDecision Decide(TrackSection section, Recording rec, ILoopStationLiveLookup lookup)
            => LoopStationAnchor.Decide(section,
                rec != null ? rec.LoopAnchorVesselId : 0u,
                new LiveStationIdentity(section.anchorVesselId, rec != null
                    ? ForeignAnchorList.FindGuid(rec.ForeignAnchors, section.anchorVesselId, section.startUT)
                    : null, "Test", "test"),
                lookup);

        private static double SmoothstepSlope(double x)
            => double.IsNaN(x) || x <= 0.0 || x >= 1.0 ? 0.0 : 6.0 * x * (1.0 - x);

        // The largest lead skew rate the plan's ramp runs at for a leftover.
        private static double LeadPeakRate(LoopStationApproachPlan plan, double leftoverSeconds)
        {
            double lead = plan.MeetingUT - plan.RampStartUT;
            double l = LoopStationAnchor.ClampLeftoverToRate(leftoverSeconds, lead, out _);
            double duration = lead - l;
            return duration > 0.0 ? LoopStationAnchor.SmoothstepPeakSlope * Math.Abs(l) / duration : double.NaN;
        }

        // Quaternion.Euler / AngleAxis are Unity internal calls (refused headless): built by hand.
        private static Quaternion AxisAngle(Vector3 axis, float degrees)
        {
            double len = Math.Sqrt(axis.x * axis.x + axis.y * axis.y + axis.z * axis.z);
            double half = degrees * Math.PI / 360.0;
            double s = Math.Sin(half) / len;
            return TrajectoryMath.PureNormalize(new Quaternion(
                (float)(axis.x * s), (float)(axis.y * s), (float)(axis.z * s), (float)Math.Cos(half)));
        }

        private static TrackSection ForeignSection(uint pid = StationPid, double start = 1000.0, double end = 1200.0)
            => new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                anchorVesselId = pid,
                startUT = start,
                endUT = end,
                frames = new List<TrajectoryPoint>(),
                bodyFixedFrames = new List<TrajectoryPoint>(),
            };

        private static Recording Chaser(string guid = StationGuid)
        {
            var rec = new Recording { RecordingId = "chaser", VesselPersistentId = 7u };
            rec.ForeignAnchors = new List<ForeignAnchorRecord>
            {
                new ForeignAnchorRecord { Pid = StationPid, Guid = guid, Name = "Station", FirstUT = 1000.0 },
            };
            return rec;
        }

        // --- The per-section decision ---

        [Fact]
        public void Decide_LiveMatch_UsesLive()
        {
            var lookup = new Lookup();
            lookup.Live[StationPid] = StationGuid;
            Assert.Equal(LoopStationAnchorDecision.LiveAnchored,
                Decide(ForeignSection(), Chaser(), lookup));

            // The standing unknown-guid rule: a live vessel whose guid is unknown, or a section
            // whose recording kept no guid, is the station on its pid.
            lookup.Live[StationPid] = null;
            Assert.Equal(LoopStationAnchorDecision.LiveAnchored,
                Decide(ForeignSection(), Chaser(), lookup));
            lookup.Live[StationPid] = "0123456789abcdef0123456789abcdef";
            Assert.Equal(LoopStationAnchorDecision.LiveAnchored,
                Decide(ForeignSection(), Chaser(guid: null), lookup));
        }

        [Fact]
        public void Decide_NoGuidMatch_BodyFixed()
        {
            var lookup = new Lookup();
            // Another launch of the same craft file carries the pid with a different guid.
            lookup.Live[StationPid] = "0123456789abcdef0123456789abcdef";
            Assert.Equal(LoopStationAnchorDecision.DifferentLaunch,
                Decide(ForeignSection(), Chaser(), lookup));
            // No live vessel with the pid.
            lookup.Live.Clear();
            Assert.Equal(LoopStationAnchorDecision.NoLiveVessel,
                Decide(ForeignSection(), Chaser(), lookup));
            Assert.Equal(LoopStationAnchorDecision.NoLiveVessel,
                Decide(ForeignSection(), Chaser(), null));
        }

        [Fact]
        public void Decide_StationReKeyedByAnUndock_FollowsTheLink()
        {
            // The LSD-1 host's shape: the section is anchored to the recorded station (pid
            // 3620499050, guid 97813bb6), and the live station is pid 3221171894, guid 85ee72cc,
            // joined to it only by an UndockReturn link row.
            var lookup = new Lookup();
            lookup.Live[LiveStationIdentityTests.LivePid] = LiveStationIdentityTests.LiveGuid;
            Assert.Equal(LoopStationAnchorDecision.NoLiveVessel,
                Decide(ForeignSection(), Chaser(), lookup));

            LiveStationIdentityTests.AddFixtureUndockLink();
            Assert.Equal(LoopStationAnchorDecision.LiveAnchored,
                Decide(ForeignSection(), Chaser(), lookup));

            // Another launch of the craft now holds the recorded pid: the linked station still
            // wins (a link outranks a pid), and without the station only the stranger is left.
            lookup.Live[StationPid] = "0123456789abcdef0123456789abcdef";
            Assert.Equal(LoopStationAnchorDecision.LiveAnchored,
                Decide(ForeignSection(), Chaser(), lookup));
            lookup.Live.Remove(LiveStationIdentityTests.LivePid);
            Assert.Equal(LoopStationAnchorDecision.DifferentLaunch,
                Decide(ForeignSection(), Chaser(), lookup));

            // The recorded guid on a new pid is the station with no link at all.
            VesselNameStore.ResetForTesting();
            lookup.Live.Clear();
            lookup.Live[LiveStationIdentityTests.LivePid] = StationGuid;
            Assert.Equal(LoopStationAnchorDecision.LiveAnchored,
                Decide(ForeignSection(), Chaser(), lookup));
        }

        [Fact]
        public void MemberGate_NotAppliedToSectionAnchor()
        {
            var lookup = new Lookup();
            lookup.Live[StationPid] = StationGuid;
            Recording rec = Chaser();

            // The section follows the live vessel with NO whole-recording loop anchor set.
            Assert.Equal(0u, rec.LoopAnchorVesselId);
            Assert.Equal(LoopStationAnchorDecision.LiveAnchored,
                Decide(ForeignSection(), rec, lookup));

            // A recording that carries the whole-recording loop anchor keeps that contract (and
            // its member gate); the per-section decision never reads it as a station.
            rec.LoopAnchorVesselId = StationPid;
            Assert.Equal(LoopStationAnchorDecision.NotForeignAnchored,
                Decide(ForeignSection(), rec, lookup));
            rec.LoopAnchorVesselId = 0u;

            // An in-tree anchored section (an anchor recording id) and an Absolute section are
            // not foreign-anchored, and the lookup is never asked.
            TrackSection inTree = ForeignSection();
            inTree.anchorRecordingId = "station-piece";
            lookup.Calls = 0;
            Assert.Equal(LoopStationAnchorDecision.NotForeignAnchored,
                Decide(inTree, rec, lookup));
            TrackSection absolute = ForeignSection();
            absolute.referenceFrame = ReferenceFrame.Absolute;
            Assert.Equal(LoopStationAnchorDecision.NotForeignAnchored,
                Decide(absolute, rec, lookup));
            Assert.Equal(0, lookup.Calls);
        }

        // --- Plans used by the stretch cells ---

        // Ramp 0..1000 (lead 1000 s), meeting 1000, hand-over to 1100, dock 1200.
        internal static LoopStationApproachPlan LivePlan() => new LoopStationApproachPlan
        {
            Mode = StationApproachMode.LiveApproach,
            StationPid = StationPid,
            StationGuid = StationGuid,
            CarrierIndex = 0,
            RampStartUT = 0.0,
            MeetingUT = 1000.0,
            HandOverEndUT = 1100.0,
            DockUT = 1200.0,
            SectionIndex = 3,
            SectionStartUT = 1000.0,
            SectionEndUT = 1200.0,
        };

        private static double LeadLimit(LoopStationApproachPlan plan)
            => LoopStationAnchor.MaxApproachSkewRate * (plan.MeetingUT - plan.RampStartUT)
                / (LoopStationAnchor.SmoothstepPeakSlope + LoopStationAnchor.MaxApproachSkewRate);

        // A path turned after a dock (todo ROUTE-DOCKED-TIME-IN-RUN): a station nudged since makes the ship late by more than its
        // last stretch gives back.
        private static LoopStationApproachPlan ShortApproachWithAStay()
        {
            LoopStationApproachPlan plan = LivePlan();
            plan.HandOverEndUT = 1030.0;
            plan.DockUT = 1040.0;
            plan.DockedHoldEndUT = 2000.0;
            return plan;
        }

        // catches: the late ship short of its port at the dock, where the stay then drew it on the port at once.
        [Fact]
        public void OnATurnedWay_ALateShip_MakesItsTimeUpBesideTheStation_AndLeavesItsOwnOrbitOnItsOwnTime()
        {
            LoopStationApproachPlan plan = ShortApproachWithAStay();
            const double late = -15.0, dt = 0.05;
            double beside = plan.MeetingUT, weight = 0.0;
            for (double t = plan.MeetingUT - late; t < plan.DockUT; t += dt)
            {
                LoopStationApproachFrame f = LoopStationAnchor.ComputeFrame(plan, t, late, onTurnedWay: true);
                Assert.InRange(f.BesideUT - beside, -1e-9, 2.5 * dt + 1e-9);
                Assert.InRange(f.Weight, weight, 1.0);
                if (f.Weight < 1.0)
                {
                    Assert.Equal(t + late, f.PositionUT, 9);
                    Assert.Equal(late, f.SkewSeconds, 9);
                }
                beside = f.BesideUT;
                weight = f.Weight;
            }
            LoopStationApproachFrame atDock = LoopStationAnchor.ComputeFrame(plan, plan.DockUT, late, onTurnedWay: true);
            Assert.Equal(plan.DockUT, atDock.BesideUT, 9);
            Assert.Equal(1.0, atDock.Weight, 9);
            // Another launch flies its last seconds into the stay, as it always did.
            LoopStationApproachFrame other = LoopStationAnchor.ComputeFrame(plan, plan.DockUT, late);
            Assert.Equal(plan.DockUT + late, other.PositionUT, 9);
            Assert.Equal(0.0, other.AheadBesideSeconds);
        }

        // catches: a ship too late to make its time up that is still partly on its own path at the dock, and jumps when the stay
        // draws it beside the station alone.
        [Fact]
        public void OnATurnedWay_AShipTooLateToMakeItUp_IsBesideTheStationAloneAtTheDock()
        {
            LoopStationApproachPlan plan = ShortApproachWithAStay();
            LoopStationApproachFrame atDock = LoopStationAnchor.ComputeFrame(plan, plan.DockUT, -30.0, onTurnedWay: true);
            Assert.Equal(plan.DockUT - 30.0, atDock.PositionUT, 9);
            Assert.Equal(0.0, atDock.AheadBesideSeconds);
            Assert.Equal(1.0, atDock.Weight, 9);
            Assert.InRange(LoopStationAnchor.ComputeFrame(plan, plan.DockUT, -30.0).Weight, 0.1, 0.5);
        }

        // catches: the whole way of a ship moved at once by a nudge of its station, and a lead too short for the leftover.
        [Theory]
        [InlineData(0.0)]
        [InlineData(20.0)]
        [InlineData(-90.0)]
        [InlineData(5000.0)]
        public void OnATurnedWay_TheLeadBeginsNoSoonerThanTheLeftoverNeeds(double leftover)
        {
            LoopStationApproachPlan plan = LivePlan();
            plan.RampStartUT = -20000.0;
            double from = LoopStationAnchor.TurnedWayRampStartUT(plan, leftover), lead = plan.MeetingUT - from;
            Assert.InRange(from, plan.RampStartUT, plan.MeetingUT - LoopStationAnchor.TurnedWayLeadSeconds);
            LoopStationAnchor.ClampLeftoverToRate(leftover, lead, out bool clamped);
            Assert.Equal(from == plan.RampStartUT, clamped);
            Assert.Equal(0.0, LoopStationAnchor.ComputeFrame(plan, from - 1.0, leftover, onTurnedWay: true).SkewSeconds);
        }

        // --- Lead stretch ---

        [Theory]
        [InlineData(20.0)]
        [InlineData(-20.0)]
        [InlineData(500.0)]
        [InlineData(-500.0)]
        public void Skew_ZeroAtStart_FullAtEntry_RateUnderLimit(double leftover)
        {
            LoopStationApproachPlan plan = LivePlan();
            double limit = LeadLimit(plan);
            double applied = LoopStationAnchor.ClampLeftoverToRate(leftover, 1000.0, out bool clamped);
            Assert.Equal(Math.Abs(leftover) > limit, clamped);
            Assert.True(Math.Abs(applied) <= limit + 1e-12);
            Assert.Equal(Math.Sign(leftover), Math.Sign(applied));

            LoopStationApproachFrame atStart = LoopStationAnchor.ComputeFrame(plan, plan.RampStartUT, leftover);
            Assert.Equal(StationApproachStretch.Lead, atStart.Stretch);
            Assert.Equal(0.0, atStart.SkewSeconds);
            Assert.Equal(plan.RampStartUT, atStart.PositionUT);

            // The skew is complete exactly when the skewed clock reaches the meeting instant.
            double b = plan.MeetingUT - applied;
            LoopStationApproachFrame atEntry = LoopStationAnchor.ComputeFrame(plan, b, leftover);
            Assert.Equal(StationApproachStretch.HandOver, atEntry.Stretch);
            Assert.Equal(applied, atEntry.SkewSeconds, 9);
            Assert.Equal(plan.MeetingUT, atEntry.PositionUT, 9);

            double maxRate = 0.0;
            double dt = 0.05;
            for (double t = plan.RampStartUT; t < b; t += dt)
            {
                double s0 = LoopStationAnchor.ComputeFrame(plan, t, leftover).SkewSeconds;
                double s1 = LoopStationAnchor.ComputeFrame(plan, Math.Min(t + dt, b), leftover).SkewSeconds;
                double h = Math.Min(t + dt, b) - t;
                if (h > 0.0)
                    maxRate = Math.Max(maxRate, Math.Abs(s1 - s0) / h);
            }
            Assert.True(maxRate <= LoopStationAnchor.MaxApproachSkewRate + 1e-6,
                "peak skew rate " + maxRate.ToString("R"));
            Assert.Equal(LeadPeakRate(plan, leftover), maxRate, 3);
        }

        [Fact]
        public void Skew_BeforeRamp_AndNoLeftover_IsNone()
        {
            LoopStationApproachPlan plan = LivePlan();
            plan.RampStartUT = 500.0;
            LoopStationApproachFrame before = LoopStationAnchor.ComputeFrame(plan, 499.0, 10.0);
            Assert.Equal(StationApproachStretch.None, before.Stretch);
            Assert.Equal(499.0, before.PositionUT);
            Assert.Equal(StationApproachStretch.None,
                LoopStationAnchor.ComputeFrame(plan, 900.0, double.NaN).Stretch);
        }

        // --- R3: no plan, no change ---

        [Fact]
        public void NoPlan_FrameIsTheLoopClockBitForBit()
        {
            foreach (double loopUT in new[] { 0.0, 123.456789, 1e9 + 0.1, -5.5 })
            {
                LoopStationApproachFrame f = LoopStationAnchor.ComputeFrame(null, loopUT, 12.0);
                Assert.Equal(StationApproachStretch.None, f.Stretch);
                Assert.False(f.IsActive);
                Assert.Equal(BitConverter.DoubleToInt64Bits(loopUT), BitConverter.DoubleToInt64Bits(f.PositionUT));
                Assert.Equal(0.0, f.SkewSeconds);
                Assert.Equal(0.0, f.BodyFixedShiftSeconds);
            }

            // A unit without a plan resolves the same None frame for every member.
            var unit = new GhostPlaybackLogic.LoopUnit(0, new[] { 0, 1 }, 0.0, 100.0, 100.0, 0.0);
            Assert.Null(unit.StationApproach);
            LoopStationApproachFrame uf = GhostPlaybackEngine.ResolveStationApproachFrame(unit, 0, 50.0, 42.25);
            Assert.False(uf.IsActive);
            Assert.Equal(BitConverter.DoubleToInt64Bits(42.25), BitConverter.DoubleToInt64Bits(uf.PositionUT));

            // A plan without a station-locked schedule (no leftover) is inert too.
            var planned = new GhostPlaybackLogic.LoopUnit(
                0, new[] { 0, 1 }, 0.0, 1300.0, 1300.0, 0.0, 1300.0, null, null, null, null,
                stationApproach: LivePlan());
            LoopStationApproachFrame pf = GhostPlaybackEngine.ResolveStationApproachFrame(planned, 0, 900.0, 900.0);
            Assert.False(pf.IsActive);
            Assert.Equal(900.0, pf.PositionUT);
            // ...and a member that is not the carrier never gets a frame.
            Assert.False(GhostPlaybackEngine.ResolveStationApproachFrame(planned, 1, 900.0, 900.0).IsActive);
        }

        // --- Hand-over end ---

        private static List<TrajectoryPoint> Approach(double start, double end, double startRange, double dt = 1.0)
        {
            var frames = new List<TrajectoryPoint>();
            for (double u = start; u <= end + 1e-9; u += dt)
            {
                double range = startRange * (end - u) / (end - start);
                frames.Add(new TrajectoryPoint
                {
                    ut = u, latitude = range * 0.6, longitude = 0.0, altitude = range * 0.8,
                    rotation = Quaternion.identity,
                });
            }
            return frames;
        }

        [Fact]
        public void HandOver_EndsBefore200m()
        {
            // 2000 m at 1000 closing at 10 m/s to the port at 1200: the range first falls under
            // 200 m at the 1181 sample, so the hand-over ends there.
            List<TrajectoryPoint> frames = Approach(1000.0, 1200.0, 2000.0);
            double h = LoopStationAnchor.ComputeHandOverEndUT(frames, 1000.0, 1200.0, 1200.0);
            Assert.Equal(1181.0, h, 9);
            TrajectoryPoint before = frames[(int)(h - 1000.0) - 1];
            double rangeBefore = Math.Sqrt(before.latitude * before.latitude + before.altitude * before.altitude);
            Assert.True(rangeBefore >= LoopStationAnchor.DockingApproachMeters);

            // A section that starts already close still hands over for at least 20 s...
            List<TrajectoryPoint> close = Approach(1000.0, 1200.0, 150.0);
            Assert.Equal(1020.0, LoopStationAnchor.ComputeHandOverEndUT(close, 1000.0, 1200.0, 1200.0), 9);
            // ...but never past the dock.
            Assert.Equal(1010.0, LoopStationAnchor.ComputeHandOverEndUT(close, 1000.0, 1010.0, 1010.0), 9);
            // A section that never comes under 200 m hands over to its end.
            List<TrajectoryPoint> far = Approach(1000.0, 1200.0, 2000.0);
            far.RemoveRange(170, far.Count - 170);
            Assert.Equal(1200.0, LoopStationAnchor.ComputeHandOverEndUT(far, 1000.0, 1200.0, 1200.0), 9);
        }

        // --- Final stretch ---

        [Fact]
        public void Final_EqualsAnchorPoseTimesOffset()
        {
            Quaternion stationRot = AxisAngle(new Vector3(0.3f, 1f, -0.2f), 70f);
            var stationPos = new Vector3d(1234.5, -800.25, 99.0);
            var offset = new Vector3d(3.0, -12.0, 40.0);
            Quaternion relRot = AxisAngle(new Vector3(0.05f, 1f, 0f), 90f);

            LoopStationAnchor.ResolveLiveAnchoredPose(stationPos, stationRot, offset, relRot,
                out Vector3d livePos, out Quaternion liveRot);
            Vector3d expected = stationPos + (Vector3d)(stationRot * (Vector3)offset);
            Assert.True((livePos - expected).magnitude < 1e-4, "live position off by " + (livePos - expected).magnitude);
            Quaternion expectedRot = stationRot * relRot;
            Assert.True(Quaternion.Angle(expectedRot, liveRot) < 1e-3f);

            // The recorder's own encoding round-trips through it.
            Vector3d encoded = TrajectoryMath.ComputeRelativeLocalOffset(livePos, stationPos, stationRot);
            Assert.True((encoded - offset).magnitude < 1e-3);

            // A final frame carries weight 1: the blend is the live-anchored pose itself.
            LoopStationApproachFrame final = LoopStationAnchor.ComputeFrame(LivePlan(), 1150.0, 0.0);
            Assert.Equal(StationApproachStretch.Final, final.Stretch);
            Assert.Equal(1.0, final.Weight);
            Assert.True((LoopStationAnchor.BlendPosition(new Vector3d(9, 9, 9), livePos, final.Weight) - livePos).magnitude == 0.0);
        }

        [Theory]
        [InlineData(20.0)]
        [InlineData(-20.0)]
        public void Final_ReturnsTheSkewToZeroAtTheDock(double leftover)
        {
            LoopStationApproachPlan plan = LivePlan();
            LoopStationApproachFrame atDock = LoopStationAnchor.ComputeFrame(plan, plan.DockUT, leftover);
            Assert.Equal(StationApproachStretch.Final, atDock.Stretch);
            Assert.Equal(0.0, atDock.SkewSeconds, 12);
            Assert.Equal(plan.DockUT, atDock.PositionUT, 12);

            // The drawn recorded clock runs forward through the whole approach.
            double prev = double.NegativeInfinity;
            for (double t = plan.RampStartUT; t <= plan.DockUT; t += 0.25)
            {
                double u = LoopStationAnchor.ComputeFrame(plan, t, leftover).PositionUT;
                Assert.True(u > prev, "drawn UT went backwards at loopUT " + t.ToString("R"));
                Assert.True(u <= plan.DockUT + 1e-9);
                prev = u;
            }
        }

        [Fact]
        public void Final_TooShortToReturn_HoldsTheSkew()
        {
            // Hand-over ends at the dock: no final stretch to bring the skew back.
            LoopStationApproachPlan plan = LivePlan();
            plan.HandOverEndUT = plan.DockUT;
            double applied = LoopStationAnchor.ClampLeftoverToRate(20.0, 1000.0, out _);
            LoopStationApproachFrame f = LoopStationAnchor.ComputeFrame(plan, plan.DockUT - applied + 0.5, 20.0);
            Assert.Equal(StationApproachStretch.Final, f.Stretch);
            Assert.Equal(applied, f.SkewSeconds, 9);
            Assert.Equal(plan.DockUT, f.PositionUT, 9); // held on the port
        }

        // catches: a flight that ends at its dock stops being drawn 12 to 16 s short of the port, because the ship came
        // late and its last stretch is short (todo LOOP-BACK-TO-THE-SAME-STATION). With a docked stay the rest of the
        // approach runs into the stay instead, at its own speed.
        [Theory]
        [InlineData(27.8, double.NaN)]
        [InlineData(16.0, double.NaN)]
        [InlineData(15.0, double.NaN)]
        [InlineData(5.0, double.NaN)]
        [InlineData(27.8, 600.0)]
        public void Final_ALateShipOnAShortLastStretch_ReachesThePort_WhenTheFlightEndsThere(
            double lastStretch, double staySeconds)
        {
            LoopStationApproachPlan plan = LivePlan();
            plan.HandOverEndUT = plan.DockUT - lastStretch;
            plan.DockedHoldEndUT = plan.DockUT + staySeconds;
            const double late = -15.56;
            double applied = LoopStationAnchor.ClampLeftoverToRate(late, 1000.0, out _);
            LoopStationApproachFrame atDock = LoopStationAnchor.ComputeFrame(plan, plan.DockUT, late);
            Assert.Equal(StationApproachStretch.Final, atDock.Stretch);
            Assert.Equal(double.IsNaN(staySeconds) ? plan.DockUT : plan.DockUT + applied, atDock.PositionUT, 9);

            double last = double.NaN;
            for (double t = plan.MeetingUT - applied; t <= plan.DockUT; t += 0.1)
            {
                double u = LoopStationAnchor.ComputeFrame(plan, t, late).PositionUT;
                // At most 1.9 times as fast: the approach is long enough to begin the last stretch earlier.
                Assert.True(double.IsNaN(last) || (u > last && u - last < 0.1901), "step " + (u - last) + " at " + t);
                last = u;
            }
        }

        // The last stretch begins earlier only as far as the hand-over keeps its 20 s, and the ship plays at most 2.5 times as
        // fast; a shorter approach leaves it short of the port, as before.
        [Theory]
        [InlineData(55.6, 27.8, true)]
        [InlineData(52.0, 5.0, true)]
        [InlineData(50.0, 5.0, false)]
        [InlineData(30.0, 5.0, false)]
        public void Final_ALateShipOnAShortApproach_ReachesThePort_OnlyAtAModestSpeed(
            double approachSeconds, double lastStretch, bool reaches)
        {
            LoopStationApproachPlan plan = LivePlan();
            plan.MeetingUT = plan.DockUT - approachSeconds;
            plan.HandOverEndUT = plan.DockUT - lastStretch;
            const double late = -15.56;
            double atDock = LoopStationAnchor.ComputeFrame(plan, plan.DockUT, late).PositionUT;
            Assert.Equal(reaches ? plan.DockUT : plan.DockUT + late, atDock, 9);

            double last = double.NaN, lastWeight = 0.0;
            for (double t = plan.MeetingUT - late; t <= plan.DockUT; t += 0.05)
            {
                LoopStationApproachFrame f = LoopStationAnchor.ComputeFrame(plan, t, late);
                Assert.True(double.IsNaN(last) || (f.PositionUT > last && f.PositionUT - last < 0.1251), "at " + t);
                Assert.True(f.Weight >= lastWeight && f.Weight - lastWeight < 0.02, "weight at " + t);
                last = f.PositionUT;
                lastWeight = f.Weight;
            }
        }

        // --- Timing only ---

        [Fact]
        public void TimingOnly_PositiveLeftover_DocksEarlyAndHides()
        {
            var plan = new LoopStationApproachPlan
            {
                Mode = StationApproachMode.TimingOnly,
                StationPid = StationPid,
                CarrierIndex = 0,
                RampStartUT = 0.0,
                MeetingUT = 1000.0,
                DockUT = 1000.0,
            };
            double applied = LoopStationAnchor.ClampLeftoverToRate(20.0, 1000.0, out _);
            Assert.Equal(20.0, applied, 12); // under the rate limit: applied whole
            LoopStationApproachFrame lead = LoopStationAnchor.ComputeFrame(plan, 990.0 - applied, 20.0);
            Assert.Equal(StationApproachStretch.Lead, lead.Stretch);
            Assert.InRange(lead.SkewSeconds, 19.9, applied);
            LoopStationApproachFrame entry = LoopStationAnchor.ComputeFrame(plan, 1000.0 - applied - 1e-6, 20.0);
            Assert.Equal(applied, entry.SkewSeconds, 6);
            LoopStationApproachFrame docked = LoopStationAnchor.ComputeFrame(plan, 1000.0 - applied, 20.0);
            Assert.Equal(StationApproachStretch.Docked, docked.Stretch);
            Assert.Equal(1000.0, docked.PositionUT);

            // Negative: drawn behind to the window end, never docked early.
            LoopStationApproachFrame behind = LoopStationAnchor.ComputeFrame(plan, 1000.0, -20.0);
            Assert.Equal(StationApproachStretch.Lead, behind.Stretch);
            // The ramp ends past the window (B = E + 20): the window closes with the skew still
            // short of the whole leftover, the ghost drawn behind the recorded dock.
            Assert.InRange(behind.SkewSeconds, -applied, -19.9);
            Assert.True(behind.PositionUT < plan.DockUT);
            Assert.False(behind.IsLiveStretch);
        }

        // --- Seams: position and velocity continuous (plan 2.4) ---

        // A straight-line world with no planet spin (omega = 0, body-fixed = inertial): the
        // recorded station moves at Vs, the recorded ship sits at station + offset(u), and the
        // live station is the recorded one L seconds further along plus a miss vector.
        private sealed class World
        {
            internal readonly Vector3d Vs = new Vector3d(2200.0, 30.0, -5.0);
            internal readonly Vector3d Miss = new Vector3d(0.0, 300.0, -150.0);
            internal double Leftover;
            internal List<TrajectoryPoint> Frames;

            internal Vector3d RecordedStation(double u) => Vs * u;

            internal Vector3d Offset(double u)
            {
                LoopStationAnchor.TryInterpolateRelativeOffset(Frames, u, out Vector3d off, out _);
                return off;
            }

            internal Vector3d Recorded(double u)
            {
                // Before the section the ship closes on the station along the same line.
                Vector3d off = u < 1000.0
                    ? new Vector3d(1200.0 + 6.0 * (1000.0 - u), 0.0, 1600.0 + 8.0 * (1000.0 - u))
                    : Offset(u);
                return RecordedStation(u) + off;
            }

            internal Vector3d LiveStation(double loopUT) => RecordedStation(loopUT + Leftover) + Miss;

            internal Vector3d Drawn(LoopStationApproachPlan plan, double loopUT, out LoopStationApproachFrame frame)
            {
                frame = LoopStationAnchor.ComputeFrame(plan, loopUT, Leftover);
                Vector3d bodyFixed = Recorded(frame.PositionUT);
                if (!frame.IsLiveStretch)
                    return bodyFixed;
                Vector3d live = LiveStation(loopUT) + Offset(frame.PositionUT);
                return LoopStationAnchor.BlendPosition(bodyFixed, live, frame.Weight);
            }
        }

        private static World ApproachWorld(double leftover)
        {
            // The section offset runs 2000 m at 1000 down to the port at 1200, continuous with the
            // lead stretch's offset at 1000.
            var frames = new List<TrajectoryPoint>();
            for (double u = 1000.0; u <= 1200.0 + 1e-9; u += 0.5)
            {
                double k = (1200.0 - u) / 200.0;
                frames.Add(new TrajectoryPoint
                {
                    ut = u, latitude = 1200.0 * k, longitude = 0.0, altitude = 1600.0 * k,
                    rotation = Quaternion.identity,
                });
            }
            return new World { Leftover = leftover, Frames = frames };
        }

        [Theory]
        [InlineData(20.0)]
        [InlineData(-20.0)]
        [InlineData(400.0)]
        public void HandOver_ContinuousAtBothEnds(double leftover)
        {
            LoopStationApproachPlan plan = LivePlan();
            World w = ApproachWorld(leftover);
            double l = LoopStationAnchor.ClampLeftoverToRate(leftover, 1000.0, out _);
            double b = plan.MeetingUT - l;
            double c = plan.HandOverEndUT - l;

            // Lead -> hand-over and hand-over -> final: the drawn position relative to the live
            // station is continuous, and so is its velocity (one-sided differences agree).
            foreach (double seam in new[] { b, c })
            {
                const double h = 1e-3;
                Vector3d left = w.Drawn(plan, seam - h, out LoopStationApproachFrame lf) - w.LiveStation(seam - h);
                Vector3d at = w.Drawn(plan, seam, out _) - w.LiveStation(seam);
                Vector3d right = w.Drawn(plan, seam + h, out LoopStationApproachFrame rf) - w.LiveStation(seam + h);
                Assert.NotEqual(lf.Stretch, rf.Stretch);
                Assert.True((right - left).magnitude < 0.5, "position jump " + (right - left).magnitude.ToString("R") + " at " + seam.ToString("R"));

                // One-sided differences close to the seam: the smoothstep weight has zero slope at
                // the seam itself, so a coarse step would read the hand-over's own (legitimate)
                // closing velocity a few hundredths of a second in.
                const double d = 1e-4;
                Vector3d vLeft = ((w.Drawn(plan, seam - d, out _) - w.LiveStation(seam - d))
                    - (w.Drawn(plan, seam - 2 * d, out _) - w.LiveStation(seam - 2 * d))) / d;
                Vector3d vRight = ((w.Drawn(plan, seam + 2 * d, out _) - w.LiveStation(seam + 2 * d))
                    - (w.Drawn(plan, seam + d, out _) - w.LiveStation(seam + d))) / d;
                Assert.True((vRight - vLeft).magnitude < 1.0,
                    "velocity jump " + (vRight - vLeft).magnitude.ToString("R") + " m/s at " + seam.ToString("R")
                    + " left=" + vLeft + " right=" + vRight);

                // The engine's witness reads the same.
                double jump = LoopStationAnchor.ExtrapolationJumpMeters(
                    w.Drawn(plan, seam - 2 * d, out _) - w.LiveStation(seam - 2 * d), seam - 2 * d,
                    w.Drawn(plan, seam - d, out _) - w.LiveStation(seam - d), seam - d,
                    at, seam);
                Assert.True(jump < 0.5, "witness " + jump.ToString("R"));
            }

            // The final stretch sits on the live station exactly where the ship was recorded
            // against it, and at the dock on the port.
            Vector3d dockRel = w.Drawn(plan, plan.DockUT, out LoopStationApproachFrame df) - w.LiveStation(plan.DockUT);
            Assert.Equal(StationApproachStretch.Final, df.Stretch);
            Assert.True((dockRel - w.Offset(plan.DockUT)).magnitude < 1e-6);
            Assert.True(dockRel.magnitude < 1e-6);

            // The hand-over closed the miss: before it the ghost was off the live station's
            // recorded geometry by the miss vector.
            // A leftover over the lead's rate limit leaves its remainder (leftover - applied
            // seconds of station motion) to the hand-over as well.
            Vector3d entryRel = w.Drawn(plan, b + 1e-6, out _) - w.LiveStation(b + 1e-6);
            Vector3d expectedEntry = w.Offset(plan.MeetingUT) - w.Miss - w.Vs * (leftover - l);
            Assert.True((entryRel - expectedEntry).magnitude < 1.0,
                "entry off by " + (entryRel - expectedEntry).magnitude.ToString("R"));
        }

        // --- Mid-cycle loss ---

        [Fact]
        public void MidCycleLoss_FallsBackToBodyFixed()
        {
            // The engine zeroes the weight of every live frame after the station was lost this
            // cycle: the blend is then exactly the body-fixed sample, and the decision reads the
            // missing station as NoLiveVessel.
            var bodyFixed = new Vector3d(10.0, 20.0, 30.0);
            var live = new Vector3d(-5.0, 7.0, 1e6);
            Assert.True((LoopStationAnchor.BlendPosition(bodyFixed, live, 0.0) - bodyFixed).magnitude == 0.0);
            Quaternion bfRot = AxisAngle(new Vector3(1f, 2f, 3f), 25f);
            Quaternion blended = LoopStationAnchor.BlendRotation(bfRot, new Quaternion(0f, 0f, 0f, 1f), 0.0);
            Assert.True(blended.x == bfRot.x && blended.y == bfRot.y && blended.z == bfRot.z && blended.w == bfRot.w);
            Assert.Equal(LoopStationAnchorDecision.NoLiveVessel,
                LoopStationAnchor.DecideIdentity(new LiveStationIdentity(StationPid, StationGuid, "Test", "test"), new Lookup()));
        }

        [Fact]
        public void SkewRate_IsTheSchedulesAdmissibleRate()
        {
            Assert.Equal(MissionPeriodicity.MaxApproachSkewRate, LoopStationAnchor.MaxApproachSkewRate);
        }

        [Fact]
        public void Smoothstep_HasZeroSlopeAtBothEnds()
        {
            Assert.Equal(0.0, LoopStationAnchor.Smoothstep(0.0));
            Assert.Equal(1.0, LoopStationAnchor.Smoothstep(1.0));
            Assert.Equal(0.5, LoopStationAnchor.Smoothstep(0.5), 12);
            Assert.Equal(0.0, SmoothstepSlope(0.0));
            Assert.Equal(0.0, SmoothstepSlope(1.0));
            Assert.Equal(LoopStationAnchor.SmoothstepPeakSlope, SmoothstepSlope(0.5), 12);
            Assert.Equal(0.0, LoopStationAnchor.Smoothstep(double.NaN));
        }

        [Fact]
        public void PlanDescribe_IsInvariant()
        {
            var prev = System.Threading.Thread.CurrentThread.CurrentCulture;
            try
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
                LoopStationApproachPlan plan = LivePlan();
                plan.HiddenAfterDockMembers = new[] { 4, 5 };
                string text = plan.Describe();
                Assert.Contains("meeting=1000.00", text);
                Assert.Contains("handOverEnd=1100.00", text);
                Assert.Contains("hiddenAfterDock=[4,5]", text);
                Assert.Contains("station=3620499050", text);
            }
            finally
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = prev;
            }
        }

        // ---- The launch's own timeline (the phasing knob's loiter extension) --------------

        // Span start 0, the wrapped rev [100, 200) played twice more (extension 200 s).
        private static GhostPlaybackLogic.LoopApproachTimeline Extended(double nowUT)
            => new GhostPlaybackLogic.LoopApproachTimeline(0.0, nowUT, null,
                new[] { new LoopInsert { AtUT = 100.0, Seconds = 200.0, LapSeconds = 100.0 } });

        [Fact]
        public void Timeline_MapsRecordedInstantsToTheirLastPassAndBack()
        {
            GhostPlaybackLogic.LoopApproachTimeline t = Extended(0.0);
            Assert.Equal(50.0, t.ToTimelineUT(50.0), 9);
            Assert.Equal(300.0, t.ToTimelineUT(100.0), 9);   // the wrapped rev's start, last pass
            Assert.Equal(350.0, t.ToTimelineUT(150.0), 9);
            Assert.Equal(450.0, t.ToTimelineUT(250.0), 9);   // after the run: deferred by the extension
            Assert.True(double.IsNaN(t.ToTimelineUT(double.NaN)));
            foreach (double timeline in new[] { 50.0, 150.0, 250.0, 350.0 })
                Assert.Equal(150.0 - (timeline < 100.0 ? 100.0 : 0.0), t.ToRecordedUT(timeline), 9);
            Assert.Equal(250.0, t.ToRecordedUT(450.0), 9);
            // The recorded timeline is the identity.
            Assert.False(GhostPlaybackLogic.LoopApproachTimeline.Recorded.Active);
            Assert.Equal(123.0, GhostPlaybackLogic.LoopApproachTimeline.Recorded.ToTimelineUT(123.0));
            Assert.Equal(123.0, GhostPlaybackLogic.LoopApproachTimeline.Recorded.ToRecordedUT(123.0));
        }

        [Fact]
        public void Timeline_RampInsideTheWrappedRev_LeadsOnlyOnTheLastPass()
        {
            var plan = new LoopStationApproachPlan
            {
                Mode = StationApproachMode.TimingOnly,
                StationPid = StationPid,
                CarrierIndex = 0,
                RampStartUT = 120.0,
                MeetingUT = 250.0,
                DockUT = 250.0,
            };
            // Recorded 150 on the first pass (timeline 150) and on the last (timeline 350).
            LoopStationApproachFrame first = GhostPlaybackLogic.ComputeStationApproachFrame(plan, 150.0, 2.0, Extended(150.0));
            Assert.Equal(StationApproachStretch.None, first.Stretch);
            Assert.Equal(150.0, first.PositionUT);
            Assert.Equal(0.0, first.SkewSeconds);
            LoopStationApproachFrame last = GhostPlaybackLogic.ComputeStationApproachFrame(plan, 150.0, 2.0, Extended(350.0));
            Assert.Equal(StationApproachStretch.Lead, last.Stretch);
            Assert.True(last.SkewSeconds > 0.0);
            Assert.Equal(150.0 + last.SkewSeconds, last.PositionUT, 9);
            Assert.Equal(0.0, last.WrapSeconds, 9);
            // The recorded axis (no timeline) leads on every pass: the defect this pins.
            Assert.Equal(StationApproachStretch.Lead, LoopStationAnchor.ComputeFrame(plan, 150.0, 2.0).Stretch);
            // Docked when the skewed timeline reaches the dock's last pass (450).
            LoopStationApproachFrame docked = GhostPlaybackLogic.ComputeStationApproachFrame(plan, 248.5, 2.0, Extended(448.5));
            Assert.Equal(StationApproachStretch.Docked, docked.Stretch);
            Assert.Equal(250.0, docked.PositionUT, 9);
        }

        [Fact]
        public void Timeline_SkewedInstantAcrossAWrap_DrawsTheWrappedRevAndShiftsByWholeRevs()
        {
            var plan = new LoopStationApproachPlan
            {
                Mode = StationApproachMode.TimingOnly,
                StationPid = StationPid,
                CarrierIndex = 0,
                RampStartUT = 50.0,
                MeetingUT = 250.0,
                DockUT = 250.0,
            };
            // Timeline 199.5 (recorded 199.5): the skew puts the drawn instant past the wrap at
            // timeline 200, which the clock plays as recorded 100 + the overshoot, never 200 + it
            // (past the run's end).
            LoopStationApproachFrame f = GhostPlaybackLogic.ComputeStationApproachFrame(plan, 199.5, 2.0, Extended(199.5));
            Assert.Equal(StationApproachStretch.Lead, f.Stretch);
            Assert.True(199.5 + f.SkewSeconds > 200.0);
            Assert.Equal(100.0 + (199.5 + f.SkewSeconds - 200.0), f.PositionUT, 9);
            Assert.Equal(-100.0, f.WrapSeconds, 9);
            f.KnobShiftSeconds = 7.0;
            Assert.Equal(7.0 - f.SkewSeconds + 100.0, f.BodyFixedShiftSeconds, 9);
        }
    }
}
