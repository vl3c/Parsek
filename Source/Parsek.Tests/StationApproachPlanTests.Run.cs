using System.Collections.Generic;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    // The approach run (fable review R1, 2026-12-12): the recorder closes the foreign-anchored
    // Relative section at every environment change, so one approach to the station is stored as
    // several pieces in a row (LSD-1's carrier has four: a braking burn and its seams). The plan
    // meets at the FIRST piece's start and the hand-over / final read frames and the body-fixed
    // shadow across the whole run. Also the link-aware dock and section match (review D4).
    public partial class StationApproachPlanTests
    {
        private static TrackSection Piece(double start, double end, double firstFrame, double lastFrame,
            double fromX, double toX, int frames = 5, bool shadow = true, uint anchorPid = StationMeetingDiagnosticTests.StationPid)
        {
            var rel = new List<TrajectoryPoint>();
            var bf = new List<TrajectoryPoint>();
            for (int k = 0; k < frames; k++)
            {
                double f = frames == 1 ? 0.0 : (double)k / (frames - 1);
                double ut = firstFrame + (lastFrame - firstFrame) * f;
                double x = fromX + (toX - fromX) * f;
                rel.Add(Offset(ut, x, 0.0));
                bf.Add(Offset(ut, x, 0.0));
            }
            return new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                anchorVesselId = anchorPid,
                startUT = start,
                endUT = end,
                frames = rel,
                bodyFixedFrames = shadow ? bf : new List<TrajectoryPoint>(),
            };
        }

        private static void SetForeignAnchor(Recording chaser, uint pid, string guid, double firstUT)
        {
            chaser.ForeignAnchors = new List<ForeignAnchorRecord>
            {
                new ForeignAnchorRecord { Pid = pid, Guid = guid, Name = "Station", FirstUT = firstUT },
            };
        }

        // catches: the plan anchoring on the LAST station-relative piece (the review's case: a
        // braking burn 10 s before the dock), which squeezes the whole correction into the last
        // seconds; and a short last piece (one sample, no shadow) refusing the live approach.
        [Fact]
        public void Plan_SplitApproach_MeetsAtTheFirstPieceOfTheRun()
        {
            RecordingTree tree = StationMeetingDiagnosticTests.DockTree(
                StationMeetingDiagnosticTests.StationElements(), out List<Recording> committed);
            Recording chaser = committed[0];
            // [150, 190] coast, [190, 200] the braking burn to the dock.
            chaser.TrackSections.Add(Piece(150.0, 190.0, 150.0, 190.0, 3000.0, 400.0));
            chaser.TrackSections.Add(Piece(190.0, 200.0, 190.0, 200.0, 400.0, 2.0));
            SetForeignAnchor(chaser, StationMeetingDiagnosticTests.StationPid, StationMeetingDiagnosticTests.StationGuid, 150.0);
            var windows = StationMeetingDiagnosticTests.Windows((0, 100.0, 200.0), (1, 200.0, 300.0));

            LoopStationApproachPlan plan = StationApproachPlanBuilder.TryBuild(
                Locked(), tree, windows, committed, StationLockedSchedule(), out _);

            Assert.NotNull(plan);
            Assert.Equal(StationApproachMode.LiveApproach, plan.Mode);
            Assert.Equal(1, plan.SectionIndex);
            Assert.Equal(2, plan.LastSectionIndex);
            Assert.Equal(150.0, plan.MeetingUT, 9);
            Assert.Equal(150.0, plan.SectionStartUT, 9);
            Assert.Equal(200.0, plan.SectionEndUT, 9);
            Assert.Equal(100.0, plan.RampStartUT, 9);
            // The hand-over reads the run's frames: the range falls under 200 m in the second
            // piece (400 m at 190, 2 m at 200), so it ends there, not at the first piece's end.
            Assert.InRange(plan.HandOverEndUT, 190.0, 200.0);
            Assert.Contains("section=1..2", plan.Describe());

            // A one-sample last piece with no shadow: the run as a whole still carries it.
            chaser.TrackSections[2] = Piece(190.0, 200.0, 200.0, 200.0, 2.0, 2.0, frames: 1, shadow: false);
            LoopStationApproachPlan shortLast = StationApproachPlanBuilder.TryBuild(
                Locked(), tree, windows, committed, StationLockedSchedule(), out string reason);
            Assert.True(shortLast != null, reason);
            Assert.Equal(StationApproachMode.LiveApproach, shortLast.Mode);
            Assert.Equal(150.0, shortLast.MeetingUT, 9);
            Assert.Equal(2, shortLast.LastSectionIndex);
        }

        // catches: a run walked back across a real gap (two separate approaches) or across a
        // section anchored to another vessel.
        [Fact]
        public void Plan_RunStopsAtAGapOrAnotherAnchor()
        {
            RecordingTree tree = StationMeetingDiagnosticTests.DockTree(
                StationMeetingDiagnosticTests.StationElements(), out List<Recording> committed);
            Recording chaser = committed[0];
            chaser.TrackSections.Add(Piece(120.0, 150.0, 120.0, 150.0, 5000.0, 3000.0));
            chaser.TrackSections.Add(Piece(160.0, 200.0, 160.0, 200.0, 3000.0, 2.0));
            SetForeignAnchor(chaser, StationMeetingDiagnosticTests.StationPid, StationMeetingDiagnosticTests.StationGuid, 120.0);
            var windows = StationMeetingDiagnosticTests.Windows((0, 100.0, 200.0), (1, 200.0, 300.0));

            Assert.True(StationApproachPlanBuilder.FindApproachRun(
                chaser, windows[0], StationMeetingDiagnosticTests.StationPid, StationMeetingDiagnosticTests.StationGuid,
                200.0, out int first, out int last));
            Assert.Equal(2, first);
            Assert.Equal(2, last);

            // Close the gap to the tolerance: one run.
            chaser.TrackSections[1] = Piece(120.0, 159.5, 120.0, 159.5, 5000.0, 3000.0);
            Assert.True(StationApproachPlanBuilder.FindApproachRun(
                chaser, windows[0], StationMeetingDiagnosticTests.StationPid, StationMeetingDiagnosticTests.StationGuid,
                200.0, out first, out last));
            Assert.Equal(1, first);
            Assert.Equal(2, last);

            // The earlier piece anchored to another vessel: not part of the run.
            chaser.TrackSections[1] = Piece(120.0, 160.0, 120.0, 160.0, 5000.0, 3000.0, anchorPid: 4242u);
            Assert.True(StationApproachPlanBuilder.FindApproachRun(
                chaser, windows[0], StationMeetingDiagnosticTests.StationPid, StationMeetingDiagnosticTests.StationGuid,
                200.0, out first, out last));
            Assert.Equal(2, first);

            // A run piece that starts before the member window: the meeting would be the window
            // start, which leaves no lead stretch (the ramp never starts before the member's own
            // window). The plan keeps its hand-over onto the station and takes no skew.
            var late = StationMeetingDiagnosticTests.Windows((0, 170.0, 200.0), (1, 200.0, 300.0));
            Assert.True(StationApproachPlanBuilder.FindApproachRun(
                chaser, late[0], StationMeetingDiagnosticTests.StationPid, StationMeetingDiagnosticTests.StationGuid,
                200.0, out first, out last));
            Assert.Equal(2, first);
            LoopStationApproachPlan plan = StationApproachPlanBuilder.TryBuild(
                Locked(), tree, late, committed, StationLockedSchedule(), out string lateReason);
            Assert.True(plan != null, lateReason);
            Assert.Equal(170.0, plan.MeetingUT, 9);
            Assert.Equal(170.0, plan.RampStartUT, 9);
            Assert.True(plan.IsSameApproach(plan));
            Assert.Equal(new[] { 1 }, plan.HiddenAfterDockMembers);
            LoopStationApproachFrame start = LoopStationAnchor.ComputeFrame(plan, 170.0, 4.0);
            Assert.Equal(StationApproachStretch.HandOver, start.Stretch);
            Assert.Equal(170.0, start.PositionUT, 9);
            Assert.Equal(0.0, start.Weight, 9);
            Assert.True(start.LeftoverClamped);
            LoopStationApproachFrame end = LoopStationAnchor.ComputeFrame(plan, 200.0, 4.0);
            Assert.Equal(200.0, end.PositionUT, 9);
            Assert.Equal(1.0, end.Weight, 9);

            // The lock reads that from the recording: no lead, and how long the ship was close.
            double final = StationApproachPlanBuilder.ReadFinalSeconds(
                new StationMeetingCandidate
                {
                    Carrier = chaser, UT = 200.0, StationPid = StationMeetingDiagnosticTests.StationPid,
                    StationGuid = StationMeetingDiagnosticTests.StationGuid,
                }, late, committed, out bool hasNoLead);
            Assert.True(hasNoLead);
            Assert.InRange(final, 0.001, 30.0);
        }

        // catches: the run walk reaching back into a piece that starts at or before the carrier's
        // window (a recording that begins mid-approach): the meeting would be the window start,
        // no lead stretch, and the plan the last-piece rule used to build would be refused (clean
        // review of the R1 fix, 2026-12-12). The run keeps the later piece instead.
        [Fact]
        public void Plan_CarrierStartingMidApproach_RunKeepsThePiecesInsideItsWindow()
        {
            RecordingTree tree = StationMeetingDiagnosticTests.DockTree(
                StationMeetingDiagnosticTests.StationElements(), out List<Recording> committed);
            Recording chaser = committed[0];
            chaser.TrackSections.Add(Piece(150.0, 190.0, 150.0, 190.0, 3000.0, 400.0));
            chaser.TrackSections.Add(Piece(190.0, 200.0, 190.0, 200.0, 400.0, 2.0));
            SetForeignAnchor(chaser, StationMeetingDiagnosticTests.StationPid, StationMeetingDiagnosticTests.StationGuid, 150.0);
            var windows = StationMeetingDiagnosticTests.Windows((0, 160.0, 200.0), (1, 200.0, 300.0));

            Assert.True(StationApproachPlanBuilder.FindApproachRun(
                chaser, windows[0], StationMeetingDiagnosticTests.StationPid, StationMeetingDiagnosticTests.StationGuid,
                200.0, out int first, out int last));
            Assert.Equal(2, first);
            Assert.Equal(2, last);

            LoopStationApproachPlan plan = StationApproachPlanBuilder.TryBuild(
                Locked(), tree, windows, committed, StationLockedSchedule(), out string reason);
            Assert.True(plan != null, reason);
            Assert.Equal(StationApproachMode.LiveApproach, plan.Mode);
            Assert.Equal(190.0, plan.MeetingUT, 9);
            Assert.Equal(160.0, plan.RampStartUT, 9);
        }

        // catches: the plan builder matching the dock and the run pieces by pid / guid equality
        // while the lock is link-aware (review D4): a station re-keyed by an undock (new pid and
        // guid, joined to the recorded one by a link row) locks, and the plan then found no dock.
        [Fact]
        public void Plan_ReKeyedStation_MatchesTheDockAndTheRunThroughTheLink()
        {
            VesselNameStore.ResetForTesting();
            try
            {
                Recording a = StationMeetingDiagnosticTests.Leg("a", StationMeetingDiagnosticTests.ChaserPid, 100.0, 200.0);
                a.TrackSections.Add(Piece(150.0, 200.0, 150.0, 200.0, 3000.0, 2.0,
                    anchorPid: LiveStationIdentityTests.LivePid));
                SetForeignAnchor(a, LiveStationIdentityTests.LivePid, LiveStationIdentityTests.LiveGuid, 150.0);
                Recording b = StationMeetingDiagnosticTests.Leg("b", LiveStationIdentityTests.LivePid, 200.0, 300.0,
                    LiveStationIdentityTests.LiveGuid);
                var tree = new RecordingTree { Id = "t1", RootRecordingId = "a" };
                tree.Recordings["a"] = a;
                tree.Recordings["b"] = b;
                tree.BranchPoints.Add(StationMeetingDiagnosticTests.Dock(
                    "bp1", "a", "b", 200.0, LiveStationIdentityTests.LivePid, LiveStationIdentityTests.LiveGuid));
                var committed = new List<Recording> { a, b };
                var windows = StationMeetingDiagnosticTests.Windows((0, 100.0, 200.0), (1, 200.0, 300.0));
                StationLockResult lockOnRecorded = Locked(guid: LiveStationIdentityTests.RecordedGuid);
                lockOnRecorded.Candidate.StationPid = LiveStationIdentityTests.RecordedPid;

                // No link row: two different vessels, no dock with the locked station.
                VesselNameStore.EnsureLaunchIdentityLinkRuleInstalled();
                Assert.Null(StationApproachPlanBuilder.TryBuild(
                    lockOnRecorded, tree, windows, committed, StationLockedSchedule(), out string r0));
                Assert.Contains("no Dock branch point", r0);

                // The undock link row joins them: the dock and the station-relative run match.
                LiveStationIdentityTests.AddFixtureUndockLink();
                LoopStationApproachPlan plan = StationApproachPlanBuilder.TryBuild(
                    lockOnRecorded, tree, windows, committed, StationLockedSchedule(), out string r1);
                Assert.True(plan != null, r1);
                Assert.Equal(StationApproachMode.LiveApproach, plan.Mode);
                Assert.Equal(LiveStationIdentityTests.RecordedPid, plan.StationPid);
                Assert.Equal(LiveStationIdentityTests.RecordedGuid, plan.StationGuid);
                Assert.Equal(150.0, plan.MeetingUT, 9);
                Assert.Equal("Station", plan.StationName);
            }
            finally
            {
                VesselNameStore.ResetForTesting();
                VesselNameStore.EnsureLaunchIdentityLinkRuleInstalled();
            }
        }

        // catches: the lock's lead (the schedule tolerance) read over earlier members while the
        // approach's ramp is cut at the docking member's own window, so the tolerance admitted a
        // leftover the shorter ramp cannot absorb (review R2, every caller).
        [Fact]
        public void LockLead_IsCutAtTheDockingMembersWindow()
        {
            RecordingTree tree = StationMeetingDiagnosticTests.DockTree(
                StationMeetingDiagnosticTests.StationElements(), out List<Recording> committed);
            List<StationMeetingCandidate> docks = StationMeetingDiagnostic.FindForeignDocks(
                tree, StationMeetingDiagnosticTests.Windows((0, 100.0, 200.0), (1, 200.0, 300.0)), committed);
            Assert.Single(docks);
            StationMeetingCandidate candidate = Locked().Candidate;

            var windows = StationMeetingDiagnosticTests.Windows((0, 150.0, 200.0), (1, 200.0, 300.0));
            Assert.Equal(50.0, StationPhaseLock.ClipLeadToCarrierWindow(500.0, 200.0, candidate, docks, windows, committed), 9);
            Assert.Equal(40.0, StationPhaseLock.ClipLeadToCarrierWindow(40.0, 200.0, candidate, docks, windows, committed), 9);
            Assert.True(double.IsNaN(StationPhaseLock.ClipLeadToCarrierWindow(double.NaN, 200.0, candidate, docks, windows, committed)));
            // Another station: no dock of it, the lead is unchanged.
            candidate.StationPid = 5u;
            candidate.StationGuid = "ffff0000ffff0000ffff0000ffff0000";
            Assert.Equal(500.0, StationPhaseLock.ClipLeadToCarrierWindow(500.0, 200.0, candidate, docks, windows, committed), 9);
        }

        // catches: the lock meeting the station outside the docking member's window (an earlier pass
        // by an earlier chain piece, or the piece an undock put in the tree) and keeping the lead of
        // THAT meeting, so the schedule took launches the docking ship's short ramp cannot absorb.
        // The lead is then cut at the docking member's own meeting, the one the plan ramps to.
        [Fact]
        public void LockLead_MeetingOutsideTheDockingMembersWindow_IsCutAtItsOwnMeeting()
        {
            RecordingTree tree = StationMeetingDiagnosticTests.DockTree(
                StationMeetingDiagnosticTests.StationElements(), out List<Recording> committed);
            var windows = StationMeetingDiagnosticTests.Windows((0, 150.0, 200.0), (1, 200.0, 300.0));
            List<StationMeetingCandidate> docks = StationMeetingDiagnostic.FindForeignDocks(tree, windows, committed);
            StationMeetingCandidate candidate = Locked().Candidate;
            double Clip(double lead, double meetingUT) => StationPhaseLock.ClipLeadToCarrierWindow(
                lead, meetingUT, candidate, docks, windows, committed);

            // Timing only: the docking member meets the station at its dock, 50 s into its window.
            Assert.Equal(50.0, Clip(500.0, 120.0), 9);
            Assert.Equal(50.0, Clip(500.0, 260.0), 9);
            Assert.Equal(40.0, Clip(40.0, 120.0), 9);

            // A live approach meets it where its run starts, 20 s in, and the plan ramps the same 20 s.
            committed[0].TrackSections.Add(Piece(170.0, 200.0, 170.0, 200.0, 3000.0, 2.0));
            SetForeignAnchor(committed[0], StationMeetingDiagnosticTests.StationPid, StationMeetingDiagnosticTests.StationGuid, 170.0);
            foreach (double meetingUT in new[] { 120.0, 260.0 })
            {
                double lead = Clip(500.0, meetingUT);
                Assert.Equal(20.0, lead, 9);
                LoopStationApproachPlan plan = StationApproachPlanBuilder.TryBuild(
                    Locked(lead), tree, windows, committed, StationLockedSchedule(), out string reason);
                Assert.True(plan != null, reason);
                Assert.Equal(lead, plan.MeetingUT - plan.RampStartUT, 9);
            }
        }

        // ------------------------------------------------------------------
        // The run readers
        // ------------------------------------------------------------------

        private static List<TrackSection> SplitRun()
            => new List<TrackSection>
            {
                // 0: an Absolute stretch before the run.
                new TrackSection { referenceFrame = ReferenceFrame.Absolute, startUT = 1000.0, endUT = 1100.0 },
                // 1: [1100, 1150], frames 1100..1150, 600 m -> 300 m.
                Piece(1100.0, 1150.0, 1100.0, 1150.0, 600.0, 300.0, frames: 6),
                // 2: [1150, 1160], its own frames stop 0.12 s short of its end.
                Piece(1150.0, 1160.0, 1150.0, 1159.88, 300.0, 200.0, frames: 3),
                // 3: [1160, 1199.5], frames start at the previous piece's last sample.
                Piece(1160.0, 1199.5, 1159.88, 1199.5, 200.0, 2.0, frames: 9),
            };

        [Fact]
        public void RunReaders_ReadAcrossThePieces()
        {
            List<TrackSection> s = SplitRun();
            Assert.Equal(1, LoopStationAnchor.ResolveRunSectionAt(s, 1, 3, 1090.0));
            Assert.Equal(1, LoopStationAnchor.ResolveRunSectionAt(s, 1, 3, 1149.9));
            Assert.Equal(2, LoopStationAnchor.ResolveRunSectionAt(s, 1, 3, 1150.0));
            Assert.Equal(2, LoopStationAnchor.ResolveRunSectionAt(s, 1, 3, 1159.95));
            Assert.Equal(3, LoopStationAnchor.ResolveRunSectionAt(s, 1, 3, 1180.0));
            Assert.Equal(3, LoopStationAnchor.ResolveRunSectionAt(s, 1, 3, 1200.0));
            Assert.Equal(-1, LoopStationAnchor.ResolveRunSectionAt(s, 1, 4, 1180.0));

            // The shadow: piece 2 stops at 1159.88; 1159.95 is carried by piece 3's shadow.
            Assert.True(LoopStationAnchor.TryResolveRunBodyFixedSample(s, 1, 3, 1159.95, out int idx, out double ut));
            Assert.Equal(3, idx);
            Assert.Equal(1159.95, ut, 9);
            Assert.True(LoopStationAnchor.TryResolveRunBodyFixedSample(s, 1, 3, 1120.0, out idx, out ut));
            Assert.Equal(1, idx);
            // Past the run (a final frame up to the dock): the last sample.
            Assert.True(LoopStationAnchor.TryResolveRunBodyFixedSample(s, 1, 3, 1199.9, out idx, out ut));
            Assert.Equal(3, idx);
            Assert.Equal(1199.5, ut, 9);
            // Before the run: the first sample.
            Assert.True(LoopStationAnchor.TryResolveRunBodyFixedSample(s, 1, 3, 1050.0, out idx, out ut));
            Assert.Equal(1, idx);
            Assert.Equal(1100.0, ut, 9);

            // The offset follows the run without a step at a seam.
            Assert.True(LoopStationAnchor.TryInterpolateRunOffset(s, 1, 3, 1150.0, out Vector3d at1150, out _));
            Assert.Equal(300.0, at1150.x, 6);
            Assert.True(LoopStationAnchor.TryInterpolateRunOffset(s, 1, 3, 1180.0, out Vector3d at1180, out _));
            Assert.True(at1180.x < 200.0 && at1180.x > 2.0);
            double maxStep = 0.0;
            Vector3d prev = Vector3d.zero;
            bool havePrev = false;
            for (double t = 1100.0; t <= 1199.5; t += 0.01)
            {
                Assert.True(LoopStationAnchor.TryInterpolateRunOffset(s, 1, 3, t, out Vector3d o, out _));
                if (havePrev)
                    maxStep = System.Math.Max(maxStep, (o - prev).magnitude);
                prev = o;
                havePrev = true;
            }
            // The fastest recorded closing is 25 m/s (piece 3): 0.25 m per 0.01 s step.
            Assert.True(maxStep < 0.3, "offset step " + maxStep.ToString("R"));

            // A real gap between two pieces' frames: linear across it.
            List<TrackSection> gap = SplitRun();
            gap[3] = Piece(1160.0, 1199.5, 1161.88, 1199.5, 100.0, 2.0, frames: 9);
            Assert.True(LoopStationAnchor.TryInterpolateRunOffset(gap, 1, 3, 1160.88, out Vector3d mid, out _));
            Assert.Equal(150.0, mid.x, 6);

            // Frames collected in time order, each shared boundary sample once (1150 and 1159.88).
            List<TrajectoryPoint> all = LoopStationAnchor.CollectRunFrames(s, 1, 3);
            Assert.Equal(6 + 2 + 8, all.Count);
            for (int i = 1; i < all.Count; i++)
                Assert.True(all[i].ut > all[i - 1].ut);
        }

        [Fact]
        public void ApproachTarget_ResolvesThePieceOfTheRun()
        {
            MockTrajectory carrier = Traj("carrier", 1000.0, 1200.0);
            carrier.TrackSections = SplitRun();
            var frame = new LoopStationApproachFrame
            {
                Stretch = StationApproachStretch.HandOver, SectionIndex = 1, LastSectionIndex = 3,
                DockUT = 1200.0, Weight = 0.5,
            };
            Assert.True(GhostPlaybackEngine.TryResolveStationApproachTarget(carrier, frame, 1120.0, false, out var t));
            Assert.Equal(1, t.SectionIndex);
            Assert.True(GhostPlaybackEngine.TryResolveStationApproachTarget(carrier, frame, 1155.0, false, out t));
            Assert.Equal(2, t.SectionIndex);
            Assert.True(GhostPlaybackEngine.TryResolveStationApproachTarget(carrier, frame, 1190.0, false, out t));
            Assert.Equal(3, t.SectionIndex);
            frame.Stretch = StationApproachStretch.Final;
            Assert.True(GhostPlaybackEngine.TryResolveStationApproachTarget(carrier, frame, 1199.9, false, out t));
            Assert.Equal(3, t.SectionIndex);
            Assert.False(GhostPlaybackEngine.TryResolveStationApproachTarget(carrier, frame, 1199.9, true, out _));
            Assert.False(GhostPlaybackEngine.TryResolveStationApproachTarget(carrier, frame, 1099.0, false, out _));
            // A one-section frame (LastSectionIndex unset) keeps the single-section reading.
            frame.LastSectionIndex = -1;
            Assert.True(GhostPlaybackEngine.TryResolveStationApproachTarget(carrier, frame, 1155.0, false, out _));
            Assert.False(GhostPlaybackEngine.TryResolveStationApproachTarget(carrier, frame, 1155.0, true, out _));
        }

        // catches: hand-over / final frames in a later piece of the run falling off the station
        // approach route (the dispatch matched only the plan's one section index), so the ghost
        // left the live station for its recorded track there.
        [Fact]
        public void SplitApproach_HandOverAndFinal_StayOnTheLiveStationInEveryPiece()
        {
            var positioner = new FakeStationPositioner { LiveStationPosition = new Vector3d(500.0, 0.0, 0.0) };
            LoopStationApproachPlan plan = EnginePlan();
            plan.SectionIndex = 1;
            plan.LastSectionIndex = 3;
            plan.SectionEndUT = 1199.5;
            Assert.True(UnitSet(BiasedSchedule(), plan).TryGetUnitForMember(0, out GhostPlaybackLogic.LoopUnit unit));
            GhostPlaybackEngine engine = NewEngine(positioner, UnitSet(BiasedSchedule(), plan));
            MockTrajectory carrier = Traj("carrier", 1000.0, 1200.0);
            carrier.TrackSections = SplitRun();

            Assert.True(DrawCarrier(engine, carrier, unit, 1120.0, out LoopStationApproachFrame handOver));
            Assert.Equal(StationApproachStretch.HandOver, handOver.Stretch);
            Assert.True(DrawCarrier(engine, carrier, unit, 1153.0, out LoopStationApproachFrame inPiece2));
            Assert.Equal(StationApproachStretch.Final, inPiece2.Stretch);
            Assert.True(DrawCarrier(engine, carrier, unit, 1185.0, out LoopStationApproachFrame inPiece3));
            Assert.Equal(StationApproachStretch.Final, inPiece3.Stretch);
            Assert.True(DrawCarrier(engine, carrier, unit, 1199.9, out LoopStationApproachFrame atDock));

            Assert.Equal(new[] { 1, 2, 3, 3 }, positioner.DrawSections.ToArray());
            Vector3d port = positioner.LiveStationPosition + new Vector3d(2.0, 0.0, 0.0);
            Assert.True((positioner.DrawnPosition - port).magnitude < 1e-6,
                "drawn " + positioner.DrawnPosition + " port " + port);
        }
    }
}
