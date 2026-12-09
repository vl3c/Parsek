using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Patches;
using Xunit;
using Contract = Contracts.Contract;

namespace Parsek.Tests
{
    /// <summary>
    /// Phase 4 of the committed-value rule (plan section 2.5, design 3.13 rule 3): the click
    /// predicates. A purchase is refused when its cost is above what the pool can spend now
    /// (funds and science: the target; reputation: the running value less what the committed
    /// costs ahead need), and a Mission Control Decline when it would leave the spendable
    /// amount below <c>min(0, spendable)</c>. Open contracts' fail penalties are not held, and
    /// neither Accept nor Cancel is refused for a penalty (owner ruling 2026-12-09). Everything is
    /// inert while no committed cost lies ahead (V's ruling, plan 2.2), and every mark reads
    /// the decision its backstop reads.
    /// </summary>
    [Collection("Sequential")]
    public class ClickReservationTests : IDisposable
    {
        private const double Now = 1000.0;
        private readonly List<string> logLines = new List<string>();
        private readonly FundsModule funds = new FundsModule();
        private readonly ScienceModule science = new ScienceModule();
        private readonly ReputationModule reputation = new ReputationModule();
        private readonly ContractsModule contracts = new ContractsModule();
        private int dialogCount;
        private string dialogAction;
        private string dialogReason;
        private string dialogDetail;
        private double liveFunds = double.NaN;
        private double liveScience = double.NaN;
        private double liveRep = double.NaN;

        public ClickReservationTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            GameStateStore.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            GameStateStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            CommittedFutureIndexCache.ResetForTesting();
            StockPoolReference.ResetForTesting();
            ClickReservationGate.ResetForTesting();
            StrategyReservationGate.ResetForTesting();
            StockUiPartPurchase.ResetForTesting();
            LaunchReservation.ResetForTesting();
            KerbalHirePatch.HireCostProviderForTesting = null;
            KspStatePatcher.AllowNegativeCurrencyProviderForTesting = () => false;
            LedgerOrchestrator.Modules.Clear();
            LedgerOrchestrator.Modules.Register(science, RecalculationModuleSet.ModuleTier.FirstTier);
            LedgerOrchestrator.Modules.Register(contracts, RecalculationModuleSet.ModuleTier.FirstTier);
            LedgerOrchestrator.Modules.Register(funds, RecalculationModuleSet.ModuleTier.SecondTier);
            LedgerOrchestrator.Modules.Register(reputation, RecalculationModuleSet.ModuleTier.SecondTier);
            CommittedFutureIndexCache.NowUtProviderForTesting = () => Now;
            ClickReservationGate.LivePoolProviderForTesting = pool =>
                pool == StockPool.Funds ? liveFunds : pool == StockPool.Science ? liveScience : liveRep;
            ClickReservationGate.RepLossDeclinedProviderForTesting = () => 1.0;
            CommittedActionDialog.TestHookForTesting = (action, reason, detail) =>
            {
                dialogCount++;
                dialogAction = action;
                dialogReason = reason;
                dialogDetail = detail;
            };
        }

        public void Dispose()
        {
            CommittedActionDialog.TestHookForTesting = null;
            LedgerOrchestrator.Modules.Clear();
            KspStatePatcher.AllowNegativeCurrencyProviderForTesting = null;
            KerbalHirePatch.HireCostProviderForTesting = null;
            ClickReservationGate.ResetForTesting();
            StrategyReservationGate.ResetForTesting();
            StockUiPartPurchase.ResetForTesting();
            LaunchReservation.ResetForTesting();
            GameStateStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            CommittedFutureIndexCache.ResetForTesting();
            StockPoolReference.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ------------------------------------------------------------------ rows

        private static GameAction FundsSeed(double amount) => new GameAction
        {
            ActionId = "seedF", UT = 0, Type = GameActionType.FundsInitial, InitialFunds = (float)amount,
        };

        private static GameAction RepSeed(double amount) => new GameAction
        {
            ActionId = "seedR", UT = 0, Type = GameActionType.ReputationInitial, InitialReputation = (float)amount,
        };

        private static GameAction Upgrade(string id, double ut, float cost) => new GameAction
        {
            ActionId = id, UT = ut, Type = GameActionType.FacilityUpgrade, FacilityCost = cost,
        };

        private static GameAction Earn(string id, double ut, float amount) => new GameAction
        {
            ActionId = id, UT = ut, Type = GameActionType.FundsEarning, FundsAwarded = amount,
        };

        private static GameAction Strategy(string id, double ut, float repCost) => new GameAction
        {
            ActionId = id, UT = ut, Type = GameActionType.StrategyActivate, StrategyId = id,
            SetupReputationCost = repCost,
        };

        /// <summary>The L1.2 ledger: 120k, a committed 100k upgrade at day 50 (UT 5000).</summary>
        private void L12Ledger()
        {
            Ledger.AddAction(FundsSeed(120000));
            Ledger.AddAction(Upgrade("up", 5000, 100000));
            liveFunds = 20000; // the pool patch writes the target, 120k - 100k
        }

        /// <summary>The L1.2 ledger before the pool patch: the live pool still shows 120k, so a
        /// purchase stock allows can spend what the committed upgrade needs.</summary>
        private void L12LedgerUnpatched()
        {
            L12Ledger();
            liveFunds = 120000;
        }

        /// <summary>A committed accept of an open contract (no resolution on the ledger) with a
        /// large fail penalty and a deadline after now.</summary>
        private static GameAction OpenAccept(string key, double ut, float failPenalty) => new GameAction
        {
            ActionId = "accept-" + key, UT = ut, Type = GameActionType.ContractAccept, ContractId = key,
            DeadlineUT = 4000, FundsPenalty = failPenalty,
        };

        private static ClickReservationSnapshot Snap(double fundsSpendable, bool fundsAhead,
            double repSpendable = 0, bool repAhead = false)
        {
            var s = ClickReservationSnapshot.Inert(Now);
            s.Funds = new ClickPoolReserve
            {
                Pool = StockPool.Funds, CostAhead = fundsAhead, Spendable = fundsSpendable, Live = double.NaN,
            };
            s.Reputation = new ClickPoolReserve
            {
                Pool = StockPool.Reputation, CostAhead = repAhead, Spendable = repSpendable, Live = double.NaN,
            };
            return s;
        }

        // ------------------------------------------------------------------ the pure model

        [Fact]
        public void Compose_FundsSpendableIsTheTarget_WhenACostLiesAhead()
        {
            var r = ClickReservation.Compose(StockPool.Funds, true, 20000, 0, 20000);
            Assert.Equal(20000.0, r.Spendable, 6);
            Assert.Equal(20000.0, r.Target, 6);
            Assert.Equal(0.0, r.Need, 6);
            Assert.Equal(20000.0, ClickReservation.Compose(StockPool.Funds, false, 20000, 0, 20000).Spendable, 6);
        }

        [Fact]
        public void Compose_TheTargetIsReadNoHigherThanTheLivePool_AndNoLowerThanZero()
        {
            Assert.Equal(15000.0, ClickReservation.Compose(StockPool.Funds, true, 20000, 0, 15000).Spendable, 6);
            Assert.Equal(0.0, ClickReservation.Compose(StockPool.Funds, true, -5000, 0, double.NaN).Spendable, 6);
        }

        [Fact]
        public void Compose_ReputationIsRunningLessNeed()
        {
            var r = ClickReservation.Compose(StockPool.Reputation, true, 60, 40, 60);
            Assert.Equal(20.0, r.Spendable, 6);
            // A negative running value stays negative (reputation has no floor at 0).
            Assert.Equal(-50.0, ClickReservation.Compose(StockPool.Reputation, true, -10, 40, double.NaN).Spendable, 6);
        }

        [Fact]
        public void EvaluatePurchase_L12_OnlyTheCommittedUpgradeIsHeld()
        {
            // L1.2: 120k, a committed 100k upgrade: 20k spendable. The live pool still shows
            // 120k (not yet patched), so stock would allow 25k; the reservation refuses it.
            var snap = ClickReservationSnapshot.Inert(Now);
            snap.Funds = ClickReservation.Compose(StockPool.Funds, true, 20000, 0, 120000);
            var r = ClickReservation.EvaluatePurchase(snap, StockPool.Funds, 25000);
            Assert.True(r.Refused);
            Assert.Equal(20000.0, r.Spendable, 6);
            Assert.False(ClickReservation.EvaluatePurchase(snap, StockPool.Funds, 20000).Refused);
        }

        [Fact]
        public void EvaluatePurchase_IsInert_WithNoCostAhead()
        {
            var snap = ClickReservationSnapshot.Inert(Now);
            snap.Funds = ClickReservation.Compose(StockPool.Funds, false, 20000, 0, 20000);
            Assert.False(ClickReservation.EvaluatePurchase(snap, StockPool.Funds, 19000).Refused);
            Assert.False(ClickReservation.EvaluatePurchase(ClickReservationSnapshot.Inert(Now), StockPool.Reputation, 1e6).Refused);
        }

        [Fact]
        public void EvaluatePurchase_APlainShortageStaysStocks()
        {
            var snap = ClickReservationSnapshot.Inert(Now);
            snap.Funds = ClickReservation.Compose(StockPool.Funds, true, 20000, 0, 20000);
            // Stock refuses 25k itself (live 20k): Parsek does not.
            Assert.False(ClickReservation.EvaluatePurchase(snap, StockPool.Funds, 25000).Refused);
        }

        [Fact]
        public void EvaluatePurchase_AllowsWhatTheSpendableCovers()
        {
            var snap = ClickReservationSnapshot.Inert(Now);
            snap.Funds = ClickReservation.Compose(StockPool.Funds, true, 30000, 0, 80000);
            Assert.False(ClickReservation.EvaluatePurchase(snap, StockPool.Funds, 30000).Refused);
            Assert.True(ClickReservation.EvaluatePurchase(snap, StockPool.Funds, 30001).Refused);
        }

        [Fact]
        public void EvaluatePurchase_AStrategyIsRefusedByAnyOfItsPools()
        {
            var snap = Snap(100000, true, 5, true);
            var r = ClickReservation.EvaluatePurchase(snap, 1000, 0, 10);
            Assert.True(r.Refused);
            Assert.Equal(StockPool.Reputation, r.Pool);
            Assert.False(ClickReservation.EvaluatePurchase(snap, 1000, 0, 5).Refused);
        }

        [Fact]
        public void DeclineEffect_ChargesRepLossDeclined()
        {
            var e = ClickReservation.DeclineEffect(3, 0);
            Assert.Equal(-ClickReservation.CurvedLoss(3, 0), e.ReputationDelta, 6);
            Assert.Equal(0.0, e.FundsDelta, 6);
        }

        [Fact]
        public void CurvedLoss_IsStocksCurveAtTheCurrentReputation()
        {
            Assert.Equal(-ReputationModule.ApplyReputationCurve(-20f, 500f).actualDelta, ClickReservation.CurvedLoss(20, 500), 5);
            Assert.True(ClickReservation.CurvedLoss(20, 500) > 20.0); // losses amplified at high reputation
            Assert.Equal(0.0, ClickReservation.CurvedLoss(0, 500), 9);
        }

        [Fact]
        public void EvaluateContractClick_IsInert_WithNoCostAhead()
        {
            var worse = ClickReservation.DeclineEffect(1e6, 0);
            Assert.False(ClickReservation.EvaluateContractClick(Snap(-30000, false, -50, false), worse).Refused);
        }

        [Fact]
        public void EvaluateContractClick_ADeclineIsRefusedOnlyByReputation()
        {
            var decline = ClickReservation.DeclineEffect(5, 0);
            var r = ClickReservation.EvaluateContractClick(Snap(-30000, true, 2, true), decline);
            Assert.True(r.Refused);
            Assert.Equal(StockPool.Reputation, r.Pool);
            Assert.False(ClickReservation.EvaluateContractClick(Snap(-30000, true, 2, false), decline).Refused);
        }

        [Fact]
        public void NeedOfRowsAfter_IsTheDeepestDipUpToTheLastCost()
        {
            var a = new GameAction();
            var rows = new List<ReservedFloorRow>
            {
                new ReservedFloorRow { Action = a, Delta = 10 },
                new ReservedFloorRow { Action = a, Delta = -40, IsCost = true },
                new ReservedFloorRow { Action = a, Delta = -30, FloorLimited = true }, // left out
                new ReservedFloorRow { Action = a, Delta = -25, Synthetic = true },    // left out
                new ReservedFloorRow { Action = a, Delta = -5, IsCost = true },
                new ReservedFloorRow { Action = a, Delta = -100 },                     // after the last cost
            };
            int costRows;
            Assert.Equal(35.0, ReservedFloorPlan.NeedOfRowsAfter(rows, out costRows), 9);
            Assert.Equal(2, costRows);
            Assert.Equal(0.0, ReservedFloorPlan.NeedOfRowsAfter(new List<ReservedFloorRow>
            {
                new ReservedFloorRow { Action = a, Delta = -50 },
            }, out costRows), 9);
            Assert.Equal(0, costRows);
        }

        [Fact]
        public void ReasonText_IsOneHouseStyleSentence()
        {
            var t = ReservationExplanation.ClickReserve();
            Assert.Equal("Reserved for later costs", t.Title);
            Assert.Equal("Reserved for later costs, blocked by timeline.", t.Body);
            Assert.Equal("Needs 100,000 funds, 0 free.",
                ReservationExplanation.ClickReservePurchaseDetail(StockPool.Funds, 100000, -30000));
            Assert.Equal("Short by 5.5 reputation.", ReservationExplanation.ClickReserveShortDetail(StockPool.Reputation, 5.5));
            Assert.True(t.Body.All(c => c < 128));
        }

        [Fact]
        public void ReasonText_MissionControlClicksNameTheirOwnPenalty()
        {
            Assert.Equal("Decline penalty would spend reputation reserved for later costs, blocked by timeline.",
                ReservationExplanation.ContractDeclineReserve(StockPool.Reputation));
            Assert.Equal("Decline penalty would spend reputation reserved for later costs, blocked by timeline. "
                + "Short by 2.5 reputation.",
                ClickReservationGate.DeclineReason(new ContractClickRefusal
                    { Refused = true, Pool = StockPool.Reputation, Shortfall = 2.5 }));
        }

        // ------------------------------------------------------------------ the gate over the ledger

        [Fact]
        public void Gate_NoCostAhead_IsInertAndRunsNoProbe()
        {
            Ledger.AddAction(FundsSeed(120000));
            Ledger.AddAction(Earn("e", 500, 1000));
            Ledger.AddAction(OpenAccept("y", 400, 50000f));
            liveFunds = 121000;
            var snap = ClickReservationGate.Current();
            Assert.False(snap.AnyCostAhead);
            Assert.Equal(0, ClickReservationGate.ProbeCount);
            Assert.False(ClickReservationGate.EvaluatePurchaseNow(StockPool.Funds, 120000, "test").Refused);
        }

        [Fact]
        public void Gate_APastCostIsNotAhead()
        {
            Ledger.AddAction(FundsSeed(120000));
            Ledger.AddAction(Upgrade("up", 500, 100000));
            liveFunds = 20000;
            Assert.False(ClickReservationGate.Current().AnyCostAhead);
            Assert.Equal(0, ClickReservationGate.ProbeCount);
        }

        [Fact]
        public void Gate_L12_ThePurchaseIsRefusedAndTheReasonNamesTheNumbers()
        {
            L12LedgerUnpatched();
            var snap = ClickReservationGate.Current();
            Assert.True(snap.Funds.CostAhead);
            Assert.Equal(20000.0, snap.Funds.Target, 3);
            Assert.Equal(20000.0, snap.Funds.Spendable, 3);
            Assert.DoesNotContain("openRes", snap.Describe());
            Assert.DoesNotContain("openContracts", snap.Describe());

            var r = ClickReservationGate.EvaluatePurchaseNow(StockPool.Funds, 25000, "test upgrade");
            Assert.True(r.Refused);
            Assert.Contains(logLines, l => l.Contains("[ClickReserve]") && l.Contains("Purchase refused")
                && l.Contains("test upgrade"));
            Assert.Equal("Reserved for later costs, blocked by timeline. Needs 25,000 funds, 20,000 free.",
                ClickReservationGate.PurchaseReason(r));
        }

        [Fact]
        public void Gate_TheTargetIsSpendable()
        {
            L12Ledger();
            Assert.False(ClickReservationGate.EvaluatePurchaseNow(StockPool.Funds, 20000, "t").Refused);
        }

        // Owner ruling 2026-12-09: an open Active contract's fail penalty is not held. Two
        // committed accepts with no resolution on the ledger and fail penalties far above the
        // pool leave the spendable at the target and refuse no purchase the target covers.
        [Fact]
        public void Gate_OpenActiveContractsWithBigPenalties_HoldNothing()
        {
            L12Ledger();
            Ledger.AddAction(OpenAccept("y", 400, 50000f));
            Ledger.AddAction(OpenAccept("z", 450, 65000f));
            liveFunds = 20000;
            var snap = ClickReservationGate.Current();
            Assert.True(snap.Funds.CostAhead);
            Assert.Equal(20000.0, snap.Funds.Spendable, 3);
            Assert.False(ClickReservationGate.EvaluatePurchaseNow(StockPool.Funds, 20000, "upgrade").Refused);
            Assert.False(LaunchReservation.EvaluateLaunchNow(19999).Refused);
            Assert.Equal(0, dialogCount);
        }

        [Fact]
        public void Gate_ReputationNeedComesFromTheCommittedStrategyAhead()
        {
            Ledger.AddAction(RepSeed(60));
            Ledger.AddAction(Strategy("s", 5000, 40));
            liveRep = 60;
            var snap = ClickReservationGate.Current();
            Assert.True(snap.Reputation.CostAhead);
            Assert.False(snap.Funds.CostAhead);
            Assert.InRange(snap.Reputation.Need, 39.0, 42.0);
            Assert.InRange(snap.Reputation.Spendable, 18.0, 21.0);
            Assert.True(ClickReservationGate.EvaluatePurchaseNow(0, 0, 25, "strategy").Refused);
            Assert.False(ClickReservationGate.EvaluatePurchaseNow(0, 0, 15, "strategy").Refused);
            // A funds purchase is not refused: no funds cost lies ahead.
            Assert.False(ClickReservationGate.EvaluatePurchaseNow(StockPool.Funds, 1e9, "funds").Refused);
        }

        [Fact]
        public void Gate_TheProbeIsCachedUntilTheClockReachesTheNextRow()
        {
            L12Ledger();
            ClickReservationGate.Current();
            ClickReservationGate.Current();
            Assert.Equal(1, ClickReservationGate.ProbeCount);
            CommittedFutureIndexCache.NowUtProviderForTesting = () => 4999.0;
            ClickReservationGate.Current();
            Assert.Equal(1, ClickReservationGate.ProbeCount);
            Ledger.AddAction(Earn("later", 6000, 5));
            ClickReservationGate.Current();
            Assert.Equal(2, ClickReservationGate.ProbeCount);
        }

        [Fact]
        public void Gate_ReplayBypassesEveryDecision()
        {
            L12LedgerUnpatched();
            Assert.True(ClickReservationGate.EvaluatePurchaseNow(StockPool.Funds, 25000, "before").Refused);
            GameStateRecorder.IsReplayingActions = true;
            try
            {
                Assert.False(ClickReservationGate.EvaluatePurchaseNow(StockPool.Funds, 25000, "t").Refused);
            }
            finally
            {
                GameStateRecorder.IsReplayingActions = false;
            }
        }

        // Review of c86c5b9 (obs 3): the snapshot runs inside stock click prefixes and the funds
        // tooltip, so a Parsek fault fails OPEN to the inert snapshot with one Warn.
        [Fact]
        public void Gate_AFaultFailsOpenToTheInertSnapshot_AndWarns()
        {
            L12LedgerUnpatched();
            Assert.True(ClickReservationGate.EvaluatePurchaseNow(StockPool.Funds, 25000, "before").Refused);
            ClickReservationGate.SnapshotFaultForTesting = () => { throw new InvalidOperationException("boom"); };
            var snap = ClickReservationGate.Current();
            Assert.False(snap.AnyCostAhead);
            Assert.False(ClickReservationGate.EvaluatePurchaseNow(StockPool.Funds, 25000, "during").Refused);
            Assert.False(LaunchReservation.EvaluateLaunchNow(25000).Refused);
            // The Mission Control backstops read the same snapshot: no refusal, no dialog.
            dialogCount = 0;
            Assert.Null(ClickReservationGate.InputFor(snap, 1.0).Snapshot.AnyCostAhead
                ? (object)"refusing" : null);
            Assert.Equal(0, dialogCount);
            Assert.Contains(logLines, l => l.Contains("[ClickReserve]") && l.Contains("[WARN]")
                && l.Contains("failing open") && l.Contains("boom"));
            ClickReservationGate.SnapshotFaultForTesting = null;
            Assert.True(ClickReservationGate.EvaluatePurchaseNow(StockPool.Funds, 25000, "after").Refused);
        }

        // ------------------------------------------------------------------ Mission Control

        private static CommittedFutureIndex EmptyIndex() =>
            CommittedFutureIndex.Build(new GameAction[0], id => false, id => null, null);

        private static ContractReserveInput Input(ClickReservationSnapshot snap) =>
            ClickReservationGate.InputFor(snap, 1.0);

        // Owner ruling 2026-12-09: Accept only pays an advance, so a fail penalty of any size
        // never refuses it, whether the pool has room, none at all, or is already short. The
        // reservation input carries no contract money at all.
        [Fact]
        public void McDecide_AnAcceptWithAHugeFailPenalty_IsNotRefused()
        {
            foreach (var snap in new[] { Snap(20000, true), Snap(70813, true), Snap(-10000, true) })
            {
                var d = MissionControlStockAnnotation.Decide(EmptyIndex(), Now, "c1", Contract.State.Offered,
                    ReservationExplanation.DefaultDateFormatter, null, false, double.PositiveInfinity, Input(snap));
                Assert.False(MissionControlStockAnnotation.BlocksAccept(d));
                Assert.False(d.Blocked);
                Assert.Equal(StockUiDecorationKind.None, d.Kind);
                dialogCount = 0;
                Assert.True(ContractAcceptPatch.ShouldAllowAccept("c1", "Orbit Kerbin", Contract.State.Offered, false, false));
                Assert.Equal(0, dialogCount);
                Assert.True(ContractConfiguratorCompat.FilterCanAccept(true, d, false));
            }
        }

        // Owner ruling 2026-12-09: a Cancel's charge lands on the pool like a failure and the
        // walk floors it into debt (design 3.13 part 4), so the reservation never refuses one,
        // even on a pool already short.
        [Fact]
        public void McDecide_ACancelIsNeverRefusedForItsPenalty()
        {
            foreach (var snap in new[] { Snap(20000, true), Snap(0, true, 0, true), Snap(-30000, true, -5, true) })
            {
                var d = MissionControlStockAnnotation.Decide(EmptyIndex(), Now, "c1", Contract.State.Active,
                    ReservationExplanation.DefaultDateFormatter, null, false, double.PositiveInfinity, Input(snap));
                Assert.False(MissionControlStockAnnotation.BlocksCancel(d));
                Assert.False(d.Blocked);
                dialogCount = 0;
                Assert.True(ContractCancelPatch.ShouldAllowCancel("c1", "Orbit Kerbin"));
                Assert.Equal(0, dialogCount);
            }
        }

        [Fact]
        public void McDecide_ARefusedDeclineLeavesAcceptOpen()
        {
            var d = MissionControlStockAnnotation.Decide(EmptyIndex(), Now, "c1", Contract.State.Offered,
                ReservationExplanation.DefaultDateFormatter, null, false, double.PositiveInfinity,
                Input(Snap(20000, true, 0.5, true)));
            Assert.Equal(StockUiDecorationKind.ContractReserve, d.Kind);
            Assert.True(d.Blocked);
            Assert.False(d.Marked);
            Assert.False(MissionControlStockAnnotation.BlocksAccept(d));
            Assert.True(MissionControlStockAnnotation.BlocksDecline(d));
            Assert.Equal(MissionControlStockAnnotation.DeclineDetailHeading, MissionControlStockAnnotation.DetailHeadingFor(d));
            Assert.StartsWith("Decline penalty would spend reputation reserved for later costs, blocked by timeline. Short by ",
                d.Why);
            Assert.EndsWith(" reputation.", d.Why);
        }

        [Fact]
        public void McDecide_IsUnchangedWithNoCostAheadOrNoInput()
        {
            foreach (var input in new[] { null, Input(ClickReservationSnapshot.Inert(Now)) })
            {
                foreach (var state in new[] { Contract.State.Offered, Contract.State.Active })
                {
                    var d = MissionControlStockAnnotation.Decide(EmptyIndex(), Now, "c1", state,
                        ReservationExplanation.DefaultDateFormatter, null, false, double.PositiveInfinity, input);
                    Assert.Equal(StockUiDecorationKind.None, d.Kind);
                    Assert.False(d.Blocked);
                    Assert.Equal(StockUiReserveButtons.None, d.ReserveButtons);
                }
            }
        }

        // Review of c86c5b9 (obs 2): stock first, as for purchases. A Decline stock itself
        // refuses gets no Parsek heading or reason, and its backstop leaves it to stock.
        [Fact]
        public void McDecide_ADeclineStockRefusesIsLeftToStock()
        {
            var stockRefusesDecline = Input(Snap(20000, true, 0.5, true));
            stockRefusesDecline.StockAllowsDecline = false;
            var d = MissionControlStockAnnotation.Decide(EmptyIndex(), Now, "k", Contract.State.Offered,
                ReservationExplanation.DefaultDateFormatter, null, false, double.PositiveInfinity, stockRefusesDecline);
            Assert.False(d.Blocked);
            Assert.Equal(StockUiDecorationKind.None, d.Kind);
            Assert.Equal("stock text", MissionControlStockAnnotation.ComposeDetailText("stock text", d));
            dialogCount = 0;
            Assert.True(ContractDeclinePatch.ShouldAllowDecline("k", "K", stockRefusesDecline));
            Assert.Equal(0, dialogCount);
            // The same inputs with stock allowing are refused (the cell above is not vacuous).
            Assert.True(MissionControlStockAnnotation.BlocksDecline(MissionControlStockAnnotation.Decide(EmptyIndex(), Now, "k",
                Contract.State.Offered, ReservationExplanation.DefaultDateFormatter, null, false, double.PositiveInfinity,
                Input(Snap(20000, true, 0.5, true)))));
        }

        [Fact]
        public void McDecide_ACommittedAcceptKeepsPrecedence()
        {
            var index = CommittedFutureIndex.Build(new[]
            {
                new GameAction { UT = 3000, Type = GameActionType.ContractAccept, ContractId = "c1" },
            }, id => false, id => null, null);
            var d = MissionControlStockAnnotation.Decide(index, Now, "c1", Contract.State.Offered,
                ReservationExplanation.DefaultDateFormatter, null, false, double.PositiveInfinity,
                Input(Snap(20000, true)));
            Assert.Equal(StockUiDecorationKind.ContractAccept, d.Kind);
            Assert.Equal(StockUiReserveButtons.None, d.ReserveButtons);
        }

        [Fact]
        public void McDecide_AutoAcceptContractsAreLeftAlone()
        {
            var d = MissionControlStockAnnotation.Decide(EmptyIndex(), Now, "c1", Contract.State.Offered,
                ReservationExplanation.DefaultDateFormatter, null, true, double.PositiveInfinity,
                Input(Snap(20000, true)));
            Assert.False(d.Blocked);
        }

        [Fact]
        public void McDecide_ARefusedDeclineAlone_GreysDeclineOnly()
        {
            var d = MissionControlStockAnnotation.Decide(EmptyIndex(), Now, "c1", Contract.State.Offered,
                ReservationExplanation.DefaultDateFormatter, null, false, double.PositiveInfinity,
                Input(Snap(1e9, false, 0.5, true)));
            Assert.Equal(StockUiDecorationKind.ContractReserve, d.Kind);
            Assert.False(MissionControlStockAnnotation.BlocksAccept(d));
            Assert.True(MissionControlStockAnnotation.BlocksDecline(d));
            Assert.Equal(MissionControlStockAnnotation.DeclineDetailHeading, MissionControlStockAnnotation.DetailHeadingFor(d));
            Assert.StartsWith("Decline penalty would spend reputation reserved for later costs, "
                + "blocked by timeline. Short by ", d.Why);
            bool accept, decline, cancel;
            MissionControlStockAnnotation.GreyedButtons(d, out accept, out decline, out cancel);
            Assert.False(accept);
            Assert.True(decline);
            Assert.False(cancel);
        }

        [Fact]
        public void McDecide_ASlotBlockGainsARefusedDecline()
        {
            var index = CommittedFutureIndex.Build(new[]
            {
                new GameAction { UT = 5000, Type = GameActionType.ContractAccept, ContractId = "c", RecordingId = "rec" },
            }, id => id == "rec", id => id == "rec" ? "Mun Lander 3" : null, null);
            var slots = ContractSlotReservation.Forecast(index, new[] { "a" }, 2, Now);
            Assert.True(slots.BlocksNewAcceptNow);
            var d = MissionControlStockAnnotation.Decide(index, Now, "c1", Contract.State.Offered,
                ReservationExplanation.DefaultDateFormatter, slots, false, double.PositiveInfinity,
                Input(Snap(1e9, false, 0.5, true)));
            Assert.Equal(StockUiDecorationKind.ContractSlot, d.Kind);
            Assert.True(MissionControlStockAnnotation.BlocksAccept(d));
            Assert.True(MissionControlStockAnnotation.BlocksDecline(d));
            Assert.Equal(MissionControlStockAnnotation.DetailHeading, MissionControlStockAnnotation.DetailHeadingFor(d));
        }

        [Fact]
        public void McBackstops_PairWithTheGreyedButtons_OverAGrid()
        {
            // Pairing rule: each backstop refuses exactly when the decision greys its button.
            var repLosses = new[] { 0.0, 1.0, 8.0 };
            var snaps = new[]
            {
                Snap(20000, true, 3, true), Snap(-30000, true, -5, true), Snap(1e6, false, 0.5, true),
                Snap(0, false), ClickReservationSnapshot.Inert(Now),
            };
            int cells = 0, refusals = 0;
            foreach (var loss in repLosses)
            {
                foreach (var s in snaps)
                {
                    var input = ClickReservationGate.InputFor(s, loss);
                    var offered = MissionControlStockAnnotation.Decide(EmptyIndex(), Now, "k", Contract.State.Offered,
                        ReservationExplanation.DefaultDateFormatter, null, false, double.PositiveInfinity, input);
                    var active = MissionControlStockAnnotation.Decide(EmptyIndex(), Now, "k", Contract.State.Active,
                        ReservationExplanation.DefaultDateFormatter, null, false, double.PositiveInfinity, input);
                    dialogCount = 0;
                    bool acceptAllowed = ContractAcceptPatch.ShouldAllowAccept("k", "K", Contract.State.Offered, false, false);
                    bool declineAllowed = ContractDeclinePatch.ShouldAllowDecline("k", "K", input);
                    bool cancelAllowed = ContractCancelPatch.ShouldAllowCancel("k", "K");
                    Assert.True(acceptAllowed);
                    Assert.False(MissionControlStockAnnotation.BlocksAccept(offered));
                    Assert.Equal(MissionControlStockAnnotation.BlocksDecline(offered), !declineAllowed);
                    Assert.Equal(MissionControlStockAnnotation.BlocksCancel(active), !cancelAllowed);
                    int refused = (acceptAllowed ? 0 : 1) + (declineAllowed ? 0 : 1) + (cancelAllowed ? 0 : 1);
                    Assert.Equal(refused, dialogCount);
                    refusals += refused;
                    cells++;
                }
            }
            Assert.Equal(15, cells);
            Assert.True(refusals > 3, "the grid must exercise refusals, not only allows");
        }

        [Fact]
        public void McDeclineBackstop_ShowsTheSameReasonAsThePanel()
        {
            var input = Input(Snap(20000, true, 0.5, true));
            var d = MissionControlStockAnnotation.Decide(EmptyIndex(), Now, "k", Contract.State.Offered,
                ReservationExplanation.DefaultDateFormatter, null, false, double.PositiveInfinity, input);
            Assert.False(ContractDeclinePatch.ShouldAllowDecline("k", "Orbit Kerbin", input));
            Assert.Equal("Cannot decline \"Orbit Kerbin\"", dialogAction);
            Assert.Equal(d.Why, dialogReason);
            var detail = MissionControlStockAnnotation.ComposeDetailText("stock text", d);
            Assert.Contains(MissionControlStockAnnotation.DeclineDetailHeading, detail);
            Assert.Contains(d.Why, detail);
        }

        // ------------------------------------------------------------------ purchases

        [Fact]
        public void LayerPurchase_MarksAndBlocks_AndACommittedBlockKeepsItsReason()
        {
            var refused = new PurchaseRefusal { Refused = true, Pool = StockPool.Funds, Cost = 10000, Spendable = -30000 };
            var d = ClickReservationGate.LayerPurchase(new StockUiDecoration { Id = "f" }, refused);
            Assert.Equal(StockUiDecorationKind.ContractReserve, d.Kind);
            Assert.True(d.Marked);
            Assert.True(d.Blocked);
            Assert.Equal(ClickReservationGate.PurchaseReason(refused), d.Why);
            var committed = new StockUiDecoration
            {
                Id = "f", Kind = StockUiDecorationKind.FacilityUpgrade, Marked = true, Blocked = true, Why = "x",
            };
            Assert.Equal("x", ClickReservationGate.LayerPurchase(committed, refused).Why);
            Assert.False(ClickReservationGate.LayerPurchase(new StockUiDecoration(), default(PurchaseRefusal)).Blocked);
        }

        [Fact]
        public void FacilityUpgradeBackstop_RefusesForTheReserve_AndOpensNoScope()
        {
            L12LedgerUnpatched();
            bool allowed = FacilityUpgradeSpendPatch.BlockOrOpenScope("SpaceCenter/Administration", null,
                "SpaceCenter/Administration", true, 120000, 25000);
            Assert.False(allowed);
            Assert.Equal(1, dialogCount);
            Assert.Equal(ReservationExplanation.ClickReserve().Body, dialogReason);
            Assert.Equal("Needs 25,000 funds, 20,000 free.", dialogDetail);
        }

        [Fact]
        public void FacilityUpgradeBackstop_IsInertWithNoCostAhead()
        {
            Ledger.AddAction(FundsSeed(120000));
            Ledger.AddAction(OpenAccept("y", 400, 500000f));
            liveFunds = 120000;
            bool allowed = FacilityUpgradeSpendPatch.BlockOrOpenScope("SpaceCenter/Administration", null,
                "SpaceCenter/Administration", true, 120000, 10000);
            Assert.True(allowed);
            Assert.Equal(0, dialogCount);
            FacilityUpgradeCapture.EndScope("test");
        }

        [Fact]
        public void HireBackstopAndMark_ReadOneDecision()
        {
            L12LedgerUnpatched();
            double hireCost = 25000;
            KerbalHirePatch.HireCostProviderForTesting = () => hireCost;
            var r = KerbalHirePatch.EvaluateHireReserveNow();
            Assert.True(r.Refused);
            var mark = ClickReservationGate.LayerPurchase(new StockUiDecoration
            {
                Screen = StockUiScreen.AstronautComplex, Tab = StockUiDecorationQuery.AstronautApplicantsTab, Id = "Bob",
            }, r);
            var row = StockUiAstronautDecoration.Decide(mark, StockUiDecorationQuery.AstronautApplicantsTab, "Pilot", true, null);
            Assert.True(row.DisableButton);
            Assert.Equal(mark.Why, row.DisabledCaption);
            Assert.Null(row.Label); // the applicant's trait line stays stock's
            Assert.True(KerbalHirePatch.TryRefuseHireReserve("Bob"));
            Assert.Equal("Cannot hire \"Bob\"", dialogAction);

            hireCost = 2000;
            Assert.False(KerbalHirePatch.EvaluateHireReserveNow().Refused);
            Assert.False(KerbalHirePatch.TryRefuseHireReserve("Bob"));
        }

        [Fact]
        public void PartPurchaseLayer_BlocksWithTheSharedReason()
        {
            var refused = new PurchaseRefusal { Refused = true, Pool = StockPool.Funds, Cost = 800, Spendable = 100 };
            var d = StockUiPartPurchase.LayerReserve(new StockUiPartPurchase.Decision { PartName = "p", UT = double.NaN }, refused);
            Assert.True(d.Blocked);
            Assert.Equal("Reserved for later costs, blocked by timeline. Needs 800 funds, 100 free.", d.Why);
            var committed = new StockUiPartPurchase.Decision { PartName = "p", Blocked = true, Why = "c", UT = 5 };
            Assert.Equal("c", StockUiPartPurchase.LayerReserve(committed, refused).Why);
        }

        [Fact]
        public void PartUpgrade_TheGreyedTooltipAndTheBackstopReadTheReserve()
        {
            L12LedgerUnpatched();
            GameStateRecorder.BypassEntryPurchaseAfterResearchProviderForTesting = () => false;
            StockUiPartUpgradePurchase.UnlockedInStockProviderForTesting = n => false;
            var up = new PartUpgradeHandler.Upgrade { name = "ReactionWheelTorqueUpgrade", title = "Wheel", entryCost = 25000f };

            var d = StockUiPartUpgradePurchase.DecideLive(up);
            Assert.True(d.Blocked);
            Assert.Equal("Reserved for later costs, blocked by timeline. Needs 25,000 funds, 20,000 free.", d.Why);
            Assert.True(StockUiPartUpgradePurchase.TryBlockPurchase(up, "test", showDialog: true));
            Assert.Equal("Cannot purchase \"Wheel\"", dialogAction);
            Assert.Equal(d.Why, dialogReason);
            Assert.Contains(logLines, l => l.Contains("[ClickReserve]") && l.Contains("part upgrade ReactionWheelTorqueUpgrade"));

            // A free upgrade, or one the spendable covers: nothing to refuse.
            Assert.False(StockUiPartUpgradePurchase.DecideLive(
                new PartUpgradeHandler.Upgrade { name = "free", entryCost = 0f }).Blocked);
            Assert.False(StockUiPartUpgradePurchase.DecideLive(
                new PartUpgradeHandler.Upgrade { name = "cheap", title = "Cheap", entryCost = 4000f }).Blocked);
        }

        [Fact]
        public void StrategySetup_IsRefusedByTheReputationReserve_InsideTheOneActivationDecision()
        {
            Ledger.AddAction(RepSeed(60));
            Ledger.AddAction(Strategy("committed", 5000, 40));
            liveRep = 60;
            StrategyReservationGate.ActiveStrategyIdsProviderForTesting = () => new List<string>();
            StrategyReservationGate.SlotLimitProviderForTesting = () => 5;
            StrategyReservationGate.StockCanBeActivatedProviderForTesting = id => true;
            StrategyReservationGate.SetupCostsProviderForTesting = id => id == "big"
                ? new double[] { 0, 0, 30 } : new double[] { 0, 0, 5 };
            ReservationText text;
            Assert.True(StrategyReservationGate.TryRefuseActivation("big", true, out text));
            Assert.Equal(ReservationExplanation.ClickReserve().Title, text.Title);
            Assert.StartsWith(ReservationExplanation.ClickReserve().Body, text.Body);
            Assert.False(StrategyReservationGate.TryRefuseActivation("small", true, out text));
            // Stock refusing first: stock's verdict stands, no Parsek refusal.
            Assert.False(StrategyReservationGate.TryRefuseActivation("big", false, out text));
        }

        // Review of c86c5b9 (blocker): stock charges a strategy's reputation setup through its
        // curve (Strategy.Activate -> Reputation.AddReputation), and the walk curves the
        // committed cost the need is made of, so the click compares the CURVED charge.
        [Fact]
        public void Gate_AStrategyReputationCostIsComparedAfterStocksCurve()
        {
            Ledger.AddAction(RepSeed(600));
            Ledger.AddAction(Strategy("c", 5000, 300));
            liveRep = 600;
            var snap = ClickReservationGate.Current();
            Assert.True(snap.Reputation.CostAhead);
            double raw = Math.Floor(snap.Reputation.Spendable) - 1.0;
            double charged = ClickReservation.CurvedLoss(raw, liveRep);
            Assert.True(charged > snap.Reputation.Spendable, "the repro needs a raw cost whose curved charge digs in");
            var r = ClickReservationGate.EvaluatePurchaseNow(0, 0, raw, "strategy");
            Assert.True(r.Refused);
            Assert.Equal(StockPool.Reputation, r.Pool);
            Assert.Equal(charged, r.Charged, 6);
            // A raw cost whose curved charge fits is allowed, and leaves the need.
            double fits = raw;
            while (ClickReservation.CurvedLoss(fits, liveRep) > snap.Reputation.Spendable) fits -= 1.0;
            Assert.False(ClickReservationGate.EvaluatePurchaseNow(0, 0, fits, "strategy").Refused);
            Assert.True(liveRep - ClickReservation.CurvedLoss(fits, liveRep) >= snap.Reputation.Need - 1e-3);
        }

        [Fact]
        public void EvaluatePurchase_AnAllowedReputationCostNeverLeavesLessThanTheNeed_OverAGrid()
        {
            int cases = 0, breaches = 0, refusals = 0;
            foreach (double rep in new[] { 50.0, 100.0, 200.0, 400.0, 600.0, 800.0, 900.0, 990.0 })
            foreach (double committed in new[] { 5.0, 10.0, 25.0, 50.0, 100.0, 200.0, 400.0 })
            {
                double need = ClickReservation.CurvedLoss(committed, rep);
                var snap = ClickReservationSnapshot.Inert(Now);
                snap.Reputation = ClickReservation.Compose(StockPool.Reputation, true, rep, need, rep);
                // Coarse below the boundary, every unit across it (where the raw and the
                // curved comparison disagree); the curve costs one step per unit of loss.
                double top = Math.Floor(snap.Reputation.Spendable);
                for (double x = 1; x <= rep; x += (x < top - 40 ? 25 : 1))
                {
                    cases++;
                    var r = ClickReservation.EvaluatePurchase(snap, StockPool.Reputation, x);
                    if (r.Refused) { refusals++; continue; }
                    double after = rep - ClickReservation.CurvedLoss(x, rep);
                    if (after - ClickReservation.CurvedLoss(committed, after) < -0.01) breaches++;
                }
            }
            Assert.True(refusals > 0);
            Assert.Equal(0, breaches);
            Assert.True(cases > 500);
        }

        [Fact]
        public void StrategySetup_TheReasonNamesTheCurvedReputation()
        {
            Ledger.AddAction(RepSeed(600));
            Ledger.AddAction(Strategy("committed", 5000, 300));
            liveRep = 600;
            double raw = Math.Floor(ClickReservationGate.Current().Reputation.Spendable) - 1.0;
            StrategyReservationGate.ActiveStrategyIdsProviderForTesting = () => new List<string>();
            StrategyReservationGate.SlotLimitProviderForTesting = () => 5;
            StrategyReservationGate.StockCanBeActivatedProviderForTesting = id => true;
            StrategyReservationGate.SetupCostsProviderForTesting = id => new double[] { 0, 0, raw };
            ReservationText text;
            Assert.True(StrategyReservationGate.TryRefuseActivation("big", true, out text));
            string curved = ClickReservation.FormatAmount(StockPool.Reputation, ClickReservation.CurvedLoss(raw, liveRep));
            Assert.Contains("Needs " + curved + " reputation", text.Body);
        }

        [Fact]
        public void StrategySetup_IsNotRefusedWithNoCostAhead()
        {
            Ledger.AddAction(RepSeed(60));
            liveRep = 60;
            StrategyReservationGate.ActiveStrategyIdsProviderForTesting = () => new List<string>();
            StrategyReservationGate.SlotLimitProviderForTesting = () => 5;
            StrategyReservationGate.SetupCostsProviderForTesting = id => new double[] { 1e9, 1e9, 1e9 };
            ReservationText text;
            Assert.False(StrategyReservationGate.TryRefuseActivation("any", true, out text));
        }

        // ------------------------------------------------------------------ launch

        [Fact]
        public void Launch_TheStockTestFailsWithTheReason_OnlyWhenRefused()
        {
            var refused = new PurchaseRefusal { Refused = true, Pool = StockPool.Funds, Cost = 12000, Spendable = 3000 };
            Assert.False(LaunchReservation.LaunchTestResult(true, refused));
            Assert.True(LaunchReservation.LaunchTestResult(true, default(PurchaseRefusal)));
            Assert.False(LaunchReservation.LaunchTestResult(false, default(PurchaseRefusal)));
            Assert.Equal("Not enough funds.\n\nReserved for later costs, blocked by timeline. "
                + "Needs 12,000 funds, 3,000 free.", LaunchReservation.ComposeWarningDescription("Not enough funds.", refused));
            Assert.Equal("stock", LaunchReservation.ComposeWarningDescription("stock", default(PurchaseRefusal)));
        }

        [Fact]
        public void Launch_TheButtonIsGreyedWhileRefused_AndGivenBackOnlyByParsek()
        {
            Assert.False(LaunchReservation.LaunchButtonInteractable(true, true, false).Value);
            Assert.True(LaunchReservation.LaunchButtonInteractable(true, false, true).Value);
            Assert.False(LaunchReservation.LaunchButtonInteractable(false, false, true).Value);
            Assert.Null(LaunchReservation.LaunchButtonInteractable(true, false, false));
            Assert.Null(LaunchReservation.LaunchButtonInteractable(false, true, false));
        }

        [Fact]
        public void Launch_TheMarkAndTheBackstopReadOneDecision()
        {
            L12LedgerUnpatched();
            var r = LaunchReservation.EvaluateLaunchNow(25000);
            Assert.True(r.Refused);
            Assert.False(LaunchReservation.LaunchTestResult(true, r));
            Assert.False(LaunchReservation.LaunchButtonInteractable(true, r.Refused, false).Value);
            var ok = LaunchReservation.EvaluateLaunchNow(15000);
            Assert.False(ok.Refused);
            Assert.True(LaunchReservation.LaunchTestResult(true, ok));
        }

        // Review of c86c5b9 (obs 1): the flyout's per-site Launch buttons, which stock never
        // greys, carry the same decision; Parsek gives back only what it greyed.
        [Fact]
        public void Launch_TheFlyoutSiteButtons_FollowTheDecision_AndAreGivenBackOnlyByParsek()
        {
            Assert.False(LaunchReservation.SiteButtonInteractable(true, false).Value);
            Assert.False(LaunchReservation.SiteButtonInteractable(true, true).Value);
            Assert.True(LaunchReservation.SiteButtonInteractable(false, true).Value);
            Assert.Null(LaunchReservation.SiteButtonInteractable(false, false));
            L12LedgerUnpatched();
            var r = LaunchReservation.EvaluateLaunchNow(25000);
            Assert.True(r.Refused);
            Assert.Equal(!LaunchReservation.LaunchTestResult(true, r), !LaunchReservation.SiteButtonInteractable(r.Refused, false).GetValueOrDefault(true));
        }

        // Re-review of 478da5e (obs 3): with nothing refused and nothing greyed the flyout mark
        // returns before it scans for flyouts (FindObjectsOfType is a Unity call that throws
        // headless, so reaching it fails this cell).
        [Fact]
        public void Launch_TheFlyoutMark_DoesNoWork_WithNothingRefusedOrGreyed()
        {
            Parsek.Patches.LaunchSiteButtonsMark.ResetForTesting();
            Parsek.Patches.LaunchSiteButtonsMark.Remember(null, false, default(PurchaseRefusal));
            Parsek.Patches.LaunchSiteButtonsMark.ApplyAll("test");
        }

        // Review of c86c5b9 (obs 4): the mark prices the crew the backstop prices (the crew
        // dialog's manifest that launchVessel installs), the ship manifest only without one.
        [Fact]
        public void Launch_TheMarkPicksTheBackstopsManifest()
        {
            Assert.Equal("dialog", LaunchReservation.PickManifest("dialog", "ship"));
            Assert.Equal("ship", LaunchReservation.PickManifest<string>(null, "ship"));
        }

        // ------------------------------------------------------------------ tooltip

        [Fact]
        public void Tooltip_TotalMinusReservedIsTheBar()
        {
            // Worked ruling L1.2: 120k on the ledger, a committed 100k upgrade, the bar shows 20k.
            Assert.Equal("Total: 120,000\nReserved: 100,000",
                CurrencyReservationOverlay.BuildTooltipFromLedger(120000, 20000, 20000, 20000, "N0"));
        }

        [Fact]
        public void OwnersSteamCareer_TheClickLimitIsTheBar()
        {
            // The owner's career of 2026-12-09 (todo CONTRACT-PENALTY-HOLD-REMOVED): ledger
            // balance 248,321, later committed costs 169,981, bar 78,340, and two open
            // contracts whose fail penalties (65,987) used to be held, limiting clicks to 12,353.
            // Only committed costs are reserved now: the click limit is the bar.
            string text = CurrencyReservationOverlay.BuildTooltipFromLedger(
                runningBalance: 248321.0, available: 78340.004272461, minProjected: 78340.004272461,
                displayed: 78340.004327774, format: "N0", debt: 0);
            Assert.Equal("Total: 248,321\nReserved: 169,981", text);

            var snap = ClickReservationSnapshot.Inert(Now);
            snap.Funds = ClickReservation.Compose(StockPool.Funds, true, 78340.004272461, 0, 78340.004327774);
            Assert.Equal(78340.004272461, snap.Funds.Spendable, 6);
            Assert.False(ClickReservation.EvaluatePurchase(snap, StockPool.Funds, 70000).Refused);
            Assert.False(ClickReservation.EvaluatePurchase(snap, StockPool.Funds, 16159).Refused);
            Assert.False(ClickReservation.EvaluatePurchase(snap, StockPool.Funds, 78340).Refused);
        }

        // ------------------------------------------------------------------ Regenerate contracts

        private static ContractSystemRebuildContractsScopePatch.ActiveContract Active(string key) =>
            new ContractSystemRebuildContractsScopePatch.ActiveContract(key, "Contract " + key);

        // Owner ruling 2026-12-09: Regenerate's cancels are not judged against the click
        // reservation. With 20k spendable before a committed 100k upgrade it runs whatever
        // the summed cancel penalties come to; only a committed resolution blocks it.
        [Fact]
        public void Rebuild_IsAllowed_WhateverTheSummedCancelPenalties()
        {
            L12Ledger();
            var a = Active("a");
            var b = Active("b");
            Assert.True(ContractCancelPatch.ShouldAllowCancel("a", "Contract a"));
            Assert.True(ContractCancelPatch.ShouldAllowCancel("b", "Contract b"));

            bool allowed = ContractSystemRebuildContractsScopePatch.ShouldAllowRebuildContracts(new[] { a, b });

            Assert.True(allowed);
            Assert.Equal(0, dialogCount);
            Assert.False(ContractSystemRebuildContractsScopePatch.InRebuildContracts);
            Assert.Contains(logLines, l => l.Contains("[INFO][ContractCancelPatch]")
                && l.Contains("allowing ContractSystem.RebuildContracts - no Active contract has a committed resolution")
                && l.Contains("active=2"));
            Assert.DoesNotContain(logLines, l => l.Contains("summed cancel penalties"));
        }
    }
}
