using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// KSC-KIND-ROW-COUNTS-REPEAT-BEFORE-ENRICHMENT (lanes RW-26 / RW-20): after a
    /// Rewind-to-Launch, stock pays a repeated world-first at the KSC. The
    /// <c>MilestoneAchieved</c> row arrives with zero rewards and its recalc is deferred one
    /// frame; stock then fires <c>MilestoneKindAdded</c> for the same node, and that row's
    /// recalc used to run INLINE. The inline walk saw the repeat at 0, the stock pool reference
    /// counted it at effect 0, and once the row was enriched the take-back was never stepped
    /// (Measure steps a take-back only the first time it counts a row), so the payment was
    /// filed as a 38000 leak and the career ended short.
    ///
    /// <para>The cells drive the real KSC door (<see cref="LedgerOrchestrator.OnKscSpending"/>)
    /// with the one-frame host seam, and mirror every walk the door runs onto the pool core the
    /// way <c>KspStatePatcher.PatchFunds</c> does (headless there is no <c>Funding</c>, so the
    /// door's own patch cannot reach <see cref="StockPoolReference.Measure"/>): an inline recalc
    /// is a measured patch BEFORE stock pays, a drained deferred recalc is one AFTER.</para>
    /// </summary>
    [Collection("Sequential")]
    public class LedgerOrchestratorKscKindRowDeferTests : IDisposable
    {
        private const string MilestoneKey = "Sun/Flyby";
        private const float Award = 38000f;

        private readonly List<string> logLines = new List<string>();
        private readonly RecalculationModuleSet modules = new RecalculationModuleSet();
        private readonly MilestonesModule milestones = new MilestonesModule();
        private readonly FundsModule funds = new FundsModule();
        private readonly List<GameAction> ledger = new List<GameAction>();
        private readonly List<Action> deferred = new List<Action>();
        private StockPoolMeasurement lastMeasurement;
        private int adjustmentRowsFiled;

        public LedgerOrchestratorKscKindRowDeferTests()
        {
            // The walk row lines these tests read print only with ledgerTracing on.
            LedgerTrace.ForceEnabledForTesting = true;
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;

            RecordingStore.SuppressLogging = true;
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            KspStatePatcher.AllowNegativeCurrencyProviderForTesting = () => false;
            GameStateStore.SuppressLogging = true;
            GameStateStore.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            RecordingStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            StockPoolReference.ResetForTesting();
            StockShadowTakeBack.ResetForTesting();
            CommittedMilestoneReach.ResetForTesting();
            LedgerHeldWindow.ResetForTesting();

            modules.Register(milestones, RecalculationModuleSet.ModuleTier.FirstTier);
            modules.Register(funds, RecalculationModuleSet.ModuleTier.SecondTier);
        }

        public void Dispose()
        {
            LedgerTrace.ForceEnabledForTesting = false;
            LedgerOrchestrator.ResetForTesting();
            KspStatePatcher.ResetForTesting();
            KspStatePatcher.AllowNegativeCurrencyProviderForTesting = null;
            StockPoolReference.ResetForTesting();
            StockShadowTakeBack.ResetForTesting();
            CommittedMilestoneReach.ResetForTesting();
            LedgerHeldWindow.ResetForTesting();
            RecordingStore.SuppressLogging = false;
            RecordingStore.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            GameStateStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ------------------------------------------------------------------
        // Harness: the pool core the funds patch runs, over a mirror ledger.
        // ------------------------------------------------------------------

        private HashSet<string> IdsInLedger() => new HashSet<string>(
            ledger.Where(a => a != null && !string.IsNullOrEmpty(a.ActionId)).Select(a => a.ActionId),
            StringComparer.Ordinal);

        private double PatchFunds(double now, double live, bool authoritative = false)
        {
            RecalculationEngine.Recalculate(modules, ledger, now);
            var state = StockPoolReference.Funds;
            List<StockPoolRow> rows = StockPoolReference.BuildRows(
                StockPool.Funds, ledger, funds.GetRowEffects(), funds.GetTakeBackDeltas());
            double min = funds.GetProjectionMinBalance();
            StockPoolMeasurement m = StockPoolReference.Measure(
                state, rows, now, live, 0.0, authoritative, 0.01, min, IdsInLedger(), clampAtZero: true);
            if (m.Adjustment != 0.0)
            {
                GameAction row = StockPoolReference.BuildAdjustmentRow(StockPool.Funds, m.Adjustment, now);
                ledger.Add(row);
                m.AdjustmentRow = row;
                adjustmentRowsFiled++;
            }
            KspStatePatcher.EmitTakeBacks(StockPool.Funds, m, ledger);
            double write = m.GapAdopted
                ? live
                : StockPoolReference.ResolveCurrencyWriteTarget(min, funds.GetRunningBalance(), live, false, m.Adjustment);
            StockPoolReference.Commit(state, rows, m, write, 0.0);
            lastMeasurement = m;
            return write;
        }

        private int RecalcsCompleted => logLines.Count(l =>
            l.Contains("[RecalcEngine]") && l.Contains("Recalculate complete"));

        private int LiveEventDecisions => logLines.Count(l =>
            l.Contains("Live-event recalc decision: reason=ksc-spending"));

        private static GameAction Milestone(string actionId, double ut, long cseq, float f) => new GameAction
        {
            ActionId = actionId, UT = ut, CaptureSequence = cseq, Type = GameActionType.MilestoneAchievement,
            MilestoneId = MilestoneKey, MilestoneFundsAwarded = f,
        };

        private GameAction GlobalMilestoneRow() => Ledger.Actions.LastOrDefault(a =>
            a != null && a.Type == GameActionType.MilestoneAchievement && a.MilestoneId == MilestoneKey);

        // ------------------------------------------------------------------
        // Cells
        // ------------------------------------------------------------------

        // MUTATION NOTE: removing the unenriched-milestone clause from ScheduleKscSpendingRecalc
        // reds this cell: the kind row's recalc runs inline, the mirrored patch counts the repeat
        // at 0 before stock pays, and after enrichment the 38000 is a kept leak with an
        // adjustment row instead of a take-back.
        [Fact]
        public void KindRowAfterAnUnenrichedRepeat_DefersItsRecalc_SoTheRepeatIsTakenBack()
        {
            // The committed timeline credited Sun/Flyby at UT 100 (captured 10); a rewind to
            // UT 50 (break at capture high water 10) re-baselined stock on the seed.
            StockShadowTakeBack.SetEligibleFromForTesting(1);
            StockShadowTakeBack.AddBreakForTesting(10, 50, "PlainRewind");
            ledger.Add(new GameAction { ActionId = "seedF", UT = 0, Type = GameActionType.FundsInitial, InitialFunds = 1000f });
            ledger.Add(Milestone("a", 100, 10, Award));
            Assert.Equal(1000.0, PatchFunds(50, 1000, authoritative: true), 6);

            LedgerOrchestrator.DeferOneFrameForTesting = a => deferred.Add(a);
            int decisionsBefore = LiveEventDecisions;

            // Stock completes the node again at the KSC: zero rewards first...
            LedgerOrchestrator.OnKscSpending(new GameStateEvent
            {
                ut = 120.0,
                eventType = GameStateEventType.MilestoneAchieved,
                key = MilestoneKey,
                detail = GameStateRecorder.BuildMilestoneDetail(0.0, 0f, 0.0),
            });
            GameAction repeat = Milestone("b", 120, 20, 0f);
            ledger.Add(repeat);
            Assert.Equal(1, LedgerOrchestrator.CountUnenrichedMilestoneRows());

            // ...then the node's crew kind, still before AwardProgressStandard.
            LedgerOrchestrator.OnKscSpending(
                GameStateRecorder.BuildMilestoneKindEvent(120.0, MilestoneKey, MilestoneNodeDetails.Unmanned));
            Assert.NotNull(Ledger.Actions.LastOrDefault(a => a.Type == GameActionType.MilestoneKindAchieved));

            // Every walk the door ran inline is a measured patch before stock paid.
            int inlineRecalcs = LiveEventDecisions - decisionsBefore;
            for (int i = 0; i < inlineRecalcs; i++)
                PatchFunds(120, 1000);
            int deferredBeforeDrain = deferred.Count;

            // AwardProgressStandard: stock pays, the row is enriched.
            GlobalMilestoneRow().MilestoneFundsAwarded = Award;
            repeat.MilestoneFundsAwarded = Award;
            Assert.False(LedgerOrchestrator.HasUnenrichedMilestoneRow());

            // The next frame: each deferred recalc runs, then its patch measures.
            var queue = new List<Action>(deferred);
            deferred.Clear();
            int deferredDecisions = 0;
            int deferredRecalcs = 0;
            foreach (Action action in queue)
            {
                int recalcsAtStart = RecalcsCompleted;
                int decisionsAtStart = LiveEventDecisions;
                action();
                deferredRecalcs += RecalcsCompleted - recalcsAtStart;
                deferredDecisions += LiveEventDecisions - decisionsAtStart;
                PatchFunds(130, 1000 + Award);
            }

            // The money first: taken back once, nothing read as a leak.
            Assert.True(StockPoolReference.Funds.TakenBack.TryGetValue("b", out double takenBack));
            Assert.Equal((double)Award, takenBack, 6);
            Assert.Equal(0.0, lastMeasurement.Leak, 6);
            Assert.False(lastMeasurement.LeakKept);
            Assert.Equal(0, adjustmentRowsFiled);
            Assert.Contains(logLines, l => l.Contains("[" + StockShadowTakeBack.Tag + "]")
                && l.Contains("Took back 38000 Funds stock paid again for milestone 'Sun/Flyby'"));
            Assert.DoesNotContain(logLines, l => l.Contains("filed StockPoolAdjustment"));

            // And the schedule that made it so: nothing inline, both recalcs ran after the award.
            Assert.Equal(0, inlineRecalcs);
            Assert.Equal(2, deferredBeforeDrain);
            Assert.Equal(2, deferredDecisions);
            Assert.True(deferredRecalcs >= 1);
            Assert.Contains(logLines, l => l.Contains("[LedgerOrchestrator]")
                && l.Contains("OnKscSpending: deferring the recalc one frame for MilestoneKindAchieved")
                && l.Contains("1 milestone row(s) still await their reward"));
        }

        // No behavior change when nothing awaits enrichment: the kind row still recalculates
        // inline through the same host-aware path.
        [Fact]
        public void KindRowWithNoUnenrichedMilestone_StillRecalculatesInline()
        {
            Ledger.AddAction(new GameAction
            {
                Type = GameActionType.MilestoneAchievement,
                UT = 100.0,
                MilestoneId = MilestoneKey,
                MilestoneFundsAwarded = Award,
            });
            Assert.False(LedgerOrchestrator.HasUnenrichedMilestoneRow());

            LedgerOrchestrator.DeferOneFrameForTesting = a => deferred.Add(a);
            int recalcsBefore = RecalcsCompleted;

            LedgerOrchestrator.OnKscSpending(
                GameStateRecorder.BuildMilestoneKindEvent(120.0, MilestoneKey, MilestoneNodeDetails.Manned));

            Assert.Empty(deferred);
            Assert.Equal(1, RecalcsCompleted - recalcsBefore);
            Assert.DoesNotContain(logLines, l => l.Contains("OnKscSpending: deferring the recalc one frame"));
        }

        [Fact]
        public void ShouldDeferKscRecalcForUnenrichedMilestone_NeedsAHostAndAPendingRow()
        {
            Assert.True(LedgerOrchestrator.ShouldDeferKscRecalcForUnenrichedMilestone(true, 1));
            Assert.True(LedgerOrchestrator.ShouldDeferKscRecalcForUnenrichedMilestone(true, 3));
            Assert.False(LedgerOrchestrator.ShouldDeferKscRecalcForUnenrichedMilestone(true, 0));
            Assert.False(LedgerOrchestrator.ShouldDeferKscRecalcForUnenrichedMilestone(false, 1));
            Assert.False(LedgerOrchestrator.ShouldDeferKscRecalcForUnenrichedMilestone(false, 0));
        }

        // The defer never re-arms: the deferred action recalculates even when the pending row
        // is never enriched (a milestone that genuinely awards nothing), so the recalc is late
        // by one frame, never lost.
        [Fact]
        public void PendingRowNeverEnriched_DeferredRecalcStillRuns_AndDoesNotReArm()
        {
            Ledger.AddAction(new GameAction
            {
                Type = GameActionType.MilestoneAchievement,
                UT = 500.0,
                MilestoneId = "Kerbin/ZeroAward",
            });
            LedgerOrchestrator.DeferOneFrameForTesting = a => deferred.Add(a);
            int recalcsBefore = RecalcsCompleted;

            LedgerOrchestrator.OnKscSpending(new GameStateEvent
            {
                ut = 500.0,
                eventType = GameStateEventType.TechResearched,
                key = "basicRocketry",
                detail = "cost=5"
            });

            Assert.Single(deferred);
            Assert.Equal(0, RecalcsCompleted - recalcsBefore);
            Assert.Contains(logLines, l =>
                l.Contains("OnKscSpending: deferring the recalc one frame for ")
                && l.Contains("1 milestone row(s) still await their reward"));

            Action action = deferred[0];
            deferred.Clear();
            action();

            Assert.Equal(1, RecalcsCompleted - recalcsBefore);
            Assert.Empty(deferred);
            Assert.True(LedgerOrchestrator.HasUnenrichedMilestoneRow());
        }

        // Inside a rewind's lead window the KSC row is re-dated to HeldThroughUT (its real time
        // kept as the capture moment) while the KSC event carries the real time: the match must
        // read the capture moment, or the kind row's recalc runs inline again.
        // MUTATION NOTE: comparing action.UT instead of LedgerHeldWindow.CaptureMomentUT reds it.
        [Fact]
        public void KindRow_InsideTheRewindHeldWindow_StillWaitsForTheReDatedMilestoneRow()
        {
            LedgerHeldWindow.SetForTesting(200.0);
            LedgerOrchestrator.DeferOneFrameForTesting = a => deferred.Add(a);
            int decisionsBefore = LiveEventDecisions;

            LedgerOrchestrator.OnKscSpending(new GameStateEvent
            {
                ut = 120.0,
                eventType = GameStateEventType.MilestoneAchieved,
                key = MilestoneKey,
                detail = GameStateRecorder.BuildMilestoneDetail(0.0, 0f, 0.0),
            });
            GameAction row = GlobalMilestoneRow();
            Assert.NotNull(row);
            Assert.Equal(200.0, row.UT, 6);
            Assert.Equal(120.0, LedgerHeldWindow.CaptureMomentUT(row), 6);

            LedgerOrchestrator.OnKscSpending(
                GameStateRecorder.BuildMilestoneKindEvent(120.0, MilestoneKey, MilestoneNodeDetails.Unmanned));

            Assert.Equal(0, LiveEventDecisions - decisionsBefore);
            Assert.Equal(2, deferred.Count);
            Assert.Contains(logLines, l => l.Contains("OnKscSpending: deferring the recalc one frame for MilestoneKindAchieved")
                && l.Contains("1 milestone row(s) still await their reward"));
        }

        // An OLD all-zero milestone row (one that genuinely paid nothing, long ago) does not
        // hold later KSC recalcs: only the node stock is completing at the event's UT counts.
        [Fact]
        public void OldZeroRewardMilestone_DoesNotDeferALaterKscRecalc()
        {
            Ledger.AddAction(new GameAction
            {
                Type = GameActionType.MilestoneAchievement,
                UT = 100.0,
                MilestoneId = "Kerbin/ZeroAward",
            });
            Assert.True(LedgerOrchestrator.HasUnenrichedMilestoneRow());
            Assert.Equal(0, LedgerOrchestrator.CountUnenrichedMilestoneRowsAt(
                500.0, LedgerOrchestrator.UnenrichedMilestoneSameEventToleranceSeconds));
            LedgerOrchestrator.DeferOneFrameForTesting = a => deferred.Add(a);
            int recalcsBefore = RecalcsCompleted;

            LedgerOrchestrator.OnKscSpending(new GameStateEvent
            {
                ut = 500.0,
                eventType = GameStateEventType.TechResearched,
                key = "basicRocketry",
                detail = "cost=5"
            });

            Assert.Empty(deferred);
            Assert.Equal(1, RecalcsCompleted - recalcsBefore);
            Assert.DoesNotContain(logLines, l => l.Contains("still await their reward"));
        }
    }
}
