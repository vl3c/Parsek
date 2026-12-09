using System;
using System.Collections.Generic;
using System.IO;
using Parsek.Patches;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Mission Rewatch step 2, mission-only (docs/dev/design-mission-rewatch.md 2 and 8 row 2;
    /// owner rulings 2026-12-01 10:23Z, 15:34Z, 15:53Z and 18:14Z): only the rewatched
    /// mission's vessels can be watched, W steps between them alone, only [ ] leave, no switch,
    /// no map focus off the mission, Parsek's time and spawn actions greyed with the rewatch's
    /// text. Pure decisions, the seam's probe grammar and the wiring of the live sites.
    /// </summary>
    [Collection("Sequential")]
    public class MissionRewatchMissionOnlyTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public MissionRewatchMissionOnlyTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            CameraDroneIdentity.ResetForTesting();
        }

        public void Dispose()
        {
            CameraDroneIdentity.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        // ------------------------------------------------------------------ membership and W

        [Theory]
        [InlineData(null, "treeA", true)]   // outside the visit every recording passes
        [InlineData(null, null, true)]
        [InlineData("treeA", "treeA", true)]
        [InlineData("treeA", "treeB", false)]
        [InlineData("treeA", null, false)]
        [InlineData("treeA", "", false)]
        public void IsMember_OnlyTheRewatchedTreeInTheVisit(string visit, string rec, bool expected)
        {
            Assert.Equal(expected, RewatchMissionOnly.IsMember(visit, rec));
        }

        // catches: W stepping onto debris, a ghost that is not drawn, or another mission's vessel.
        [Theory]
        [InlineData(true, false, true, false, true)]
        [InlineData(false, false, true, false, false)]
        [InlineData(true, true, true, false, false)]
        [InlineData(true, false, false, false, false)]
        [InlineData(true, false, true, true, false)]
        public void IsCycleCandidate_MemberNotDebrisLiveAndDrawn(bool member, bool debris, bool live, bool retired,
            bool expected)
        {
            Assert.Equal(expected, RewatchMissionOnly.IsCycleCandidate(member, debris, live, retired));
        }

        [Fact]
        public void CycleResolution_InARewatch_StepsOnlyBetweenMissionVessels()
        {
            var committed = new List<Recording>
            {
                new Recording { RecordingId = "a", TreeId = "T" },
                new Recording { RecordingId = "other", TreeId = "U" },
                new Recording { RecordingId = "debris", TreeId = "T", IsDebris = true },
                new Recording { RecordingId = "b", TreeId = "T" },
            };
            Func<int, bool> eligible = idx => RewatchMissionOnly.IsCycleCandidate(
                RewatchMissionOnly.IsMember("T", committed[idx].TreeId), committed[idx].IsDebris, true, false);
            WatchModeController.CycleResolution r = WatchModeController.ResolveCycleTarget(committed, eligible, 0, null);
            Assert.True(r.HasTarget);
            Assert.Equal(3, r.NextIndex);
            Assert.Equal(2, r.TotalEligible);

            // One member flying: no step (the watch stays, nothing toggles off).
            Func<int, bool> onlyA = idx => idx == 0;
            WatchModeController.CycleResolution none = WatchModeController.ResolveCycleTarget(committed, onlyA, 0, null);
            Assert.False(none.HasTarget);
        }

        // catches: Stop Watching, a W* toggle or Watch on the watched ghost ending a rewatch.
        [Theory]
        [InlineData(true, true, true)]
        [InlineData(true, false, false)]
        [InlineData(false, true, false)]
        public void RefusesWatchExit_OnlyAPlayerStopInTheVisit(bool visit, bool playerStop, bool expected)
        {
            Assert.Equal(expected, RewatchMissionOnly.RefusesWatchExit(visit, playerStop));
        }

        // ------------------------------------------------------------------ map focus

        [Theory]
        [InlineData((int)RewatchMapFocusKind.MissionGhost, (int)RewatchMapFocusStep.Allow)]
        [InlineData((int)RewatchMapFocusKind.WatchedBody, (int)RewatchMapFocusStep.Allow)]
        [InlineData((int)RewatchMapFocusKind.Drone, (int)RewatchMapFocusStep.Allow)]
        [InlineData((int)RewatchMapFocusKind.None, (int)RewatchMapFocusStep.Allow)]
        [InlineData((int)RewatchMapFocusKind.OtherGhost, (int)RewatchMapFocusStep.Refuse)]
        [InlineData((int)RewatchMapFocusKind.RealVessel, (int)RewatchMapFocusStep.Refuse)]
        [InlineData((int)RewatchMapFocusKind.OtherBody, (int)RewatchMapFocusStep.Refuse)]
        public void DecideMapFocus_InTheVisit(int kind, int expected)
        {
            Assert.Equal((RewatchMapFocusStep)expected,
                RewatchMissionOnly.DecideMapFocus(true, (RewatchMapFocusKind)kind, false, false));
        }

        [Fact]
        public void DecideMapFocus_OutsideTheVisit_NoTarget_DeadTarget_SameTarget_AllAllowed()
        {
            Assert.Equal(RewatchMapFocusStep.Allow,
                RewatchMissionOnly.DecideMapFocus(false, RewatchMapFocusKind.OtherBody, false, false));
            // Stock re-focuses after the current target was destroyed: never kept on a dead target.
            Assert.Equal(RewatchMapFocusStep.Allow,
                RewatchMissionOnly.DecideMapFocus(true, RewatchMapFocusKind.OtherBody, false, true));
            Assert.Equal(RewatchMapFocusStep.Allow,
                RewatchMissionOnly.DecideMapFocus(true, RewatchMapFocusKind.RealVessel, true, false));
        }

        // ------------------------------------------------------------------ Tab recenters the map camera

        // catches: Tab doing anything outside the visit's map view, through a locked camera, with
        // no watch, or putting the camera on the ghost's map vessel while its icon is hidden
        // (that vessel then sits at a stale place and the camera points at empty space).
        [Theory]
        [InlineData(true, true, true, true, true, true, true, 1)]
        [InlineData(true, true, true, true, true, true, false, 1)]
        [InlineData(true, true, true, true, true, false, true, 2)]
        [InlineData(true, true, true, true, true, false, false, 0)]
        [InlineData(false, true, true, true, true, true, true, 0)]
        [InlineData(true, false, true, true, true, true, true, 0)]
        [InlineData(true, true, false, true, true, true, true, 0)]
        [InlineData(true, true, true, false, true, true, true, 0)]
        [InlineData(true, true, true, true, false, true, true, 0)]
        public void DecideTabRecenter_GhostIconElseDroneOnlyInTheVisitMap(bool visit, bool map, bool tab,
            bool unlocked, bool watching, bool ghostReady, bool droneMap, int expected)
        {
            Assert.Equal((RewatchTabRecenterTarget)expected,
                RewatchMissionOnly.DecideTabRecenter(visit, map, tab, unlocked, watching, ghostReady, droneMap));
        }

        // Both Tab targets must pass the map focus rule, or the prefix would refuse the press.
        [Fact]
        public void DecideTabRecenter_TargetsAreAllowedByTheMapFocusRule()
        {
            Assert.Equal(RewatchMapFocusStep.Allow,
                RewatchMissionOnly.DecideMapFocus(true, RewatchMapFocusKind.MissionGhost, false, false));
            Assert.Equal(RewatchMapFocusStep.Allow,
                RewatchMissionOnly.DecideMapFocus(true, RewatchMapFocusKind.Drone, false, false));
        }

        // catches: the handler not wired into the watch camera's frame, wired after the focus
        // restore (the restore would then read the old target), or a press that skips the
        // decision, reads another key or never moves the camera.
        [Fact]
        public void TabRecenter_IsWiredIntoTheWatchCameraBeforeTheFocusRestore()
        {
            string watch = ReadSource("Controllers", "WatchModeController.cs");
            int update = watch.IndexOf("internal void UpdateWatchCamera()", StringComparison.Ordinal);
            Assert.True(update >= 0);
            int tab = watch.IndexOf("HandleRewatchTabRecenter();", update, StringComparison.Ordinal);
            int restore = watch.IndexOf("UpdateMapFocusRestore();", update, StringComparison.Ordinal);
            Assert.True(tab > update && restore > tab, "Tab recenter must run in UpdateWatchCamera before UpdateMapFocusRestore");

            string handler = ReadSource("Controllers", "WatchModeController.RewatchTab.cs");
            Assert.Contains("Input.GetKeyDown(KeyCode.Tab)", handler);
            Assert.Contains("RewatchMissionOnly.DecideTabRecenter(", handler);
            Assert.Contains("InputLockManager.IsUnlocked(ControlTypes.CAMERACONTROLS)", handler);
            Assert.Contains("camera.SetTarget(to);", handler);
            Assert.Contains("Map Tab: camera back on the watched vessel", handler);
            Assert.Equal(1, CountOf(watch + handler, "HandleRewatchTabRecenter();"));
        }

        // ------------------------------------------------------------------ the Missions window

        // catches: the rewatched mission's button exiting the watch (the W* toggle) in a rewatch.
        [Theory]
        [InlineData(true, false, 3, 1, (int)RewatchMissionOnly.MissionWatchPress.Enter)]
        [InlineData(true, false, 1, 1, (int)RewatchMissionOnly.MissionWatchPress.Nothing)]
        [InlineData(true, true, 1, 1, (int)RewatchMissionOnly.MissionWatchPress.Nothing)]
        [InlineData(true, false, -1, 1, (int)RewatchMissionOnly.MissionWatchPress.Nothing)]
        [InlineData(false, true, 3, 1, (int)RewatchMissionOnly.MissionWatchPress.Exit)]
        [InlineData(false, false, 3, 1, (int)RewatchMissionOnly.MissionWatchPress.Enter)]
        [InlineData(false, false, -1, 1, (int)RewatchMissionOnly.MissionWatchPress.Nothing)]
        public void DecideMissionWatchPress(bool rewatched, bool watchingThis, int target, int watched, int expected)
        {
            Assert.Equal((RewatchMissionOnly.MissionWatchPress)expected,
                RewatchMissionOnly.DecideMissionWatchPress(rewatched, watchingThis, target, watched));
        }

        [Fact]
        public void MissionWarpTo_RewatchComesFirst()
        {
            Assert.Equal(RewatchHooks.NotWhileRewatchingText,
                MissionsWindowUI.MissionWarpToDisabledReason(true, true, false, true, true, rewatching: true));
            Assert.Equal(RewatchHooks.NotWhileRewatchingText,
                MissionsWindowUI.MissionWarpToDisabledReason(false, false, false, false, false, rewatching: true));
            Assert.Equal(string.Empty, MissionsWindowUI.MissionWarpToDisabledReason(true, true, false, true, true));
        }

        // ------------------------------------------------------------------ the far watch decision

        // catches: a W button, the map Watch or the marker menu following another mission's ghost.
        [Fact]
        public void DecideWatchRequest_RewatchNonMember_IsRefusedWithTheRewatchText()
        {
            FarWatchWatchRequest d = FarWatchDecisions.DecideWatchRequest(FarWatchState.Following, true, true, false,
                true, 1e9, true, rewatch: true, rewatchMember: false);
            Assert.Equal(FarWatchWatchRequest.RefusedNotRewatchMission, d);
            Assert.False(FarWatchDecisions.IsActionable(d));
            Assert.False(FarWatchDecisions.RoutesToTodaysEntry(d, FarWatchState.Idle));
            Assert.Equal("Not available while rewatching", FarWatchDecisions.WatchRequestHover(d, null));

            // A member still follows; outside a rewatch the member flag is ignored.
            Assert.Equal(FarWatchWatchRequest.FollowInFarWatch, FarWatchDecisions.DecideWatchRequest(
                FarWatchState.Following, true, true, false, true, 1e9, true, rewatch: true, rewatchMember: true));
            Assert.Equal(FarWatchWatchRequest.NearWatch, FarWatchDecisions.DecideWatchRequest(
                FarWatchState.Idle, false, true, false, true, 100.0, true, rewatch: false, rewatchMember: false));
        }

        [Fact]
        public void MapWatch_InARewatch_TheWatchedGhostRefreshesInsteadOfStopping()
        {
            Assert.Equal(GhostMapWatchAction.Refresh, GhostMapWatchHelper.ResolveWatchAction(4, 4, true, true, true,
                toggleIfAlreadyWatching: true, rewatching: true));
            Assert.Equal(GhostMapWatchAction.Stop, GhostMapWatchHelper.ResolveWatchAction(4, 4, true, true, true,
                toggleIfAlreadyWatching: true, rewatching: false));
            // Another mission's ghost: the far watch's refusal reads as a greyed Watch with its reason.
            Assert.Equal("Not available while rewatching", GhostMapWatchHelper.GetWatchButtonReason(
                GhostMapWatchAction.OutOfRange, "Not available while rewatching"));
        }

        // ------------------------------------------------------------------ reworded hovers and alarms

        // catches: Rewind / Fast-forward / Re-Fly / Real Spawn Control reading the far-watch text in a rewatch.
        [Fact]
        public void BlockedHoverText_IsTheRewatchTextInARewatchFlight()
        {
            Assert.Equal(CameraDroneIdentity.NotWhileWatchingFarText, CameraDroneIdentity.BlockedHoverText);
            CameraDroneIdentity.SetRewatchDrone(1234u, Guid.NewGuid());
            Assert.Equal(CameraDroneIdentity.NotWhileRewatchingText, CameraDroneIdentity.BlockedHoverText);
            Assert.False(RewindLauncher.CanRewindPreFileCheck("save", out string reason, false));
            Assert.Equal("Not available while rewatching", reason);
            Assert.False(RewindLauncher.CanFastForwardPreRuntime(null, out string ffReason, false));
            Assert.Equal("Not available while rewatching", ffReason);
        }

        [Theory]
        [InlineData(true, true, true)]
        [InlineData(true, false, false)]
        [InlineData(false, true, false)]
        public void GreysAlarmSwitch_EveryVesselAlarmInTheVisit(bool visit, bool hasVessel, bool expected)
        {
            Assert.Equal(expected, RewatchMissionOnly.GreysAlarmSwitch(visit, hasVessel));
        }

        // ------------------------------------------------------------------ the seam's probe

        [Theory]
        [InlineData("probe", null, "cycle", null, null)]
        [InlineData("probe", null, "gates", null, null)]
        [InlineData("probe", null, "maptab", null, null)]
        [InlineData("probe", null, "ghostmenu", null, null)]
        [InlineData("probe", null, "ghostmenu", "123", "arg-unread")]
        [InlineData("probe", null, "leavekey", null, null)]
        [InlineData("probe", null, "leavecancel", null, null)]
        [InlineData("probe", null, "leaveconfirm", null, null)]
        [InlineData("probe", null, "leavekey", "Mun", "arg-unread")]
        [InlineData("probe", null, "exitwatch", null, null)]
        [InlineData("probe", null, "mapfocus", "Mun", null)]
        [InlineData("probe", null, "mapmenu", "123", null)]
        [InlineData("probe", null, "switch", "123", null)]
        [InlineData("probe", null, null, null, "check-missing")]
        [InlineData("probe", null, "warp", null, "check-invalid")]
        [InlineData("probe", null, "mapfocus", null, "target-missing")]
        [InlineData("probe", null, "cycle", "Mun", "arg-unread")]
        [InlineData("probe", "latest", "cycle", null, "arg-unread")]
        [InlineData("status", null, "cycle", null, "arg-unread")]
        [InlineData("start", "latest", null, "Mun", "arg-unread")]
        [InlineData("start", "latest", null, null, null)]
        public void ProbeGrammar(string op, string tree, string check, string target, string expected)
        {
            Assert.Equal(expected, TestCommandRewatch.TryParseArgs(op, tree, check, target, out TestCommandRewatch.Args _));
        }

        [Fact]
        public void GateToken_AndStatusOtherVesselPid()
        {
            Assert.Equal("rewatch", TestCommandRewatch.GateToken(false, "Not available while rewatching"));
            Assert.Equal("other", TestCommandRewatch.GateToken(false, "Rewind save file missing"));
            Assert.Equal("open", TestCommandRewatch.GateToken(true, null));
            string status = TestCommandRewatch.FormatPayload(TestCommandRewatch.BuildStatusPayload(
                RewatchState.Watching, "t", "r", true, 11.5, 2774188063u));
            Assert.EndsWith("otherVesselPid=2774188063", status);
            Assert.Contains("probe", TestCommandRewatch.OpValues);
            Assert.Equal(new[] { "cycle", "mapfocus", "mapmenu", "switch", "exitwatch", "gates", "maptab", "ghostmenu",
                "leavekey", "leavecancel", "leaveconfirm" }, TestCommandRewatch.CheckValues);
        }

        // ------------------------------------------------------------------ wiring

        // catches: the Missions button leaving the rewatch again (owner ruling 15:34Z).
        [Fact]
        public void Wiring_TheMissionsButtonNeverLeavesTheRewatch()
        {
            string src = ReadSource("UI", "MissionsWindowUI.Interact.cs");
            Assert.DoesNotContain("CallRequestLeave(", src);
            Assert.DoesNotContain("RewatchLeaveReason.MissionButton", src);
            Assert.Contains("RewatchMissionOnly.DecideMissionWatchPress(", src);
        }

        // catches: a player's watch exit or the W cycle bypassing the rewatch rule.
        [Fact]
        public void Wiring_TheWatchExitAndTheCycleReadTheRule()
        {
            string watch = ReadSource("Controllers", "WatchModeController.cs");
            int exit = watch.IndexOf("internal void ExitWatchMode(", StringComparison.Ordinal);
            int guard = watch.IndexOf("RewatchMissionOnly.RefusesWatchExit(", exit, StringComparison.Ordinal);
            int release = watch.IndexOf("ReleaseWatchOverlayInput(", exit, StringComparison.Ordinal);
            Assert.True(exit >= 0 && guard > exit && guard < release, "the exit guard runs first in ExitWatchMode");
            int cycle = watch.IndexOf("internal void CycleToNextWatchable()", StringComparison.Ordinal);
            int branch = watch.IndexOf("CycleToNextRewatchMember(committed, rewatchTreeId)", cycle, StringComparison.Ordinal);
            int todays = watch.IndexOf("IsGhostWithinVisualRange(idx)", cycle, StringComparison.Ordinal);
            Assert.True(cycle >= 0 && branch > cycle && branch < todays, "the rewatch branch comes before today's eligibility");

            string far = ReadSource("Controllers", "FarWatchController.cs");
            Assert.Contains("IsRewatchMemberIndex(recordingIndex)", far);
        }

        // catches: a map focus, map menu, alarm or test-runner path left without the rewatch block.
        [Fact]
        public void Wiring_TheMapAlarmAndTestRunnerBlocks()
        {
            string patch = ReadSource("Patches", "RewatchMapFocusPatch.cs");
            Assert.Contains("typeof(PlanetariumCamera), nameof(PlanetariumCamera.SetTarget), new[] { typeof(MapObject) }", patch);
            Assert.Contains("typeof(FocusObject), \"OnCheckEnabled\"", patch);
            Assert.Contains("typeof(AlarmClockScenario), \"Update\"", patch);
            string select = ReadSource("Patches", "MapFocusObjectOnSelectPatch.cs");
            int prefix = select.IndexOf("static bool Prefix(object __instance", StringComparison.Ordinal);
            int block = select.IndexOf("RewatchMapFocusGate.RefusesFocusObject(", prefix, StringComparison.Ordinal);
            int arm = select.IndexOf("PrepareOwnedVesselSwitch(", prefix, StringComparison.Ordinal);
            Assert.True(prefix >= 0 && block > prefix && block < arm, "the click-block runs before the switch prep");
            string alarm = ReadSource("Patches", "AlarmJumpSwitchPatch.cs");
            Assert.True(CountOf(alarm, "RewatchMissionOnly.GreysAlarmSwitch(") >= 2, "both alarm marks read the rule");
            string runner = ReadSource("UI", "TestRunnerUI.cs");
            Assert.True(CountOf(runner, "RewatchHooks.CallIsRunning()") >= 2, "Run+ and Run All + Isolated read the rule");
            string fly = ReadSource("Rewind", "RewindInvoker.Gate.cs");
            Assert.Contains("CameraDroneIdentity.BlockedHoverText", fly);
            Assert.DoesNotContain("NotWhileWatchingFarText", fly);
        }

        // ------------------------------------------------------------------ the ghost icon menu

        // catches: Set As Target offered in a rewatch flight, where the active vessel is the drone.
        [Theory]
        [InlineData(false, true)]
        [InlineData(true, false)]
        public void GhostIconMenu_SetAsTargetHiddenOnlyInARewatchFlight(bool rewatchFlight, bool expected)
        {
            Assert.Equal(expected, GhostIconClickPatch.ShowsSetAsTarget(rewatchFlight));
        }

        [Fact]
        public void GhostMenuProbePayload_ListsTheEntriesAndTheTargetEntry()
        {
            var hidden = new List<KeyValuePair<string, string>>();
            TestCommandRewatch.AddGhostMenuPayload(hidden, 3, new[] { "Focus", "Refresh Watch" },
                GhostIconClickPatch.SetAsTargetLabel);
            Assert.Equal("rec=3 entries=Focus,Refresh_Watch setAsTarget=hidden",
                TestCommandRewatch.FormatPayload(hidden));
            var shown = new List<KeyValuePair<string, string>>();
            TestCommandRewatch.AddGhostMenuPayload(shown, 0, new[] { "Focus", "Set As Target", "Watch" },
                GhostIconClickPatch.SetAsTargetLabel);
            Assert.Equal("rec=0 entries=Focus,Set_As_Target,Watch setAsTarget=shown",
                TestCommandRewatch.FormatPayload(shown));
        }

        // catches: the click and the seam building different menus, or the entry added unconditionally.
        [Fact]
        public void Wiring_TheGhostIconMenuReadsTheRewatchFlight()
        {
            string patch = ReadSource("Patches", "GhostVesselLoadPatch.cs");
            int prefix = patch.IndexOf("static bool Prefix(OrbitRendererBase __instance", StringComparison.Ordinal);
            int open = patch.IndexOf("OpenGhostIconMenu(__instance.vessel, \"icon click\")", prefix, StringComparison.Ordinal);
            Assert.True(prefix >= 0 && open > prefix, "the left click opens the menu through OpenGhostIconMenu");
            Assert.Contains("ShowsSetAsTarget(CameraDroneIdentity.RewatchNoShip)", patch);
            int gate = patch.IndexOf("if (showSetAsTarget)", StringComparison.Ordinal);
            int entry = patch.IndexOf("new DialogGUIButton(SetAsTargetLabel", StringComparison.Ordinal);
            Assert.True(gate >= 0 && entry > gate, "the Set As Target entry sits behind the rewatch gate");
            Assert.Equal(1, CountOf(patch, "SetAsTargetLabel, () =>"));
            string seam = ReadSource("TestCommands", "ParsekTestCommandAddon.Rewatch.cs");
            Assert.Contains("GhostIconClickPatch.OpenGhostIconMenu(ghost, \"seam\")", seam);
        // ------------------------------------------------------------------ [ or ] asks first

        // catches: [ or ] leaving a rewatch with no confirmation (owner request 2026-12-09), a
        // second press stacking dialogs, or the countdown's skip losing its key.
        [Theory]
        [InlineData((int)RewatchState.Watching, false, (int)RewatchKeyLeaveStep.AskFirst)]
        [InlineData((int)RewatchState.Watching, true, (int)RewatchKeyLeaveStep.AlreadyAsking)]
        [InlineData((int)RewatchState.Ending, false, (int)RewatchKeyLeaveStep.EndNow)]
        [InlineData((int)RewatchState.Ending, true, (int)RewatchKeyLeaveStep.AlreadyAsking)]
        [InlineData((int)RewatchState.Entering, false, (int)RewatchKeyLeaveStep.EndNow)]
        [InlineData((int)RewatchState.Idle, false, (int)RewatchKeyLeaveStep.EndNow)]
        public void DecideKeyLeave_AsksFirstOnlyWhileWatching(int state, bool open, int expected)
        {
            Assert.Equal((RewatchKeyLeaveStep)expected, RewatchDecisions.DecideKeyLeave((RewatchState)state, open));
        }

        [Fact]
        public void LeaveConfirm_IsThePauseMenusDialog()
        {
            Assert.Equal("ParsekRewatchLeaveConfirm", RewatchLeaveConfirmDialog.DialogName);
            Assert.Equal(RewatchLeaveConfirmDialog.DialogName, FarWatchPauseMenuPatch.LeaveRewatchConfirmDialogName);
            Assert.Equal("Confirm: Leave Rewatch", RewatchLeaveConfirmDialog.Title);
            Assert.Equal(RewatchLeaveConfirmDialog.BuildMessage(false),
                RewatchLeaveConfirmDialog.BuildMessage(false));
            Assert.Contains("the Space Center", RewatchLeaveConfirmDialog.BuildMessage(false));
            Assert.False(RewatchLeaveConfirmDialog.TryPress(true), "no dialog stands, nothing to press");
        }

        // catches: the key's rewatch branch ending the visit before it asks, or Leave not
        // re-reading the visit before the end request.
        [Fact]
        public void Wiring_TheCycleKeyAsksBeforeLeavingARewatch()
        {
            string far = ReadSource("Controllers", "FarWatchController.cs");
            int key = far.IndexOf("internal void OnCycleKey(bool prev)", StringComparison.Ordinal);
            int decide = far.IndexOf("RewatchDecisions.DecideKeyLeave(", key, StringComparison.Ordinal);
            int show = far.IndexOf("RewatchLeaveConfirmDialog.Show(false,", key, StringComparison.Ordinal);
            int recheck = far.IndexOf("RewatchHooks.CallIsInVisitFlight()", show, StringComparison.Ordinal);
            int confirmedEnd = far.IndexOf("RequestEnd(FarWatchEndReason.PlayerStop)", show, StringComparison.Ordinal);
            int askReturn = far.IndexOf("return;", confirmedEnd, StringComparison.Ordinal);
            int oldEnd = far.IndexOf("RequestEnd(FarWatchEndReason.PlayerStop)", askReturn, StringComparison.Ordinal);
            Assert.True(key >= 0 && decide > key && show > decide, "the key decides, then asks");
            Assert.True(recheck > show && confirmedEnd > recheck, "Leave re-reads the visit before the end request");
            Assert.True(oldEnd > askReturn, "only EndNow reaches the unconfirmed end request");
            string seam = ReadSource("TestCommands", "ParsekTestCommandAddon.Rewatch.cs");
            Assert.Contains("fw.OnCycleKey(true)", seam);
            Assert.Contains("RewatchLeaveConfirmDialog.TryPress(", seam);
        }

        private static int CountOf(string text, string token)
        {
            int n = 0, at = 0;
            while ((at = text.IndexOf(token, at, StringComparison.Ordinal)) >= 0) { n++; at += token.Length; }
            return n;
        }

        // Comments are stripped; string literals are kept (some gates name a literal).
        private static string ReadSource(params string[] parts)
        {
            var all = new List<string> { AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek" };
            all.AddRange(parts);
            return SourceScanText.StripCSharpComments(File.ReadAllText(Path.GetFullPath(Path.Combine(all.ToArray()))));
        }
    }
}
