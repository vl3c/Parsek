using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Regression tests for the data-loss guard in
    /// <see cref="RecordingStore.ResetForTesting"/> and the
    /// <see cref="RecordingStoreTestSnapshot"/> non-destructive snapshot pattern.
    ///
    /// Production bug source: 2026-05-01 KSP.log shows
    /// <c>PersistenceSplitOptimizerTest</c> calling <c>ResetForTesting()</c> from inside
    /// the in-game test runner (Ctrl+Shift+T), which silently wiped the player's 5
    /// committed recordings (R0 + 4×R1) from the live save. The next OnSave wrote 0
    /// RECORDING_TREE nodes and the user only recovered through quicksave.sfs.
    /// </summary>
    [Collection("Sequential")]
    public class RecordingStoreResetGuardTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public RecordingStoreResetGuardTests()
        {
            RecordingStore.SuppressLogging = true;
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RecordingStore.ApplicationIsPlayingForTesting = null;
            // Direct reset is safe here: outside Unity play mode the guard is a no-op.
            RecordingStore.ResetForTesting();
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ApplicationIsPlayingForTesting = null;
            RecordingStore.ResetForTesting();
        }

        private static List<TrajectoryPoint> MakePoints(int count)
        {
            var points = new List<TrajectoryPoint>();
            for (int i = 0; i < count; i++)
            {
                points.Add(new TrajectoryPoint
                {
                    ut = 100 + i * 10,
                    latitude = 0,
                    longitude = 0,
                    altitude = 100,
                    rotation = Quaternion.identity,
                    velocity = Vector3.zero,
                    bodyName = "Kerbin"
                });
            }
            return points;
        }

        // ─────────── Guard tests ───────────

        [Fact]
        public void ResetForTesting_NoOpInPlayMode_WhenStoreIsEmpty()
        {
            // Even with the play-mode flag asserted, an empty store is safe to reset —
            // there is nothing the guard could lose.
            RecordingStore.ApplicationIsPlayingForTesting = () => true;

            RecordingStore.ResetForTesting();

            Assert.Empty(RecordingStore.CommittedRecordings);
            Assert.Empty(RecordingStore.CommittedTrees);
        }

        [Fact]
        public void ResetForTesting_ThrowsInPlayMode_WhenCommittedRecordingsExist()
        {
            var rec = RecordingStore.CreateRecordingFromFlightData(MakePoints(3), "LiveShip");
            Assert.NotNull(rec);
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            Assert.Single(RecordingStore.CommittedRecordings);

            // Simulate the in-game test runner: Application.isPlaying = true.
            RecordingStore.ApplicationIsPlayingForTesting = () => true;

            var ex = Assert.Throws<InvalidOperationException>(
                () => RecordingStore.ResetForTesting());

            Assert.Contains("ResetForTesting blocked", ex.Message);
            Assert.Contains("committedRecordings=1", ex.Message);

            // Live data must survive the failed reset.
            Assert.Single(RecordingStore.CommittedRecordings);
            Assert.Equal("LiveShip", RecordingStore.CommittedRecordings[0].VesselName);

            // The error must hit the log so the failure is visible in KSP.log.
            Assert.Contains(logLines,
                l => l.Contains("[ERROR][RecordingStore]") && l.Contains("ResetForTesting blocked"));
        }

        [Fact]
        public void ResetForTesting_ThrowsInPlayMode_WhenPendingTreeExists()
        {
            var tree = new RecordingTree { Id = "pendT", TreeName = "PendingShip" };
            PendingTreeSlot.StashPendingTree(tree);
            Assert.True(PendingTreeSlot.HasPendingTree);

            RecordingStore.ApplicationIsPlayingForTesting = () => true;

            var ex = Assert.Throws<InvalidOperationException>(
                () => RecordingStore.ResetForTesting());

            Assert.Contains("hasPendingTree=True", ex.Message);
            Assert.True(PendingTreeSlot.HasPendingTree);

            // Parity with the committed-recordings sibling test: the throw must reach
            // KSP.log so the failure is visible in production diagnostics.
            Assert.Contains(logLines,
                l => l.Contains("[ERROR][RecordingStore]") && l.Contains("ResetForTesting blocked"));
        }

        [Fact]
        public void ResetForTesting_ThrowsInPlayMode_WhenOnlySavedPendingTreeExists()
        {
            // Coverage cell C-recording-tree-034-01. The saved-pending-during-active-restore
            // slot is the fourth arm of the play-mode guard and the only one with no cell:
            // it holds the save's pending tree while an active-tree restore owns the
            // pending-Limbo slot, so wiping it loses a whole tree's worth of recordings
            // that live on disk but in no other in-memory list.
            var tree = new RecordingTree { Id = "saved", TreeName = "Saved" };
            PendingTreeSlot.PreservePendingTreeFromSaveDuringActiveRestore(tree);
            Assert.True(PendingTreeSlot.HasSavedPendingTreeDuringActiveRestore);
            Assert.Empty(RecordingStore.CommittedRecordings);
            Assert.Empty(RecordingStore.CommittedTrees);
            Assert.False(PendingTreeSlot.HasPendingTree);

            RecordingStore.ApplicationIsPlayingForTesting = () => true;

            var ex = Assert.Throws<InvalidOperationException>(
                () => RecordingStore.ResetForTesting());

            Assert.Contains("hasSavedPendingDuringActiveRestore=True", ex.Message);
            Assert.NotNull(PendingTreeSlot.SavedPendingTreeDuringActiveRestore);
            Assert.Same(tree, PendingTreeSlot.SavedPendingTreeDuringActiveRestore);

            Assert.Contains(logLines,
                l => l.Contains("[ERROR][RecordingStore]") && l.Contains("ResetForTesting blocked"));
        }

        [Fact]
        public void ResetForTesting_AllowsReset_WhenNotInPlayMode()
        {
            // xUnit / dotnet-test path: Application.isPlaying = false. The guard must
            // not interfere with existing test fixtures that legitimately reset state.
            var rec = RecordingStore.CreateRecordingFromFlightData(MakePoints(3), "Probe");
            Assert.NotNull(rec);
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            Assert.Single(RecordingStore.CommittedRecordings);

            RecordingStore.ApplicationIsPlayingForTesting = () => false;
            RecordingStore.ResetForTesting();

            Assert.Empty(RecordingStore.CommittedRecordings);
            Assert.Empty(RecordingStore.CommittedTrees);
        }

        // ─────────── Snapshot/Restore tests ───────────

        [Fact]
        public void Snapshot_RestoresCommittedRecordingsAndTrees()
        {
            var live = RecordingStore.CreateRecordingFromFlightData(MakePoints(3), "Live");
            Assert.NotNull(live);
            RecordingStore.AddRecordingWithTreeForTesting(live);
            int liveTreeCount = RecordingStore.CommittedTrees.Count;
            Assert.Equal(1, RecordingStore.CommittedRecordings.Count);

            // Capture the player's pre-test state.
            var snapshot = RecordingStoreTestSnapshot.Capture();
            Assert.Equal(1, snapshot.CommittedRecordingCount);
            Assert.Equal(liveTreeCount, snapshot.CommittedTreeCount);

            // Inject a synthetic recording the way an in-game test would.
            var synthetic = RecordingStore.CreateRecordingFromFlightData(MakePoints(2), "Synthetic");
            Assert.NotNull(synthetic);
            RecordingStore.AddRecordingWithTreeForTesting(synthetic);
            Assert.Equal(2, RecordingStore.CommittedRecordings.Count);

            // Restore: synthetic gone, live recording still there.
            snapshot.Restore();

            Assert.Equal(1, RecordingStore.CommittedRecordings.Count);
            Assert.Equal("Live", RecordingStore.CommittedRecordings[0].VesselName);
            Assert.Equal(liveTreeCount, RecordingStore.CommittedTrees.Count);
        }

        [Fact]
        public void Snapshot_RestoresPendingTreeAndState()
        {
            var pending = new RecordingTree { Id = "p1", TreeName = "Pending" };
            PendingTreeSlot.StashPendingTree(pending);
            var preState = PendingTreeSlot.PendingTreeStateValue;
            Assert.True(PendingTreeSlot.HasPendingTree);

            var snapshot = RecordingStoreTestSnapshot.Capture();

            // Test mutates the pending slot (e.g. discards it as the in-game test
            // might if it were poorly designed, or replaces it with a synthetic one).
            TreeDiscardService.DiscardPendingTree();
            Assert.False(PendingTreeSlot.HasPendingTree);

            snapshot.Restore();

            Assert.True(PendingTreeSlot.HasPendingTree);
            Assert.Equal("Pending", PendingTreeSlot.PendingTree.TreeName);
            Assert.Equal(preState, PendingTreeSlot.PendingTreeStateValue);
        }

        // ─────────── Bypass-guard variant tests ───────────

        [Fact]
        public void ResetForBatchFlightBaselineRestoreBypassingGuard_ClearsLiveData_WithoutThrowing()
        {
            // The in-game test runner's batch FLIGHT baseline restore flow
            // calls this variant before quickloading the player's clean
            // baseline save. The wipe is transient (about to be replaced
            // from disk via OnLoad) so the live-save guard must NOT fire.
            var live = RecordingStore.CreateRecordingFromFlightData(MakePoints(3), "BaselineLive");
            Assert.NotNull(live);
            RecordingStore.AddRecordingWithTreeForTesting(live);
            Assert.Single(RecordingStore.CommittedRecordings);

            // Simulate Unity play mode: the regular ResetForTesting() would
            // throw here. Confirm the bypass variant doesn't.
            RecordingStore.ApplicationIsPlayingForTesting = () => true;

            RecordingStore.ResetForBatchFlightBaselineRestoreBypassingGuard();

            Assert.Empty(RecordingStore.CommittedRecordings);
            Assert.Empty(RecordingStore.CommittedTrees);
            Assert.False(PendingTreeSlot.HasPendingTree);
            // The bypass must NOT log the live-save-data error — that line
            // is the guard's signature and the bypass deliberately skips it.
            Assert.DoesNotContain(logLines,
                l => l.Contains("ResetForTesting blocked"));
        }

        [Fact]
        public void Simulation_ValidationFailureBeforeWipe_DocumentsIntendedSequence_RecordingStoreOnly()
        {
            // P1 (round 3) review regression: previously
            // PrepareForIsolatedBatchFlightBaselineRestore wiped
            // RecordingStore + GroupHierarchyStore +
            // CrewReservationManager.crewReplacements + GameStateStore +
            // MilestoneStore + GameStateRecorder.PendingScienceSubjects +
            // LedgerOrchestrator + RevertDetector BEFORE the .sfs was
            // validated as loadable. Any quickload-failure mode (missing
            // slot, corrupt .sfs, null Game, invalid activeVesselIdx) left
            // all seven stores cleared with no rebuilding OnLoad to follow.
            // The RecordingStore-specific snapshot rollback added earlier
            // covered RecordingStore but not the other six.
            //
            // Fix: TriggerQuickload was split into three phases.
            // RestoreBatchFlightBaselineCore now sequences:
            //   1a. ValidateQuicksaveStructure (ConfigNode.Load XML
            //       parse only; no FlightGlobals mutation).
            //   2.  ActivateStagedBatchFlightBaselineRestore (on-disk
            //       Parsek/ swap, file copy + Directory.Move).
            //   1b. LoadAndValidateGameForQuickload (calls
            //       GamePersistence.LoadGame; mutates FlightGlobals
            //       persistent-id dictionaries as a stock-KSP side
            //       effect, rebuilt by OnLoad on step 4).
            //   3.  PrepareForIsolatedBatchFlightBaselineRestore (the
            //       wipe of RecordingStore + 6 other Parsek save-scoped
            //       stores).
            //   4.  CommitValidatedGameLoad (scene change fires OnLoad).
            //   5.  WaitForFlightReady / WaitForBatchBaselineVessel /
            //       WaitForStockStageManagerReady (post-OnLoad waits).
            //
            // The wipe at step 3 only runs after step 1a's structural
            // validation AND step 1b's Game-object realisation both
            // succeeded. Step 1a is truly non-destructive (no
            // FlightGlobals or in-memory Parsek state touched); step 1b
            // mutates FlightGlobals but is a documented residual in the
            // production failure-mode comment.
            //
            // The companion test
            // BatchFlightBaselineRestore_PreWipeFailure_LeavesPostTestMutationsAlone
            // pins the round-5 wipePerformed gate that prevents a pre-wipe
            // failure from triggering the snapshot rollback (which would
            // overwrite forward progress with stale batch-start data when
            // no destructive in-memory work had run).
            //
            // SCOPE: this test is DOCUMENTATION-BY-TEST. It pins the
            // contract by simulation -- it does NOT invoke the actual
            // LoadAndValidateGameForQuickload (Unity-only) or
            // ResetForBatchFlightBaselineRestoreBypassingGuard from
            // inside RestoreBatchFlightBaselineCore. A future refactor
            // that put the wipe BEFORE validation in the real iterator
            // would NOT be caught by this test alone -- the throw is
            // hardcoded, not delegated through the actual helper. Real
            // integration coverage comes from running the in-game test
            // batch via Ctrl+Shift+T (Run All + Isolated): the prep
            // wipe failures that motivated this PR exercise the actual
            // ordering. This xUnit test serves as a readable
            // specification of the intended sequence; the in-game
            // run is the regression detector.
            // NAME CONTRACT: this cell SIMULATES the runner sequence, it does not
            // witness it. The throw below is hardcoded and the wipe after it is
            // unreachable, so moving the real prep wipe ahead of validation in
            // InGameTestRunner.RestoreBatchFlightBaselineCore does not red it; the
            // in-game batch is that regression detector. What it does pin is that a
            // short-circuited restore leaves RecordingStore (only) intact.
            var live = RecordingStore.CreateRecordingFromFlightData(MakePoints(3), "PreValidationLive");
            Assert.NotNull(live);
            RecordingStore.AddRecordingWithTreeForTesting(live);
            Assert.Single(RecordingStore.CommittedRecordings);

            RecordingStore.ApplicationIsPlayingForTesting = () => true;

            // Simulate the new sequence in RestoreBatchFlightBaselineCore.
            // Step 1: stage the snapshot dir on disk (no-op here -- not
            // relevant to in-memory state).
            // Step 2: validation throws.
            // Step 3 (the wipe) and beyond MUST NOT run.
            bool wipeRan = false;
            try
            {
                // Step 2: simulated LoadAndValidateGameForQuickload throw.
                // Pre-fix this would have been
                //   ActivateStagedBatchFlightBaselineRestore(stage, prepareForRestore: () => Reset...)
                // and the wipe would already have happened by this point.
                throw new InvalidOperationException(
                    "simulated LoadAndValidateGameForQuickload throw");
                // Step 3 (unreachable): the wipe is the next operation.
#pragma warning disable CS0162 // Unreachable code -- documents the post-validation step we never reach.
                RecordingStore.ResetForBatchFlightBaselineRestoreBypassingGuard();
                wipeRan = true;
#pragma warning restore CS0162
            }
            catch (InvalidOperationException) { /* expected */ }

            // The wipe never ran because validation failed first.
            Assert.False(wipeRan,
                "validation failure must short-circuit before any save-scoped store is wiped");
            // Live data is untouched in every store.
            Assert.Single(RecordingStore.CommittedRecordings);
            Assert.Equal("PreValidationLive", RecordingStore.CommittedRecordings[0].VesselName);
        }

        [Fact]
        public void Simulation_PostTestRollback_RestoresFromTheBatchStartSnapshot_NotTestMutations()
        {
            // P2 review regression: a test may layer synthetic mutations on
            // RecordingStore during its run. If the post-test
            // RestoreBatchFlightBaselineCore captures its rollback snapshot
            // INSIDE the call, that snapshot includes the test's mutations.
            // A subsequent restore failure would then roll back to the
            // synthetic state, not the player's authoritative pre-batch
            // state. Fix: capture the snapshot ONCE at batch start
            // (CaptureFlightBatchBaseline), use it for every rollback during
            // the batch.
            //
            // Models the post-test failure path: player has live data,
            // batch starts (snapshot captured), test layers a synthetic
            // mutation, restore fails before OnLoad fires, rollback
            // fires. The rollback must restore the player's pre-batch
            // state -- NOT the test-mutated state.
            // NAME CONTRACT: the runner's capture timing and wipe-arm point are
            // re-issued inline below, so this cell cannot witness them - what it pins
            // is the store primitive the rollback depends on: a snapshot taken at
            // batch start restores the pre-batch state over a later test mutation.
            var live = RecordingStore.CreateRecordingFromFlightData(MakePoints(3), "PreBatchLive");
            Assert.NotNull(live);
            RecordingStore.AddRecordingWithTreeForTesting(live);
            int liveTreeCount = RecordingStore.CommittedTrees.Count;

            // Step 1: batch capture snapshots the player's pre-batch state.
            var batchStartSnapshot = RecordingStoreTestSnapshot.Capture();

            RecordingStore.ApplicationIsPlayingForTesting = () => true;

            // Step 2: a test runs and layers a synthetic mutation. (This
            // models a `Capture/Restore` test that happens to abort or
            // forget to restore.)
            var synthetic = RecordingStore.CreateRecordingFromFlightData(MakePoints(2), "TestMutation");
            Assert.NotNull(synthetic);
            RecordingStore.AddRecordingWithTreeForTesting(synthetic);
            Assert.Equal(2, RecordingStore.CommittedRecordings.Count);

            // Step 3: post-test restore starts. The onWipeStart callback
            // (round-6 fix) arms wipePerformed at the destructive
            // boundary, immediately before RecordingStore is wiped. Then
            // the bypass clear runs and a later reset throws.
            bool restoreCommitted = false;
            bool wipePerformed = false;
            try
            {
                // Round-6: wipePerformed is set by PrepareForIsolatedBatchFlightBaselineRestore's
                // onWipeStart callback right before the first destructive
                // reset. Modeled inline here.
                wipePerformed = true;
                RecordingStore.ResetForBatchFlightBaselineRestoreBypassingGuard();
                Assert.Empty(RecordingStore.CommittedRecordings);

                // Step 4: simulate restore-step failure.
                throw new InvalidOperationException("simulated restore failure");
            }
            catch (InvalidOperationException) { /* expected */ }
            finally
            {
                if (!restoreCommitted && wipePerformed)
                {
                    // P2 fix: roll back to the BATCH-START snapshot, not a
                    // fresh capture taken inside the restore call.
                    batchStartSnapshot.Restore();
                }
            }

            // Player's PRE-BATCH state is back. Synthetic test mutation
            // is gone. If the per-call capture pattern were still in use,
            // CommittedRecordings would have BOTH "PreBatchLive" AND
            // "TestMutation" — the wrong rollback target.
            Assert.Single(RecordingStore.CommittedRecordings);
            Assert.Equal("PreBatchLive", RecordingStore.CommittedRecordings[0].VesselName);
            Assert.Equal(liveTreeCount, RecordingStore.CommittedTrees.Count);
        }

        [Fact]
        public void BatchFlightBaselineRestore_PartialPrepWipeFailure_RollsBackRecordingStore()
        {
            // P2 (round 6) review regression: PrepareForIsolatedBatchFlightBaselineRestore
            // calls eight Reset functions in sequence. The first reset
            // (RecordingStore.ResetForBatchFlightBaselineRestoreBypassingGuard)
            // wipes RecordingStore; the seven later resets clear other
            // save-scoped stores. If any LATER reset throws after
            // RecordingStore was already wiped, the round-5 design that
            // set wipePerformed=true only AFTER the helper returned would
            // skip the rollback even though RecordingStore was cleared --
            // leaving the player with empty in-memory recordings until a
            // manual F9.
            //
            // Round-6 fix: PrepareForIsolatedBatchFlightBaselineRestore
            // gained an onWipeStart callback invoked IMMEDIATELY before
            // the first destructive reset. The runner sets wipePerformed=true
            // inside the callback so the flag flips at the actual
            // destructive boundary. A throw at-or-after that boundary
            // (including a partial-helper failure) arms the rollback.
            //
            // Models the partial-prep-failure path: player has live
            // data, batch starts (snapshot captured), test layers a
            // mutation, prep helper runs, RecordingStore wipe succeeds,
            // a later reset throws.
            var live = RecordingStore.CreateRecordingFromFlightData(MakePoints(3), "PreBatchLive");
            Assert.NotNull(live);
            RecordingStore.AddRecordingWithTreeForTesting(live);

            // Step 1: batch capture snapshots the player's pre-batch state.
            var batchStartSnapshot = RecordingStoreTestSnapshot.Capture();

            RecordingStore.ApplicationIsPlayingForTesting = () => true;

            // Step 2: a test runs and layers a synthetic mutation.
            var synthetic = RecordingStore.CreateRecordingFromFlightData(MakePoints(2), "TestMutation");
            Assert.NotNull(synthetic);
            RecordingStore.AddRecordingWithTreeForTesting(synthetic);
            Assert.Equal(2, RecordingStore.CommittedRecordings.Count);

            // Step 3: restore runs the real prep helper: onWipeStart fires
            // (arms wipePerformed) before the RecordingStore reset. A later
            // reset throwing inside the helper cannot be injected headlessly,
            // so the throw is raised right after the helper returns; the arm
            // point it depends on is the helper's own.
            bool restoreCommitted = false;
            bool wipePerformed = false;
            try
            {
                // The real prep helper, wired the way the runner wires it:
                // onWipeStart must fire IMMEDIATELY before the first
                // destructive reset (the round-6 fix point), so the store
                // is still whole when the callback arms the flag.
                bool storeWholeAtArm = false;
                ParsekScenario.PrepareForIsolatedBatchFlightBaselineRestore(
                    onWipeStart: () =>
                    {
                        wipePerformed = true;
                        storeWholeAtArm = RecordingStore.CommittedRecordings.Count == 2;
                    });
                Assert.True(wipePerformed);
                Assert.True(storeWholeAtArm);
                Assert.Empty(RecordingStore.CommittedRecordings);

                // Helper: simulate a later reset (e.g.
                // GroupHierarchyStore.ResetForTesting,
                // CrewReservationManager.ResetReplacementsForTesting,
                // GameStateStore.ResetForTesting, etc.) misbehaving. Any
                // of those throwing after RecordingStore was wiped
                // exposes the round-5 gap: pre-fix, wipePerformed was
                // only set true AFTER the helper returned, so the
                // finally would have taken the no-rollback branch.
                throw new InvalidOperationException(
                    "simulated GroupHierarchyStore.ResetForTesting throw");
            }
            catch (InvalidOperationException) { /* expected */ }
            finally
            {
                // Round-6 contract: rollback fires when wipePerformed is
                // true, regardless of whether the throw happened during
                // the helper or after it. The onWipeStart arm-point makes
                // the partial-helper failure indistinguishable from any
                // other post-wipe failure to this finally.
                if (!restoreCommitted && wipePerformed)
                {
                    batchStartSnapshot.Restore();
                }
            }

            // Pre-fix behavior (round-5): wipePerformed=false (helper
            // never returned), the finally would have taken the
            // no-rollback branch, RecordingStore would now be empty
            // (wiped by the bypass clear, never restored).
            //
            // Post-fix behavior (round-6): wipePerformed=true (set by
            // onWipeStart inside the helper), the finally fires Restore(),
            // RecordingStore is back to BATCH-START (PreBatchLive only).
            // TestMutation is correctly gone -- it was never in the
            // batch-start snapshot.
            Assert.Single(RecordingStore.CommittedRecordings);
            Assert.Equal("PreBatchLive", RecordingStore.CommittedRecordings[0].VesselName);

            AssertRunnerRollbackWiring();
        }

        [Fact]
        public void BatchFlightBaselineRestore_PreWipeFailure_LeavesPostTestMutationsAlone()
        {
            // P2 (round 5) review regression: the previous fix armed the
            // snapshot rollback unconditionally inside RestoreBatchFlightBaselineCore's
            // try/finally. That meant a "no destructive work" failure
            // (ValidateQuicksaveStructure throwing, Activate throwing
            // before its disk swap committed, LoadAndValidateGameForQuickload
            // throwing) STILL rewrote in-memory RecordingStore back to
            // BATCH-START, even though the prep wipe never ran. With
            // post-test mutations layered into RecordingStore, that
            // overwrote the test's forward progress with stale batch-start
            // data, while disk and the other six save-scoped stores stayed
            // at TEST-CURRENT -- a needless desync introduced by the
            // recovery itself.
            //
            // Fix: gate the rollback on a wipePerformed flag that is set
            // ONLY after PrepareForIsolatedBatchFlightBaselineRestore
            // returns. Pre-wipe failures leave RecordingStore at
            // TEST-CURRENT (consistent with the other untouched stores
            // and the resilient-or-rolled-back disk state).
            //
            // Models the pre-wipe failure path: player has live data,
            // batch starts (snapshot captured), test layers a synthetic
            // mutation, restore fails BEFORE the prep wipe.
            var live = RecordingStore.CreateRecordingFromFlightData(MakePoints(3), "PreBatchLive");
            Assert.NotNull(live);
            RecordingStore.AddRecordingWithTreeForTesting(live);

            // Step 1: batch capture snapshots the player's pre-batch state.
            var batchStartSnapshot = RecordingStoreTestSnapshot.Capture();

            RecordingStore.ApplicationIsPlayingForTesting = () => true;

            // Step 2: a test runs and layers a synthetic mutation.
            var synthetic = RecordingStore.CreateRecordingFromFlightData(MakePoints(2), "TestMutation");
            Assert.NotNull(synthetic);
            RecordingStore.AddRecordingWithTreeForTesting(synthetic);
            Assert.Equal(2, RecordingStore.CommittedRecordings.Count);

            // Step 3: restore starts but fails BEFORE reaching the prep
            // helper (e.g. ValidateQuicksaveStructure throwing on a
            // missing/corrupt .sfs, or LoadAndValidateGameForQuickload
            // throwing on a structurally valid but Game-realisation-failing
            // save). The prep helper's onWipeStart callback never fires
            // because the helper itself is never called.
            bool restoreCommitted = false;
            bool wipePerformed = false;
            try
            {
                // Pre-wipe failure: validation throws. The prep helper
                // (which would have invoked onWipeStart -> wipePerformed=true,
                // then RecordingStore.ResetForBatchFlightBaselineRestoreBypassingGuard)
                // is never reached.
                throw new InvalidOperationException(
                    "simulated pre-wipe failure (e.g. ValidateQuicksaveStructure throw)");
#pragma warning disable CS0162 // Unreachable code -- documents the post-validation step we never reach.
                Action onWipeStart = () => wipePerformed = true;
                onWipeStart();
                RecordingStore.ResetForBatchFlightBaselineRestoreBypassingGuard();
#pragma warning restore CS0162
            }
            catch (InvalidOperationException) { /* expected */ }
            finally
            {
                // P2 fix: rollback ONLY runs if wipePerformed is true.
                // wipePerformed=false here (validation threw before wipe).
                if (!restoreCommitted && wipePerformed)
                {
                    batchStartSnapshot.Restore();
                }
            }

            // Pre-fix behavior (before round-5 gate): the finally would
            // have called Restore() unconditionally and CommittedRecordings
            // would now contain ONLY "PreBatchLive" -- the test's
            // "TestMutation" overwritten with batch-start data.
            //
            // Post-fix behavior: the gate keeps the rollback dormant.
            // Both recordings stay; in-memory RecordingStore matches the
            // other untouched save-scoped stores.
            Assert.Equal(2, RecordingStore.CommittedRecordings.Count);
            Assert.Contains(RecordingStore.CommittedRecordings, r => r.VesselName == "PreBatchLive");
            Assert.Contains(RecordingStore.CommittedRecordings, r => r.VesselName == "TestMutation");

            AssertRunnerRollbackWiring();
        }

        [Fact]
        public void RunCoroutineSafely_NestedFailure_DisposesParentRoutine()
        {
            // P1 review regression: RunCoroutineSafely's nested-failure
            // path used to `yield break` after invoking `onFailure`,
            // abandoning the parent `routine` without calling Dispose().
            // C# iterator state machines only run try/finally blocks on
            // explicit Dispose -- not on consumer abandonment. So
            // RestoreBatchFlightBaselineCore's outer try/finally never
            // ran when a nested wait threw, and the snapshot rollback
            // never fired.
            //
            // Fix: wrap RunCoroutineSafely's body in try/finally that
            // disposes `routine` on every exit. This test pins that the
            // parent's finally now runs when a nested coroutine throws.
            bool parentFinallyRan = false;
            IEnumerator nestedThatThrows()
            {
                yield return null;
                throw new InvalidOperationException("nested failure");
            }
            IEnumerator parentWithFinally()
            {
                try
                {
                    yield return nestedThatThrows();
                    // unreachable
                }
                finally
                {
                    parentFinallyRan = true;
                }
            }

            Exception captured = null;
            // Drive the iterator manually -- mirrors how Unity's
            // CoroutineHost calls MoveNext on `RunCoroutineSafely`'s
            // returned enumerator.
            var safe = Parsek.InGameTests.InGameTestRunner.RunCoroutineSafely(
                parentWithFinally(), ex => captured = ex);
            DriveCoroutineToCompletion(safe);

            Assert.NotNull(captured);
            Assert.Equal("nested failure", captured.Message);
            Assert.True(parentFinallyRan,
                "RunCoroutineSafely must dispose the parent iterator on nested-failure abandon so its try/finally runs");
        }

        [Fact]
        public void RunCoroutineSafely_SynchronousFailure_DisposesParentRoutine()
        {
            // Sibling coverage: when MoveNext on the parent throws (not
            // inside a yielded nested coroutine, but in the parent's own
            // body before the next yield), the iterator state machine's
            // own throw-unwind already runs its try/finally. But
            // RunCoroutineSafely also calls Dispose explicitly via the
            // try/finally wrapper -- this test pins that the explicit
            // Dispose is idempotent (no double-finally) on the
            // synchronous-throw path.
            int parentFinallyCount = 0;
            IEnumerator parentThatThrows()
            {
                try
                {
                    yield return null;
                    throw new InvalidOperationException("parent throws synchronously");
                }
                finally
                {
                    parentFinallyCount++;
                }
            }

            Exception captured = null;
            var safe = Parsek.InGameTests.InGameTestRunner.RunCoroutineSafely(
                parentThatThrows(), ex => captured = ex);
            DriveCoroutineToCompletion(safe);

            Assert.NotNull(captured);
            Assert.Equal("parent throws synchronously", captured.Message);
            Assert.Equal(1, parentFinallyCount);
        }

        [Fact]
        public void RunCoroutineSafely_NestedFailure_DisposesUsingBlockInsideParent()
        {
            // Round-3 P3 review: RestoreBatchFlightBaselineCore wraps the
            // staging-dir activation in `using (var stagedSnapshot = ...)`.
            // When a nested wait throws AFTER the using block has exited
            // (the using's Dispose has already run), the iterator state
            // machine is suspended at the post-using yield and the parent's
            // try/finally is still in scope. RunCoroutineSafely's
            // disposal of the parent must unwind that try/finally without
            // re-disposing the already-disposed staging snapshot.
            //
            // This test models a parent iterator that uses an IDisposable
            // inside the try, exits the using before yielding, then yields
            // a nested coroutine that throws. The using's Dispose must
            // have run exactly once (during normal flow), and the
            // parent's outer try/finally must run exactly once (during
            // the parent-iterator disposal triggered by RunCoroutineSafely).
            int usingDisposeCount = 0;
            int parentFinallyCount = 0;
            IEnumerator parentWithUsingAndYieldedThrow()
            {
                try
                {
                    using (var disposable = new TestDisposable(() => usingDisposeCount++))
                    {
                        // No-op inside using -- exits immediately.
                    }
                    // using has Disposed by now. Yield a nested-throwing.
                    yield return ThrowAfterOneTick();
                }
                finally
                {
                    parentFinallyCount++;
                }
            }

            Exception captured = null;
            var safe = Parsek.InGameTests.InGameTestRunner.RunCoroutineSafely(
                parentWithUsingAndYieldedThrow(), ex => captured = ex);
            DriveCoroutineToCompletion(safe);

            Assert.NotNull(captured);
            Assert.Equal(1, usingDisposeCount);    // using ran exactly once
            Assert.Equal(1, parentFinallyCount);   // parent finally ran exactly once
        }

        private static IEnumerator ThrowAfterOneTick()
        {
            yield return null;
            throw new InvalidOperationException("nested failure after one tick");
        }

        private sealed class TestDisposable : IDisposable
        {
            private readonly Action onDispose;
            public TestDisposable(Action onDispose) { this.onDispose = onDispose; }
            public void Dispose() => onDispose?.Invoke();
        }

        [Fact]
        public void RunCoroutineSafely_NaturalCompletion_DisposesParentRoutine()
        {
            // When the parent completes naturally (no failure), Dispose
            // is still called. For a compiler-generated iterator that
            // ran to completion, Dispose is a no-op, but the call is
            // still well-defined. Pins idempotency on the success path.
            int parentFinallyCount = 0;
            IEnumerator parentThatCompletes()
            {
                try
                {
                    yield return null;
                    yield return null;
                }
                finally
                {
                    parentFinallyCount++;
                }
            }

            Exception captured = null;
            var safe = Parsek.InGameTests.InGameTestRunner.RunCoroutineSafely(
                parentThatCompletes(), ex => captured = ex);
            DriveCoroutineToCompletion(safe);

            Assert.Null(captured);
            Assert.Equal(1, parentFinallyCount);
        }

        private static void DriveCoroutineToCompletion(IEnumerator routine)
        {
            // Simple driver: walk MoveNext until exhausted. Nested
            // IEnumerator yields are not recursively expanded -- that
            // matches Unity's coroutine host (sub-coroutines have to be
            // explicitly StartCoroutine'd). RunCoroutineSafely yields
            // the recursive RunCoroutineSafely directly, so this driver
            // walks both levels correctly.
            var stack = new Stack<IEnumerator>();
            stack.Push(routine);
            while (stack.Count > 0)
            {
                var top = stack.Peek();
                if (top.MoveNext())
                {
                    if (top.Current is IEnumerator nested)
                        stack.Push(nested);
                }
                else
                {
                    stack.Pop();
                }
            }
        }

        [Fact]
        public void BatchFlightBaselineRestore_FailedQuickload_SnapshotRollbackRecoversLiveData()
        {
            // P1 review regression: the runner's RestoreBatchFlightBaselineCore
            // wraps the bypass wipe + TriggerQuickload + WaitForFlightReady
            // sequence in try/finally with a pre-wipe RecordingStoreTestSnapshot
            // that gets restored when restoreCommitted=false. This test models
            // that recovery path end-to-end without needing a Unity scene:
            //   1. Inject the player's "live" recording.
            //   2. Capture a snapshot (what the runner does first).
            //   3. Run the bypass wipe (simulates the runner's prep step).
            //   4. Quickload "fails" (simulated by NOT touching disk).
            //   5. snapshot.Restore() in the finally (the runner's rollback).
            // After step 5 the player's live recording must be back exactly
            // as it was, even though play mode was active and the bypass
            // wipe ran. Without the fail-closed pattern in PR #805, step 4's
            // failure would leave the player with an empty RecordingStore.
            var live = RecordingStore.CreateRecordingFromFlightData(MakePoints(3), "PreCrashLive");
            Assert.NotNull(live);
            RecordingStore.AddRecordingWithTreeForTesting(live);
            int liveTreeCount = RecordingStore.CommittedTrees.Count;
            Assert.Single(RecordingStore.CommittedRecordings);

            RecordingStore.ApplicationIsPlayingForTesting = () => true;

            // Step 2: pre-wipe snapshot (what the runner captures).
            var preWipeSnapshot = RecordingStoreTestSnapshot.Capture();
            bool restoreCommitted = false;
            try
            {
                // Step 3: bypass wipe (the runner's
                // PrepareForIsolatedBatchFlightBaselineRestore).
                RecordingStore.ResetForBatchFlightBaselineRestoreBypassingGuard();
                Assert.Empty(RecordingStore.CommittedRecordings);

                // Step 4: simulate a TriggerQuickload throw / WaitForFlightReady
                // timeout. We never set restoreCommitted=true.
                throw new InvalidOperationException("simulated TriggerQuickload skip");
            }
            catch (InvalidOperationException)
            {
                // Caught for the test (the runner's RunCoroutineSafely catches
                // for the same reason in production).
            }
            finally
            {
                if (!restoreCommitted)
                {
                    preWipeSnapshot.Restore();
                }
            }

            // Player's live recording back, in the exact same shape.
            Assert.Single(RecordingStore.CommittedRecordings);
            Assert.Equal("PreCrashLive", RecordingStore.CommittedRecordings[0].VesselName);
            Assert.Equal(liveTreeCount, RecordingStore.CommittedTrees.Count);

            AssertRunnerRollbackWiring();
        }

        /// <summary>
        /// The in-game runner's RestoreBatchFlightBaselineCore is not reachable
        /// headlessly, so the three BatchFlightBaselineRestore cells above pin
        /// its wiring by source: the prep helper's onWipeStart arms
        /// wipePerformed, the finally rolls back only when the wipe ran and the
        /// restore did not commit, and the restore commits only after the
        /// quickload's flight-ready wait.
        /// </summary>
        private static void AssertRunnerRollbackWiring()
        {
            string root = OptimizerRepeatPassSweepTests.RepoRoot();
            string text = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(
                root, "Source", "Parsek", "InGameTests", "InGameTestRunner.cs"))).Replace("\r\n", "\n");
            int prep = text.IndexOf(
                "onWipeStart: () => wipePerformed = true);", StringComparison.Ordinal);
            Assert.True(prep >= 0, "runner no longer arms wipePerformed from onWipeStart");
            int ready = text.IndexOf(
                "Helpers.QuickloadResumeHelpers.WaitForFlightReady(", prep, StringComparison.Ordinal);
            int committed = text.IndexOf("restoreCommitted = true;", prep, StringComparison.Ordinal);
            int gate = text.IndexOf(
                "if (!restoreCommitted && wipePerformed && preWipeSnapshot != null)",
                StringComparison.Ordinal);
            Assert.True(ready > prep, "runner no longer waits for flight-ready after the prep wipe");
            Assert.True(committed > ready, "runner commits the restore before the flight-ready wait");
            Assert.True(gate > committed, "runner rollback is no longer gated on the wipe");
            int rollback = text.IndexOf("preWipeSnapshot.Restore();", gate, StringComparison.Ordinal);
            Assert.True(rollback > gate && rollback - gate < 200,
                "runner rollback no longer restores the pre-wipe snapshot");
            Assert.Equal(rollback, text.IndexOf("preWipeSnapshot.Restore();", StringComparison.Ordinal));
        }

        [Fact]
        public void Snapshot_GuardStillBlocksDirectReset_AfterRestore()
        {
            // End-to-end: even if the test correctly snapshot/restored its work, a
            // stray call to ResetForTesting() AFTER the restore (still in play mode)
            // must still throw — the live data is back, the guard must protect it.
            var live = RecordingStore.CreateRecordingFromFlightData(MakePoints(3), "PostRestoreLive");
            Assert.NotNull(live);
            RecordingStore.AddRecordingWithTreeForTesting(live);

            var snapshot = RecordingStoreTestSnapshot.Capture();
            var synth = RecordingStore.CreateRecordingFromFlightData(MakePoints(2), "Synth");
            Assert.NotNull(synth);
            RecordingStore.AddRecordingWithTreeForTesting(synth);
            snapshot.Restore();

            RecordingStore.ApplicationIsPlayingForTesting = () => true;

            Assert.Throws<InvalidOperationException>(() => RecordingStore.ResetForTesting());
            Assert.Single(RecordingStore.CommittedRecordings);
            Assert.Equal("PostRestoreLive", RecordingStore.CommittedRecordings[0].VesselName);
        }
        [Fact]
        public void SnapshotRestore_RaisesRemovalNotifications_ForEveryShiftedSlot()
        {
            // The in-game runner restores in FLIGHT with ghosts alive; index-keyed live state
            // mirrors the committed list by position, so a restore that rewrites the list
            // must raise the removal seam for every slot it drops (audit R12).
            var a = RecordingStore.CreateRecordingFromFlightData(MakePoints(3), "LiveA");
            var b = RecordingStore.CreateRecordingFromFlightData(MakePoints(3), "LiveB");
            RecordingStore.AddRecordingWithTreeForTesting(a);
            RecordingStore.AddRecordingWithTreeForTesting(b);
            var snapshot = RecordingStoreTestSnapshot.Capture();

            var synth1 = RecordingStore.CreateRecordingFromFlightData(MakePoints(2), "Synth1");
            var synth2 = RecordingStore.CreateRecordingFromFlightData(MakePoints(2), "Synth2");
            RecordingStore.AddRecordingWithTreeForTesting(synth1);
            RecordingStore.AddRecordingWithTreeForTesting(synth2);

            var removing = new List<KeyValuePair<int, string>>();
            var removed = new List<int>();
            Action<int, Recording> onRemoving = (i, r) => removing.Add(new KeyValuePair<int, string>(i, r.VesselName));
            Action<int, Recording, Recording> onRemoved = (i, r, into) => removed.Add(i);
            RecordingStore.CommittedRecordingRemoving += onRemoving;
            RecordingStore.CommittedRecordingRemoved += onRemoved;
            try
            {
                snapshot.Restore();
            }
            finally
            {
                RecordingStore.CommittedRecordingRemoving -= onRemoving;
                RecordingStore.CommittedRecordingRemoved -= onRemoved;
            }

            // Only the test's own tail leaves, top-down; the live prefix is untouched.
            Assert.Equal(2, removing.Count);
            Assert.Equal(3, removing[0].Key);
            Assert.Equal("Synth2", removing[0].Value);
            Assert.Equal(2, removing[1].Key);
            Assert.Equal("Synth1", removing[1].Value);
            Assert.Equal(new[] { 3, 2 }, removed.ToArray());
            Assert.Equal(2, RecordingStore.CommittedRecordings.Count);
            Assert.Same(a, RecordingStore.CommittedRecordings[0]);
            Assert.Same(b, RecordingStore.CommittedRecordings[1]);
        }

        [Fact]
        public void SnapshotRestore_TestRemovedALiveRecording_NotifiesFromTheFirstDifferingSlot()
        {
            var a = RecordingStore.CreateRecordingFromFlightData(MakePoints(3), "LiveA");
            var b = RecordingStore.CreateRecordingFromFlightData(MakePoints(3), "LiveB");
            var c = RecordingStore.CreateRecordingFromFlightData(MakePoints(3), "LiveC");
            RecordingStore.AddRecordingWithTreeForTesting(a);
            RecordingStore.AddRecordingWithTreeForTesting(b);
            RecordingStore.AddRecordingWithTreeForTesting(c);
            var snapshot = RecordingStoreTestSnapshot.Capture();
            RecordingStore.RemoveCommittedById(b.RecordingId);
            Assert.Equal(2, RecordingStore.CommittedRecordings.Count);

            var removingIdx = new List<int>();
            Action<int, Recording> onRemoving = (i, r) => removingIdx.Add(i);
            RecordingStore.CommittedRecordingRemoving += onRemoving;
            try
            {
                snapshot.Restore();
            }
            finally
            {
                RecordingStore.CommittedRecordingRemoving -= onRemoving;
            }

            // Slot 1 now holds C where the snapshot holds B: C leaves with a notification,
            // then B and C are appended back in snapshot order.
            Assert.Equal(new[] { 1 }, removingIdx.ToArray());
            Assert.Same(a, RecordingStore.CommittedRecordings[0]);
            Assert.Same(b, RecordingStore.CommittedRecordings[1]);
            Assert.Same(c, RecordingStore.CommittedRecordings[2]);
        }

        [Fact]
        public void CommonCommittedPrefixLength_ComparesReferencesNotIds()
        {
            var a = new Recording { RecordingId = "a" };
            var b = new Recording { RecordingId = "b" };
            var bClone = new Recording { RecordingId = "b" };
            Assert.Equal(0, RecordingStore.CommonCommittedPrefixLength(null, new List<Recording> { a }));
            Assert.Equal(1, RecordingStore.CommonCommittedPrefixLength(
                new List<Recording> { a, bClone }, new List<Recording> { a, b }));
            Assert.Equal(2, RecordingStore.CommonCommittedPrefixLength(
                new List<Recording> { a, b }, new List<Recording> { a, b, bClone }));
        }
    }
}
