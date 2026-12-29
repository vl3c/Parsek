using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Mission Rewatch step 1 (docs/dev/design-mission-rewatch.md): the entry gate, the session
    /// table, the countdown hold, the return point codec / plan / restore, the recovery
    /// decision, the far-watch adoption and rewatch cells, the drone identity with no ship, the
    /// cold reason and the seam's pure half.
    /// </summary>
    [Collection("Sequential")]
    public class MissionRewatchTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly List<string> screenMessages = new List<string>();
        private readonly string tempDir;

        public MissionRewatchTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ScreenMessageSinkForTesting = (m, d) => screenMessages.Add(m);
            CameraDroneIdentity.ResetForTesting();
            RewatchSession.ResetForTesting();
            tempDir = Path.Combine(Path.GetTempPath(), "parsek_rewatch_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tempDir);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            CameraDroneIdentity.ResetForTesting();
            RewatchSession.ResetForTesting();
            try { Directory.Delete(tempDir, true); } catch (Exception) { }
        }

        // ------------------------------------------------------------------ entry gate (5.1)

        private static RewatchEntryInputs AllowedInputs()
        {
            return new RewatchEntryInputs
            {
                SceneIsSpaceCenter = true,
                HasRoot = true,
                CanRewind = true,
                FreeDiskBytes = 10L * 1024 * 1024 * 1024,
                FolderBytes = 40L * 1024 * 1024,
            };
        }

        [Fact]
        public void ReturnPointPaths_ResolveTheGameFolder_SoTheCopyFitsWindowsPathLimit()
        {
            // KSP names its folder through KSP_x64_Data/../; those characters count against the
            // Windows limit of 259 for a file path (first seen at 260: the visit was refused).
            string game = Path.Combine(tempDir, "Kerbal Space Program");
            string asKspNamesIt = game + "/KSP_x64_Data/../";

            string root = RewatchReturnPoint.ReturnPointsRootUnder(asKspNamesIt);
            string save = RewatchReturnPoint.SaveDirUnder(asKspNamesIt, "career");

            Assert.Equal(Path.Combine(game, "GameData", "Parsek", "PluginData", "Rewatch"), root);
            Assert.Equal(Path.Combine(game, "saves", "career"), save);
            Assert.DoesNotContain("..", root + save);
        }

        [Fact]
        public void EntryGate_AllowsTheSpaceCenterWithALaunchSave()
        {
            RewatchEntryVerdict v = RewatchDecisions.EvaluateEntry(AllowedInputs());
            Assert.True(v.Allowed);
            Assert.Null(v.Hover);
        }

        [Fact]
        public void EntryGate_RefusesEachConditionWithItsTokenInOrder()
        {
            var i = AllowedInputs();
            i.SceneIsSpaceCenter = false;
            i.SessionActive = true;
            Assert.Equal(RewatchDecisions.TokenWrongScene, RewatchDecisions.EvaluateEntry(i).Token);

            i = AllowedInputs(); i.SessionActive = true;
            Assert.Equal(RewatchDecisions.TokenSessionActive, RewatchDecisions.EvaluateEntry(i).Token);
            i = AllowedInputs(); i.HasRoot = false;
            Assert.Equal(RewatchDecisions.TokenNoRoot, RewatchDecisions.EvaluateEntry(i).Token);
            i = AllowedInputs(); i.ReFlyMarkerLive = true; i.PendingTree = true;
            Assert.Equal(RewatchDecisions.TokenReFly, RewatchDecisions.EvaluateEntry(i).Token);
            i = AllowedInputs(); i.MergeJournalUnfinished = true;
            Assert.Equal(RewatchDecisions.TokenMergeUnfinished, RewatchDecisions.EvaluateEntry(i).Token);
            i = AllowedInputs(); i.PendingTree = true;
            Assert.Equal(RewatchDecisions.TokenPendingTree, RewatchDecisions.EvaluateEntry(i).Token);
            i = AllowedInputs(); i.MarkerPresent = true;
            Assert.Equal(RewatchDecisions.TokenPreviousPending, RewatchDecisions.EvaluateEntry(i).Token);
            i = AllowedInputs(); i.FreeDiskBytes = 100;
            Assert.Equal(RewatchDecisions.TokenDiskSpace, RewatchDecisions.EvaluateEntry(i).Token);
        }

        [Fact]
        public void EntryGate_NoLaunchSaveReusesRewindToLaunchsReason()
        {
            var i = AllowedInputs();
            i.CanRewind = false;
            i.CanRewindReason = "Rewind save file missing";
            RewatchEntryVerdict v = RewatchDecisions.EvaluateEntry(i);
            Assert.Equal(RewatchDecisions.TokenNoLaunchSave, v.Token);
            Assert.Equal("Rewind save file missing", v.Hover);
            i.CanRewindReason = null;
            Assert.Equal(RewatchDecisions.HoverNoLaunchSaveFallback, RewatchDecisions.EvaluateEntry(i).Hover);
        }

        [Fact]
        public void EntryGate_EveryRefusalHasAHover()
        {
            var i = AllowedInputs(); i.SceneIsSpaceCenter = false;
            Assert.False(string.IsNullOrEmpty(RewatchDecisions.EvaluateEntry(i).Hover));
            i = AllowedInputs(); i.MarkerPresent = true;
            Assert.False(string.IsNullOrEmpty(RewatchDecisions.EvaluateEntry(i).Hover));
        }

        [Theory]
        [InlineData(-1L, 0L, true)]
        [InlineData(0L, 0L, false)]
        [InlineData(209715200L, 0L, true)]
        [InlineData(209715199L, 0L, false)]
        [InlineData(209715200L + 80L, 40L, true)]
        [InlineData(209715200L + 79L, 40L, false)]
        public void DiskSpace_TwiceTheFolderPlus200MB(long free, long folder, bool ok)
        {
            Assert.Equal(ok, RewatchDecisions.HasDiskSpace(free, folder));
        }

        // ------------------------------------------------------------------ states (4)

        [Theory]
        [InlineData((int)RewatchState.Idle, (int)RewatchState.Preparing, true)]
        [InlineData((int)RewatchState.Idle, (int)RewatchState.Watching, false)]
        [InlineData((int)RewatchState.Preparing, (int)RewatchState.Rewinding, true)]
        [InlineData((int)RewatchState.Preparing, (int)RewatchState.Idle, true)]
        [InlineData((int)RewatchState.Rewinding, (int)RewatchState.Entering, true)]
        [InlineData((int)RewatchState.Rewinding, (int)RewatchState.Restoring, true)]
        [InlineData((int)RewatchState.Rewinding, (int)RewatchState.Watching, false)]
        [InlineData((int)RewatchState.Entering, (int)RewatchState.Watching, true)]
        [InlineData((int)RewatchState.Entering, (int)RewatchState.Restoring, true)]
        [InlineData((int)RewatchState.Watching, (int)RewatchState.Ending, true)]
        [InlineData((int)RewatchState.Watching, (int)RewatchState.Restoring, true)]
        [InlineData((int)RewatchState.Watching, (int)RewatchState.Idle, false)]
        [InlineData((int)RewatchState.Ending, (int)RewatchState.Restoring, true)]
        [InlineData((int)RewatchState.Restoring, (int)RewatchState.Returning, true)]
        [InlineData((int)RewatchState.Restoring, (int)RewatchState.Idle, true)]
        // A failed restore goes back to the visit's state; the folder is never loaded.
        [InlineData((int)RewatchState.Restoring, (int)RewatchState.Entering, true)]
        [InlineData((int)RewatchState.Restoring, (int)RewatchState.Watching, true)]
        [InlineData((int)RewatchState.Restoring, (int)RewatchState.Ending, true)]
        [InlineData((int)RewatchState.Restoring, (int)RewatchState.Rewinding, false)]
        [InlineData((int)RewatchState.Returning, (int)RewatchState.Idle, true)]
        [InlineData((int)RewatchState.Returning, (int)RewatchState.Watching, false)]
        public void Transitions_FollowTheDesignTable(int from, int to, bool legal)
        {
            Assert.Equal(legal, RewatchDecisions.IsLegalTransition((RewatchState)from, (RewatchState)to));
        }

        [Fact]
        public void VisitFlight_IsEnteringWatchingEnding()
        {
            foreach (RewatchState s in Enum.GetValues(typeof(RewatchState)))
            {
                bool expected = s == RewatchState.Entering || s == RewatchState.Watching || s == RewatchState.Ending;
                Assert.Equal(expected, RewatchDecisions.IsInVisitFlight(s));
                Assert.Equal(s != RewatchState.Idle, RewatchDecisions.IsActive(s));
            }
        }

        [Fact]
        public void RewindWait_EntersOnlyAtTheSettledRewoundSpaceCenter()
        {
            Assert.Equal(RewatchRewindStep.Wait,
                RewatchDecisions.DecideRewind(false, false, false, false, false, 0, 1.0, 1.0));
            Assert.Equal(RewatchRewindStep.Wait,
                RewatchDecisions.DecideRewind(true, true, true, false, false, 50, 1.0, 1.0));
            Assert.Equal(RewatchRewindStep.Wait,
                RewatchDecisions.DecideRewind(true, true, false, true, false, 50, 1.0, 1.0));
            Assert.Equal(RewatchRewindStep.Wait,
                RewatchDecisions.DecideRewind(true, true, false, false, true, 50, 1.0, 1.0));
            Assert.Equal(RewatchRewindStep.Wait,
                RewatchDecisions.DecideRewind(true, true, false, false, false, RewatchDecisions.RewoundSceneSettleFrames - 1, 1.0, 1.0));
            Assert.Equal(RewatchRewindStep.Enter,
                RewatchDecisions.DecideRewind(true, true, false, false, false, RewatchDecisions.RewoundSceneSettleFrames, 1.0, 1.0));
            Assert.Equal(RewatchRewindStep.AbortScene,
                RewatchDecisions.DecideRewind(true, false, false, false, false, 50, 1.0, 1.0));
            Assert.Equal(RewatchRewindStep.AbortTimeout,
                RewatchDecisions.DecideRewind(true, true, true, false, false, 50, RewatchDecisions.RewindTimeoutSeconds, 130.0));
        }

        // catches: the loading screen before the rewound scene counted against the 120 s (a
        // modded install whose Space Center takes over two minutes to load), and the bound lost
        // when the scene never loads.
        [Fact]
        public void RewindWatchdog_CountsFromTheRewoundScenesLoadAndStaysBounded()
        {
            // A 200 s loading screen, then a settled Space Center: the flight start is asked for.
            Assert.Equal(RewatchRewindStep.Enter, RewatchDecisions.DecideRewind(true, true, false, false, false,
                RewatchDecisions.RewoundSceneSettleFrames, 0.5, 200.5));
            Assert.Equal(RewatchRewindStep.Wait, RewatchDecisions.DecideRewind(true, true, true, false, false, 50,
                RewatchDecisions.RewindTimeoutSeconds - 0.1, 1000.0));
            // Not loaded yet: the time since the (never set) load is not read.
            Assert.Equal(RewatchRewindStep.Wait, RewatchDecisions.DecideRewind(false, false, true, false, false, 0,
                9999.0, RewatchDecisions.RewindOuterTimeoutSeconds - 0.1));
            Assert.Equal(RewatchRewindStep.AbortTimeout, RewatchDecisions.DecideRewind(false, false, true, false, false, 0,
                0.0, RewatchDecisions.RewindOuterTimeoutSeconds));
        }


        [Fact]
        public void EnteringWatchdog_AbortsOnAnotherSceneOrAfter60SecondsFromTheFlightsLoad()
        {
            Assert.Equal(RewatchEnteringCheck.Wait, RewatchDecisions.DecideEntering(false, true, 59.9, 600, 1000));
            Assert.Equal(RewatchEnteringCheck.AbortTimeout, RewatchDecisions.DecideEntering(false, true, 60.0, RewatchDecisions.EnteringTimeoutMinFrames, 60));
            Assert.Equal(RewatchEnteringCheck.AbortScene, RewatchDecisions.DecideEntering(true, false, 0.0, 0, 0));
            // 60 s passed in a stall before stock's frame-counted first save: not yet.
            Assert.Equal(RewatchEnteringCheck.Wait, RewatchDecisions.DecideEntering(false, true, 600.0,
                RewatchDecisions.EnteringTimeoutMinFrames - 1, 600));
            // Four times stock's FlightDriver.framesBeforeInitialSave (15).
            Assert.True(RewatchDecisions.EnteringTimeoutMinFrames >= 4 * 15);
            // The loading screen before the flight's own load never counts...
            Assert.Equal(RewatchEnteringCheck.Wait, RewatchDecisions.DecideEntering(false, false, 600.0, 600,
                RewatchDecisions.EnteringOuterTimeoutSeconds - 0.1));
            // ...but a flight that never loads is bounded from Entering's start.
            Assert.Equal(RewatchEnteringCheck.AbortTimeout, RewatchDecisions.DecideEntering(false, false, 0, 0,
                RewatchDecisions.EnteringOuterTimeoutSeconds));
        }

        [Fact]
        public void LeaveDecision_DefersUntilTheFlightsFirstSaveAndBacksOffAfterAFailure()
        {
            Assert.Equal(RewatchLeaveStep.Ignore, RewatchDecisions.DecideLeave(RewatchState.Idle, false, 0, 100));
            Assert.Equal(RewatchLeaveStep.Ignore, RewatchDecisions.DecideLeave(RewatchState.Restoring, false, 0, 100));
            Assert.Equal(RewatchLeaveStep.Restore, RewatchDecisions.DecideLeave(RewatchState.Watching, false, 0, 0));
            Assert.Equal(RewatchLeaveStep.Restore, RewatchDecisions.DecideLeave(RewatchState.Ending, false, 0, 0));
            Assert.Equal(RewatchLeaveStep.Defer, RewatchDecisions.DecideLeave(RewatchState.Entering, true, 0, 100));
            Assert.Equal(RewatchLeaveStep.Defer, RewatchDecisions.DecideLeave(RewatchState.Watching, true, 4, 100));
            Assert.Equal(RewatchLeaveStep.CoolDown, RewatchDecisions.DecideLeave(RewatchState.Watching, false, 1,
                RewatchDecisions.RestoreRetryCooldownSeconds - 0.1));
            Assert.Equal(RewatchLeaveStep.Restore, RewatchDecisions.DecideLeave(RewatchState.Watching, false, 1,
                RewatchDecisions.RestoreRetryCooldownSeconds));
            Assert.Equal(RewatchLeaveStep.GiveUp, RewatchDecisions.DecideLeave(RewatchState.Watching, false,
                RewatchDecisions.MaxFailedLeaves, 1000));
        }

        [Fact]
        public void SceneLoadDecision_OnlyTheRewatchsOwnLoadsPassInTheVisit()
        {
            foreach (RewatchState s in Enum.GetValues(typeof(RewatchState)))
            {
                RewatchSceneLoadVerdict expected = RewatchDecisions.IsInVisitFlight(s)
                    ? RewatchSceneLoadVerdict.RefuseAndLeave
                    : s == RewatchState.Restoring ? RewatchSceneLoadVerdict.Refuse
                    : s == RewatchState.Rewinding ? RewatchSceneLoadVerdict.RefuseAndAbort
                    : s == RewatchState.Returning ? RewatchSceneLoadVerdict.RefuseWhileReturning
                    : RewatchSceneLoadVerdict.Allow;
                Assert.Equal(expected, RewatchDecisions.DecideSceneLoad(s, false, false, false, false, false));
                Assert.Equal(RewatchSceneLoadVerdict.Allow, RewatchDecisions.DecideSceneLoad(s, true, true, true, true, false));
            }
            // Returning: the return's own scene and the main menu (it loads no save).
            Assert.Equal(RewatchSceneLoadVerdict.Allow,
                RewatchDecisions.DecideSceneLoad(RewatchState.Returning, false, false, false, false, true));
            Assert.Equal(RewatchSceneLoadVerdict.Allow,
                RewatchDecisions.DecideSceneLoad(RewatchState.Returning, false, true, false, false, false));
            // Stock's flight start giving up before its first save becomes the abort's cold return.
            Assert.Equal(RewatchSceneLoadVerdict.AllowAsAbortReturn,
                RewatchDecisions.DecideSceneLoad(RewatchState.Entering, false, false, false, true, false));
            Assert.Equal(RewatchSceneLoadVerdict.RefuseAndLeave,
                RewatchDecisions.DecideSceneLoad(RewatchState.Watching, false, false, false, true, false));
            // After a failed restore the main menu is the way out, in the visit and in the hold.
            Assert.Equal(RewatchSceneLoadVerdict.AllowMainMenuAndHold,
                RewatchDecisions.DecideSceneLoad(RewatchState.Watching, false, true, true, false, false));
            Assert.Equal(RewatchSceneLoadVerdict.RefuseAndLeave,
                RewatchDecisions.DecideSceneLoad(RewatchState.Watching, false, true, false, false, false));
            Assert.Equal(RewatchSceneLoadVerdict.Allow,
                RewatchDecisions.DecideSceneLoad(RewatchState.Restoring, false, true, true, false, false));
            Assert.Equal(RewatchSceneLoadVerdict.Refuse,
                RewatchDecisions.DecideSceneLoad(RewatchState.Restoring, false, false, true, false, false));
        }

        [Fact]
        public void MainMenuExit_OpensOnlyAfterAFailedRestore()
        {
            Assert.False(RewatchDecisions.IsMainMenuExitOpen(RewatchState.Watching, false, 0));
            Assert.True(RewatchDecisions.IsMainMenuExitOpen(RewatchState.Watching, false, 1));
            Assert.True(RewatchDecisions.IsMainMenuExitOpen(RewatchState.Entering, false, 1));
            Assert.False(RewatchDecisions.IsMainMenuExitOpen(RewatchState.Restoring, false, 0));
            Assert.True(RewatchDecisions.IsMainMenuExitOpen(RewatchState.Restoring, true, 0));
            Assert.False(RewatchDecisions.IsMainMenuExitOpen(RewatchState.Idle, true, 3));
        }

        [Fact]
        public void PauseMenu_QuitAndMainMenuOpenOnceTheRewatchCouldNotPutTheSaveBack()
        {
            int n = FarWatchPauseMenuPatch.BlockedLabelKeys.Length;
            Assert.Equal("#autoLOC_360632", FarWatchPauseMenuPatch.BlockedLabelKeys[n - 2]);
            Assert.Equal("#autoLOC_360644", FarWatchPauseMenuPatch.BlockedLabelKeys[n - 1]);
            var labels = new[] { "Revert", "Load", "Save", "Save2", "Space Center", "Tracking Station", "Quit", "Main Menu" };
            Assert.True(FarWatchPauseMenuPatch.IsMainMenuExitLabel("<color=orange>Main Menu</color>", labels));
            Assert.True(FarWatchPauseMenuPatch.IsMainMenuExitLabel("Quit", labels));
            Assert.False(FarWatchPauseMenuPatch.IsMainMenuExitLabel("Space Center", labels));
            Assert.True(FarWatchPauseMenuPatch.ExitStaysBlocked(true, true, false));
            Assert.False(FarWatchPauseMenuPatch.ExitStaysBlocked(true, true, true));
            Assert.True(FarWatchPauseMenuPatch.ExitStaysBlocked(true, false, true));
            Assert.False(FarWatchPauseMenuPatch.ExitStaysBlocked(false, false, false));
        }

        [Fact]
        public void DroneIdentity_IsReappliedOnlyByTheVisitsFlightStart()
        {
            Assert.True(RewatchDecisions.ShouldReapplyDroneIdentity(RewatchState.Entering, true, 7u));
            Assert.False(RewatchDecisions.ShouldReapplyDroneIdentity(RewatchState.Entering, false, 7u));
            Assert.False(RewatchDecisions.ShouldReapplyDroneIdentity(RewatchState.Entering, true, 0u));
            Assert.False(RewatchDecisions.ShouldReapplyDroneIdentity(RewatchState.Rewinding, true, 7u));
            Assert.False(RewatchDecisions.ShouldReapplyDroneIdentity(RewatchState.Watching, true, 7u));
        }

        [Fact]
        public void ReturnLoad_HoldsStockFixedUpdateOnlyInTheRequestFrame()
        {
            Assert.True(RewatchReturnMainBodyPatch.ShouldSkip(42, 42));
            Assert.False(RewatchReturnMainBodyPatch.ShouldSkip(42, 43));
            Assert.False(RewatchReturnMainBodyPatch.ShouldSkip(-1, 42));
        }

        [Fact]
        public void ReturnLoad_WaitsForAPhysicsStepOnlyInARunningFlight()
        {
            Assert.True(RewatchDecisions.ShouldDeferReturnLoadToPhysicsStep(true, true, 1f));
            Assert.True(RewatchDecisions.ShouldDeferReturnLoadToPhysicsStep(true, true, 4f));
            Assert.False(RewatchDecisions.ShouldDeferReturnLoadToPhysicsStep(true, true, 0f));
            Assert.False(RewatchDecisions.ShouldDeferReturnLoadToPhysicsStep(true, false, 1f));
            Assert.False(RewatchDecisions.ShouldDeferReturnLoadToPhysicsStep(false, true, 1f));
        }

        // ------------------------------------------------------------------ countdown (5.4)

        [Fact]
        public void Countdown_StartsTenSecondsBeforeTheRoot()
        {
            Assert.Equal(1190.0, RewatchDecisions.CountdownUT(1200.0));
            Assert.Equal(0.0, RewatchDecisions.CountdownUT(4.0));
            Assert.True(double.IsNaN(RewatchDecisions.CountdownUT(double.NaN)));
        }

        [Fact]
        public void PreStartHold_DrawsTheRootOnlyBeforeItsStartInsideTheWindow()
        {
            Assert.True(GhostPlaybackLogic.IsInPreStartHoldWindow(true, 1190.0, 1200.0));
            Assert.False(GhostPlaybackLogic.IsInPreStartHoldWindow(true, 1200.0, 1200.0));
            Assert.False(GhostPlaybackLogic.IsInPreStartHoldWindow(false, 1190.0, 1200.0));
            Assert.False(GhostPlaybackLogic.IsInPreStartHoldWindow(true,
                1200.0 - GhostPlaybackLogic.PreStartHoldWindowSeconds - 1.0, 1200.0));
            Assert.True(GhostPlaybackLogic.IsInPreStartHoldWindow(true,
                1200.0 - GhostPlaybackLogic.PreStartHoldWindowSeconds, 1200.0));
            Assert.False(GhostPlaybackLogic.IsInPreStartHoldWindow(true, double.NaN, 1200.0));
        }

        [Fact]
        public void PreStartHold_TheDroneReadsTheRootsFirstPoint()
        {
            Assert.Equal(1200.0, RewatchDecisions.ClampToMemberStart(true, 1190.0, 1200.0));
            Assert.Equal(1210.0, RewatchDecisions.ClampToMemberStart(true, 1210.0, 1200.0));
            Assert.Equal(1190.0, RewatchDecisions.ClampToMemberStart(false, 1190.0, 1200.0));
            Assert.Equal(1190.0, RewatchDecisions.ClampToMemberStart(true, 1190.0, double.NaN));
        }

        [Theory]
        [InlineData((int)FarWatchEndReason.PlayerStop, (int)RewatchLeaveReason.PlayerStop)]
        [InlineData((int)FarWatchEndReason.SeamStop, (int)RewatchLeaveReason.Seam)]
        [InlineData((int)FarWatchEndReason.WatchExit, (int)RewatchLeaveReason.MissionEnded)]
        [InlineData((int)FarWatchEndReason.GhostGone, (int)RewatchLeaveReason.MissionEnded)]
        [InlineData((int)FarWatchEndReason.GhostSpawned, (int)RewatchLeaveReason.MissionEnded)]
        [InlineData((int)FarWatchEndReason.EndSpawnSwitch, (int)RewatchLeaveReason.MissionEnded)]
        [InlineData((int)FarWatchEndReason.InvalidState, (int)RewatchLeaveReason.Aborted)]
        [InlineData((int)FarWatchEndReason.CameraLost, (int)RewatchLeaveReason.Aborted)]
        [InlineData((int)FarWatchEndReason.DroneLost, (int)RewatchLeaveReason.Aborted)]
        public void FarWatchEnd_MapsToALeaveReason(int end, int leave)
        {
            Assert.Equal((RewatchLeaveReason)leave, RewatchDecisions.LeaveReasonForFarWatchEnd((FarWatchEndReason)end));
        }

        [Fact]
        public void ParkingAltitude_ClearsTheAtmosphereOrTheTerrain()
        {
            Assert.Equal(120000.0, RewatchDecisions.ParkingAltitudeMeters(true, 70000.0));
            Assert.Equal(30000.0, RewatchDecisions.ParkingAltitudeMeters(false, 0.0));
            Assert.Equal(30000.0, RewatchDecisions.ParkingAltitudeMeters(true, double.NaN));
        }

        // ------------------------------------------------------------------ far watch (5.4)

        [Fact]
        public void Adoption_IdleToFollowingOnlyFromIdle()
        {
            Assert.True(FarWatchTransitions.TryTransition(FarWatchState.Idle, FarWatchTrigger.RewatchAdopt, out FarWatchState to));
            Assert.Equal(FarWatchState.Following, to);
            foreach (FarWatchState s in Enum.GetValues(typeof(FarWatchState)))
            {
                if (s == FarWatchState.Idle) continue;
                Assert.False(FarWatchTransitions.TryTransition(s, FarWatchTrigger.RewatchAdopt, out FarWatchState _));
            }
        }

        [Fact]
        public void WatchRequest_RewatchCellAlwaysFollows()
        {
            Assert.Equal(FarWatchWatchRequest.FollowInFarWatch, FarWatchDecisions.DecideWatchRequest(
                FarWatchState.Following, true, true, false, true, 10.0, false, rewatch: true));
            Assert.Equal(FarWatchWatchRequest.FollowInFarWatch, FarWatchDecisions.DecideWatchRequest(
                FarWatchState.Following, true, true, true, true, double.NaN, false, rewatch: true));
            Assert.Equal(FarWatchWatchRequest.RefusedNoReading, FarWatchDecisions.DecideWatchRequest(
                FarWatchState.Following, true, false, false, true, 10.0, false, rewatch: true));
            Assert.Equal(FarWatchWatchRequest.RefusedWatchSettling, FarWatchDecisions.DecideWatchRequest(
                FarWatchState.Teardown, true, true, false, true, 10.0, false, rewatch: true));
            // Outside a rewatch the near-watch cell is today's.
            Assert.Equal(FarWatchWatchRequest.HandBackThenNearWatch, FarWatchDecisions.DecideWatchRequest(
                FarWatchState.Following, true, true, false, true, 10.0, false, rewatch: false));
        }

        [Fact]
        public void PlayerVessel_ResolveIsNullWithADroneAndNoShip()
        {
            Assert.True(FarWatchPlayerVessel.ResolveIsShipless(true, 0u));
            Assert.False(FarWatchPlayerVessel.ResolveIsShipless(true, 5u));
            Assert.False(FarWatchPlayerVessel.ResolveIsShipless(false, 0u));
        }

        [Fact]
        public void RewatchDrone_IdentityHasNoShipAndSavesStripIt()
        {
            var guid = Guid.NewGuid();
            CameraDroneIdentity.SetRewatchDrone(4242u, guid);
            Assert.True(CameraDroneIdentity.Exists);
            Assert.True(FarWatchPlayerVessel.ResolveIsShipless(CameraDroneIdentity.Exists, CameraDroneIdentity.ShipPid));
            Assert.True(CameraDroneIdentity.RewatchNoShip);
            Assert.True(CameraDroneIdentity.SaveMayProceedWithoutShip);
            Assert.False(CameraDroneIdentity.TryGetPlayerShip(out uint _, out Guid _));
            Assert.Contains(logLines, l => l.Contains("[CameraDrone]") && l.Contains("identity set for a rewatch flight dronePid=4242"));
            CameraDroneIdentity.ClearOnLoad("OnLoad");
            Assert.False(CameraDroneIdentity.Exists);
            Assert.False(CameraDroneIdentity.RewatchNoShip);
            Assert.Contains(logLines, l => l.Contains("identity cleared reason=load:OnLoad") && l.Contains("rewatch=True"));
        }

        [Fact]
        public void SwitchToken_LetsTheRewatchFlightStartFocusItsDrone()
        {
            Assert.True(CameraDroneSwitchTokenPatch.ShouldRefuseSwitch(true, false, false, false, true));
            Assert.False(CameraDroneSwitchTokenPatch.ShouldRefuseSwitch(true, false, false, false, true, targetIsRewatchDrone: true));
            Assert.True(CameraDroneSwitchTokenPatch.ShouldRefuseSwitch(true, false, false, false, true, targetIsRewatchDrone: false));
        }

        [Fact]
        public void LeftDroneCheck_SkipsTheRewatchFlightsOwnDrone()
        {
            Assert.True(FarWatchReturnChecks.IsLeftDrone(CameraDroneIdentity.DroneVesselName, VesselType.Debris, 9u, 0u));
            Assert.False(FarWatchReturnChecks.IsLeftDrone(CameraDroneIdentity.DroneVesselName, VesselType.Debris, 9u, 0u, 9u));
            Assert.True(FarWatchReturnChecks.IsLeftDrone(CameraDroneIdentity.DroneVesselName, VesselType.Debris, 9u, 0u, 8u));
        }

        // ------------------------------------------------------------------ cold return (6.3)

        [Fact]
        public void ColdReason_RewatchReturnWhenArmed()
        {
            Assert.Equal(LoadReconcilePolicy.ColdReasonRewatchReturn,
                LoadReconcilePolicy.ResolveColdReason(EarlyLoadKind.Cold, false, 3, null, "s1", rewatchReturnArmed: true));
            Assert.Equal(LoadReconcilePolicy.ColdReasonMainMenu,
                LoadReconcilePolicy.ResolveColdReason(EarlyLoadKind.Cold, false, 3, null, "s1", rewatchReturnArmed: false));
            Assert.Null(LoadReconcilePolicy.ResolveColdReason(EarlyLoadKind.InSession, true, 3, "s1", "s1", rewatchReturnArmed: true));
            // A save-file load stays a save-file load.
            Assert.Equal(LoadReconcilePolicy.ColdReasonSaveFile,
                LoadReconcilePolicy.ResolveColdReason(EarlyLoadKind.Cold, true, 3, "s1", "s1", rewatchReturnArmed: true));
            Assert.Contains(LoadReconcilePolicy.ColdReasonRewatchReturn, LoadReconcilePolicy.ColdReasons);
        }

        // ------------------------------------------------------------------ marker codec (5.2)

        [Fact]
        public void Marker_RoundTripsThroughItsNode()
        {
            var m = new RewatchMarker
            {
                Phase = RewatchMarkerPhase.Ready,
                SaveFolder = "c1",
                ProcessSessionId = "abc",
                StartedUtcTicks = 638000000000000000L,
                MissionTreeId = "tree1",
            };
            m.Files.Add(new RewatchFileEntry { Path = "persistent.sfs", Size = 12, Sha1 = "aa" });
            m.Files.Add(new RewatchFileEntry { Path = "Backup/persistent (1).sfs", Size = 9, IsBackupName = true });
            RewatchMarker back = RewatchMarker.FromNode(m.ToNode());
            Assert.Equal(RewatchMarkerPhase.Ready, back.Phase);
            Assert.Equal("c1", back.SaveFolder);
            Assert.Equal("abc", back.ProcessSessionId);
            Assert.Equal(638000000000000000L, back.StartedUtcTicks);
            Assert.Equal("tree1", back.MissionTreeId);
            Assert.Equal(2, back.Files.Count);
            Assert.Equal("aa", back.Files[0].Sha1);
            Assert.True(back.Files[1].IsBackupName);
            Assert.Null(back.Files[1].Sha1);
        }

        // The key is additive: absent or unreadable reads 0 (the older rule), an unknown number is
        // kept as read, and a marker rewritten by this build never gains the newer rule.
        [Theory]
        [InlineData(null, 0)]
        [InlineData("", 0)]
        [InlineData("abc", 0)]
        [InlineData("2", 2)]
        [InlineData("7", 7)]
        public void Marker_RecoveryRuleReadsAbsentAsTheOlderRuleAndIsKeptAsRead(string written, int expected)
        {
            ConfigNode n = new RewatchMarker { Phase = RewatchMarkerPhase.Ready, SaveFolder = "c1" }.ToNode();
            Assert.False(n.HasValue("recoveryRule"));
            if (written != null) n.AddValue("recoveryRule", written);
            RewatchMarker back = RewatchMarker.FromNode(n);
            Assert.Equal(expected, back.RecoveryRule);
            back.Phase = RewatchMarkerPhase.Skipped;
            Assert.Equal(expected, RewatchMarker.FromNode(back.ToNode()).RecoveryRule);
        }

        // What 1.0.4 does with a skipped marker: it knows no phase of that name, reads Unknown
        // and keeps the point without restoring. The name and the unknown phase's action are the
        // two halves of that.
        [Fact]
        public void Marker_SkippedIsANameNoOlderBuildKnows()
        {
            Assert.Equal("Skipped", new RewatchMarker { Phase = RewatchMarkerPhase.Skipped }.ToNode().GetValue("phase"));
            Assert.DoesNotContain("Skipped", new[] { "Unknown", "Copying", "Ready", "Restoring", "Restored" });
            Assert.Equal(RewatchRecoveryAction.KeepUnreadable,
                RewatchRecovery.Decide(true, RewatchMarkerPhase.Unknown, "old", "p", false, true, true));
        }

        [Fact]
        public void Marker_UnknownPhaseReadsUnknownAndANonMarkerIsNull()
        {
            var n = new ConfigNode(RewatchMarker.NodeName);
            n.AddValue("phase", "Bogus");
            Assert.Equal(RewatchMarkerPhase.Unknown, RewatchMarker.FromNode(n).Phase);
            Assert.Null(RewatchMarker.FromNode(new ConfigNode("OTHER")));
            Assert.Null(RewatchMarker.FromNode(null));
        }

        [Fact]
        public void Marker_BackupPathsAreListedNotCopied()
        {
            Assert.True(RewatchMarker.IsBackupPath("Backup/x.sfs"));
            Assert.True(RewatchMarker.IsBackupPath("backup\\x.sfs"));
            Assert.False(RewatchMarker.IsBackupPath("Parsek/Backup.cfg"));
            Assert.False(RewatchMarker.IsBackupPath(null));
        }

        // ------------------------------------------------------------------ restore plan (6.2)

        private static RewatchFileEntry F(string path, long size, string sha, long mtime = 0, bool backup = false)
        {
            return new RewatchFileEntry { Path = path, Size = size, Sha1 = backup ? null : sha, IsBackupName = backup, MTimeUtcTicks = mtime };
        }

        [Fact]
        public void RestorePlan_RestoresChangedAndMissingDeletesNewKeepsSame()
        {
            var marker = new List<RewatchFileEntry>
            {
                F("persistent.sfs", 10, "a"),
                F("Parsek/Recordings/r1.prec", 5, "b"),
                F("Parsek/gone.cfg", 3, "c"),
                F("Backup/old.sfs", 7, null, backup: true),
                F("Backup/lost.sfs", 7, null, backup: true),
            };
            var current = new List<RewatchFileEntry>
            {
                F("persistent.sfs", 11, "z"),
                F("parsek/recordings/R1.prec", 5, "B"),
                F("Parsek/new.cfg", 1, "n"),
                F("Backup/old.sfs", 7, null, backup: true),
                F("Backup/new.sfs", 7, null, backup: true),
            };
            RewatchRestorePlan plan = RewatchRestorePlan.Compute(marker, current);
            Assert.Equal(new[] { "Parsek/gone.cfg", "persistent.sfs" }, plan.Restore.ToArray());
            Assert.Equal(new[] { "Backup/new.sfs", "Parsek/new.cfg" }, plan.Delete.ToArray());
            Assert.Contains("Parsek/Recordings/r1.prec", plan.Unchanged);
            Assert.Contains("Backup/old.sfs", plan.Unchanged);
            Assert.Equal(new[] { "Backup/lost.sfs" }, plan.BackupMissing.ToArray());
        }

        [Fact]
        public void RestorePlan_IdenticalFolderChangesNothing()
        {
            var files = new List<RewatchFileEntry> { F("a", 1, "x"), F("b/c", 2, "y") };
            RewatchRestorePlan plan = RewatchRestorePlan.Compute(files, files);
            Assert.Empty(plan.Restore);
            Assert.Empty(plan.Delete);
            Assert.Equal(2, plan.Unchanged.Count);
        }

        // ------------------------------------------------------------------ recovery (6.4)

        [Theory]
        [InlineData(false, (int)RewatchMarkerPhase.Unknown, "p", false, true, true, (int)RewatchRecoveryAction.Sweep)]
        [InlineData(true, (int)RewatchMarkerPhase.Restored, "p", false, true, true, (int)RewatchRecoveryAction.Sweep)]
        [InlineData(true, (int)RewatchMarkerPhase.Copying, "old", false, true, true, (int)RewatchRecoveryAction.SweepCopying)]
        [InlineData(true, (int)RewatchMarkerPhase.Copying, "p", true, true, true, (int)RewatchRecoveryAction.LeaveToSession)]
        [InlineData(true, (int)RewatchMarkerPhase.Ready, "old", false, true, true, (int)RewatchRecoveryAction.Restore)]
        [InlineData(true, (int)RewatchMarkerPhase.Restoring, "old", true, true, true, (int)RewatchRecoveryAction.Restore)]
        [InlineData(true, (int)RewatchMarkerPhase.Ready, "p", true, true, true, (int)RewatchRecoveryAction.LeaveToSession)]
        // A marker this process wrote is never restored at its own main menu, session running or not.
        [InlineData(true, (int)RewatchMarkerPhase.Ready, "p", false, true, true, (int)RewatchRecoveryAction.LeaveToSession)]
        [InlineData(true, (int)RewatchMarkerPhase.Restoring, "p", false, true, true, (int)RewatchRecoveryAction.LeaveToSession)]
        [InlineData(true, (int)RewatchMarkerPhase.Ready, "old", false, false, true, (int)RewatchRecoveryAction.KeepNoFolder)]
        [InlineData(true, (int)RewatchMarkerPhase.Ready, "old", false, true, false, (int)RewatchRecoveryAction.SkipFolderChanged)]
        [InlineData(true, (int)RewatchMarkerPhase.Unknown, "old", false, true, true, (int)RewatchRecoveryAction.KeepUnreadable)]
        // A skip is final: not restored and not swept, whatever the folder looks like.
        [InlineData(true, (int)RewatchMarkerPhase.Skipped, "old", false, true, true, (int)RewatchRecoveryAction.AlreadySkipped)]
        [InlineData(true, (int)RewatchMarkerPhase.Skipped, "old", false, false, false, (int)RewatchRecoveryAction.AlreadySkipped)]
        [InlineData(true, (int)RewatchMarkerPhase.Skipped, "p", true, true, true, (int)RewatchRecoveryAction.AlreadySkipped)]
        public void Recovery_DecidesEachMarkerShape(bool present, int phase, string markerProcess,
            bool sessionActive, bool folderExists, bool stillVisits, int expected)
        {
            Assert.Equal((RewatchRecoveryAction)expected, RewatchRecovery.Decide(present, (RewatchMarkerPhase)phase, markerProcess, "p", sessionActive,
                folderExists, stillVisits));
        }

        [Fact]
        public void Recovery_FolderIsTheVisitsOnlyWhenEveryChangeCameAfterTheStart()
        {
            var marker = new List<RewatchFileEntry> { F("a", 1, "x"), F("b", 1, "y") };
            var current = new List<RewatchFileEntry> { F("a", 2, "q", mtime: 200), F("b", 1, "y", mtime: 50), F("c", 1, "z", mtime: 300) };
            RewatchRestorePlan plan = RewatchRestorePlan.Compute(marker, current);
            Assert.True(RewatchRecovery.IsFolderStillTheVisits(plan, current, 100, RewatchMarker.CurrentRecoveryRule));
            current[0].MTimeUtcTicks = 99;
            Assert.False(RewatchRecovery.IsFolderStillTheVisits(plan, current, 100, RewatchMarker.CurrentRecoveryRule));
        }

        // The table of design-mission-rewatch.md 6.4, one row per cell: the visit started at 100,
        // the listed file was recorded at 50 with content "x".
        [Theory]
        // listed, missing now
        [InlineData(true, null, null, "restore", true)]
        // listed, same content (any date)
        [InlineData(true, "x", 50L, "unchanged", true)]
        [InlineData(true, "x", 99L, "unchanged", true)]
        [InlineData(true, "x", 200L, "unchanged", true)]
        // listed, other content, written in the visit
        [InlineData(true, "q", 200L, "restore", true)]
        [InlineData(true, "q", 100L, "restore", true)]
        // listed, other content, written before the visit: the folder is not the visit's
        [InlineData(true, "q", 99L, "restore", false)]
        // not listed, written in the visit
        [InlineData(false, "q", 200L, "delete", true)]
        [InlineData(false, "q", 100L, "delete", true)]
        // not listed, older than the visit
        [InlineData(false, "q", 99L, "left-alone", true)]
        public void Recovery_TheFileTable(bool isListed, string nowContent, long? nowTime, string expected, bool stillVisits)
        {
            var marker = new List<RewatchFileEntry> { F("keep", 1, "k", mtime: 10) };
            if (isListed) marker.Add(F("f", 1, "x", mtime: 50));
            var current = new List<RewatchFileEntry> { F("keep", 1, "k", mtime: 10) };
            if (nowContent != null) current.Add(F("f", 1, nowContent, mtime: nowTime.Value));
            RewatchRestorePlan plan = RewatchRestorePlan.Compute(marker, current, visitStartedUtcTicks: 100);
            Assert.Equal(expected == "restore", plan.Restore.Contains("f"));
            Assert.Equal(expected == "unchanged", plan.Unchanged.Contains("f"));
            Assert.Equal(expected == "delete", plan.Delete.Contains("f"));
            Assert.Equal(expected == "left-alone", plan.LeftAlone.Contains("f"));
            Assert.Equal(stillVisits, RewatchRecovery.IsFolderStillTheVisits(plan, current, 100, RewatchMarker.CurrentRecoveryRule));
        }

        // The table's last row by the marker's rule (6.4): a marker of 1.0.5 (2), of the builds after it
        // (3) or of this build may ignore an old file that is not in the return point. 0 is a marker with no key
        // (1.0.4), the others are numbers this build does not know.
        [Theory]
        [InlineData(RewatchMarker.CurrentRecoveryRule, 99L, true)]
        [InlineData(RewatchMarker.CurrentRecoveryRule, 100L, true)]
        [InlineData(0, 99L, false)]
        [InlineData(0, 100L, true)]
        [InlineData(1, 99L, false)]
        [InlineData(2, 99L, true)]
        [InlineData(3, 99L, true)]
        [InlineData(5, 99L, false)]
        [InlineData(-1, 99L, false)]
        public void Recovery_AnOldExtraCountsByTheMarkersRule(int rule, long extraTime, bool stillVisits)
        {
            var marker = new List<RewatchFileEntry> { F("keep", 1, "k", mtime: 10) };
            var current = new List<RewatchFileEntry> { F("keep", 1, "k", mtime: 10), F("extra", 1, "q", mtime: extraTime) };
            RewatchRestorePlan plan = RewatchRestorePlan.Compute(marker, current, visitStartedUtcTicks: 100);
            Assert.Equal(stillVisits, RewatchRecovery.IsFolderStillTheVisits(plan, current, 100, rule));
        }

        // The table's Backup/ rows: a listed name is never compared or put back; a new backup
        // follows the same rule as any other unlisted file.
        [Fact]
        public void Recovery_TheFileTable_BackupRows()
        {
            var listedBackup = new RewatchFileEntry { Path = "Backup/old.sfs", IsBackupName = true };
            var marker = new List<RewatchFileEntry> { listedBackup, new RewatchFileEntry { Path = "Backup/gone.sfs", IsBackupName = true } };
            var current = new List<RewatchFileEntry>
            {
                F("Backup/old.sfs", 7, "changed", mtime: 20),
                F("Backup/new.sfs", 1, "n", mtime: 200),
                F("Backup/copied.sfs", 1, "n", mtime: 20),
            };
            RewatchRestorePlan plan = RewatchRestorePlan.Compute(marker, current, visitStartedUtcTicks: 100);
            Assert.Empty(plan.Restore);
            Assert.Equal(new[] { "Backup/old.sfs" }, plan.Unchanged.ToArray());
            Assert.Equal(new[] { "Backup/gone.sfs" }, plan.BackupMissing.ToArray());
            Assert.Equal(new[] { "Backup/new.sfs" }, plan.Delete.ToArray());
            Assert.Equal(new[] { "Backup/copied.sfs" }, plan.LeftAlone.ToArray());
            Assert.True(RewatchRecovery.IsFolderStillTheVisits(plan, current, 100, RewatchMarker.CurrentRecoveryRule));
        }

        // ------------------------------------------------------------------ return point I/O

        private string MakeSave(string name)
        {
            string save = Path.Combine(tempDir, "saves", name);
            Directory.CreateDirectory(Path.Combine(save, "Parsek", "Recordings"));
            Directory.CreateDirectory(Path.Combine(save, "Backup"));
            File.WriteAllText(Path.Combine(save, "persistent.sfs"), "GAME { UT = 1 }");
            File.WriteAllText(Path.Combine(save, "Parsek", "Recordings", "r1.prec"), "trajectory");
            File.WriteAllText(Path.Combine(save, "Backup", "persistent (old).sfs"), "backup");
            return save;
        }

        [Fact]
        public void ReturnPoint_PrepareThenRestorePutsTheFolderBack()
        {
            string save = MakeSave("c1");
            string point = Path.Combine(tempDir, "Rewatch", "c1");
            // The visit starts a second back: Linux stamps a file up to a timer tick (4 ms) behind the
            // clock, so a file written right after the start can read as older than the visit.
            var marker = new RewatchMarker { SaveFolder = "c1", ProcessSessionId = "p", StartedUtcTicks = DateTime.UtcNow.AddSeconds(-1).Ticks };
            Assert.Null(RewatchReturnPoint.Prepare(save, point, marker, null));
            Assert.Contains(logLines, l => l.Contains("[Rewatch]") && l.Contains("Return point saved folder=c1 files=2 "));
            Assert.False(File.Exists(Path.Combine(point, "copy", "Backup", "persistent (old).sfs")));
            RewatchMarker ready = RewatchReturnPoint.ReadMarker(point);
            Assert.Equal(RewatchMarkerPhase.Ready, ready.Phase);
            Assert.Equal(3, ready.Files.Count);

            // The visit writes the save: a changed file, a new sidecar, a deleted one, a new backup.
            File.WriteAllText(Path.Combine(save, "persistent.sfs"), "GAME { UT = 999 }");
            File.WriteAllText(Path.Combine(save, "Parsek", "Recordings", "r2.prec"), "new");
            File.Delete(Path.Combine(save, "Parsek", "Recordings", "r1.prec"));
            File.WriteAllText(Path.Combine(save, "Backup", "persistent (new).sfs"), "nb");

            RewatchReturnPoint.RestoreOutcome outcome = RewatchReturnPoint.Restore(save, point, "Return restore");
            Assert.True(outcome.Ok);
            Assert.True(outcome.Verified);
            Assert.Equal(2, outcome.Restored);
            Assert.Equal(2, outcome.Deleted);
            Assert.Equal("GAME { UT = 1 }", File.ReadAllText(Path.Combine(save, "persistent.sfs")));
            Assert.Equal("trajectory", File.ReadAllText(Path.Combine(save, "Parsek", "Recordings", "r1.prec")));
            Assert.False(File.Exists(Path.Combine(save, "Parsek", "Recordings", "r2.prec")));
            Assert.False(File.Exists(Path.Combine(save, "Backup", "persistent (new).sfs")));
            Assert.True(File.Exists(Path.Combine(save, "Backup", "persistent (old).sfs")));
            Assert.False(Directory.Exists(point));
            Assert.Contains(logLines, l => l.Contains("[Rewatch]")
                && l.Contains("Return restore folder=c1 restored=2 deleted=2 unchanged=1 verified=True"));
        }

        [Fact]
        public void ReturnPoint_AFailedEntrySaveLeavesNoPoint()
        {
            string save = MakeSave("c2");
            string point = Path.Combine(tempDir, "Rewatch", "c2");
            var marker = new RewatchMarker { SaveFolder = "c2" };
            Assert.Equal("entry-save-failed", RewatchReturnPoint.Prepare(save, point, marker, () => null));
            Assert.False(Directory.Exists(point));
        }

        [Fact]
        public void ReturnPoint_RestoreWithNoMarkerRefuses()
        {
            string save = MakeSave("c3");
            RewatchReturnPoint.RestoreOutcome outcome = RewatchReturnPoint.Restore(save, Path.Combine(tempDir, "none"), null);
            Assert.False(outcome.Ok);
            Assert.Equal("no-marker", outcome.Problem);
        }

        [Fact]
        public void Recovery_RunPutsBackAnOtherProcessesUnfinishedVisit()
        {
            string save = MakeSave("c4");
            string root = Path.Combine(tempDir, "Rewatch");
            string point = Path.Combine(root, "c4");
            var marker = new RewatchMarker
            {
                SaveFolder = "c4",
                ProcessSessionId = "crashed-process",
                StartedUtcTicks = DateTime.UtcNow.AddMinutes(-5).Ticks,
            };
            Assert.Null(RewatchReturnPoint.Prepare(save, point, marker, null));
            File.WriteAllText(Path.Combine(save, "persistent.sfs"), Rewound(marker.StartedUtcTicks));
            var restoredFolders = new List<string>();
            int restored = RewatchRecoveryAddon.RunRecovery(root, "this-process", false,
                f => Path.Combine(tempDir, "saves", f), restoredFolders);
            Assert.Equal(1, restored);
            Assert.Equal(new[] { "c4" }, restoredFolders.ToArray());
            Assert.Equal("GAME { UT = 1 }", File.ReadAllText(Path.Combine(save, "persistent.sfs")));
            Assert.Contains(logLines, l => l.Contains("[Rewatch]") && l.Contains("Recovered unfinished rewatch folder=c4 restored=1 deleted=0"));
            // The pass itself posts nothing: in Awake stock refuses every post (its scene load
            // is still in progress), so the addon posts from a later main-menu frame.
            Assert.DoesNotContain(screenMessages, m => m.Contains("Your save was put back"));
            Assert.Equal(RecoveryMessageStep.Posted, RewatchRecoveryAddon.TickRecoveryMessage("c4", 2));
            Assert.Contains(screenMessages, m => m == RewatchPutBackGate.RecoveryMessage);
            // The message is logged with its posted flag (lane MRW-4 pins it).
            Assert.Contains(logLines, l => l.Contains("[Rewatch]") && l.Contains("Recovery message shown folder=c4 posted=True frames=2"));
        }

        // What the game writes inside a visit, as far as the recovery reads it: the visit's stamp and
        // a clock that is still savedAtUT.
        private static string Rewound(long startedUtcTicks) => "GAME\n{\n\tSCENARIO\n\t{\n\t\tname = ParsekScenario\n\t\tsavedAtUT = 5\n\t\trewatchVisit = "
            + startedUtcTicks.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + "\n\t}\n\tFLIGHTSTATE\n\t{\n\t\tUT = 5\n\t}\n}\n";

        // A marker as the builds between 1.0.5 and the stamp left it: the dates alone decide.
        private static void JudgeByDates(string point)
        {
            RewatchMarker m = RewatchReturnPoint.ReadMarker(point);
            m.RecoveryRule = RewatchMarker.RecoveryRuleDates;
            RewatchReturnPoint.WriteMarker(point, m);
        }

        // The copy as a save of its own beside the save.
        private string OwnSave(string name, DateTime started) =>
            Path.Combine(tempDir, "saves", RewatchOwnSave.NameFor(name, started.Ticks));

        // A crashed visit's save on disk: entered 5 minutes ago, every entry file older than that.
        private string MakeCrashedVisit(string name, out string root, out DateTime started)
        {
            string save = MakeSave(name);
            root = Path.Combine(tempDir, "Rewatch");
            started = DateTime.UtcNow.AddMinutes(-5);
            foreach (string f in Directory.GetFiles(save, "*", SearchOption.AllDirectories))
                File.SetLastWriteTimeUtc(f, started.AddDays(-1));
            var marker = new RewatchMarker
            {
                SaveFolder = name,
                ProcessSessionId = "crashed-process",
                StartedUtcTicks = started.Ticks,
            };
            Assert.Null(RewatchReturnPoint.Prepare(save, Path.Combine(root, name), marker, null));
            // The visit's own writes: the rewound game, and a new sidecar.
            File.WriteAllText(Path.Combine(save, "persistent.sfs"), Rewound(started.Ticks));
            File.WriteAllText(Path.Combine(save, "Parsek", "Recordings", "visit.prec"), "visit");
            return save;
        }

        // catches: a file moved in the visit (the collector's quarantine, a replaced head filed
        // in _versions) keeps its old time, read as "the folder changed before the visit": the
        // save stayed rewound and Rewatch stayed greyed for good. A player's own old file is
        // left where it is.
        [Fact]
        public void Recovery_AFileMovedInTheVisitOrAnOldExtraDoesNotStopTheRestoreAndIsNeverDeleted()
        {
            string root;
            DateTime started;
            string save = MakeCrashedVisit("c7", out root, out started);
            string recordings = Path.Combine(save, "Parsek", "Recordings");
            string quarantine = Path.Combine(recordings, "_quarantine", "2026-12-15");
            Directory.CreateDirectory(quarantine);
            File.Move(Path.Combine(recordings, "r1.prec"), Path.Combine(quarantine, "r1.prec"));
            string own = Path.Combine(save, "my notes.txt");
            File.WriteAllText(own, "mine");
            File.SetLastWriteTimeUtc(own, started.AddDays(-30));

            int restored = RewatchRecoveryAddon.RunRecovery(root, "this-process", false,
                f => Path.Combine(tempDir, "saves", f), null);

            Assert.Equal(1, restored);
            Assert.Equal("GAME { UT = 1 }", File.ReadAllText(Path.Combine(save, "persistent.sfs")));
            Assert.Equal("trajectory", File.ReadAllText(Path.Combine(recordings, "r1.prec")));
            Assert.False(File.Exists(Path.Combine(recordings, "visit.prec")));
            Assert.Equal("trajectory", File.ReadAllText(Path.Combine(quarantine, "r1.prec")));
            Assert.Equal("mine", File.ReadAllText(own));
            Assert.False(Directory.Exists(Path.Combine(root, "c7")));
            Assert.Contains(logLines, l => l.Contains("Recovered unfinished rewatch folder=c7 restored=2 deleted=1 unchanged=1 verified=True")
                && l.Contains(" leftAlone=2"));
            Assert.Contains(logLines, l => l.Contains("restore left alone folder=c7 files=2") && l.Contains("my notes.txt"));
            Assert.Contains(logLines, l => l.Contains("recovery: compared folder=c7") && l.Contains("stillTheVisits=True leftAlone=2"));
            Assert.DoesNotContain(logLines, l => l.Contains("changed before the visit started"));
        }

        // catches: the relaxed rule letting a listed file that another tool put there with an
        // older date be overwritten: that folder is not the visit's, nothing is touched. (A marker of
        // this build asks the career file instead: RewatchPutBackTests.)
        [Fact]
        public void Recovery_AListedFileChangedBeforeTheVisitStillSkipsAndTouchesNothing()
        {
            string root;
            DateTime started;
            string save = MakeCrashedVisit("c8", out root, out started);
            JudgeByDates(Path.Combine(root, "c8"));
            string listed = Path.Combine(save, "Parsek", "Recordings", "r1.prec");
            File.WriteAllText(listed, "from a backup");
            File.SetLastWriteTimeUtc(listed, started.AddDays(-2));

            int restored = RewatchRecoveryAddon.RunRecovery(root, "this-process", false,
                f => Path.Combine(tempDir, "saves", f), null);

            Assert.Equal(0, restored);
            Assert.Equal("from a backup", File.ReadAllText(listed));
            Assert.Equal(Rewound(started.Ticks), File.ReadAllText(Path.Combine(save, "persistent.sfs")));
            Assert.True(File.Exists(Path.Combine(save, "Parsek", "Recordings", "visit.prec")));
            Assert.Equal("GAME { UT = 1 }", File.ReadAllText(Path.Combine(OwnSave("c8", started), "persistent.sfs")));
            Assert.Contains(logLines, l => l.Contains("recovery: folder=c8 changed before the visit started"));
        }

        private int RunRecoveryAs(string process, string root)
        {
            return RewatchRecoveryAddon.RunRecovery(root, process, false, f => Path.Combine(tempDir, "saves", f), null);
        }

        // The marker as a build without the recovery rule key (1.0.4) left it.
        private static void StripRecoveryRule(string point)
        {
            string path = Path.Combine(point, RewatchReturnPoint.MarkerFileName);
            File.WriteAllLines(path, File.ReadAllLines(path).Where(l => !l.Contains("recoveryRule")).ToArray());
        }

        // catches: a 1.0.4 marker whose recovery that build skipped for a moved file judged by
        // the newer rule: the first start restored the entry copy over everything played since.
        [Fact]
        public void Recovery_AMarkerSkippedBy104AndPlayedOnSinceIsNeverRestored()
        {
            string root;
            DateTime started;
            string save = MakeCrashedVisit("rv1", out root, out started);
            string point = Path.Combine(root, "rv1");
            Assert.Equal(RewatchMarker.CurrentRecoveryRule, RewatchReturnPoint.ReadMarker(point).RecoveryRule);
            StripRecoveryRule(point);
            Assert.Equal(0, RewatchReturnPoint.ReadMarker(point).RecoveryRule);
            string recordings = Path.Combine(save, "Parsek", "Recordings");
            string quarantine = Path.Combine(recordings, "_quarantine", "2026-12-05");
            Directory.CreateDirectory(quarantine);
            File.Move(Path.Combine(recordings, "r1.prec"), Path.Combine(quarantine, "r1.prec"));
            File.WriteAllText(Path.Combine(save, "persistent.sfs"), "GAME { UT = 999 }");
            File.WriteAllText(Path.Combine(recordings, "newflight.prec"), "ten days of flights");

            Assert.Equal(0, RunRecoveryAs("this-process", root));

            Assert.Equal("GAME { UT = 999 }", File.ReadAllText(Path.Combine(save, "persistent.sfs")));
            Assert.True(File.Exists(Path.Combine(recordings, "newflight.prec")));
            // The copy is whole as a save of its own, and Rewatch works again in that save.
            string own = OwnSave("rv1", started);
            Assert.Equal("GAME { UT = 1 }", File.ReadAllText(Path.Combine(own, "persistent.sfs")));
            Assert.Equal("trajectory", File.ReadAllText(Path.Combine(own, "Parsek", "Recordings", "r1.prec")));
            Assert.False(RewatchReturnPoint.MarkerExists(root, "rv1"));
            Assert.Contains(logLines, l => l.Contains("[INFO][Rewatch]")
                && l.Contains("recovery: skip is final folder=rv1 reason=folder-changed recorded=marker keptAs=- ownSave=rv1 (before rewatch "));
        }

        // A marker with no key whose folder has no old extra is still an unfinished visit.
        [Fact]
        public void Recovery_AnOlderBuildsMarkerWithNoOldExtraStillRestores()
        {
            string root;
            DateTime started;
            string save = MakeCrashedVisit("rv0", out root, out started);
            StripRecoveryRule(Path.Combine(root, "rv0"));
            string recordings = Path.Combine(save, "Parsek", "Recordings");
            File.Move(Path.Combine(recordings, "visit.prec"), Path.Combine(recordings, "visit.pann"));
            Assert.Equal(1, RunRecoveryAs("this-process", root));
            Assert.Equal("GAME { UT = 1 }", File.ReadAllText(Path.Combine(save, "persistent.sfs")));
        }

        // catches: a skip that leaves the marker Ready: once the player's own writes make every
        // file newer than the visit, the next start restored over them.
        [Fact]
        public void Recovery_ASkipIsFinalWhateverTheFolderHoldsAtALaterStart()
        {
            string root;
            DateTime started;
            string save = MakeCrashedVisit("rv2", out root, out started);
            string persistent = Path.Combine(save, "persistent.sfs");
            File.WriteAllText(persistent, "my own backup");
            File.SetLastWriteTimeUtc(persistent, started.AddDays(-2));
            Assert.Equal(0, RunRecoveryAs("p2", root));
            File.WriteAllText(persistent, "played on");
            Assert.Equal(0, RunRecoveryAs("p3", root));
            Assert.Equal("played on", File.ReadAllText(persistent));
        }

        // A crash of the visit that the recovery skips, ready for its skip to be stopped halfway.
        private string MakeSkippedCase(string name, out string root, out string point, out DateTime started)
        {
            string save = MakeCrashedVisit(name, out root, out started);
            point = Path.Combine(root, name);
            string persistent = Path.Combine(save, "persistent.sfs");
            File.WriteAllText(persistent, "my own backup");
            File.SetLastWriteTimeUtc(persistent, started.AddDays(-2));
            return save;
        }

        // Played on after the skip, then the next start: nothing is restored, the copy is still whole.
        private void AssertPlayedOnSurvivesTheNextStart(string name, string save, string root, DateTime started)
        {
            string persistent = Path.Combine(save, "persistent.sfs");
            File.WriteAllText(persistent, "played on");
            Assert.Equal(0, RunRecoveryAs("later", root));
            Assert.Equal("played on", File.ReadAllText(persistent));
            string copy = Path.Combine(OwnSave(name, started), "persistent.sfs");
            if (!File.Exists(copy))
                copy = Path.Combine(root, name, "copy", "persistent.sfs");
            Assert.Equal("GAME { UT = 1 }", File.ReadAllText(copy));
        }

        // Crash after the mark, before the move: the phase is on disk in the root.
        [Fact]
        public void SkipCrash_BetweenTheMarkAndTheMove_TheNextStartOnlyMoves()
        {
            string root, point; DateTime started;
            string save = MakeSkippedCase("sc1", out root, out point, out started);
            RewatchMarker m = RewatchReturnPoint.ReadMarker(point);
            m.Phase = RewatchMarkerPhase.Skipped;
            RewatchReturnPoint.WriteMarker(point, m);
            Assert.True(RewatchReturnPoint.MarkerExists(root, "sc1"));
            AssertPlayedOnSurvivesTheNextStart("sc1", save, root, started);
            Assert.False(Directory.Exists(point));
            Assert.Contains(logLines, l => l.Contains("skip is final folder=sc1 reason=skipped-earlier recorded=marker keptAs=- ownSave=sc1 (before rewatch "));
        }

        // catches: a crash inside the marker's write read as "no marker", whose sweep deleted the
        // copy (a build that deleted the marker before moving its temp in).
        [Theory]
        [InlineData((int)RewatchMarkerPhase.Skipped)]
        [InlineData((int)RewatchMarkerPhase.Restoring)]
        public void SkipCrash_InsideTheMarkersWrite_TheMarkerIsPutBackNeverSwept(int phase)
        {
            string root, point; DateTime started;
            string save = MakeSkippedCase("sc2", out root, out point, out started);
            RewatchMarker m = RewatchReturnPoint.ReadMarker(point);
            m.Phase = (RewatchMarkerPhase)phase;
            RewatchReturnPoint.WriteMarker(point, m);
            string path = Path.Combine(point, RewatchReturnPoint.MarkerFileName);
            File.Move(path, path + ".tmp");
            Assert.True(RewatchReturnPoint.MarkerExists(root, "sc2"));
            Assert.Equal(0, RunRecoveryAs("next", root));
            AssertPlayedOnSurvivesTheNextStart("sc2", save, root, started);
            Assert.Contains(logLines, l => l.Contains("marker put back from an interrupted write dir=sc2"));
        }

        // The swap's own backup (its move-aside fallback) left alone: the old marker is back.
        [Fact]
        public void SkipCrash_InsideTheSwapFallback_TheOldMarkerIsPutBackNeverSwept()
        {
            string root, point; DateTime started;
            string save = MakeSkippedCase("sc3", out root, out point, out started);
            string path = Path.Combine(point, RewatchReturnPoint.MarkerFileName);
            File.Move(path, path + ".bak." + Guid.NewGuid().ToString("N"));
            Assert.Equal(0, RunRecoveryAs("next", root));
            AssertPlayedOnSurvivesTheNextStart("sc3", save, root, started);
        }

        // A lone temp of the entry itself is still swept: the visit never began.
        [Theory]
        [InlineData((int)RewatchMarkerPhase.Copying)]
        [InlineData((int)RewatchMarkerPhase.Ready)]
        public void SkipCrash_ALoneTempOfTheEntryIsSwept(int phase)
        {
            string root; DateTime started;
            MakeCrashedVisit("sc4", out root, out started);
            string point = Path.Combine(root, "sc4");
            RewatchMarker m = RewatchReturnPoint.ReadMarker(point);
            m.Phase = (RewatchMarkerPhase)phase;
            RewatchReturnPoint.WriteMarker(point, m);
            string path = Path.Combine(point, RewatchReturnPoint.MarkerFileName);
            File.Move(path, path + ".tmp");
            Assert.Equal(0, RunRecoveryAs("next", root));
            Assert.False(Directory.Exists(point));
        }

        // An unreadable lone temp beside a copy, or two swap backups: kept, never swept, and no
        // new visit may copy over it.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SkipCrash_AMarkerThatCannotBePutBackKeepsThePoint(bool twoBackups)
        {
            string root; DateTime started;
            string save = MakeCrashedVisit("sc5", out root, out started);
            string point = Path.Combine(root, "sc5");
            string path = Path.Combine(point, RewatchReturnPoint.MarkerFileName);
            if (twoBackups)
            {
                File.Copy(path, path + ".bak." + Guid.NewGuid().ToString("N"));
                File.Move(path, path + ".bak." + Guid.NewGuid().ToString("N"));
            }
            else
            {
                File.Delete(path);
                File.WriteAllText(path + ".tmp", "");
            }
            Assert.Equal(0, RunRecoveryAs("next", root));
            Assert.Equal("GAME { UT = 1 }", File.ReadAllText(Path.Combine(point, "copy", "persistent.sfs")));
            Assert.Equal(Rewound(started.Ticks), File.ReadAllText(Path.Combine(save, "persistent.sfs")));
            Assert.True(RewatchReturnPoint.MarkerExists(root, "sc5"));
            Assert.Contains(logLines, l => l.Contains("recovery: folder=sc5 marker not put back"));
        }

        // catches: a skip whose marker cannot be written staying a Ready marker. A directory under
        // the temp's name refuses the write on every platform; a file under the kept name refuses
        // the move.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SkipWriteFails_TheNoteOrTheMoveStandsForIt(bool moveFailsToo)
        {
            string root, point; DateTime started;
            string save = MakeSkippedCase("sc6", out root, out point, out started);
            Directory.CreateDirectory(Path.Combine(point, RewatchReturnPoint.MarkerFileName + ".tmp"));
            string keptRoot = Path.Combine(tempDir, RewatchReturnPoint.KeptDirName);
            if (moveFailsToo)
            {
                File.WriteAllText(keptRoot, "");
                RewatchOwnSave.StepForTesting = step => throw new IOException("refused");
            }
            Assert.Equal(0, RunRecoveryAs("next", root));
            Assert.True(File.Exists(RewatchReturnPoint.SkipNotePath(save, started.Ticks)));
            Assert.Equal(moveFailsToo, Directory.Exists(point));
            Assert.Contains(logLines, l => l.Contains("skip is final folder=sc6 reason=folder-changed recorded=note keptAs=- ownSave="
                + (moveFailsToo ? "-" : "sc6 (before rewatch ")));
            if (moveFailsToo)
            {
                Assert.Equal(RewatchMarkerPhase.Ready, RewatchReturnPoint.ReadMarker(point).Phase);
                // The restore itself refuses too.
                Assert.Equal("recovery-skipped", RewatchReturnPoint.Restore(save, point, null).Problem);
            }
            AssertPlayedOnSurvivesTheNextStart("sc6", save, root, started);
            // Once both can be written again the next start finishes the job.
            if (moveFailsToo)
            {
                File.Delete(keptRoot);
                RewatchOwnSave.StepForTesting = null;
                Directory.Delete(Path.Combine(point, RewatchReturnPoint.MarkerFileName + ".tmp"));
                AssertPlayedOnSurvivesTheNextStart("sc6", save, root, started);
                Assert.False(RewatchReturnPoint.MarkerExists(root, "sc6"));
            }
        }

        // Nothing can be written anywhere: said in a Warn, and while the marker still cannot be
        // written a later start cannot restore either (the restore writes its phase first).
        [Fact]
        public void SkipWriteFails_Everywhere_WarnsAndTheRestoreNeedsTheSameWrite()
        {
            string root, point; DateTime started;
            string save = MakeSkippedCase("sc7", out root, out point, out started);
            Directory.CreateDirectory(Path.Combine(point, RewatchReturnPoint.MarkerFileName + ".tmp"));
            File.WriteAllText(Path.Combine(tempDir, RewatchReturnPoint.KeptDirName), "");
            RewatchOwnSave.StepForTesting = step => throw new IOException("refused");
            Directory.CreateDirectory(RewatchReturnPoint.SkipNotePath(save, started.Ticks));
            Assert.Equal(0, RunRecoveryAs("next", root));
            Assert.Contains(logLines, l => l.Contains("[WARN][Rewatch]") && l.Contains("skip is final folder=sc7")
                && l.Contains("recorded=none keptAs=- ownSave=-: nothing could be written"));
            AssertPlayedOnSurvivesTheNextStart("sc7", save, root, started);
        }

        // The copy that cannot become a save of its own: a second skip of the same visit start never
        // lands on the first one's kept point, and a new visit after a skip leaves the kept one alone.
        [Fact]
        public void Skip_KeptNamesNeverCollideAndANewVisitStartsClean()
        {
            string root, point; DateTime started;
            string save = MakeSkippedCase("sc8", out root, out point, out started);
            string kept = Path.Combine(tempDir, RewatchReturnPoint.KeptDirName, RewatchReturnPoint.KeptNameFor("sc8", started.Ticks));
            Directory.CreateDirectory(kept);
            RewatchOwnSave.StepForTesting = step => throw new IOException("refused");
            Assert.Equal(0, RunRecoveryAs("next", root));
            Assert.Empty(Directory.GetFileSystemEntries(kept));
            Assert.True(File.Exists(Path.Combine(kept + "-2", "copy", "persistent.sfs")));

            Assert.False(RewatchReturnPoint.MarkerExists(root, "sc8"));
            var again = new RewatchMarker { SaveFolder = "sc8", ProcessSessionId = "next", StartedUtcTicks = DateTime.UtcNow.Ticks };
            Assert.Null(RewatchReturnPoint.Prepare(save, point, again, null));
            File.WriteAllText(Path.Combine(save, "persistent.sfs"), "visit two");
            Assert.True(RewatchReturnPoint.Restore(save, point, "Return restore").Ok);
            Assert.Equal("my own backup", File.ReadAllText(Path.Combine(save, "persistent.sfs")));
            Assert.Equal("GAME { UT = 1 }", File.ReadAllText(Path.Combine(kept + "-2", "copy", "persistent.sfs")));
        }

        [Fact]
        public void Skip_TheKeptNameReadsTheFolderAndTheStart()
        {
            Assert.Equal("Parsek C1-20261215-210405",
                RewatchReturnPoint.KeptNameFor("Parsek C1", new DateTime(2026, 12, 15, 21, 4, 5, DateTimeKind.Utc).Ticks));
            Assert.Equal("a-00010101-000000", RewatchReturnPoint.KeptNameFor("a", -5));
        }

        // Another program's handle on one file. False where the platform lets others read it anyway.
        private static FileStream HoldOpen(string path)
        {
            var held = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            try
            {
                using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) { }
                held.Dispose();
                return null;
            }
            catch (IOException)
            {
                return held;
            }
        }

        // catches: one file held open for a moment at the start after a crash (a sync or backup
        // tool, the old game still closing) read as a damaged return point and given up for good.
        // The file itself, or the return point's copy of it.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Recovery_AnUnchangedFileSomeoneHoldsOpenDoesNotStopTheRestore(bool holdTheCopy)
        {
            string root; DateTime started;
            string save = MakeCrashedVisit("lk1", out root, out started);
            string rel = Path.Combine("Parsek", "Recordings", "r1.prec");
            using (FileStream held = HoldOpen(holdTheCopy ? Path.Combine(root, "lk1", "copy", rel) : Path.Combine(save, rel)))
            {
                if (held == null) return;
                Assert.Equal(1, RunRecoveryAs("p2", root));
            }
            Assert.Equal("GAME { UT = 1 }", File.ReadAllText(Path.Combine(save, "persistent.sfs")));
            Assert.Contains(logLines, l => l.Contains("recovery: compared folder=lk1") && l.Contains(" unreadable=1 "));
            Assert.Contains(logLines, l => l.Contains("[WARN][Rewatch]")
                && l.Contains("files that could not be read=1 first=Parsek/Recordings/r1.prec (IOException)"));
            Assert.DoesNotContain(logLines, l => l.Contains("skip is final"));
            // A copy that could not be deleted is swept later, and never restored a second time.
            File.WriteAllText(Path.Combine(save, "persistent.sfs"), "GAME { UT = 50 }");
            Assert.Equal(0, RunRecoveryAs("p3", root));
            Assert.Equal("GAME { UT = 50 }", File.ReadAllText(Path.Combine(save, "persistent.sfs")));
            Assert.False(Directory.Exists(Path.Combine(root, "lk1")));
        }

        // A file the visit rewrote, held open at one start: that start cannot restore it and says
        // so, and the next one puts the save back (the review's case).
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Recovery_AChangedFileSomeoneHoldsOpenIsPutBackAtTheNextStart(bool holdTheCopy)
        {
            string root; DateTime started;
            string save = MakeCrashedVisit("lk2", out root, out started);
            string persistent = Path.Combine(save, "persistent.sfs");
            using (FileStream held = HoldOpen(holdTheCopy ? Path.Combine(root, "lk2", "copy", "persistent.sfs") : persistent))
            {
                if (held == null) return;
                Assert.Equal(0, RunRecoveryAs("p2", root));
            }
            Assert.Equal(Rewound(started.Ticks), File.ReadAllText(persistent));
            Assert.True(RewatchReturnPoint.MarkerExists(root, "lk2"));
            Assert.DoesNotContain(logLines, l => l.Contains("skip is final"));
            Assert.Equal(1, RunRecoveryAs("p3", root));
            Assert.Equal("GAME { UT = 1 }", File.ReadAllText(persistent));
        }

        // An unlisted file is judged by its date alone: an old one held open is left alone, and
        // one the visit made that cannot be deleted yet is retried at the next start.
        [Fact]
        public void Recovery_AnUnlistedFileSomeoneHoldsOpenNeverGivesThePointUp()
        {
            string root; DateTime started;
            string save = MakeCrashedVisit("lk3", out root, out started);
            string own = Path.Combine(save, "my notes.txt");
            File.WriteAllText(own, "mine");
            File.SetLastWriteTimeUtc(own, started.AddDays(-30));
            string made = Path.Combine(save, "Parsek", "Recordings", "visit.prec");
            using (FileStream a = HoldOpen(own))
            using (FileStream b = HoldOpen(made))
            {
                if (a == null || b == null) return;
                RunRecoveryAs("p2", root);
            }
            Assert.DoesNotContain(logLines, l => l.Contains("skip is final"));
            RunRecoveryAs("p3", root);
            Assert.Equal("GAME { UT = 1 }", File.ReadAllText(Path.Combine(save, "persistent.sfs")));
            Assert.Equal("mine", File.ReadAllText(own));
            Assert.False(File.Exists(made));
        }

        // A listed file put there with a date before the visit is a reason to skip even when it
        // cannot be read: its date says it.
        [Fact]
        public void Recovery_AnOlderListedFileSomeoneHoldsOpenStillSkips()
        {
            string root; DateTime started;
            string save = MakeCrashedVisit("lk4", out root, out started);
            JudgeByDates(Path.Combine(root, "lk4"));
            string listed = Path.Combine(save, "Parsek", "Recordings", "r1.prec");
            File.WriteAllText(listed, "from a backup");
            File.SetLastWriteTimeUtc(listed, started.AddDays(-2));
            using (FileStream held = HoldOpen(listed))
            {
                if (held == null) return;
                Assert.Equal(0, RunRecoveryAs("p2", root));
            }
            Assert.Equal("from a backup", File.ReadAllText(listed));
            Assert.Equal(Rewound(started.Ticks), File.ReadAllText(Path.Combine(save, "persistent.sfs")));
            Assert.Contains(logLines, l => l.Contains("skip is final folder=lk4 reason=folder-changed"));
        }

        // started 100, recorded 50: the recorded date, or none recorded and one before the visit.
        [Theory]
        [InlineData(50L, 50L, 1L, true)]
        [InlineData(50L, 49L, 1L, false)]
        [InlineData(50L, 51L, 1L, false)]
        [InlineData(50L, 200L, 1L, false)]
        [InlineData(50L, 50L, 2L, false)]
        [InlineData(0L, 99L, 1L, true)]
        [InlineData(0L, 100L, 1L, false)]
        [InlineData(0L, 99L, 2L, false)]
        public void Recovery_AnUnreadableFileIsJudgedBySizeAndDate(long recorded, long now, long size, bool unchanged)
        {
            Assert.Equal(unchanged, RewatchRecovery.IsUnreadableFileUnchanged(
                F("f", 1, null, mtime: recorded), F("f", size, null, mtime: now), 100));
        }

        // What a visit never writes: a new recording's trajectory head, a named save in the root.
        [Theory]
        [InlineData("Parsek/Recordings/abc.prec", true)]
        [InlineData("parsek\\recordings\\ABC.PREC", true)]
        [InlineData("quicksave.sfs", true)]
        [InlineData("My Save.SFS", true)]
        [InlineData("parsek_rw_4f0297.sfs", false)]
        [InlineData("parsek_career_start.sfs", false)]
        [InlineData("Parsek_TempRP_rp1.sfs", false)]
        [InlineData("parsek_rw_4f0297.loadmeta", false)]
        [InlineData("persistent.sfs.tmp", false)]
        [InlineData("Backup/persistent (1).sfs", false)]
        [InlineData("Parsek/RewindPoints/rp.sfs", false)]
        [InlineData("Parsek/Recordings/abc.prec.txt", false)]
        [InlineData("Parsek/Recordings/abc.prec.tmp", false)]
        [InlineData("Parsek/Recordings/_versions/abc.prec", false)]
        [InlineData("Parsek/Recordings/_quarantine/2026-12-05/abc.prec", false)]
        public void Recovery_PlayedOnEvidenceIsWhatNoVisitWrites(string path, bool evidence)
        {
            Assert.Equal(evidence, RewatchRecovery.IsPlayedOnEvidence(path));
        }

        // catches: 1.0.4 skipped on a LISTED old file, the player went on, and every file is newer
        // than the visit by now: only what they made since tells. A marker of a build that kept the
        // save closed is never judged by it.
        [Theory]
        [InlineData("Parsek/Recordings/newflight.prec", true, false)]
        [InlineData("quicksave.sfs", true, false)]
        [InlineData("quicksave.sfs", false, true)]
        [InlineData("Parsek/Recordings/newflight.prec", false, true)]
        [InlineData("parsek_rw_4f0297.sfs", true, true)]
        public void Recovery_AnOlderMarkerSkipsOnAFileMadeByPlayAfterTheVisit(string made, bool olderMarker, bool restored)
        {
            string root; DateTime started;
            string save = MakeCrashedVisit("rv3", out root, out started);
            File.Delete(Path.Combine(save, "Parsek", "Recordings", "visit.prec"));
            if (olderMarker)
                StripRecoveryRule(Path.Combine(root, "rv3"));
            else
                JudgeByDates(Path.Combine(root, "rv3"));
            string persistent = Path.Combine(save, "persistent.sfs");
            File.WriteAllText(persistent, "GAME { UT = 999 }");
            File.WriteAllText(Path.Combine(save, made), "played on");
            Assert.Equal(restored ? 1 : 0, RunRecoveryAs("next", root));
            Assert.Equal(restored ? "GAME { UT = 1 }" : "GAME { UT = 999 }", File.ReadAllText(persistent));
            Assert.Equal(!restored, File.Exists(Path.Combine(save, made)));
        }

        // The ordinary leave follows the same rule: an old file that appeared in the visit stays.
        [Fact]
        public void ReturnPoint_RestoreLeavesAnOldExtraAlone()
        {
            string root;
            DateTime started;
            string save = MakeCrashedVisit("c9", out root, out started);
            string own = Path.Combine(save, "Ships.zip");
            File.WriteAllText(own, "mine");
            File.SetLastWriteTimeUtc(own, started.AddTicks(-TimeSpan.TicksPerSecond));
            RewatchReturnPoint.RestoreOutcome outcome = RewatchReturnPoint.Restore(save, Path.Combine(root, "c9"), "Return restore");
            Assert.True(outcome.Ok);
            Assert.True(outcome.Verified);
            Assert.Equal(1, outcome.LeftAlone);
            Assert.Equal(1, outcome.Deleted);
            Assert.Equal("mine", File.ReadAllText(own));
        }

        // catches: the recovery's screen message posted from the addon's Awake, where stock's
        // ScreenMessages refuses it (sceneLoadInProgress until onLevelWasLoaded, a frame later),
        // so the player never saw it (todo REWATCH-RECOVERY-MESSAGE-NOT-SHOWN, lane MRW-4).
        [Fact]
        public void Recovery_MessageWaitsForAFrameStockTakesAndGivesUpAtTheBound()
        {
            Assert.Equal(RecoveryMessageStep.Nothing, RewatchRecovery.DecideRecoveryMessage(false, false, 1));
            Assert.Equal(RecoveryMessageStep.Posted, RewatchRecovery.DecideRecoveryMessage(true, true, 1));
            Assert.Equal(RecoveryMessageStep.KeepWaiting, RewatchRecovery.DecideRecoveryMessage(true, false, 1));
            Assert.Equal(RecoveryMessageStep.KeepWaiting,
                RewatchRecovery.DecideRecoveryMessage(true, false, RewatchRecovery.RecoveryMessageMaxFrames - 1));
            Assert.Equal(RecoveryMessageStep.GiveUp,
                RewatchRecovery.DecideRecoveryMessage(true, false, RewatchRecovery.RecoveryMessageMaxFrames));
            Assert.Equal(RecoveryMessageStep.Posted,
                RewatchRecovery.DecideRecoveryMessage(true, true, RewatchRecovery.RecoveryMessageMaxFrames));
            // No folder: nothing is posted and nothing is logged.
            Assert.Equal(RecoveryMessageStep.Nothing, RewatchRecoveryAddon.TickRecoveryMessage(null, 1));
            Assert.Empty(screenMessages);
            Assert.DoesNotContain(logLines, l => l.Contains("Recovery message shown"));
        }

        // catches: the post moving back into Awake (the restore must stay there, the message
        // must not).
        [Fact]
        public void Wiring_TheRecoveryMessageIsPostedFromUpdateNotAwake()
        {
            string addon = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "RewatchRecoveryAddon.cs"));
            string awake = FarWatchSource.Body(addon, "public void Awake()");
            string update = FarWatchSource.Body(addon, "public void Update()");
            Assert.Contains("RunRecovery(", awake);
            Assert.DoesNotContain("ScreenMessage", awake);
            Assert.Contains("TickRecoveryMessage(", update);
            string run = FarWatchSource.Body(addon, "internal static int RunRecovery(");
            Assert.DoesNotContain("ScreenMessage", run);
        }

        [Fact]
        public void Recovery_RunSweepsACopyingMarkerAndLeavesTheSaveAlone()
        {
            string save = MakeSave("c5");
            string root = Path.Combine(tempDir, "Rewatch");
            string point = Path.Combine(root, "c5");
            RewatchReturnPoint.WriteMarker(point, new RewatchMarker
            {
                Phase = RewatchMarkerPhase.Copying, SaveFolder = "c5", ProcessSessionId = "crashed",
            });
            File.WriteAllText(Path.Combine(save, "persistent.sfs"), "GAME { UT = 7 }");
            Assert.Equal(0, RewatchRecoveryAddon.RunRecovery(root, "this", false, f => Path.Combine(tempDir, "saves", f)));
            Assert.False(Directory.Exists(point));
            Assert.Equal("GAME { UT = 7 }", File.ReadAllText(Path.Combine(save, "persistent.sfs")));
        }

        // catches: Rewatch offered for a flight whose ghost is never drawn (it stayed on the
        // launch site, owner ruling 2026-10-25): the visit would show an empty pad.
        [Fact]
        public void Entry_AFlightThatNeverLeftTheLaunchSiteIsRefusedWithItsReason()
        {
            RewatchEntryInputs i = AllowedInputs();
            i.RootNeverLeftLaunchSite = true;
            RewatchEntryVerdict v = RewatchDecisions.EvaluateEntry(i);
            Assert.False(v.Allowed);
            Assert.Equal(RewatchDecisions.TokenNeverLaunched, v.Token);
            Assert.Equal(RewatchDecisions.HoverNeverLaunched, v.Hover);
        }

        // ------------------------------------------------------------------ session (static)

        private static Recording CommittedOf(string treeId, string id, bool enabled)
        {
            var rec = new Recording { RecordingId = id, TreeId = treeId, VesselName = id, PlaybackEnabled = enabled };
            rec.Points.Add(new TrajectoryPoint { ut = 100.0, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = 200.0, bodyName = "Kerbin" });
            return rec;
        }

        // catches: a Rewatch of a mission whose ghosts are switched off in the Recordings tab
        // flying an empty pad, or the visit touching the switches of the other missions.
        [Fact]
        public void Session_TheVisitsFlightShowsTheMissionsGhostsThoughTheyAreSwitchedOff()
        {
            RecordingStore.ResetForTesting();
            try
            {
                Recording root = CommittedOf("t1", "r1", false);
                Recording booster = CommittedOf("t1", "r2", false);
                Recording other = CommittedOf("t2", "r3", false);
                foreach (Recording r in new[] { root, booster, other })
                    RecordingStore.AddRecordingWithTreeForTesting(r, r.TreeId);
                RewatchSession.RealtimeForTesting = () => 0f;
                RewatchSession.SetStateForTesting(RewatchState.Rewinding, "t1", "r1");
                RewatchSession.OnScenarioLoad(GameScenes.SPACECENTER, null);

                // Up to the flight start, which needs the game and so aborts here.
                for (int i = 0; i < RewatchDecisions.RewoundSceneSettleFrames + 1; i++)
                    RewatchSession.Tick();

                Assert.Contains(logLines, l => l.Contains("Aborted phase=Rewinding reason=flight-start-threw"));
                Assert.True(root.PlaybackEnabled);
                Assert.True(booster.PlaybackEnabled);
                Assert.False(other.PlaybackEnabled);
                Assert.Contains(logLines, l => l.Contains("[INFO][Rewatch]")
                    && l.Contains("ghosts switched on for the visit mission=t1 count=2 of 2"));
            }
            finally
            {
                RecordingStore.ResetForTesting();
            }
        }

        [Fact]
        public void Session_WatchingMissionOnlyInTheVisitsFlight()
        {
            RewatchSession.SetStateForTesting(RewatchState.Watching, "t1", "r1");
            Assert.True(RewatchSession.IsWatchingMission("t1"));
            Assert.False(RewatchSession.IsWatchingMission("t2"));
            Assert.False(RewatchSession.IsWatchingMission(null));
            RewatchSession.SetStateForTesting(RewatchState.Rewinding, "t1", "r1");
            Assert.False(RewatchSession.IsWatchingMission("t1"));
            Assert.True(RewatchSession.IsActive);
        }

        [Fact]
        public void Session_LeaveOutsideTheVisitFlightIsIgnored()
        {
            ParsekLog.VerboseOverrideForTesting = true;
            RewatchSession.SetStateForTesting(RewatchState.Idle, null, null);
            RewatchSession.Leave(RewatchLeaveReason.PlayerStop);
            Assert.Equal(RewatchState.Idle, RewatchSession.State);
            Assert.Contains(logLines, l => l.Contains("[Rewatch]") && l.Contains("Leave ignored reason=PlayerStop"));
        }

        [Fact]
        public void Session_TheColdReturnLogsReturnedAndEndsTheVisit()
        {
            RewatchSession.RealtimeForTesting = () => 0f;
            RewatchSession.SetStateForTesting(RewatchState.Returning, "t1", "r1");
            RewatchSession.OnScenarioLoad(GameScenes.SPACECENTER, LoadReconcilePolicy.ColdReasonRewatchReturn);
            Assert.Equal(RewatchState.Idle, RewatchSession.State);
            Assert.True(RewatchSession.LastReturnColdLoaded);
            Assert.Null(RewatchSession.MissionTreeId);
            Assert.Contains(logLines, l => l.Contains("[Rewatch]")
                && l.Contains("Returned scene=SPACECENTER coldReason=rewatch-return"));
        }

        [Fact]
        public void Session_AnotherColdLoadMidVisitClearsItWithAnAbortLine()
        {
            RewatchSession.RealtimeForTesting = () => 0f;
            RewatchSession.SetStateForTesting(RewatchState.Watching, "t1", "r1");
            RewatchSession.OnScenarioLoad(GameScenes.SPACECENTER, LoadReconcilePolicy.ColdReasonMainMenu);
            Assert.Equal(RewatchState.Idle, RewatchSession.State);
            Assert.Null(RewatchSession.MissionTreeId);
            Assert.Contains(logLines, l => l.Contains("[Rewatch]") && l.Contains("Aborted phase=Watching reason=cold-load:main-menu"));
        }

        [Fact]
        public void Session_EnteringSeesAnotherSceneAsTheWatchdogsAbort()
        {
            RewatchSession.RealtimeForTesting = () => 0f;
            RewatchSession.SetStateForTesting(RewatchState.Entering, "t1", "r1");
            RewatchSession.OnScenarioLoad(GameScenes.SPACECENTER, null);
            Assert.Equal(RewatchState.Entering, RewatchSession.State);
            Assert.Contains(logLines, l => l.Contains("[Rewatch]") && l.Contains("Entering: scene SPACECENTER loaded instead of the flight"));
            // The identity is set again only by the visit's own flight start, with a drone built.
            Assert.False(RewatchSession.ReapplyDroneIdentityOnLoad(GameScenes.FLIGHT));
            Assert.False(CameraDroneIdentity.Exists);
        }

        [Fact]
        public void Hooks_TheSessionInstallsItsEntryPoints()
        {
            RewatchSession.InstallHooks();
            RewatchSession.SetStateForTesting(RewatchState.Watching, "t9", "r9");
            Assert.True(RewatchHooks.CallIsWatchingMission("t9"));
            Assert.False(RewatchHooks.CallIsWatchingMission("t8"));
            ParsekLog.VerboseOverrideForTesting = true;
            RewatchSession.SetStateForTesting(RewatchState.Idle, null, null);
            RewatchHooks.CallLeave(RewatchLeaveReason.MissionButton);
            Assert.Contains(logLines, l => l.Contains("End request ignored reason=MissionButton state=Idle"));
        }

        // ------------------------------------------------------------------ save safety (6.1, 6.2, 6.4)

        private int restoreCalls;
        private int coldReturns;

        private void UseRestore(params bool[] okSequence)
        {
            restoreCalls = 0;
            coldReturns = 0;
            RewatchSession.RestoreForTesting = () =>
            {
                bool ok = okSequence[Math.Min(restoreCalls, okSequence.Length - 1)];
                restoreCalls++;
                return new RewatchReturnPoint.RestoreOutcome
                {
                    Ok = ok, Verified = ok, Restored = 4, Problem = ok ? null : "restore-threw",
                };
            };
            RewatchSession.ColdReturnForTesting = () => coldReturns++;
        }

        // A leave's restore runs from a later Update than its message (6.1): these Ticks let it.
        private static void RunQueuedRestore()
        {
            for (int i = 0; i < RewatchSession.RestoreQueueTicks; i++)
                RewatchSession.Tick();
        }

        // catches: a leave (the watchdog, the seam's stop, a button) putting the folder back
        // before stock's flight start saved "persistent", which then writes the rewound game
        // over the restored folder and the Space Center loads it.
        [Fact]
        public void Leave_BeforeTheFlightsFirstSaveIsDeferredToFlightReady()
        {
            ParsekLog.VerboseOverrideForTesting = true;
            UseRestore(true);
            RewatchSession.RealtimeForTesting = () => 0f;
            RewatchSession.SetStateForTesting(RewatchState.Entering, "t1", "r1");
            RewatchSession.SetFlightInitialSavePendingForTesting(true, ownFlightLoadExpected: false);
            RewatchSession.Leave(RewatchLeaveReason.Seam);
            Assert.Equal(RewatchState.Entering, RewatchSession.State);
            Assert.Equal(0, restoreCalls);
            Assert.Equal(0, coldReturns);
            Assert.Contains(logLines, l => l.Contains("[Rewatch]") && l.Contains("Leave deferred reason="));
            Assert.Contains(logLines, l => l.Contains("[Rewatch]") && l.Contains("Leave deferred reason=Seam"));

            RewatchSession.OnFlightReady(null);
            Assert.Contains(logLines, l => l.Contains("flight ready: the flight start's first save has run"));
            // The restore message first; the restore itself from a later Update.
            Assert.Equal(0, restoreCalls);
            Assert.Equal(RewatchDecisions.RestoringText, screenMessages.Last());
            RunQueuedRestore();
            Assert.Equal(1, restoreCalls);
            Assert.Equal(1, coldReturns);
            Assert.Equal(RewatchState.Returning, RewatchSession.State);
            Assert.Equal(RewatchLeaveReason.Seam, RewatchSession.LastLeaveReason);
        }

        // catches: the 60 s watchdog counting the loading screen, or firing more than once.
        [Fact]
        public void EnteringWatchdog_CountsFromTheFlightsLoadAndFiresOnce()
        {
            UseRestore(true);
            float now = 0f;
            RewatchSession.RealtimeForTesting = () => now;
            RewatchSession.SetStateForTesting(RewatchState.Entering, "t1", "r1");
            RewatchSession.SetFlightInitialSavePendingForTesting(true, ownFlightLoadExpected: false);
            now = 200f;
            RewatchSession.Tick();
            Assert.DoesNotContain(logLines, l => l.Contains("Aborted phase="));

            RewatchSession.OnScenarioLoad(GameScenes.FLIGHT, null);
            now = 259f;
            TickFrames(RewatchDecisions.EnteringTimeoutMinFrames);
            Assert.DoesNotContain(logLines, l => l.Contains("Aborted phase="));
            now = 260f;
            RewatchSession.Tick();
            RunQueuedRestore();
            Assert.Single(logLines.Where(l => l.Contains("[Rewatch]") && l.Contains("Aborted phase=Entering reason=timeout")));
            // 60 s after the flight's load its first save is long past: the restore runs now.
            Assert.Equal(1, restoreCalls);
            Assert.Equal(RewatchState.Returning, RewatchSession.State);
            Assert.Equal(RewatchLeaveReason.Aborted, RewatchSession.LastLeaveReason);
        }

        // catches: a scene load in the visit (the Timeline's Warp to time, any LoadScene) going
        // through with the rewound save and the session still Watching.
        [Fact]
        public void SceneGate_ALoadInTheVisitBecomesTheLeave()
        {
            UseRestore(true);
            RewatchSession.RealtimeForTesting = () => 0f;
            RewatchSession.SetStateForTesting(RewatchState.Watching, "t1", "r1");
            Assert.False(RewatchSession.AllowSceneLoad("SPACECENTER"));
            Assert.Equal(RewatchState.Watching, RewatchSession.State);
            Assert.Contains(logLines, l => l.Contains("[Rewatch]")
                && l.Contains("Scene load refused dest=SPACECENTER state=Watching: the rewatch leaves instead"));
            RewatchSession.Tick();
            RunQueuedRestore();
            Assert.Equal(1, restoreCalls);
            Assert.Equal(1, coldReturns);
            Assert.Equal(RewatchState.Returning, RewatchSession.State);
            Assert.Equal(RewatchLeaveReason.SceneChange, RewatchSession.LastLeaveReason);
            // The cold return itself runs in Returning and passes.
            Assert.True(RewatchSession.AllowSceneLoad("SPACECENTER"));
        }

        [Fact]
        public void SceneGate_TheRewatchsOwnFlightStartPassesOnce()
        {
            RewatchSession.SetStateForTesting(RewatchState.Entering, "t1", "r1");
            RewatchSession.SetFlightInitialSavePendingForTesting(true, ownFlightLoadExpected: true);
            Assert.True(RewatchSession.AllowSceneLoad("FLIGHT"));
            Assert.False(RewatchSession.AllowSceneLoad("FLIGHT"));
            RewatchSession.SetStateForTesting(RewatchState.Idle, null, null);
            Assert.True(RewatchSession.AllowSceneLoad("FLIGHT"));
        }

        [Fact]
        public void SceneGate_TheLoadScenePrefixAsksTheRewatchFirst()
        {
            UseRestore(true);
            RewatchSession.InstallHooks();
            RewatchSession.SetStateForTesting(RewatchState.Watching, "t1", "r1");
            Assert.False(HighLogic_LoadScene_Patch.Prefix(GameScenes.SPACECENTER));
            Assert.Contains(logLines, l => l.Contains("Scene load refused dest=SPACECENTER"));
            RewatchSession.SetStateForTesting(RewatchState.Idle, null, null);
            Assert.True(RewatchHooks.CallAllowSceneLoad("SPACECENTER"));
            Assert.False(RewatchHooks.CallIsRunning());
            RewatchSession.SetStateForTesting(RewatchState.Preparing, null, null);
            Assert.True(RewatchHooks.CallIsRunning());
        }

        // catches: a load that reached the visit past the gate leaving the session Watching
        // (every later Rewatch refused, the marker left for a wrong recovery).
        [Fact]
        public void SceneGate_ALoadPastTheGateInTheVisitLeavesAtFlightReady()
        {
            UseRestore(true);
            RewatchSession.RealtimeForTesting = () => 0f;
            RewatchSession.SetStateForTesting(RewatchState.Watching, "t1", "r1");
            RewatchSession.OnScenarioLoad(GameScenes.FLIGHT, null);
            Assert.Contains(logLines, l => l.Contains("[Rewatch]")
                && l.Contains("scene FLIGHT loaded in the visit past the scene-load gate"));
            RewatchSession.Tick();
            Assert.Equal(0, restoreCalls);
            Assert.Contains(logLines, l => l.Contains("[Rewatch]") && l.Contains("Leave deferred reason="));
            RewatchSession.OnFlightReady(null);
            RunQueuedRestore();
            Assert.Equal(1, restoreCalls);
            Assert.Equal(RewatchState.Returning, RewatchSession.State);
            Assert.Equal(RewatchLeaveReason.SceneChange, RewatchSession.LastLeaveReason);
        }

        // catches: a failed restore cold-loading the mixed folder anyway.
        [Fact]
        public void FailedRestore_StaysInTheVisitAndNeverLoadsTheFolder()
        {
            UseRestore(false, false, false, true);
            float now = 10f;
            RewatchSession.RealtimeForTesting = () => now;
            RewatchSession.SetStateForTesting(RewatchState.Watching, "t1", "r1");
            RewatchSession.Leave(RewatchLeaveReason.PlayerStop);
            RunQueuedRestore();
            Assert.Equal(RewatchDecisions.RestoreAttemptsPerLeave, restoreCalls);
            Assert.Equal(0, coldReturns);
            Assert.Equal(RewatchState.Watching, RewatchSession.State);
            Assert.Contains(logLines, l => l.Contains("(leave 1 of " + RewatchDecisions.MaxFailedLeaves + ")"));
            Assert.False(RewatchSession.LastVerified);
            Assert.Contains(logLines, l => l.Contains("[ERROR][Rewatch]") && l.Contains("Return restore failed after 3 attempts"));
            Assert.Contains(logLines, l => l.Contains("Return restore attempt 1/3 failed problem=restore-threw"));
            Assert.Contains(screenMessages, m => m.Contains("could not be put back yet"));

            // A leave right after waits; after the cool-down it tries again and returns.
            RewatchSession.Leave(RewatchLeaveReason.PlayerStop);
            Assert.Equal(3, restoreCalls);
            now = 10f + (float)RewatchDecisions.RestoreRetryCooldownSeconds;
            RewatchSession.Leave(RewatchLeaveReason.PlayerStop);
            RunQueuedRestore();
            Assert.Equal(4, restoreCalls);
            Assert.Equal(1, coldReturns);
            Assert.Equal(RewatchState.Returning, RewatchSession.State);
        }

        [Fact]
        public void FailedRestore_GivesUpAfterTheCapAndLeavesItToTheNextStart()
        {
            UseRestore(false);
            float now = 0f;
            RewatchSession.RealtimeForTesting = () => now;
            RewatchSession.SetStateForTesting(RewatchState.Watching, "t1", "r1");
            for (int i = 0; i < RewatchDecisions.MaxFailedLeaves; i++)
            {
                now += 100f;
                RewatchSession.Leave(RewatchLeaveReason.PlayerStop);
                RunQueuedRestore();
            }
            int calls = restoreCalls;
            Assert.Equal(RewatchDecisions.MaxFailedLeaves * RewatchDecisions.RestoreAttemptsPerLeave, calls);
            Assert.Contains(screenMessages, m => m.Contains("quit the game: the next start puts it back."));
            now += 100f;
            RewatchSession.Leave(RewatchLeaveReason.PlayerStop);
            RunQueuedRestore();
            Assert.Equal(calls, restoreCalls);
            Assert.Equal(0, coldReturns);
            Assert.Contains(logLines, l => l.Contains("Leave refused reason=PlayerStop"));
        }

        // catches: the rewind wait's abort loading a folder its restore could not put back.
        [Fact]
        public void FailedRestore_OutsideTheVisitHoldsAndRefusesEveryLoad()
        {
            UseRestore(false);
            float now = 0f;
            RewatchSession.RealtimeForTesting = () => now;
            RewatchSession.SetStateForTesting(RewatchState.Rewinding, "t1", "r1");
            now = (float)RewatchDecisions.RewindOuterTimeoutSeconds + 1f;
            RewatchSession.Tick();
            RunQueuedRestore();
            Assert.Equal(RewatchState.Restoring, RewatchSession.State);
            Assert.Equal(0, coldReturns);
            // The main menu loads no save, so the game can be quit there; nothing else loads.
            Assert.True(RewatchSession.AllowSceneLoad("MAINMENU"));
            Assert.False(RewatchSession.AllowSceneLoad("SPACECENTER"));
            Assert.Contains(screenMessages, m => m == RewatchSession.HeldQuitText);
            Assert.Contains(logLines, l => l.Contains("the save could not be put back, so nothing may load it"));
            Assert.True(RewatchSession.IsActive);
            Assert.Contains(logLines, l => l.Contains("[ERROR][Rewatch]") && l.Contains("holding: no scene may load the folder"));
            Assert.Contains(screenMessages, m => m.Contains("could not be put back"));
        }

        // catches: the main-menu recovery restoring a marker this very process wrote (design 6.4
        // limits it to another process's marker) over everything played since.
        [Fact]
        public void Recovery_RunNeverRestoresThisProcessesMarker()
        {
            string save = MakeSave("c6");
            string root = Path.Combine(tempDir, "Rewatch");
            string point = Path.Combine(root, "c6");
            var marker = new RewatchMarker
            {
                SaveFolder = "c6",
                ProcessSessionId = "this-process",
                StartedUtcTicks = DateTime.UtcNow.AddMinutes(-5).Ticks,
            };
            Assert.Null(RewatchReturnPoint.Prepare(save, point, marker, null));
            File.WriteAllText(Path.Combine(save, "persistent.sfs"), "GAME { UT = 9 }");
            int restored = RewatchRecoveryAddon.RunRecovery(root, "this-process", false,
                f => Path.Combine(tempDir, "saves", f));
            Assert.Equal(0, restored);
            Assert.Equal("GAME { UT = 9 }", File.ReadAllText(Path.Combine(save, "persistent.sfs")));
            Assert.True(Directory.Exists(point));
            Assert.Contains(logLines, l => l.Contains("[Rewatch]")
                && l.Contains("was written by this game session; not restored here"));
        }

        [Fact]
        public void TimelineWarp_IsGreyedWhileRewatching()
        {
            Assert.Equal(RewatchHooks.NotWhileRewatchingText,
                TimelineWindowUI.WarpToTimeDisabledReason(true, null, false, false, true));
            Assert.Equal(RewatchHooks.NotWhileRewatchingText,
                TimelineWindowUI.WarpToTimeDisabledReason(false, "Pick a date", true, true, true));
            Assert.Equal(string.Empty, TimelineWindowUI.WarpToTimeDisabledReason(true, null, false, false, false));
        }

        private int armOnly;

        // catches: a deferred leave waiting forever when stock's flight start never runs its
        // first save (FlightDriver.Start's early exits), and Entering with no flight load at all.
        [Fact]
        public void EnteringTimeout_OverridesTheDeferralAndRestores()
        {
            UseRestore(true);
            float now = 0f;
            RewatchSession.RealtimeForTesting = () => now;
            RewatchSession.SetStateForTesting(RewatchState.Entering, "t1", "r1");
            RewatchSession.SetFlightInitialSavePendingForTesting(true, ownFlightLoadExpected: false);
            RewatchSession.OnScenarioLoad(GameScenes.FLIGHT, null);
            RewatchSession.Leave(RewatchLeaveReason.Seam);
            Assert.Equal(0, restoreCalls);
            now = (float)RewatchDecisions.EnteringTimeoutSeconds;
            TickFrames(RewatchDecisions.EnteringTimeoutMinFrames);
            RunQueuedRestore();
            Assert.Contains(logLines, l => l.Contains("[Rewatch]") && l.Contains("the deferral is overridden (flightLoaded=True)"));
            Assert.Equal(1, restoreCalls);
            Assert.Equal(1, coldReturns);
            Assert.Equal(RewatchState.Returning, RewatchSession.State);
        }

        private static void TickFrames(int frames)
        {
            for (int i = 0; i < frames; i++)
                RewatchSession.Tick();
        }

        // catches: a stall over 60 s inside the few frames between the flight's load and stock's
        // frame-counted first save (a PC sleep, a long hitch) overriding the deferral, so the
        // restore ran first and that save then wrote the rewound game over the restored one.
        [Fact]
        public void EnteringTimeout_AStallBeforeTheFirstSaveNeverRestoresBeforeIt()
        {
            UseRestore(true);
            float now = 0f;
            RewatchSession.RealtimeForTesting = () => now;
            RewatchSession.SetStateForTesting(RewatchState.Entering, "t1", "r1");
            RewatchSession.SetFlightInitialSavePendingForTesting(true, ownFlightLoadExpected: false);
            RewatchSession.OnScenarioLoad(GameScenes.FLIGHT, null);
            TickFrames(5);
            now = 4000f;
            TickFrames(15);
            RunQueuedRestore();
            Assert.Equal(0, restoreCalls);
            Assert.Equal(RewatchState.Entering, RewatchSession.State);
            Assert.DoesNotContain(logLines, l => l.Contains("the deferral is overridden"));
            // Still bounded: a flight that never gets ready is put back once the frames ran.
            TickFrames(RewatchDecisions.EnteringTimeoutMinFrames);
            RunQueuedRestore();
            Assert.Equal(1, restoreCalls);
        }

        // catches: the rewind wait aborting on the first frame of a Space Center whose loading
        // screen took longer than the watchdog, on every try.
        [Fact]
        public void RewindWait_ALongLoadingScreenDoesNotAbortTheRewatch()
        {
            UseRestore(true);
            float now = 0f;
            RewatchSession.RealtimeForTesting = () => now;
            RewatchSession.SetStateForTesting(RewatchState.Rewinding, "t1", "r1");
            now = 200f;
            RewatchSession.OnScenarioLoad(GameScenes.SPACECENTER, null);
            Assert.Contains(logLines, l => l.Contains("rewound scene loaded scene=SPACECENTER loadS=200.0; watchdog 120 s from now"));
            TickFrames(RewatchDecisions.RewoundSceneSettleFrames - 1);
            Assert.DoesNotContain(logLines, l => l.Contains("Aborted phase="));
            Assert.Equal(RewatchState.Rewinding, RewatchSession.State);
            now = 200f + (float)RewatchDecisions.RewindTimeoutSeconds;
            RewatchSession.Tick();
            RunQueuedRestore();
            Assert.Single(logLines.Where(l => l.Contains("Aborted phase=Rewinding reason=timeout")));
            Assert.Equal(1, restoreCalls);
        }

        [Fact]
        public void RewindWait_ASceneThatNeverLoadsIsStillBounded()
        {
            UseRestore(true);
            float now = 0f;
            RewatchSession.RealtimeForTesting = () => now;
            RewatchSession.SetStateForTesting(RewatchState.Rewinding, "t1", "r1");
            now = (float)RewatchDecisions.RewindOuterTimeoutSeconds - 1f;
            RewatchSession.Tick();
            Assert.DoesNotContain(logLines, l => l.Contains("Aborted phase="));
            now = (float)RewatchDecisions.RewindOuterTimeoutSeconds;
            RewatchSession.Tick();
            RunQueuedRestore();
            Assert.Contains(logLines, l => l.Contains("Aborted phase=Rewinding reason=timeout"));
            Assert.Equal(1, restoreCalls);
        }

        [Fact]
        public void EnteringOuterBound_RestoresWhenTheFlightNeverLoads()
        {
            UseRestore(true);
            float now = 0f;
            RewatchSession.RealtimeForTesting = () => now;
            RewatchSession.SetStateForTesting(RewatchState.Entering, "t1", "r1");
            RewatchSession.SetFlightInitialSavePendingForTesting(true, ownFlightLoadExpected: false);
            now = (float)RewatchDecisions.EnteringOuterTimeoutSeconds - 1f;
            RewatchSession.Tick();
            Assert.Equal(0, restoreCalls);
            now = (float)RewatchDecisions.EnteringOuterTimeoutSeconds;
            RewatchSession.Tick();
            RunQueuedRestore();
            Assert.Contains(logLines, l => l.Contains("the deferral is overridden (flightLoaded=False)"));
            Assert.Equal(1, restoreCalls);
            Assert.Equal(RewatchState.Returning, RewatchSession.State);
        }

        // catches: stock's own Space Center fallback (no vessels, no ship, incompatible state)
        // refused by the gate, leaving a flight scene that never reaches flight ready.
        [Fact]
        public void StockFlightStartGivingUp_BecomesTheColdReturn()
        {
            UseRestore(true);
            armOnly = 0;
            RewatchSession.ColdReturnArmOnlyForTesting = () => armOnly++;
            RewatchSession.FlightStartGaveUpForTesting = () => true;
            RewatchSession.RealtimeForTesting = () => 0f;
            RewatchSession.SetStateForTesting(RewatchState.Entering, "t1", "r1");
            RewatchSession.SetFlightInitialSavePendingForTesting(true, ownFlightLoadExpected: false);
            Assert.True(RewatchSession.AllowSceneLoad("SPACECENTER"));
            Assert.Equal(1, restoreCalls);
            Assert.Equal(1, armOnly);
            Assert.Equal(0, coldReturns);
            Assert.Equal(RewatchState.Returning, RewatchSession.State);
            Assert.Equal(RewatchLeaveReason.Aborted, RewatchSession.LastLeaveReason);
            Assert.Contains(logLines, l => l.Contains("Aborted phase=Entering reason=flight-start-gave-up dest=SPACECENTER"));
        }

        [Fact]
        public void StockFlightStartGivingUp_WithAFailedRestoreHoldsAndLeavesTheMainMenuOpen()
        {
            UseRestore(false);
            armOnly = 0;
            RewatchSession.ColdReturnArmOnlyForTesting = () => armOnly++;
            RewatchSession.FlightStartGaveUpForTesting = () => true;
            RewatchSession.RealtimeForTesting = () => 0f;
            RewatchSession.SetStateForTesting(RewatchState.Entering, "t1", "r1");
            Assert.False(RewatchSession.AllowSceneLoad("SPACECENTER"));
            Assert.Equal(0, armOnly);
            Assert.Equal(RewatchState.Restoring, RewatchSession.State);
            Assert.True(RewatchSession.AllowSceneLoad("MAINMENU"));
        }

        // catches: after a failed restore every exit refused, so the "quit the game" message
        // pointed at a dead control; the main menu must load and then hold every other load.
        [Fact]
        public void FailedRestoreInTheVisit_LetsTheMainMenuThroughThenHolds()
        {
            UseRestore(false);
            RewatchSession.InstallHooks();
            float now = 10f;
            RewatchSession.RealtimeForTesting = () => now;
            RewatchSession.SetStateForTesting(RewatchState.Watching, "t1", "r1");
            Assert.False(RewatchHooks.CallMainMenuExitOpen());
            Assert.False(RewatchSession.AllowSceneLoad("MAINMENU"));
            RewatchSession.Tick();
            RunQueuedRestore();
            Assert.Equal(RewatchState.Watching, RewatchSession.State);
            Assert.True(RewatchHooks.CallMainMenuExitOpen());
            // A leave right after the failure says so on screen.
            RewatchSession.Leave(RewatchLeaveReason.PlayerStop);
            Assert.Contains(screenMessages, m => m.Contains("still being put back"));
            Assert.True(RewatchSession.AllowSceneLoad("MAINMENU"));
            Assert.Equal(RewatchState.Restoring, RewatchSession.State);
            Assert.True(RewatchHooks.CallMainMenuExitOpen());
            Assert.False(RewatchSession.AllowSceneLoad("SPACECENTER"));
            Assert.Contains(screenMessages, m => m == RewatchSession.HeldQuitText);
            Assert.Equal(0, coldReturns);
        }

        // catches: a load during the rewind wait (Esc to the main menu, then a save) passing
        // with the rewound folder on disk and this process's marker left for the next boot.
        [Fact]
        public void RewindWait_AnotherLoadAbortsWithTheRestoreAndTheRewindsOwnLoadPasses()
        {
            UseRestore(true);
            RewatchSession.RealtimeForTesting = () => 0f;
            RewatchSession.SetStateForTesting(RewatchState.Rewinding, "t1", "r1");
            RewatchSession.SetOwnSceneLoadForTesting("SPACECENTER");
            Assert.True(RewatchSession.AllowSceneLoad("SPACECENTER"));
            Assert.False(RewatchSession.AllowSceneLoad("MAINMENU"));
            Assert.Contains(logLines, l => l.Contains("Scene load refused dest=MAINMENU state=Rewinding: the rewatch is aborted instead"));
            Assert.Equal(0, restoreCalls);
            RewatchSession.Tick();
            RunQueuedRestore();
            Assert.Contains(logLines, l => l.Contains("Aborted phase=Rewinding reason=scene-request:MAINMENU"));
            Assert.Equal(1, restoreCalls);
            Assert.Equal(1, coldReturns);
            Assert.Equal(RewatchState.Returning, RewatchSession.State);
        }

        [Fact]
        public void Wiring_TheRewindsOwnLoadIsTheOnlyTokenedOneDuringTheRewindWait()
        {
            string src = ReadSource("Controllers", "RewatchSession.cs");
            int start = src.IndexOf("internal static bool TryStart(", StringComparison.Ordinal);
            int token = src.IndexOf("ownSceneLoadExpected = GameScenes.SPACECENTER.ToString();", start, StringComparison.Ordinal);
            int rewind = src.IndexOf("RewindLauncher.InitiateRewind(root, out refusalAnnounced, allowBeforeReinstall: true)", start, StringComparison.Ordinal);
            int clear = src.IndexOf("ownSceneLoadExpected = null;", rewind, StringComparison.Ordinal);
            int refused = src.IndexOf("if (!loaded)", rewind, StringComparison.Ordinal);
            Assert.True(start > 0 && token > start && rewind > token && clear > rewind && refused > clear);
        }

        [Fact]
        public void Wiring_ARefusedRewindPostsTheRewatchMessageOnlyWhenNoDamagedSaveMessageWasShown()
        {
            string src = ReadSource("Controllers", "RewatchSession.cs");
            int start = src.IndexOf("internal static bool TryStart(", StringComparison.Ordinal);
            int rewind = src.IndexOf("RewindLauncher.InitiateRewind(root, out refusalAnnounced, allowBeforeReinstall: true)", start, StringComparison.Ordinal);
            int refused = src.IndexOf("if (!loaded)", rewind, StringComparison.Ordinal);
            int gate = src.IndexOf("if (ShouldPostRewindRefusedMessage(refusalAnnounced))", refused, StringComparison.Ordinal);
            int post = src.IndexOf("ParsekLog.ScreenMessage(RewindRefusedMessage, 5f);", gate, StringComparison.Ordinal);
            int end = src.IndexOf("return true;", refused, StringComparison.Ordinal);
            Assert.True(start > 0 && rewind > start && refused > rewind && gate > refused && post > gate && end > post);
            Assert.Equal(-1, src.IndexOf("ScreenMessage(RewindRefusedMessage", post + "ParsekLog.ScreenMessage(".Length, StringComparison.Ordinal));
            Assert.Equal("Rewatch could not start: the launch save did not load", RewatchSession.RewindRefusedMessage);
        }

        // ------------------------------------------------------------------ wiring (source)

        private static string ReadSource(params string[] parts)
        {
            var all = new List<string> { AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek" };
            all.AddRange(parts);
            return SourceScanText.StripCommentsAndMaskLiterals(File.ReadAllText(Path.GetFullPath(Path.Combine(all.ToArray()))));
        }

        [Fact]
        public void Wiring_TheLoadScenePrefixGatesTheRewatchBeforeTheBypassToken()
        {
            string src = ReadSource("Rewind", "SceneExitInterceptor.cs");
            int prefix = src.IndexOf("internal static bool Prefix(GameScenes scene)", StringComparison.Ordinal);
            int gate = src.IndexOf("RewatchHooks.CallAllowSceneLoad(", prefix, StringComparison.Ordinal);
            int token = src.IndexOf("if (SceneExitInterceptor.s_AllowNextLoadScene)", prefix, StringComparison.Ordinal);
            Assert.True(prefix > 0 && gate > prefix && token > gate,
                "the rewatch scene-load gate runs first in the LoadScene prefix, before the bypass token");
        }

        [Fact]
        public void Wiring_TheFlightStartMarksItsFirstSavePendingBeforeTheLoad()
        {
            string src = ReadSource("Controllers", "RewatchSession.cs");
            int core = src.IndexOf("private static void BeginEnteringCore(", StringComparison.Ordinal);
            int pending = src.IndexOf("flightInitialSavePending = true;", core, StringComparison.Ordinal);
            int own = src.IndexOf("ownSceneLoadExpected = GameScenes.FLIGHT.ToString();", core, StringComparison.Ordinal);
            int start = src.IndexOf("FlightDriver.StartAndFocusVessel(", core, StringComparison.Ordinal);
            Assert.True(core > 0 && pending > core && own > core && start > pending && start > own);
            // Leave and Abort load the folder only after a restore that returned true.
            Assert.DoesNotContain("RestoreFolder();", src);
            // Leave never restores itself: the restore runs only from the queued Update.
            int leave = src.IndexOf("internal static void Leave(RewatchLeaveReason reason)", StringComparison.Ordinal);
            int leaveEnd = src.IndexOf("private static void Abort(", leave, StringComparison.Ordinal);
            Assert.True(leave > 0 && leaveEnd > leave);
            Assert.DoesNotContain("RestoreFolder(", src.Substring(leave, leaveEnd - leave));
            int requestEnd = src.IndexOf("internal static void RequestEnd(", StringComparison.Ordinal);
            int requestEndEnd = src.IndexOf("internal static void RequestStart(", requestEnd, StringComparison.Ordinal);
            Assert.True(requestEnd > 0 && requestEndEnd > requestEnd);
            string re = src.Substring(requestEnd, requestEndEnd - requestEnd);
            Assert.DoesNotContain("RestoreFolder(", re);
            Assert.DoesNotContain("Leave(", re.Replace("RequestLeave(", ""));
        }

        // ------------------------------------------------------------------ seam (pure)

        [Theory]
        [InlineData(null, null, "op-missing")]
        [InlineData("go", null, "op-invalid")]
        [InlineData("start", null, "tree-missing")]
        [InlineData("start", "", "tree-missing")]
        [InlineData("start", "name:", "tree-missing")]
        [InlineData("start", "latest", null)]
        [InlineData("stop", null, null)]
        [InlineData("stop", "x", "arg-unread")]
        [InlineData("status", null, null)]
        [InlineData("abandon", null, null)]
        public void Seam_ParsesTheGrammar(string op, string tree, string expected)
        {
            Assert.Equal(expected, TestCommandRewatch.TryParseArgs(op, tree, out TestCommandRewatch.Args _));
        }

        [Fact]
        public void Seam_StartAndStopCompletions()
        {
            Assert.Equal(RewatchCompletion.CompleteOk, TestCommandRewatch.DecideStartCompletion(RewatchState.Watching, true));
            Assert.Equal(RewatchCompletion.KeepWaiting, TestCommandRewatch.DecideStartCompletion(RewatchState.Watching, false));
            Assert.Equal(RewatchCompletion.KeepWaiting, TestCommandRewatch.DecideStartCompletion(RewatchState.Entering, false));
            Assert.Equal(RewatchCompletion.CompleteFailed, TestCommandRewatch.DecideStartCompletion(RewatchState.Idle, false));

            Assert.Equal(RewatchCompletion.KeepWaiting, TestCommandRewatch.DecideStopCompletion(RewatchState.Returning, true, false, 0));
            Assert.Equal(RewatchCompletion.KeepWaiting, TestCommandRewatch.DecideStopCompletion(RewatchState.Idle, true, true,
                TestCommandRewatch.SettleFramesAfterReturn - 1));
            Assert.Equal(RewatchCompletion.CompleteOk, TestCommandRewatch.DecideStopCompletion(RewatchState.Idle, true, true,
                TestCommandRewatch.SettleFramesAfterReturn));
            Assert.Equal(RewatchCompletion.CompleteFailed, TestCommandRewatch.DecideStopCompletion(RewatchState.Idle, false, true, 50));
        }

        [Fact]
        public void Seam_PayloadsCarryTheDesignKeys()
        {
            string start = TestCommandRewatch.FormatPayload(
                TestCommandRewatch.BuildStartPayload(RewatchState.Watching, "tree1", "rec1"));
            Assert.Equal("state=Watching mission=tree1 member=rec1", start);
            string stop = TestCommandRewatch.FormatPayload(
                TestCommandRewatch.BuildStopPayload(RewatchState.Idle, "SPACECENTER", 7, 3, true));
            Assert.Equal("state=Idle scene=SPACECENTER restored=7 deleted=3 verified=true", stop);
        }

        [Fact]
        public void Seam_RewatchRunsDuringAFarWatchAndTheVerbIsImplemented()
        {
            Assert.True(TestCommandFarWatch.IsAllowedDuringFarWatch(TestCommandRewatch.Verb, null));
            Assert.Contains(TestCommandRewatch.Verb, TestCommandVerbs.ImplementedVerbNames);
            Assert.Equal(TestCommandRewatch.BudgetSeconds, DeferralBudget.BudgetSeconds(TestCommandRewatch.Verb));
        }

        // ------------------------------------------------------------------ load initiators

        [Fact]
        public void EveryFlightStartCallSiteIsADeclaredInitiator()
        {
            string root = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek"));
            var pattern = new Regex(@"\bFlightDriver\s*\.\s*StartAndFocusVessel\s*\(");
            var actual = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (string path in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                string rel = path.Substring(root.Length).TrimStart('\\', '/').Replace('\\', '/');
                if (rel.StartsWith("bin/", StringComparison.OrdinalIgnoreCase)
                    || rel.StartsWith("obj/", StringComparison.OrdinalIgnoreCase))
                    continue;
                string raw = SourceTextCache.ReadAllText(path);
                if (!SourceScanText.HoldsAny(raw, "StartAndFocusVessel")) continue;
                string prepared = SourceScanText.StripCommentsAndMaskLiterals(raw);
                int count = pattern.Matches(prepared).Count;
                if (count > 0)
                    actual[rel] = count;
            }
            var problems = new List<string>();
            foreach (var kv in actual)
            {
                if (!LoadReconcilePolicy.KnownFlightStartInitiators.TryGetValue(kv.Key, out KnownLoadInitiator d))
                    problems.Add(kv.Key + ": undeclared StartAndFocusVessel call(s)=" + kv.Value);
                else if (d.CallCount != kv.Value)
                    problems.Add(kv.Key + ": " + kv.Value + " call(s), table declares " + d.CallCount);
            }
            foreach (var kv in LoadReconcilePolicy.KnownFlightStartInitiators)
                if (!actual.ContainsKey(kv.Key))
                    problems.Add(kv.Key + ": declared, none found");
            Assert.True(problems.Count == 0, string.Join("; ", problems));
            Assert.True(actual.ContainsKey("Controllers/RewatchSession.cs"));
        }

        [Fact]
        public void TheRewatchFlightStartReappliesTheDroneRightAfterTheLoadClear()
        {
            string scenario = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "Controllers", "ParsekScenario.cs"))));
            int clear = scenario.IndexOf("CameraDroneIdentity.ClearOnLoad(\"OnLoad\");", StringComparison.Ordinal);
            int reapply = scenario.IndexOf("RewatchSession.ReapplyDroneIdentityOnLoad(", StringComparison.Ordinal);
            Assert.True(clear > 0 && reapply > clear && reapply - clear < 400,
                "the rewatch drone identity is set again right after the load's clear");
        }
    }
}
