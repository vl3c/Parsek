using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// POSTWALK-FUNDS-IGNORES-CONVERTER-YIELD (owner's Steam play session of 2026-12-19, Duna 4
    /// recovery). With Fundraising Campaign active stock turns part of a milestone's
    /// reputation into funds and pays that yield under the milestone's own Progression
    /// reason, so the milestone's observed FundsChanged carries it while the expected side is
    /// the configured award and the yield is its own FundsEarning (Strategy) row. The
    /// post-walk funds leg now folds the in-window converter legs the way the science leg
    /// already did. A real mismatch still reports.
    /// </summary>
    [Collection("Sequential")]
    public class PostWalkConverterFundsFoldTests : IDisposable
    {
        private const double MilestoneUt = 2000.0;
        private readonly List<string> logLines = new List<string>();

        public PostWalkConverterFundsFoldTests()
        {
            GameStateStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            GameStateStore.SuppressLogging = true;
            PostWalkActionReconciler.SetResourceTrackingAvailabilityForTesting(true, true, true);
        }

        public void Dispose()
        {
            PostWalkActionReconciler.SetResourceTrackingAvailabilityForTesting(null, null, null);
            LedgerOrchestrator.ResetForTesting();
            RecordingStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            GameStateStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static GameStateEvent Funds(double ut, double before, double after, string reason)
        {
            return new GameStateEvent
            {
                ut = ut,
                eventType = GameStateEventType.FundsChanged,
                key = reason,
                valueBefore = before,
                valueAfter = after,
                recordingId = ""
            };
        }

        private static GameAction Milestone(double ut, float funds)
        {
            return new GameAction
            {
                UT = ut,
                Type = GameActionType.MilestoneAchievement,
                MilestoneId = "Ike/Science",
                Effective = true,
                MilestoneFundsAwarded = funds
            };
        }

        private static GameAction Yield(double ut, float funds)
        {
            return new GameAction
            {
                UT = ut,
                Type = GameActionType.FundsEarning,
                FundsAwarded = funds,
                FundsSource = FundsEarningSource.Strategy
            };
        }

        private static GameAction Take(double ut, float funds)
        {
            return new GameAction
            {
                UT = ut,
                Type = GameActionType.FundsSpending,
                FundsSpent = funds,
                FundsSpendingSource = FundsSpendingSource.StrategyConverter
            };
        }

        private string SummaryLine()
        {
            string found = null;
            foreach (var l in logLines)
                if (l.Contains("Post-walk reconcile: actions="))
                    found = l;
            Assert.NotNull(found);
            return found;
        }

        /// <summary>The Duna 4 shape: +12672 award and a +266.3 yield, both keyed Progression.</summary>
        private static List<GameStateEvent> MilestoneWithYieldEvents()
        {
            return new List<GameStateEvent>
            {
                Funds(MilestoneUt, 1193228.4, 1205900.4, "Progression"),
                Funds(MilestoneUt, 1205900.4, 1206166.7, "Progression")
            };
        }

        [Fact]
        public void MilestoneUnderFundraising_FoldsTheYieldOut_Matches()
        {
            var actions = new List<GameAction> { Milestone(MilestoneUt, 12672f), Yield(MilestoneUt, 266.3f) };

            PostWalkActionReconciler.ReconcilePostWalk(MilestoneWithYieldEvents(), actions, null);

            Assert.DoesNotContain(logLines, l => l.Contains("][WARN]") || l.Contains("][ERROR]"));
            Assert.Contains("mismatches(funds/rep/sci)=0/0/0", SummaryLine());
            Assert.Contains(logLines, l => l.Contains("Post-walk funds window: grossed the observed NET credit")
                && l.Contains("keyed 'Progression'")
                && l.Contains("for MilestoneAchievement"));
        }

        [Fact]
        public void MilestoneWithoutTheYieldRow_StillReports()
        {
            var actions = new List<GameAction> { Milestone(MilestoneUt, 12672f) };

            PostWalkActionReconciler.ReconcilePostWalk(MilestoneWithYieldEvents(), actions, null);

            Assert.Contains(logLines, l => l.Contains("[WARN]")
                && l.Contains("Earnings reconciliation (post-walk, funds): MilestoneAchievement")
                && l.Contains("expected=12672.0, observed=12938.3")
                && l.Contains("post-walk delta mismatch"));
            Assert.Contains("mismatches(funds/rep/sci)=1/0/0", SummaryLine());
        }

        [Fact]
        public void YieldOutsideTheWindow_IsNotFolded()
        {
            var actions = new List<GameAction> { Milestone(MilestoneUt, 12672f), Yield(MilestoneUt + 1.0, 266.3f) };

            PostWalkActionReconciler.ReconcilePostWalk(MilestoneWithYieldEvents(), actions, null);

            Assert.Contains("mismatches(funds/rep/sci)=1/0/0", SummaryLine());
        }

        [Fact]
        public void ARealMismatchBeyondTheYield_StillReports()
        {
            // Stock paid 1000 more than the award plus the yield: the fold removes only the
            // yield, the rest stays a mismatch.
            var events = MilestoneWithYieldEvents();
            events.Add(Funds(MilestoneUt, 1206166.7, 1207166.7, "Progression"));
            var actions = new List<GameAction> { Milestone(MilestoneUt, 12672f), Yield(MilestoneUt, 266.3f) };

            PostWalkActionReconciler.ReconcilePostWalk(events, actions, null);

            Assert.Contains(logLines, l => l.Contains("[WARN]")
                && l.Contains("expected=12672.0, observed=13672.0"));
        }

        [Fact]
        public void ContractRewardUnderAFundsTake_GrossesUp_Matches()
        {
            // A funds-input converter diverted 100 of a 1000 reward: stock fires +900.
            var events = new List<GameStateEvent> { Funds(MilestoneUt, 5000.0, 5900.0, "ContractReward") };
            var actions = new List<GameAction>
            {
                new GameAction
                {
                    UT = MilestoneUt,
                    Type = GameActionType.ContractComplete,
                    ContractId = "c1",
                    Effective = true,
                    TransformedFundsReward = 1000f
                },
                Take(MilestoneUt, 100f)
            };

            PostWalkActionReconciler.ReconcilePostWalk(events, actions, null);

            Assert.DoesNotContain(logLines, l => l.Contains("][WARN]"));
            Assert.Contains("mismatches(funds/rep/sci)=0/0/0", SummaryLine());
        }

        [Fact]
        public void ExchangerOutputOnItsOwnEvent_IsNotFoldedIntoAMilestone()
        {
            // A Bail-Out Grant credit at the same UT rides its own StrategyOutput event, which
            // the milestone comparison does not count: the row is ambiguous and left out, so
            // the milestone's genuine 500 surplus still reports.
            var events = new List<GameStateEvent>
            {
                Funds(MilestoneUt, 1000.0, 2500.0, "Progression"),
                Funds(MilestoneUt, 2500.0, 3000.0, "StrategyOutput")
            };
            var actions = new List<GameAction> { Milestone(MilestoneUt, 1000f), Yield(MilestoneUt, 500f) };

            PostWalkActionReconciler.ReconcilePostWalk(events, actions, null);

            Assert.Contains(logLines, l => l.Contains("[WARN]")
                && l.Contains("expected=1000.0, observed=1500.0"));
            Assert.Contains(logLines, l => l.Contains("Post-walk funds window: left 1 in-window strategy converter leg(s) out"));
        }

        [Fact]
        public void LiveOnlyIncome_IsNotAConverterLeg()
        {
            var row = Yield(MilestoneUt, 100000f);
            row.IncomeReason = "Cheating";
            Assert.False(PostWalkActionReconciler.TryClassifyConverterLeg(
                row, GameStateEventType.FundsChanged, out _, out _));
        }

        [Fact]
        public void TryClassifyConverterLeg_SortsTheFourShapes()
        {
            Assert.True(PostWalkActionReconciler.TryClassifyConverterLeg(
                Yield(1, 5f), GameStateEventType.FundsChanged, out bool isTake, out double amount));
            Assert.False(isTake);
            Assert.Equal(5.0, amount);

            Assert.True(PostWalkActionReconciler.TryClassifyConverterLeg(
                Take(1, 7f), GameStateEventType.FundsChanged, out isTake, out amount));
            Assert.True(isTake);
            Assert.Equal(7.0, amount);

            // A funds row is no science leg, and an exchanger funds input is no take.
            Assert.False(PostWalkActionReconciler.TryClassifyConverterLeg(
                Yield(1, 5f), GameStateEventType.ScienceChanged, out _, out _));
            var exchangerInput = Take(1, 7f);
            exchangerInput.FundsSpendingSource = FundsSpendingSource.Strategy;
            Assert.False(PostWalkActionReconciler.TryClassifyConverterLeg(
                exchangerInput, GameStateEventType.FundsChanged, out _, out _));
            // Reputation legs are not folded.
            Assert.False(PostWalkActionReconciler.TryClassifyConverterLeg(
                Yield(1, 5f), GameStateEventType.ReputationChanged, out _, out _));
        }

        [Fact]
        public void ComputeConverterFold_FundsYieldOnAScienceLeg_IsEmpty()
        {
            var owner = Milestone(MilestoneUt, 12672f);
            var leg = new PostWalkActionReconciler.PostWalkLeg
            {
                Applies = true,
                Expected = 0.0,
                ReasonKey = "Progression",
                EventType = GameStateEventType.ScienceChanged
            };
            var fold = PostWalkActionReconciler.ComputeConverterFold(
                owner, leg, MilestoneUt - 0.1, MilestoneUt + 0.1,
                new List<GameAction> { Yield(MilestoneUt, 266.3f) },
                MilestoneWithYieldEvents(), null, double.NegativeInfinity, hiddenTimeline: false);

            Assert.Equal(0.0, fold.Yield);
            Assert.Equal(0, fold.Rows);
        }
    }
}
