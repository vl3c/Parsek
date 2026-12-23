using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// LEDGER-RECOVERY-RECALC-PER-SUBJECT: the live-event recalculations a vessel recovery
    /// requests (one per recovered science subject, the payout, crew XP) share one walk, run
    /// when the recovery scope closes, and the career that walk leaves is the one the
    /// per-request walks left.
    /// </summary>
    [Collection("Sequential")]
    public class LiveRecalcBatchTests : IDisposable
    {
        private const uint RecoveredPid = 424242u;
        private const string Route = "in-flight-recover";

        private readonly List<string> logLines = new List<string>();
        private int walks;

        public LiveRecalcBatchTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            RecordingStore.SuppressLogging = true;
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            GameStateStore.SuppressLogging = true;
            ResetAll();
        }

        public void Dispose()
        {
            LedgerHeldWindow.Clear("test");
            CurrencyScenarioReadiness.ResetForTesting();
            RecoveryDispatchScope.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            KspStatePatcher.ResetForTesting();
            RecordingStore.ResetForTesting();
            RecordingStore.SuppressLogging = false;
            GameStateRecorder.ResetForTesting();
            GameStateStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private void ResetAll()
        {
            LedgerHeldWindow.Clear("test");
            CurrencyScenarioReadiness.ResetForTesting();
            RecoveryDispatchScope.ResetForTesting();
            GameStateStore.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            RecordingStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            // Every recalculation walk ends by raising this signal once.
            LedgerTimelineSignal.OnTimelineDataChanged = () => walks++;
            walks = 0;
        }

        // ---- the coalesce gate (pure) ----

        [Fact]
        public void DecideCoalesceRefusal_EverythingSettled_Coalesces()
        {
            Assert.Null(LiveRecalcBatch.DecideCoalesceRefusal(
                true, true, true, true, true, true, gapTakeoverOpen: false));
        }

        [Theory]
        [InlineData(0, "funds-seed-owed")]
        [InlineData(1, "science-seed-owed")]
        [InlineData(2, "reputation-seed-owed")]
        [InlineData(3, "progress-seed-owed")]
        [InlineData(4, "subject-seed-owed")]
        [InlineData(5, "contract-adoption-owed")]
        [InlineData(6, "uninstall-gap-takeover-open")]
        public void DecideCoalesceRefusal_AnOwedCapture_WalksNow(int unsettled, string expected)
        {
            var settled = new bool[6];
            for (int i = 0; i < settled.Length; i++)
                settled[i] = i != unsettled;
            Assert.Equal(expected, LiveRecalcBatch.DecideCoalesceRefusal(
                settled[0], settled[1], settled[2], settled[3], settled[4], settled[5],
                gapTakeoverOpen: unsettled == 6));
        }

        // ---- batch mechanics ----

        [Fact]
        public void TryAbsorb_NoBatchOpen_DoesNotAbsorb()
        {
            LiveRecalcBatch.CoalesceRefusalForTesting = () => null;
            Assert.False(LiveRecalcBatch.TryAbsorb(10.0, "ksc-science", clockAdvance: false, describeRefusal: () => null));
            Assert.False(LiveRecalcBatch.HasPending);
        }

        [Fact]
        public void TryAbsorb_ClockAdvance_IsNeverAbsorbed()
        {
            LiveRecalcBatch.CoalesceRefusalForTesting = () => null;
            LiveRecalcBatch.Begin("test");
            Assert.False(LiveRecalcBatch.TryAbsorb(10.0, "ksc-clock", clockAdvance: true, describeRefusal: () => null));
            Assert.False(LiveRecalcBatch.HasPending);
            LiveRecalcBatch.End("test", (ut, reason) => { });
        }

        [Fact]
        public void RecoveryScope_ManySubjects_OneWalkWhenTheScopeCloses()
        {
            SeedCareer();
            LedgerOrchestrator.RecalculateAndPatch();
            walks = 0;
            logLines.Clear();

            RecoveryDispatchScope.Open(Identity(), RecoveredPid, Route);
            for (int i = 0; i < 5; i++)
                Assert.True(LedgerOrchestrator.TryRecordKscScienceSubject(Subject(i), vesselName: null));
            Assert.Equal(0, walks);
            Assert.Equal(5, LiveRecalcBatch.PendingAbsorbedCount);

            RecoveryDispatchScope.Close(Route);

            Assert.Equal(1, walks);
            Assert.False(LiveRecalcBatch.HasPending);
            Assert.False(LiveRecalcBatch.IsOpen);
            Assert.Contains(logLines, l =>
                l.Contains("[LedgerOrchestrator]")
                && l.Contains("Coalesced live-event recalc: site=recovery:" + Route)
                && l.Contains("trigger=batch-end")
                && l.Contains("absorbed=5")
                && l.Contains("reasons=[ksc-science x5]"));
            // The one walk is the last request's, with the decision line it always had.
            Assert.Single(logLines, l => l.Contains("Live-event recalc decision: reason=ksc-science"));
        }

        [Fact]
        public void NestedRecoveryScopes_OnlyTheOutermostCloseWalks()
        {
            SeedCareer();
            LedgerOrchestrator.RecalculateAndPatch();
            walks = 0;
            logLines.Clear();

            RecoveryDispatchScope.Open(Identity(), RecoveredPid, Route);
            LedgerOrchestrator.TryRecordKscScienceSubject(Subject(0), vesselName: null);
            RecoveryDispatchScope.Open(Identity(), RecoveredPid, "proto-vessel-clean");
            LedgerOrchestrator.TryRecordKscScienceSubject(Subject(1), vesselName: null);
            RecoveryDispatchScope.Close("proto-vessel-clean");
            Assert.Equal(0, walks);
            Assert.True(LiveRecalcBatch.HasPending);

            RecoveryDispatchScope.Close(Route);

            Assert.Equal(1, walks);
            Assert.Contains(logLines, l => l.Contains("Coalesced live-event recalc") && l.Contains("absorbed=2"));
        }

        [Fact]
        public void OwedCapture_RequestWalksAtOnce()
        {
            SeedCareer();
            LedgerOrchestrator.RecalculateAndPatch();
            walks = 0;
            logLines.Clear();
            LiveRecalcBatch.CoalesceRefusalForTesting = () => "funds-seed-owed";

            RecoveryDispatchScope.Open(Identity(), RecoveredPid, Route);
            LedgerOrchestrator.TryRecordKscScienceSubject(Subject(0), vesselName: null);
            LedgerOrchestrator.TryRecordKscScienceSubject(Subject(1), vesselName: null);
            Assert.Equal(2, walks);
            RecoveryDispatchScope.Close(Route);

            Assert.Equal(2, walks);
            Assert.Contains(logLines, l =>
                l.Contains("Live-event recalc not coalesced") && l.Contains("refusal=funds-seed-owed"));
            Assert.DoesNotContain(logLines, l => l.Contains("Coalesced live-event recalc"));
        }

        [Fact]
        public void AnotherWalkInsideTheBatch_RunsTheHeldOneFirst()
        {
            List<string> perRequest = RunSubjectThenFullWalk(inScope: false);
            Assert.Equal(2, walks);

            ResetAll();
            logLines.Clear();
            List<string> batched = RunSubjectThenFullWalk(inScope: true);

            Assert.Equal(2, walks);
            Assert.False(LiveRecalcBatch.HasPending);
            int drained = logLines.FindIndex(l =>
                l.Contains("Coalesced live-event recalc") && l.Contains("trigger=before-another-walk")
                && l.Contains("absorbed=1"));
            Assert.True(drained >= 0);
            // After the other walk is requested: the held walk runs to its end first (its
            // decision line, then a completed walk), then the other walk completes.
            int requested = logLines.FindIndex(l => l.Contains("other-walk-requested"));
            int heldDecision = logLines.FindIndex(l =>
                l.Contains("Live-event recalc decision: reason=ksc-science"));
            var walkEnds = new List<int>();
            for (int i = requested; i < logLines.Count; i++)
                if (logLines[i].Contains("test-walk-completed"))
                    walkEnds.Add(i);
            Assert.True(requested < drained && drained < heldDecision,
                "requested=" + requested + " drained=" + drained + " held=" + heldDecision);
            Assert.Equal(2, walkEnds.Count);
            Assert.True(heldDecision < walkEnds[0], "held=" + heldDecision + " firstEnd=" + walkEnds[0]);
            Assert.Contains(logLines, l =>
                l.Contains("Live-event recalc batch closed") && l.Contains("absorbed=0"));

            List<string> diff = CareerStateDump.Diff(perRequest, batched);
            Assert.True(diff.Count == 0, "career differs:\n" + string.Join("\n", diff.Take(60)));
        }

        private List<string> RunSubjectThenFullWalk(bool inScope)
        {
            SeedCareer();
            LedgerOrchestrator.RecalculateAndPatch();
            walks = 0;

            if (inScope)
                RecoveryDispatchScope.Open(Identity(), RecoveredPid, Route);
            Assert.True(LedgerOrchestrator.TryRecordKscScienceSubject(Subject(0), vesselName: null));
            Assert.Equal(inScope ? 0 : 1, walks);

            LedgerTimelineSignal.OnTimelineDataChanged = () =>
            {
                walks++;
                logLines.Add("test-walk-completed");
            };
            logLines.Add("other-walk-requested");
            LedgerOrchestrator.RecalculateAndPatch();
            if (inScope)
                RecoveryDispatchScope.Close(Route);

            var lines = CareerStateDump.Capture();
            lines.AddRange(CareerStateDump.CaptureKerbals());
            return Normalize(lines);
        }

        [Fact]
        public void ClockAdvanceInsideTheBatch_HeldWalkKeepsTheHeldThroughFloor()
        {
            SeedCareer();
            // A committed future row past the subject's UT makes the held request a cutoff walk.
            Ledger.AddAction(new GameAction
            {
                ActionId = "act_future_science",
                UT = 1500.0,
                Type = GameActionType.ScienceEarning,
                SubjectId = "mysteryGoo@DunaSrfLanded",
                ScienceAwarded = 12f,
                SubjectMaxValue = 40f,
                Method = ScienceMethod.Recovered,
                RecordingId = "future-rec",
            });
            LedgerOrchestrator.RecalculateAndPatch();
            LedgerHeldWindow.InstallAfterLoad(100.0, 2000.0, "test");
            Assert.True(LedgerHeldWindow.IsSet);
            walks = 0;
            logLines.Clear();

            RecoveryDispatchScope.Open(Identity(), RecoveredPid, Route);
            Assert.True(LedgerOrchestrator.TryRecordKscScienceSubject(Subject(0), vesselName: null));
            Assert.Equal(0, walks);

            LedgerOrchestrator.RecalculateAndPatchForClockAdvance(2500.0, "clock-test");
            RecoveryDispatchScope.Close(Route);

            Assert.Equal(2, walks);
            Assert.False(LedgerHeldWindow.IsSet);
            int drained = logLines.FindIndex(l =>
                l.Contains("Coalesced live-event recalc") && l.Contains("trigger=before-another-walk"));
            int raised = logLines.FindIndex(l =>
                l.Contains("walk cutoff 1000 raised to the ledger held-through UT 2000"));
            int expired = logLines.FindIndex(l =>
                l.Contains("reached the ledger held-through UT") && l.Contains("floor expired"));
            Assert.True(drained >= 0 && raised > drained && expired > raised,
                "drained=" + drained + " raised=" + raised + " expired=" + expired);
        }

        [Fact]
        public void LoadWithNoRecoveryScope_ResetsALeakedBatch()
        {
            LiveRecalcBatch.CoalesceRefusalForTesting = () => null;
            LiveRecalcBatch.Begin("recovery:leaked");
            Assert.True(LiveRecalcBatch.TryAbsorb(10.0, "ksc-science", false, () => null));

            RecoveryDispatchScope.ResetLeakedLiveRecalcBatch("OnLoad");

            Assert.False(LiveRecalcBatch.IsOpen);
            Assert.False(LiveRecalcBatch.HasPending);
            Assert.Equal(0, walks);
            Assert.Single(logLines, l =>
                l.Contains("[WARN]") && l.Contains("Live-event recalc batch found left open and reset")
                && l.Contains("site=OnLoad") && l.Contains("depth=1") && l.Contains("absorbed=1")
                && l.Contains("reasons=[ksc-science x1]"));
        }

        [Fact]
        public void LoadWithNoRecoveryScope_CleanBatch_LogsNothing()
        {
            RecoveryDispatchScope.ResetLeakedLiveRecalcBatch("OnLoad");

            Assert.False(LiveRecalcBatch.IsOpen);
            Assert.DoesNotContain(logLines, l => l.Contains("found left open"));
        }

        [Fact]
        public void LoadWithARecoveryScopeOpen_LeavesTheBatchToIt()
        {
            LiveRecalcBatch.CoalesceRefusalForTesting = () => null;
            RecoveryDispatchScope.Open(Identity(), RecoveredPid, Route);
            Assert.True(LiveRecalcBatch.TryAbsorb(10.0, "ksc-science", false, () => null));

            RecoveryDispatchScope.ResetLeakedLiveRecalcBatch("OnLoad");

            Assert.True(LiveRecalcBatch.IsOpen);
            Assert.True(LiveRecalcBatch.HasPending);
            Assert.DoesNotContain(logLines, l => l.Contains("found left open"));
            Assert.Contains(logLines, l => l.Contains("Live-event recalc batch left to the open recovery scope"));
            LiveRecalcBatch.ResetForTesting();
            RecoveryDispatchScope.ResetForTesting();
        }

        [Fact]
        public void FailedWalk_IsLoggedAndTheBatchCloses()
        {
            SeedCareer();
            LedgerOrchestrator.RecalculateAndPatch();
            logLines.Clear();

            RecoveryDispatchScope.Open(Identity(), RecoveredPid, Route);
            LedgerOrchestrator.TryRecordKscScienceSubject(Subject(0), vesselName: null);
            LedgerTimelineSignal.OnTimelineDataChanged = () => { throw new InvalidOperationException("boom"); };

            RecoveryDispatchScope.Close(Route);

            Assert.False(LiveRecalcBatch.IsOpen);
            Assert.False(LiveRecalcBatch.HasPending);
            Assert.False(RecoveryDispatchScope.IsOpen);
            Assert.Contains(logLines, l =>
                l.Contains("[WARN]") && l.Contains("Coalesced live-event recalc failed")
                && l.Contains("InvalidOperationException"));
        }

        // ---- the career the batch leaves equals the per-request one ----

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void BatchedRecovery_LeavesTheSameCareerAsPerRequestWalks(bool committedFutureRow)
        {
            List<string> perRequest = RunRecovery(committedFutureRow, inScope: false, out double perRequestScience);
            Assert.DoesNotContain(logLines, l => l.Contains("Coalesced live-event recalc"));

            ResetAll();
            logLines.Clear();
            List<string> batched = RunRecovery(committedFutureRow, inScope: true, out double batchedScience);
            Assert.Contains(logLines, l =>
                l.Contains("Coalesced live-event recalc") && l.Contains("absorbed=9")
                && l.Contains("reasons=[ksc-science x7, vessel-recovery x1, ksc-science-late x1]"));
            Assert.Equal(1, walks);

            List<string> diff = CareerStateDump.Diff(perRequest, batched);
            Assert.True(diff.Count == 0, "career differs:\n" + string.Join("\n", diff.Take(60)));
            Assert.Equal(perRequestScience, batchedScience, 6);
        }

        // ---- a game mode whose funds / reputation pools stock never creates ----

        [Theory]
        [InlineData(Game.Modes.SCIENCE_SANDBOX, false)]
        [InlineData(Game.Modes.SCIENCE_SANDBOX, true)]
        [InlineData(Game.Modes.MISSION, false)]
        public void PoolTheModeNeverCreates_RecoveryWalksOnceAndLeavesTheSameState(
            Game.Modes mode, bool committedFutureRow)
        {
            CurrencyScenarioReadiness.ModeProviderForTesting = () => mode;
            bool fundsPool = mode == Game.Modes.MISSION;
            List<string> perRequest = RunRecovery(
                committedFutureRow, inScope: false, out double perRequestScience, fundsPool, repPool: false);
            Assert.True(walks >= 8, "per-request walks=" + walks);

            ResetAll();
            CurrencyScenarioReadiness.ModeProviderForTesting = () => mode;
            logLines.Clear();
            List<string> batched = RunRecovery(
                committedFutureRow, inScope: true, out double batchedScience, fundsPool, repPool: false);

            Assert.DoesNotContain(logLines, l => l.Contains("Live-event recalc not coalesced"));
            Assert.Equal(1, walks);
            List<string> diff = CareerStateDump.Diff(perRequest, batched);
            Assert.True(diff.Count == 0, "state differs:\n" + string.Join("\n", diff.Take(60)));
            Assert.Equal(perRequestScience, batchedScience, 6);
        }

        [Fact]
        public void PoolTheModeCreates_StillOwed_WalksNow()
        {
            CurrencyScenarioReadiness.ModeProviderForTesting = () => Game.Modes.CAREER;
            Assert.Equal("funds-seed-owed", LedgerOrchestrator.DescribeLiveRecalcCoalesceRefusal());

            // No game, or a mode nobody classified: keep the full set, so nothing settles early.
            CurrencyScenarioReadiness.ModeProviderForTesting = () => null;
            Assert.Equal("funds-seed-owed", LedgerOrchestrator.DescribeLiveRecalcCoalesceRefusal());

            // Science still owes its own seed; only the two pools it lacks count as settled.
            CurrencyScenarioReadiness.ModeProviderForTesting = () => Game.Modes.SCIENCE_SANDBOX;
            Assert.Equal("science-seed-owed", LedgerOrchestrator.DescribeLiveRecalcCoalesceRefusal());
        }

        [Fact]
        public void PoolTheModeDoesNotCreate_ButIsLive_StaysOwed()
        {
            // Another mod can create the pool in a mode stock does not: a walk would then seed
            // from it, so the capture is still owed.
            CurrencyScenarioReadiness.ModeProviderForTesting = () => Game.Modes.SCIENCE_SANDBOX;
            CurrencyScenarioReadiness.PresentProviderForTesting = () => CurrencySingletons.Funding;
            Assert.Equal("funds-seed-owed", LedgerOrchestrator.DescribeLiveRecalcCoalesceRefusal());
        }

        private List<string> RunRecovery(
            bool committedFutureRow, bool inScope, out double availableScience,
            bool fundsPool = true, bool repPool = true)
        {
            SeedCareer(fundsPool, repPool);
            if (committedFutureRow)
            {
                Ledger.AddAction(new GameAction
                {
                    ActionId = "act_future_science",
                    UT = 5000.0,
                    Type = GameActionType.ScienceEarning,
                    SubjectId = "mysteryGoo@DunaSrfLanded",
                    ScienceAwarded = 12f,
                    SubjectMaxValue = 40f,
                    Method = ScienceMethod.Recovered,
                    RecordingId = "future-rec",
                });
            }
            LedgerOrchestrator.RecalculateAndPatch();
            walks = 0;

            if (inScope)
                RecoveryDispatchScope.Open(Identity(), RecoveredPid, Route);

            // Eight submissions, one of them a second submission of a subject already recovered
            // (same subject, a later capture) and one the exact duplicate the ledger dedup drops.
            for (int i = 0; i < 6; i++)
                LedgerOrchestrator.TryRecordKscScienceSubject(Subject(i), vesselName: null);
            var again = Subject(2);
            again.captureActionId = "act_subject_2_again";
            again.science = 0.75f;
            LedgerOrchestrator.TryRecordKscScienceSubject(again, vesselName: null);
            LedgerOrchestrator.TryRecordKscScienceSubject(Subject(3), vesselName: null);

            // A recovery payout row between the subjects, then one more science row.
            if (fundsPool)
                Ledger.AddAction(new GameAction
                {
                    ActionId = "act_recovery_funds",
                    UT = 1000.0,
                    Type = GameActionType.FundsEarning,
                    FundsAwarded = 2500f,
                    FundsSource = FundsEarningSource.Recovery,
                });
            LedgerOrchestrator.RecalculateAndPatchForLiveTimelineEvent(1000.0, "vessel-recovery");
            var late = Subject(6);
            late.captureUT = 1010.0;
            Ledger.AddAction(new GameAction
            {
                ActionId = "act_late_science",
                UT = late.captureUT,
                Type = GameActionType.ScienceEarning,
                SubjectId = late.subjectId,
                ScienceAwarded = late.science,
                SubjectMaxValue = late.subjectMaxValue,
                Method = ScienceMethod.Recovered,
            });
            LedgerOrchestrator.RecalculateAndPatchForLiveTimelineEvent(late.captureUT, "ksc-science-late");

            if (inScope)
                RecoveryDispatchScope.Close(Route);

            availableScience = LedgerOrchestrator.Science.GetAvailableScience();
            var lines = CareerStateDump.Capture();
            lines.AddRange(CareerStateDump.CaptureKerbals());
            return Normalize(lines);
        }

        private static readonly Regex RandomActionId = new Regex("act_[0-9a-f]{32}", RegexOptions.Compiled);

        /// <summary>
        /// The seed rows a walk creates take a fresh random id; numbered in order of first
        /// appearance, two runs that made the same rows in the same order read the same. The
        /// crew module's walk counter is left out: it counts walks, and fewer walks is the
        /// point. Its one reader (KerbalsModule.ResolveLastTriggeredReleaseUT) asks only
        /// whether any walk ran since a snapshot taken before the recovery, which both runs
        /// answer yes.
        /// </summary>
        private static List<string> Normalize(List<string> lines)
        {
            var names = new Dictionary<string, string>(StringComparer.Ordinal);
            var result = new List<string>(lines.Count);
            foreach (string line in lines)
            {
                if (line.Contains(".postWalkCount = "))
                    continue;
                result.Add(RandomActionId.Replace(line, m =>
                {
                    string name;
                    if (!names.TryGetValue(m.Value, out name))
                    {
                        name = "act_random_" + names.Count.ToString(CultureInfo.InvariantCulture);
                        names[m.Value] = name;
                    }
                    return name;
                }));
            }
            result.Sort(StringComparer.Ordinal);
            return result;
        }

        private static void SeedCareer(bool fundsPool = true, bool repPool = true)
        {
            if (fundsPool) Ledger.AddAction(new GameAction
            {
                ActionId = "act_seed_funds",
                UT = 0.0,
                Type = GameActionType.FundsInitial,
                InitialFunds = 25000f,
            });
            Ledger.AddAction(new GameAction
            {
                ActionId = "act_seed_science",
                UT = 0.0,
                Type = GameActionType.ScienceInitial,
                InitialScience = 3f,
            });
            if (repPool) Ledger.AddAction(new GameAction
            {
                ActionId = "act_seed_rep",
                UT = 0.0,
                Type = GameActionType.ReputationInitial,
                InitialReputation = 5f,
            });
        }

        private static PendingScienceSubject Subject(int i)
        {
            return new PendingScienceSubject
            {
                subjectId = "experiment" + i.ToString(CultureInfo.InvariantCulture) + "@DunaSrfLanded",
                science = 2.5f + i,
                subjectMaxValue = 30f,
                captureUT = 1000.0,
                reasonKey = "VesselRecovery",
                recordingId = "",
                captureActionId = "act_subject_" + i.ToString(CultureInfo.InvariantCulture),
            };
        }

        private static RecoveredVesselIdentity Identity()
        {
            return RecoveredVesselIdentity.FromRawName("Lander", null);
        }
    }
}
