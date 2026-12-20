using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo GAP-DUP-CONTRACT-ADVANCE (owner ruling 8): a contract stock accepted in the
    /// uninstall gap that a committed row dated after the last Parsek save also accepts had its
    /// advance paid twice (stock's gap accept and the committed accept row), and a parameter
    /// stock completed in the gap that a later committed parameter row also completes had its
    /// reward paid twice. The takeover now removes the gap's copy at the reinstall, as it does
    /// for a contract's completion reward (<see cref="UninstallGapTakeover.SelectContractDuplicateRewards"/>).
    /// A parameter row after a contract outcome the takeover files at ResumeUT pays nothing
    /// (owner ruling 9, the walk's first-outcome rule), so nothing is removed for it.
    /// </summary>
    [Collection("Sequential")]
    public class GapContractAdvanceDuplicateTests : IDisposable
    {
        private const double LastSave = 300.0;
        private const double Resume = 500.0;
        private const double Base = 10000.0;
        private const float Advance = 1500f;
        private const string GapId = "gap_adv";

        private readonly List<string> logLines = new List<string>();
        private readonly List<GameAction> ledger = new List<GameAction>();
        private readonly RecalculationModuleSet modules = new RecalculationModuleSet();
        private readonly FundsModule funds = new FundsModule();
        private readonly ScienceModule science = new ScienceModule();
        private readonly ReputationModule reputation = new ReputationModule();
        private readonly MilestonesModule milestones = new MilestonesModule();
        private readonly ContractsModule contracts = new ContractsModule();

        public GapContractAdvanceDuplicateTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            KspStatePatcher.AllowNegativeCurrencyProviderForTesting = () => false;
            StockPoolReference.ResetForTesting();
            Ledger.ResetForTesting();
            LedgerOrchestrator.ResetUninstallGapSeamsForTesting();
            modules.Register(science, RecalculationModuleSet.ModuleTier.FirstTier);
            modules.Register(milestones, RecalculationModuleSet.ModuleTier.FirstTier);
            modules.Register(contracts, RecalculationModuleSet.ModuleTier.FirstTier);
            modules.Register(funds, RecalculationModuleSet.ModuleTier.SecondTier);
            modules.Register(reputation, RecalculationModuleSet.ModuleTier.SecondTier);
        }

        public void Dispose()
        {
            KspStatePatcher.AllowNegativeCurrencyProviderForTesting = null;
            LedgerOrchestrator.ResetUninstallGapSeamsForTesting();
            LedgerOrchestrator.ContractAdoptionProbeForTesting = null;
            StockPoolReference.ResetForTesting();
            Ledger.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static GapTakeoverRecord Gap() => new GapTakeoverRecord(GapId, Resume, LastSave);

        private static GameAction Accept(string id, double ut, float advance = Advance) => new GameAction
        {
            Type = GameActionType.ContractAccept, ContractId = id, UT = ut, ContractType = "PartTest",
            ContractTitle = "T " + id, AdvanceFunds = advance,
        };

        private static GameAction Param(string id, string pid, double ut, float fundsReward = 300f,
            float sci = 0f, float rep = 0f) => new GameAction
        {
            Type = GameActionType.ContractParameterComplete, ContractId = id, ContractParameterId = pid, UT = ut,
            FundsReward = fundsReward, ScienceReward = sci, RepReward = rep, ContractTitle = "T " + id,
        };

        private static UninstallGapTakeover.AcceptedContract Stock(string id, double acceptedAt = 400,
            double advance = Advance, params string[] completedParams)
            => new UninstallGapTakeover.AcceptedContract
            {
                Guid = id, DateAccepted = acceptedAt, FundsAdvance = advance,
                CompletedParameterIds = new List<string>(completedParams),
            };

        private static List<UninstallGapTakeover.DuplicateReward> Select(List<GameAction> effective,
            IReadOnlyCollection<string> current, params UninstallGapTakeover.AcceptedContract[] stock)
            => UninstallGapTakeover.SelectContractAcceptDuplicateRewards(
                Gap(), effective, stock.ToList(), current ?? new string[0]);

        // ================================================================== the advance

        // catches: the gap accept's advance not removed, so the committed accept (inside the
        // gap or after the reinstall) pays it a second time.
        [Fact]
        public void Advance_GapAccept_TheTimelineAcceptsLater_StocksAdvanceIsRemoved()
        {
            var effective = new List<GameAction> { Accept("c-in-gap", 400), Accept("c-after", 800, 700f) };
            List<UninstallGapTakeover.DuplicateReward> dups = Select(effective, new[] { "c-after" },
                Stock("c-in-gap", acceptedAt: 420), Stock("c-after", acceptedAt: 450, advance: 700));

            Assert.Equal(new[] { "c-after/advance", "c-in-gap/advance" }, dups.Select(d => d.Identity).ToArray());
            Assert.Equal(700.0, dups[0].Funds, 6);
            Assert.Equal(Advance, dups[1].Funds, 6);
            Assert.All(dups, d => Assert.Equal(GapTakeoverRecord.Contracts, d.Category));
            Assert.All(dups, d => Assert.Equal(0.0, d.Science));
            Assert.All(dups, d => Assert.Equal(0.0, d.Reputation));
        }

        // catches: removing an advance stock did not pay in the gap, or one no later committed
        // accept pays again.
        [Fact]
        public void Advance_NotRemoved_WhenNotAGapDuplicate()
        {
            var effective = new List<GameAction>
            {
                Accept("c-before-save", 100),                 // the timeline's accept is before the last save
                Accept("c-no-advance", 800, advance: 0f),      // the committed accept pays no advance
                Accept("c-stock-old", 800),                    // stock's accept date is before the last save
                new GameAction
                {
                    Type = GameActionType.ContractAccept, ContractId = "c-takeover", UT = Resume,
                    AdvanceFunds = Advance, TakeoverId = GapId,
                },                                            // a takeover row is not a committed row
            };
            List<UninstallGapTakeover.DuplicateReward> dups = Select(effective, null,
                Stock("c-before-save"), Stock("c-no-advance"), Stock("c-stock-old", acceptedAt: 250),
                Stock("c-takeover"), Stock("c-not-in-ledger"), Stock("c-zero-stock", advance: 0));
            Assert.Empty(dups);
        }

        // catches: an unknown stock accept date read as "before the last save" (the gap's
        // advance kept), or the same contract counted twice.
        [Fact]
        public void Advance_UnknownStockDate_IsRemoved_OncePerContract()
        {
            var effective = new List<GameAction> { Accept("c1", 800) };
            List<UninstallGapTakeover.DuplicateReward> dups = Select(effective, null,
                Stock("c1", acceptedAt: double.NaN), Stock("c1", acceptedAt: 0));
            UninstallGapTakeover.DuplicateReward d = Assert.Single(dups);
            Assert.Equal("c1/advance", d.Identity);
        }

        // ================================================================== parameters

        // catches: a parameter reward stock paid in the gap paid again by a committed parameter
        // row inside the gap, or after the reinstall while the contract is still Active.
        [Fact]
        public void Parameter_StockCompletedIt_TheTimelinePaysItLater_TheRowsAmountsAreRemoved()
        {
            var effective = new List<GameAction>
            {
                Accept("c-active", 100),
                Param("c-active", "0", 400, fundsReward: 300f, sci: 2f, rep: 5f),
                Param("c-active", "1.0", 800, fundsReward: 250f),
                Param("c-active", "2", 800, fundsReward: 999f),   // stock has not completed it
            };
            List<UninstallGapTakeover.DuplicateReward> dups = Select(effective, new[] { "c-active" },
                Stock("c-active", acceptedAt: 50, completedParams: new[] { "1.0", "0" }));

            Assert.Equal(new[] { "c-active/0", "c-active/1.0" }, dups.Select(d => d.Identity).ToArray());
            Assert.Equal(300.0, dups[0].Funds, 6);
            Assert.Equal(2.0, dups[0].Science, 6);
            Assert.Equal(5.0, dups[0].Reputation, 6);
            Assert.Equal(250.0, dups[1].Funds, 6);
        }

        // catches: removing a parameter reward the walk never pays (a parameter row after the
        // contract outcome the takeover files at ResumeUT, owner ruling 9), so the player loses
        // it; a row inside the gap still pays and is still removed.
        [Fact]
        public void Parameter_AfterTheOutcomeFiledAtResume_IsNotRemoved_OneInsideTheGapIs()
        {
            var effective = new List<GameAction>
            {
                Accept("c-done", 100),
                Param("c-done", "0", 400),
                Param("c-done", "1", 800),
                new GameAction { Type = GameActionType.ContractComplete, ContractId = "c-done", UT = 900 },
            };
            // Stock finished it in the gap, so it is not current: the takeover files its outcome now.
            List<UninstallGapTakeover.DuplicateReward> dups = Select(effective, new string[0],
                Stock("c-done", acceptedAt: 50, completedParams: new[] { "0", "1" }));

            UninstallGapTakeover.DuplicateReward d = Assert.Single(dups);
            Assert.Equal("c-done/0", d.Identity);
        }

        // catches: a contract the timeline accepts after the reinstall (no gap outcome filed)
        // keeping both its gap parameter reward and its later committed one.
        [Fact]
        public void Parameter_TimelineAcceptsAfterTheReinstall_ItsLaterParameterRowIsADuplicate()
        {
            var effective = new List<GameAction> { Accept("c-late", 800), Param("c-late", "0", 850) };
            List<UninstallGapTakeover.DuplicateReward> dups = Select(effective, new string[0],
                Stock("c-late", acceptedAt: 420, completedParams: new[] { "0" }));

            Assert.Equal(new[] { "c-late/advance", "c-late/0" }, dups.Select(d => d.Identity).ToArray());
        }

        // catches (review of PR 3370): removing a parameter reward stock paid BEFORE the gap -
        // a row at or before the last save already credits it, or the contract ended before
        // the later row - so the walk pays the later row nothing and the player loses money.
        [Fact]
        public void Parameter_PaidBeforeTheGap_OrAfterAnEarlierOutcome_IsNotRemoved()
        {
            var effective = new List<GameAction>
            {
                Accept("c-early", 50),
                Param("c-early", "0", 200, fundsReward: 1000f),
                new GameAction { Type = GameActionType.ContractComplete, ContractId = "c-early", UT = 250 },
                Param("c-early", "0", 400, fundsReward: 1000f),
                Accept("c-credited", 50),
                Param("c-credited", "0", 200),
                Param("c-credited", "0", 800),
                Accept("c-ended-in-gap", 50),
                new GameAction { Type = GameActionType.ContractComplete, ContractId = "c-ended-in-gap", UT = 350 },
                Param("c-ended-in-gap", "1", 400),
            };
            List<UninstallGapTakeover.DuplicateReward> dups = Select(effective, new[] { "c-credited" },
                Stock("c-early", acceptedAt: 50, completedParams: new[] { "0" }),
                Stock("c-credited", acceptedAt: 50, completedParams: new[] { "0" }),
                Stock("c-ended-in-gap", acceptedAt: 50, completedParams: new[] { "1" }));
            Assert.Empty(dups);
        }

        // ================================================================== the pool

        private HashSet<string> IdsInLedger() => new HashSet<string>(
            ledger.Where(a => a != null && !string.IsNullOrEmpty(a.ActionId)).Select(a => a.ActionId),
            StringComparer.Ordinal);

        /// <summary>The funds patch's composition (as in GapDuplicateRewardPoolTests).</summary>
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

        private void PlayUpToTheLastSave(GameAction committedAccept)
        {
            ledger.Add(new GameAction { ActionId = "seedF", UT = 0, Type = GameActionType.FundsInitial, InitialFunds = (float)Base });
            Assert.Equal(Base, PatchFunds(10, Base), 6);
            committedAccept.ActionId = "c-accept";
            committedAccept.RecordingId = "rec";
            ledger.Add(committedAccept);
            Assert.Equal(Base, PatchFunds(LastSave, Base), 6);
        }

        private void FileRemovals(List<UninstallGapTakeover.DuplicateReward> rewards)
        {
            foreach (GameAction row in UninstallGapTakeover.BuildDuplicateRemovalRows(Gap(), rewards, null))
            {
                row.ParsekAuthored = true;
                ledger.Add(row);
            }
        }

        // catches: the defect itself, through the real walk and the real pool reference: the
        // gap's advance (stock paid it at 400) and the committed accept at 800 both paid.
        [Fact]
        public void Pool_CommittedAcceptAfterTheReinstall_WithoutTheRemoval_PaysTheAdvanceTwice()
        {
            PlayUpToTheLastSave(Accept("c1", 800));
            double atResume = PatchFunds(Resume, Base + Advance);
            Assert.Equal(Base + Advance, atResume, 6);
            Assert.Equal(Base + 2 * Advance, PatchFunds(810, atResume), 6);
        }

        [Fact]
        public void Pool_CommittedAcceptAfterTheReinstall_WithTheRemoval_PaysTheAdvanceOnce()
        {
            PlayUpToTheLastSave(Accept("c1", 800));
            FileRemovals(Select(ledger.ToList(), new[] { "c1" }, Stock("c1")));

            double atResume = PatchFunds(Resume, Base + Advance);
            Assert.Equal(Base, atResume, 6);
            double atCrossing = PatchFunds(810, atResume);
            Assert.Equal(Base + Advance, atCrossing, 6);
            Assert.Equal(Base + Advance, PatchFunds(900, atCrossing), 6);
        }

        [Fact]
        public void Pool_CommittedAcceptInsideTheGap_WithTheRemoval_PaysTheAdvanceOnce()
        {
            PlayUpToTheLastSave(Accept("c1", 350));
            FileRemovals(Select(ledger.ToList(), new[] { "c1" }, Stock("c1")));

            double atResume = PatchFunds(Resume, Base + Advance);
            Assert.Equal(Base + Advance, atResume, 6);
            Assert.Equal(Base + Advance, PatchFunds(Resume + 10, atResume), 6);
        }

        // ================================================================== the runner

        // catches: the selection not wired into the contracts takeover, or an unreadable stock
        // list holding the category open.
        [Fact]
        public void Runner_FilesOneFundsRemoval_ForTheGapAcceptsAdvance_AndLogsIt()
        {
            Ledger.TrySetContractAdoption(PreLedgerContractAdoption.CreateCaptured(10.0, 0));
            Ledger.AddActions(new List<GameAction> { Accept("c1", 800) }, LedgerRowWriter.StockApplied);
            GapTakeoverRecord gap = Gap();
            foreach (string c in GapTakeoverRecord.AllCategories)
                if (c != GapTakeoverRecord.Contracts)
                    gap.MarkCaptured(c, 0);
            Ledger.AddGapTakeover(gap);
            LedgerOrchestrator.ContractAdoptionProbeForTesting = () => new LedgerOrchestrator.ContractAdoptionProbe
            {
                ContractSystemPresent = true,
                ContractsLoaded = true,
                Contracts = new List<PreLedgerContractAdoption.LiveContract>
                {
                    new PreLedgerContractAdoption.LiveContract { Guid = "c1", IsActive = true, Title = "T c1" },
                },
            };
            LedgerOrchestrator.GapFinishedContractsForTesting = () => new List<UninstallGapTakeover.FinishedContract>();
            LedgerOrchestrator.GapAcceptedContractsForTesting = () =>
                new List<UninstallGapTakeover.AcceptedContract> { Stock("c1") };

            LedgerOrchestrator.EnsureUninstallGapTakeover(true);

            GameAction removal = Assert.Single(Ledger.Actions, a => a.Type == GameActionType.StockPoolAdjustment);
            Assert.Equal(StockPool.Funds, removal.AdjustmentPool);
            Assert.Equal(-Advance, removal.AdjustmentAmount, 6);
            Assert.Equal(Resume, removal.UT);
            Assert.Equal(GapId, removal.TakeoverId);
            Assert.Null(Ledger.OpenGapTakeover);
            Assert.Contains(logLines, l => l.Contains("[INFO][UninstallGap]")
                && l.Contains("contracts: removed the reward stock paid in the gap for 1 result(s)")
                && l.Contains("c1/advance(funds=1500)"));
        }

        [Fact]
        public void Runner_UnreadableAcceptedList_FilesNoAdvanceRemoval_AndStillCaptures()
        {
            Ledger.TrySetContractAdoption(PreLedgerContractAdoption.CreateCaptured(10.0, 0));
            Ledger.AddActions(new List<GameAction> { Accept("c1", 800) }, LedgerRowWriter.StockApplied);
            GapTakeoverRecord gap = Gap();
            foreach (string c in GapTakeoverRecord.AllCategories)
                if (c != GapTakeoverRecord.Contracts)
                    gap.MarkCaptured(c, 0);
            Ledger.AddGapTakeover(gap);
            LedgerOrchestrator.ContractAdoptionProbeForTesting = () => new LedgerOrchestrator.ContractAdoptionProbe
            {
                ContractSystemPresent = true,
                ContractsLoaded = true,
                Contracts = new List<PreLedgerContractAdoption.LiveContract>(),
            };
            LedgerOrchestrator.GapFinishedContractsForTesting = () => new List<UninstallGapTakeover.FinishedContract>();
            LedgerOrchestrator.GapAcceptedContractsForTesting = () => null;

            LedgerOrchestrator.EnsureUninstallGapTakeover(true);

            Assert.DoesNotContain(Ledger.Actions, a => a.Type == GameActionType.StockPoolAdjustment);
            Assert.Null(Ledger.OpenGapTakeover);
        }
    }
}
