using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The far-watch rules built after step 4 (design-far-watch.md 19.4): the ended ghost's
    /// spawn takes the focus (item 17), loop copies on the W list and in the follow (items 30, 31), the
    /// camera at the lost ship's place (7.6), the drone's attitude (6.3 step 5) and the stock
    /// panels (12.1).
    /// </summary>
    public class FarWatchGapDecisionTests
    {
        // catches: the drone never taking the ghost's attitude (navball reads the drone), or a
        // hidden ghost's stale transform being written as if drawn.
        [Theory]
        [InlineData(true, false, (int)FarWatchDroneAttitudeSource.Ghost)]
        [InlineData(true, true, (int)FarWatchDroneAttitudeSource.Ghost)]
        [InlineData(false, true, (int)FarWatchDroneAttitudeSource.Held)]
        [InlineData(false, false, (int)FarWatchDroneAttitudeSource.None)]
        public void AttitudeSource_GhostWhenDrawn_ElseHeld(bool drawn, bool before, int want)
        {
            Assert.Equal((FarWatchDroneAttitudeSource)want, FarWatchGapDecisions.ChooseDroneAttitudeSource(drawn, before));
        }

        // catches: an older loop copy followed on the newest copy's trajectory (item 30), or a
        // hold between copies following the newest copy at once.
        [Theory]
        [InlineData(-1, 4, true, false, (int)FarWatchFollowSource.Trajectory)]
        [InlineData(-1, -1, false, false, (int)FarWatchFollowSource.Trajectory)]
        [InlineData(4, 4, true, false, (int)FarWatchFollowSource.Trajectory)]
        [InlineData(3, 4, true, false, (int)FarWatchFollowSource.DrawnCopy)]
        [InlineData(3, 4, false, false, (int)FarWatchFollowSource.HoldLast)]
        [InlineData(-2, 4, true, false, (int)FarWatchFollowSource.HoldLast)]
        [InlineData(-2, 4, true, true, (int)FarWatchFollowSource.HoldLast)]
        [InlineData(3, -1, true, false, (int)FarWatchFollowSource.Trajectory)]
        [InlineData(3, 4, false, true, (int)FarWatchFollowSource.Trajectory)]
        [InlineData(3, 4, true, true, (int)FarWatchFollowSource.Trajectory)]
        public void FollowSource_OlderCopyDrawn_HoldWritesNothing(long watched, long slot, bool drawn, bool ownClock, int want)
        {
            Assert.Equal((FarWatchFollowSource)want, FarWatchGapDecisions.ChooseFollowSource(watched, slot, drawn, ownClock));
        }

        // catches: ruling 2026-11-28 14:39Z, the watch ending with WatchExit while a copy of the
        // mission flies far from the camera; a near copy followed by the drone instead of the near
        // watch; or a hand-back on no reading.
        [Theory]
        [InlineData(false, true, true, true, 1000.0, (int)FarWatchMissionCopyStep.NotFarWatch)]
        [InlineData(true, false, false, true, 1000.0, (int)FarWatchMissionCopyStep.NoCopyFlying)]
        [InlineData(true, true, false, true, 1000.0, (int)FarWatchMissionCopyStep.NoCopyFlying)]
        [InlineData(true, true, true, true, double.NaN, (int)FarWatchMissionCopyStep.NoCopyFlying)]
        [InlineData(true, true, true, true, 149000.0, (int)FarWatchMissionCopyStep.HandBackNear)]
        [InlineData(true, true, true, true, 151000.0, (int)FarWatchMissionCopyStep.FollowFar)]
        [InlineData(true, true, true, false, 1000.0, (int)FarWatchMissionCopyStep.FollowFar)]
        public void MissionCopyAfterHold_NearHandsBack_FarFollows(bool following, bool flying, bool resolved,
            bool onShipBody, double dist, int want)
        {
            Assert.Equal((FarWatchMissionCopyStep)want,
                FarWatchGapDecisions.DecideMissionCopyAfterHold(following, flying, resolved, onShipBody, dist));
        }

        [Fact]
        public void CopyFlying_InsideTheMemberWindow()
        {
            Assert.True(FarWatchGapDecisions.IsCopyFlying(15.0, 10.0, 20.0, false));
            Assert.True(FarWatchGapDecisions.IsCopyFlying(10.0, 10.0, 20.0, false));
            Assert.False(FarWatchGapDecisions.IsCopyFlying(20.5, 10.0, 20.0, false));
            Assert.False(FarWatchGapDecisions.IsCopyFlying(double.NaN, 10.0, 20.0, false));
            Assert.False(FarWatchGapDecisions.IsCopyFlying(15.0, 20.0, 20.0, false));
        }

        // catches: FW-31 (todo FAR-WATCH-MISSION-COPY-WATCH-EXITS), a mission waiting for its next
        // launch (span clock pinned at the span end, the member's own end UT) read as a flying
        // copy, so the far watch re-entered watch mode on a ghost the engine had just destroyed
        // and the failed entry ended the watch.
        [Fact]
        public void CopyFlying_NeverWhileTheMissionWaitsForItsNextLaunch()
        {
            Assert.True(FarWatchGapDecisions.IsCopyFlying(20.0, 10.0, 20.0, false));
            Assert.False(FarWatchGapDecisions.IsCopyFlying(20.0, 10.0, 20.0, true));
            Assert.False(FarWatchGapDecisions.IsCopyFlying(15.0, 10.0, 20.0, true));
            Assert.Equal(FarWatchMissionCopyStep.NoCopyFlying,
                FarWatchGapDecisions.DecideMissionCopyAfterHold(true,
                    FarWatchGapDecisions.IsCopyFlying(432.87, 423.79, 432.87, true),
                    false, true, double.NaN));
        }

        // catches: the mission copy step dropping the between-launches flag again (the clock
        // alone reads the wait as flying).
        [Fact]
        public void MissionCopyAfterHold_ReadsTheBetweenLaunchesFlag()
        {
            string root = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", ".."));
            string src = SourceScanText.StripCSharpComments(SourceScanText.ReadSourceText(Path.Combine(root, "Source", "Parsek", "Controllers",
                "FarWatchController.Gaps.cs")));
            int start = src.IndexOf("private void UpdateMissionCopyAfterHold()", StringComparison.Ordinal);
            Assert.True(start >= 0);
            int end = src.IndexOf("switch (step)", start, StringComparison.Ordinal);
            string body = src.Substring(start, end - start);
            Assert.Contains("host.IsMissionBetweenLaunchesForFarWatch(root, rec, ut)", body);
            Assert.Contains("IsCopyFlying(loopUT, rec.StartUT, rec.EndUT, betweenLaunches)", body);
            Assert.Contains("betweenLaunches={6}", body);
        }

        // catches: an older copy sampled twice in one frame (zero velocity) or across an
        // origin shift its transform has not caught up with.
        [Fact]
        public void DrawnSample_OncePerFrame()
        {
            Assert.True(FarWatchGapDecisions.TakeDrawnSample(-1, 10));
            Assert.False(FarWatchGapDecisions.TakeDrawnSample(10, 10));
            Assert.True(FarWatchGapDecisions.TakeDrawnSample(10, 11));
        }

        [Theory]
        [InlineData(-1, 5, 5)]
        [InlineData(3, 5, 3)]
        [InlineData(-2, 5, -2)]
        [InlineData(-1, -1, -1)]
        public void EffectiveFollowCycle_WatchedOverSlot(long watched, long slot, long want)
        {
            Assert.Equal(want, FarWatchGapDecisions.EffectiveFollowCycle(watched, slot));
        }

        // catches: item 31, a same-index copy change keeping the finite-difference sample that
        // spans the jump; or a hold start / end re-seeding on its own.
        [Theory]
        [InlineData(long.MinValue, 3, false)]
        [InlineData(3, 3, false)]
        [InlineData(3, 4, true)]
        [InlineData(3, -2, false)]
        [InlineData(-2, 4, false)]
        [InlineData(-1, 4, true)]
        public void FollowCycleChanged_OnlyBetweenCopies(long prev, long now, bool want)
        {
            Assert.Equal(want, FarWatchGapDecisions.FollowCycleChanged(prev, now));
        }

        // catches: W in a far watch skipping a newer copy of the mission because it is far
        // from the camera (owner ruling 2026-11-28 14:38Z), or offering an older one.
        [Theory]
        [InlineData(true, true, 5, 3, true)]
        [InlineData(true, true, 3, 3, false)]
        [InlineData(true, true, 2, 3, false)]
        [InlineData(false, true, 5, 3, false)]
        [InlineData(true, false, 5, 3, false)]
        [InlineData(true, true, 5, -1, false)]
        public void NewerMissionCopy_IsNextOnWInAFarWatch(bool following, bool resolved, long newest, long watched, bool want)
        {
            Assert.Equal(want, FarWatchGapDecisions.IsNewerMissionCopyForW(following, resolved, newest, watched));
        }

        // catches: item 17, the end spawn of the followed ghost ending by the watch exit's
        // hand-back instead of the switch to the spawn; or the hold firing for another recording.
        [Fact]
        public void EndSpawnHold_OnlyForTheFollowedRecordingInFollowing()
        {
            Assert.True(FarWatchGapDecisions.ShouldHoldForEndSpawn(FarWatchState.Following, true, "a", "a"));
            Assert.False(FarWatchGapDecisions.ShouldHoldForEndSpawn(FarWatchState.Following, true, "a", "b"));
            Assert.False(FarWatchGapDecisions.ShouldHoldForEndSpawn(FarWatchState.Following, false, "a", "a"));
            Assert.False(FarWatchGapDecisions.ShouldHoldForEndSpawn(FarWatchState.HandoverBack, true, "a", "a"));
            Assert.False(FarWatchGapDecisions.ShouldHoldForEndSpawn(FarWatchState.Following, true, null, null));
            Assert.False(FarWatchGapDecisions.ShouldHoldForEndSpawn(FarWatchState.Following, true, "", ""));
        }

        // catches: todo FAR-WATCH-END-SPAWN-ORBIT-HOLD, an orbital end held body-fixed (the
        // drone co-rotates away from the vessel spawned on its orbit and the switch falls back),
        // or a surface end left coasting on a Kepler arc into the terrain; an unknown ending
        // must keep the body-fixed hold.
        [Theory]
        [InlineData((int)TerminalState.Landed, (int)FarWatchEndSpawnHold.BodyFixed)]
        [InlineData((int)TerminalState.Splashed, (int)FarWatchEndSpawnHold.BodyFixed)]
        [InlineData((int)TerminalState.Orbiting, (int)FarWatchEndSpawnHold.Inertial)]
        [InlineData((int)TerminalState.SubOrbital, (int)FarWatchEndSpawnHold.Inertial)]
        [InlineData((int)TerminalState.Docked, (int)FarWatchEndSpawnHold.Inertial)]
        [InlineData(-1, (int)FarWatchEndSpawnHold.BodyFixed)]
        public void EndSpawnHold_BodyFixedOnTheSurface_ElseInertial(int terminal, int want)
        {
            TerminalState? t = terminal < 0 ? (TerminalState?)null : (TerminalState)terminal;
            Assert.Equal((FarWatchEndSpawnHold)want, FarWatchGapDecisions.ChooseEndSpawnHold(t));
        }

        // catches: the hold line FW-16 pins losing a field, or printing the mode in another form.
        [Fact]
        public void EndSpawnHoldLine_NamesModeTerminalRecordingAndBody()
        {
            Assert.Equal("end spawn pending: drone hold=Inertial terminal=Orbiting rec=#3 id=rec_a body=Kerbin",
                FarWatchGapDecisions.FormatEndSpawnHoldLine(FarWatchEndSpawnHold.Inertial, TerminalState.Orbiting,
                    3, "rec_a", "Kerbin"));
            Assert.Equal("end spawn pending: drone hold=BodyFixed terminal=none rec=#0 id=(null) body=(none)",
                FarWatchGapDecisions.FormatEndSpawnHoldLine(FarWatchEndSpawnHold.BodyFixed, null, 0, null, null));
        }

        // catches: FW-15, the follow resolving a target past the recording's end (the positioner's
        // after-end clamp to the last flat point, 1,638 km from where the ghost ended), or a hold
        // taken while the clock is still inside the recording (its last instant included).
        [Theory]
        [InlineData(2348.60, 100.0, 2348.55, true)]
        [InlineData(2348.55, 100.0, 2348.55, false)]
        [InlineData(2000.00, 100.0, 2348.55, false)]
        [InlineData(50.00, 100.0, 2348.55, false)]
        [InlineData(2400.00, 0.0, 0.0, false)]
        [InlineData(double.NaN, 100.0, 2348.55, false)]
        [InlineData(2400.00, 100.0, double.NaN, false)]
        public void PastRecordingEnd_OnlyAfterTheLastAuthoredUT(double playbackUT, double startUT, double endUT, bool want)
        {
            Assert.Equal(want, FarWatchGapDecisions.IsPastRecordingEnd(playbackUT, startUT, endUT));
        }

        // catches: the drone 11.7 km off at the next launch, on the first point of another recording, in the physics ticks
        // before the frame that ends the watch: the clock is at the next ship's start (291653127.8), the watch on the ended one.
        [Theory]
        [InlineData(291653127.8, 291700000.0, 57, 58, true)]    // launched back to back
        [InlineData(291653127.8, 291700000.0, 57, 60, true)]    // more than one launch in a tick
        [InlineData(291700000.0, 291700000.0, 57, 58, false)]   // in the wait the clock stands
        [InlineData(291700002.0, 291700000.0, 57, 58, false)]   // an older ship flies on beside the newer one
        [InlineData(291653127.8, 291700000.0, 57, 57, false)]   // the last orbit flown once more, in one launch
        [InlineData(291653127.8, double.NaN, 57, 58, false)]    // not followed yet
        [InlineData(double.NaN, 291700000.0, 57, 58, false)]
        [InlineData(291653127.8, 291700000.0, -1, 0, false)]    // no loop
        [InlineData(291653127.8, 291700000.0, 57, -1, false)]
        public void ClockOnTheNextLaunch_OnlyWhenTheClockWentBackWithANewerOne(
            double playbackUT, double lastUT, long followed, long newest, bool want)
        {
            Assert.Equal(want, FarWatchGapDecisions.IsClockOnTheNextLaunch(playbackUT, lastUT, followed, newest));
        }

        // catches: a destroyed or landed end held on the ghost's last Kepler arc (the drone falls
        // into the terrain), or an orbiting end held body-fixed (a past-end tick before the end-spawn
        // switch would overwrite the orbit the end-spawn hold keeps): the two holds must agree on
        // every spawnable ending.
        [Fact]
        public void PastEndHold_UnfinishedOnAClearOrbit_IsInertial()
        {
            Assert.Equal(FarWatchEndSpawnHold.Inertial, FarWatchGapDecisions.ChoosePastEndHold(null, true));
            Assert.Equal(FarWatchEndSpawnHold.Inertial, FarWatchGapDecisions.ChoosePastEndHold(TerminalState.Docked, true));
            Assert.Equal(FarWatchEndSpawnHold.BodyFixed, FarWatchGapDecisions.ChoosePastEndHold(TerminalState.Docked, false));
            Assert.Equal(FarWatchEndSpawnHold.BodyFixed, FarWatchGapDecisions.ChoosePastEndHold(null, false));
            Assert.Equal(FarWatchEndSpawnHold.BodyFixed, FarWatchGapDecisions.ChoosePastEndHold(TerminalState.Landed, true));
        }

        [Theory]
        [InlineData(null, (int)FarWatchEndSpawnHold.BodyFixed)]
        [InlineData((int)TerminalState.Orbiting, (int)FarWatchEndSpawnHold.Inertial)]
        [InlineData((int)TerminalState.Landed, (int)FarWatchEndSpawnHold.BodyFixed)]
        [InlineData((int)TerminalState.Splashed, (int)FarWatchEndSpawnHold.BodyFixed)]
        [InlineData((int)TerminalState.Destroyed, (int)FarWatchEndSpawnHold.BodyFixed)]
        [InlineData((int)TerminalState.SubOrbital, (int)FarWatchEndSpawnHold.BodyFixed)]
        [InlineData((int)TerminalState.Recovered, (int)FarWatchEndSpawnHold.BodyFixed)]
        [InlineData((int)TerminalState.Docked, (int)FarWatchEndSpawnHold.BodyFixed)]
        public void PastEndHold_InertialOnlyForAnOrbit(int? terminal, int want)
        {
            TerminalState? t = terminal.HasValue ? (TerminalState?)terminal.Value : null;
            Assert.Equal((FarWatchEndSpawnHold)want, FarWatchGapDecisions.ChoosePastEndHold(t));
            if (t.HasValue && GhostPlaybackLogic.IsSpawnableTerminal(t.Value))
                Assert.Equal(FarWatchGapDecisions.ChooseEndSpawnHold(t), FarWatchGapDecisions.ChoosePastEndHold(t));
        }

        // catches: REWATCH-STEP-LANDED-GHOST-CAMERA, a [ ] step (or any re-key / watch entry) onto
        // a landed ghost already past its end holding the drone where the previous target left
        // it (the camera frame and terrain clamp are the drone's), a drone that followed the
        // recording to its end being moved, or the inertial end-orbit placement changing.
        [Theory]
        [InlineData((int)FarWatchEndSpawnHold.BodyFixed, false, (int)FarWatchPastEndHoldSpot.AtTheGhost)]
        [InlineData((int)FarWatchEndSpawnHold.BodyFixed, true, (int)FarWatchPastEndHoldSpot.WhereTheDroneStands)]
        [InlineData((int)FarWatchEndSpawnHold.Inertial, false, (int)FarWatchPastEndHoldSpot.EndOrbit)]
        [InlineData((int)FarWatchEndSpawnHold.Inertial, true, (int)FarWatchPastEndHoldSpot.EndOrbit)]
        public void PastEndHoldSpot_PlacesAtTheGhostOnlyForABodyFixedHoldNotFollowed(int hold, bool followed, int want)
        {
            Assert.Equal((FarWatchPastEndHoldSpot)want,
                FarWatchGapDecisions.ChoosePastEndHoldSpot((FarWatchEndSpawnHold)hold, followed));
        }

        // catches: the placement line losing the jump or the pose source the diagnosis reads.
        [Fact]
        public void PastEndGhostPlacementLine_NamesRecordingSourceBodyJumpAndOffset()
        {
            Assert.Equal("past-end hold placed the drone at the ghost (not followed to its end) rec=#331 id=rec_p source=drawn body=Minmus jumpM=130612.4 offsetM=50",
                FarWatchGapDecisions.FormatPastEndGhostPlacementLine(331, "rec_p", "drawn", "Minmus", 130612.44, 50.0));
            Assert.Equal("past-end hold placed the drone at the ghost (not followed to its end) rec=#0 id=(null) source=(none) body=(none) jumpM=0.0 offsetM=0",
                FarWatchGapDecisions.FormatPastEndGhostPlacementLine(0, null, null, null, 0.0, 0.0));
        }

        // catches: the past-end line FW-15 pins losing a field, or printing in another form.
        [Fact]
        public void PastEndHoldLine_NamesModeTerminalRecordingClockAndBody()
        {
            Assert.Equal("follow past the recording end: drone hold=BodyFixed terminal=Destroyed rec=#8 id=rec_b playbackUT=2348.60 endUT=2348.55 body=Kerbin",
                FarWatchGapDecisions.FormatPastEndHoldLine(FarWatchEndSpawnHold.BodyFixed, TerminalState.Destroyed,
                    8, "rec_b", 2348.6, 2348.55, "Kerbin"));
            Assert.Equal("follow past the recording end: drone hold=Inertial terminal=none rec=#0 id=(null) playbackUT=1.00 endUT=0.50 body=(none)",
                FarWatchGapDecisions.FormatPastEndHoldLine(FarWatchEndSpawnHold.Inertial, null, 0, null, 1.0, 0.5, null));
        }

        // catches: item 17, a pending end spawn that names no vessel keeping the watch (no
        // hand-back), or a switch to a pid that resolves to nothing.
        [Theory]
        [InlineData(false, 7u, true, (int)FarWatchEndSpawnStep.NotPending)]
        [InlineData(false, 0u, false, (int)FarWatchEndSpawnStep.NotPending)]
        [InlineData(true, 7u, true, (int)FarWatchEndSpawnStep.SwitchToSpawned)]
        [InlineData(true, 7u, false, (int)FarWatchEndSpawnStep.HandBackNoVessel)]
        [InlineData(true, 0u, true, (int)FarWatchEndSpawnStep.HandBackNoVessel)]
        [InlineData(true, 0u, false, (int)FarWatchEndSpawnStep.HandBackNoVessel)]
        public void EndSpawn_SwitchesToTheSpawn_ElseHandsBack(bool pending, uint pid, bool found, int want)
        {
            Assert.Equal((FarWatchEndSpawnStep)want, FarWatchGapDecisions.DecideEndSpawnStep(pending, pid, found));
        }

        // catches: item 17, the drone-to-spawn switch running past a Re-Fly refusal or a
        // pending merge, or a gate reason lost from the log.
        [Theory]
        [InlineData(false, null, false, false, false, false, null)]
        [InlineData(true, "notSessionVessel", false, false, false, false, "refly-notSessionVessel")]
        [InlineData(true, null, false, false, false, false, "refly-refused")]
        [InlineData(false, null, true, false, false, false, "merge-dialog-pending")]
        [InlineData(false, null, false, true, false, false, "pending-tree")]
        [InlineData(false, null, false, false, true, false, "pending-dock-merge")]
        [InlineData(false, null, false, false, false, true, "restoring-active-tree")]
        [InlineData(true, "targetUnknown", true, true, true, true, "refly-targetUnknown")]
        public void EndSpawnSwitchBlock_NamesTheFirstGate(bool refly, string reason, bool dialog, bool pending,
            bool dock, bool restoring, string want)
        {
            Assert.Equal(want, FarWatchGapDecisions.DescribeEndSpawnSwitchBlock(refly, reason, dialog, pending, dock, restoring));
        }

        // catches: item 17, a switch to an unloaded or unsettled vessel (a far switch), a wait
        // that never ends, or a refused or gone vessel switched to anyway.
        [Theory]
        [InlineData(false, false, null, 0, 1, (int)FarWatchEndSpawnSwitchStep.FallBackToShip)]
        [InlineData(true, true, "pending-tree", 5, 5, (int)FarWatchEndSpawnSwitchStep.FallBackToShip)]
        [InlineData(true, false, null, 0, 10, (int)FarWatchEndSpawnSwitchStep.Wait)]
        [InlineData(true, false, null, 0, 300, (int)FarWatchEndSpawnSwitchStep.Wait)]
        [InlineData(true, false, null, 0, 301, (int)FarWatchEndSpawnSwitchStep.FallBackToShip)]
        [InlineData(true, true, null, 2, 2, (int)FarWatchEndSpawnSwitchStep.Wait)]
        [InlineData(true, true, null, 3, 3, (int)FarWatchEndSpawnSwitchStep.Switch)]
        [InlineData(true, true, null, 3, 900, (int)FarWatchEndSpawnSwitchStep.Switch)]
        public void EndSpawnSwitchStep_WaitsForLoad_SwitchesOrFallsBack(bool alive, bool loaded, string block,
            int loadedFrames, int frames, int want)
        {
            Assert.Equal((FarWatchEndSpawnSwitchStep)want, FarWatchGapDecisions.DecideEndSpawnSwitchStep(alive, loaded,
                block, loadedFrames, frames, FarWatchController.ShipLoadedSettleFrames, FarWatchController.ShipLoadMaxFrames));
        }

        [Theory]
        [InlineData(false, false, null, "vessel-gone")]
        [InlineData(true, true, "refly-notSessionVessel", "refly-notSessionVessel")]
        [InlineData(true, false, null, "never-loaded")]
        public void EndSpawnSwitchFallbackReason_NamesWhy(bool alive, bool loaded, string block, string want)
        {
            Assert.Equal(want, FarWatchGapDecisions.EndSpawnSwitchFallbackReason(alive, loaded, block));
        }

        // catches: 7.6, the camera staying on the far ghost after the ship is lost, or moving
        // in a state where the drone is not the active vessel.
        [Fact]
        public void ShipLastPlace_OnlyAbortedWithTheDroneActive()
        {
            Assert.True(FarWatchGapDecisions.ShouldPlaceCameraAtShipLastPlace(FarWatchState.Aborted, true, true, true));
            Assert.False(FarWatchGapDecisions.ShouldPlaceCameraAtShipLastPlace(FarWatchState.Aborted, false, true, true));
            Assert.False(FarWatchGapDecisions.ShouldPlaceCameraAtShipLastPlace(FarWatchState.Teardown, true, true, true));
            Assert.False(FarWatchGapDecisions.ShouldPlaceCameraAtShipLastPlace(FarWatchState.Aborted, true, false, true));
            Assert.False(FarWatchGapDecisions.ShouldPlaceCameraAtShipLastPlace(FarWatchState.Aborted, true, true, false));
        }

        // catches: 12.1, an alarm on the drone surviving the watch, or another vessel's alarm deleted.
        [Fact]
        public void DroneAlarms_SelectsOnlyTheDronesPid()
        {
            var pairs = new List<KeyValuePair<uint, uint>>
            {
                new KeyValuePair<uint, uint>(1, 42),
                new KeyValuePair<uint, uint>(2, 7),
                new KeyValuePair<uint, uint>(3, 42),
                new KeyValuePair<uint, uint>(4, 0),
            };
            Assert.Equal(new List<uint> { 1, 3 }, FarWatchGapDecisions.SelectDroneAlarmIds(pairs, 42));
            Assert.Empty(FarWatchGapDecisions.SelectDroneAlarmIds(pairs, 0));
            Assert.Empty(FarWatchGapDecisions.SelectDroneAlarmIds(null, 42));
        }

        // catches: a staging stack the player had hidden shown by the watch's teardown.
        [Theory]
        [InlineData(true, true, true)]
        [InlineData(true, false, false)]
        [InlineData(false, true, false)]
        public void StageStack_RestoredOnlyWhenTheWatchHidItFromShown(bool hidden, bool before, bool want)
        {
            Assert.Equal(want, FarWatchGapDecisions.ShouldRestoreStageStack(hidden, before));
        }

        [Fact]
        public void SourceLines_AreInvariant()
        {
            Assert.Equal("drone attitude source None -> Ghost rec=#3 cycle=-1",
                FarWatchGapDecisions.FormatAttitudeSourceLine(FarWatchDroneAttitudeSource.None,
                    FarWatchDroneAttitudeSource.Ghost, 3, -1));
            Assert.Equal("follow source Trajectory -> DrawnCopy rec=#2 watchedCycle=3 slotCycle=4",
                FarWatchGapDecisions.FormatFollowSourceLine(FarWatchFollowSource.Trajectory,
                    FarWatchFollowSource.DrawnCopy, 2, 3, 4));
        }
    }

    /// <summary>Source gates for the post-step-4 wiring no headless cell can reach.</summary>
    public class FarWatchGapWiringGateTests
    {
        private static string Read(string rel)
        {
            string root = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek"));
            return SourceScanText.StripCSharpComments(SourceScanText.ReadSourceText(Path.Combine(root, rel)));
        }

        private static string Body(string src, string signature)
        {
            int start = src.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, "missing " + signature);
            int open = src.IndexOf('{', start);
            int depth = 0;
            for (int i = open; i < src.Length; i++)
            {
                if (src[i] == '{') depth++;
                else if (src[i] == '}' && --depth == 0)
                    return src.Substring(open, i - open + 1);
            }
            throw new InvalidOperationException("unbalanced " + signature);
        }

        // catches: 6.3 step 5 regressing to position-only writes, or the attitude written after
        // the orbit update (the orbit driver places the vessel by its rotated CoM).
        [Fact]
        public void WriteState_SetsTheAttitudeBeforeTheOrbit()
        {
            string body = Body(Read("Controllers/CameraDrone.cs"), "internal static bool WriteState(");
            int rot = body.IndexOf("drone.SetRotation(worldRotation.Value)", StringComparison.Ordinal);
            int orbit = body.IndexOf("UpdateFromStateVectors", StringComparison.Ordinal);
            Assert.True(rot >= 0 && orbit > rot);
            string follow = Body(Read("Controllers/FarWatchController.cs"), "private void TickFollow()");
            Assert.Contains("ChooseDroneAttitude(ghostDrawn, ghostRotation, index, followCycle)", follow);
            Assert.Contains("WriteState(drone, body, world, vObt, recordingBody, attitude)", follow);
        }

        // catches: items 30 / 31, the follow reading only the slot's trajectory again.
        [Fact]
        public void TickFollow_ResolvesTheWatchedCopy()
        {
            string follow = Body(Read("Controllers/FarWatchController.cs"), "private void TickFollow()");
            Assert.Contains("TryResolveFollowTarget(index, rec, playbackUT", follow);
            Assert.DoesNotContain("TryResolvePlaybackWorldPosition", follow);
        }

        // catches: A2 of the 2026-12-15 review, a follow tick that writes nothing leaving the drone to
        // fall, and a hold released before a write resumes (it would fall a tick and hold lower).
        [Fact]
        public void FollowTickThatWritesNothing_HoldsTheDrone_AndOnlyAWriteReleasesIt()
        {
            string main = Read("Controllers/FarWatchController.cs");
            string gaps = Read("Controllers/FarWatchController.Gaps.cs");
            string follow = Body(main, "private void TickFollow()");
            int noBody = follow.IndexOf("HoldUnwrittenFollow(\"no-body\", index);", StringComparison.Ordinal);
            int invalid = follow.IndexOf("HoldUnwrittenFollow(\"invalid-state\", index);", StringComparison.Ordinal);
            int end = follow.IndexOf("RequestEnd(FarWatchEndReason.InvalidState);", StringComparison.Ordinal);
            int write = follow.IndexOf("CameraDrone.WriteState(drone, body, world, vObt, recordingBody, attitude)", StringComparison.Ordinal);
            int release = follow.IndexOf("ReleaseHoldOnFollowWrite(index);", StringComparison.Ordinal);
            Assert.True(noBody >= 0 && noBody < invalid && invalid < end && end < write && write < release);
            string resolve = Body(gaps, "private bool TryResolveFollowTarget(");
            Assert.Contains("HoldUnwrittenFollow(\"no-position\", index);", resolve);
            Assert.DoesNotContain("surfaceHeld = false;", resolve);
            string hold = Body(gaps, "private void HoldUnwrittenFollow(");
            int decide = hold.IndexOf("FarWatchGapDecisions.DecideUnwrittenFollowHold(", StringComparison.Ordinal);
            int set = hold.IndexOf("SetHoldPoint(body, ", StringComparison.Ordinal);
            Assert.True(decide >= 0 && decide < set);
        }

        [Theory]
        // Landed ghosts: the drone stands 20 m up at the ground's turning speed, periapsis deep in the body.
        [InlineData(-199000.0, 20.0, 0.0, 1.63, 0.02, true)]
        [InlineData(-12900.0, 20.0, 0.0, 0.049, 0.02, true)]
        [InlineData(-599000.0, 1000.0, -5.0, 9.81, 0.02, true)]
        // Under the ground already, and an orbit that cannot be read.
        [InlineData(-199000.0, -3.0, 0.0, 1.63, 0.02, true)]
        [InlineData(double.NaN, double.NaN, double.NaN, 1.63, 0.02, true)]
        // A safe orbit, however low, at any warp.
        [InlineData(8000.0, 8000.0, 0.0, 1.63, 0.02, false)]
        [InlineData(1.0, 5000.0, -50.0, 1.63, 2000.0, false)]
        // High on an arc that comes down: the drone coasts beside the ghost, unless a warped tick reaches the ground.
        [InlineData(-400000.0, 100000.0, -500.0, 1.63, 0.02, false)]
        [InlineData(-400000.0, 5000.0, 300.0, 1.63, 0.02, false)]
        [InlineData(-400000.0, 5000.0, 0.0, 1.63, 2.0, false)]
        [InlineData(-400000.0, 5000.0, 0.0, 1.63, 100.0, true)]
        public void UnwrittenFollowHold_OnlyWhenTheGroundIsNearAndTheArcComesDown(double periapsisM, double clearanceM,
            double vUp, double g, double tickS, bool expected)
        {
            Assert.Equal(expected, FarWatchGapDecisions.DecideUnwrittenFollowHold(periapsisM,
                FarWatchGapDecisions.SecondsToFall(clearanceM, vUp, g), tickS));
        }

        // catches: FAR-WATCH-OLDER-COPY-EXTRA-TICKS-FALL, the later ticks of a frame leaving the drone to
        // sink beside a landed older copy, or a flying one stopped in the air for a tick by the wider
        // 30 s rule of an unwritten follow.
        [Theory]
        // Landed on Kerbin, 20 m up: 100x falls 20 m a tick, 1x two millimetres.
        [InlineData(-599000.0, 20.0, 0.0, 9.81, 2.0, true)]
        [InlineData(-599000.0, 20.0, 0.0, 9.81, 0.02, false)]
        [InlineData(-599000.0, -5.0, 0.0, 9.81, 0.02, true)]
        // A plane at 1 km, and a drone in orbit at any warp.
        [InlineData(-599000.0, 1000.0, -5.0, 9.81, 0.02, false)]
        [InlineData(80000.0, 80000.0, 0.0, 9.0, 2000.0, false)]
        public void LaterTickOfADrawnFrame_RepeatsTheLastPointOnlyWhenTheFallReachesTheGround(double periapsisM,
            double clearanceM, double vUp, double g, double tickS, bool expected)
        {
            Assert.Equal(expected, FarWatchGapDecisions.DecideRepeatDrawnPoint(periapsisM,
                FarWatchGapDecisions.SecondsToFall(clearanceM, vUp, g), tickS));
        }

        // catches: the later tick writing nothing, writing a point of another copy, or setting the hold
        // that the next frame's write would release and log.
        [Fact]
        public void LaterTickOfADrawnFrame_IsWired_WithNoHoldAndNoLog()
        {
            string gaps = Read("Controllers/FarWatchController.Gaps.cs");
            string resolve = Body(gaps, "private bool TryResolveFollowTarget(");
            int sample = resolve.IndexOf("FarWatchGapDecisions.TakeDrawnSample(lastDrawnSampleFrame, frame)", StringComparison.Ordinal);
            int repeat = resolve.IndexOf("RepeatDrawnPointNearGround();", StringComparison.Ordinal);
            Assert.True(sample >= 0 && sample < repeat && repeat < resolve.IndexOf("return false;", sample, StringComparison.Ordinal));
            int rekey = resolve.IndexOf("FarWatchGapDecisions.FollowCycleChanged(", StringComparison.Ordinal);
            int drop = resolve.IndexOf("drawnPointBody = null;", StringComparison.Ordinal);
            Assert.True(rekey >= 0 && rekey < drop && drop < sample);
            string body = Body(gaps, "private void RepeatDrawnPointNearGround(");
            int decide = body.IndexOf("FarWatchGapDecisions.DecideRepeatDrawnPoint(", StringComparison.Ordinal);
            Assert.True(decide >= 0 && decide < body.IndexOf("CameraDrone.WriteState(", StringComparison.Ordinal));
            Assert.DoesNotContain("SetHoldPoint(", body);
            Assert.DoesNotContain("ParsekLog.", body);
            Assert.Contains("NoteDrawnPointWritten(lastFollowSource == FarWatchFollowSource.DrawnCopy, body, world);",
                Body(Read("Controllers/FarWatchController.cs"), "private void TickFollow()"));
        }

        // catches: the drone held where stock has already carried it this tick, which beside a landed
        // ghost at a high warp is far under the ground.
        [Theory]
        // Landed ghost, 1x: 20 m up stays 20 m up; a few mm of fall are taken back.
        [InlineData(3020.0, 3000.0, false, 1.63, 0.02, 3020.000326)]
        [InlineData(3500.0, 3000.0, false, 1.63, 0.02, 3500.0)]
        // 100x (2 s a tick) and 10,000x (200 s a tick, 32 km of fall): the floor, 1 km at most.
        [InlineData(3016.0, 3000.0, false, 1.63, 2.0, 3023.26)]
        [InlineData(-29600.0, 3000.0, false, 1.63, 200.0, 4000.0)]
        [InlineData(-29600.0, -1200.0, false, 1.63, 200.0, -200.0)]
        // Over an ocean the floor stands on the sea.
        [InlineData(-29600.0, -1200.0, true, 9.81, 200.0, 1000.0)]
        public void UnwrittenHold_NeverStandsUnderTheFloor(double altitudeM, double terrainM, bool ocean, double g,
            double tickS, double expectedM)
        {
            Assert.Equal(expectedM, CameraDrone.UnwrittenHoldAltitude(altitudeM, terrainM, ocean, g, tickS), 5);
        }

        [Fact]
        public void UnwrittenHold_TakesItsAltitudeFromTheFloor()
        {
            string hold = Body(Read("Controllers/FarWatchController.Gaps.cs"), "private void HoldUnwrittenFollow(");
            int altitude = hold.IndexOf("CameraDrone.UnwrittenHoldAltitude(", StringComparison.Ordinal);
            int set = hold.IndexOf("SetHoldPoint(body, body.GetWorldSurfacePosition(lat, lon, heldAltitude));", StringComparison.Ordinal);
            int write = hold.LastIndexOf("WriteHoldPoint();", StringComparison.Ordinal);
            Assert.True(altitude >= 0 && altitude < set && set < write);
        }

        // catches: the seed tick (no previous sample, so no write) after a hold letting the drone fall.
        [Fact]
        public void SeedTick_WritesTheHoldPointWhileOneIsHeld()
        {
            string follow = Body(Read("Controllers/FarWatchController.cs"), "private void TickFollow()").Replace("\r\n", "\n");
            int seed = follow.IndexOf("if (FarWatchDecisions.ShouldSeedFollowSample(followSampled))", StringComparison.Ordinal);
            int held = follow.IndexOf("if (surfaceHeld)\n                    WriteHoldPoint();", StringComparison.Ordinal);
            int leave = follow.IndexOf("return;", seed, StringComparison.Ordinal);
            Assert.True(seed >= 0 && seed < held && held < leave, $"seed={seed} held={held} return={leave}");
        }

        [Fact]
        public void SecondsToFall_Cases()
        {
            Assert.Equal(2.0, FarWatchGapDecisions.SecondsToFall(20.0, 0.0, 10.0), 9);
            Assert.Equal(1.0, FarWatchGapDecisions.SecondsToFall(15.0, -10.0, 10.0), 9);
            Assert.Equal(3.0, FarWatchGapDecisions.SecondsToFall(15.0, 10.0, 10.0), 9);
            Assert.Equal(0.0, FarWatchGapDecisions.SecondsToFall(0.0, 5.0, 10.0));
            Assert.Equal(4.0, FarWatchGapDecisions.SecondsToFall(20.0, -5.0, 0.0), 9);
            Assert.Equal(double.PositiveInfinity, FarWatchGapDecisions.SecondsToFall(20.0, 5.0, 0.0));
        }

        // catches: the hold point and the follow judging a state differently again: both go
        // through WriteState, which makes it holdable before stock's orbit is set.
        [Fact]
        public void WriteState_MakesEveryWriterStateHoldable()
        {
            string drone = Read("Controllers/CameraDrone.cs");
            string write = Body(drone, "internal static bool WriteState(");
            int finite = write.IndexOf("if (!IsFinite(rel) || !IsFinite(worldObtVel))", StringComparison.Ordinal);
            int holdable = write.IndexOf("MakeHoldableForWrite(rel, ref worldObtVel, body, \"write\");", StringComparison.Ordinal);
            int orbit = write.IndexOf("UpdateFromStateVectors(rel.xzy, worldObtVel.xzy", StringComparison.Ordinal);
            Assert.True(finite >= 0 && finite < holdable && holdable < orbit);
            string main = Read("Controllers/FarWatchController.cs");
            Assert.Contains("CameraDrone.WriteState(drone, holdBody, pos,", Body(main, "private void WriteHoldPoint()"));
            string follow = Body(main, "private void TickFollow()");
            int make = follow.IndexOf("CameraDrone.MakeHoldable(world - body.position, ref heldVObt, body.gravParameter);", StringComparison.Ordinal);
            int check = follow.IndexOf("CameraDrone.ValidateState(world - body.position, heldVObt,", StringComparison.Ordinal);
            Assert.True(make >= 0 && make < check);
            Assert.Equal(CountOf(Read("Controllers/CameraDrone.cs"), ".UpdateFromStateVectors("), 2);
            Assert.Contains("MakeHoldableForWrite(worldPos - body.position, ref worldObtVel, body, \"build\");", drone);
            Assert.True(drone.IndexOf("MakeHoldableForWrite(worldPos - body.position, ref worldObtVel, body, \"build\");", StringComparison.Ordinal)
                < drone.IndexOf("orbit.UpdateFromStateVectors((worldPos", StringComparison.Ordinal));
        }

        // catches: the end-spawn hold going back to an unconditional body-fixed hold point, or the
        // inertial branch writing a position (any write replaces the ghost's orbit the drone coasts on).
        [Fact]
        public void TryHoldForEndSpawn_ChoosesTheHold_AndSetsTheHoldPointOnlyForBodyFixed()
        {
            string hold = Body(Read("Controllers/FarWatchController.Gaps.cs"), "internal bool TryHoldForEndSpawn()");
            int choose = hold.IndexOf("FarWatchGapDecisions.ChooseEndSpawnHold(", StringComparison.Ordinal);
            int bodyFixed = hold.IndexOf("if (hold == FarWatchEndSpawnHold.BodyFixed)", StringComparison.Ordinal);
            int set = hold.IndexOf("SetHoldPoint(", StringComparison.Ordinal);
            int inertial = hold.IndexOf("else", bodyFixed, StringComparison.Ordinal);
            Assert.True(choose >= 0 && choose < bodyFixed && bodyFixed < set && set < inertial,
                "the hold choice must gate the body-fixed hold point");
            Assert.Equal(set, hold.LastIndexOf("SetHoldPoint(", StringComparison.Ordinal));
            Assert.DoesNotContain("WriteState(", hold);
            Assert.DoesNotContain("WriteHoldPoint(", hold);
            Assert.Contains("FormatEndSpawnHoldLine(", hold);
        }

        // catches: FW-15, the trajectory follow resolving past the recording's end again (the check
        // moved after the resolve, or onto another source), the past-end hold choosing its own
        // mode or writing a follow state, or the release not restarting the velocity sample.
        [Fact]
        public void FollowResolve_HoldsPastTheRecordingEnd_BeforeTheTrajectoryResolve()
        {
            string src = Read("Controllers/FarWatchController.Gaps.cs");
            string resolve = Body(src, "private bool TryResolveFollowTarget(");
            int past = resolve.IndexOf("src == FarWatchFollowSource.Trajectory", StringComparison.Ordinal);
            int isPast = resolve.IndexOf("FarWatchGapDecisions.IsPastRecordingEnd(playbackUT, rec.StartUT, FollowEndUT(rec))", StringComparison.Ordinal);
            int hold = resolve.IndexOf("HoldPastRecordingEnd(index, rec, playbackUT);", StringComparison.Ordinal);
            int release = resolve.IndexOf("ReleasePastEndHold(index, rec, playbackUT);", StringComparison.Ordinal);
            int trajectory = resolve.IndexOf("TryResolvePlaybackWorldPosition(", StringComparison.Ordinal);
            Assert.True(past >= 0 && past < isPast && isPast < hold && hold < release && release < trajectory,
                "the past-end hold must gate the trajectory resolve");
            // A run that ended with the next launch holds too, as at its own end, and nothing of it reads the clock then.
            int over = resolve.IndexOf("IsFollowedRunOver(index, rec, cycle, playbackUT)", StringComparison.Ordinal);
            int overHold = resolve.IndexOf("HoldPastRecordingEnd(index, rec, FollowEndUT(rec), loopWentOn: true);", StringComparison.Ordinal);
            Assert.True(over >= 0 && over < isPast && resolve.IndexOf("(ended || FarWatchGapDecisions.IsPastRecordingEnd(", StringComparison.Ordinal) >= 0
                && isPast < overHold && overHold < release, "the ended run must gate the trajectory resolve");
            Assert.Contains("FarWatchGapDecisions.IsClockOnTheNextLaunch(playbackUT, lastReplayUT, cycle, newest)",
                Body(src, "private bool IsFollowedRunOver("));
            string holdBody = Body(src, "private void HoldPastRecordingEnd(");
            Assert.Contains("FarWatchGapDecisions.ChoosePastEndHold(terminal, unfinishedOnClearOrbit)", holdBody);
            Assert.Contains("FormatPastEndHoldLine(", holdBody);
            Assert.DoesNotContain("WriteState(", holdBody);
            // REWATCH-STEP-LANDED-GHOST-CAMERA: the body-fixed hold of a recording the drone
            // never followed starts above the ghost; the hold where the drone stands is the fallback.
            int spot = holdBody.IndexOf("FarWatchGapDecisions.ChoosePastEndHoldSpot(hold, droneFollowWritten)", StringComparison.Ordinal);
            int place = holdBody.IndexOf("spot != FarWatchPastEndHoldSpot.AtTheGhost || !TryPlacePastEndHoldAtGhost(index, rec)", StringComparison.Ordinal);
            int standHold = holdBody.IndexOf("SetHoldPoint(drone.mainBody, drone.GetWorldPos3D());", StringComparison.Ordinal);
            Assert.True(spot >= 0 && spot < place && place < standHold,
                "the past-end hold spot must gate the hold where the drone stands");
            string atGhost = Body(src, "private bool TryPlacePastEndHoldAtGhost(");
            int drawn = atGhost.IndexOf("host.TryGetWatchedGhostRootPoseForFarWatch(", StringComparison.Ordinal);
            int traj = atGhost.IndexOf("TryResolvePlaybackWorldPosition(index, host.PlaybackTrajectoryForFarWatch(index, rec), null, endUT,", StringComparison.Ordinal);
            int holdReset = atGhost.IndexOf("surfaceHeld = false;", StringComparison.Ordinal);
            int near = atGhost.IndexOf("PlaceDroneNear(body, ghost, Vector3d.zero, true, CameraDrone.SpawnOffsetMeters,", StringComparison.Ordinal);
            Assert.True(drawn >= 0 && drawn < traj && traj < holdReset && holdReset < near,
                "the drawn pose comes first, then the trajectory, then a held placement above the ghost");
            Assert.Contains("FormatPastEndGhostPlacementLine(", atGhost);
            string releaseBody = Body(src, "private void ReleasePastEndHold(");
            Assert.Contains("followSampled = false;", releaseBody);
            Assert.Contains("followJumpPending = true;", releaseBody);
            Assert.Contains("pastEndHeldRecordingId = null;", releaseBody);
            string reset = Body(Read("Controllers/FarWatchController.cs"), "private void ResetPerWatchState()");
            Assert.Contains("pastEndHeldRecordingId = null;", reset);
        }

        // todo FAR-WATCH-CAMERA-WAITS-AT-A-RECORDING-END, lane FFL-104 (10x: 0.2 s of game time a tick):
        // the second tick of the frame in which a recording ends found no watch on the next one yet,
        // held the drone, and the camera stood still for two ticks while the ship flew 603 m.
        [Theory]
        [InlineData(true, 100.2, 0, true)]
        [InlineData(true, 100.9, 40, true)]
        [InlineData(true, 101.2, 40, false)]
        // At a high warp rate one frame is longer than the seam: it still gets its update.
        [InlineData(true, 104.0, 1, true)]
        [InlineData(true, 104.0, 2, false)]
        // No recording takes the ship over: the end hold, from the first tick.
        [InlineData(false, 100.02, 0, false)]
        public void CoastsOverSeam_UntilTheWatchHasHadItsChanceToGoOver(bool goesOn, double ut, int frames, bool want)
        {
            Assert.Equal(want, FarWatchGapDecisions.CoastsOverSeam(goesOn, ut, 100.0, frames));
        }

        [Fact]
        public void SeamCoast_StopsOnlyForGroundItWouldMeetInTheSeam()
        {
            // 36.8 km over Moho on the way down: 25 s to the ground. An ordinary unwritten tick holds there.
            Assert.True(FarWatchGapDecisions.DecideUnwrittenFollowHold(-1000.0, 25.0, 0.2));
            Assert.False(FarWatchGapDecisions.DecideUnwrittenFollowHold(-1000.0, 25.0, 0.2,
                FarWatchGapDecisions.SeamCoastFallSeconds));
            Assert.True(FarWatchGapDecisions.DecideUnwrittenFollowHold(-1000.0, 1.0, 0.2,
                FarWatchGapDecisions.SeamCoastFallSeconds));
            Assert.True(FarWatchGapDecisions.SeamCoastFallSeconds > FarWatchGapDecisions.SeamCoastMaxSeconds);
        }

        // catches: the hold taken before the seam is asked, the velocity sample restarted on the next
        // recording (one more tick standing still), or a coast that left the ghost holding far from it.
        [Fact]
        public void FollowResolve_CoastsOverASeamBeforeItHolds()
        {
            string src = Read("Controllers/FarWatchController.Gaps.cs");
            string resolve = Body(src, "private bool TryResolveFollowTarget(");
            Assert.Matches(@"if \(CoastOverSeam\(index, rec, playbackUT\)\)\s+shipSampled = shipSampledBefore;\s+else\s+HoldPastRecordingEnd\(index, rec, playbackUT\);", resolve);
            Assert.Contains("EndSeamCoast(index, rec, playbackUT);", resolve);
            string coast = Body(src, "private bool CoastOverSeam(");
            Assert.Contains("droneFollowWritten && SeamCarryTable.GoesOn(index)", coast);
            Assert.Contains("HoldUnwrittenFollow(\"seam\", index, FarWatchGapDecisions.SeamCoastFallSeconds);", coast);
            Assert.Matches(@"if \(started\)\s+droneFollowWritten = false;", coast);
            Assert.Matches(@"if \(sameRecording\)\s+RestartFollowSample\(\);", Body(src, "private void EndSeamCoast("));
            Assert.Contains("seamCoastRecordingId = null;",
                Body(Read("Controllers/FarWatchController.cs"), "private void ResetPerWatchState()"));
        }

        // catches: item 17 (owner ruling 2026-12-01 11:29Z, replacing the 2026-11-28 switch): the
        // end-spawn watch exit handing back before the spawn is known; the spawn end switching to
        // the spawned vessel while the ship can take focus back (the normal hand-back with reason
        // GhostSpawned is the end now); the one screen message lost; the fallback switch skipping
        // its gates; the ship camera restored onto the wrong vessel; the ship's settle armed for a
        // ship left on rails; a failed spawn leaving the watch held; or an arm site lost.
        [Fact]
        public void EndSpawn_HoldsTheExit_ThenHandsBackToTheShip_WithTheSpawnAsFallback()
        {
            string flight = Read("Controllers/ParsekFlight.cs");
            string exit = Body(flight, "internal void EndFarWatchOnWatchExit()");
            Assert.Contains("TryHoldForEndSpawn", exit);
            Assert.True(exit.IndexOf("TryHoldForEndSpawn", StringComparison.Ordinal)
                < exit.IndexOf("RequestEnd(FarWatchEndReason.WatchExit)", StringComparison.Ordinal));
            string act = Body(flight, "internal void OnWatchedGhostSpawnedFromPolicy(uint vesselPid)");
            int end = act.IndexOf("TryEndForGhostSpawned(vesselPid)", StringComparison.Ordinal);
            Assert.True(end >= 0 && end < act.IndexOf("StartCoroutine", StringComparison.Ordinal));
            Assert.DoesNotContain("ReplayOwnedVesselSwitch", act);
            string gate = Body(flight, "internal string DescribeEndSpawnSwitchBlockForFarWatch(uint targetPid)");
            Assert.Contains("ReFlySwitchGate.IsRefused(", gate);
            Assert.Contains("ParsekScenario.MergeDialogPending", gate);
            Assert.Contains("PendingTreeSlot.HasPendingTree", gate);

            string gaps = Read("Controllers/FarWatchController.Gaps.cs");
            string sw = Body(gaps, "internal bool TryEndForGhostSpawned(uint pid)");
            Assert.DoesNotContain("RequestEndThenSwitch", sw);
            int decide = sw.IndexOf("WatchEndSpawn.DecideFarEnd(shipUsable, v != null, block)", StringComparison.Ordinal);
            int block = sw.IndexOf("DescribeEndSpawnSwitchBlockForFarWatch(pid)", StringComparison.Ordinal);
            int message = sw.IndexOf("ParsekLog.ScreenMessage(message, 5f);", StringComparison.Ordinal);
            int ret = sw.IndexOf("RequestEnd(FarWatchEndReason.GhostSpawned)", StringComparison.Ordinal);
            int arm = sw.IndexOf("endSpawnTarget = v;", StringComparison.Ordinal);
            Assert.True(block >= 0 && block < decide, "the switch gate is read before the decision");
            Assert.True(message > decide && ret > message, "one message, then the hand-back to the ship");
            Assert.Equal(1, CountOf(sw, "ParsekLog.ScreenMessage("));
            Assert.True(arm > ret && arm < sw.IndexOf("RequestEnd(FarWatchEndReason.EndSpawnSwitch)", StringComparison.Ordinal));
            string fallback = Body(gaps, "private bool TryFallBackToSpawnedVessel(string why)");
            Assert.Contains("WatchEndSpawn.ShouldFallBackToSpawned(endReason == FarWatchEndReason.GhostSpawned, alive, block)", fallback);
            Assert.Contains("endReason = FarWatchEndReason.EndSpawnSwitch;", fallback);
            Assert.Contains("RetargetWarpStepToSpawned();", fallback);
            string upd = Body(gaps, "private void UpdateEndSpawnSwitch()");
            int force = upd.IndexOf("ForceSwitch(v, \"spawned\")", StringComparison.Ordinal);
            Assert.True(force >= 0 && force < upd.IndexOf("DestroyDrone(\"end-spawn-switch\")", StringComparison.Ordinal));
            Assert.Contains("host.VoidShipRunManifestForEndSpawnSwitch(", upd);
            Assert.DoesNotContain("RestoreShipCamera", upd);
            Assert.Contains("endReason = FarWatchEndReason.WatchExit;", upd);
            Assert.True(upd.IndexOf("endReason = FarWatchEndReason.WatchExit;", StringComparison.Ordinal)
                < upd.IndexOf("PlaceBesideShip(CameraDrone.HandbackOffsetMeters)", StringComparison.Ordinal));
            string tick = Body(gaps, "private void TickEndSpawnPending()");
            Assert.Contains("endSpawnPending = false;", tick);
            Assert.Contains("RequestEnd(FarWatchEndReason.WatchExit)", tick);

            string main = Read("Controllers/FarWatchController.cs");
            Assert.Contains("TickEndSpawnPending();", main);
            string back = Body(main, "private void BeginHandoverBack()");
            Assert.Contains("if (endSpawnTarget != null)", back);
            Assert.True(back.IndexOf("if (endSpawnTarget != null)", StringComparison.Ordinal)
                < back.IndexOf("PlaceBesideShip(", StringComparison.Ordinal));
            string hb = Body(main, "private void UpdateHandoverBack()");
            Assert.Contains("UpdateEndSpawnSwitch();", hb);
            Assert.True(hb.IndexOf("UpdateEndSpawnSwitch();", StringComparison.Ordinal)
                < hb.IndexOf("RestoreShipCamera();", StringComparison.Ordinal));
            // The hand-back's failures fall back to the spawned vessel before any abort.
            Assert.Contains("TryFallBackToSpawnedVessel(\"ship-gone\")", hb);
            Assert.Contains("TryFallBackToSpawnedVessel(\"ship-never-loaded\")", hb);
            Assert.True(hb.IndexOf("TryFallBackToSpawnedVessel(\"ship-never-loaded\")", StringComparison.Ordinal)
                < hb.IndexOf("Transition(FarWatchTrigger.ShipNeverLoaded", StringComparison.Ordinal));
            Assert.Contains("TryFallBackToSpawnedVessel(\"switch-failed-after-retry\")", hb);
            Assert.True(hb.IndexOf("TryFallBackToSpawnedVessel(\"switch-failed-after-retry\")", StringComparison.Ordinal)
                < hb.IndexOf("AbortHandbackSwitch(cameraLost ? \"camera-lost\" : \"switch-failed-after-retry\"", StringComparison.Ordinal));
            // The near watch: the spawn is announced once and takes focus only as a fallback.
            string near = Body(flight, "private void AnnounceSpawnedVesselAfterNearWatch(Vessel v)");
            int nd = near.IndexOf("WatchEndSpawn.DecideNearFocus(originalUsable, true, v.loaded)", StringComparison.Ordinal);
            int nm = near.IndexOf("ParsekLog.ScreenMessage(message, 5f);", StringComparison.Ordinal);
            int ng = near.IndexOf("if (focus != NearGhostSpawnedFocus.SwitchToSpawned)", StringComparison.Ordinal);
            int nf = near.IndexOf("FlightGlobals.ForceSetActiveVessel(v);", StringComparison.Ordinal);
            Assert.True(nd >= 0 && nm > nd && ng > nm && nf > ng, "decide, announce, then switch only as the fallback");
            string finish = Body(main, "private void FinishTeardown()");
            Assert.Contains("if (!endSpawnSwitched && !held)", finish);
            Assert.Contains("Vessel tv = endSpawnSwitched ? endSpawnTarget : ship;", Body(main, "private void TickTeardown()"));

            string policy = Read("Controllers/ParsekPlaybackPolicy.cs");
            int arm1 = policy.IndexOf("ArmFarWatchEndSpawnSwitch(evt.Index, committed[evt.Index]);", StringComparison.Ordinal);
            Assert.True(arm1 >= 0 && policy.IndexOf("ExitWatchModeForHandoff(WatchEndWarp.ReasonGhostSpawned);", arm1, StringComparison.Ordinal) > arm1);
            int arm2 = policy.IndexOf("ArmFarWatchEndSpawnSwitch(i, rec);", StringComparison.Ordinal);
            Assert.True(arm2 >= 0 && policy.IndexOf("HandOffWarpHeldWatch(i, rec, \"already-spawned-or-no-snapshot\")", arm2, StringComparison.Ordinal) > arm2);
            int arm3 = policy.IndexOf("ArmFarWatchEndSpawnSwitch(i, rec);", arm2 + 1, StringComparison.Ordinal);
            Assert.True(arm3 >= 0 && policy.IndexOf("HandOffWarpHeldWatch(i, rec, \"deferred-spawn\")", arm3, StringComparison.Ordinal) > arm3);
        }

        // catches: item 30, W in a far watch never offering the newer copy.
        [Fact]
        public void Cycle_TriesTheNewerMissionCopyFirst()
        {
            string body = Body(Read("Controllers/WatchModeController.cs"), "internal void CycleToNextWatchable()");
            Assert.Contains("TryCycleToNewerMissionCopyInFarWatch()", body);
            Assert.True(body.IndexOf("TryCycleToNewerMissionCopyInFarWatch()", StringComparison.Ordinal)
                < body.IndexOf("ResolveCycleTarget(", StringComparison.Ordinal));
        }

        // catches: FAR-WATCH-W-KEY-DECISION, W during a far watch bypassing the buttons' decision.
        [Fact]
        public void WKey_InAFarWatch_GoesThroughTheRouter()
        {
            string body = Body(Read("Controllers/WatchModeController.cs"), "internal void CycleToNextWatchable()");
            int router = body.IndexOf("host.EnterWatchMode(resolution.NextIndex);", StringComparison.Ordinal);
            int local = body.LastIndexOf("EnterWatchMode(resolution.NextIndex);", StringComparison.Ordinal);
            Assert.True(router >= 0 && local > router);
            Assert.Contains("host.IsFarWatchRunningForWatch", body);
        }

        // catches: FAR-WATCH-OVERLAP-PRIMARY-CLOCK, the far watch clock read from the slot copy
        // while an older copy of a per-recording overlap loop is watched.
        [Fact]
        public void FarWatchClock_ReadsTheWatchedCopy()
        {
            string body = Body(Read("Controllers/ParsekFlight.cs"),
                "internal double ResolveGhostPlaybackUTForFarWatch(int index, Recording rec, double currentUT)");
            Assert.Contains("FindWatchedOverlapCopyForFarWatch(index)", body);
            Assert.True(body.IndexOf("FindWatchedOverlapCopyForFarWatch(index)", StringComparison.Ordinal)
                < body.IndexOf("engine.ghostStates.TryGetValue(index, out state)", StringComparison.Ordinal));
        }

        // catches: FAR-WATCH-LOOP-NEWEST-COPY, the root-not-spawned hold end never reaching the far watch.
        [Fact]
        public void MissionCopyNotDrawn_ReachesTheFarWatch()
        {
            string src = Read("Controllers/WatchModeController.cs");
            int line = src.IndexOf("not spawned yet", StringComparison.Ordinal);
            int notify = src.IndexOf("host.NotifyFarWatchMissionCopyNotDrawn(rootIndex);", StringComparison.Ordinal);
            Assert.True(line >= 0 && notify > line);
            string exit = Body(Read("Controllers/ParsekFlight.cs"), "internal void EndFarWatchOnWatchExit()");
            Assert.Contains("ConsumeWatchExitKeep()", exit);
            Assert.True(exit.IndexOf("ConsumeWatchExitKeep()", StringComparison.Ordinal)
                < exit.IndexOf("RequestEnd(FarWatchEndReason.WatchExit)", StringComparison.Ordinal));
        }

        // catches: 12.1, the staging stack left hidden on an end path; every path that removes
        // the far-watch input lock restores it, and the drone's alarms die with the drone.
        [Fact]
        public void StockPanels_RestoreWithTheInputLock()
        {
            string src = Read("Controllers/FarWatchController.cs");
            Assert.Contains("HideStageStack();", Body(src, "private void SetInputLock()"));
            string remove = Body(src, "private void RemoveInputLock()");
            Assert.Contains("RestoreStageStack(", remove);
            Assert.True(remove.IndexOf("RestoreStageStack(", StringComparison.Ordinal)
                < remove.IndexOf("if (!inputLockSet) return;", StringComparison.Ordinal));
            Assert.Contains("DeleteDroneAlarms(d.persistentId, reason);", Body(src, "private void DestroyDrone(string reason)"));
            Assert.Contains("DeleteDroneAlarms(CameraDroneIdentity.DronePid, \"scene-exit\");", Body(src, "internal void OnSceneExit()"));
        }

        // catches: 7.6, the ship's place read after the ship reference is dropped.
        [Fact]
        public void ShipLost_CapturesTheLastPlaceFirst()
        {
            string body = Body(Read("Controllers/FarWatchController.cs"), "internal void OnVesselWillDestroy(Vessel v)");
            Assert.Contains("CaptureShipLastPlace(v);", body);
            Assert.True(body.IndexOf("CaptureShipLastPlace(v);", StringComparison.Ordinal)
                < body.IndexOf("ship = null;", StringComparison.Ordinal));
            Assert.Contains("HandleShipLost();", body);
            Assert.Contains("shipLastPlacePending = shipLostScreenPending;",
                Body(Read("Controllers/FarWatchController.cs"), "private void HandleShipLost()"));
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0;
            for (int k = text.IndexOf(needle, StringComparison.Ordinal); k >= 0; k = text.IndexOf(needle, k + 1, StringComparison.Ordinal))
                n++;
            return n;
        }
    }
}
