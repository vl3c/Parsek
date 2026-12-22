using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// POSTWALK-SCIENCE-PENDING-CREDIT-FALSE-ERROR (owner's Steam play session of 2026-12-19,
    /// Duna 4 recovery). A recovery's science credit can reach the post-walk reconcile
    /// before its ScienceEarning row: a progress node completed inside the same stock
    /// dispatch fires a recalc first. The patch already holds that credit forward as pending
    /// (KspStatePatcher.AdjustSciencePatchTargetForPendingRecentScienceEarning); the post-walk
    /// science leg now counts the same pending figure instead of reporting a mismatch plus an
    /// ERROR dump. A real mismatch still reports.
    /// </summary>
    [Collection("Sequential")]
    public class PostWalkPendingScienceTests : IDisposable
    {
        private const double RecoveryUt = 1000.0;
        private readonly List<string> logLines = new List<string>();

        public PostWalkPendingScienceTests()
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

        private static GameStateEvent Recovery(double ut, double before, double after, string recordingId = "")
        {
            return new GameStateEvent
            {
                ut = ut,
                eventType = GameStateEventType.ScienceChanged,
                key = "VesselRecovery",
                valueBefore = before,
                valueAfter = after,
                recordingId = recordingId
            };
        }

        private static GameAction Subject(double ut, string subjectId, float science)
        {
            return new GameAction
            {
                UT = ut,
                Type = GameActionType.ScienceEarning,
                SubjectId = subjectId,
                Method = ScienceMethod.Recovered,
                Effective = true,
                ScienceAwarded = science,
                EffectiveScience = science,
                StartUT = (float)ut,
                EndUT = (float)ut
            };
        }

        /// <summary>Two subjects recovered; only the first one's row is in the ledger yet.</summary>
        private static void RecoveryWithOneRowMissing(
            out List<GameStateEvent> events, out List<GameAction> actions)
        {
            events = new List<GameStateEvent>
            {
                Recovery(RecoveryUt, 100.0, 110.0),   // stored subject, +10
                Recovery(RecoveryUt, 110.0, 125.0)    // its row not stored yet, +15
            };
            actions = new List<GameAction> { Subject(RecoveryUt, "temperatureScan@DunaInSpaceHigh", 10f) };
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

        private void AssertMismatchReported()
        {
            Assert.Contains(logLines, l => l.Contains("[WARN]")
                && l.Contains("Earnings reconciliation (post-walk, sci): ScienceEarning")
                && l.Contains("expected=10.0, observed=25.0")
                && l.Contains("post-walk delta mismatch"));
            Assert.Contains(logLines, l => l.Contains("[ERROR]") && l.Contains("Science reconcile dump (post-walk)"));
            Assert.Contains("mismatches(funds/rep/sci)=0/0/1", SummaryLine());
        }

        [Fact]
        public void SurplusCoveredByThePendingCredit_IsNotAMismatch()
        {
            RecoveryWithOneRowMissing(out var events, out var actions);

            PostWalkActionReconciler.ReconcilePostWalk(events, actions, null,
                () => new PostWalkActionReconciler.PendingScienceCredit(15.0, RecoveryUt));

            Assert.DoesNotContain(logLines, l => l.Contains("][WARN]") || l.Contains("][ERROR]"));
            Assert.Contains(logLines, l => l.Contains("[INFO]")
                && l.Contains("Post-walk sci leg pending: ScienceEarning")
                && l.Contains("expected=10.0, observed=25.0")
                && l.Contains("surplus 15.0 is covered by 15.0 pending stock science credit"));
            string summary = SummaryLine();
            Assert.Contains("mismatches(funds/rep/sci)=0/0/0", summary);
            Assert.Contains("pendingSci=1", summary);
        }

        [Fact]
        public void NoPendingProvider_TheSurplusStillReports()
        {
            // The facade the tests and old callers use passes no provider: unchanged behaviour.
            RecoveryWithOneRowMissing(out var events, out var actions);

            PostWalkActionReconciler.ReconcilePostWalk(events, actions, null);

            AssertMismatchReported();
            Assert.Contains("pendingSci=0", SummaryLine());
        }

        [Fact]
        public void PendingCreditSmallerThanTheSurplus_StillReports()
        {
            RecoveryWithOneRowMissing(out var events, out var actions);

            PostWalkActionReconciler.ReconcilePostWalk(events, actions, null,
                () => new PostWalkActionReconciler.PendingScienceCredit(5.0, RecoveryUt));

            AssertMismatchReported();
        }

        [Fact]
        public void PendingCreditAtAnotherClock_StillReports()
        {
            // The pending credit belongs to a credit at another moment, not this recovery.
            RecoveryWithOneRowMissing(out var events, out var actions);

            PostWalkActionReconciler.ReconcilePostWalk(events, actions, null,
                () => new PostWalkActionReconciler.PendingScienceCredit(15.0, RecoveryUt + 60.0));

            AssertMismatchReported();
        }

        [Fact]
        public void Shortfall_IsNeverExcusedByAPendingCredit()
        {
            // The ledger expects more than stock paid: a pending credit only explains a surplus.
            var events = new List<GameStateEvent> { Recovery(RecoveryUt, 100.0, 105.0) };
            var actions = new List<GameAction> { Subject(RecoveryUt, "crewReport@DunaInSpaceHigh", 10f) };

            PostWalkActionReconciler.ReconcilePostWalk(events, actions, null,
                () => new PostWalkActionReconciler.PendingScienceCredit(15.0, RecoveryUt));

            Assert.Contains(logLines, l => l.Contains("[WARN]")
                && l.Contains("expected=10.0, observed=5.0")
                && l.Contains("post-walk delta mismatch"));
            Assert.Contains("pendingSci=0", SummaryLine());
        }

        [Fact]
        public void ProviderThatThrows_CountsAsNoPendingCredit()
        {
            RecoveryWithOneRowMissing(out var events, out var actions);

            PostWalkActionReconciler.ReconcilePostWalk(events, actions, null,
                () => throw new InvalidOperationException("no clock"));

            AssertMismatchReported();
            Assert.Contains(logLines, l => l.Contains("Post-walk pending science credit unavailable"));
        }

        [Fact]
        public void ProviderIsNotReadWhenNothingIsInSurplus()
        {
            var events = new List<GameStateEvent> { Recovery(RecoveryUt, 100.0, 110.0) };
            var actions = new List<GameAction> { Subject(RecoveryUt, "crewReport@DunaInSpaceHigh", 10f) };
            int reads = 0;

            PostWalkActionReconciler.ReconcilePostWalk(events, actions, null,
                () => { reads++; return new PostWalkActionReconciler.PendingScienceCredit(15.0, RecoveryUt); });

            Assert.Equal(0, reads);
            Assert.Contains("mismatches(funds/rep/sci)=0/0/0", SummaryLine());
        }

        [Fact]
        public void OnePendingCreditCoversOneSurplusOnly()
        {
            // Two recordings' recoveries at one clock, each 15 over its ledger rows, but only
            // 15 pending: the first comparison spends it, the second still reports.
            RecordingStore.AddRecordingWithTreeForTesting(new Recording
            {
                RecordingId = "rec-a", VesselName = "A", MergeState = MergeState.Immutable
            });
            RecordingStore.AddRecordingWithTreeForTesting(new Recording
            {
                RecordingId = "rec-b", VesselName = "B", MergeState = MergeState.Immutable
            });
            var a = Subject(RecoveryUt, "crewReport@DunaInSpaceHigh", 10f);
            a.RecordingId = "rec-a";
            var b = Subject(RecoveryUt, "crewReport@IkeInSpaceHigh", 10f);
            b.RecordingId = "rec-b";
            var events = new List<GameStateEvent>
            {
                Recovery(RecoveryUt, 100.0, 125.0, "rec-a"),
                Recovery(RecoveryUt, 125.0, 150.0, "rec-b")
            };

            PostWalkActionReconciler.ReconcilePostWalk(events, new List<GameAction> { a, b }, null,
                () => new PostWalkActionReconciler.PendingScienceCredit(15.0, RecoveryUt));

            string summary = SummaryLine();
            Assert.Contains("pendingSci=1", summary);
            Assert.Contains("mismatches(funds/rep/sci)=0/0/1", summary);
        }

        [Theory]
        // expected, observed, pending, nowUt, covered
        [InlineData(56.8, 71.8, 15.0, 1000.0, true)]     // the Duna 4 recovery's numbers
        [InlineData(56.8, 71.8, 14.95, 1000.0, true)]    // within the 0.1 tolerance
        [InlineData(56.8, 71.8, 14.8, 1000.0, false)]    // pending short of the surplus
        [InlineData(56.8, 56.85, 15.0, 1000.0, false)]   // no surplus past the tolerance
        [InlineData(56.8, 41.8, 15.0, 1000.0, false)]    // a shortfall
        [InlineData(56.8, 71.8, 0.0, 1000.0, false)]     // nothing pending
        [InlineData(56.8, 71.8, 15.0, 1100.0, false)]    // pending at another clock
        [InlineData(56.8, 71.8, 15.0, 1006.05, true)]    // at the padded window edge
        [InlineData(56.8, 71.8, 15.0, 1006.2, false)]    // past the padded window edge
        public void IsSurplusCoveredByPendingScienceCredit_Table(
            double expected, double observed, double pending, double nowUt, bool covered)
        {
            Assert.Equal(covered, PostWalkActionReconciler.IsSurplusCoveredByPendingScienceCredit(
                "VesselRecovery", expected, observed, 0.1, pending, nowUt, 994.0, 1006.0));
        }

        [Fact]
        public void IsSurplusCoveredByPendingScienceCredit_NaNClock_IsNotCovered()
        {
            Assert.False(PostWalkActionReconciler.IsSurplusCoveredByPendingScienceCredit(
                "VesselRecovery", 10.0, 25.0, 0.1, 15.0, double.NaN, 994.0, 1006.0));
        }

        [Theory]
        [InlineData("VesselRecovery", true)]
        [InlineData("ScienceTransmission", true)]
        [InlineData("Progression", false)]
        [InlineData("ContractReward", false)]
        [InlineData(null, false)]
        public void IsSurplusCoveredByPendingScienceCredit_OnlySubjectReasonKeys(string key, bool covered)
        {
            Assert.Equal(covered, PostWalkActionReconciler.IsSurplusCoveredByPendingScienceCredit(
                key, 10.0, 25.0, 0.1, 15.0, 1000.0, 994.0, 1006.0));
        }

        [Fact]
        public void MilestoneScienceSurplusAtThePendingClock_StillReports()
        {
            // A recovery's subject credit is pending at this clock, but the surplus sits on a
            // milestone's Progression comparison: that is not the pending credit, so it reports.
            var events = new List<GameStateEvent>
            {
                new GameStateEvent
                {
                    ut = RecoveryUt,
                    eventType = GameStateEventType.ScienceChanged,
                    key = "Progression",
                    valueBefore = 100.0,
                    valueAfter = 121.0,
                    recordingId = ""
                }
            };
            var actions = new List<GameAction>
            {
                new GameAction
                {
                    UT = RecoveryUt,
                    Type = GameActionType.MilestoneAchievement,
                    MilestoneId = "Duna/Landing",
                    Effective = true,
                    MilestoneScienceAwarded = 6f
                }
            };
            int reads = 0;

            PostWalkActionReconciler.ReconcilePostWalk(events, actions, null,
                () => { reads++; return new PostWalkActionReconciler.PendingScienceCredit(15.0, RecoveryUt); });

            Assert.Equal(0, reads);
            Assert.Contains(logLines, l => l.Contains("[WARN]")
                && l.Contains("Earnings reconciliation (post-walk, sci): MilestoneAchievement")
                && l.Contains("expected=6.0, observed=21.0")
                && l.Contains("post-walk delta mismatch"));
            string summary = SummaryLine();
            Assert.Contains("mismatches(funds/rep/sci)=0/0/1", summary);
            Assert.Contains("pendingSci=0", summary);
        }
    }
}
