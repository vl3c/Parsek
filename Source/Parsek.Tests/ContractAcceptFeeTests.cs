using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The fee of a contract that charges for its accept (a contract pack's negative advance;
    /// todo MOD-CONTRACT-ACCEPT-FEE-NOT-HELD-BACK): the accept row names what stock took, the
    /// walk charges it like a purchase and holds it back once ahead of its date. A row of an
    /// older build names no fee and is charged nothing, because its fee is an adjustment row.
    /// </summary>
    [Collection("Sequential")]
    public class ContractAcceptFeeTests : IDisposable
    {
        private const double Seed = 200000.0;
        private readonly List<string> logLines = new List<string>();
        private readonly RecalculationModuleSet modules = new RecalculationModuleSet();
        private readonly FundsModule funds = new FundsModule();

        public ContractAcceptFeeTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.ResetRateLimitsForTesting();
            StockPoolReference.ResetForTesting();
            StockShadowTakeBack.ResetForTesting();
            modules.Register(funds, RecalculationModuleSet.ModuleTier.SecondTier);
        }

        public void Dispose()
        {
            GameStateRecorder.FundsChangedUtProviderForTesting = null;
            StockPoolReference.ResetForTesting();
            StockShadowTakeBack.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static GameAction FundsSeed() => new GameAction
        {
            ActionId = "seed", UT = 0, Type = GameActionType.FundsInitial, InitialFunds = (float)Seed,
        };

        private static GameAction Accept(double ut, float advance, float fee) => new GameAction
        {
            ActionId = "accept", UT = ut, CaptureSequence = 10, Type = GameActionType.ContractAccept,
            ContractId = "c1", ContractTitle = "Research Duna", AdvanceFunds = advance, AcceptFeeCharged = fee,
            DeadlineUT = double.NaN,
        };

        private static GameAction Adjustment(double ut, double amount) => new GameAction
        {
            ActionId = "adj", UT = ut, CaptureSequence = 11, Type = GameActionType.StockPoolAdjustment,
            AdjustmentPool = StockPool.Funds, AdjustmentAmount = amount,
        };

        // ------------------------------------------------------------------
        // The walk
        // ------------------------------------------------------------------

        // catches: the fee not held back ahead of its date after a rewind, held back twice, or
        // not taken once the clock reaches it.
        [Fact]
        public void NamedFee_IsHeldBackOnceAheadOfItsDate_AndChargedAtIt()
        {
            var rows = new List<GameAction> { FundsSeed(), Accept(500, -50000f, 50000f) };
            RecalculationEngine.Recalculate(modules, rows.ToList(), 100);
            Assert.Equal(Seed, funds.GetRunningBalance(), 6);
            Assert.Equal(Seed - 50000.0, funds.GetProjectionMinBalance(), 6);

            RecalculationEngine.Recalculate(modules, rows.ToList(), 600);
            Assert.Equal(Seed - 50000.0, funds.GetRunningBalance(), 6);
            Assert.Equal(Seed - 50000.0, funds.GetProjectionMinBalance(), 6);
            Assert.Equal(50000.0, funds.GetTotalCommittedSpendings(), 6);
            Assert.True(rows[1].Affordable);
            Assert.Contains(logLines, l => l.Contains("[Funds]") && l.Contains("ContractAccept fee: -50000"));
        }

        // catches: an older save's fee held back twice after a rewind (once through the accept
        // row's negative advance, once through the adjustment row that holds it).
        [Fact]
        public void OlderSave_TheAdjustmentRowIsTheFee_AndIsHeldBackOnce()
        {
            var rows = new List<GameAction> { FundsSeed(), Accept(500, -50000f, 0f), Adjustment(500.5, -50000.0) };
            RecalculationEngine.Recalculate(modules, rows.ToList(), 100);
            Assert.Equal(Seed - 50000.0, funds.GetProjectionMinBalance(), 6);
            RecalculationEngine.Recalculate(modules, rows.ToList(), 600);
            Assert.Equal(Seed - 50000.0, funds.GetRunningBalance(), 6);
        }

        // catches: the fee not read as a cost the player chose, a stock advance read as one, or
        // an accept with an unknown fee reserving money of its own.
        [Fact]
        public void CostRow_IsTheNamedFeeOnly()
        {
            double delta;
            bool isCost, floorLimited;
            GameAction fee = Accept(500, -50000f, 40000f);
            Assert.True(FundsModule.IsFundsCostRow(fee));
            Assert.True(ReservedFloorPlan.IsAnyPoolCostRow(fee));
            funds.ClassifyFloorRow(fee, out delta, out isCost, out floorLimited);
            Assert.Equal(-40000.0, delta, 6);
            Assert.True(isCost);
            Assert.False(floorLimited);

            GameAction unknown = Accept(500, -50000f, 0f);
            Assert.False(FundsModule.IsFundsCostRow(unknown));
            Assert.True(FundsModule.TryGetRowDelta(unknown, out delta));
            Assert.Equal(0.0, delta);

            GameAction advance = Accept(500, 12000f, 0f);
            Assert.False(FundsModule.IsFundsCostRow(advance));
            Assert.True(FundsModule.TryGetRowDelta(advance, out delta));
            Assert.Equal(12000.0, delta);
        }

        // catches: the click reservation not seeing the fee ahead, so a purchase after a rewind
        // spends the money the accept needs.
        [Fact]
        public void ClickReservation_SeesTheFeeAhead()
        {
            var rows = new List<GameAction> { FundsSeed(), Accept(500, -50000f, 50000f) };
            var probe = RecalculationEngine.ProbeClickReservationAtCutoff(modules, rows, 100);
            RecalculationEngine.ClickPoolAhead ahead;
            Assert.True(probe.TryGetPool(StockPool.Funds, out ahead));
            Assert.True(ahead.CostAhead);
            Assert.Equal(50000.0, ahead.Need, 6);
        }

        // ------------------------------------------------------------------
        // The pool, end to end
        // ------------------------------------------------------------------

        private double Patch(List<GameAction> ledger, double now, double live, double expectedAdjustment)
        {
            RecalculationEngine.Recalculate(modules, ledger.ToList(), now);
            var state = StockPoolReference.Funds;
            List<StockPoolRow> rows = StockPoolReference.BuildRows(
                StockPool.Funds, ledger, funds.GetRowEffects(), funds.GetTakeBackDeltas());
            double min = funds.GetProjectionMinBalance();
            StockPoolMeasurement m = StockPoolReference.Measure(state, rows, now, live, 0.0, false, 0.01, min,
                new HashSet<string>(ledger.Select(a => a.ActionId), StringComparer.Ordinal), clampAtZero: true);
            Assert.Equal(expectedAdjustment, m.Adjustment, 3);
            if (m.Adjustment != 0.0)
            {
                ledger.Add(Adjustment(now, m.Adjustment));
            }
            double write = m.GapAdopted
                ? live
                : StockPoolReference.ResolveCurrencyWriteTarget(min, funds.GetRunningBalance(), live, false, m.Adjustment);
            StockPoolReference.Commit(state, rows, m, write, 0.0);
            return write;
        }

        // Accept for a fee, rewind to before it, run past it: the fee leaves once, whether the
        // pool held all of it or stock stopped at 0, and no adjustment row is filed beside it.
        [Theory]
        [InlineData(200000.0, 50000.0)]
        [InlineData(30000.0, 30000.0)]
        public void AcceptRewindAndRunPast_TheFeeLeavesOnce_WithNoAdjustmentRow(double start, double taken)
        {
            GameAction seed = FundsSeed();
            seed.InitialFunds = (float)start;
            var ledger = new List<GameAction> { seed };
            double live = Patch(ledger, 1, start, 0);
            var atSave = new ConfigNode("PARSEK");
            StockPoolReference.SaveTo(atSave);

            double fee = GameStateRecorder.ResolveAcceptFee(-50000, 500,
                new GameStateRecorder.AdvanceChange { UT = 500, Before = live, After = live - taken });
            Assert.Equal(taken, fee, 6);
            ledger.Add(Accept(500, -50000f, (float)fee));
            live = Patch(ledger, 501, live - taken, 0);
            Assert.Equal(start - taken, live, 3);

            StockPoolReference.ResetForTesting();
            StockPoolReference.LoadFrom(atSave, "test-rewind");
            live = Patch(ledger, 100, start, 0);
            Assert.Equal(start - taken, live, 3);
            live = Patch(ledger, 600, live, 0);
            Assert.Equal(start - taken, live, 3);
            Assert.DoesNotContain(ledger, a => a.Type == GameActionType.StockPoolAdjustment);
        }

        // catches: a row without the fee (stock's change was not seen) no longer covered by the
        // adjustment the pool reference files for it.
        [Fact]
        public void UnknownFee_IsStillFiledAsAnAdjustment()
        {
            var ledger = new List<GameAction> { FundsSeed() };
            double live = Patch(ledger, 1, Seed, 0);
            ledger.Add(Accept(500, -50000f, 0f));
            live = Patch(ledger, 501, live - 50000.0, -50000.0);
            Assert.Equal(Seed - 50000.0, live, 3);
        }

        // ------------------------------------------------------------------
        // Capture
        // ------------------------------------------------------------------

        [Theory]
        [InlineData(-50000.0, 80000.0, 30000.0, 50000.0)]
        [InlineData(-50000.0, 30000.0, 0.0, 30000.0)]     // stock stops at 0
        [InlineData(-50000.0, 80000.0, 35000.0, 50000.0)] // a strategy gave 5000 back: its own leg
        [InlineData(-50000.0, 20000.0, -30000.0, 50000.0)] // negative funds allowed
        [InlineData(-50000.0, 0.0, 0.0, 0.0)]
        [InlineData(5000.0, 0.0, 5000.0, 0.0)]
        [InlineData(0.0, 10.0, 5.0, 0.0)]
        [InlineData(-50000.0, double.NaN, 30000.0, 0.0)]
        public void ResolveAcceptFee_IsWhatStockTook(double advance, double before, double after, double expected)
        {
            var change = new GameStateRecorder.AdvanceChange { UT = 500, Before = before, After = after };
            Assert.Equal(expected, GameStateRecorder.ResolveAcceptFee(advance, 500, change), 6);
            // Another moment's change, or none seen: not this contract's.
            Assert.Equal(0.0, GameStateRecorder.ResolveAcceptFee(advance, 501, change));
            Assert.Equal(0.0, GameStateRecorder.ResolveAcceptFee(advance, 500, null));
        }

        // catches: the recorder not keeping stock's ContractAdvance change for the accept event
        // stock fires right after it (Contract.SetState), or keeping another reason's.
        [Fact]
        public void Recorder_KeepsTheAdvanceChangeForTheAcceptEvent()
        {
            var recorder = new GameStateRecorder();
            const BindingFlags inst = BindingFlags.Instance | BindingFlags.NonPublic;
            FieldInfo lastFunds = typeof(GameStateRecorder).GetField("lastFunds", inst);
            FieldInfo change = typeof(GameStateRecorder).GetField("lastAdvanceChange", inst);
            MethodInfo onFundsChanged = typeof(GameStateRecorder).GetMethod("OnFundsChanged", inst);
            GameStateRecorder.FundsChangedUtProviderForTesting = () => 500;
            bool suppress = GameStateRecorder.SuppressResourceEvents;
            GameStateRecorder.SuppressResourceEvents = true;
            try
            {
                lastFunds.SetValue(recorder, 90000.0);
                onFundsChanged.Invoke(recorder, new object[] { 80000.0, TransactionReasons.RnDPartPurchase });
                Assert.Null(change.GetValue(recorder));
                onFundsChanged.Invoke(recorder, new object[] { 30000.0, TransactionReasons.ContractAdvance });
            }
            finally { GameStateRecorder.SuppressResourceEvents = suppress; }
            var kept = (GameStateRecorder.AdvanceChange)change.GetValue(recorder);
            Assert.Equal(500.0, kept.UT);
            Assert.Equal(80000.0, kept.Before);
            Assert.Equal(30000.0, kept.After);
        }

        [Fact]
        public void Converter_ReadsTheFee_AndAnEventWithoutOneNamesNone()
        {
            var evt = new GameStateEvent
            {
                ut = 500, eventType = GameStateEventType.ContractAccepted, key = "c1",
                detail = "title=Research Duna;deadlineAbsUT=NaN;type=X;funds=-50000;failFunds=0;failRep=0;"
                    + GameStateRecorder.AcceptFeeDetailKey + "=30000",
            };
            GameAction row = GameStateEventConverter.ConvertEvent(evt, null);
            Assert.Equal(-50000f, row.AdvanceFunds);
            Assert.Equal(30000f, row.AcceptFeeCharged);
            Assert.Contains(logLines, l => l.Contains("ConvertContractAccepted") && l.Contains("fee=30000"));

            evt.detail = "title=Research Duna;deadlineAbsUT=NaN;type=X;funds=-50000;failFunds=0;failRep=0";
            Assert.Equal(0f, GameStateEventConverter.ConvertEvent(evt, null).AcceptFeeCharged);
        }

        [Fact]
        public void Fee_RoundTrips_AndIsAbsentWithoutOne()
        {
            var root = new ConfigNode("ROOT");
            Accept(500, -50000f, 30000f).SerializeInto(root);
            ConfigNode node = root.GetNode("GAME_ACTION");
            Assert.Equal("30000", node.GetValue(GameAction.AcceptFeeChargedKey));
            Assert.Equal(30000f, GameAction.DeserializeFrom(node).AcceptFeeCharged);

            var plain = new ConfigNode("ROOT");
            Accept(500, 5000f, 0f).SerializeInto(plain);
            Assert.Null(plain.GetNode("GAME_ACTION").GetValue(GameAction.AcceptFeeChargedKey));
            Assert.Equal(0f, GameAction.DeserializeFrom(plain.GetNode("GAME_ACTION")).AcceptFeeCharged);
        }

        // catches: the reconcile expecting the whole advance when stock stopped at 0.
        [Fact]
        public void Reconcile_ExpectsWhatStockTook()
        {
            Assert.Equal(-30000.0, (double)LedgerOrchestrator.ClassifyAction(Accept(500, -50000f, 30000f)).FundsLeg.ExpectedDelta, 3);
            Assert.Equal(-50000.0, (double)LedgerOrchestrator.ClassifyAction(Accept(500, -50000f, 0f)).FundsLeg.ExpectedDelta, 3);
            Assert.Equal(12000.0, (double)LedgerOrchestrator.ClassifyAction(Accept(500, 12000f, 0f)).FundsLeg.ExpectedDelta, 3);
        }

        [Fact]
        public void TimelineHover_NamesTheFee()
        {
            Func<double, string> fmt = ut => "D";
            Assert.Equal("Accepting it cost 30000 funds.",
                TimelineRowHover.ContractAccept(Accept(500, -50000f, 30000f), null, null, fmt));
            Assert.Equal("Accepting it cost 50000 funds.",
                TimelineRowHover.ContractAccept(Accept(500, -50000f, 0f), null, null, fmt));
        }
    }
}
