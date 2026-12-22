using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Owner ruling 2026-12-07: every cheat change (menu or console, Add or Set, up or down) is
    /// filed when it happens as its own live-only row under <c>Cheating</c>, at the amount
    /// stock applied; a contract the debug menu completes files its completion live-only too,
    /// and is refused when the committed timeline resolves the contract later. Owner ruling
    /// 2026-12-11: Parsek's own time travel keeps the rows and re-applies them; a stock revert
    /// or quickload drops the ones made after the loaded state was saved
    /// (<see cref="CheatReapplyOnTimelineTravelTests"/>; with no held set, as here, the UT decides).
    /// </summary>
    [Collection("Sequential")]
    public class CheatCurrencyLedgerTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly RecalculationModuleSet modules = new RecalculationModuleSet();
        private int dialogCount;
        private string dialogAction;
        private string dialogReason;

        public CheatCurrencyLedgerTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            GameStateStore.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            KspStatePatcher.AllowNegativeCurrencyProviderForTesting = () => false;
            GameStateStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            StockPoolReference.ResetForTesting();
            StockShadowTakeBack.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            CommittedFutureIndexCache.ResetForTesting();
            CheatLedgerScope.ResetForTesting();
            ContractDebugCompleteCallerScopePatch.ResetForTesting();
            CommittedFutureIndexCache.NowUtProviderForTesting = () => 100.0;
            CommittedActionDialog.TestHookForTesting = (action, reason, detail) =>
            {
                dialogCount++;
                dialogAction = action;
                dialogReason = reason;
            };
        }

        public void Dispose()
        {
            CommittedActionDialog.TestHookForTesting = null;
            CheatLedgerScope.ResetForTesting();
            ContractDebugCompleteCallerScopePatch.ResetForTesting();
            CommittedFutureIndexCache.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            LedgerOrchestrator.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            RecordingStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            KspStatePatcher.ResetForTesting();
            KspStatePatcher.AllowNegativeCurrencyProviderForTesting = null;
            GameStateStore.ResetForTesting();
            StockPoolReference.ResetForTesting();
            StockShadowTakeBack.ResetForTesting();
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ------------------------------------------------------------------
        // Row shapes
        // ------------------------------------------------------------------

        // catches: a loss filed as a gain, a gain of the wrong kind, or a row a walk reads
        // through a channel (a part purchase, a tech node, the reputation curve).
        [Fact]
        public void BuildCheatChangeRow_GainAndLossShapes()
        {
            GameAction fg = LiveOnlyIncome.BuildCheatChangeRow(StockPool.Funds, 5000, 10);
            Assert.Equal(GameActionType.FundsEarning, fg.Type);
            Assert.Equal(5000f, fg.FundsAwarded);
            Assert.Equal(FundsEarningSource.Other, fg.FundsSource);

            GameAction fl = LiveOnlyIncome.BuildCheatChangeRow(StockPool.Funds, -750.5, 10);
            Assert.Equal(GameActionType.FundsSpending, fl.Type);
            Assert.Equal(750.5f, fl.FundsSpent);
            Assert.Equal(FundsSpendingSource.LiveOnly, fl.FundsSpendingSource);

            GameAction sg = LiveOnlyIncome.BuildCheatChangeRow(StockPool.Science, 40, 10);
            Assert.Equal(GameActionType.ScienceLabEarning, sg.Type);
            Assert.Equal(40f, sg.ScienceAwarded);
            Assert.Null(sg.ScanBodyName);

            GameAction sl = LiveOnlyIncome.BuildCheatChangeRow(StockPool.Science, -12.5, 10);
            Assert.Equal(GameActionType.ScienceSpending, sl.Type);
            Assert.Equal(12.5f, sl.Cost);
            Assert.Null(sl.NodeId);

            GameAction rg = LiveOnlyIncome.BuildCheatChangeRow(StockPool.Reputation, 30, 10);
            Assert.Equal(GameActionType.ReputationEarning, rg.Type);
            Assert.Equal(30f, rg.NominalRep);
            Assert.Equal(ReputationSource.LiveOnly, rg.RepSource);

            GameAction rl = LiveOnlyIncome.BuildCheatChangeRow(StockPool.Reputation, -8, 10);
            Assert.Equal(GameActionType.ReputationPenalty, rl.Type);
            Assert.Equal(8f, rl.NominalPenalty);
            Assert.Equal(ReputationPenaltySource.LiveOnly, rl.RepPenaltySource);

            foreach (GameAction row in new[] { fg, fl, sg, sl, rg, rl })
            {
                Assert.Equal("Cheating", row.IncomeReason);
                Assert.True(row.IsLiveOnlyIncome);
                Assert.Null(row.RecordingId);
                Assert.Equal(10.0, row.UT);
                LedgerEventIdentityEntry e = LedgerEventIdentityRegistry.For(row);
                Assert.NotNull(e);
                Assert.Equal(LedgerIdentityRule.LiveOnly, e.Rule);
                Assert.False(PostWalkActionReconciler.ClassifyPostWalk(row).Reconcile);
            }
            Assert.True(LiveOnlyIncome.IsLoss(fl) && LiveOnlyIncome.IsLoss(sl) && LiveOnlyIncome.IsLoss(rl));
            Assert.False(LiveOnlyIncome.IsLoss(fg) || LiveOnlyIncome.IsLoss(sg) || LiveOnlyIncome.IsLoss(rg));

            Assert.Null(LiveOnlyIncome.BuildCheatChangeRow(StockPool.Funds, 0, 10));
            Assert.Null(LiveOnlyIncome.BuildCheatChangeRow(StockPool.Funds, 0.0001, 10));
            Assert.Null(LiveOnlyIncome.BuildCheatChangeRow(StockPool.Science, double.NaN, 10));
        }

        [Fact]
        public void CheatRows_DisplayAsIncomeOrLoss()
        {
            Assert.Equal("Income (Cheating) +5000", GameActionDisplay.GetDescription(
                LiveOnlyIncome.BuildCheatChangeRow(StockPool.Funds, 5000, 1), null));
            Assert.Equal("Loss (Cheating) -750", GameActionDisplay.GetDescription(
                LiveOnlyIncome.BuildCheatChangeRow(StockPool.Funds, -750, 1), null));
            Assert.Equal("Income (Cheating) +40 sci", GameActionDisplay.GetDescription(
                LiveOnlyIncome.BuildCheatChangeRow(StockPool.Science, 40, 1), null));
            Assert.Equal("Loss (Cheating) -12.5 sci", GameActionDisplay.GetDescription(
                LiveOnlyIncome.BuildCheatChangeRow(StockPool.Science, -12.5, 1), null));
            Assert.Equal("Income (Cheating) +30 rep", GameActionDisplay.GetDescription(
                LiveOnlyIncome.BuildCheatChangeRow(StockPool.Reputation, 30, 1), null));
            Assert.Equal("Loss (Cheating) -8 rep", GameActionDisplay.GetDescription(
                LiveOnlyIncome.BuildCheatChangeRow(StockPool.Reputation, -8, 1), null));
        }

        [Fact]
        public void CheatLoss_RoundTrips_AsAnAdditiveKey()
        {
            GameAction row = LiveOnlyIncome.BuildCheatChangeRow(StockPool.Reputation, -8, 9);
            var root = new ConfigNode("ROOT");
            row.SerializeInto(root);
            GameAction back = GameAction.DeserializeFrom(root.GetNode("GAME_ACTION"));
            Assert.Equal("Cheating", back.IncomeReason);
            Assert.Equal(ReputationPenaltySource.LiveOnly, back.RepPenaltySource);
            Assert.Equal(8f, back.NominalPenalty);
        }

        // ------------------------------------------------------------------
        // The walk applies each row as stock applied it
        // ------------------------------------------------------------------

        // catches: a cheat reputation change run through the curve a second time (stock's
        // AddReputation already curved it; SetReputation has no curve).
        [Fact]
        public void Reputation_CheatRows_AreAppliedAsStored_NoCurve()
        {
            var module = new ReputationModule();
            module.Reset();
            module.ProcessAction(new GameAction { Type = GameActionType.ReputationInitial, UT = 0, InitialReputation = 500f });
            GameAction gain = LiveOnlyIncome.BuildCheatChangeRow(StockPool.Reputation, 200, 10);
            GameAction loss = LiveOnlyIncome.BuildCheatChangeRow(StockPool.Reputation, -650, 20);

            module.ProcessAction(gain);
            Assert.Equal(200f, gain.EffectiveRep, 0.0001f);
            Assert.Equal(700f, module.GetRunningRep(), 0.0001f);

            module.ProcessAction(loss);
            Assert.Equal(-650f, loss.EffectiveRep, 0.0001f);
            Assert.Equal(50f, module.GetRunningRep(), 0.0001f);
            Assert.True(ReputationModule.IsLiveOnlyLoss(loss));
            Assert.False(ReputationModule.IsLiveOnlyLoss(gain));
        }

        // catches: a cheat science loss read as a tech purchase (owned, refused, or a debt).
        [Fact]
        public void Science_CheatLoss_RemovesWhatStockRemoved_NoTech()
        {
            var module = new ScienceModule();
            module.Reset();
            module.ProcessAction(new GameAction { Type = GameActionType.ScienceInitial, UT = 0, InitialScience = 30f });
            GameAction loss = LiveOnlyIncome.BuildCheatChangeRow(StockPool.Science, -30, 10);

            module.ProcessAction(loss);

            Assert.Equal(0.0, module.GetRunningScience(), 4);
            Assert.True(loss.Affordable);
            Assert.Contains(logLines, l => l.Contains("[ScienceModule]") && l.Contains("Live-only science loss: cost=30"));
        }

        // catches: a cheat Set to 0 whose float magnitude rounds above the walk's double
        // balance read as an unaffordable spending and warned as data corruption.
        [Fact]
        public void Funds_CheatLossToZero_FloatRoundedAboveBalance_IsAffordableWithoutWarn()
        {
            var module = new FundsModule();
            module.Reset();
            module.ProcessAction(new GameAction { Type = GameActionType.FundsInitial, UT = 0, InitialFunds = 12345f });
            module.ProcessAction(new GameAction
            {
                Type = GameActionType.FundsEarning, UT = 5, FundsAwarded = 0.7f,
                FundsSource = FundsEarningSource.Other
            });
            double balance = module.GetRunningBalance();
            GameAction loss = LiveOnlyIncome.BuildCheatChangeRow(StockPool.Funds, -balance, 10);
            Assert.True((double)loss.FundsSpent > balance);

            module.ProcessAction(loss);

            Assert.True(loss.Affordable);
            // Stock's 0 clamp absorbs the float overshoot (owner ruling Q3 2026-12-11).
            Assert.Equal(0.0, module.GetRunningBalance(), 9);
            Assert.DoesNotContain(logLines, l => l.Contains("[WARN]"));
            Assert.Contains(logLines, l => l.Contains("[Funds]") && l.Contains("Live-only funds loss"));
        }

        // catches: a cheat loss summed into the reconcile of a real part purchase or tech
        // research at the same moment (a false WRN on a correct pair).
        [Fact]
        public void KscReconcile_CheatLossesAreNoPurchaseExpectation()
        {
            GameAction fundsLoss = LiveOnlyIncome.BuildCheatChangeRow(StockPool.Funds, -600, 1000);
            GameAction scienceLoss = LiveOnlyIncome.BuildCheatChangeRow(StockPool.Science, -30, 1000);
            foreach (GameAction row in new[] { fundsLoss, scienceLoss })
            {
                var exp = KscActionExpectationClassifier.ClassifyAction(row);
                Assert.NotEqual(KscActionExpectationClassifier.KscReconcileClass.Untransformed, exp.Class);
                Assert.Equal(0, exp.LegCount);
            }

            var purchase = new GameAction
            {
                UT = 1000, Type = GameActionType.FundsSpending,
                FundsSpendingSource = FundsSpendingSource.Other, FundsSpent = 600f, DedupKey = "solidBooster.v2"
            };
            var tech = new GameAction
            {
                UT = 1000, Type = GameActionType.ScienceSpending, NodeId = "basicRocketry", Cost = 30f
            };
            var events = new List<GameStateEvent>
            {
                new GameStateEvent
                {
                    ut = 1000, eventType = GameStateEventType.FundsChanged, key = "RnDPartPurchase",
                    valueBefore = 50000, valueAfter = 49400, recordingId = ""
                },
                new GameStateEvent
                {
                    ut = 1000, eventType = GameStateEventType.ScienceChanged,
                    key = LedgerOrchestrator.TechResearchScienceReasonKey,
                    valueBefore = 100, valueAfter = 70, recordingId = ""
                },
            };
            var ledger = new List<GameAction> { fundsLoss, scienceLoss, purchase, tech };

            LedgerOrchestrator.ReconcileKscAction(events, ledger, purchase, 1000);
            LedgerOrchestrator.ReconcileKscAction(events, ledger, tech, 1000);
            LedgerOrchestrator.ReconcileKscAction(events, ledger, fundsLoss, 1000);
            LedgerOrchestrator.ReconcileKscAction(events, ledger, scienceLoss, 1000);

            Assert.DoesNotContain(logLines, l => l.Contains("[WARN]"));
        }

        private double PatchFunds(List<GameAction> ledger, FundsModule funds, double now, double live,
            out StockPoolMeasurement m)
        {
            RecalculationEngine.Recalculate(modules, ledger.ToList(), now);
            var state = StockPoolReference.Funds;
            List<StockPoolRow> rows = StockPoolReference.BuildRows(
                StockPool.Funds, ledger, funds.GetRowEffects(), funds.GetTakeBackDeltas());
            double min = funds.GetProjectionMinBalance();
            m = StockPoolReference.Measure(state, rows, now, live, 0.0, false, 0.01, min,
                new HashSet<string>(ledger.Select(a => a.ActionId), StringComparer.Ordinal), clampAtZero: true);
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

        // catches: a cheat change double counted (filed as a row AND measured as a leak) or
        // turned into a permanent adjustment row; a Set files the difference.
        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        public void Pool_CheatGainsAndLosses_AreSteppedNeverAdjusted(int seed)
        {
            var rng = new Random(seed);
            StockPoolReference.ResetForTesting();
            var funds = new FundsModule();
            modules.Clear();
            modules.Register(funds, RecalculationModuleSet.ModuleTier.SecondTier);
            var ledger = new List<GameAction>
            {
                new GameAction { ActionId = "seedF", UT = 0, Type = GameActionType.FundsInitial, InitialFunds = 10000f },
            };
            double live = 10000;
            StockPoolMeasurement m;
            live = PatchFunds(ledger, funds, 1, live, out m);
            double ut = 10;
            long cseq = 100;
            int steps = 4 + rng.Next(4);
            for (int i = 0; i < steps; i++)
            {
                ut += 10;
                // A cheat Add (up or down) or a Set to a new value; stock never goes below 0.
                double target = rng.Next(2) == 0
                    ? Math.Max(0.0, live + rng.Next(-3000, 3000))
                    : rng.Next(0, 20000);
                double delta = target - live;
                live = target;
                GameAction row = LiveOnlyIncome.BuildCheatChangeRow(StockPool.Funds, delta, ut);
                if (row != null)
                {
                    row.CaptureSequence = cseq++;
                    ledger.Add(row);
                }
                live = PatchFunds(ledger, funds, ut + 2, live, out m);
                Assert.Equal(target, live, 3);
            }
            Assert.DoesNotContain(ledger, a => a.Type == GameActionType.StockPoolAdjustment);
        }

        // ------------------------------------------------------------------
        // A stock revert drops gains and losses alike; a rewind keeps them
        // ------------------------------------------------------------------

        // catches: a revert keeping a cheat loss (or gain) made after the loaded moment, or a
        // rewind dropping one (owner ruling 2026-12-11).
        [Fact]
        public void StockRevert_DropsCheatGainsAndLossesAfterTheLoadedUT_ARewindKeepsThem()
        {
            Assert.True(LiveOnlyIncome.CaptureCheatChange(StockPool.Funds, 5000, 50));
            Assert.True(LiveOnlyIncome.CaptureCheatChange(StockPool.Funds, -2000, 150));
            Assert.True(LiveOnlyIncome.CaptureCheatChange(StockPool.Science, -10, 160));
            Assert.True(LiveOnlyIncome.CaptureCheatChange(StockPool.Reputation, -3, 170));
            Assert.Equal(4, Ledger.Actions.Count(a => a.IsLiveOnlyIncome));
            Assert.Contains(logLines, l => l.Contains("[INFO][LiveOnlyIncome]") && l.Contains("Live-only loss filed"));

            Assert.Equal(0, LiveOnlyIncome.DropAfterTimeTravelLoad(LoadKind.PlainRewind, 100));
            Assert.Equal(4, Ledger.Actions.Count(a => a.IsLiveOnlyIncome));
            Assert.Equal(3, LiveOnlyIncome.DropAfterTimeTravelLoad(LoadKind.StockRevert, 100));
            GameAction kept = Ledger.Actions.Single(a => a.IsLiveOnlyIncome);
            Assert.Equal(GameActionType.FundsEarning, kept.Type);
            Assert.Equal(50.0, kept.UT);
        }

        // ------------------------------------------------------------------
        // The debug menu's contract completion
        // ------------------------------------------------------------------

        [Fact]
        public void CheatLedgerScope_StampsOnlyUntaggedUnstampedRowsWhileOpen()
        {
            var untagged = new GameAction { Type = GameActionType.ContractComplete };
            var tagged = new GameAction { Type = GameActionType.ContractComplete, RecordingId = "rec" };
            var stamped = new GameAction { Type = GameActionType.FundsEarning, IncomeReason = "Mission" };
            Assert.True(CheatLedgerScope.ShouldStamp(true, untagged));
            Assert.False(CheatLedgerScope.ShouldStamp(false, untagged));
            Assert.False(CheatLedgerScope.ShouldStamp(true, tagged));
            Assert.False(CheatLedgerScope.ShouldStamp(true, stamped));
            Assert.False(CheatLedgerScope.ShouldStamp(true, null));

            Assert.False(CheatLedgerScope.StampIfActive(untagged, "test"));
            Assert.Null(untagged.IncomeReason);
            CheatLedgerScope.Enter("unit test");
            try
            {
                Assert.True(CheatLedgerScope.Active);
                Assert.Equal(LiveOnlyIncome.CheatReason, CheatLedgerScope.Reason);
                Assert.True(CheatLedgerScope.StampIfActive(untagged, "test"));
                Assert.Equal("Cheating", untagged.IncomeReason);
                Assert.False(CheatLedgerScope.StampIfActive(stamped, "test"));
                Assert.Equal("Mission", stamped.IncomeReason);
            }
            finally
            {
                CheatLedgerScope.Exit("unit test");
            }
            Assert.False(CheatLedgerScope.Active);
            Assert.Contains(logLines, l => l.Contains("[INFO][CheatLedgerScope]")
                && l.Contains("Stamped ContractComplete live-only (reason=Cheating) at test"));
        }

        // catches: a debug-menu completion booked as an ordinary completion (a quickload
        // would keep it), or one a rewind drops (owner ruling 2026-12-11 keeps it).
        [Fact]
        public void DebugCompletion_InsideTheScope_IsLiveOnly_ARewindKeepsIt_AQuickloadDropsIt()
        {
            LedgerOrchestrator.Initialize();
            var evt = new GameStateEvent
            {
                ut = 300.0,
                eventType = GameStateEventType.ContractCompleted,
                key = "c-debug",
                detail = "title=Orbit Kerbin;fundsReward=12000;repReward=5;sciReward=2",
            };
            CheatLedgerScope.Enter(ContractDebugCompletePatch.DescribeScope("Orbit Kerbin"));
            try
            {
                GameStateStore.AddEvent(ref evt);
                LedgerOrchestrator.OnKscSpending(evt);
            }
            finally
            {
                CheatLedgerScope.Exit(ContractDebugCompletePatch.DescribeScope("Orbit Kerbin"));
            }

            GameAction row = Ledger.Actions.Single(a => a.Type == GameActionType.ContractComplete);
            Assert.Equal("Cheating", row.IncomeReason);
            Assert.Null(row.RecordingId);
            Assert.Contains(logLines, l => l.Contains("[INFO][CheatLedgerScope]")
                && l.Contains("Stamped ContractComplete live-only") && l.Contains("at OnKscSpending"));

            // Outside the scope the same door files an ordinary row.
            var later = new GameStateEvent
            {
                ut = 310.0, eventType = GameStateEventType.ContractCompleted, key = "c-real",
                detail = "title=Real;fundsReward=100;repReward=0;sciReward=0",
            };
            GameStateStore.AddEvent(ref later);
            LedgerOrchestrator.OnKscSpending(later);
            Assert.Null(Ledger.Actions.Single(a => a.Type == GameActionType.ContractComplete && a.ContractId == "c-real").IncomeReason);

            Assert.Equal(0, LiveOnlyIncome.DropAfterTimeTravelLoad(LoadKind.PlainRewind, 200));
            Assert.Contains(row, Ledger.Actions);
            Assert.Equal(1, LiveOnlyIncome.DropAfterTimeTravelLoad(LoadKind.QuickloadFlight, 200));
            Assert.DoesNotContain(Ledger.Actions, a => a.Type == GameActionType.ContractComplete && a.ContractId == "c-debug");
        }

        [Fact]
        public void DecideDebugCompletion_RefusesOnlyACommittedLaterResolution()
        {
            Assert.True(ContractDebugCompletePatch.DecideDebugCompletion(null));
            Assert.False(ContractDebugCompletePatch.DecideDebugCompletion(
                new CommittedFutureEntry(CommittedFutureKind.ContractComplete, "c1", 500, null, null)));
        }

        // catches: a debug completion of a contract the committed timeline completes later
        // (its row would come before the committed one and the walk would zero that result).
        [Fact]
        public void DebugCompletion_CommittedResolutionLater_IsRefusedWithTheResolutionText()
        {
            Ledger.AddAction(new GameAction { UT = 10, Type = GameActionType.ContractAccept, ContractId = "c1" });
            Ledger.AddAction(new GameAction { UT = 500, Type = GameActionType.ContractComplete, ContractId = "c1" });

            Assert.False(ContractDebugCompletePatch.ShouldAllowDebugCompletion("c1", "Explore the Mun"));

            Assert.Equal(1, dialogCount);
            Assert.Equal("Cannot complete \"Explore the Mun\"", dialogAction);
            Assert.Equal(StockUiReservationPredicates.ExplainContractCancel(
                CommittedFutureIndexCache.Current, "c1", 100, ReservationExplanation.DefaultDateFormatter).Body, dialogReason);
            Assert.Contains(logLines, l => l.Contains("[INFO][ContractDebugComplete]")
                && l.Contains("blocking debug-menu completion of guid=c1") && l.Contains("committed ContractComplete ut=500"));
        }

        [Fact]
        public void DebugCompletion_NoCommittedResolution_IsAllowed()
        {
            Ledger.AddAction(new GameAction { UT = 10, Type = GameActionType.ContractAccept, ContractId = "c2" });

            Assert.True(ContractDebugCompletePatch.ShouldAllowDebugCompletion("c2", "Free"));
            Assert.True(ContractDebugCompletePatch.ShouldAllowDebugCompletion("", "Empty"));
            Assert.Equal(0, dialogCount);
            Assert.Contains(logLines, l => l.Contains("[INFO][ContractDebugComplete]")
                && l.Contains("allowing debug-menu completion of guid=c2") && l.Contains("filed live-only"));
        }

        [Fact]
        public void DebugCompletePatches_ResolveTheirStockTargets()
        {
            Assert.NotNull(ContractDebugCompletePatch.ResolveTargetMethodForTesting());
            List<MethodBase> callers = ContractDebugCompleteCallerScopePatch.ResolveTargetMethodsForTesting();
            Assert.Equal(2, callers.Count);
            Assert.Contains(callers, m => m.Name == "OnLeftButtonClicked");
            Assert.Contains(callers, m => m.Name == "ContractsActive");
        }

        // catches: a ledger door that no longer stamps a row filed inside the scope (the scope
        // is entered only inside KSP, so a source gate is the unit-level witness).
        [Fact]
        public void Wiring_BothLedgerDoorsStamp_AndThePatchOpensTheScope()
        {
            string doors = ReadSource("GameActions/LedgerOrchestrator.LiveEvents.cs");
            Assert.Contains("CheatLedgerScope.StampIfActive(action, \"OnKscSpending\");", doors);
            Assert.Contains("CheatLedgerScope.StampIfActive(action, \"OnStrategyCurrencyConversion\");", doors);
            int stamp = doors.IndexOf("CheatLedgerScope.StampIfActive(action, \"OnKscSpending\");", StringComparison.Ordinal);
            int add = doors.IndexOf("Ledger.AddAction(action, LedgerRowWriter.StockApplied);", stamp, StringComparison.Ordinal);
            Assert.True(add > stamp, "the KSC door must stamp the row before it reaches the ledger");

            string patch = ReadSource("Patches/ContractDebugCompletePatch.cs");
            Assert.Contains("CheatLedgerScope.Enter(scope);", patch);
            Assert.Contains("GameStateRecorder.EnterClockCauseScope(scope);", patch);
            Assert.Contains("GameStateRecorder.ExitClockCauseScope(scope);", patch);
            Assert.Contains("CheatLedgerScope.Exit(scope);", patch);
        }

        private static string ReadSource(string file)
        {
            string path = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", file));
            Assert.True(File.Exists(path), "source file not found for scan: " + path);
            return SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(path));
        }
    }
}
