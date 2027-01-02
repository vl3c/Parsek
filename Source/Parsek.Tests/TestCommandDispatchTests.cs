using System;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Pure coverage for the dispatch decision
    /// (<see cref="TestCommandDispatcher.DecideDispatch"/>). This is the safety gate:
    /// a command must never execute in an unsafe scene/state, LoadGame must never
    /// silently discard an in-flight recording, and a leftover CLAIMED must resolve
    /// to Interrupted (crash recovery) rather than re-execute. The matrix walks verb
    /// x state cells and asserts Execute / Defer(reason) / Reject(reason) / Interrupted.
    /// </summary>
    public class TestCommandDispatchTests
    {
        private static ParsedCommand Cmd(string verb)
            => TestCommandParser.ParseLine("id=1 cmd=" + verb, 1);

        /// <summary>Same as <see cref="Cmd"/> with verb args appended verbatim
        /// (<c>key=value</c> tokens, space-separated) so a dispatch cell can drive an
        /// arg the decision reads.</summary>
        private static ParsedCommand CmdArgs(string verb, params string[] argTokens)
            => TestCommandParser.ParseLine(
                "id=1 cmd=" + verb + " " + string.Join(" ", argTokens), 1);

        private static DispatchState Flight() => new DispatchState
        {
            Scene = TestCommandScene.Flight,
            GameLoaded = true,
            SettingsPresent = true,
        };

        private static DispatchState MainMenu() => new DispatchState
        {
            Scene = TestCommandScene.MainMenu,
        };

        // ----- Journal-phase crash recovery -----

        [Fact]
        public void JournalClaimed_Interrupted_EvenForExecutableVerb()
        {
            var st = Flight();
            st.JournalPhase = JournalPhase.Claimed;
            var r = TestCommandDispatcher.DecideDispatch(Cmd("StartRecording"), st);
            Assert.Equal(DispatchDecision.Interrupted, r.Decision);
        }

        // ----- Parse / verb-class rejects -----

        [Fact]
        public void Malformed_Rejects_WithParseError()
        {
            var parsed = TestCommandParser.ParseLine("id=1 cmd=MissionMark garbage", 1);
            var r = TestCommandDispatcher.DecideDispatch(parsed, Flight());
            Assert.Equal(DispatchDecision.Reject, r.Decision);
            Assert.Equal("malformed", r.Reason);
        }

        [Fact]
        public void MissingId_Rejects_MissingId()
        {
            var parsed = TestCommandParser.ParseLine("cmd=MissionMark", 1);
            var r = TestCommandDispatcher.DecideDispatch(parsed, Flight());
            Assert.Equal(DispatchDecision.Reject, r.Decision);
            Assert.Equal("missing-id", r.Reason);
        }

        [Fact]
        public void ReservedVerb_Rejects_NotImplementedV1()
        {
            // FlySlot stays reserved: its mechanism is driveable as InvokeRewind. This
            // cell named SealSlot, then StashSlot, until each was promoted; FlySlot is
            // the last member of that D9 slot family still reserved.
            var r = TestCommandDispatcher.DecideDispatch(Cmd("FlySlot"), Flight());
            Assert.Equal(DispatchDecision.Reject, r.Decision);
            Assert.Equal("not-implemented-v1", r.Reason);
        }

        [Fact]
        public void UnknownVerb_Rejects_UnknownCommand()
        {
            var r = TestCommandDispatcher.DecideDispatch(Cmd("Frobnicate"), Flight());
            Assert.Equal(DispatchDecision.Reject, r.Decision);
            Assert.Equal("unknown-command", r.Reason);
        }

        // ----- Safe-point gate -----

        [Fact]
        public void Transitioning_Defers_NotSafePoint()
        {
            var st = Flight();
            st.Transitioning = true;
            var r = TestCommandDispatcher.DecideDispatch(Cmd("MissionMark"), st);
            Assert.Equal(DispatchDecision.Defer, r.Decision);
            Assert.Equal("not-safe-point", r.Reason);
        }

        [Fact]
        public void LoadingScene_Defers_NotSafePoint()
        {
            var st = new DispatchState { Scene = TestCommandScene.Loading };
            var r = TestCommandDispatcher.DecideDispatch(Cmd("MissionMark"), st);
            Assert.Equal(DispatchDecision.Defer, r.Decision);
            Assert.Equal("not-safe-point", r.Reason);
        }

        [Fact]
        public void SettleCounter_Defers_NotSafePoint()
        {
            var st = Flight();
            st.SettleCounter = 2;
            var r = TestCommandDispatcher.DecideDispatch(Cmd("MissionMark"), st);
            Assert.Equal(DispatchDecision.Defer, r.Decision);
            Assert.Equal("not-safe-point", r.Reason);
        }

        [Fact]
        public void BatchRunning_Defers_BatchRunning()
        {
            var st = Flight();
            st.BatchRunning = true;
            var r = TestCommandDispatcher.DecideDispatch(Cmd("RunTests"), st);
            Assert.Equal(DispatchDecision.Defer, r.Decision);
            Assert.Equal("batch-running", r.Reason);
        }

        // ----- Per-verb scene precondition -----

        [Theory]
        [InlineData("StartRecording")]
        [InlineData("StopRecording")]
        [InlineData("DiscardTree")]
        public void FlightVerb_OutsideFlight_Defers_NotInFlight(string verb)
        {
            var r = TestCommandDispatcher.DecideDispatch(Cmd(verb), MainMenu());
            Assert.Equal(DispatchDecision.Defer, r.Decision);
            Assert.Equal("not-in-flight", r.Reason);
        }

        [Theory]
        [InlineData("StartRecording")]
        [InlineData("StopRecording")]
        [InlineData("DiscardTree")]
        public void FlightVerb_InFlight_Executes(string verb)
        {
            var r = TestCommandDispatcher.DecideDispatch(Cmd(verb), Flight());
            Assert.Equal(DispatchDecision.Execute, r.Decision);
        }

        [Theory]
        [InlineData("MainMenu")]
        [InlineData("SpaceCenter")]
        [InlineData("TrackingStation")]
        [InlineData("Editor")]
        [InlineData("Other")]
        public void CommitTree_SettledOutsideFlight_Rejects_NotInFlight(string sceneName)
        {
            // The post-recovery shape (L3 / L5 / L6): the head reaches a settled
            // SPACECENTER with no tree to commit. It used to DEFER until a 60 s TIMEOUT.
            var scene = (TestCommandScene)System.Enum.Parse(typeof(TestCommandScene), sceneName);
            var st = new DispatchState { Scene = scene, GameLoaded = true, SettingsPresent = true };
            var r = TestCommandDispatcher.DecideDispatch(Cmd("CommitTree"), st);
            Assert.Equal(DispatchDecision.Reject, r.Decision);
            Assert.Equal("not-in-flight", r.Reason);
            Assert.Equal(TestCommandDispatcher.NotInFlightReason, r.Reason);
        }

        [Fact]
        public void CommitTree_PendingTransition_StillDefers_NotSafePoint()
        {
            // A scene load in progress (into FLIGHT or anywhere) is the safe-point gate's
            // job and still defers: the fast reject applies only to a SETTLED wrong scene.
            var transitioning = new DispatchState
            {
                Scene = TestCommandScene.SpaceCenter, GameLoaded = true, SettingsPresent = true,
                Transitioning = true,
            };
            var r = TestCommandDispatcher.DecideDispatch(Cmd("CommitTree"), transitioning);
            Assert.Equal(DispatchDecision.Defer, r.Decision);
            Assert.Equal("not-safe-point", r.Reason);

            var settling = new DispatchState
            {
                Scene = TestCommandScene.Flight, GameLoaded = true, SettingsPresent = true,
                SettleCounter = 1,
            };
            r = TestCommandDispatcher.DecideDispatch(Cmd("CommitTree"), settling);
            Assert.Equal(DispatchDecision.Defer, r.Decision);
            Assert.Equal("not-safe-point", r.Reason);

            var loading = new DispatchState { Scene = TestCommandScene.Loading };
            r = TestCommandDispatcher.DecideDispatch(Cmd("CommitTree"), loading);
            Assert.Equal(DispatchDecision.Defer, r.Decision);
            Assert.Equal("not-safe-point", r.Reason);
        }

        [Fact]
        public void CommitTree_OutsideFlight_BatchRunning_StillDefers_BatchRunning()
        {
            // The batch gate sits above the scene check, so a batch still holds the head.
            var st = new DispatchState
            {
                Scene = TestCommandScene.SpaceCenter, GameLoaded = true, SettingsPresent = true,
                BatchRunning = true,
            };
            var r = TestCommandDispatcher.DecideDispatch(Cmd("CommitTree"), st);
            Assert.Equal(DispatchDecision.Defer, r.Decision);
            Assert.Equal("batch-running", r.Reason);
        }

        [Fact]
        public void RejectOutsideFlight_IsExactlyCommitTree()
        {
            // Every other FLIGHT verb keeps its bounded defer; widening the set is a
            // deliberate decision that must red this cell.
            int rejecting = 0;
            foreach (var kv in TestCommandDispatcher.PreconditionTable)
            {
                if (!TestCommandDispatcher.RejectsOutsideFlight(kv.Key)) continue;
                rejecting++;
                Assert.Equal("CommitTree", kv.Key);
                Assert.Equal(VerbSceneRequirement.RequiresFlight, kv.Value);
            }
            Assert.Equal(1, rejecting);
            Assert.False(TestCommandDispatcher.RejectsOutsideFlight(null));
            Assert.False(TestCommandDispatcher.RejectsOutsideFlight("committree"));
        }

        [Fact]
        public void CommitTree_InFlight_NoTree_StillExecutes_HandlerEmitsError()
        {
            // Dispatch only gates scene; the no-active-tree ERROR is the handler's
            // job (C1), so CommitTree in FLIGHT executes even without a tree.
            var st = Flight();
            st.HasTree = false;
            var r = TestCommandDispatcher.DecideDispatch(Cmd("CommitTree"), st);
            Assert.Equal(DispatchDecision.Execute, r.Decision);
        }

        [Fact]
        public void SetSetting_NoGame_Defers_GameNotLoaded()
        {
            var st = MainMenu(); // SettingsPresent = false
            var r = TestCommandDispatcher.DecideDispatch(Cmd("SetSetting"), st);
            Assert.Equal(DispatchDecision.Defer, r.Decision);
            Assert.Equal("game-not-loaded", r.Reason);
        }

        [Fact]
        public void SetSetting_GameLoaded_AnyScene_Executes()
        {
            var st = new DispatchState { Scene = TestCommandScene.SpaceCenter, GameLoaded = true, SettingsPresent = true };
            var r = TestCommandDispatcher.DecideDispatch(Cmd("SetSetting"), st);
            Assert.Equal(DispatchDecision.Execute, r.Decision);
        }

        [Theory]
        [InlineData("RecordingState")]
        [InlineData("MissionMark")]
        [InlineData("FlushAndQuit")]
        public void AnySceneVerb_ExecutesEvenAtTrackingStation(string verb)
        {
            var st = new DispatchState { Scene = TestCommandScene.TrackingStation };
            var r = TestCommandDispatcher.DecideDispatch(Cmd(verb), st);
            Assert.Equal(DispatchDecision.Execute, r.Decision);
        }

        [Fact]
        public void RunTests_NoBatch_Executes()
        {
            var r = TestCommandDispatcher.DecideDispatch(Cmd("RunTests"), Flight());
            Assert.Equal(DispatchDecision.Execute, r.Decision);
        }

        // ----- LoadGame boot channel + guards -----

        [Fact]
        public void LoadGame_AtMainMenu_NoRecorder_Executes()
        {
            var r = TestCommandDispatcher.DecideDispatch(Cmd("LoadGame"), MainMenu());
            Assert.Equal(DispatchDecision.Execute, r.Decision);
        }

        [Fact]
        public void LoadGame_LiveRecorder_Rejects_RecordingActive()
        {
            var st = Flight();
            st.Recording = true;
            var r = TestCommandDispatcher.DecideDispatch(Cmd("LoadGame"), st);
            Assert.Equal(DispatchDecision.Reject, r.Decision);
            Assert.Equal("recording-active", r.Reason);
        }

        // ----- RF-3/A1: LoadGame allowLiveRecorder=refly -----
        //
        // The opt-in is a CONJUNCTION (arg present AND marker live) and the cells below
        // are one leg each. Mutating the guard to `state.Recording && !allowArg` (dropping
        // the marker term) reds NoMarker; mutating it to
        // `state.Recording && !state.ActiveReFlyMarker` (dropping the arg term) reds
        // MarkerWithoutArg; deleting the parse call reds the invalid-value cells.

        [Fact]
        public void LoadGame_LiveRecorder_AllowReFlyArg_WithMarker_Executes()
        {
            var st = Flight();
            st.Recording = true;
            st.ActiveReFlyMarker = true;
            var r = TestCommandDispatcher.DecideDispatch(
                CmdArgs("LoadGame", "allowLiveRecorder=refly"), st);
            Assert.Equal(DispatchDecision.Execute, r.Decision);
        }

        [Fact]
        public void LoadGame_LiveRecorder_AllowReFlyArg_NoMarker_StillRejects_RecordingActive()
        {
            var st = Flight();
            st.Recording = true;
            st.ActiveReFlyMarker = false;
            var r = TestCommandDispatcher.DecideDispatch(
                CmdArgs("LoadGame", "allowLiveRecorder=refly"), st);
            Assert.Equal(DispatchDecision.Reject, r.Decision);
            Assert.Equal("recording-active", r.Reason);
        }

        [Fact]
        public void LoadGame_LiveRecorder_MarkerWithoutArg_StillRejects_RecordingActive()
        {
            var st = Flight();
            st.Recording = true;
            st.ActiveReFlyMarker = true;
            var r = TestCommandDispatcher.DecideDispatch(Cmd("LoadGame"), st);
            Assert.Equal(DispatchDecision.Reject, r.Decision);
            Assert.Equal("recording-active", r.Reason);
        }

        [Theory]
        [InlineData("allowLiveRecorder=ReFly")]
        [InlineData("allowLiveRecorder=true")]
        [InlineData("allowLiveRecorder=")]
        public void LoadGame_AllowLiveRecorder_BadValue_Rejects_ArgInvalid(string argToken)
        {
            var st = Flight();
            st.Recording = true;
            st.ActiveReFlyMarker = true;
            var r = TestCommandDispatcher.DecideDispatch(CmdArgs("LoadGame", argToken), st);
            Assert.Equal(DispatchDecision.Reject, r.Decision);
            Assert.Equal(TestCommandLoadGame.AllowLiveRecorderArgInvalidReason, r.Reason);
        }

        [Fact]
        public void LoadGame_AllowLiveRecorder_BadValue_RejectsEvenWithNoRecorder()
        {
            // A typo rejects even in a state where the opt-in was never needed, so a spec
            // that mis-spells the value learns it on the first step rather than on the one
            // where a recorder happens to be live. NOTE what this does NOT pin: moving the
            // parse after the recorder term leaves this cell green (with Recording=false the
            // recorder term is skipped and the relocated parse still rejects). The ORDER is
            // pinned by the three BadValue_Rejects_ArgInvalid rows, which run with a live
            // recorder and a live marker.
            var r = TestCommandDispatcher.DecideDispatch(
                CmdArgs("LoadGame", "allowLiveRecorder=yes"), MainMenu());
            Assert.Equal(DispatchDecision.Reject, r.Decision);
            Assert.Equal(TestCommandLoadGame.AllowLiveRecorderArgInvalidReason, r.Reason);
        }

        // ----- LoadGame playerLoad=true (design-load-restores-the-save.md 4.1) -----
        //
        // Parsed before the state terms: a bad spelling refuses with its own reason even
        // with a live recorder (so a typo is never masked by recording-active), and the
        // valid value relaxes no guard. Deleting the parse call reds the BadValue rows;
        // moving it after the recorder term reds the live-recorder row.

        [Fact]
        public void LoadGame_PlayerLoadTrue_NoRecorder_Executes()
        {
            var r = TestCommandDispatcher.DecideDispatch(
                CmdArgs("LoadGame", "playerLoad=true"), Flight());
            Assert.Equal(DispatchDecision.Execute, r.Decision);
        }

        [Fact]
        public void LoadGame_PlayerLoadTrue_DoesNotRelaxRecordingActive()
        {
            var st = Flight();
            st.Recording = true;
            var r = TestCommandDispatcher.DecideDispatch(
                CmdArgs("LoadGame", "playerLoad=true"), st);
            Assert.Equal(DispatchDecision.Reject, r.Decision);
            Assert.Equal("recording-active", r.Reason);
        }

        [Fact]
        public void LoadGame_PlayerLoadTrue_WithAllowLiveRecorderAndMarker_Executes()
        {
            var st = Flight();
            st.Recording = true;
            st.ActiveReFlyMarker = true;
            var r = TestCommandDispatcher.DecideDispatch(
                CmdArgs("LoadGame", "allowLiveRecorder=refly", "playerLoad=true"), st);
            Assert.Equal(DispatchDecision.Execute, r.Decision);
        }

        [Fact]
        public void LoadGame_PlayerLoadTrue_DoesNotRelaxLoadInFlight()
        {
            var st = Flight();
            st.LoadInFlight = true;
            var r = TestCommandDispatcher.DecideDispatch(
                CmdArgs("LoadGame", "playerLoad=true"), st);
            Assert.Equal(DispatchDecision.Reject, r.Decision);
            Assert.Equal("load-in-flight", r.Reason);
        }

        [Fact]
        public void LoadGame_BackupFaultFail_NoRecorder_Executes()
        {
            var r = TestCommandDispatcher.DecideDispatch(
                CmdArgs("LoadGame", "backupFault=fail"), Flight());
            Assert.Equal(DispatchDecision.Execute, r.Decision);
        }

        // catches: a load fault armed on a load that is not Cold (it would never fire, and the
        // lane would read a missing hold as a product defect), or a misspelled phase sent and
        // silently ignored.
        [Fact]
        public void LoadGame_LoadFault_FromTheMainMenu_Executes()
        {
            var r = TestCommandDispatcher.DecideDispatch(
                CmdArgs("LoadGame", "loadFault=ledger-load"), MainMenu());
            Assert.Equal(DispatchDecision.Execute, r.Decision);
        }

        [Fact]
        public void LoadGame_LoadFault_OutsideTheMainMenu_Rejects_NotFromMainMenu()
        {
            var r = TestCommandDispatcher.DecideDispatch(
                CmdArgs("LoadGame", "loadFault=ledger-load"), Flight());
            Assert.Equal(DispatchDecision.Reject, r.Decision);
            Assert.Equal(TestCommandLoadGame.LoadFaultNotFromMainMenuReason, r.Reason);
        }

        [Theory]
        [InlineData("loadFault=Ledger-load")]
        [InlineData("loadFault=ledger-recalculate")]
        [InlineData("loadFault=")]
        public void LoadGame_LoadFault_BadValue_Rejects_ArgInvalid(string argToken)
        {
            var r = TestCommandDispatcher.DecideDispatch(CmdArgs("LoadGame", argToken), MainMenu());
            Assert.Equal(DispatchDecision.Reject, r.Decision);
            Assert.Equal(TestCommandLoadGame.LoadFaultArgInvalidReason, r.Reason);
        }

        [Theory]
        [InlineData("backupFault=Fail")]
        [InlineData("backupFault=true")]
        [InlineData("backupFault=")]
        public void LoadGame_BackupFault_BadValue_Rejects_ArgInvalid_EvenWithLiveRecorder(string argToken)
        {
            var st = Flight();
            st.Recording = true;
            var r = TestCommandDispatcher.DecideDispatch(CmdArgs("LoadGame", argToken), st);
            Assert.Equal(DispatchDecision.Reject, r.Decision);
            Assert.Equal(TestCommandLoadGame.BackupFaultArgInvalidReason, r.Reason);
        }

        [Theory]
        [InlineData("playerLoad=True")]
        [InlineData("playerLoad=false")]
        [InlineData("playerLoad=")]
        [InlineData("playerLoad=1")]
        public void LoadGame_PlayerLoad_BadValue_Rejects_ArgInvalid_EvenWithLiveRecorder(string argToken)
        {
            var st = Flight();
            st.Recording = true;
            var r = TestCommandDispatcher.DecideDispatch(CmdArgs("LoadGame", argToken), st);
            Assert.Equal(DispatchDecision.Reject, r.Decision);
            Assert.Equal(TestCommandLoadGame.PlayerLoadArgInvalidReason, r.Reason);
        }

        [Theory]
        [InlineData("unscoredConfirm=Continue")]
        [InlineData("unscoredConfirm=yes")]
        [InlineData("unscoredConfirm=")]
        public void LoadGame_UnscoredConfirm_BadValue_Rejects_ArgInvalid(string argToken)
        {
            var r = TestCommandDispatcher.DecideDispatch(CmdArgs("LoadGame", argToken), MainMenu());
            Assert.Equal(DispatchDecision.Reject, r.Decision);
            Assert.Equal(TestCommandLoadGame.UnscoredConfirmArgInvalidReason, r.Reason);
        }

        // ----- S4.4: RecordingState awaitRecorderLive=refly -----
        //
        // A named-condition wait: defer until a recorder AND a re-fly marker are live.
        // Dropping the marker term reds RecorderWithoutMarker; dropping the recorder term
        // reds MarkerWithoutRecorder; deleting the parse reds the bad-value rows; making
        // the wait unconditional reds PlainRead_NeverDefers.

        [Fact]
        public void RecordingState_PlainRead_NeverDefers()
        {
            var r = TestCommandDispatcher.DecideDispatch(Cmd("RecordingState"), Flight());
            Assert.Equal(DispatchDecision.Execute, r.Decision);
        }

        [Fact]
        public void RecordingState_AwaitReFly_NothingLive_Defers()
        {
            var r = TestCommandDispatcher.DecideDispatch(
                CmdArgs("RecordingState", "awaitRecorderLive=refly"), Flight());
            Assert.Equal(DispatchDecision.Defer, r.Decision);
            Assert.Equal(TestCommandRecordingState.ReFlyRecorderNotLiveDeferReason, r.Reason);
        }

        [Fact]
        public void RecordingState_AwaitReFly_MarkerWithoutRecorder_Defers()
        {
            var st = Flight();
            st.ActiveReFlyMarker = true;
            var r = TestCommandDispatcher.DecideDispatch(
                CmdArgs("RecordingState", "awaitRecorderLive=refly"), st);
            Assert.Equal(DispatchDecision.Defer, r.Decision);
            Assert.Equal(TestCommandRecordingState.ReFlyRecorderNotLiveDeferReason, r.Reason);
        }

        [Fact]
        public void RecordingState_AwaitReFly_RecorderWithoutMarker_Defers()
        {
            var st = Flight();
            st.Recording = true;
            var r = TestCommandDispatcher.DecideDispatch(
                CmdArgs("RecordingState", "awaitRecorderLive=refly"), st);
            Assert.Equal(DispatchDecision.Defer, r.Decision);
            Assert.Equal(TestCommandRecordingState.ReFlyRecorderNotLiveDeferReason, r.Reason);
        }

        [Fact]
        public void RecordingState_AwaitReFly_RecorderAndMarkerLive_Executes()
        {
            var st = Flight();
            st.Recording = true;
            st.ActiveReFlyMarker = true;
            var r = TestCommandDispatcher.DecideDispatch(
                CmdArgs("RecordingState", "awaitRecorderLive=refly"), st);
            Assert.Equal(DispatchDecision.Execute, r.Decision);
        }

        [Fact]
        public void RecordingState_AwaitReFly_SatisfiedWait_LeavesTheBareLoadGameRefused()
        {
            // The S4.4 sequence: the state that ends the wait is exactly a state in which
            // a bare LoadGame refuses recording-active and the opt-in LoadGame executes.
            var st = Flight();
            st.Recording = true;
            st.ActiveReFlyMarker = true;
            Assert.Equal(DispatchDecision.Execute, TestCommandDispatcher.DecideDispatch(
                CmdArgs("RecordingState", "awaitRecorderLive=refly"), st).Decision);
            var bare = TestCommandDispatcher.DecideDispatch(Cmd("LoadGame"), st);
            Assert.Equal(DispatchDecision.Reject, bare.Decision);
            Assert.Equal("recording-active", bare.Reason);
            Assert.Equal(DispatchDecision.Execute, TestCommandDispatcher.DecideDispatch(
                CmdArgs("LoadGame", "allowLiveRecorder=refly"), st).Decision);
        }

        [Theory]
        [InlineData("awaitRecorderLive=true")]
        [InlineData("awaitRecorderLive=ReFly")]
        [InlineData("awaitRecorderLive=")]
        public void RecordingState_AwaitRecorderLive_BadValue_Rejects_ArgInvalid(string argToken)
        {
            // Evaluated before the state terms: rejects even with the condition satisfied.
            var st = Flight();
            st.Recording = true;
            st.ActiveReFlyMarker = true;
            var r = TestCommandDispatcher.DecideDispatch(CmdArgs("RecordingState", argToken), st);
            Assert.Equal(DispatchDecision.Reject, r.Decision);
            Assert.Equal(TestCommandRecordingState.AwaitRecorderLiveArgInvalidReason, r.Reason);
        }

        [Fact]
        public void RecordingState_AwaitReFly_OutsideFlight_Defers_NotRejects()
        {
            // AnyScene verb: the scene gate passes everywhere, and with no recorder the
            // armed wait defers rather than refusing, so the budget is the only bound.
            var st = new DispatchState { Scene = TestCommandScene.SpaceCenter, SettingsPresent = true };
            var r = TestCommandDispatcher.DecideDispatch(
                CmdArgs("RecordingState", "awaitRecorderLive=refly"), st);
            Assert.Equal(DispatchDecision.Defer, r.Decision);
            Assert.Equal(TestCommandRecordingState.ReFlyRecorderNotLiveDeferReason, r.Reason);
        }

        // ----- LoadGame allowLiveRecorder=quickload: the player's own F9 while a recording runs -----
        //
        // Each value names the state it excuses: `quickload` an ordinary recording and only on a
        // player load, `refly` a live re-fly. Neither stands in for the other.

        [Fact]
        public void LoadGame_LiveRecorder_QuickloadOptIn_PlayerLoad_Executes()
        {
            var st = Flight();
            st.Recording = true;
            var r = TestCommandDispatcher.DecideDispatch(
                CmdArgs("LoadGame", "allowLiveRecorder=quickload", "playerLoad=true"), st);
            Assert.Equal(DispatchDecision.Execute, r.Decision);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void LoadGame_QuickloadOptIn_WithoutPlayerLoad_RejectsInAnyState(bool recording)
        {
            var st = Flight();
            st.Recording = recording;
            var r = TestCommandDispatcher.DecideDispatch(
                CmdArgs("LoadGame", "allowLiveRecorder=quickload"), st);
            Assert.Equal(DispatchDecision.Reject, r.Decision);
            Assert.Equal("allow-live-recorder-needs-player-load", r.Reason);
        }

        [Fact]
        public void LoadGame_QuickloadOptIn_LiveReFly_StillRejects_RecordingActive()
        {
            var st = Flight();
            st.Recording = true;
            st.ActiveReFlyMarker = true;
            var r = TestCommandDispatcher.DecideDispatch(
                CmdArgs("LoadGame", "allowLiveRecorder=quickload", "playerLoad=true"), st);
            Assert.Equal(DispatchDecision.Reject, r.Decision);
            Assert.Equal("recording-active", r.Reason);
        }

        [Fact]
        public void LoadGame_QuickloadOptIn_DoesNotRelaxLoadInFlight()
        {
            var st = Flight();
            st.Recording = true;
            st.LoadInFlight = true;
            var r = TestCommandDispatcher.DecideDispatch(
                CmdArgs("LoadGame", "allowLiveRecorder=quickload", "playerLoad=true"), st);
            Assert.Equal(DispatchDecision.Reject, r.Decision);
            Assert.Equal("load-in-flight", r.Reason);
        }

        [Fact]
        public void AllowLiveRecorder_OnlyRelaxesLoadGame_NotInvokeRewind()
        {
            // The opt-in is scoped to ONE verb. InvokeRewind carries the identical
            // recording-active token and must not inherit the relaxation.
            var st = Flight();
            st.Recording = true;
            st.ActiveReFlyMarker = true;
            var r = TestCommandDispatcher.DecideDispatch(
                CmdArgs("InvokeRewind", "allowLiveRecorder=refly"), st);
            Assert.Equal(DispatchDecision.Reject, r.Decision);
            Assert.Equal("recording-active", r.Reason);
        }

        [Theory]
        [InlineData("liveFlight=save", false, false, null)]
        [InlineData("liveFlight=yes", false, false, "live-flight-arg-invalid")]
        [InlineData("liveFlight=save", true, false, "load-in-flight")]
        [InlineData("liveFlight=save", false, true, "merge-journal-in-flight")]
        public void InvokeRewind_LiveFlightSave_LiftsRecordingActiveOnly(
            string arg, bool loading, bool journal, string refusal)
        {
            var st = Flight();
            st.Recording = true;
            st.LoadInFlight = loading;
            st.MergeJournalInFlight = journal;
            var r = TestCommandDispatcher.DecideDispatch(CmdArgs("InvokeRewind", arg), st);
            Assert.Equal(refusal != null, r.Decision == DispatchDecision.Reject);
            Assert.Equal(refusal, r.Reason);
        }

        [Fact]
        public void LoadGame_AllowLiveRecorder_DoesNotRelaxLoadInFlight()
        {
            var st = Flight();
            st.Recording = true;
            st.ActiveReFlyMarker = true;
            st.LoadInFlight = true;
            var r = TestCommandDispatcher.DecideDispatch(
                CmdArgs("LoadGame", "allowLiveRecorder=refly"), st);
            Assert.Equal(DispatchDecision.Reject, r.Decision);
            Assert.Equal("load-in-flight", r.Reason);
        }

        [Fact]
        public void LoadGame_LoadInFlight_Rejects_LoadInFlight()
        {
            var st = MainMenu();
            st.LoadInFlight = true;
            var r = TestCommandDispatcher.DecideDispatch(Cmd("LoadGame"), st);
            Assert.Equal(DispatchDecision.Reject, r.Decision);
            Assert.Equal("load-in-flight", r.Reason);
        }

        // ----- ExitToSpaceCenter (R12) dispatch gates -----

        [Fact]
        public void ExitToSpaceCenter_InFlight_Executes()
        {
            var r = TestCommandDispatcher.DecideDispatch(Cmd("ExitToSpaceCenter"), Flight());
            Assert.Equal(DispatchDecision.Execute, r.Decision);
        }

        [Fact]
        public void ExitToSpaceCenter_OutsideFlight_Defers_NotInFlight()
        {
            // A DEFER, not a REJECT: the overwhelmingly common wrong-scene case is a scene
            // still settling in from the previous step, and the budget still bounds a spec
            // that genuinely never reaches FLIGHT.
            var r = TestCommandDispatcher.DecideDispatch(Cmd("ExitToSpaceCenter"), MainMenu());
            Assert.Equal(DispatchDecision.Defer, r.Decision);
            Assert.Equal("not-in-flight", r.Reason);
        }

        [Fact]
        public void ExitToSpaceCenter_LiveRecorder_StillExecutes()
        {
            // DELIBERATE ASYMMETRY WITH LoadGame: exiting WITH a live recorder is the whole
            // point of this verb - the exit is what finalizes the tree and reaches the
            // pending-tree auto-commit. A recording-active reject would refuse the only
            // case the verb exists for.
            var st = Flight();
            st.Recording = true;
            st.HasTree = true;
            var r = TestCommandDispatcher.DecideDispatch(Cmd("ExitToSpaceCenter"), st);
            Assert.Equal(DispatchDecision.Execute, r.Decision);
        }

        [Fact]
        public void ExitToSpaceCenter_LoadInFlight_Rejects_LoadInFlight()
        {
            var st = Flight();
            st.LoadInFlight = true;
            var r = TestCommandDispatcher.DecideDispatch(Cmd("ExitToSpaceCenter"), st);
            Assert.Equal(DispatchDecision.Reject, r.Decision);
            Assert.Equal("load-in-flight", r.Reason);
        }

        [Fact]
        public void ExitToSpaceCenter_MergeJournalInFlight_Rejects_MergeJournalInFlight()
        {
            // Mirrors InvokeRewind: a driven transition must not race the
            // MergeJournalOrchestrator crash-recovery finisher.
            var st = Flight();
            st.MergeJournalInFlight = true;
            var r = TestCommandDispatcher.DecideDispatch(Cmd("ExitToSpaceCenter"), st);
            Assert.Equal(DispatchDecision.Reject, r.Decision);
            Assert.Equal("merge-journal-in-flight", r.Reason);
        }

        [Fact]
        public void ExitToSpaceCenter_LoadInFlight_TakesPrecedenceOverMergeJournal()
        {
            var st = Flight();
            st.LoadInFlight = true;
            st.MergeJournalInFlight = true;
            var r = TestCommandDispatcher.DecideDispatch(Cmd("ExitToSpaceCenter"), st);
            Assert.Equal(DispatchDecision.Reject, r.Decision);
            Assert.Equal("load-in-flight", r.Reason);
        }

        // ----- SimulateStockSwitchClick (R12) dispatch gates -----

        [Fact]
        public void SimulateStockSwitchClick_NoLongerReserved_Executes()
        {
            // The promotion itself: before R12 this verb returned REJECTED
            // not-implemented-v1 from step 2 of DecideDispatch, never reaching the scene
            // gate at all.
            var r = TestCommandDispatcher.DecideDispatch(Cmd("SimulateStockSwitchClick"), Flight());
            Assert.Equal(DispatchDecision.Execute, r.Decision);
        }

        [Fact]
        public void SimulateStockSwitchClick_OutsideFlight_Defers_NotInFlight()
        {
            // The map-view "Switch To" item only exists in FLIGHT (the map is a FLIGHT
            // overlay). A DEFER for the same reason ExitToSpaceCenter defers: the common
            // wrong-scene case is a scene still settling in from the previous step.
            var r = TestCommandDispatcher.DecideDispatch(Cmd("SimulateStockSwitchClick"), MainMenu());
            Assert.Equal(DispatchDecision.Defer, r.Decision);
            Assert.Equal("not-in-flight", r.Reason);
        }

        [Fact]
        public void SimulateStockSwitchClick_LiveRecorder_StillExecutes()
        {
            // A live recorder is the PRECONDITION for the switch-segment cases this verb
            // exists to exercise, not a hazard: no recording means no tree to continue and
            // nothing for the consume site to attach a segment to. Rejecting on Recording
            // (as LoadGame does) would refuse the verb's whole reason to exist.
            var st = Flight();
            st.Recording = true;
            st.HasTree = true;
            var r = TestCommandDispatcher.DecideDispatch(Cmd("SimulateStockSwitchClick"), st);
            Assert.Equal(DispatchDecision.Execute, r.Decision);
        }

        [Fact]
        public void SimulateStockSwitchClick_LoadInFlight_Rejects_LoadInFlight()
        {
            var st = Flight();
            st.LoadInFlight = true;
            var r = TestCommandDispatcher.DecideDispatch(Cmd("SimulateStockSwitchClick"), st);
            Assert.Equal(DispatchDecision.Reject, r.Decision);
            Assert.Equal("load-in-flight", r.Reason);
        }

        [Fact]
        public void SimulateStockSwitchClick_MergeJournalInFlight_Rejects_MergeJournalInFlight()
        {
            var st = Flight();
            st.MergeJournalInFlight = true;
            var r = TestCommandDispatcher.DecideDispatch(Cmd("SimulateStockSwitchClick"), st);
            Assert.Equal(DispatchDecision.Reject, r.Decision);
            Assert.Equal("merge-journal-in-flight", r.Reason);
        }

        [Fact]
        public void SimulateStockSwitchClick_LoadInFlight_TakesPrecedenceOverMergeJournal()
        {
            var st = Flight();
            st.LoadInFlight = true;
            st.MergeJournalInFlight = true;
            var r = TestCommandDispatcher.DecideDispatch(Cmd("SimulateStockSwitchClick"), st);
            Assert.Equal(DispatchDecision.Reject, r.Decision);
            Assert.Equal("load-in-flight", r.Reason);
        }

        [Fact]
        public void SimulateStockSwitchClick_BudgetIsSizedForTheFlySites()
        {
            // One budget per verb. site=ts / site=ksc wait for a FLIGHT load from the save
            // stock's Fly just wrote (the LoadGame class); the map site is single-phase and
            // the budget only bounds its not-in-flight DEFER.
            Assert.Equal(300.0, DeferralBudget.SimulateStockSwitchClickSeconds);
            Assert.Equal(DeferralBudget.SimulateStockSwitchClickSeconds,
                DeferralBudget.BudgetSeconds("SimulateStockSwitchClick"));
            Assert.Equal(DeferralBudget.LoadGameSeconds,
                DeferralBudget.BudgetSeconds("SimulateStockSwitchClick"));
        }

        [Theory]
        // site absent / map: FLIGHT only, the pre-fly-site token.
        [InlineData(null, "SpaceCenter", "not-in-flight")]
        [InlineData(null, "TrackingStation", "not-in-flight")]
        [InlineData("map", "Editor", "not-in-flight")]
        // site=ts: the Tracking Station only.
        [InlineData("ts", "Flight", "not-in-trackstation")]
        [InlineData("ts", "SpaceCenter", "not-in-trackstation")]
        [InlineData("ts", "MainMenu", "not-in-trackstation")]
        // site=ksc: the Space Center only.
        [InlineData("ksc", "Flight", "not-at-space-center")]
        [InlineData("ksc", "TrackingStation", "not-at-space-center")]
        public void SimulateStockSwitchClick_WrongSceneForSite_Defers(
            string site, string sceneName, string expectedReason)
        {
            var scene = (TestCommandScene)Enum.Parse(typeof(TestCommandScene), sceneName);
            var st = new DispatchState { Scene = scene, GameLoaded = true, SettingsPresent = true };
            var cmd = site == null
                ? Cmd("SimulateStockSwitchClick")
                : CmdArgs("SimulateStockSwitchClick", "site=" + site, "pid=5");
            var r = TestCommandDispatcher.DecideDispatch(cmd, st);
            Assert.Equal(DispatchDecision.Defer, r.Decision);
            Assert.Equal(expectedReason, r.Reason);
        }

        [Theory]
        [InlineData("map", "Flight")]
        [InlineData("ts", "TrackingStation")]
        [InlineData("ksc", "SpaceCenter")]
        public void SimulateStockSwitchClick_SiteInItsScene_Executes(string site, string sceneName)
        {
            var scene = (TestCommandScene)Enum.Parse(typeof(TestCommandScene), sceneName);
            var st = new DispatchState { Scene = scene, GameLoaded = true, SettingsPresent = true };
            var r = TestCommandDispatcher.DecideDispatch(
                CmdArgs("SimulateStockSwitchClick", "site=" + site, "pid=5"), st);
            Assert.Equal(DispatchDecision.Execute, r.Decision);
        }

        [Fact]
        public void SimulateStockSwitchClick_BadSite_ExecutesSoTheExecutorRejects()
        {
            // An unparseable site= must not defer to a TIMEOUT: it executes in any scene and
            // the executor answers its typed site-arg-invalid at once.
            var r = TestCommandDispatcher.DecideDispatch(
                CmdArgs("SimulateStockSwitchClick", "site=TS", "pid=5"), MainMenu());
            Assert.Equal(DispatchDecision.Execute, r.Decision);
        }

        [Fact]
        public void SimulateStockSwitchClick_FlySite_LoadInFlight_StillRejects()
        {
            var st = new DispatchState
            {
                Scene = TestCommandScene.TrackingStation,
                GameLoaded = true,
                SettingsPresent = true,
                LoadInFlight = true,
            };
            var r = TestCommandDispatcher.DecideDispatch(
                CmdArgs("SimulateStockSwitchClick", "site=ts", "pid=5"), st);
            Assert.Equal(DispatchDecision.Reject, r.Decision);
            Assert.Equal("load-in-flight", r.Reason);
        }

        // ----- WarpToUT: scene-agnostic (TC-1) and the post-load physics hold -----

        private static DispatchState At(TestCommandScene scene) => new DispatchState
        {
            Scene = scene,
            GameLoaded = true,
            SettingsPresent = true,
        };

        [Theory]
        [InlineData("Flight")]
        [InlineData("SpaceCenter")]
        [InlineData("TrackingStation")]
        public void WarpToUT_ExecutesInEveryScene_WithAStockWarpController(string sceneName)
        {
            var scene = (TestCommandScene)System.Enum.Parse(typeof(TestCommandScene), sceneName);
            var r = TestCommandDispatcher.DecideDispatch(CmdArgs("WarpToUT", "ut=40", "maxRate=1"), At(scene));
            Assert.Equal(DispatchDecision.Execute, r.Decision);
        }

        [Theory]
        [InlineData("MainMenu")]
        [InlineData("Editor")]
        [InlineData("Other")]
        public void WarpToUT_DefersNotInWarpScene_WhereNoWarpExists(string sceneName)
        {
            var scene = (TestCommandScene)System.Enum.Parse(typeof(TestCommandScene), sceneName);
            var r = TestCommandDispatcher.DecideDispatch(CmdArgs("WarpToUT", "ut=40"), At(scene));
            Assert.Equal(DispatchDecision.Defer, r.Decision);
            Assert.Equal(TestCommandDispatcher.NotInWarpSceneReason, r.Reason);
            Assert.Equal("not-in-warp-scene", r.Reason);
        }

        [Fact]
        public void WarpToUT_LoadingStillDefersNotSafePoint_AboveTheSceneRow()
        {
            var r = TestCommandDispatcher.DecideDispatch(Cmd("WarpToUT"), At(TestCommandScene.Loading));
            Assert.Equal(DispatchDecision.Defer, r.Decision);
            Assert.Equal("not-safe-point", r.Reason);
        }

        [Fact]
        public void IsWarpScene_IsExactlyFlightSpaceCenterAndTrackingStation()
        {
            foreach (TestCommandScene scene in System.Enum.GetValues(typeof(TestCommandScene)))
            {
                bool expected = scene == TestCommandScene.Flight
                    || scene == TestCommandScene.SpaceCenter
                    || scene == TestCommandScene.TrackingStation;
                Assert.Equal(expected, TestCommandDispatcher.IsWarpScene(scene));
            }
        }

        // ----- The map-geometry pair: RequiresMapScene (FLIGHT or the Tracking Station) -----

        [Theory]
        [InlineData("DumpMapGeometry", "Flight")]
        [InlineData("DumpMapGeometry", "TrackingStation")]
        [InlineData("MapCamera", "Flight")]
        [InlineData("MapCamera", "TrackingStation")]
        public void MapVerbs_ExecuteInAMapScene(string verb, string sceneName)
        {
            var scene = (TestCommandScene)System.Enum.Parse(typeof(TestCommandScene), sceneName);
            var r = TestCommandDispatcher.DecideDispatch(Cmd(verb), At(scene));
            Assert.Equal(DispatchDecision.Execute, r.Decision);
        }

        [Theory]
        [InlineData("DumpMapGeometry", "MainMenu")]
        [InlineData("DumpMapGeometry", "SpaceCenter")]
        [InlineData("DumpMapGeometry", "Editor")]
        [InlineData("MapCamera", "SpaceCenter")]
        [InlineData("MapCamera", "Other")]
        public void MapVerbs_DeferNotInMapScene_Elsewhere(string verb, string sceneName)
        {
            var scene = (TestCommandScene)System.Enum.Parse(typeof(TestCommandScene), sceneName);
            var r = TestCommandDispatcher.DecideDispatch(Cmd(verb), At(scene));
            Assert.Equal(DispatchDecision.Defer, r.Decision);
            Assert.Equal(TestCommandDispatcher.NotInMapSceneReason, r.Reason);
            Assert.Equal("not-in-map-scene", r.Reason);
        }

        [Fact]
        public void IsMapScene_IsExactlyFlightAndTrackingStation()
        {
            foreach (TestCommandScene scene in System.Enum.GetValues(typeof(TestCommandScene)))
            {
                bool expected = scene == TestCommandScene.Flight
                    || scene == TestCommandScene.TrackingStation;
                Assert.Equal(expected, TestCommandDispatcher.IsMapScene(scene));
            }
        }

        [Fact]
        public void RequiresMapScene_IsExactlyTheMapGeometryPair()
        {
            var verbs = new System.Collections.Generic.List<string>();
            foreach (var kv in TestCommandDispatcher.PreconditionTable)
                if (kv.Value == VerbSceneRequirement.RequiresMapScene)
                    verbs.Add(kv.Key);
            verbs.Sort(System.StringComparer.Ordinal);
            Assert.Equal(new[] { "DumpMapGeometry", "MapCamera" }, verbs.ToArray());
        }

        [Fact]
        public void RequiresWarpScene_IsExactlyWarpToUT()
        {
            int rows = 0;
            foreach (var kv in TestCommandDispatcher.PreconditionTable)
            {
                if (kv.Value != VerbSceneRequirement.RequiresWarpScene) continue;
                rows++;
                Assert.Equal("WarpToUT", kv.Key);
            }
            Assert.Equal(1, rows);
        }

        [Fact]
        public void WarpToUT_DefersOnTheTransientPhysicsHold_InsideTheBound()
        {
            var st = Flight();
            st.WarpPhysicsHoldOnly = true;
            st.WarpPhysicsHoldSeconds = 0.4;
            var r = TestCommandDispatcher.DecideDispatch(CmdArgs("WarpToUT", "ut=400"), st);
            Assert.Equal(DispatchDecision.Defer, r.Decision);
            Assert.Equal(TestCommandWarpToUT.PhysicsHoldDeferReason, r.Reason);
            Assert.Equal("warp-physics-hold", r.Reason);
        }

        [Fact]
        public void WarpToUT_OneXWait_IsNeverDeferredOnThePhysicsHold()
        {
            var st = Flight();
            st.WarpPhysicsHoldOnly = true;
            st.WarpPhysicsHoldSeconds = 0.1;
            var r = TestCommandDispatcher.DecideDispatch(CmdArgs("WarpToUT", "ut=400", "maxRate=1"), st);
            Assert.Equal(DispatchDecision.Execute, r.Decision);
        }

        [Theory]
        [InlineData("maxRate=2")]
        [InlineData("maxRate=0.5")]
        public void WarpToUT_AnyOtherCap_StillDefersOnThePhysicsHold(string capToken)
        {
            var st = Flight();
            st.WarpPhysicsHoldOnly = true;
            st.WarpPhysicsHoldSeconds = 0.1;
            var r = TestCommandDispatcher.DecideDispatch(CmdArgs("WarpToUT", "ut=400", capToken), st);
            Assert.Equal(DispatchDecision.Defer, r.Decision);
            Assert.Equal(TestCommandWarpToUT.PhysicsHoldDeferReason, r.Reason);
        }

        [Fact]
        public void WarpToUT_ExecutesOnceTheHoldOutlivesTheBound_SoTheGateRefusesIt()
        {
            var st = Flight();
            st.WarpPhysicsHoldOnly = true;
            st.WarpPhysicsHoldSeconds = TestCommandWarpToUT.PhysicsHoldDeferMaxSeconds;
            var r = TestCommandDispatcher.DecideDispatch(CmdArgs("WarpToUT", "ut=400"), st);
            Assert.Equal(DispatchDecision.Execute, r.Decision);
        }

        [Fact]
        public void WarpToUT_NoHold_ExecutesAtOnce()
        {
            var st = Flight();
            st.WarpPhysicsHoldOnly = false;
            st.WarpPhysicsHoldSeconds = 0.0;
            var r = TestCommandDispatcher.DecideDispatch(CmdArgs("WarpToUT", "ut=400"), st);
            Assert.Equal(DispatchDecision.Execute, r.Decision);
        }

        [Fact]
        public void PhysicsHoldBits_AreReadByWarpToUTAlone()
        {
            // The bits are sampled for a WarpToUT head only; even when set they must not
            // hold any other verb (TimeJump stops warp itself, a mark never warps).
            var st = Flight();
            st.WarpPhysicsHoldOnly = true;
            st.WarpPhysicsHoldSeconds = 0.1;
            Assert.Equal(DispatchDecision.Execute,
                TestCommandDispatcher.DecideDispatch(CmdArgs("TimeJump", "ut=400"), st).Decision);
            Assert.Equal(DispatchDecision.Execute,
                TestCommandDispatcher.DecideDispatch(Cmd("RecordingState"), st).Decision);
        }

        [Fact]
        public void WarpToUT_PhysicsHoldDefer_SitsBelowTheSceneRow()
        {
            // Outside a warp scene the scene row answers first, whatever the hold bits say.
            var st = At(TestCommandScene.Editor);
            st.WarpPhysicsHoldOnly = true;
            var r = TestCommandDispatcher.DecideDispatch(CmdArgs("WarpToUT", "ut=400"), st);
            Assert.Equal(TestCommandDispatcher.NotInWarpSceneReason, r.Reason);
        }
    }
}
