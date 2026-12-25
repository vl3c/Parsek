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
    /// mission's vessels can be watched, [ ] step between them alone (W does nothing), only the pause menu leaves, no switch,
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

        // catches (owner item 5, design 14): [ ] stepping onto a loop repeat after the member's
        // original pass, or refusing a member whose line end is unknown.
        [Theory]
        [InlineData(1000.0, 900.0, true)]
        [InlineData(1000.0, 1000.0, false)]
        [InlineData(1000.0, 1500.0, false)]
        [InlineData(double.NaN, 1500.0, true)]
        public void IsCycleCandidate_OnlyBeforeTheOriginalPassEnds(double passEnd, double now, bool expected)
        {
            Assert.Equal(expected, RewatchMissionOnly.IsCycleCandidate(true, false, true, false, passEnd, now));
            Assert.False(RewatchMissionOnly.IsCycleCandidate(true, true, true, false, passEnd, now));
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

            // [ walks back from the watched one, wrapping: from a, the last member b; from b, a.
            WatchModeController.CycleResolution back = WatchModeController.ResolveCycleTarget(
                committed, eligible, 0, "a", backward: true);
            Assert.True(back.HasTarget);
            Assert.Equal(3, back.NextIndex);
            Assert.True(back.IsWrap);
            WatchModeController.CycleResolution backFromB = WatchModeController.ResolveCycleTarget(
                committed, eligible, 3, "b", backward: true);
            Assert.Equal(0, backFromB.NextIndex);
            Assert.False(backFromB.IsWrap);

            // One member flying: no step (the watch stays, nothing toggles off).
            Func<int, bool> onlyA = idx => idx == 0;
            WatchModeController.CycleResolution none = WatchModeController.ResolveCycleTarget(committed, onlyA, 0, null);
            Assert.False(none.HasTarget);
            Assert.False(WatchModeController.ResolveCycleTarget(committed, onlyA, 0, "a", backward: true).HasTarget);
        }

        private static Recording RecAt(string id, double startUT)
        {
            var r = new Recording { RecordingId = id };
            r.Points.Add(new TrajectoryPoint { ut = startUT });
            return r;
        }

        // catches: [ and ] not being each other's undo, or a backward walk off by one (three
        // members in launch order; the cursor is the watched one).
        [Theory]
        [InlineData("a", false, "b")]
        [InlineData("b", false, "c")]
        [InlineData("c", false, "a")]
        [InlineData("a", true, "c")]
        [InlineData("b", true, "a")]
        [InlineData("c", true, "b")]
        [InlineData(null, true, "c")]
        [InlineData(null, false, "a")]
        public void AdvanceGroupWatchCursor_ForwardAndBackward(string watched, bool backward, string expected)
        {
            var committed = new List<Recording>
            {
                RecAt("c", 30),
                RecAt("a", 10),
                RecAt("b", 20),
            };
            var all = new HashSet<int> { 0, 1, 2 };
            GhostPlaybackLogic.GroupWatchAdvanceResult r = GhostPlaybackLogic.AdvanceGroupWatchCursor(
                all, committed, idx => true, watched, watched, backward);
            Assert.Equal(expected, r.NextRecordingId);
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
            Assert.Contains("MapCameraZoom.SetTargetKeepingZoom(camera, to, \"rewatch-tab\");", handler);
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
        [InlineData("probe", null, "nextkey", null, null)]
        [InlineData("probe", null, "prevkey", null, null)]
        [InlineData("probe", null, "pauseexit", null, null)]
        [InlineData("probe", null, "leavecancel", null, null)]
        [InlineData("probe", null, "leaveconfirm", null, null)]
        [InlineData("probe", null, "vkey", null, null)]
        [InlineData("probe", null, "vkey", "Mun", "arg-unread")]
        [InlineData("probe", null, "look", "left", null)]
        [InlineData("probe", null, "look", null, "target-missing")]
        [InlineData("probe", null, "cameratools", "flyby", null)]
        [InlineData("probe", null, "cameratools", null, "target-missing")]
        [InlineData("probe", null, "prevkey", "Mun", "arg-unread")]
        [InlineData("probe", null, "leavekey", null, "check-invalid")]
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
                "nextkey", "prevkey", "pauseexit", "leavecancel", "leaveconfirm", "part-menu-blocked", "vkey", "look", "cameratools", "mod-notice", "science-notice" },
                TestCommandRewatch.CheckValues);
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

        // catches: a player's watch exit bypassing the rewatch rule, or W stepping again in a
        // rewatch (owner ruling 2026-12-09 22:50Z: W does nothing there).
        [Fact]
        public void Wiring_TheWatchExitAndTheCycleReadTheRule()
        {
            string watch = ReadSource("Controllers", "WatchModeController.cs");
            int exit = watch.IndexOf("internal void ExitWatchMode(", StringComparison.Ordinal);
            int guard = watch.IndexOf("RewatchMissionOnly.RefusesWatchExit(", exit, StringComparison.Ordinal);
            int release = watch.IndexOf("ReleaseWatchOverlayInput(", exit, StringComparison.Ordinal);
            Assert.True(exit >= 0 && guard > exit && guard < release, "the exit guard runs first in ExitWatchMode");
            int cycle = watch.IndexOf("internal void CycleToNextWatchable()", StringComparison.Ordinal);
            int branch = watch.IndexOf("W does nothing in a rewatch", cycle, StringComparison.Ordinal);
            int missionCopy = watch.IndexOf("TryCycleToNewerMissionCopyInFarWatch()", cycle, StringComparison.Ordinal);
            int todays = watch.IndexOf("IsGhostWithinVisualRange(idx)", cycle, StringComparison.Ordinal);
            Assert.True(cycle >= 0 && branch > cycle && branch < missionCopy && branch < todays,
                "the rewatch's inert W comes before every W step");
            int stepEnd = watch.IndexOf("internal static bool IsVesselSituationSafe(", StringComparison.Ordinal);
            int step = watch.IndexOf("internal bool StepRewatchMember(bool backward)", StringComparison.Ordinal);
            Assert.True(step > 0 && stepEnd > step);
            Assert.DoesNotContain("CycleToNextRewatchMember(", watch.Substring(cycle, step - cycle));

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

        // catches: Set As Target offered while the active vessel is the camera drone (a rewatch
        // flight, and an ordinary far watch), or hidden while the player's ship is.
        [Theory]
        [InlineData(false, false, true)]
        [InlineData(true, false, false)]
        [InlineData(true, true, false)]
        [InlineData(false, true, false)]
        public void GhostIconMenu_SetAsTargetHiddenWhileTheDroneIsTheActiveVessel(
            bool rewatchFlight, bool cameraDroneFlies, bool expected)
        {
            Assert.Equal(expected, GhostIconClickPatch.ShowsSetAsTarget(rewatchFlight, cameraDroneFlies));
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
            Assert.Contains("ShowsSetAsTarget(CameraDroneIdentity.RewatchNoShip, CameraDroneIdentity.Exists)", patch);
            int gate = patch.IndexOf("if (showSetAsTarget)", StringComparison.Ordinal);
            int entry = patch.IndexOf("new DialogGUIButton(SetAsTargetLabel", StringComparison.Ordinal);
            Assert.True(gate >= 0 && entry > gate, "the Set As Target entry sits behind the rewatch gate");
            Assert.Equal(1, CountOf(patch, "SetAsTargetLabel, () =>"));
            string seam = ReadSource("TestCommands", "ParsekTestCommandAddon.Rewatch.cs");
            Assert.Contains("GhostIconClickPatch.OpenGhostIconMenu(ghost, \"seam\")", seam);
        }

        // ------------------------------------------------------------------ [ ] step, the pause menu leaves

        [Fact]
        public void LeaveConfirm_IsThePauseMenusDialog()
        {
            Assert.Equal("ParsekRewatchLeaveConfirm", RewatchLeaveConfirmDialog.DialogName);
            Assert.Equal(RewatchLeaveConfirmDialog.DialogName, FarWatchPauseMenuPatch.LeaveRewatchConfirmDialogName);
            Assert.Equal("Confirm: Leave Rewatch", RewatchLeaveConfirmDialog.Title);
            Assert.Contains("the Space Center", RewatchLeaveConfirmDialog.BuildMessage(false));
            Assert.False(RewatchLeaveConfirmDialog.TryPress(true), "no dialog stands, nothing to press");
        }

        // catches: [ or ] leaving a rewatch again (owner ruling 2026-12-09 22:50Z: they step
        // through the mission's vessels, only the pause menu leaves), or the step losing its
        // direction on the way from the key to the watch.
        [Fact]
        public void Wiring_TheCycleKeyStepsAndNeverLeavesARewatch()
        {
            string far = ReadSource("Controllers", "FarWatchController.cs");
            int key = far.IndexOf("internal void OnCycleKey(bool prev)", StringComparison.Ordinal);
            int rewatchBranch = far.IndexOf("if (rewatch)", key, StringComparison.Ordinal);
            int step = far.IndexOf("host.StepRewatchMemberByKey(prev)", key, StringComparison.Ordinal);
            int branchReturn = far.IndexOf("return;", step, StringComparison.Ordinal);
            int end = far.IndexOf("RequestEnd(FarWatchEndReason.PlayerStop)", key, StringComparison.Ordinal);
            Assert.True(key >= 0 && rewatchBranch > key && step > rewatchBranch && branchReturn > step,
                "the rewatch branch steps and returns");
            Assert.True(end > branchReturn, "only the plain far watch reaches the end request");
            Assert.DoesNotContain("RewatchLeaveConfirmDialog", far.Substring(key, end - key));

            string flight = ReadSource("Controllers", "ParsekFlight.cs");
            Assert.Contains("return watchMode.StepRewatchMember(previous);", flight);

            string seam = ReadSource("TestCommands", "ParsekTestCommandAddon.Rewatch.cs");
            Assert.Contains("fw.OnCycleKey(args.Check == RewatchProbeCheck.PrevKey)", seam);
            Assert.Contains("TryFindPauseMenuButton(\"spacecenter\"", seam);
            Assert.Contains("RewatchLeaveConfirmDialog.TryPress(", seam);
        }

        // catches: the hint still telling the player that [ ] leave.
        [Fact]
        public void OverlayHint_NamesTheStepAndThePauseMenuLeave()
        {
            Assert.Equal("[ ] vessel  |  V camera  |  F forward  |  Esc leave", RewatchDecisions.OverlayHintText);
            Assert.DoesNotContain("W ", RewatchDecisions.OverlayHintText);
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
