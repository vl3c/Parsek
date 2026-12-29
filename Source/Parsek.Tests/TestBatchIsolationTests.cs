using System;
using System.IO;
using Parsek.InGameTests;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Pure-logic xUnit coverage for the universal test-runner campaign isolation
    /// decision helpers (InGameTestRunner.ClassifyBatchIsolationMode /
    /// ShouldRunFinalBatchRestore / BuildRestoreDegradedAlertMessage) and the
    /// capture-before-durable-marker source-text ordering contract. The
    /// Unity/scene-bound orchestration (CaptureBatchBaseline, the restore coroutines,
    /// disk revert, crash reconcile) is covered by in-game tests + manual playtest.
    /// </summary>
    public class TestBatchIsolationTests
    {
        // ----- ClassifyBatchIsolationMode truth table -----

        [Fact]
        public void Classify_FlightWithVessel_IsInMemoryAndDisk()
        {
            Assert.Equal(InGameTestRunner.BatchIsolationMode.InMemoryAndDisk,
                InGameTestRunner.ClassifyBatchIsolationMode(
                    GameScenes.FLIGHT, hasCurrentGame: true, hasSaveFolder: true, hasActiveVessel: true));
        }

        [Fact]
        public void Classify_FlightNoVessel_IsDiskOnly()
        {
            Assert.Equal(InGameTestRunner.BatchIsolationMode.DiskOnly,
                InGameTestRunner.ClassifyBatchIsolationMode(
                    GameScenes.FLIGHT, hasCurrentGame: true, hasSaveFolder: true, hasActiveVessel: false));
        }

        [Fact]
        public void Classify_TrackStation_IsInMemoryAndDisk()
        {
            Assert.Equal(InGameTestRunner.BatchIsolationMode.InMemoryAndDisk,
                InGameTestRunner.ClassifyBatchIsolationMode(
                    GameScenes.TRACKSTATION, hasCurrentGame: true, hasSaveFolder: true, hasActiveVessel: false));
        }

        [Fact]
        public void Classify_SpaceCenter_IsDiskOnly()
        {
            Assert.Equal(InGameTestRunner.BatchIsolationMode.DiskOnly,
                InGameTestRunner.ClassifyBatchIsolationMode(
                    GameScenes.SPACECENTER, hasCurrentGame: true, hasSaveFolder: true, hasActiveVessel: false));
        }

        [Fact]
        public void Classify_Editor_IsDiskOnly()
        {
            Assert.Equal(InGameTestRunner.BatchIsolationMode.DiskOnly,
                InGameTestRunner.ClassifyBatchIsolationMode(
                    GameScenes.EDITOR, hasCurrentGame: true, hasSaveFolder: true, hasActiveVessel: false));
        }

        /// <summary>The in-game contract NoEditorSceneTestsExistContract, here so that CI reds and not only lane LT-1.</summary>
        [Fact]
        public void EveryEditorSceneTest_IsKnownToLeaveNothing()
        {
            Assert.Empty(IncompleteBallisticRuntimeTests.EditorTestsNotReviewed());
            foreach (string known in IncompleteBallisticRuntimeTests.EditorTestsThatLeaveNothing)
            {
                string[] name = known.Split('.');
                System.Reflection.MethodInfo method = typeof(IncompleteBallisticRuntimeTests).Assembly
                    .GetType("Parsek.InGameTests." + name[0], true).GetMethod(name[1]);
                var attribute = (InGameTestAttribute)Attribute.GetCustomAttribute(method, typeof(InGameTestAttribute));
                Assert.Equal(GameScenes.EDITOR, attribute.Scene);
            }
        }

        [Fact]
        public void Classify_MainMenu_IsNone()
        {
            Assert.Equal(InGameTestRunner.BatchIsolationMode.None,
                InGameTestRunner.ClassifyBatchIsolationMode(
                    GameScenes.MAINMENU, hasCurrentGame: true, hasSaveFolder: true, hasActiveVessel: false));
        }

        [Fact]
        public void Classify_NoGame_IsNone()
        {
            Assert.Equal(InGameTestRunner.BatchIsolationMode.None,
                InGameTestRunner.ClassifyBatchIsolationMode(
                    GameScenes.FLIGHT, hasCurrentGame: false, hasSaveFolder: true, hasActiveVessel: true));
        }

        [Fact]
        public void Classify_NoSaveFolder_IsNone()
        {
            Assert.Equal(InGameTestRunner.BatchIsolationMode.None,
                InGameTestRunner.ClassifyBatchIsolationMode(
                    GameScenes.FLIGHT, hasCurrentGame: true, hasSaveFolder: false, hasActiveVessel: true));
        }

        // ----- a batch inside a Mission Rewatch visit -----

        [Fact]
        public void DuringRewatch_NoModeKeepsABaseline()
        {
            foreach (InGameTestRunner.BatchIsolationMode mode
                in Enum.GetValues(typeof(InGameTestRunner.BatchIsolationMode)))
            {
                InGameTestRunner.BatchIsolationMode inVisit =
                    InGameTestRunner.IsolationModeDuringRewatch(mode, rewatchRunning: true);
                Assert.Equal(InGameTestRunner.BatchIsolationMode.None, inVisit);
                Assert.Equal(mode, InGameTestRunner.IsolationModeDuringRewatch(mode, rewatchRunning: false));
            }
            // What the baseline would cost: its revert is a load the visit's gate answers by leaving.
            Assert.Equal(RewatchSceneLoadVerdict.RefuseAndLeave, RewatchDecisions.DecideSceneLoad(
                RewatchState.Watching, ownLoad: false, destinationIsMainMenu: false,
                mainMenuOpen: false, flightStartGaveUp: false, returnsOwnDestination: false));
            Assert.False(InGameTestRunner.ShouldRunFinalBatchRestore(
                hasInMemoryBaseline: false, stateDirtySinceLastRestore: true, restoreAlreadyFailedAndAborted: false));
        }

        [Fact]
        public void DuringRewatch_TheRunnerAsksBeforeItCapturesOrCleansUp()
        {
            string prepared = SourceScanText.StripCommentsAndMaskLiterals(
                ReadSource("InGameTests/InGameTestRunner.cs"));

            string capture = MethodBody(prepared, "private void CaptureBatchBaseline(");
            AssertOrder(capture, "RewatchHooks.CallIsRunning()", "mode = IsolationModeDuringRewatch(");
            AssertOrder(capture, "mode = IsolationModeDuringRewatch(", "CaptureFlightBatchBaseline(");
            AssertOrder(capture, "mode = IsolationModeDuringRewatch(", "BackupCampaignPersistentSave(");

            // The between-run cleanup ends the watch and every ghost: in a visit it does nothing.
            string cleanup = MethodBody(prepared, "internal void PerformBetweenRunCleanup(");
            AssertOrder(cleanup, "if (RewatchHooks.CallIsRunning())", "return;");
            AssertOrder(cleanup, "return;", "ExitWatchModeBeforeTimelineGhostCleanup(");

            // The isolated tests' own fallback capture is refused with a reason (they are skipped).
            string unavailable = MethodBody(prepared, "private static string GetBatchFlightBaselineUnavailableReason(");
            AssertOrder(unavailable, "if (RewatchHooks.CallIsRunning())", "return RewatchNoBaselineReason;");
            AssertOrder(unavailable, "return RewatchNoBaselineReason;", "BatchBaselineUnavailableReasonForScene(");
        }

        private static string MethodBody(string prepared, string signature)
        {
            int start = prepared.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, "not found: " + signature);
            return SourceScanText.BraceMatchedBlock(prepared, prepared.IndexOf('{', start));
        }

        private static void AssertOrder(string body, string first, string second)
        {
            int a = body.IndexOf(first, StringComparison.Ordinal);
            int b = body.IndexOf(second, StringComparison.Ordinal);
            Assert.True(a >= 0, "not found: " + first);
            Assert.True(b > a, "'" + second + "' does not follow '" + first + "'");
        }

        // ----- ShouldRunFinalBatchRestore (8 rows) -----

        [Theory]
        // hasInMemoryBaseline, stateDirty, aborted -> expected
        [InlineData(false, false, false, false)]
        [InlineData(false, true, false, false)]
        [InlineData(true, false, false, false)]
        [InlineData(true, true, false, true)]
        [InlineData(false, false, true, false)]
        [InlineData(false, true, true, false)]
        [InlineData(true, false, true, false)]
        [InlineData(true, true, true, false)] // aborted always wins
        public void ShouldRunFinalBatchRestore_TruthTable(
            bool hasInMemoryBaseline, bool stateDirty, bool aborted, bool expected)
        {
            Assert.Equal(expected,
                InGameTestRunner.ShouldRunFinalBatchRestore(hasInMemoryBaseline, stateDirty, aborted));
        }

        // ----- CreateBatchFlightBaselineSlotName -----

        // catches: a slot name long enough that the Parsek snapshot's deepest copy passes
        // Windows' 259-character path limit on a harness instance (L13 run 2026-10-25_0144:
        // 261 characters, the capture failed and the batch ran without its baseline restore).
        [Fact]
        public void SlotName_KeepsTheSnapshotsDeepestCopyUnderTheWindowsPathLimit()
        {
            string slot = InGameTestRunner.CreateBatchFlightBaselineSlotName();
            Assert.StartsWith(InGameTestRunner.BatchBaselineSlotPrefix, slot);
            Assert.NotEqual(slot, InGameTestRunner.CreateBatchFlightBaselineSlotName());

            string deepest = @"C:\Users\vlad3\Documents\Code\Parsek\automation\stock-minimal\saves\"
                + @"career-gs1-two-stage-pad\" + slot + @"-parsek\Recordings\_versions\_quarantine\"
                + @"2026-10-25\cd5c33922b074dc2842dd2359951d6b6.245f080aa8a45c20_vessel.craft";
            Assert.True(deepest.Length <= 259 - 30,
                "the snapshot's deepest copy is " + deepest.Length + " characters; keep 30 spare");
        }

        // ----- BuildRestoreDegradedAlertMessage -----

        [Fact]
        public void AlertMessage_NamesSlotAndScene()
        {
            var info = new InGameTestRunner.FlightBatchBaselineState_SlotInfo
            {
                SlotName = "parsek-test-batch-baseline-x",
                CapturedScene = GameScenes.FLIGHT,
            };
            string msg = InGameTestRunner.BuildRestoreDegradedAlertMessage(info, "boom", diskFullyReverted: true);
            Assert.Contains("parsek-test-batch-baseline-x", msg);
            Assert.Contains("FLIGHT", msg);
            Assert.Contains("boom", msg);
        }

        [Fact]
        public void AlertMessage_DiskReverted_TellsPlayerToReload()
        {
            var info = new InGameTestRunner.FlightBatchBaselineState_SlotInfo
            {
                SlotName = "slot", CapturedScene = GameScenes.TRACKSTATION,
            };
            string msg = InGameTestRunner.BuildRestoreDegradedAlertMessage(info, "x", diskFullyReverted: true);
            Assert.Contains("WAS reverted", msg);
            Assert.DoesNotContain("could NOT be fully reverted", msg);
        }

        [Fact]
        public void AlertMessage_DiskPartial_TellsPlayerManualRecovery()
        {
            var info = new InGameTestRunner.FlightBatchBaselineState_SlotInfo
            {
                SlotName = "slot", CapturedScene = GameScenes.SPACECENTER,
            };
            string msg = InGameTestRunner.BuildRestoreDegradedAlertMessage(info, "x", diskFullyReverted: false);
            Assert.Contains("could NOT be fully reverted", msg);
            Assert.Contains("preserved for manual recovery", msg);
        }

        [Fact]
        public void AlertMessage_NullSlotAndFailure_DoesNotThrow()
        {
            var info = new InGameTestRunner.FlightBatchBaselineState_SlotInfo
            {
                SlotName = null, CapturedScene = GameScenes.FLIGHT,
            };
            string msg = InGameTestRunner.BuildRestoreDegradedAlertMessage(info, null, diskFullyReverted: true);
            Assert.Contains("(unknown)", msg);
            Assert.Contains("(none)", msg);
        }

        // ----- Capture-before-durable-marker source-text ordering contract -----
        // Mirrors ChainSaveLoadTests.ChainStateNotPersistedInScenario: a source gate
        // pinning the slot-and-bak-before-durable-marker invariant the same-process
        // guard depends on (reviewer 1's fragility concern). The marker MUST be
        // written only AFTER the clean .bak / quicksave slot are captured, and the
        // durable persistent save MUST fire only AFTER the marker object is built.

        private static string ReadSource(string fileRelativeUnderSource)
        {
            string projectRoot = Path.GetFullPath(
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string path = Path.Combine(projectRoot, "Source", "Parsek", fileRelativeUnderSource);
            if (!File.Exists(path))
                path = Path.Combine(projectRoot, "Parsek", fileRelativeUnderSource);
            Assert.True(File.Exists(path), $"source not found at {path}");
            return SourceScanText.StripCSharpComments(ParsekScenarioSourceFiles.ReadText(path));
        }

        [Fact]
        public void CaptureBaseline_CapturesBeforeWritingMarker()
        {
            string source = ReadSource(Path.Combine("InGameTests", "InGameTestRunner.cs"));

            int captureMethodStart = source.IndexOf(
                "private void CaptureBatchBaseline(", StringComparison.Ordinal);
            Assert.True(captureMethodStart >= 0, "CaptureBatchBaseline method not found");

            // Within CaptureBatchBaseline, the capture calls must textually precede
            // the WriteTestBatchMarker(mode) call.
            int captureCall = source.IndexOf("CaptureFlightBatchBaseline()", captureMethodStart, StringComparison.Ordinal);
            int backupCall = source.IndexOf("BackupCampaignPersistentSave(", captureMethodStart, StringComparison.Ordinal);
            int writeMarkerCall = source.IndexOf("WriteTestBatchMarker(mode)", captureMethodStart, StringComparison.Ordinal);

            Assert.True(captureCall >= 0, "CaptureFlightBatchBaseline() call not found in CaptureBatchBaseline");
            Assert.True(backupCall >= 0, "BackupCampaignPersistentSave(...) call not found in CaptureBatchBaseline");
            Assert.True(writeMarkerCall >= 0, "WriteTestBatchMarker(mode) call not found in CaptureBatchBaseline");

            Assert.True(captureCall < writeMarkerCall,
                "CaptureFlightBatchBaseline() must precede WriteTestBatchMarker(mode)");
            Assert.True(backupCall < writeMarkerCall,
                "BackupCampaignPersistentSave(...) must precede WriteTestBatchMarker(mode)");
        }

        [Fact]
        public void WriteMarker_BuildsMarkerBeforeDurableSave()
        {
            string source = ReadSource(Path.Combine("InGameTests", "InGameTestRunner.cs"));

            int writeMethodStart = source.IndexOf(
                "private void WriteTestBatchMarker(", StringComparison.Ordinal);
            Assert.True(writeMethodStart >= 0, "WriteTestBatchMarker method not found");

            int newMarker = source.IndexOf("new TestBatchMarker", writeMethodStart, StringComparison.Ordinal);
            int durableSave = source.IndexOf("TriggerCampaignPersistentSave()", writeMethodStart, StringComparison.Ordinal);

            Assert.True(newMarker >= 0, "new TestBatchMarker not found in WriteTestBatchMarker");
            Assert.True(durableSave >= 0, "TriggerCampaignPersistentSave() not found in WriteTestBatchMarker");
            Assert.True(newMarker < durableSave,
                "new TestBatchMarker must be built BEFORE TriggerCampaignPersistentSave()");
        }

        // ----- Crash-reconcile sidecar/ledger source-text contracts -----
        //
        // The crash finisher is Unity/scene-bound (GamePersistence.LoadGame +
        // coroutine), so its correctness invariants are pinned as source-text
        // ordering gates here, mirroring the capture-before-marker gates above.

        [Fact]
        public void WriteMarker_CarriesParsekSnapshotDir()
        {
            // The marker MUST carry the on-disk Parsek/ sidecar snapshot dir so the
            // crash finisher (a new process) can revert the ledger's events.pgse.
            string source = ReadSource(Path.Combine("InGameTests", "InGameTestRunner.cs"));
            int writeMethodStart = source.IndexOf(
                "private void WriteTestBatchMarker(", StringComparison.Ordinal);
            Assert.True(writeMethodStart >= 0, "WriteTestBatchMarker method not found");
            int assign = source.IndexOf("ParsekSnapshotDir = ", writeMethodStart, StringComparison.Ordinal);
            Assert.True(assign >= 0,
                "WriteTestBatchMarker must set TestBatchMarker.ParsekSnapshotDir");
            int snapshotSource = source.IndexOf(
                "batchFlightBaseline?.ParsekSaveSnapshotDirectory", assign, StringComparison.Ordinal);
            Assert.True(snapshotSource >= 0 && snapshotSource - assign < 80,
                "ParsekSnapshotDir must be set from batchFlightBaseline?.ParsekSaveSnapshotDirectory");
        }

        [Fact]
        public void CrashReconcile_RevertsSidecarsAndForcesColdReload_BeforeSchedulingDeferredReload()
        {
            string source = ReadSource("Controllers/ParsekScenario.cs");
            int coreStart = source.IndexOf(
                "private void RunTestBatchCrashReconcileCore(", StringComparison.Ordinal);
            Assert.True(coreStart >= 0, "RunTestBatchCrashReconcileCore method not found");

            int persistentRevert = source.IndexOf(
                "RestoreCampaignPersistentSaveOnReconcile(", coreStart, StringComparison.Ordinal);
            int sidecarRevert = source.IndexOf(
                "RestoreParsekSidecarDirOnReconcile(", coreStart, StringComparison.Ordinal);
            int forceColdReload = source.IndexOf(
                "PrepareInMemoryStateForTestBatchCrashReload(", coreStart, StringComparison.Ordinal);
            int scheduleDeferred = source.IndexOf(
                "StartCoroutine(DeferredReloadAfterTestBatchCrashReconcile(", coreStart, StringComparison.Ordinal);

            Assert.True(persistentRevert >= 0, "persistent.sfs revert call not found in core");
            Assert.True(sidecarRevert >= 0, "Parsek/ sidecar revert call not found in core");
            Assert.True(forceColdReload >= 0, "cold-reload prep call not found in core");
            Assert.True(scheduleDeferred >= 0, "deferred reload schedule not found in core");

            // Sidecar revert (the LEDGER) and the cold-reload prep MUST both precede
            // the deferred reload, so the reload's OnLoad re-loads the ledger from the
            // clean events.pgse instead of recalc'ing from the stale in-memory ledger.
            Assert.True(sidecarRevert < scheduleDeferred,
                "Parsek/ sidecar revert must precede the deferred reload");
            Assert.True(forceColdReload < scheduleDeferred,
                "cold-reload prep (initialLoadDone=false) must precede the deferred reload");
        }

        [Fact]
        public void CrashReconcile_ColdReloadPrep_ResetsLedgerAndInitialLoadFlag()
        {
            string source = ReadSource("Controllers/ParsekScenario.cs");
            int prepStart = source.IndexOf(
                "private static void PrepareInMemoryStateForTestBatchCrashReload(",
                StringComparison.Ordinal);
            Assert.True(prepStart >= 0, "PrepareInMemoryStateForTestBatchCrashReload not found");
            // Bound the search to the method body.
            int prepEnd = source.IndexOf("private static", prepStart + 1, StringComparison.Ordinal);
            string body = source.Substring(prepStart, (prepEnd > prepStart ? prepEnd : source.Length) - prepStart);

            Assert.Contains("initialLoadDone = false", body);
            Assert.Contains("LedgerOrchestrator.ResetForTesting()", body);
            Assert.Contains("GameStateStore.ResetForTesting()", body);
            Assert.Contains("MilestoneStore.ResetForTesting()", body);
            Assert.Contains("GameStateRecorder.ResetForTesting()", body);
        }

        [Fact]
        public void CrashReconcile_DeferredReload_SweepsArtifactsAfterReload()
        {
            // The artifact sweep (which deletes the snapshot) must run INSIDE the
            // deferred reload coroutine, AFTER the reload commits, never before it.
            // Deleting the snapshot before the reload would destroy the clean ledger
            // source (the BUG-F regression this fix closes).
            // The slice is the coroutine's own brace-matched body (comments blanked), so a
            // sweep call placed anywhere else in the partial class cannot satisfy it.
            string source = ReadSource("Controllers/ParsekScenario.cs");
            string prepared = SourceScanText.StripCommentsAndMaskLiterals(source);
            int deferredStart = prepared.IndexOf(
                "IEnumerator DeferredReloadAfterTestBatchCrashReconcile(", StringComparison.Ordinal);
            Assert.True(deferredStart >= 0, "DeferredReloadAfterTestBatchCrashReconcile not found");
            Assert.True(prepared.IndexOf(
                    "IEnumerator DeferredReloadAfterTestBatchCrashReconcile(",
                    deferredStart + 1, StringComparison.Ordinal) < 0,
                "DeferredReloadAfterTestBatchCrashReconcile declared twice");
            int bodyOpen = prepared.IndexOf('{', deferredStart);
            Assert.True(bodyOpen > deferredStart, "deferred reload method body not found");
            string body = SourceScanText.BraceMatchedBlock(prepared, bodyOpen);

            int loadGame = body.IndexOf("GamePersistence.LoadGame(", StringComparison.Ordinal);
            int sweep = body.IndexOf(
                "TryDeletePersistentBackupAndSnapshotArtifacts(", StringComparison.Ordinal);
            Assert.True(loadGame >= 0, "deferred reload must call GamePersistence.LoadGame");
            Assert.True(sweep >= 0,
                "deferred reload must sweep artifacts after the reload");
            Assert.True(loadGame < sweep,
                "artifact sweep must run AFTER the reload, not before");
        }

        [Fact]
        public void CrashReconcile_CoreWrappedInDefensiveTryCatch()
        {
            // Nit N1: the reconcile must never throw out of OnLoad.
            string source = ReadSource("Controllers/ParsekScenario.cs");
            int wrapperStart = source.IndexOf(
                "private void RunTestBatchCrashReconcile()", StringComparison.Ordinal);
            Assert.True(wrapperStart >= 0, "RunTestBatchCrashReconcile wrapper not found");
            int wrapperEnd = source.IndexOf(
                "private void RunTestBatchCrashReconcileCore(", wrapperStart, StringComparison.Ordinal);
            Assert.True(wrapperEnd > wrapperStart, "wrapper end not found");
            string body = source.Substring(wrapperStart, wrapperEnd - wrapperStart);
            Assert.Contains("try", body);
            Assert.Contains("RunTestBatchCrashReconcileCore()", body);
            Assert.Contains("catch (Exception", body);
        }
    }
}
