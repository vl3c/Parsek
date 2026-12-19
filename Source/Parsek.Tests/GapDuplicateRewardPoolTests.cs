using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Owner ruling 8 (2026-12-18): when the uninstall gap repeats a result a committed timeline
    /// row has, the timeline's version counts. These cells drive the real walk
    /// (<see cref="RecalculationEngine.Recalculate"/>) and the real stock pool reference
    /// (<see cref="StockPoolReference.Measure"/> / <c>Commit</c>) the way
    /// <c>KspStatePatcher.PatchFunds</c> composes them, through the reinstall load (the gap
    /// load's first patch is measured, never authoritative, risk R2), and pin what a
    /// duplicate reward does to the funds pool:
    /// <list type="bullet">
    /// <item>(a) the committed row is dated inside the gap (after the last Parsek save, before
    /// the reinstall): it was counted as a committed future row (not walked) by the last
    /// patch before the gap, so when the reinstall walk dispatches it the reference does not
    /// step it (stock did not apply it, the write does), and the gap's copy, which stock did
    /// pay, reads as a leak. Both pay: the owner's expectation that it nets out does not hold.</item>
    /// <item>(b) the committed row is dated after the reinstall: the gap's copy is kept as the
    /// leak at the reinstall, and the committed row pays again when the clock crosses it.</item>
    /// </list>
    /// The fix files a Parsek-authored adjustment at the reinstall that removes the gap
    /// copy's reward (<see cref="UninstallGapTakeover.BuildDuplicateRemovalRows"/>): it is never
    /// stepped as a stock payment, so it reaches the pool through the write.
    /// </summary>
    [Collection("Sequential")]
    public class GapDuplicateRewardPoolTests : IDisposable
    {
        private readonly RecalculationModuleSet modules = new RecalculationModuleSet();
        private readonly List<string> logLines = new List<string>();
        private readonly List<GameAction> ledger = new List<GameAction>();
        private readonly FundsModule funds = new FundsModule();
        private readonly ScienceModule science = new ScienceModule();
        private readonly ReputationModule reputation = new ReputationModule();
        private readonly MilestonesModule milestones = new MilestonesModule();
        private readonly ContractsModule contracts = new ContractsModule();

        private const double Base = 10000.0;
        private const float Reward = 2000f;
        private const double LastSaveUT = 300.0;
        private const double GapEarnUT = 400.0;
        private const double ResumeUT = 500.0;

        public GapDuplicateRewardPoolTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            KspStatePatcher.AllowNegativeCurrencyProviderForTesting = () => false;
            StockPoolReference.ResetForTesting();
            Ledger.ResetForTesting();
            modules.Register(science, RecalculationModuleSet.ModuleTier.FirstTier);
            modules.Register(milestones, RecalculationModuleSet.ModuleTier.FirstTier);
            modules.Register(contracts, RecalculationModuleSet.ModuleTier.FirstTier);
            modules.Register(funds, RecalculationModuleSet.ModuleTier.SecondTier);
            modules.Register(reputation, RecalculationModuleSet.ModuleTier.SecondTier);
        }

        public void Dispose()
        {
            KspStatePatcher.AllowNegativeCurrencyProviderForTesting = null;
            StockPoolReference.ResetForTesting();
            Ledger.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ------------------------------------------------------------------ harness

        private HashSet<string> IdsInLedger() => new HashSet<string>(
            ledger.Where(a => a != null && !string.IsNullOrEmpty(a.ActionId)).Select(a => a.ActionId),
            StringComparer.Ordinal);

        /// <summary>The funds patch's composition (as in ReFlyDiscardPoolReferenceTests).</summary>
        private double PatchFunds(double now, double live)
        {
            RecalculationEngine.Recalculate(modules, ledger.ToList(), now);
            var state = StockPoolReference.Funds;
            List<StockPoolRow> rows = StockPoolReference.BuildRows(StockPool.Funds, ledger, funds.GetRowEffects());
            double min = funds.GetProjectionMinBalance();
            StockPoolMeasurement m = StockPoolReference.Measure(
                state, rows, now, live, 0.0, false, 0.01, min, IdsInLedger(), clampAtZero: true);
            if (m.Adjustment != 0.0)
            {
                GameAction row = StockPoolReference.BuildAdjustmentRow(StockPool.Funds, m.Adjustment, now);
                ledger.Add(row);
                m.AdjustmentRow = row;
            }
            double write = m.GapAdopted
                ? live
                : StockPoolReference.ResolveCurrencyWriteTarget(min, funds.GetRunningBalance(), live, false, m.Adjustment);
            StockPoolReference.Commit(state, rows, m, write, 0.0);
            return write;
        }

        private static GameAction CommittedMilestone(double ut)
        {
            return new GameAction
            {
                ActionId = "ms-committed", UT = ut, Type = GameActionType.MilestoneAchievement,
                MilestoneId = "Mun/Landing", RecordingId = "rec-committed", MilestoneFundsAwarded = Reward,
            };
        }

        private static GapTakeoverRecord Gap() => new GapTakeoverRecord("gap_r8", ResumeUT, LastSaveUT);

        /// <summary>
        /// The career up to the last Parsek save: the seed, and a committed milestone row dated
        /// at <paramref name="committedUT"/> ahead of the clock. Returns the pool then.
        /// </summary>
        private double PlayUpToTheLastSave(double committedUT)
        {
            ledger.Add(new GameAction { ActionId = "seedF", UT = 0, Type = GameActionType.FundsInitial, InitialFunds = (float)Base });
            Assert.Equal(Base, PatchFunds(10, Base), 6);
            ledger.Add(CommittedMilestone(committedUT));
            Assert.Equal(Base, PatchFunds(LastSaveUT, Base), 6);
            return Base;
        }

        private void FileRemoval(GapTakeoverRecord gap)
        {
            var rewards = new List<UninstallGapTakeover.DuplicateReward>
            {
                new UninstallGapTakeover.DuplicateReward
                {
                    Category = GapTakeoverRecord.Milestones, Identity = "Mun/Landing", Funds = Reward,
                },
            };
            foreach (GameAction row in UninstallGapTakeover.BuildDuplicateRemovalRows(gap, rewards, null))
            {
                row.ParsekAuthored = true;
                ledger.Add(row);
            }
        }

        // ------------------------------------------------------------------ (a)

        // catches: a committed reward dated inside the gap that the gap also earned being paid
        // once by stock (the leak) and once more by the walk.
        [Fact]
        public void CaseA_CommittedRowInsideTheGap_WithoutTheRemoval_PaysTwice()
        {
            PlayUpToTheLastSave(committedUT: 350.0);

            // The gap: stock paid the gap's copy of the same reward at 400.
            double live = Base + Reward;
            double write = PatchFunds(ResumeUT, live);

            Assert.Equal(Base + 2 * Reward, write, 6);
        }

        [Fact]
        public void CaseA_CommittedRowInsideTheGap_WithTheRemoval_PaysOnce()
        {
            PlayUpToTheLastSave(committedUT: 350.0);
            FileRemoval(Gap());

            double write = PatchFunds(ResumeUT, Base + Reward);

            Assert.Equal(Base + Reward, write, 6);
            // Stable on the next patch.
            Assert.Equal(Base + Reward, PatchFunds(ResumeUT + 10, write), 6);
        }

        [Fact]
        public void CaseA_TheRemovalFiledAfterThePoolsFirstMeasure_StillPaysOnce()
        {
            PlayUpToTheLastSave(committedUT: 350.0);
            double first = PatchFunds(ResumeUT, Base + Reward);
            Assert.Equal(Base + 2 * Reward, first, 6);

            FileRemoval(Gap());
            Assert.Equal(Base + Reward, PatchFunds(ResumeUT + 10, first), 6);
        }

        // ------------------------------------------------------------------ (b)

        // catches: a committed reward dated after the reinstall paying again when the clock
        // crosses it, on top of the gap's copy stock already paid.
        [Fact]
        public void CaseB_CommittedRowAfterTheReinstall_WithoutTheRemoval_PaysAgainAtTheCrossing()
        {
            PlayUpToTheLastSave(committedUT: 800.0);

            double atResume = PatchFunds(ResumeUT, Base + Reward);
            Assert.Equal(Base + Reward, atResume, 6);

            double atCrossing = PatchFunds(810.0, atResume);
            Assert.Equal(Base + 2 * Reward, atCrossing, 6);
        }

        [Fact]
        public void CaseB_CommittedRowAfterTheReinstall_WithTheRemoval_PaysOnceAtTheCrossing()
        {
            PlayUpToTheLastSave(committedUT: 800.0);
            FileRemoval(Gap());

            // The timeline's version counts: the gap's copy leaves at the reinstall ...
            double atResume = PatchFunds(ResumeUT, Base + Reward);
            Assert.Equal(Base, atResume, 6);

            // ... and the committed row pays it when the clock crosses it.
            Assert.Equal(Base + Reward, PatchFunds(810.0, atResume), 6);
            Assert.Equal(Base + Reward, PatchFunds(900.0, Base + Reward), 6);
        }
    }
}
