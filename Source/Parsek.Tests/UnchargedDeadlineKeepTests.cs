using System;
using System.Collections.Generic;
using System.IO;
using Contracts;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo WARP-LOSES-DEADLINE-PENALTY: two contracts expire in one warp tick. Stock fails A,
    /// Parsek recalculates inside that fail event, and the walk ends B too without charging it
    /// (stock files its own fail row), so the patch must leave B on stock's list until stock
    /// expires it.
    /// </summary>
    [Collection("Sequential")]
    public class UnchargedDeadlineKeepTests : IDisposable
    {
        public UnchargedDeadlineKeepTests() { ResetAll(); KspStatePatcher.SuppressUnityCallsForTesting = true; }

        public void Dispose() { ResetAll(); }

        private static void ResetAll()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            GameStateStore.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            Ledger.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            KspStatePatcher.ResetForTesting();
        }

        private static GameAction Accept(Guid id, double ut, long cseq) => new GameAction
        {
            Type = GameActionType.ContractAccept, UT = ut, ContractId = id.ToString(),
            DeadlineUT = 1000.0, FundsPenalty = 5000f, CaptureSequence = cseq,
        };

        private static void StockFails(Guid id) => LedgerOrchestrator.OnKscSpending(new GameStateEvent
        {
            ut = 1500.0, eventType = GameStateEventType.ContractFailed, key = id.ToString(),
            detail = "title=T;fundsPenalty=5000;repPenalty=0", recordingId = "",
        });

        private static List<KspStatePatcher.ContractFilterEntry> StockList(Guid id, Contract.State state) =>
            new List<KspStatePatcher.ContractFilterEntry>
            {
                new KspStatePatcher.ContractFilterEntry
                    { Id = id, IsActive = state == Contract.State.Active, State = state },
            };

        private static HashSet<Guid> Guids(IEnumerable<string> ids)
        {
            var set = new HashSet<Guid>();
            foreach (string id in ids) set.Add(Guid.Parse(id));
            return set;
        }

        /// <summary>The patch's own steps from the walk to the keys that leave stock's list.</summary>
        private static int RemovedFromStock(List<KspStatePatcher.ContractFilterEntry> stockList)
        {
            ContractsModule contracts = LedgerOrchestrator.Contracts;
            HashSet<Guid> active = Guids(contracts.GetActiveContractIds());
            KspStatePatcher.AddUnchargedDeadlineKeeps(
                active, contracts.GetUnchargedDeadlineFails(), stockList, (id, acceptUT) => false);
            return KspStatePatcher.BuildCurrentContractRemovalKeys(
                stockList, active, Guids(contracts.GetTerminalContractIds()),
                new Dictionary<Guid, ContractTerminalOutcome>(), new HashSet<Guid>()).Count;
        }

        [Fact]
        public void SecondContractExpiringInTheSameTick_StaysForStock_AndBothAreCharged()
        {
            Guid a = Guid.NewGuid();
            Guid b = Guid.NewGuid();
            Ledger.AddAction(new GameAction { UT = 0.0, Type = GameActionType.FundsInitial, InitialFunds = 100000f });
            Ledger.AddAction(Accept(a, 100.0, 1));
            Ledger.AddAction(Accept(b, 101.0, 2));

            // Stock's loop at UT 1500: A expires, the fail event reaches the KSC door, which
            // files the row and recalculates before stock looks at B.
            StockFails(a);
            Assert.Equal(95000.0, LedgerOrchestrator.Funds.GetRunningBalance());
            List<KspStatePatcher.ContractFilterEntry> stockList = StockList(b, Contract.State.Active);
            Assert.Equal(0, RemovedFromStock(stockList));

            // Stock's loop goes on to B.
            StockFails(b);
            Assert.Equal(90000.0, LedgerOrchestrator.Funds.GetRunningBalance());
            Assert.Empty(LedgerOrchestrator.Contracts.GetUnchargedDeadlineFails());
            Assert.Equal(1, RemovedFromStock(stockList));
        }

        private static ContractsModule PrePass(params GameAction[] rows)
        {
            var module = new ContractsModule();
            module.PrePass(new List<GameAction>(rows), 1500.0);
            return module;
        }

        [Fact]
        public void PrePass_ALateCompletionRow_IsNotLeftToStock()
        {
            // Stock's expiry is refused while a committed completion exists, so keeping the
            // contract would freeze it.
            Guid id = Guid.NewGuid();
            var late = new GameAction
            {
                Type = GameActionType.ContractComplete, UT = 1200.0, ContractId = id.ToString(),
            };
            Assert.Empty(PrePass(Accept(id, 100.0, 1), late).GetUnchargedDeadlineFails());

            // Accepted again after it: the new lifecycle has no end of its own.
            GameAction again = Accept(id, 1300.0, 3);
            again.DeadlineUT = 1400.0;
            Assert.Equal(1300.0,
                PrePass(Accept(id, 100.0, 1), late, again).GetUnchargedDeadlineFails()[id.ToString()]);
        }

        [Fact]
        public void PrePass_ADeadlineStillAhead_IsNotMarked()
        {
            GameAction open = Accept(Guid.NewGuid(), 100.0, 1);
            open.DeadlineUT = 2000.0;
            Assert.Empty(PrePass(open).GetUnchargedDeadlineFails());
        }

        [Fact]
        public void Keeps_OnlyALiveActiveContract_WithNoCommittedResolution()
        {
            Guid id = Guid.NewGuid();
            var fails = new Dictionary<string, double> { [id.ToString()] = 100.0 };

            var active = new HashSet<Guid>();
            Assert.Empty(KspStatePatcher.AddUnchargedDeadlineKeeps(
                active, fails, StockList(id, Contract.State.Offered), (g, ut) => false));
            Assert.Empty(KspStatePatcher.AddUnchargedDeadlineKeeps(
                active, fails, StockList(Guid.NewGuid(), Contract.State.Active), (g, ut) => false));

            double askedFrom = 0.0;
            Assert.Empty(KspStatePatcher.AddUnchargedDeadlineKeeps(
                active, fails, StockList(id, Contract.State.Active), (g, ut) => { askedFrom = ut; return true; }));
            Assert.Equal(100.0, askedFrom);
            Assert.Empty(active);

            Assert.Equal(new[] { id }, KspStatePatcher.AddUnchargedDeadlineKeeps(
                active, fails, StockList(id, Contract.State.Active), (g, ut) => false));
            Assert.Contains(id, active);
        }

        [Fact]
        public void ThePatchKeepsThemBeforeItPicksWhatLeavesStocksList()
        {
            // PatchContractsCore needs a live ContractSystem, so its order is read from source.
            string source = SourceTextCache.ReadAllText(Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..",
                "Source", "Parsek", "GameActions", "KspStatePatcher.Contracts.cs")));
            int keep = source.IndexOf("= AddUnchargedDeadlineKeeps(", StringComparison.Ordinal);
            int remove = source.IndexOf("= BuildCurrentContractRemovalKeys(", StringComparison.Ordinal);
            Assert.True(keep > 0 && remove > keep, "keep=" + keep + " remove=" + remove);
        }
    }
}
