using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// POSTWALK-REP-IGNORES-CONVERTER-TAKE (owner's Steam play session of 2026-12-20, Moho).
    /// Fundraising Campaign takes part of a milestone's reputation. Stock moves the pool by the
    /// award, then by the take, and fires one OnReputationChanged with both in it, while the
    /// expected side is the award's effective reputation and the take is its own
    /// ReputationPenalty (StrategyConverter) row. The post-walk reputation leg folds the
    /// converter legs by their EFFECTIVE amount. A real mismatch still reports.
    /// </summary>
    [Collection("Sequential")]
    public class PostWalkConverterReputationFoldTests : IDisposable
    {
        private const double MilestoneUt = 199312197.7;
        private readonly List<string> logLines = new List<string>();

        public PostWalkConverterReputationFoldTests()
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

        private static GameStateEvent Rep(double before, double after, string reason = "Progression")
        {
            return new GameStateEvent
            {
                ut = MilestoneUt,
                eventType = GameStateEventType.ReputationChanged,
                key = reason,
                valueBefore = before,
                valueAfter = after,
                recordingId = ""
            };
        }

        private static GameAction Milestone(float effectiveRep)
        {
            return new GameAction
            {
                UT = MilestoneUt,
                Type = GameActionType.MilestoneAchievement,
                MilestoneId = "Moho/Escape",
                Effective = true,
                MilestoneRepAwarded = 2f,
                EffectiveRep = effectiveRep
            };
        }

        private static GameAction Take(float nominal, float effective, double ut = MilestoneUt)
        {
            return new GameAction
            {
                UT = ut,
                Type = GameActionType.ReputationPenalty,
                RepPenaltySource = ReputationPenaltySource.StrategyConverter,
                NominalPenalty = nominal,
                EffectiveRep = -effective
            };
        }

        private static GameAction Yield(float effective, StockPool awardPool)
        {
            return new GameAction
            {
                UT = MilestoneUt,
                Type = GameActionType.ReputationEarning,
                RepSource = ReputationSource.Strategy,
                NominalRep = effective,
                EffectiveRep = effective,
                ConversionCause = new ConversionCause
                {
                    Type = GameActionType.MilestoneAchievement, SourcePool = awardPool, Key = "Moho/Escape"
                }.Format()
            };
        }

        private void Reconcile(GameStateEvent[] events, params GameAction[] actions)
        {
            PostWalkActionReconciler.ReconcilePostWalk(
                new List<GameStateEvent>(events), new List<GameAction>(actions), null);
        }

        /// <summary>Clears the log and the reconciler's once-per-session warnings.</summary>
        private void StartAnotherReconcile()
        {
            logLines.Clear();
            LedgerOrchestrator.ResetForTesting();
            PostWalkActionReconciler.SetResourceTrackingAvailabilityForTesting(true, true, true);
        }

        private void AssertMatches()
        {
            Assert.DoesNotContain(logLines, l => l.Contains("][WARN]") || l.Contains("][ERROR]"));
            Assert.Contains(logLines, l => l.Contains("Post-walk reconcile: actions=")
                && l.Contains("mismatches(funds/rep/sci)=0/0/0"));
        }

        [Fact]
        public void MohoEscapeUnderFundraising_FoldsTheEffectiveTake_Matches()
        {
            // Seen: expected=2.0, observed=1.4. The nominal take (0.50) leaves 1.88, still
            // outside the 0.1 tolerance; the effective one (0.61) closes it.
            Reconcile(new[] { Rep(800.0, 801.38) }, Milestone(1.99f), Take(0.50f, 0.61f));

            AssertMatches();
            Assert.Contains(logLines, l =>
                l.Contains("Post-walk reputation window: grossed the observed NET credit")
                && l.Contains("keyed 'Progression'"));
        }

        [Fact]
        public void WithoutTheTakeRow_OrWithATakeAtAnotherMoment_StillReports()
        {
            Reconcile(new[] { Rep(800.0, 801.38) }, Milestone(1.99f));
            Assert.Contains(logLines, l => l.Contains("[WARN]")
                && l.Contains("Earnings reconciliation (post-walk, rep): MilestoneAchievement")
                && l.Contains("expected=2.0, observed=1.4"));

            StartAnotherReconcile();
            Reconcile(new[] { Rep(800.0, 801.38) }, Milestone(1.99f), Take(0.50f, 0.61f, MilestoneUt + 1.0));
            Assert.Contains(logLines, l => l.Contains("mismatches(funds/rep/sci)=0/1/0"));
        }

        [Fact]
        public void ARealMismatchBeyondTheTake_StillReports()
        {
            Reconcile(new[] { Rep(800.0, 803.38) }, Milestone(1.99f), Take(0.50f, 0.61f));
            Assert.Contains(logLines, l => l.Contains("[WARN]") && l.Contains("expected=2.0, observed=4.0"));
        }

        [Fact]
        public void ATakeThatLeavesTheEventUnderTheCaptureThreshold_IsNotAMissingEvent()
        {
            // 1.20 - 0.61 = 0.59: the recorder drops the one event stock fires.
            var milestoneSeen = new GameStateEvent
            {
                ut = MilestoneUt, eventType = GameStateEventType.MilestoneAchieved, key = "Moho/Escape", recordingId = ""
            };
            Reconcile(new[] { milestoneSeen }, Milestone(1.20f), Take(0.50f, 0.61f));
            Assert.DoesNotContain(logLines, l => l.Contains("][WARN]"));
            Assert.Contains(logLines, l => l.Contains("with its strategy converter leg: 0.6"));

            // The award alone would have been captured: with no take the event is missing.
            StartAnotherReconcile();
            Reconcile(new[] { milestoneSeen }, Milestone(1.20f));
            Assert.Contains(logLines, l => l.Contains("[WARN]") && l.Contains("no matching ReputationChanged event"));
        }

        [Fact]
        public void AYieldInTheAwardsOwnEvent_IsFolded()
        {
            // Leadership Initiative raises the award itself: one event carries both.
            Reconcile(new[] { Rep(100.0, 102.4) }, Milestone(1.99f), Yield(0.41f, StockPool.Reputation));
            AssertMatches();
        }

        [Theory]
        [InlineData(1.5f, true)]
        [InlineData(0.4f, false)]
        public void AYieldOfAFundsAward_IsFoldedOnlyWhenItsOwnEventWasRecorded(float yield, bool recorded)
        {
            // Appreciation Campaign turns the milestone's funds into reputation: an event of its
            // own under the same reason, and the recorder drops one under a point.
            var events = recorded
                ? new[] { Rep(100.0, 100.0 + yield), Rep(100.0 + yield, 101.99 + yield) }
                : new[] { Rep(100.0 + yield, 101.99 + yield) };
            Reconcile(events, Milestone(1.99f), Yield(yield, StockPool.Funds));
            AssertMatches();
        }

        [Fact]
        public void ATakeOnAReputationPenalty_IsFolded()
        {
            var fail = new GameAction
            {
                UT = MilestoneUt,
                Type = GameActionType.ContractFail,
                ContractId = "c1",
                Effective = true,
                RepPenalty = 5f,
                EffectiveRep = -5f
            };
            Reconcile(new[] { Rep(100.0, 94.5, "ContractPenalty") }, fail, Take(0.5f, 0.5f));
            AssertMatches();
        }

        [Fact]
        public void AnExchangersReputationInput_IsNoConverterLeg()
        {
            var row = Take(5f, 5f);
            row.RepPenaltySource = ReputationPenaltySource.Strategy;
            Assert.False(PostWalkActionReconciler.TryClassifyConverterLeg(
                row, GameStateEventType.ReputationChanged, out _, out _));
        }
    }
}
