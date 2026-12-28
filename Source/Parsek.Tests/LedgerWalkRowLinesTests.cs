using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// LEDGER-WALK-LINES-STALL-THE-MERGE: a ledger walk prints its Verbose row lines only with
    /// ledgerTracing on, names that it left them out, and never leaves out an Info or Warn line.
    /// </summary>
    [Collection("Sequential")]
    public class LedgerWalkRowLinesTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public LedgerWalkRowLinesTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            LedgerTrace.ForceEnabledForTesting = false;
            LedgerOrchestrator.ResetForTesting();
        }

        public void Dispose()
        {
            LedgerTrace.ForceEnabledForTesting = false;
            LedgerOrchestrator.ResetForTesting();
            KspStatePatcher.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static void AddMilestone(string id)
        {
            Ledger.AddAction(new GameAction
            {
                UT = 100.0,
                Type = GameActionType.MilestoneAchievement,
                MilestoneId = id,
                MilestoneFundsAwarded = 800f,
            });
        }

        private bool Has(string text) => logLines.Any(l => l.Contains(text));

        [Fact]
        public void TracingOff_AWalkPrintsNoRowLine_AndSaysSo()
        {
            AddMilestone("FirstLaunch");
            logLines.Clear();

            LedgerOrchestrator.RecalculateAndPatch();

            Assert.False(Has("Credited milestone 'FirstLaunch'"));
            Assert.Single(logLines, l => l.Contains("[Parsek][VERBOSE][LedgerOrchestrator] "
                + LedgerOrchestrator.WalkRowLinesOffPrefix));
            Assert.True(Has("[LedgerOrchestrator] RecalculateAndPatch complete"));
            Assert.True(ParsekLog.WritesVerbose);
        }

        [Fact]
        public void TracingOn_AWalkPrintsItsRowLines()
        {
            LedgerTrace.ForceEnabledForTesting = true;
            AddMilestone("FirstLaunch");
            logLines.Clear();

            LedgerOrchestrator.RecalculateAndPatch();

            Assert.True(Has("Credited milestone 'FirstLaunch'"));
            Assert.False(Has(LedgerOrchestrator.WalkRowLinesOffPrefix));
        }

        [Fact]
        public void TracingOff_InfoAndWarnLinesOfTheWalkStillPrint()
        {
            LedgerOrchestrator.RunWalkWithRowLinesGated(3, () =>
            {
                ParsekLog.Verbose("Test", "a row");
                ParsekLog.Info("Test", "a count");
                ParsekLog.Warn("Test", "a problem");
            });

            Assert.False(Has("a row"));
            Assert.True(Has("a count"));
            Assert.True(Has("a problem"));
            Assert.True(Has(LedgerOrchestrator.WalkRowLinesOffPrefix + "3"));
        }

        [Fact]
        public void AWalkThatThrows_LeavesVerboseLinesOn()
        {
            Assert.Throws<InvalidOperationException>(() =>
                LedgerOrchestrator.RunWalkWithRowLinesGated(1,
                    () => throw new InvalidOperationException("walk failed")));

            ParsekLog.Verbose("Test", "after the walk");
            Assert.True(Has("after the walk"));
        }

        [Fact]
        public void Contracts_CreditedRowsAreVerbose_AndCountedOnce()
        {
            var module = new ContractsModule();
            module.Reset();
            foreach (string id in new[] { "c1", "c2" })
                module.ProcessAction(new GameAction
                {
                    UT = 10.0, Type = GameActionType.ContractAccept, ContractId = id,
                    DeadlineUT = float.NaN,
                });
            module.ProcessAction(new GameAction
            {
                UT = 20.0, Type = GameActionType.ContractComplete, ContractId = "c1",
            });
            module.PostWalk();

            Assert.Equal(2, logLines.Count(l => l.Contains("[VERBOSE][Contracts] Accept: contractId=")));
            Assert.Single(logLines, l => l.Contains("[VERBOSE][Contracts] Complete: contractId='c1' effective=true"));
            Assert.DoesNotContain(logLines, l => l.Contains("[INFO][Contracts] Accept:")
                || l.Contains("[INFO][Contracts] Complete:"));
            Assert.Single(logLines, l => l.Contains("[INFO][Contracts] Walk credited: accepts=2 completions=1 parameters=0 "));

            logLines.Clear();
            module.Reset();
            module.PostWalk();
            Assert.False(Has("Walk credited:"));
        }
    }
}
