using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Owner ruling 9 (2026-12-18): when the uninstall gap researched a tech node, upgraded a
    /// facility, completed or failed a contract, or changed a strategy that a committed row
    /// dated AFTER the reinstall (ResumeUT) also does, the gap's state is kept now. The
    /// takeover files the gap's result at ResumeUT as it would without the duplicate, and the
    /// timeline's later row costs nothing and changes nothing, through the walk's own
    /// once-per-identity rules (earliest charge wins): the purchase state rule for tech and
    /// facilities (the takeover row is captured after the committed row), the contract
    /// module's first-outcome rule, and <see cref="StrategiesModule.MarkTakeoverRepeats"/>.
    /// A contract reward stock paid for the gap's completion is the earliest and stays paid;
    /// the timeline's completion pays nothing (no removal row). A committed row dated before
    /// ResumeUT keeps ruling 8 (GapDuplicateSelectTests, GapDuplicateRewardPoolTests). No
    /// reorder case exists: going back to before the reinstall is refused (ruling 7).
    ///
    /// <para>The pool cells drive the real walk and the real stock pool reference the way
    /// <c>KspStatePatcher.PatchFunds</c> composes them, like GapDuplicateRewardPoolTests.</para>
    /// </summary>
    [Collection("Sequential")]
    public class GapKeptNowTests : IDisposable
    {
        private const double LastSaveUT = 300.0;
        private const double ResumeUT = 500.0;
        private const double TimelineUT = 800.0;
        private const double Base = 10000.0;
        private const string GapId = "gap_r9";

        private readonly List<string> logLines = new List<string>();
        private readonly List<GameAction> ledger = new List<GameAction>();
        private readonly RecalculationModuleSet modules = new RecalculationModuleSet();
        private readonly FundsModule funds = new FundsModule();
        private readonly ScienceModule science = new ScienceModule();
        private readonly ReputationModule reputation = new ReputationModule();
        private readonly MilestonesModule milestones = new MilestonesModule();
        private readonly ContractsModule contracts = new ContractsModule();
        private readonly StrategiesModule strategies = new StrategiesModule();
        private readonly FacilitiesModule facilities = new FacilitiesModule();

        public GapKeptNowTests()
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
            modules.Register(strategies, RecalculationModuleSet.ModuleTier.Strategy);
            modules.Register(funds, RecalculationModuleSet.ModuleTier.SecondTier);
            modules.Register(reputation, RecalculationModuleSet.ModuleTier.SecondTier);
            modules.Register(facilities, RecalculationModuleSet.ModuleTier.Facilities);
        }

        public void Dispose()
        {
            KspStatePatcher.AllowNegativeCurrencyProviderForTesting = null;
            StockPoolReference.ResetForTesting();
            Ledger.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static GapTakeoverRecord Gap() => new GapTakeoverRecord(GapId, ResumeUT, LastSaveUT);

        /// <summary>A committed row (captured before the gap, low capture number).</summary>
        private static GameAction Committed(GameAction a, double ut, long cseq, string recordingId = "rec")
        {
            a.UT = ut;
            a.CaptureSequence = cseq;
            a.RecordingId = recordingId;
            a.ActionId = "c-" + a.Type + "-" + cseq;
            return a;
        }

        /// <summary>A takeover row as the runner files it: captured at the reinstall, after every committed row.</summary>
        private static GameAction Takeover(GameAction a, long cseq = 100)
        {
            a.UT = ResumeUT;
            a.TakeoverId = GapId;
            a.CaptureSequence = cseq;
            a.ActionId = "t-" + a.Type + "-" + cseq;
            return a;
        }

        // ------------------------------------------------------------------ pool harness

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

        /// <summary>
        /// The career to the last Parsek save, with <paramref name="committed"/> on it. Returns
        /// the funds Parsek wrote then: a committed future cost is held back
        /// (<paramref name="reservedAhead"/>), so stock's pool stood that much below the seed.
        /// </summary>
        private double PlayUpToTheLastSave(double reservedAhead, params GameAction[] committed)
        {
            ledger.Add(new GameAction { ActionId = "seedF", UT = 0, Type = GameActionType.FundsInitial, InitialFunds = (float)Base });
            Assert.Equal(Base, PatchFunds(10, Base), 6);
            ledger.AddRange(committed);
            double written = PatchFunds(LastSaveUT, Base);
            Assert.Equal(Base - reservedAhead, written, 6);
            return written;
        }

        // ================================================================== selections

        // catches: a contract the timeline ends after the reinstall being put back Active by
        // the contract patch until that ending (the hold ruling 9 removes).
        [Fact]
        public void Contracts_TheTimelineEndsItAfterTheReinstall_TheGapsOutcomeIsFiledNow()
        {
            var effective = new List<GameAction>
            {
                Accept("c-done", 100), Accept("c-failed", 110), Accept("c-dropped", 120),
                Committed(new GameAction { Type = GameActionType.ContractComplete, ContractId = "c-done" }, TimelineUT, 1),
                Committed(new GameAction { Type = GameActionType.ContractComplete, ContractId = "c-failed" }, TimelineUT, 2),
                Committed(new GameAction { Type = GameActionType.ContractFail, ContractId = "c-dropped" }, TimelineUT, 3),
            };
            var finished = new List<UninstallGapTakeover.FinishedContract>
            {
                Finished("c-done", UninstallGapTakeover.FinishedState.Completed),
                Finished("c-failed", UninstallGapTakeover.FinishedState.Failed),
            };
            List<GameAction> rows = UninstallGapTakeover.SelectContractOutcomes(
                Gap(), effective, new string[0], finished, t => true, out UninstallGapTakeover.SelectStats stats);

            Assert.Equal(new[] { "c-done", "c-dropped", "c-failed" }, rows.Select(r => r.ContractId).ToArray());
            Assert.Equal(GameActionType.ContractComplete, rows.Single(r => r.ContractId == "c-done").Type);
            Assert.Equal(GameActionType.ContractFail, rows.Single(r => r.ContractId == "c-failed").Type);
            Assert.Equal(GameActionType.ContractCancel, rows.Single(r => r.ContractId == "c-dropped").Type);
            Assert.All(rows, r => { Assert.Equal(ResumeUT, r.UT); Assert.Equal(GapId, r.TakeoverId); });
            Assert.Equal(3, stats.Duplicates);
            Assert.Equal(new[] { "c-done", "c-dropped", "c-failed" }, stats.KeptNowIds.ToArray());
        }

        // catches: the gap's completion reward removed although the gap's completion is now
        // the earliest (it would be paid zero times: removed, and the timeline's row is a
        // duplicate completion).
        [Fact]
        public void Contracts_DuplicateReward_NotRemovedWhenTheGapsCompletionIsKeptNow()
        {
            var effective = new List<GameAction>
            {
                Accept("c-kept", 100),
                Committed(new GameAction { Type = GameActionType.ContractComplete, ContractId = "c-kept" }, TimelineUT, 1),
                // Ruling 8 stays: ended by the timeline inside the gap, and accepted after the reinstall.
                Accept("c-in-gap", 100),
                Committed(new GameAction { Type = GameActionType.ContractComplete, ContractId = "c-in-gap" }, 400, 2),
                Committed(Accept("c-late-accept", 0), 700, 3),
                Committed(new GameAction { Type = GameActionType.ContractComplete, ContractId = "c-late-accept" }, TimelineUT, 4),
            };
            var finished = new List<UninstallGapTakeover.FinishedContract>
            {
                Finished("c-kept", UninstallGapTakeover.FinishedState.Completed, funds: 2000),
                Finished("c-in-gap", UninstallGapTakeover.FinishedState.Completed, funds: 3000),
                Finished("c-late-accept", UninstallGapTakeover.FinishedState.Completed, funds: 4000),
            };
            List<UninstallGapTakeover.DuplicateReward> dups =
                UninstallGapTakeover.SelectContractDuplicateRewards(Gap(), effective, finished);

            Assert.Equal(new[] { "c-in-gap", "c-late-accept" }, dups.Select(d => d.Identity).ToArray());
        }

        // catches: a node the timeline researches after the reinstall left unresearched by the
        // tech patch until that row.
        [Fact]
        public void Tech_ResearchedByTheTimelineAfterTheReinstall_IsTakenOverNow()
        {
            var effective = new List<GameAction>
            {
                Committed(new GameAction { Type = GameActionType.ScienceSpending, NodeId = "basicRocketry", Cost = 5f }, TimelineUT, 1),
            };
            List<GameAction> rows = UninstallGapTakeover.SelectTech(Gap(),
                new[] { "start", "basicRocketry", "engineering101" }, new[] { "start" }, effective,
                out UninstallGapTakeover.SelectStats stats, effective);

            Assert.Equal(new[] { "basicRocketry", "engineering101" }, rows.Select(r => r.NodeId).ToArray());
            Assert.All(rows, r => Assert.Equal(0f, r.Cost));
            Assert.Equal(1, stats.Duplicates);
            Assert.Equal(new[] { "basicRocketry" }, stats.KeptNowIds.ToArray());
        }

        // catches: a facility the timeline upgrades after the reinstall taken back to the
        // timeline's level until that row.
        [Fact]
        public void Facilities_UpgradedByTheTimelineAfterTheReinstall_AreTakenOverAtTheGapsLevelNow()
        {
            var effective = new List<GameAction>
            {
                Committed(new GameAction { Type = GameActionType.FacilityUpgrade, FacilityId = "LaunchPad", ToLevel = 2 }, TimelineUT, 1),
                // Beyond the gap's level: a real upgrade later, not a repeat.
                Committed(new GameAction { Type = GameActionType.FacilityUpgrade, FacilityId = "VAB", ToLevel = 3 }, TimelineUT, 2),
            };
            var live = new Dictionary<string, int> { { "LaunchPad", 3 }, { "VAB", 2 } };
            List<GameAction> rows = UninstallGapTakeover.SelectFacilities(Gap(), live, effective, effective, id => 1,
                new List<string>(), out UninstallGapTakeover.SelectStats stats);

            Assert.Equal(new[] { "LaunchPad:3", "VAB:2" }, rows.Select(r => r.FacilityId + ":" + r.ToLevel).ToArray());
            Assert.All(rows, r => Assert.Equal(0f, r.FacilityCost));
            Assert.Equal(2, stats.Duplicates);
            Assert.Equal(new[] { "LaunchPad" }, stats.KeptNowIds.ToArray());
        }

        // catches: a strategy the timeline activates (or deactivates) after the reinstall held
        // at the ledger's state until that row.
        [Fact]
        public void Strategies_TheSameChangeAfterTheReinstall_IsTakenOverNow()
        {
            var effective = new List<GameAction>
            {
                Committed(new GameAction { Type = GameActionType.StrategyActivate, StrategyId = "OutsourcedRD" }, TimelineUT, 1),
                Committed(new GameAction { Type = GameActionType.StrategyActivate, StrategyId = "PatentsLicensing" }, 100, 2, null),
                Committed(new GameAction { Type = GameActionType.StrategyDeactivate, StrategyId = "PatentsLicensing" }, TimelineUT, 3, null),
            };
            var stock = new List<UninstallGapTakeover.LiveStrategy>
            {
                new UninstallGapTakeover.LiveStrategy { Id = "OutsourcedRD", IsActive = true, Factor = 0.25f },
                new UninstallGapTakeover.LiveStrategy { Id = "PatentsLicensing", IsActive = false },
            };
            List<GameAction> rows = UninstallGapTakeover.SelectStrategies(Gap(), stock, effective, effective,
                out UninstallGapTakeover.SelectStats stats);

            Assert.Equal(new[] { "OutsourcedRD:StrategyActivate", "PatentsLicensing:StrategyDeactivate" },
                rows.Select(r => r.StrategyId + ":" + r.Type).ToArray());
            Assert.Equal(0.25f, rows[0].Commitment);
            Assert.Equal(0f, rows[0].SetupCost);
            Assert.Equal(new[] { "OutsourcedRD", "PatentsLicensing" }, stats.KeptNowIds.ToArray());
        }

        // ================================================================== the walk and the pools

        // catches: the gap's completion and the timeline's both paying (or the gap's reward
        // removed and then the timeline's row paying, the ruling 8 hold until the row).
        [Fact]
        public void ContractComplete_TheGapsRewardIsTheEarliest_PaidOnce_TheTimelinesPaysNothing()
        {
            GameAction later = Committed(new GameAction
            {
                Type = GameActionType.ContractComplete, ContractId = "c1", FundsReward = 2000f,
            }, TimelineUT, 2);
            PlayUpToTheLastSave(0.0, Committed(Accept("c1", 0), 50, 1, null), later);

            // The gap: stock completed it at 400 and paid 2000. The reinstall files the outcome.
            ledger.Add(Takeover(new GameAction { Type = GameActionType.ContractComplete, ContractId = "c1" }));
            double atResume = PatchFunds(ResumeUT, Base + 2000.0);
            Assert.Equal(Base + 2000.0, atResume, 6);

            double atCrossing = PatchFunds(TimelineUT + 10, atResume);
            Assert.Equal(Base + 2000.0, atCrossing, 6);
            Assert.False(later.Effective);
            Assert.Equal(GameActionNotCountedReason.ContractAlreadyCompleted, later.NotCountedReason);
            Assert.Equal(Base + 2000.0, PatchFunds(900, atCrossing), 6);
        }

        // catches: a gap failure's penalty charged again by the timeline's later fail.
        [Fact]
        public void ContractFail_TheGapsPenaltyIsTheEarliest_ChargedOnce_TheTimelinesChargesNothing()
        {
            GameAction later = Committed(new GameAction
            {
                Type = GameActionType.ContractFail, ContractId = "c2", FundsPenalty = 1000f,
            }, TimelineUT, 2);
            double lastWritten = PlayUpToTheLastSave(1000.0, Committed(Accept("c2", 0), 50, 1, null), later);

            // The gap: stock failed it at 400 and charged 1000. The reinstall files the outcome,
            // and the timeline's fail no longer holds its penalty back.
            ledger.Add(Takeover(new GameAction { Type = GameActionType.ContractFail, ContractId = "c2" }));
            double atResume = PatchFunds(ResumeUT, lastWritten - 1000.0);
            Assert.Equal(Base - 1000.0, atResume, 6);

            Assert.Equal(Base - 1000.0, PatchFunds(TimelineUT + 10, atResume), 6);
            Assert.False(later.Effective);
            Assert.Equal(GameActionNotCountedReason.ContractOutcomeAfterEnd, later.NotCountedReason);
        }

        // catches: the timeline's later upgrade charging again for a level the gap bought, or
        // the facility held below the gap's level until the row.
        [Fact]
        public void Facility_KeptAtTheGapsLevelFromTheReinstall_TheTimelinesUpgradeChargesNothing()
        {
            GameAction later = Committed(new GameAction
            {
                Type = GameActionType.FacilityUpgrade, FacilityId = "VAB", ToLevel = 2, FacilityCost = 5000f,
            }, TimelineUT, 1, null);
            double lastWritten = PlayUpToTheLastSave(5000.0, later);

            // The gap: stock upgraded the VAB to level 2 for 5000. Kept now, the timeline's
            // upgrade no longer holds its cost back: the upgrade is paid once.
            ledger.Add(Takeover(new GameAction { Type = GameActionType.FacilityUpgrade, FacilityId = "VAB", ToLevel = 2 }));
            double atResume = PatchFunds(ResumeUT, lastWritten - 5000.0);
            Assert.Equal(Base - 5000.0, atResume, 6);
            Assert.Equal(2, facilities.GetFacilityLevel("VAB"));

            Assert.Equal(Base - 5000.0, PatchFunds(TimelineUT + 10, atResume), 6);
            Assert.Equal(2, facilities.GetFacilityLevel("VAB"));
            Assert.False(later.Effective);
            Assert.Equal(GameActionNotCountedReason.PurchaseAlreadyOwned, later.NotCountedReason);
        }

        // catches: the timeline's later research charging science again for a node the gap
        // researched, or the node left unresearched until the row.
        [Fact]
        public void Tech_ResearchedFromTheReinstall_TheTimelinesResearchChargesNothing()
        {
            GameAction later = Committed(new GameAction
            {
                Type = GameActionType.ScienceSpending, NodeId = "basicRocketry", Cost = 45f,
            }, TimelineUT, 1, null);
            GameAction kept = Takeover(new GameAction { Type = GameActionType.ScienceSpending, NodeId = "basicRocketry" });
            var rows = new List<GameAction>
            {
                new GameAction { UT = 0, Type = GameActionType.ScienceInitial, InitialScience = 100f },
                later, kept,
            };

            RecalculationEngine.Recalculate(modules, rows.ToList(), ResumeUT + 1);
            Assert.True(kept.Affordable, "the node is researched from the reinstall on");
            Assert.Equal(100.0, science.GetRunningScience(), 6);

            RecalculationEngine.Recalculate(modules, rows.ToList(), TimelineUT + 10);
            Assert.False(later.Effective);
            Assert.Equal(GameActionNotCountedReason.PurchaseAlreadyOwned, later.NotCountedReason);
            Assert.Equal(100.0, science.GetRunningScience(), 6);
        }

        // catches: the timeline's later activation charging its setup cost again, or replacing
        // the activation the gap made (stock's commitment).
        [Fact]
        public void Strategy_ActiveFromTheReinstall_TheTimelinesActivationChargesNothing()
        {
            GameAction later = Committed(new GameAction
            {
                Type = GameActionType.StrategyActivate, StrategyId = "OutsourcedRD", SetupCost = 3000f,
                SetupScienceCost = 20f, SetupReputationCost = 5f, Commitment = 0.5f,
            }, TimelineUT, 1, null);
            double lastWritten = PlayUpToTheLastSave(3000.0, later);

            // The gap: stock activated it at 25% and charged 3000.
            ledger.Add(Takeover(new GameAction { Type = GameActionType.StrategyActivate, StrategyId = "OutsourcedRD", Commitment = 0.25f }));
            double atResume = PatchFunds(ResumeUT, lastWritten - 3000.0);
            Assert.Equal(Base - 3000.0, atResume, 6);
            Assert.True(strategies.IsStrategyActive("OutsourcedRD"));

            Assert.Equal(Base - 3000.0, PatchFunds(TimelineUT + 10, atResume), 6);
            Assert.False(later.Effective);
            Assert.Equal(GameActionNotCountedReason.PurchaseAlreadyOwned, later.NotCountedReason);
            Assert.True(strategies.TryGetActiveStrategy("OutsourcedRD", out StrategiesModule.StrategyState state));
            Assert.Equal(0.25f, state.Commitment);
            Assert.Equal(ResumeUT, state.ActivateUT);
            Assert.Equal(0f, later.EffectiveRep);
            Assert.False(FundsModule.TryGetRowDelta(later, out _));
            Assert.False(ScienceModule.TryGetRowDelta(later, out _));
            Assert.DoesNotContain(logLines, l => l.Contains("[WARN]") && l.Contains("already active"));
        }

        // catches: the timeline's later deactivation of a strategy the gap already ended
        // warning on every walk.
        [Fact]
        public void Strategy_EndedAtTheReinstall_TheTimelinesDeactivationChangesNothing_NoWarn()
        {
            var rows = new List<GameAction>
            {
                Committed(new GameAction { Type = GameActionType.StrategyActivate, StrategyId = "PatentsLicensing" }, 100, 1, null),
                Committed(new GameAction { Type = GameActionType.StrategyDeactivate, StrategyId = "PatentsLicensing" }, TimelineUT, 2, null),
                Takeover(new GameAction { Type = GameActionType.StrategyDeactivate, StrategyId = "PatentsLicensing" }),
            };
            RecalculationEngine.Recalculate(modules, rows.ToList(), ResumeUT + 1);
            Assert.False(strategies.IsStrategyActive("PatentsLicensing"));

            RecalculationEngine.Recalculate(modules, rows.ToList(), TimelineUT + 10);
            Assert.False(strategies.IsStrategyActive("PatentsLicensing"));
            Assert.DoesNotContain(logLines, l => l.Contains("[WARN]") && l.Contains("PatentsLicensing"));
            Assert.Contains(logLines, l => l.Contains("[Strategies]") && l.Contains("repeats the deactivation"));
        }

        [Fact]
        public void MarkTakeoverRepeats_OnlyARepeatCapturedBeforeATakeoverActivationInForce()
        {
            GameAction takeover = Takeover(new GameAction { Type = GameActionType.StrategyActivate, StrategyId = "S" });
            GameAction repeat = Committed(new GameAction { Type = GameActionType.StrategyActivate, StrategyId = "S" }, TimelineUT, 5);
            GameAction capturedAfter = Committed(new GameAction { Type = GameActionType.StrategyActivate, StrategyId = "S" }, 900, 200);
            GameAction other = Committed(new GameAction { Type = GameActionType.StrategyActivate, StrategyId = "T" }, TimelineUT, 6);
            var sorted = new List<GameAction> { takeover, repeat, other, capturedAfter };
            foreach (GameAction a in sorted) a.Effective = true;

            Assert.Equal(1, StrategiesModule.MarkTakeoverRepeats(sorted));
            Assert.False(repeat.Effective);
            Assert.True(other.Effective);
            Assert.True(capturedAfter.Effective);

            // After a deactivation the next activation is a real one again.
            GameAction off = Committed(new GameAction { Type = GameActionType.StrategyDeactivate, StrategyId = "S" }, 600, 7);
            GameAction again = Committed(new GameAction { Type = GameActionType.StrategyActivate, StrategyId = "S" }, 700, 8);
            sorted = new List<GameAction> { takeover, off, again };
            foreach (GameAction a in sorted) a.Effective = true;
            Assert.Equal(0, StrategiesModule.MarkTakeoverRepeats(sorted));
            Assert.True(again.Effective);
        }

        // ================================================================== log, ruling 7

        [Fact]
        public void KeptNow_LogsOneInfoLinePerCategory_WithTheIds()
        {
            var stats = new UninstallGapTakeover.SelectStats { Duplicates = 3 };
            stats.AddKeptNow("basicRocketry");
            stats.AddKeptNow("engineering101");
            LedgerOrchestrator.LogGapDuplicates(Gap(), GapTakeoverRecord.Tech, stats);

            Assert.Single(logLines, l => l.Contains("[INFO][UninstallGap]") && l.Contains("tech: kept the gap's result now for 2")
                && l.Contains("owner ruling 9") && l.Contains("ut=500") && l.Contains("basicRocketry"));
            Assert.Single(logLines, l => l.Contains("[INFO][UninstallGap]") && l.Contains("tech: 1 result(s) the gap repeated")
                && l.Contains("owner ruling 8"));

            logLines.Clear();
            LedgerOrchestrator.LogGapDuplicates(Gap(), GapTakeoverRecord.Facilities, default(UninstallGapTakeover.SelectStats));
            Assert.Empty(logLines);
        }

        // catches: a reorder case (a walk cut before ResumeUT seeing the timeline's row as the
        // first) becoming reachable: every way back to before the reinstall is refused.
        [Fact]
        public void GoingBackToBeforeTheKeptRows_IsRefused_SoNoReorderCaseExists()
        {
            Ledger.AddGapTakeover(Gap());
            Assert.Equal(ResumeUT, Ledger.LatestReinstallUT);
            foreach (double target in new[] { 0.0, LastSaveUT, 400.0, ResumeUT - 0.5 })
            {
                Assert.True(UninstallGapTakeover.IsBeforeReinstall(target, Ledger.LatestReinstallUT));
                var plan = WarpToTimeMath.DecideWarpPlan(target, 900.0, inFlight: false,
                    hasRewindTarget: true, landsAtTimelineStart: false, latestResumeUT: Ledger.LatestReinstallUT);
                Assert.Equal(WarpToTimeMath.WarpPlanKind.Unreachable, plan.Kind);
            }
            Assert.False(UninstallGapTakeover.IsBeforeReinstall(TimelineUT, Ledger.LatestReinstallUT));
        }

        // ------------------------------------------------------------------ helpers

        private static GameAction Accept(string id, double ut) => new GameAction
        {
            Type = GameActionType.ContractAccept, ContractId = id, UT = ut, ContractType = "PartTest", ContractTitle = "T " + id,
        };

        private static UninstallGapTakeover.FinishedContract Finished(string id, UninstallGapTakeover.FinishedState state,
            double funds = 0)
            => new UninstallGapTakeover.FinishedContract
            {
                Guid = id, State = state, DateFinished = 400, FundsCompletion = funds,
            };
    }
}
