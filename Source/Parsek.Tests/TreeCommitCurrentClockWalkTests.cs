using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// TREE-COMMIT-WALKS-PAST-THE-CLOCK. The commit walks
    /// (<see cref="LedgerOrchestrator.NotifyLedgerTreeCommitted"/>, used by the merge dialog,
    /// the outside-flight auto-commit, the OnSave safety net and the in-flight commit, and
    /// <see cref="LedgerOrchestrator.OnRecordingCommitted"/>) used to walk the whole ledger,
    /// so with committed rows ahead of the clock (after a rewind) the patch wrote the
    /// end-of-timeline career into KSP. They now cut at the live clock when committed rows
    /// lie ahead of it, keep the full walk when none do, and keep the full walk while OnLoad
    /// runs (the live clock is the pre-load one there).
    /// </summary>
    [Collection("Sequential")]
    public class TreeCommitCurrentClockWalkTests : IDisposable
    {
        private const string Tag = "[LedgerOrchestrator]";
        private const string TreeId = "tree_commit_clock";
        private const string CommitRecId = "rec_commit_clock";
        private const string FutureMilestoneId = "FutureOrbit";
        private readonly List<string> logLines = new List<string>();
        private readonly bool priorStoreSuppress;

        public TreeCommitCurrentClockWalkTests()
        {
            priorStoreSuppress = RecordingStore.SuppressLogging;
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            RecordingStore.SuppressLogging = true;

            RecordingStore.ResetForTesting();
            RecordingSidecarStore.SkipSidecarCurrencyCheckForTesting = true;
            RecordingStore.SaveGameForTesting = null;
            GameStateStore.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            Ledger.ResetForTesting();
            MilestoneStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ParsekScenario.SetOnLoadInProgressForTesting(false);
            SessionSuppressionState.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            KspStatePatcher.SuppressUnityCallsForTesting = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = priorStoreSuppress;
            RecordingStore.ResetForTesting();
            RecordingStore.SaveGameForTesting = null;
            GameStateStore.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            Ledger.ResetForTesting();
            MilestoneStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ParsekScenario.SetOnLoadInProgressForTesting(false);
            SessionSuppressionState.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            KspStatePatcher.ResetForTesting();
        }

        private static TrajectoryPoint PointAt(double ut)
        {
            return new TrajectoryPoint
            {
                ut = ut, altitude = 100.0, bodyName = "Kerbin",
                rotation = Quaternion.identity, velocity = Vector3.zero,
            };
        }

        /// <summary>A committed flight 100-150 with one milestone (960 funds, 1 rep) at 120.</summary>
        private static RecordingTree InstallCommittedFlight()
        {
            var rec = new Recording
            {
                RecordingId = CommitRecId,
                VesselName = "Flea",
                TreeId = TreeId,
                VesselPersistentId = 42,
                MergeState = MergeState.Immutable,
                TerminalStateValue = TerminalState.Landed,
                RecordingFormatVersion = 0,
            };
            rec.Points.Add(PointAt(100.0));
            rec.Points.Add(PointAt(150.0));
            var tree = new RecordingTree
            {
                Id = TreeId,
                TreeName = TreeId,
                RootRecordingId = rec.RecordingId,
                ActiveRecordingId = rec.RecordingId,
            };
            tree.AddOrReplaceRecording(rec);
            RecordingStore.AddCommittedInternal(rec);
            RecordingStore.AddCommittedTreeForTesting(tree);

            var e = new GameStateEvent
            {
                ut = 120.0,
                eventType = GameStateEventType.MilestoneAchieved,
                key = "RecordsSpeed",
                detail = GameStateRecorder.BuildMilestoneDetail(960.0, 1.0f, 0.0),
                recordingId = CommitRecId,
            };
            GameStateStore.AddEvent(ref e);
            return tree;
        }

        /// <summary>The career before the commit: a 10000 funds seed and a committed
        /// milestone (1000 funds, 2 rep) of another flight at <paramref name="otherUT"/>.</summary>
        private static GameAction SeedCareer(double otherUT)
        {
            Ledger.AddAction(new GameAction
            {
                UT = 0.0,
                Type = GameActionType.FundsInitial,
                InitialFunds = 10000f,
            });
            var other = new GameAction
            {
                UT = otherUT,
                Type = GameActionType.MilestoneAchievement,
                MilestoneId = FutureMilestoneId,
                MilestoneFundsAwarded = 1000f,
                MilestoneRepAwarded = 2f,
                RecordingId = "rec_other_flight",
            };
            Ledger.AddAction(other);
            return other;
        }

        private static GameAction FiledMilestone()
        {
            return Ledger.Actions.Single(a =>
                a != null
                && a.Type == GameActionType.MilestoneAchievement
                && a.RecordingId == CommitRecId);
        }

        private bool HasCurrentUtLine(string reason, string cutoff)
        {
            return logLines.Any(l => l.Contains(Tag)
                && l.Contains("Current-UT ledger recalculation: reason=" + reason)
                && l.Contains("cutoffUT=" + cutoff));
        }

        private bool HasFullReplayLine(string reason)
        {
            return logLines.Any(l => l.Contains(Tag)
                && l.Contains("Current-timeline recalc: full replay (cutoffUT=null)")
                && l.Contains("reason=" + reason));
        }

        // MUTATION NOTE: putting the cutoff-less RecalculateAndPatch() back in
        // NotifyLedgerTreeCommitted reds this: the funds read 11960 (the other flight's
        // future 1000 patched in at UT 200) and no current-UT line is written.
        [Fact]
        public void TreeCommit_WithCommittedRowsAheadOfTheClock_WalksToTheClock()
        {
            GameAction future = SeedCareer(500.0);
            var tree = InstallCommittedFlight();
            ParsekScenario.CurrentTimelineUTProviderForTesting = () => 200.0;

            LedgerOrchestrator.NotifyLedgerTreeCommitted(tree);

            // The career at now: seed + this flight's milestone; the other flight's award
            // at UT 500 is still ahead of the clock.
            Assert.Equal(10960.0, LedgerOrchestrator.Funds.GetRunningBalance(), 1);
            Assert.True(HasCurrentUtLine(LedgerOrchestrator.TreeCommitRecalcReason, "200"));
            Assert.False(HasFullReplayLine(LedgerOrchestrator.TreeCommitRecalcReason));

            // The committed future stays committed.
            Assert.Contains(future, Ledger.Actions);

            // The post-walk reconciliation reads derived fields: the filed row was walked,
            // and the row past the cutoff carries the projection walk's value (both are
            // reset to 0 at a walk's start).
            GameAction filed = FiledMilestone();
            Assert.True(filed.Effective);
            Assert.True(filed.EffectiveRep > 0f);
            Assert.True(future.Effective);
            Assert.True(future.EffectiveRep > 0f);
        }

        // The no-future-rows case keeps the walk the commit always ran.
        [Fact]
        public void TreeCommit_WithNoRowsAheadOfTheClock_KeepsTheFullWalk()
        {
            GameAction earlier = SeedCareer(80.0);
            var tree = InstallCommittedFlight();
            ParsekScenario.CurrentTimelineUTProviderForTesting = () => 200.0;

            LedgerOrchestrator.NotifyLedgerTreeCommitted(tree);

            Assert.Equal(11960.0, LedgerOrchestrator.Funds.GetRunningBalance(), 1);
            Assert.True(HasFullReplayLine(LedgerOrchestrator.TreeCommitRecalcReason));
            Assert.False(logLines.Any(l => l.Contains("Current-UT ledger recalculation:")));
            Assert.True(FiledMilestone().EffectiveRep > 0f);
            Assert.True(earlier.EffectiveRep > 0f);

            // Identical to a plain full walk over the same ledger.
            double afterCommit = LedgerOrchestrator.Funds.GetRunningBalance();
            LedgerOrchestrator.RecalculateAndPatch();
            Assert.Equal(afterCommit, LedgerOrchestrator.Funds.GetRunningBalance(), 5);
        }

        private const string PatchLine = "RecalculateAndPatch: drawdown-guard authoritativeReduction=";

        private int PatchCount => logLines.Count(l => l.Contains(Tag) && l.Contains(PatchLine));

        // ONLOAD-COMMIT-WALK-PATCHES-THE-FUTURE. OnLoad: the live clock is the pre-load one, so
        // the commit walks in full for the derived fields the post-walk reconciliation reads and
        // writes nothing into KSP; the load's own walk at the loaded clock is the one patch.
        // MUTATION NOTE: patching from this walk again (RecalculateAndPatch() in the OnLoad
        // branch of RecalculateAndPatchAfterCommit) reds the PatchCount and owed assertions.
        [Fact]
        public void TreeCommit_DuringOnLoad_WalksInFull_AndLeavesTheKspPatchToTheLoadsWalk()
        {
            GameAction future = SeedCareer(500.0);
            var tree = InstallCommittedFlight();
            ParsekScenario.CurrentTimelineUTProviderForTesting = () => 200.0;
            ParsekScenario.SetOnLoadInProgressForTesting(true);

            LedgerOrchestrator.NotifyLedgerTreeCommitted(tree);

            Assert.Equal(11960.0, LedgerOrchestrator.Funds.GetRunningBalance(), 1);
            Assert.Contains(logLines, l => l.Contains(Tag)
                && l.Contains("Commit ledger walk during OnLoad: full walk, KSP state patch left to the load's own walk")
                && l.Contains("reason=" + LedgerOrchestrator.TreeCommitRecalcReason));
            Assert.Contains(logLines, l => l.Contains(Tag)
                && l.Contains("RecalculateAndPatch: deferred KSP state patch (" + LedgerOrchestrator.LoadCommitPatchLeftReason));
            Assert.Equal(0, PatchCount);
            Assert.True(LedgerOrchestrator.IsLoadCommitPatchOwed);
            Assert.False(logLines.Any(l => l.Contains("Current-UT ledger recalculation:")));
            // The commit's bookkeeping reads the walk: the filed row and the future row are walked.
            Assert.True(FiledMilestone().EffectiveRep > 0f);
            Assert.True(future.EffectiveRep > 0f);
        }

        // A rewind adjustment pending with OnLoad running: OnLoad wins, nothing patched.
        [Fact]
        public void TreeCommit_DuringOnLoad_WithARewindAdjustmentPending_PatchesNothing()
        {
            SeedCareer(500.0);
            var tree = InstallCommittedFlight();
            ParsekScenario.CurrentTimelineUTProviderForTesting = () => 200.0;
            ParsekScenario.SetOnLoadInProgressForTesting(true);
            RecordingStore.RewindUTAdjustmentPending = true;

            LedgerOrchestrator.NotifyLedgerTreeCommitted(tree);

            Assert.Equal(0, PatchCount);
            Assert.True(LedgerOrchestrator.IsLoadCommitPatchOwed);
            Assert.Contains(logLines, l => l.Contains("Commit ledger walk during OnLoad")
                && l.Contains("rewindUTAdjustmentPending=True"));
        }

        // The recording-commit walk takes the same route inside OnLoad.
        [Fact]
        public void RecordingCommit_DuringOnLoad_LeavesTheKspPatchToTheLoadsWalk()
        {
            SeedCareer(500.0);
            InstallCommittedFlight();
            ParsekScenario.CurrentTimelineUTProviderForTesting = () => 200.0;
            ParsekScenario.SetOnLoadInProgressForTesting(true);

            bool scienceAdded = false;
            LedgerOrchestrator.OnRecordingCommitted(CommitRecId, 100.0, 150.0, null, ref scienceAdded);

            Assert.Equal(0, PatchCount);
            Assert.True(LedgerOrchestrator.IsLoadCommitPatchOwed);
            Assert.True(FiledMilestone().EffectiveRep > 0f);
        }

        // The fallback: the load stopped between the commit and its own walk (OnLoad threw).
        // The next frame outside OnLoad pays the owed patch once, at the clock.
        [Fact]
        public void OwedPatch_WhenTheLoadsWalkNeverRan_IsPaidOnceAtTheClock()
        {
            GameAction future = SeedCareer(500.0);
            var tree = InstallCommittedFlight();
            ParsekScenario.CurrentTimelineUTProviderForTesting = () => 200.0;
            ParsekScenario.SetOnLoadInProgressForTesting(true);
            LedgerOrchestrator.NotifyLedgerTreeCommitted(tree);
            ParsekScenario.SetOnLoadInProgressForTesting(false);
            Assert.True(LedgerOrchestrator.IsLoadCommitPatchOwed);

            Assert.True(LedgerOrchestrator.ShouldPayOwedLoadCommitPatch(
                LedgerOrchestrator.IsLoadCommitPatchOwed, onLoadInProgress: false,
                rewindUtAdjustmentPending: false, deferredLoadWalkPending: false,
                currenciesLoaded: true, clockReady: true));
            LedgerOrchestrator.PayOwedLoadCommitPatch(200.0, cutoffScene: true);

            Assert.False(LedgerOrchestrator.IsLoadCommitPatchOwed);
            Assert.Equal(10960.0, LedgerOrchestrator.Funds.GetRunningBalance(), 1);
            Assert.True(HasCurrentUtLine(LedgerOrchestrator.OwedLoadCommitPatchReason, "200"));
            Assert.Equal(1, PatchCount);
            Assert.Contains(logLines, l => l.Contains("[WARN]") && l.Contains(Tag)
                && l.Contains("left its KSP state patch to the load's own walk, which did not run"));
            Assert.Contains(future, Ledger.Actions);

            // One-shot.
            LedgerOrchestrator.PayOwedLoadCommitPatch(200.0, cutoffScene: true);
            Assert.Equal(1, PatchCount);
        }

        // A sandbox load's deferred seed walk returns early by design (no currency to seed):
        // the fallback pays the same one patch, but it is a designed path, so Info, never Warn
        // (the log validator reads the WRN surface).
        [Fact]
        public void OwedPatch_WhenTheLoadsWalkSkippedByDesign_IsPaidOnceAndLoggedAtInfo()
        {
            SeedCareer(500.0);
            var tree = InstallCommittedFlight();
            ParsekScenario.CurrentTimelineUTProviderForTesting = () => 200.0;
            ParsekScenario.SetOnLoadInProgressForTesting(true);
            LedgerOrchestrator.NotifyLedgerTreeCommitted(tree);
            ParsekScenario.SetOnLoadInProgressForTesting(false);
            Assert.True(LedgerOrchestrator.IsLoadCommitPatchOwed);

            LedgerOrchestrator.PayOwedLoadCommitPatch(200.0, cutoffScene: true, loadWalkSkippedByDesign: true);

            Assert.False(LedgerOrchestrator.IsLoadCommitPatchOwed);
            Assert.Equal(1, PatchCount);
            Assert.Contains(logLines, l => l.Contains("[INFO]") && l.Contains(Tag)
                && l.Contains("which skipped by design"));
            Assert.DoesNotContain(logLines, l => l.Contains("[WARN]")
                && l.Contains("left its KSP state patch to the load's own walk"));
        }

        [Theory]
        [InlineData(true, false, false, false, true, true, true)]
        [InlineData(false, false, false, false, true, true, false)]
        [InlineData(true, true, false, false, true, true, false)]
        [InlineData(true, false, true, false, true, true, false)]
        [InlineData(true, false, false, true, true, true, false)]
        [InlineData(true, false, false, false, false, true, false)]
        [InlineData(true, false, false, false, true, false, false)]
        public void ShouldPayOwedLoadCommitPatch_OnlyWhenNothingElseWillPatch(
            bool owed, bool onLoad, bool rewindAdjust, bool deferredWalk, bool currencies, bool clock,
            bool expected)
        {
            Assert.Equal(expected, LedgerOrchestrator.ShouldPayOwedLoadCommitPatch(
                owed, onLoad, rewindAdjust, deferredWalk, currencies, clock));
        }

        [Fact]
        public void TreeCommit_WhileRewindUtAdjustmentPending_KeepsTheFullWalk()
        {
            SeedCareer(500.0);
            var tree = InstallCommittedFlight();
            ParsekScenario.CurrentTimelineUTProviderForTesting = () => 200.0;
            RecordingStore.RewindUTAdjustmentPending = true;

            LedgerOrchestrator.NotifyLedgerTreeCommitted(tree);

            Assert.Equal(11960.0, LedgerOrchestrator.Funds.GetRunningBalance(), 1);
            Assert.Contains(logLines, l => l.Contains(Tag)
                && l.Contains("Commit ledger walk: full replay (cutoffUT=null), live clock not trusted")
                && l.Contains("rewindUTAdjustmentPending=True"));
        }

        // MUTATION NOTE: putting the cutoff-less RecalculateAndPatch() back in
        // OnRecordingCommitted reds this the same way.
        [Fact]
        public void RecordingCommit_WithCommittedRowsAheadOfTheClock_WalksToTheClock()
        {
            GameAction future = SeedCareer(500.0);
            InstallCommittedFlight();
            ParsekScenario.CurrentTimelineUTProviderForTesting = () => 200.0;

            bool scienceAdded = false;
            LedgerOrchestrator.OnRecordingCommitted(
                CommitRecId, 100.0, 150.0, null, ref scienceAdded);

            Assert.Equal(10960.0, LedgerOrchestrator.Funds.GetRunningBalance(), 1);
            Assert.True(HasCurrentUtLine(LedgerOrchestrator.RecordingCommitRecalcReason, "200"));
            Assert.Contains(future, Ledger.Actions);
            Assert.True(FiledMilestone().EffectiveRep > 0f);
        }

        // A later clock crossing the committed row reaches it: the cutoff walk deferred
        // the award, it did not drop it.
        [Fact]
        public void TreeCommit_CutoffWalk_LaterWalkPastTheRowCreditsIt()
        {
            SeedCareer(500.0);
            var tree = InstallCommittedFlight();
            ParsekScenario.CurrentTimelineUTProviderForTesting = () => 200.0;

            LedgerOrchestrator.NotifyLedgerTreeCommitted(tree);
            Assert.Equal(10960.0, LedgerOrchestrator.Funds.GetRunningBalance(), 1);

            LedgerOrchestrator.RecalculateAndPatchForCurrentTimelineIfFutureActions(600.0, "test-later");
            Assert.Equal(11960.0, LedgerOrchestrator.Funds.GetRunningBalance(), 1);
        }

        // COMMIT-DURING-LOAD-WALKS-WITH-NO-CUTOFF: an OnLoad commit (the in-session scene-exit
        // fallback) walks in full without patching, and the same OnLoad's in-session ledger
        // recalculation, which runs after it, is the one patch, at the loaded clock.
        [Fact]
        public void CommitDuringInSessionOnLoad_TheLoadsOwnCutoffWalkIsTheOnePatch()
        {
            GameAction future = SeedCareer(500.0);
            var tree = InstallCommittedFlight();
            ParsekScenario.CurrentTimelineUTProviderForTesting = () => 200.0;
            ParsekScenario.SetOnLoadInProgressForTesting(true);

            LedgerOrchestrator.NotifyLedgerTreeCommitted(tree);
            Assert.Equal(11960.0, LedgerOrchestrator.Funds.GetRunningBalance(), 1);
            Assert.Equal(0, PatchCount);
            Assert.True(LedgerOrchestrator.IsLoadCommitPatchOwed);

            bool cutoffUsed = ParsekScenario.RecalculateLedgerForInSessionLoad(
                isRevert: false, loadedScene: GameScenes.SPACECENTER, planetariumReady: true, loadedUT: 200.0);

            Assert.True(cutoffUsed);
            Assert.Equal(10960.0, LedgerOrchestrator.Funds.GetRunningBalance(), 1);
            // The load's walk is the one patch, and it pays what the commit left owed.
            Assert.Equal(1, PatchCount);
            Assert.False(LedgerOrchestrator.IsLoadCommitPatchOwed);
            Assert.Contains(logLines, l => l.Contains(Tag)
                && l.Contains("the KSP state patch an OnLoad commit left owed is this walk's (patched)"));
            Assert.Contains(future, Ledger.Actions);
            Assert.Contains(logLines, l => l.Contains("[Scenario]")
                && l.Contains("useCurrentUtCutoff=True")
                && l.Contains("hasPendingTree=False")
                && l.Contains("hasFutureLedgerActions=True"));
        }

        // The cold-load outside-flight commit: the deferred seed walk (started by the same
        // OnLoad, its body after a yield) cuts at the clock and is the one patch.
        [Fact]
        public void CommitDuringColdOnLoad_TheDeferredSeedWalkIsTheOnePatch()
        {
            SeedCareer(500.0);
            var tree = InstallCommittedFlight();
            ParsekScenario.CurrentTimelineUTProviderForTesting = () => 200.0;
            ParsekScenario.SetOnLoadInProgressForTesting(true);

            LedgerOrchestrator.NotifyLedgerTreeCommitted(tree);
            Assert.Equal(11960.0, LedgerOrchestrator.Funds.GetRunningBalance(), 1);

            Assert.Equal(0, PatchCount);

            ParsekScenario.SetOnLoadInProgressForTesting(false);
            LedgerOrchestrator.RecalculateAndPatchForCurrentTimelineIfFutureActions(200.0, "deferred-seed");

            Assert.Equal(10960.0, LedgerOrchestrator.Funds.GetRunningBalance(), 1);
            Assert.True(HasCurrentUtLine("deferred-seed", "200"));
            Assert.Equal(1, PatchCount);
            Assert.False(LedgerOrchestrator.IsLoadCommitPatchOwed);
        }

        [Theory]
        [InlineData(false, false, true)]
        [InlineData(true, false, false)]
        [InlineData(false, true, false)]
        [InlineData(true, true, false)]
        public void ShouldCommitWalkUseLiveClock_TrustsTheClockOnlyOutsideLoadAndRewindAdjust(
            bool onLoad, bool rewindAdjust, bool expected)
        {
            Assert.Equal(expected,
                LedgerOrchestrator.ShouldCommitWalkUseLiveClock(onLoad, rewindAdjust));
        }
    }
}
