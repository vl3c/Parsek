using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Mission Rewatch step 3 (docs/dev/design-mission-rewatch.md 2, 6.1, 8 row 3, 11.17): the
    /// Rewatching title in the Watching box, the pause menu's exits leaving the rewatch through
    /// the countdown (Main Menu returning to the main menu after the restore), and the game's
    /// quit putting the save back.
    /// </summary>
    [Collection("Sequential")]
    public class MissionRewatchFinishTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly List<string> screenMessages = new List<string>();
        private int restoreCalls;
        private int coldReturns;
        private int mainMenuReturns;
        private float now;
        private bool restoreOk = true;

        public MissionRewatchFinishTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ScreenMessageSinkForTesting = (m, d) => screenMessages.Add(m);
            RewatchSession.ResetForTesting();
            RewatchSession.InstallHooks();
            RewatchSession.RealtimeForTesting = () => now;
            RewatchSession.WarpRateIndexForTesting = () => 0;
            RewatchSession.WarpRateForTesting = () => 1f;
            RewatchSession.PausedForTesting = () => false;
            RewatchSession.WarpTo1xForTesting = () => { };
            RewatchSession.RestoreForTesting = () =>
            {
                restoreCalls++;
                return restoreOk
                    ? new RewatchReturnPoint.RestoreOutcome { Ok = true, Verified = true, Restored = 2 }
                    : new RewatchReturnPoint.RestoreOutcome { Ok = false, Problem = "test" };
            };
            RewatchSession.ColdReturnForTesting = () => coldReturns++;
            RewatchSession.MainMenuReturnForTesting = () => mainMenuReturns++;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            RewatchSession.ResetForTesting();
        }

        private static void RunQueuedRestore()
        {
            for (int i = 0; i < RewatchSession.RestoreQueueTicks; i++)
                RewatchSession.Tick();
        }

        private void CountDownToTheLeave()
        {
            for (int s = 0; s < 8 && restoreCalls == 0; s++)
            {
                RewatchSession.Tick();
                now += 1f;
            }
            RunQueuedRestore();
        }

        // ------------------------------------------------------------------ the overlay (2)

        [Theory]
        [InlineData((int)RewatchState.Idle, false, (int)RewatchOverlayMode.None)]
        [InlineData((int)RewatchState.Preparing, false, (int)RewatchOverlayMode.Hidden)]
        [InlineData((int)RewatchState.Entering, false, (int)RewatchOverlayMode.Hidden)]
        [InlineData((int)RewatchState.Watching, false, (int)RewatchOverlayMode.Show)]
        [InlineData((int)RewatchState.Watching, true, (int)RewatchOverlayMode.Hidden)]
        [InlineData((int)RewatchState.Ending, false, (int)RewatchOverlayMode.Hidden)]
        [InlineData((int)RewatchState.Restoring, false, (int)RewatchOverlayMode.Hidden)]
        [InlineData((int)RewatchState.Returning, false, (int)RewatchOverlayMode.Hidden)]
        public void Overlay_ShowsOnlyWhileWatchingWithNoLeaveUnderWay(int state, bool leaving, int expected)
        {
            Assert.Equal((RewatchOverlayMode)expected, RewatchDecisions.DecideOverlay((RewatchState)state, leaving));
        }

        [Theory]
        [InlineData(-10.0, 21600, "T-0:10")]
        [InlineData(-0.4, 21600, "T-0:01")]
        [InlineData(0.0, 21600, "T+0:00")]
        [InlineData(83.9, 21600, "T+1:23")]
        [InlineData(3723.0, 21600, "T+1:02:03")]
        [InlineData(3 * 21600 + 3723.0, 21600, "T+3d 1:02:03")]
        [InlineData(3 * 21600 + 3723.0, 86400, "T+19:02:03")]
        [InlineData(-45.0, 21600, "T-0:45")]
        [InlineData(180.0, 21600, "T+3:00")]
        [InlineData(5 * 3600.0, 21600, "T+5:00:00")]
        [InlineData(40 * 21600.0, 21600, "T+40d 0:00:00")]
        // The owner's Duna rewatch: day 1223 of a 426-day year (2026-12-21).
        [InlineData(1223 * 21600.0 + 6678, 21600, "T+2y 371d 1:51:18")]
        [InlineData(2 * 426 * 21600.0 + 6678, 21600, "T+2y 0d 1:51:18")]
        [InlineData(426 * 21600.0 - 1, 21600, "T+425d 5:59:59")]
        [InlineData(426 * 21600.0, 21600, "T+1y 0d 0:00:00")]
        [InlineData(365 * 86400.0 - 1, 86400, "T+364d 23:59:59")]
        [InlineData(365 * 86400.0, 86400, "T+1y 0d 0:00:00")]
        [InlineData(double.NaN, 21600, "T+?")]
        public void MissionClock_CountsFromTheLaunchInThePlayersCalendar(double elapsed, int day, string expected)
        {
            Assert.Equal(expected, RewatchDecisions.FormatMissionClock(elapsed, GameCalendar.Stock(day == 21600)));
        }

        [Fact]
        public void OverlayTitle_OneLineWhenItFitsElseMissionThenVesselAndClock()
        {
            Func<string, float> measure = t => t.Length * 7f;
            string[] one = RewatchDecisions.BuildOverlayTitleLines("Mun Express", "Lander", "T+1:23", measure, 300f);
            Assert.Equal(new[] { "Rewatching: Mun Express, Lander, T+1:23" }, one);
            string[] two = RewatchDecisions.BuildOverlayTitleLines("A Very Long Mission Name Indeed",
                "Long Vessel Name Mk II", "T+1:02:03", measure, 288f);
            Assert.Equal(new[] { "Rewatching: A Very Long Mission Name Indeed", "Long Vessel Name Mk II, T+1:02:03" }, two);
            Assert.Equal(new[] { "Rewatching: Lander, T-0:05" },
                RewatchDecisions.BuildOverlayTitleLines(null, "Lander", "T-0:05", measure, 10f));
            Assert.Equal(new[] { "Rewatching: Mun Express, T+0:00" },
                RewatchDecisions.BuildOverlayTitleLines("Mun Express", "", "T+0:00", measure, 300f));
        }

        // catches: a long vessel name wrapping the mission clock out of its 22 px line (the
        // owner's Duna rewatch, 2026-12-21: the box read "Duna 4 - CL Test 1 Lander, T+1224d"
        // and the hours were gone).
        [Fact]
        public void OverlayTitle_ThreeLinesWhenVesselAndClockDoNotFitOne()
        {
            Func<string, float> measure = t => t.Length * 7f;
            const string vessel = "Duna 4 - CL Test 1 Lander", clock = "T+2y 371d 1:51:18";
            string both = vessel + ", " + clock;
            Assert.Equal(new[] { "Rewatching: Duna 4 - CL Test 1", vessel, clock },
                RewatchDecisions.BuildOverlayTitleLines("Duna 4 - CL Test 1", vessel, clock, measure, measure(both) - 1f));
            Assert.Equal(new[] { "Rewatching: Duna 4 - CL Test 1", both },
                RewatchDecisions.BuildOverlayTitleLines("Duna 4 - CL Test 1", vessel, clock, measure, measure(both)));
            // No vessel name: nothing to split.
            Assert.Equal(new[] { "Rewatching: Duna 4 - CL Test 1", clock },
                RewatchDecisions.BuildOverlayTitleLines("Duna 4 - CL Test 1", "", clock, measure, 10f));
        }

        // catches: a box that does not grow with its title lines (the third line drawn over the
        // hint, or outside the background), for the rewatch box and the near / far Watching box,
        // which share one draw.
        [Fact]
        public void OverlayBox_HeightAndHintFollowTheLineCount()
        {
            string body = MissionProfileFixtureTests.MethodBody("Controllers", "WatchModeController.cs",
                "internal void DrawWatchModeOverlay()");
            Assert.Contains("float titleH = 22f * titleLines.Length;", body);
            Assert.Contains("float boxH = titleH + 28f", body);
            Assert.Contains("overlayBox.Resolve(boxW, boxH)", body);
            Assert.Contains("float hintY = y + 5 + titleH;", body);
        }

        [Fact]
        public void OverlayFacts_ReadTheMissionAndTheClockFromTheRootsLaunch()
        {
            Assert.Equal(RewatchOverlayMode.None, RewatchHooks.CallOverlayFacts().Mode);
            RewatchSession.SetStateForTesting(RewatchState.Watching, "t1", "r1");
            RewatchSession.SetOverlayFactsForTesting("Mun Express", 1000.0);
            RewatchSession.UniversalTimeForTesting = () => 995.0;
            RewatchOverlayFacts f = RewatchHooks.CallOverlayFacts();
            Assert.Equal(RewatchOverlayMode.Show, f.Mode);
            Assert.Equal("Mun Express", f.MissionName);
            Assert.Equal(-5.0, f.ElapsedSeconds, 6);
            // The countdown hides the box (its message says what comes next).
            RewatchHooks.CallLeave(RewatchLeaveReason.PlayerStop);
            Assert.Equal(RewatchOverlayMode.Hidden, RewatchHooks.CallOverlayFacts().Mode);
        }

        [Theory]
        [InlineData((int)RewatchOverlayMode.None, true, true, false)]
        [InlineData((int)RewatchOverlayMode.Show, false, false, false)]
        [InlineData((int)RewatchOverlayMode.Show, true, false, true)]
        [InlineData((int)RewatchOverlayMode.Show, false, true, true)]
        [InlineData((int)RewatchOverlayMode.Hidden, false, false, true)]
        public void WatchingBox_HidesUnderTheCurtainF2AndTheSessionsHide(int mode, bool curtain, bool f2, bool hidden)
        {
            Assert.Equal(hidden, ParsekFlight.RewatchOverlayHidden((RewatchOverlayMode)mode, curtain, f2));
        }

        // ------------------------------------------------------------------ the pause menu (6.1)

        [Theory]
        // isMainMenuExit, isRewatchExit, menuOpen, inVisit, running, farWatchHolds -> action
        [InlineData(false, true, false, true, true, true, (int)PauseMenuButtonAction.LeaveRewatch)]   // Space Center in the visit
        [InlineData(true, true, false, true, true, true, (int)PauseMenuButtonAction.LeaveRewatch)]    // Main Menu in the visit
        [InlineData(false, false, false, true, true, true, (int)PauseMenuButtonAction.BlockedByRewatch)] // Revert / Save / Load
        [InlineData(false, false, false, true, true, false, (int)PauseMenuButtonAction.BlockedByRewatch)] // Save before the adoption
        [InlineData(true, true, true, true, true, true, (int)PauseMenuButtonAction.Stock)]            // Main Menu after a failed restore
        [InlineData(false, true, true, true, true, true, (int)PauseMenuButtonAction.LeaveRewatch)]    // Space Center after a failed restore: retry
        [InlineData(false, true, false, false, true, false, (int)PauseMenuButtonAction.BlockedByRewatch)] // Space Center in the hold
        [InlineData(false, true, false, false, false, true, (int)PauseMenuButtonAction.EndFarWatchThenStock)] // an ordinary far watch
        [InlineData(true, true, false, false, false, false, (int)PauseMenuButtonAction.Stock)]        // no watch at all
        public void PauseMenuButton_LeavesInTheVisitAndKeepsTheRestGreyed(bool menuExit, bool rewatchExit, bool menuOpen,
            bool inVisit, bool running, bool farHolds, int expected)
        {
            Assert.Equal((PauseMenuButtonAction)expected,
                FarWatchPauseMenuPatch.DecideButton(menuExit, rewatchExit, menuOpen, inVisit, running, farHolds));
        }

        [Fact]
        public void PauseMenuLabels_TheFourExitsAreTheRewatchExits()
        {
            string[] labels = { "Revert Flight", "Load Game", "Save Game", "Save", "Space Center", "Tracking Station", "Quit", "Main Menu" };
            Assert.Equal(labels.Length, FarWatchPauseMenuPatch.BlockedLabelKeys.Length);
            Assert.Equal("#autoLOC_360586", FarWatchPauseMenuPatch.BlockedLabelKeys[4]);
            Assert.Equal("#autoLOC_360600", FarWatchPauseMenuPatch.BlockedLabelKeys[5]);
            Assert.True(FarWatchPauseMenuPatch.IsRewatchExitLabel("<color=orange>Space Center</color>", labels));
            Assert.True(FarWatchPauseMenuPatch.IsRewatchExitLabel("Tracking Station", labels));
            Assert.True(FarWatchPauseMenuPatch.IsRewatchExitLabel("Main Menu", labels));
            Assert.False(FarWatchPauseMenuPatch.IsRewatchExitLabel("Revert Flight", labels));
            Assert.False(FarWatchPauseMenuPatch.IsRewatchExitLabel("Save Game", labels));
            Assert.Equal(FarWatchPauseMenuPatch.LeaveRewatchToMainMenuHoverText,
                FarWatchPauseMenuPatch.TooltipFor(PauseMenuButtonAction.LeaveRewatch, true, "stock"));
            Assert.Equal(FarWatchPauseMenuPatch.LeaveRewatchToSpaceCenterHoverText,
                FarWatchPauseMenuPatch.TooltipFor(PauseMenuButtonAction.LeaveRewatch, false, "stock"));
            Assert.Equal(RewatchHooks.NotWhileRewatchingText,
                FarWatchPauseMenuPatch.TooltipFor(PauseMenuButtonAction.BlockedByRewatch, false, "stock"));
            Assert.Equal("stock", FarWatchPauseMenuPatch.TooltipFor(PauseMenuButtonAction.Stock, true, "stock"));
        }

        [Theory]
        [InlineData((int)RewatchState.Watching, (int)RewatchEndRequestStep.StartCountdown)]
        [InlineData((int)RewatchState.Ending, (int)RewatchEndRequestStep.LeaveNow)]
        [InlineData((int)RewatchState.Entering, (int)RewatchEndRequestStep.LeaveNow)]
        [InlineData((int)RewatchState.Idle, (int)RewatchEndRequestStep.Ignore)]
        public void PauseMenuExit_TakesTheSamePathAsTheKeys(int state, int expected)
        {
            Assert.Equal((RewatchEndRequestStep)expected,
                RewatchDecisions.DecideEndRequest((RewatchState)state, RewatchLeaveReason.PauseMenuExit));
        }

        // catches: Main Menu returning to the Space Center (the cold return) instead of the main
        // menu, and the countdown naming the wrong destination.
        [Fact]
        public void PauseMenuMainMenu_CountsDownRestoresThenLoadsTheMainMenu()
        {
            RewatchSession.SetStateForTesting(RewatchState.Watching, "t1", "r1");
            RewatchHooks.CallRequestPauseMenuExit(true);
            Assert.Equal(RewatchState.Ending, RewatchSession.State);
            Assert.True(RewatchSession.ReturnToMainMenu);
            Assert.Contains(logLines, l => l.Contains("[Rewatch]") && l.Contains("Pause menu exit dest=MAINMENU state=Watching step=StartCountdown"));
            RewatchSession.Tick();
            Assert.Equal("Rewatch ending: back to the main menu in 5", screenMessages.Last());
            CountDownToTheLeave();
            Assert.Equal(1, restoreCalls);
            Assert.Equal(1, mainMenuReturns);
            Assert.Equal(0, coldReturns);
            Assert.Equal(RewatchState.Returning, RewatchSession.State);
            Assert.Equal(RewatchLeaveReason.PauseMenuExit, RewatchSession.LastLeaveReason);

            Assert.True(RewatchSession.OnMainMenuLoaded());
            Assert.Equal(RewatchState.Idle, RewatchSession.State);
            Assert.False(RewatchSession.ReturnToMainMenu);
            Assert.Contains(logLines, l => l.Contains("[Rewatch]") && l.Contains("Returned scene=MAINMENU"));
        }

        [Fact]
        public void PauseMenuSpaceCenter_SecondPressSkipsTheCountAndReturnsToTheSpaceCenter()
        {
            RewatchSession.SetStateForTesting(RewatchState.Watching, "t1", "r1");
            RewatchHooks.CallRequestPauseMenuExit(false);
            RewatchSession.Tick();
            Assert.Equal("Rewatch ending: back to the Space Center in 5", screenMessages.Last());
            RewatchHooks.CallRequestPauseMenuExit(false);
            Assert.Contains(logLines, l => l.Contains("End request reason=PauseMenuExit state=Ending: the countdown is skipped"));
            RewatchSession.Tick();
            RunQueuedRestore();
            Assert.Equal(1, restoreCalls);
            Assert.Equal(1, coldReturns);
            Assert.Equal(0, mainMenuReturns);
        }

        // catches: Main Menu pressed during the mission's own countdown not changing where it goes.
        [Fact]
        public void PauseMenuMainMenu_DuringTheMissionsCountdownLeavesNowToTheMainMenu()
        {
            RewatchSession.SetStateForTesting(RewatchState.Watching, "t1", "r1");
            RewatchHooks.CallLeave(RewatchLeaveReason.MissionEnded);
            RewatchSession.Tick();
            RewatchHooks.CallRequestPauseMenuExit(true);
            RewatchSession.Tick();
            RunQueuedRestore();
            Assert.Equal(1, mainMenuReturns);
            Assert.Equal(0, coldReturns);
        }

        [Fact]
        public void PauseMenuExit_OutsideTheVisitTakesNoDestination()
        {
            RewatchHooks.CallRequestPauseMenuExit(true);
            Assert.False(RewatchSession.ReturnToMainMenu);
            Assert.Equal(RewatchState.Idle, RewatchSession.State);
            Assert.Contains(logLines, l => l.Contains("Pause menu exit dest=MAINMENU state=Idle step=Ignore"));
        }

        // ------------------------------------------------------------------ the quit (6.1)

        [Theory]
        [InlineData((int)RewatchState.Idle, false, (int)RewatchQuitStep.Nothing)]
        [InlineData((int)RewatchState.Preparing, false, (int)RewatchQuitStep.NoCopy)]
        [InlineData((int)RewatchState.Rewinding, false, (int)RewatchQuitStep.Restore)]
        [InlineData((int)RewatchState.Entering, false, (int)RewatchQuitStep.Restore)]
        [InlineData((int)RewatchState.Watching, false, (int)RewatchQuitStep.Restore)]
        [InlineData((int)RewatchState.Ending, false, (int)RewatchQuitStep.Restore)]
        [InlineData((int)RewatchState.Restoring, false, (int)RewatchQuitStep.Restore)]
        [InlineData((int)RewatchState.Watching, true, (int)RewatchQuitStep.KeepForRecovery)]
        [InlineData((int)RewatchState.Returning, false, (int)RewatchQuitStep.AlreadyRestored)]
        public void Quit_PutsTheSaveBackInEveryStateWithACopy(int state, bool abandon, int expected)
        {
            Assert.Equal((RewatchQuitStep)expected, RewatchDecisions.DecideQuit((RewatchState)state, abandon));
        }

        // catches: closing the game mid-rewatch leaving the rewound folder for the next start
        // (the design's Quit restores and closes; no return load).
        [Fact]
        public void Quit_RestoresAtOnceWithNoReturnLoad()
        {
            RewatchSession.SetStateForTesting(RewatchState.Watching, "t1", "r1");
            RewatchHooks.CallApplicationQuit();
            Assert.Equal(1, restoreCalls);
            Assert.Equal(0, coldReturns);
            Assert.Equal(0, mainMenuReturns);
            Assert.Equal(RewatchState.Idle, RewatchSession.State);
            Assert.Equal(RewatchLeaveReason.Quit, RewatchSession.LastLeaveReason);
            Assert.Contains(logLines, l => l.Contains("[Rewatch]") && l.Contains("Leave reason=Quit state=Watching"));
            Assert.Contains(logLines, l => l.Contains("Quit restore done verified=True"));
        }

        [Fact]
        public void Quit_FailedRestoreKeepsTheReturnPointForTheNextStart()
        {
            restoreOk = false;
            RewatchSession.SetStateForTesting(RewatchState.Ending, "t1", "r1");
            RewatchHooks.CallApplicationQuit();
            Assert.Equal(RewatchDecisions.RestoreAttemptsPerLeave, restoreCalls);
            Assert.Equal(RewatchState.Restoring, RewatchSession.State);
            Assert.Contains(logLines, l => l.Contains("[ERROR][Rewatch]") && l.Contains("Quit restore failed"));
        }

        // catches: the seam's abandon (MRW-4's crash) being undone by the quit's own restore.
        [Fact]
        public void Quit_AfterTheSeamsAbandonKeepsTheReturnPoint()
        {
            RewatchSession.SetStateForTesting(RewatchState.Watching, "t1", "r1");
            RewatchSession.ArmAbandonQuit();
            RewatchHooks.CallApplicationQuit();
            Assert.Equal(0, restoreCalls);
            Assert.Contains(logLines, l => l.Contains("[WARN][Rewatch]") && l.Contains("the seam's abandon keeps the return point"));
            Assert.DoesNotContain(logLines, l => l.Contains("Leave reason=Quit"));
        }

        [Fact]
        public void Quit_WithNoRewatchDoesNothing()
        {
            RewatchHooks.CallApplicationQuit();
            Assert.Equal(0, restoreCalls);
            Assert.DoesNotContain(logLines, l => l.Contains("[Rewatch]"));
        }

        // ------------------------------------------------------------------ wiring

        [Fact]
        public void Wiring_QuitMainMenuAndAbandonReachTheSession()
        {
            string harmony = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "ParsekHarmony.cs"));
            Assert.Contains("RewatchHooks.CallApplicationQuit()", FarWatchSource.Body(harmony, "void OnApplicationQuit()"));

            string addon = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "RewatchRecoveryAddon.cs"));
            string awake = FarWatchSource.Body(addon, "public void Awake()");
            int mm = awake.IndexOf("RewatchSession.OnMainMenuLoaded()", StringComparison.Ordinal);
            int rec = awake.IndexOf("RunRecovery(", StringComparison.Ordinal);
            Assert.True(mm >= 0 && rec > mm, "the main-menu return ends before the recovery pass");

            string seam = FarWatchSource.Strip(FarWatchSource.Read("TestCommands", "ParsekTestCommandAddon.Rewatch.cs"));
            int abandon = seam.IndexOf("case RewatchOp.Abandon:", StringComparison.Ordinal);
            int arm = seam.IndexOf("RewatchSession.ArmAbandonQuit()", abandon, StringComparison.Ordinal);
            int quit = seam.IndexOf("pendingQuit = true", abandon, StringComparison.Ordinal);
            Assert.True(abandon > 0 && arm > abandon && quit > arm, "the abandon arms its no-restore quit before it quits");
        }

        // catches: the kept-open exits running stock's save-and-exit (a persistent write and a
        // scene load the gate refuses) instead of the leave.
        [Fact]
        public void Wiring_PauseMenuExitsReplaceStocksClickWithTheLeave()
        {
            string pause = FarWatchSource.Strip(FarWatchSource.Read("Patches", "FarWatchPauseMenuPatch.cs"));
            string wrap = FarWatchSource.Body(pause, "private static int Wrap(");
            Assert.Contains("button.onOptionSelected = () =>", wrap);
            Assert.Contains("ShowLeaveRewatchConfirmation(optionText, menuExit)", wrap);
            string confirm = FarWatchSource.Body(pause, "private static void ShowLeaveRewatchConfirmation(");
            Assert.Contains("LeaveRewatchFromPauseMenu(optionText, menuExit)", confirm);
            string leave = FarWatchSource.Body(pause, "private static void LeaveRewatchFromPauseMenu(");
            int close = leave.IndexOf("PauseMenu.Close()", StringComparison.Ordinal);
            int request = leave.IndexOf("RewatchHooks.CallRequestPauseMenuExit(menuExit)", StringComparison.Ordinal);
            Assert.True(close >= 0 && request > close, "the pause menu closes (so the count runs) before the request");
            Assert.DoesNotContain("saveAndExit", leave);
        }
    }
}
