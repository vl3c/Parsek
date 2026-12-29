using System.Collections.Generic;
using System.Linq;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// P5.7 coverage for the LoadGame focusability decision + completion payload. A null
    /// / incompatible game or an out-of-range active-vessel index must fail with
    /// load-failed rather than sending FlightDriver.StartAndFocusVessel a bad index
    /// (design edge case 27). Fails if a bad load is treated as focusable, or if the
    /// completion payload keys drift.
    /// </summary>
    public class TestCommandLoadGameTests
    {
        private static string Val(List<KeyValuePair<string, string>> p, string key)
            => p.First(kv => kv.Key == key).Value;

        [Fact]
        public void Focusable_ValidGame_InRangeIdx()
        {
            Assert.True(TestCommandLoadGame.IsLoadedGameFocusable(
                gamePresent: true, compatible: true, flightStatePresent: true, protoVesselsPresent: true,
                activeVesselIdx: 0, protoVesselCount: 3));
        }

        [Fact]
        public void NotFocusable_NullGame()
        {
            Assert.False(TestCommandLoadGame.IsLoadedGameFocusable(false, false, false, false, 0, 0));
        }

        [Fact]
        public void NotFocusable_IncompatibleGame()
        {
            // A version-incompatible game (Game.compatible == false) is NOT focusable even
            // though it parsed and has an in-range active vessel.
            Assert.False(TestCommandLoadGame.IsLoadedGameFocusable(
                gamePresent: true, compatible: false, flightStatePresent: true, protoVesselsPresent: true,
                activeVesselIdx: 0, protoVesselCount: 3));
        }

        [Fact]
        public void NotFocusable_NullFlightState_OrProtoVessels()
        {
            Assert.False(TestCommandLoadGame.IsLoadedGameFocusable(true, true, false, false, 0, 1));
            Assert.False(TestCommandLoadGame.IsLoadedGameFocusable(true, true, true, false, 0, 1));
        }

        [Fact]
        public void NotFocusable_IdxOutOfRange()
        {
            Assert.False(TestCommandLoadGame.IsLoadedGameFocusable(true, true, true, true, -1, 2));
            Assert.False(TestCommandLoadGame.IsLoadedGameFocusable(true, true, true, true, 2, 2));
            Assert.False(TestCommandLoadGame.IsLoadedGameFocusable(true, true, true, true, 5, 2));
        }

        // ----- LoadRoute (the ledger-lane no-vessel extension): a vessel-less
        // clean-slate career must resume to SPACECENTER, never load-fail. The
        // first live L-track run (2026-07-23) proved every career fixture is
        // NECESSARILY vessel-less; the old focusable-or-fail contract blocked
        // the whole ledger lane deterministically. -----

        [Fact]
        public void Route_FocusableGame_Flight()
        {
            Assert.Equal(LoadRoute.Focusable, TestCommandLoadGame.DecideLoadRoute(
                true, true, true, true, activeVesselIdx: 0, protoVesselCount: 3));
        }

        [Fact]
        public void Route_VesselLessCleanSlate_SpaceCenter()
        {
            // The fresh-career/science/sandbox fixtures: zero vessels, idx -1.
            Assert.Equal(LoadRoute.NoVesselSpaceCenter, TestCommandLoadGame.DecideLoadRoute(
                true, true, true, true, activeVesselIdx: -1, protoVesselCount: 0));
        }

        [Fact]
        public void Route_ParkedVesselsNoActive_SpaceCenter()
        {
            // activeVessel = -1 with parked vessels: a valid KSC-resume save.
            Assert.Equal(LoadRoute.NoVesselSpaceCenter, TestCommandLoadGame.DecideLoadRoute(
                true, true, true, true, activeVesselIdx: -1, protoVesselCount: 2));
        }

        [Fact]
        public void Route_NullProtoVesselList_SpaceCenterNotFailed()
        {
            // A null proto-vessel LIST is tolerated on the no-vessel route (KSP
            // normalizes it at scene start); game validity still gates.
            Assert.Equal(LoadRoute.NoVesselSpaceCenter, TestCommandLoadGame.DecideLoadRoute(
                true, true, true, false, activeVesselIdx: -1, protoVesselCount: 0));
        }

        [Fact]
        public void Route_InvalidGame_Failed()
        {
            Assert.Equal(LoadRoute.Failed, TestCommandLoadGame.DecideLoadRoute(
                false, false, false, false, 0, 0));
            Assert.Equal(LoadRoute.Failed, TestCommandLoadGame.DecideLoadRoute(
                true, false, true, true, 0, 1));   // incompatible
            Assert.Equal(LoadRoute.Failed, TestCommandLoadGame.DecideLoadRoute(
                true, true, false, false, -1, 0)); // no flight state
        }

        [Fact]
        public void Completion_SpaceCenterRoute_CompletesOnSettledKsc()
        {
            Assert.Equal(LoadCompletionDecision.CompleteOk,
                TestCommandLoadGame.DecideLoadCompletion(
                    5.0, TestCommandScene.SpaceCenter, currentGameNonNull: true,
                    budgetSeconds: 600.0, expectedScene: TestCommandScene.SpaceCenter));
            // A FLIGHT settle does NOT complete the KSC route (and vice versa:
            // the default route still requires FLIGHT).
            Assert.Equal(LoadCompletionDecision.StillWaiting,
                TestCommandLoadGame.DecideLoadCompletion(
                    5.0, TestCommandScene.Flight, true, 600.0, TestCommandScene.SpaceCenter));
            Assert.Equal(LoadCompletionDecision.StillWaiting,
                TestCommandLoadGame.DecideLoadCompletion(
                    5.0, TestCommandScene.SpaceCenter, true, 600.0));
        }

        [Fact]
        public void Completion_SpaceCenterRoute_MenuBounceAndTimeoutKeepMeanings()
        {
            Assert.Equal(LoadCompletionDecision.LoadFailedMenu,
                TestCommandLoadGame.DecideLoadCompletion(
                    5.0, TestCommandScene.MainMenu, false, 600.0, TestCommandScene.SpaceCenter));
            Assert.Equal(LoadCompletionDecision.LoadTimeout,
                TestCommandLoadGame.DecideLoadCompletion(
                    600.0, TestCommandScene.Loading, false, 600.0, TestCommandScene.SpaceCenter));
        }

        [Fact]
        public void CompletePayload_CarriesSceneAndSave()
        {
            var p = TestCommandLoadGame.BuildCompletePayload("FLIGHT", "DefaultCareer");
            Assert.Equal("FLIGHT", Val(p, "scene"));
            Assert.Equal("DefaultCareer", Val(p, "save"));
            Assert.Equal(new[] { "scene", "save" }, p.Select(kv => kv.Key).ToArray());
        }

        [Fact]
        public void CompletePayload_NullSave_EmptyString()
        {
            var p = TestCommandLoadGame.BuildCompletePayload("MAINMENU", null);
            Assert.Equal(string.Empty, Val(p, "save"));
        }

        // ----- F2: two-phase completion decision (StillWaiting / CompleteOk /
        // LoadTimeout / LoadFailedMenu). A failed load must resolve to a terminal
        // ERROR instead of hanging PENDING to the harness run budget. -----

        private const double Budget = 300.0;

        [Fact]
        public void DecideLoadCompletion_FlightWithGame_CompleteOk()
        {
            Assert.Equal(LoadCompletionDecision.CompleteOk,
                TestCommandLoadGame.DecideLoadCompletion(
                    5.0, TestCommandScene.Flight, currentGameNonNull: true, Budget));
        }

        [Fact]
        public void DecideLoadCompletion_FlightNoGameYet_StillWaiting()
        {
            // A FLIGHT scene without a loaded game (transient) is not yet complete.
            Assert.Equal(LoadCompletionDecision.StillWaiting,
                TestCommandLoadGame.DecideLoadCompletion(
                    5.0, TestCommandScene.Flight, currentGameNonNull: false, Budget));
        }

        [Fact]
        public void DecideLoadCompletion_OtherSceneWithinBudget_StillWaiting()
        {
            Assert.Equal(LoadCompletionDecision.StillWaiting,
                TestCommandLoadGame.DecideLoadCompletion(
                    5.0, TestCommandScene.SpaceCenter, currentGameNonNull: true, Budget));
        }

        [Fact]
        public void DecideLoadCompletion_ReturnedToMenu_LoadFailedMenu()
        {
            // The scene settled back at MAINMENU (a failed load, e.g. an NRE in
            // FlightDriver.Start) -> fast terminal failure, even well within budget.
            Assert.Equal(LoadCompletionDecision.LoadFailedMenu,
                TestCommandLoadGame.DecideLoadCompletion(
                    2.0, TestCommandScene.MainMenu, currentGameNonNull: false, Budget));
        }

        [Fact]
        public void DecideLoadCompletion_MenuWithGameObject_StillFailedMenu()
        {
            // StartAndFocusVessel sets HighLogic.CurrentGame before the flight boot,
            // so the game object may be non-null even when the load bounced to the menu.
            // A MAINMENU observation is the failure regardless of the game object.
            Assert.Equal(LoadCompletionDecision.LoadFailedMenu,
                TestCommandLoadGame.DecideLoadCompletion(
                    2.0, TestCommandScene.MainMenu, currentGameNonNull: true, Budget));
        }

        [Theory]
        [InlineData((int)TestCommandScene.MainMenu, (int)TestCommandScene.SpaceCenter)]    // run 2026-12-28_2353: read as a failed load after 0.3 s
        [InlineData((int)TestCommandScene.SpaceCenter, (int)TestCommandScene.SpaceCenter)] // would be answered OK by the scene it leaves
        [InlineData((int)TestCommandScene.Flight, (int)TestCommandScene.Flight)]
        public void DecideLoadCompletion_TheOldSceneStillOpen_SaysNothingAboutTheLoad(
            int openScene, int expectedScene)
        {
            var open = (TestCommandScene)openScene;
            var expected = (TestCommandScene)expectedScene;
            Assert.Equal(LoadCompletionDecision.StillWaiting,
                TestCommandLoadGame.DecideLoadCompletion(0.3, open, true, Budget, expected, sceneChangeSeen: false));
            Assert.Equal(LoadCompletionDecision.LoadTimeout,
                TestCommandLoadGame.DecideLoadCompletion(Budget, open, true, Budget, expected, sceneChangeSeen: false));
            Assert.NotEqual(LoadCompletionDecision.StillWaiting,
                TestCommandLoadGame.DecideLoadCompletion(0.3, open, true, Budget, expected, sceneChangeSeen: true));
        }

        [Fact]
        public void TheAddonTellsTheCompletionWhetherKspLeftTheOldScene()
        {
            string addon = SourceScanText.NormalizeLineEndings(SourceScanText.ReadCode(System.IO.Path.GetFullPath(System.IO.Path.Combine(
                System.AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..",
                "Source", "Parsek", "TestCommands", "ParsekTestCommandAddon.cs"))));
            int cleared = addon.IndexOf("loadSceneChangeSeen = false;\n            if (TryPressStockLoadOfAWaitingSave", System.StringComparison.Ordinal);
            Assert.True(cleared >= 0, "cleared before the first route that requests a scene");
            foreach (string site in new[] { "OnSceneChangeRequested", "OnLevelWasLoaded" })
            {
                int at = addon.IndexOf("void " + site + "(", System.StringComparison.Ordinal);
                Assert.Contains("loadSceneChangeSeen = true;",
                    SourceScanText.BraceMatchedBlock(addon, addon.IndexOf('{', at)));
            }
            Assert.Contains("flightWait, loadSceneChangeSeen)", addon);
        }

        [Fact]
        public void DecideLoadCompletion_MenuTakesPrecedenceOverTimeout()
        {
            // MAINMENU is the more actionable signal, so it is reported even past budget.
            Assert.Equal(LoadCompletionDecision.LoadFailedMenu,
                TestCommandLoadGame.DecideLoadCompletion(
                    Budget + 10.0, TestCommandScene.MainMenu, currentGameNonNull: false, Budget));
        }

        [Fact]
        public void DecideLoadCompletion_BudgetExpiredElsewhere_LoadTimeout()
        {
            // The load never settled at flight or menu and the budget expired -> timeout.
            Assert.Equal(LoadCompletionDecision.LoadTimeout,
                TestCommandLoadGame.DecideLoadCompletion(
                    Budget, TestCommandScene.Loading, currentGameNonNull: false, Budget));
        }

        [Fact]
        public void DecideLoadCompletion_FlightGameNullPastBudget_LoadTimeout()
        {
            // A FLIGHT scene that never got a loaded game, past budget -> timeout, not OK.
            Assert.Equal(LoadCompletionDecision.LoadTimeout,
                TestCommandLoadGame.DecideLoadCompletion(
                    Budget + 1.0, TestCommandScene.Flight, currentGameNonNull: false, Budget));
        }

        // ----- R12: the optional `scene=` boot-route override. The TRACKSTATION route is
        // the only way into that scene at all (nothing in Parsek ever entered it
        // programmatically), and the parse is FAIL-CLOSED because a silently-ignored
        // scene arg is the B10-shaped fail-open: a wrong-scene boot reads GREEN through a
        // batch whose tests all scene-skip. -----

        [Fact]
        public void ParseRequestedScene_Absent_Unspecified()
        {
            Assert.True(TestCommandLoadGame.TryParseRequestedScene(null, out RequestedBootScene scene));
            Assert.Equal(RequestedBootScene.Unspecified, scene);
        }

        [Theory]
        [InlineData("trackstation")]
        [InlineData("spacecenter")]
        public void ParseRequestedScene_AcceptedWireValues(string raw)
        {
            Assert.True(TestCommandLoadGame.TryParseRequestedScene(raw, out RequestedBootScene scene));
            Assert.Equal(raw == "trackstation"
                ? RequestedBootScene.TrackingStation
                : RequestedBootScene.SpaceCenter, scene);
        }

        [Theory]
        [InlineData("")]              // present but empty: a typo, not an omission
        [InlineData(" ")]
        [InlineData("TRACKSTATION")]  // case-sensitive, like RunTests' isolated=
        [InlineData("TrackStation")]
        [InlineData("SpaceCenter")]
        [InlineData("tracking-station")]
        [InlineData("trackingstation")]
        [InlineData("ts")]
        [InlineData("ksc")]
        [InlineData("flight")]        // deliberately NOT accepted (see TryParseRequestedScene)
        [InlineData("mainmenu")]
        [InlineData("editor")]
        public void ParseRequestedScene_RejectsEverythingElse(string raw)
        {
            Assert.False(TestCommandLoadGame.TryParseRequestedScene(raw, out RequestedBootScene scene));
            // The out value stays at the inert default so a caller that ignores the
            // bool cannot silently boot somewhere it did not ask for.
            Assert.Equal(RequestedBootScene.Unspecified, scene);
        }

        // ----- RF-3/A1 `allowLiveRecorder=refly|quickload`: the opt-in that lets a load run on
        // top of a LIVE recorder, so the seam can reproduce an F9 while recording. The parse
        // is the scene= parse verbatim (fail-closed, case-sensitive, absent is the old
        // contract); the PERMISSION half lives in DecideDispatch and is covered in
        // TestCommandDispatchTests. -----

        [Fact]
        public void ParseAllowLiveRecorder_Absent_NotAllowed()
        {
            Assert.True(TestCommandLoadGame.TryParseAllowLiveRecorder(null, out LiveRecorderOptIn optIn));
            Assert.Equal(LiveRecorderOptIn.None, optIn);
        }

        [Fact]
        public void ParseAllowLiveRecorder_AcceptedWireValues()
        {
            Assert.True(TestCommandLoadGame.TryParseAllowLiveRecorder("refly", out LiveRecorderOptIn optIn));
            Assert.Equal(LiveRecorderOptIn.ReFly, optIn);
            Assert.True(TestCommandLoadGame.TryParseAllowLiveRecorder("quickload", out optIn));
            Assert.Equal(LiveRecorderOptIn.Quickload, optIn);
        }

        [Fact]
        public void AdmitsLiveRecorder_EachValueOnlyInTheStateItNames()
        {
            Assert.True(TestCommandLoadGame.AdmitsLiveRecorder(LiveRecorderOptIn.ReFly, true));
            Assert.False(TestCommandLoadGame.AdmitsLiveRecorder(LiveRecorderOptIn.ReFly, false));
            Assert.True(TestCommandLoadGame.AdmitsLiveRecorder(LiveRecorderOptIn.Quickload, false));
            Assert.False(TestCommandLoadGame.AdmitsLiveRecorder(LiveRecorderOptIn.Quickload, true));
            Assert.False(TestCommandLoadGame.AdmitsLiveRecorder(LiveRecorderOptIn.None, true));
            Assert.False(TestCommandLoadGame.AdmitsLiveRecorder(LiveRecorderOptIn.None, false));
        }

        [Theory]
        [InlineData("")]        // present but empty: a typo, not an omission
        [InlineData(" ")]
        [InlineData("ReFly")]   // case-sensitive, like scene=
        [InlineData("REFLY")]
        [InlineData("re-fly")]
        [InlineData("true")]
        [InlineData("1")]
        [InlineData("yes")]
        [InlineData("recording")]
        [InlineData("Quickload")]
        [InlineData("f9")]
        public void ParseAllowLiveRecorder_RejectsEverythingElse(string raw)
        {
            Assert.False(TestCommandLoadGame.TryParseAllowLiveRecorder(raw, out LiveRecorderOptIn optIn));
            // The out value stays at the inert default, so a caller that ignores the bool
            // cannot silently be granted the opt-in it mis-spelled.
            Assert.Equal(LiveRecorderOptIn.None, optIn);
        }

        // ----- playerLoad=true (design-load-restores-the-save.md 4.1): the load is the
        // player's load of a save file, so the applier fires onGameStatePostLoad. The parse is
        // the allowLiveRecorder= parse verbatim (fail-closed, case-sensitive, absent is the
        // fixture load); the dispatcher refuses a bad spelling (TestCommandDispatchTests). -----

        [Fact]
        public void ParsePlayerLoad_Absent_IsTheFixtureLoad()
        {
            Assert.True(TestCommandLoadGame.TryParsePlayerLoad(null, out bool playerLoad));
            Assert.False(playerLoad);
        }

        [Fact]
        public void ParsePlayerLoad_AcceptedWireValue()
        {
            Assert.Equal("playerLoad", TestCommandLoadGame.PlayerLoadKey);
            Assert.Equal("true", TestCommandLoadGame.PlayerLoadTrueValue);
            Assert.True(TestCommandLoadGame.TryParsePlayerLoad("true", out bool playerLoad));
            Assert.True(playerLoad);
        }

        [Theory]
        [InlineData("")]        // present but empty: a typo, not an omission
        [InlineData(" ")]
        [InlineData("True")]    // case-sensitive: a TOML bool reaches the wire as True
        [InlineData("TRUE")]
        [InlineData("true ")]
        [InlineData("false")]   // not a spelling: omit the arg
        [InlineData("1")]
        [InlineData("yes")]
        [InlineData("f9")]
        public void ParsePlayerLoad_RejectsEverythingElse(string raw)
        {
            Assert.False(TestCommandLoadGame.TryParsePlayerLoad(raw, out bool playerLoad));
            // The out value stays at the inert default, so a caller that ignores the bool
            // never fires the event it mis-spelled.
            Assert.False(playerLoad);
        }

        [Fact]
        public void ParseBackupFault_AbsentArmsNothing_FailArms()
        {
            Assert.Equal("backupFault", TestCommandLoadGame.BackupFaultKey);
            Assert.Equal("fail", TestCommandLoadGame.BackupFaultFailValue);
            Assert.True(TestCommandLoadGame.TryParseBackupFault(null, out bool arm));
            Assert.False(arm);
            Assert.True(TestCommandLoadGame.TryParseBackupFault("fail", out arm));
            Assert.True(arm);
        }

        [Theory]
        [InlineData("")]
        [InlineData("Fail")]
        [InlineData("fail ")]
        [InlineData("true")]
        [InlineData("1")]
        public void ParseBackupFault_RejectsEverythingElse(string raw)
        {
            Assert.False(TestCommandLoadGame.TryParseBackupFault(raw, out bool arm));
            Assert.False(arm);
        }

        [Fact]
        public void ParseLoadFault_AbsentArmsNothing_EachColdStorePhaseArms()
        {
            Assert.Equal("loadFault", TestCommandLoadGame.LoadFaultKey);
            Assert.True(TestCommandLoadGame.TryParseLoadFault(null, out string phase));
            Assert.Null(phase);
            foreach (string p in TestCommandLoadGame.LoadFaultPhases)
            {
                Assert.True(TestCommandLoadGame.TryParseLoadFault(p, out phase));
                Assert.Equal(p, phase);
            }
        }

        [Theory]
        [InlineData("")]
        [InlineData("Ledger-load")]
        [InlineData("ledger-load ")]
        [InlineData("ledger-recalculate")]   // a phase, but not a Cold store load
        [InlineData("settings")]
        [InlineData("true")]
        public void ParseLoadFault_RejectsEverythingElse(string raw)
        {
            Assert.False(TestCommandLoadGame.TryParseLoadFault(raw, out string phase));
            Assert.Null(phase);
        }

        // catches: an accepted phase that a Cold load never assigns (the fault would never fire)
        // or that comes after the last store loaded (the hold would never arm).
        [Fact]
        public void LoadFaultPhases_AreColdOnlyPhasesBeforeTheLastStoreLoads()
        {
            var beforeLastStore = new HashSet<string>(
                ParsekScenarioOnLoadStepOrderTests.PhasesBeforeTheLastStoreLoads().Select(row => (string)row[0]));
            string controllers = System.IO.Path.Combine(
                OptimizerTransferCohesionTests.RepoRoot(), "Source", "Parsek", "Controllers");
            string all = SourceScanText.StripCSharpComments(ParsekScenarioSourceFiles.ReadAll(controllers));
            string main = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(System.IO.Path.Combine(controllers, "ParsekScenario.cs")));
            int cold = main.IndexOf("private void OnLoadFlowCold(", System.StringComparison.Ordinal);
            Assert.True(cold >= 0, "OnLoadFlowCold moved out of ParsekScenario.cs");
            int coldEnd = main.IndexOf("\n        }\n", cold, System.StringComparison.Ordinal);
            if (coldEnd < 0)
                coldEnd = main.IndexOf("\n        }\r\n", cold, System.StringComparison.Ordinal);
            Assert.True(coldEnd > cold, "no end found for OnLoadFlowCold");
            foreach (string p in TestCommandLoadGame.LoadFaultPhases)
            {
                Assert.Contains(p, beforeLastStore);
                Assert.Contains(p, ParsekScenarioOnLoadStepOrderTests.PhaseNames);
                string assign = "ctx.Phase = \"" + p + "\";";
                int first = all.IndexOf(assign, System.StringComparison.Ordinal);
                Assert.True(first >= 0, p + ": no assignment in the ParsekScenario files");
                Assert.Equal(-1, all.IndexOf(assign, first + assign.Length, System.StringComparison.Ordinal));
                int at = main.IndexOf(assign, cold, System.StringComparison.Ordinal);
                Assert.True(at > cold && at < coldEnd, p + ": not assigned in OnLoadFlowCold");
            }
        }

        [Fact]
        public void DecideLoadFaultScene_OnlyTheMainMenuArms()
        {
            Assert.Null(TestCommandLoadGame.DecideLoadFaultScene(null, TestCommandScene.Flight));
            Assert.Null(TestCommandLoadGame.DecideLoadFaultScene("ledger-load", TestCommandScene.MainMenu));
            foreach (TestCommandScene scene in System.Enum.GetValues(typeof(TestCommandScene)))
            {
                if (scene == TestCommandScene.MainMenu)
                    continue;
                Assert.Equal(TestCommandLoadGame.LoadFaultNotFromMainMenuReason,
                    TestCommandLoadGame.DecideLoadFaultScene("ledger-load", scene));
            }
        }

        [Fact]
        public void Route_RequestedTrackStation_TakesTrackStation_EvenWithFocusableVessel()
        {
            // The whole point: no property of a save says "boot me to the tracking
            // station", so the route is caller-requested and outranks focusability.
            Assert.Equal(LoadRoute.TrackingStation, TestCommandLoadGame.DecideLoadRoute(
                true, true, true, true, activeVesselIdx: 0, protoVesselCount: 3,
                requestedScene: RequestedBootScene.TrackingStation));
        }

        [Fact]
        public void Route_RequestedTrackStation_TakesTrackStation_OnVesselLessSave()
        {
            Assert.Equal(LoadRoute.TrackingStation, TestCommandLoadGame.DecideLoadRoute(
                true, true, true, true, activeVesselIdx: -1, protoVesselCount: 0,
                requestedScene: RequestedBootScene.TrackingStation));
        }

        [Fact]
        public void Route_RequestedSpaceCenter_ForcesKsc_OverFocusableVessel()
        {
            // Without the request this exact shape is LoadRoute.Focusable.
            Assert.Equal(LoadRoute.Focusable, TestCommandLoadGame.DecideLoadRoute(
                true, true, true, true, activeVesselIdx: 0, protoVesselCount: 3));
            Assert.Equal(LoadRoute.NoVesselSpaceCenter, TestCommandLoadGame.DecideLoadRoute(
                true, true, true, true, activeVesselIdx: 0, protoVesselCount: 3,
                requestedScene: RequestedBootScene.SpaceCenter));
        }

        [Fact]
        public void Route_UnspecifiedScene_IsPreR12BehaviorVerbatim()
        {
            // Passing Unspecified explicitly must equal omitting the parameter, on every
            // shape the pre-R12 cells above cover.
            Assert.Equal(LoadRoute.Focusable, TestCommandLoadGame.DecideLoadRoute(
                true, true, true, true, 0, 3, RequestedBootScene.Unspecified));
            Assert.Equal(LoadRoute.NoVesselSpaceCenter, TestCommandLoadGame.DecideLoadRoute(
                true, true, true, true, -1, 0, RequestedBootScene.Unspecified));
            Assert.Equal(LoadRoute.NoVesselSpaceCenter, TestCommandLoadGame.DecideLoadRoute(
                true, true, true, false, -1, 0, RequestedBootScene.Unspecified));
            Assert.Equal(LoadRoute.Failed, TestCommandLoadGame.DecideLoadRoute(
                true, false, true, true, 0, 1, RequestedBootScene.Unspecified));
        }

        [Theory]
        [InlineData("trackstation")]
        [InlineData("spacecenter")]
        public void Route_InvalidGame_FailsRegardlessOfRequestedScene(string raw)
        {
            // PRECEDENCE: validity outranks the request. A requested scene cannot rescue
            // a save that did not parse, so these must be load-failed, never a boot into
            // TRACKSTATION/SPACECENTER on a null or incompatible game.
            Assert.True(TestCommandLoadGame.TryParseRequestedScene(raw, out RequestedBootScene scene));
            Assert.Equal(LoadRoute.Failed, TestCommandLoadGame.DecideLoadRoute(
                false, false, false, false, 0, 0, scene));                 // null game
            Assert.Equal(LoadRoute.Failed, TestCommandLoadGame.DecideLoadRoute(
                true, false, true, true, 0, 1, scene));                    // incompatible
            Assert.Equal(LoadRoute.Failed, TestCommandLoadGame.DecideLoadRoute(
                true, true, false, false, -1, 0, scene));                  // no flight state
        }

        [Fact]
        public void ExpectedSceneFor_MapsEveryRoute()
        {
            Assert.Equal(TestCommandScene.Flight, TestCommandLoadGame.ExpectedSceneFor(LoadRoute.Focusable));
            Assert.Equal(TestCommandScene.SpaceCenter, TestCommandLoadGame.ExpectedSceneFor(LoadRoute.NoVesselSpaceCenter));
            Assert.Equal(TestCommandScene.TrackingStation, TestCommandLoadGame.ExpectedSceneFor(LoadRoute.TrackingStation));
            // Failed never reaches two-phase; it must still map to something inert
            // rather than throwing inside a completion poll.
            Assert.Equal(TestCommandScene.Flight, TestCommandLoadGame.ExpectedSceneFor(LoadRoute.Failed));
        }

        [Fact]
        public void Completion_TrackStationRoute_CompletesOnlyOnSettledTrackStation()
        {
            Assert.Equal(LoadCompletionDecision.CompleteOk,
                TestCommandLoadGame.DecideLoadCompletion(
                    5.0, TestCommandScene.TrackingStation, currentGameNonNull: true,
                    budgetSeconds: 600.0, expectedScene: TestCommandScene.TrackingStation));
            // Neither of the other two routes' landing scenes completes it. This is the
            // gate that keeps a silently-wrong-scene boot from reading OK.
            Assert.Equal(LoadCompletionDecision.StillWaiting,
                TestCommandLoadGame.DecideLoadCompletion(
                    5.0, TestCommandScene.Flight, true, 600.0, TestCommandScene.TrackingStation));
            Assert.Equal(LoadCompletionDecision.StillWaiting,
                TestCommandLoadGame.DecideLoadCompletion(
                    5.0, TestCommandScene.SpaceCenter, true, 600.0, TestCommandScene.TrackingStation));
        }

        [Fact]
        public void Completion_TrackStationSettle_DoesNotCompleteTheOtherTwoRoutes()
        {
            // The converse: arriving at TRACKSTATION must not satisfy a FLIGHT or KSC
            // route either.
            Assert.Equal(LoadCompletionDecision.StillWaiting,
                TestCommandLoadGame.DecideLoadCompletion(
                    5.0, TestCommandScene.TrackingStation, true, 600.0));
            Assert.Equal(LoadCompletionDecision.StillWaiting,
                TestCommandLoadGame.DecideLoadCompletion(
                    5.0, TestCommandScene.TrackingStation, true, 600.0, TestCommandScene.SpaceCenter));
        }

        [Fact]
        public void Completion_TrackStationRoute_NoGameYet_StillWaiting()
        {
            Assert.Equal(LoadCompletionDecision.StillWaiting,
                TestCommandLoadGame.DecideLoadCompletion(
                    5.0, TestCommandScene.TrackingStation, currentGameNonNull: false,
                    600.0, TestCommandScene.TrackingStation));
        }

        [Fact]
        public void Completion_TrackStationRoute_MenuBounceAndTimeoutKeepMeanings()
        {
            Assert.Equal(LoadCompletionDecision.LoadFailedMenu,
                TestCommandLoadGame.DecideLoadCompletion(
                    5.0, TestCommandScene.MainMenu, false, 600.0, TestCommandScene.TrackingStation));
            Assert.Equal(LoadCompletionDecision.LoadTimeout,
                TestCommandLoadGame.DecideLoadCompletion(
                    600.0, TestCommandScene.SpaceCenter, true, 600.0, TestCommandScene.TrackingStation));
        }
    }
}
