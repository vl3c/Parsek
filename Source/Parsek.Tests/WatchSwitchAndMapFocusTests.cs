using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text.RegularExpressions;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The watch state fixes of the 2026-12-15 review: a switch to another ghost that fails at
    /// warp, the player's own map focus, and the near camera's turns during the end hold
    /// (design-far-watch.md 7.7, 8.4, 12.1).
    /// </summary>
    [Collection("Sequential")]
    public class WatchSwitchAndMapFocusTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public WatchSwitchAndMapFocusTests()
        {
            RecordingStore.ResetForTesting();
            CameraDroneIdentity.ResetForTesting();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            CameraDroneIdentity.ResetForTesting();
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private static WatchModeController NewController()
        {
            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            return new WatchModeController(host);
        }

        private static FieldInfo Field(string name) =>
            typeof(WatchModeController).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);

        private static string Squash(string code) => Regex.Replace(code, @"\s+", " ");

        private static string WatchBody(string signature) =>
            FarWatchSource.Body(Squash(FarWatchSource.Strip(FarWatchSource.Read("Controllers", "WatchModeController.cs"))), signature);

        // ---- a failed switch at warp (todo WATCH-FAILED-SWITCH-KEEPS-WARP)

        // catches: the failure branch leaving the rate the old watch's exit kept for the switch.
        [Fact]
        public void FailedSwitch_NoDrone_SchedulesThe1xOnTheShip()
        {
            NewController().ResetWarpAfterFailedSwitch(7);

            Assert.Contains(logLines, l => l.Contains("[WatchWarp]")
                && l.Contains("the switch to #7 did not start and the old watch is over; time warp goes to 1x"));
            // The uninitialized host has no far watch controller to own the step; the request reached it.
            Assert.Contains(logLines, l => l.Contains("time warp reset dropped reason=switch-failed"));
        }

        // catches: the near 1x step replacing the one the far watch's own hand-back schedules.
        [Fact]
        public void FailedSwitch_WithADrone_LeavesTheWarpToTheFarWatchsEnd()
        {
            CameraDroneIdentity.SetDrone(4242u, Guid.NewGuid());

            NewController().ResetWarpAfterFailedSwitch(7);

            Assert.Contains(logLines, l => l.Contains("the far watch ends and sets the time warp"));
            Assert.DoesNotContain(logLines, l => l.Contains("reason=switch-failed"));
            // The far watch finds no watched ghost on its next tick and ends at 1x.
            Assert.Equal(FarWatchFollowRekey.WatchGone, FarWatchTransitions.DecideFollowRekey(false, -1, null, 3, "rec-old"));
            Assert.Equal(WatchEndWarpAction.ResetTo1x, WatchEndWarp.HandBackAction(FarWatchEndReason.WatchExit, false));
        }

        // catches: the reset moved out of the failure branch (a successful switch would drop the
        // rate), or the camera sent to the far, packed ship while the drone holds focus.
        [Fact]
        public void EnterWatchMode_ResetsTheWarpOnlyInTheFailedSwitchBranch()
        {
            string body = WatchBody("internal void EnterWatchMode(int index)");
            Assert.Single(Regex.Matches(body, "ResetWarpAfterFailedSwitch\\("));
            int fail = body.IndexOf("if (!TryStartWatchSession(index, rec, gs, out gs)) {", StringComparison.Ordinal);
            int drone = body.IndexOf("if (!host.TryRetargetCameraToDroneAfterFailedSwitch()) RestoreCameraToAnchorVessel(",
                StringComparison.Ordinal);
            int reset = body.IndexOf("ResetWarpAfterFailedSwitch(index); } return; }", StringComparison.Ordinal);
            int success = body.IndexOf("ParsekScenario.TryClearSpawnSuppressionOnWatchEntry(rec.Flown)", StringComparison.Ordinal);
            Assert.True(fail >= 0 && drone > fail && reset > drone && success > reset,
                $"fail={fail} drone={drone} reset={reset} success={success}");
        }

        // ---- the player's map focus (todo WATCH-MAP-FOCUS-PULLED-BACK)

        private static WatchMapFocusMove Move(bool seen = true, bool changed = true, bool holds = false, bool gone = false,
            bool activeChanged = false, bool drone = false, bool parsek = false, bool watched = false) =>
            WatchModeController.ClassifyMapFocusMove(seen, changed, holds, gone, activeChanged, drone, parsek, watched);

        [Fact]
        public void MapFocusMove_OnlyAMoveNothingElseExplainsIsThePlayers()
        {
            Assert.Equal(WatchMapFocusMove.Player, Move());
            Assert.Equal(WatchMapFocusMove.Baseline, Move(seen: false));
            Assert.Equal(WatchMapFocusMove.None, Move(changed: false));
            Assert.Equal(WatchMapFocusMove.OntoWatched, Move(watched: true));
            Assert.Equal(WatchMapFocusMove.Automatic, Move(gone: true));           // the old ghost's map vessel died
            Assert.Equal(WatchMapFocusMove.Automatic, Move(activeChanged: true));  // stock focuses the new vessel
            Assert.Equal(WatchMapFocusMove.Automatic, Move(parsek: true));         // the ghost's icon was hidden
        }

        // catches: the far watch's takeover stealing a focus the player had picked; and the mirror,
        // putting one back when the player held none, when the picked object is gone, or when the
        // player switched to a ship of their own.
        [Fact]
        public void MapFocusMove_DroneSwitch_GivesBackOnlyThePlayersLivePick()
        {
            Assert.Equal(WatchMapFocusMove.TakenByDroneSwitch,
                Move(holds: true, activeChanged: true, drone: true, watched: true));
            Assert.Equal(WatchMapFocusMove.OntoWatched,
                Move(holds: false, activeChanged: true, drone: true, watched: true));
            Assert.Equal(WatchMapFocusMove.OntoWatched,
                Move(holds: true, gone: true, activeChanged: true, drone: true, watched: true));
            Assert.Equal(WatchMapFocusMove.Automatic, Move(holds: true, activeChanged: true, drone: false));
        }

        [Theory]
        [InlineData(false, (int)WatchMapFocusMove.Player, true)]
        [InlineData(true, (int)WatchMapFocusMove.Player, true)]
        [InlineData(true, (int)WatchMapFocusMove.None, true)]
        [InlineData(false, (int)WatchMapFocusMove.None, false)]
        [InlineData(true, (int)WatchMapFocusMove.Baseline, true)]          // the first look after a hand-over
        [InlineData(false, (int)WatchMapFocusMove.Baseline, false)]
        [InlineData(true, (int)WatchMapFocusMove.TakenByDroneSwitch, true)]
        [InlineData(true, (int)WatchMapFocusMove.OntoWatched, false)]
        [InlineData(true, (int)WatchMapFocusMove.Automatic, false)]
        public void PlayerHoldsMapFocusAfter_EachMove(bool held, int move, bool expected)
        {
            Assert.Equal(expected, WatchModeController.PlayerHoldsMapFocusAfter(held, (WatchMapFocusMove)move));
        }

        // The seam case: the player focused a body, the watch goes on to the next segment, the
        // restore that segment arms is dropped when its icon is ready.
        [Fact]
        public void HandOver_WithThePlayersFocus_DropsTheRestoreTheNextSegmentArms()
        {
            WatchModeController watch = NewController();
            Field("pendingMapFocusRestore").SetValue(watch, true);

            watch.KeepMapFocusAcrossHandOver(playerHeld: true);

            Assert.True(watch.DropMapFocusRestoreForPlayer("Ghost: X"));
            Assert.False((bool)Field("pendingMapFocusRestore").GetValue(watch));
            Assert.Contains(logLines, l => l.Contains("[GhostMap]") && l.Contains("Map focus stays the player's across the hand-over"));
            Assert.Contains(logLines, l => l.Contains("Map focus restore to watched ghost 'Ghost: X' dropped"));
        }

        // The plain case: the map was on the old ghost, so the new segment's ghost is focused.
        [Fact]
        public void HandOver_WithTheMapOnTheGhost_KeepsTheRestore()
        {
            WatchModeController watch = NewController();
            Field("pendingMapFocusRestore").SetValue(watch, true);

            watch.KeepMapFocusAcrossHandOver(playerHeld: false);

            Assert.False(watch.DropMapFocusRestoreForPlayer("Ghost: X"));
            Assert.True((bool)Field("pendingMapFocusRestore").GetValue(watch));
            Assert.DoesNotContain(logLines, l => l.Contains("Map focus"));
        }

        // catches: the old watch's end keeping the player's focus for a later, fresh watch.
        [Fact]
        public void WatchEnd_ForgetsThePlayersFocus()
        {
            WatchModeController watch = NewController();
            watch.KeepMapFocusAcrossHandOver(playerHeld: true);

            watch.FinalizeAutomaticExitForTesting();

            Assert.False((bool)Field("playerHoldsMapFocus").GetValue(watch));
        }

        // After a crash in a rewatch the wreck hold ends the watch before the jump to the next ship.
        // catches: that end forgetting the player's focus; and the mirrors, an explicit switch
        // inside the visit or an end outside a visit keeping it.
        [Theory]
        [InlineData(true, false, true)]
        [InlineData(true, true, false)]
        [InlineData(false, false, false)]
        [InlineData(false, true, false)]
        public void WatchEnd_InARewatch_KeepsThePlayersFocusForTheNextShip(bool rewatch, bool switching, bool kept)
        {
            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            var far = (FarWatchController)FormatterServices.GetUninitializedObject(typeof(FarWatchController));
            typeof(FarWatchController).GetField("rewatch", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(far, rewatch);
            host.farWatch = far;
            var watch = new WatchModeController(host);
            watch.KeepMapFocusAcrossHandOver(playerHeld: true);
            Field("mapFocusSeen").SetValue(watch, true);
            Field("exitingForWatchSwitch").SetValue(watch, switching);

            watch.FinalizeAutomaticExitForTesting();

            Assert.Equal(kept, (bool)Field("playerHoldsMapFocus").GetValue(watch));
            Assert.Equal(kept, (bool)Field("mapFocusSeen").GetValue(watch));
            Assert.Equal(kept, logLines.Exists(l => l.Contains("Map focus stays the player's after the watch's end")));
        }

        // catches: the jump to the rewatch's next ship not carrying the focus, or carrying one the
        // entry's own reset has cleared; and a fresh watch inheriting a focus from a rewatch's gap.
        [Fact]
        public void RewatchJump_CarriesTheFocus_AndAFreshEntryForgetsIt()
        {
            string jump = WatchBody("internal bool TransferRewatchToRecording(string recordingId, string via = \"next-ship\")");
            Assert.Contains("{ bool playerHeldMapFocus = TrackPlayerMapFocus(); enteringForLostWatch = string.Equals(via, RewatchSession.LostWatchVia, StringComparison.Ordinal); "
                + "try { host.EnterWatchMode(idx); } finally { enteringForLostWatch = false; } "
                + "if (IsWatchingGhost && watchedRecordingIndex == idx) KeepMapFocusAcrossHandOver(playerHeldMapFocus); }", jump);

            string enter = WatchBody("internal void EnterWatchMode(int index)");
            int fresh = enter.IndexOf("Watch camera capture (fresh-entry-source)", StringComparison.Ordinal);
            int reset = enter.IndexOf("ResetMapFocusHold(); } if (switching && hasSwitchCameraState)", StringComparison.Ordinal);
            int start = enter.IndexOf("if (!TryStartWatchSession(", StringComparison.Ordinal);
            Assert.True(fresh >= 0 && reset > fresh && start > reset, $"fresh={fresh} reset={reset} start={start}");
        }

        // The live look needs the map camera, so its wiring is read from the source.
        // catches: a dead focus or a move Parsek made read as the player's pick (the look passing a
        // constant, or not remembering what it saw), and the drone's takeover keeping the map.
        [Fact]
        public void TrackPlayerMapFocus_FeedsEveryInput_AndPutsThePickBack()
        {
            string track = FarWatchSource.Body(Squash(FarWatchSource.Strip(
                FarWatchSource.Read("Controllers", "WatchModeController.MapFocus.cs"))), "private bool TrackPlayerMapFocus()");
            Assert.Contains("MapObject focus = camera.target;", track);
            Assert.Contains("int automaticMoves = GhostMapPresence.AutomaticMapFocusMoves;", track);
            Assert.Contains("ClassifyMapFocusMove( seenBefore: mapFocusSeen, "
                + "focusChanged: !ReferenceEquals(focus, lastSeenMapFocus), playerHolds: playerHoldsMapFocus, "
                + "lastFocusGone: IsMapFocusGone(lastSeenMapFocus, lastSeenMapFocusIsVessel), "
                + "activeVesselChanged: activePid != lastSeenMapFocusActivePid, activeIsDrone: activeIsDrone, "
                + "parsekMovedIt: automaticMoves != lastSeenAutomaticMapFocusMoves, onWatchedVessel: onWatched);", track);
            Assert.Contains("if (move == WatchMapFocusMove.TakenByDroneSwitch) { MapCameraZoom.SetTargetKeepingZoom(camera, lastSeenMapFocus, \"player-focus-put-back\"); "
                + "focus = camera.target;", track);
            Assert.Contains("playerHoldsMapFocus = holds; mapFocusSeen = true; lastSeenMapFocus = focus; "
                + "lastSeenMapFocusIsVessel = focus != null && focus.vessel != null; lastSeenMapFocusActivePid = activePid; "
                + "lastSeenAutomaticMapFocusMoves = automaticMoves;", track);
        }

        // catches: the focus read after the exit that forgets it, the keep set before that exit, or
        // the drop placed after the camera has already moved.
        [Fact]
        public void MapFocus_IsReadBeforeTheOldWatchEnds_AndCheckedBeforeTheCameraMoves()
        {
            string transfer = WatchBody("internal bool TransferWatchToNextSegment(int nextIndex, long? requiredCycle = null)");
            int read = transfer.IndexOf("bool playerHeldMapFocus = TrackPlayerMapFocus();", StringComparison.Ordinal);
            int exit = transfer.IndexOf("ExitWatchMode(skipCameraRestore: true);", StringComparison.Ordinal);
            int keep = transfer.IndexOf("KeepMapFocusAcrossHandOver(playerHeldMapFocus);", StringComparison.Ordinal);
            Assert.True(read >= 0 && exit > read && keep > exit, $"read={read} exit={exit} keep={keep}");

            string restore = WatchBody("private void UpdateMapFocusRestore()");
            int track = restore.IndexOf("TrackPlayerMapFocus();", StringComparison.Ordinal);
            int advance = restore.IndexOf("AdvanceMapFocusRestoreState(", StringComparison.Ordinal);
            int drop = restore.IndexOf("if (DropMapFocusRestoreForPlayer(ghostVessel.vesselName)) return;", StringComparison.Ordinal);
            int move = restore.IndexOf("MapCameraZoom.SetTargetKeepingZoom(planetariumCamera, ghostVessel.mapObject, \"watch-focus-restore\");", StringComparison.Ordinal);
            Assert.True(track >= 0 && advance > track && drop > advance && move > drop,
                $"track={track} advance={advance} drop={drop} move={move}");
        }

        // catches: a Parsek map camera move off a hidden ghost read as the player's pick, which
        // would stop the focus from coming back with the icon.
        [Fact]
        public void ParseksOwnFocusMoves_AreCounted()
        {
            string retarget = Squash(FarWatchSource.Strip(FarWatchSource.Read("Ghost", "GhostMapPresence.CameraRetarget.cs")));
            Assert.Contains("MapCameraZoom.SetTargetKeepingZoom(camera, newTarget, reason); AutomaticMapFocusMoves++;", retarget);
            string handoff = Squash(FarWatchSource.Strip(FarWatchSource.Read("Ghost", "GhostMapPresence.TargetingAndSelection.cs")));
            Assert.Matches(@"\(\) => MapCameraZoom\.SetTargetKeepingZoom\(camera, carrier\.mapObject, safeReason\), out string mapObjectName, out _\)\) \{ AutomaticMapFocusMoves\+\+;", handoff);
        }

        // ---- the end hold's camera frame (todo WATCH-END-HOLD-CAMERA-EASE-STOPS)

        // catches: a mode ease or a frame carry left half-way for the whole end hold.
        [Fact]
        public void EndHold_StillTicksTheNearCamerasTurns()
        {
            string update = WatchBody("internal void UpdateWatchCamera()");
            Assert.Contains("if (ProcessWatchEndHoldTimer()) { TickNearCameraDuringEndHold(); return; }", update);
            string tick = WatchBody("private void TickNearCameraDuringEndHold()");
            int gate = tick.IndexOf("if (watchedRecordingIndex < 0) return;", StringComparison.Ordinal);
            int carry = tick.IndexOf("TickNearWatchFrameCarry();", StringComparison.Ordinal);
            int ease = tick.IndexOf("TickNearModeEase();", StringComparison.Ordinal);
            Assert.True(gate >= 0 && carry > gate && ease > carry);
        }
    }
}
