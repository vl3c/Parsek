using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Contracts;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// CONTRACT-REPAID-IN-FLIGHT-BEFORE-TAKEBACK: a contract a committed flight completed at UT
    /// T stays Active in stock after a Rewind-to-Launch; a later flight recording past T (the
    /// KSP patch deferred under the live recorder) must not be able to complete it and be paid
    /// again. The live mirror closes the contract silently when the clock crosses the committed
    /// outcome, or at the scene's seed pass when the clock is already past it.
    /// </summary>
    [Collection("Sequential")]
    public class CommittedContractOutcomeMirrorTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public CommittedContractOutcomeMirrorTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            GameStateStore.SuppressLogging = true;
            GameStateStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            KspStatePatcher.ResetForTesting();
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            CommittedMilestoneReach.ResetForTesting();
            CommittedMilestoneReach.SuppressedRecordingIdsProviderForTesting = () => null;
        }

        public void Dispose()
        {
            CommittedMilestoneReach.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            KspStatePatcher.ResetForTesting();
            GameStateStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private sealed class FakeContract : Contract
        {
            internal FakeContract(Guid guid, State state, double dateAccepted)
            {
                typeof(Contract).GetField("contractGuid", BindingFlags.Instance | BindingFlags.NonPublic)
                    .SetValue(this, guid);
                typeof(Contract).GetField("state", BindingFlags.Instance | BindingFlags.NonPublic)
                    .SetValue(this, state);
                typeof(Contract).GetField("dateAccepted", BindingFlags.Instance | BindingFlags.NonPublic)
                    .SetValue(this, dateAccepted);
            }

            protected override string GetTitle() => "Repaid Test";
        }

        private static readonly Guid Mun = new Guid("ec1c4d4d-0000-4000-8000-000000000001");
        private static readonly Guid Other = new Guid("ec1c4d4d-0000-4000-8000-000000000002");

        private static GameAction Accept(Guid id, double ut, double deadline = double.NaN) => new GameAction
        {
            Type = GameActionType.ContractAccept, UT = ut, ContractId = id.ToString(), DeadlineUT = deadline,
            CaptureSequence = 1,
        };

        private static GameAction Complete(Guid id, double ut, string rec = "rec-mun4") => new GameAction
        {
            Type = GameActionType.ContractComplete, UT = ut, ContractId = id.ToString(), RecordingId = rec,
            FundsReward = 37950f, RepReward = 5f, ScienceReward = 3f, CaptureSequence = 10,
        };

        private static GameAction Fail(Guid id, double ut, long cseq, bool parsekAuthored = false) => new GameAction
        {
            Type = GameActionType.ContractFail, UT = ut, ContractId = id.ToString(), CaptureSequence = cseq,
            ParsekAuthored = parsekAuthored,
        };

        private static GameAction Cancel(Guid id, double ut, bool requirementsLost) => new GameAction
        {
            Type = GameActionType.ContractCancel, UT = ut, ContractId = id.ToString(), CaptureSequence = 3,
            ContractRequirementsLost = requirementsLost,
        };

        private static KspStatePatcher.LiveContractEntry Live(Guid id, Contract.State state, double accepted) =>
            new KspStatePatcher.LiveContractEntry { Id = id, State = state, DateAccepted = accepted };

        private static CommittedContractOutcome Outcome(Guid id, ContractTerminalOutcome o, double ut) =>
            new CommittedContractOutcome { ContractId = id.ToString(), Outcome = o, UT = ut };

        // ================================================================
        // The collector: which committed ends the mirror closes a contract with
        // ================================================================

        // catches: the mirror taking an uncounted duplicate end (the second completion the
        // merge zeroed), or one past the clock.
        [Fact]
        public void Collect_TakesCountedEndsAtOrBeforeTheClockOnly()
        {
            GameAction counted = Complete(Mun, 1210645.92);
            GameAction duplicate = Complete(Mun, 1210700.0, "rec-mun6");
            duplicate.Effective = false;
            GameAction later = Complete(Other, 1300000.0);

            var got = CommittedMilestoneReach.CollectCommittedContractOutcomesAtOrBefore(
                new List<GameAction> { later, duplicate, counted }, 1210800.0, null, out int excluded);

            var only = Assert.Single(got);
            Assert.Equal(Mun.ToString(), only.ContractId);
            Assert.Equal(ContractTerminalOutcome.Completed, only.Outcome);
            Assert.Equal(1210645.92, only.UT);
            Assert.Equal(0, excluded);
        }

        // catches: a live Re-Fly attempt finding the contract it is re-flying already closed
        // by the very recording the attempt supersedes.
        [Fact]
        public void Collect_LeavesOutTheReFlySessionsSuppressedSubtree()
        {
            var got = CommittedMilestoneReach.CollectCommittedContractOutcomesAtOrBefore(
                new List<GameAction> { Complete(Mun, 100.0, "rec-origin"), Complete(Other, 110.0, "rec-kept") },
                500.0, new HashSet<string> { "rec-origin" }, out int excluded);

            Assert.Equal(Other.ToString(), Assert.Single(got).ContractId);
            Assert.Equal(1, excluded);
        }

        // catches: closing a contract for a deadline fail the walk synthesized: its penalty
        // reaches the pool only when stock itself expires the contract.
        [Fact]
        public void Collect_MapsEachEnd_AndSkipsASynthesizedExpiry()
        {
            Guid expiredRecorded = Guid.NewGuid();
            Guid expiredSynthetic = Guid.NewGuid();
            Guid failed = Guid.NewGuid();
            Guid cancelled = Guid.NewGuid();
            Guid lost = Guid.NewGuid();
            var rows = new List<GameAction>
            {
                Accept(expiredRecorded, 10, deadline: 100), Fail(expiredRecorded, 150, cseq: 7),
                Accept(expiredSynthetic, 10, deadline: 100), Fail(expiredSynthetic, 100, cseq: 0, parsekAuthored: true),
                Accept(failed, 10, deadline: 1000), Fail(failed, 50, cseq: 8),
                Accept(cancelled, 10), Cancel(cancelled, 60, requirementsLost: false),
                Accept(lost, 10), Cancel(lost, 70, requirementsLost: true),
            };

            var got = CommittedMilestoneReach.CollectCommittedContractOutcomesAtOrBefore(rows, 500.0, null, out _)
                .ToDictionary(o => o.ContractId, o => o.Outcome);

            Assert.Equal(4, got.Count);
            Assert.Equal(ContractTerminalOutcome.DeadlineExpired, got[expiredRecorded.ToString()]);
            Assert.False(got.ContainsKey(expiredSynthetic.ToString()));
            Assert.Equal(ContractTerminalOutcome.Failed, got[failed.ToString()]);
            Assert.Equal(ContractTerminalOutcome.Cancelled, got[cancelled.ToString()]);
            Assert.Equal(ContractTerminalOutcome.RequirementsLost, got[lost.ToString()]);
        }

        // ================================================================
        // The planner: which live Active contracts close
        // ================================================================

        [Fact]
        public void Plan_ClosesAnActiveContractTheTimelineAlreadyEnded()
        {
            var plan = KspStatePatcher.PlanCommittedContractOutcomeClosures(
                new List<KspStatePatcher.LiveContractEntry> { Live(Mun, Contract.State.Active, 1200000.0) },
                new List<CommittedContractOutcome> { Outcome(Mun, ContractTerminalOutcome.Completed, 1210645.92) },
                1210646.0);

            Assert.Single(plan.ToRemove);
            Assert.Equal(ContractTerminalOutcome.Completed, plan.OutcomeById[Mun]);
            Assert.Equal(1210645.92, plan.UtById[Mun]);
        }

        // catches: the mirror touching a contract the committed timeline never ended, an
        // Offered or finished entry, or one whose end is still ahead of the clock.
        [Fact]
        public void Plan_LeavesAContractWithNoCommittedEndUntouched()
        {
            Guid offered = Guid.NewGuid();
            Guid finished = Guid.NewGuid();
            var plan = KspStatePatcher.PlanCommittedContractOutcomeClosures(
                new List<KspStatePatcher.LiveContractEntry>
                {
                    Live(Other, Contract.State.Active, 10.0),
                    Live(Mun, Contract.State.Active, 10.0),
                    Live(offered, Contract.State.Offered, 0.0),
                    Live(finished, Contract.State.Completed, 10.0),
                },
                new List<CommittedContractOutcome>
                {
                    Outcome(Mun, ContractTerminalOutcome.Completed, 900.0),
                    Outcome(offered, ContractTerminalOutcome.Completed, 50.0),
                    Outcome(finished, ContractTerminalOutcome.Completed, 50.0),
                },
                500.0);

            Assert.Empty(plan.ToRemove);
            Assert.Equal(1, plan.OutcomeLater);
        }

        // catches: an end of an earlier lifecycle closing a later accept of the same guid
        // (the bound ContractEarlyFailPatch.ShouldAllowFail reads).
        [Fact]
        public void Plan_IgnoresAnEndBeforeTheLiveContractsOwnAccept()
        {
            var plan = KspStatePatcher.PlanCommittedContractOutcomeClosures(
                new List<KspStatePatcher.LiveContractEntry> { Live(Mun, Contract.State.Active, 400.0) },
                new List<CommittedContractOutcome> { Outcome(Mun, ContractTerminalOutcome.Failed, 200.0) },
                500.0);

            Assert.Empty(plan.ToRemove);
            Assert.Equal(1, plan.EarlierLifecycle);
        }

        [Fact]
        public void Plan_WithoutARealClock_ClosesNothing()
        {
            var plan = KspStatePatcher.PlanCommittedContractOutcomeClosures(
                new List<KspStatePatcher.LiveContractEntry> { Live(Mun, Contract.State.Active, 10.0) },
                new List<CommittedContractOutcome> { Outcome(Mun, ContractTerminalOutcome.Completed, 20.0) },
                double.NaN);

            Assert.Empty(plan.ToRemove);
        }

        // ================================================================
        // The list half: the crossing closes the contract silently
        // ================================================================

        // catches: a closure through SetState (stock pays the reward, posts the message and
        // fires onCompleted), or one that drops the contract instead of filing it.
        [Fact]
        public void Close_FilesTheContractIntoTheFinishedList_FiringNothing()
        {
            var mun = new FakeContract(Mun, Contract.State.Active, 1200000.0);
            var other = new FakeContract(Other, Contract.State.Active, 1200000.0);
            int fired = 0;
            mun.OnStateChange.Add(st => fired++);
            var current = new List<Contract> { mun, other };
            var finished = new List<Contract>();

            int closed = KspStatePatcher.CloseCommittedContractOutcomes(current, finished,
                new List<CommittedContractOutcome> { Outcome(Mun, ContractTerminalOutcome.Completed, 1210645.92) },
                1210646.0);

            Assert.Equal(1, closed);
            Assert.Same(other, Assert.Single(current));
            Assert.Same(mun, Assert.Single(finished));
            Assert.Equal(Contract.State.Completed, mun.ContractState);
            Assert.Equal(1210645.92, mun.DateFinished);
            Assert.Equal(0, fired);
            Assert.Contains(logLines, l => l.Contains("[KspStatePatcher]")
                && l.Contains("MirrorCommittedContractOutcomes: filed ended contract " + Mun)
                && l.Contains("as Completed (outcome=Completed") && l.Contains("silently"));
            Assert.Contains(logLines, l => l.Contains("[INFO]")
                && l.Contains("MirrorCommittedContractOutcomes: closed 1 Active contract(s)")
                && l.Contains("archived=1") && l.Contains("no reward, penalty or message"));
        }

        [Fact]
        public void Close_NothingToClose_LeavesTheListsAlone()
        {
            var mun = new FakeContract(Mun, Contract.State.Active, 10.0);
            var current = new List<Contract> { mun };
            var finished = new List<Contract>();

            int closed = KspStatePatcher.CloseCommittedContractOutcomes(current, finished,
                new List<CommittedContractOutcome> { Outcome(Mun, ContractTerminalOutcome.Completed, 900.0) },
                500.0);

            Assert.Equal(0, closed);
            Assert.Single(current);
            Assert.Empty(finished);
            Assert.Equal(Contract.State.Active, mun.ContractState);
            Assert.Contains(logLines, l => l.Contains("no Active contract to close") && l.Contains("outcomeLater=1"));
        }

        // ================================================================
        // Apply wiring, the Re-Fly case and the clock cursor
        // ================================================================

        [Fact]
        public void Apply_HandsTheCountedEndsToTheOutcomeMirror_AndLogsTheCount()
        {
            IReadOnlyList<CommittedContractOutcome> seen = null;
            CommittedMilestoneReach.ContractOutcomeMirrorForTesting = (o, clock) => { seen = o; return o.Count; };

            int changed = CommittedMilestoneReach.Apply(
                new List<GameAction> { Accept(Mun, 1200000.0), Complete(Mun, 1210645.92) }, 1210646.0, "flight-clock");

            Assert.Equal(1, changed);
            Assert.Equal(Mun.ToString(), Assert.Single(seen).ContractId);
            Assert.Contains(logLines, l => l.Contains("[CommittedMilestones]")
                && l.Contains("closed 1 contract(s) the committed timeline already ended without reward or penalty")
                && l.Contains("contractOutcomes=1 contractsClosed=1") && l.Contains("reason=flight-clock"));
        }

        // catches: a Re-Fly attempt that cannot complete the contract its superseded flight
        // completed (Re-Fly is the one rewrite the ledger allows).
        [Fact]
        public void Apply_InAReFlySession_LeavesTheSupersededFlightsContractOpen()
        {
            int calls = 0;
            CommittedMilestoneReach.ContractOutcomeMirrorForTesting = (o, clock) => { calls++; return o.Count; };
            CommittedMilestoneReach.SuppressedRecordingIdsProviderForTesting =
                () => new HashSet<string> { "rec-mun4" };

            CommittedMilestoneReach.Apply(
                new List<GameAction> { Accept(Mun, 1200000.0), Complete(Mun, 1210645.92) }, 1210646.0, "flight-clock");

            Assert.Equal(0, calls);
            Assert.Contains(logLines, l => l.Contains("[CommittedMilestones]")
                && l.Contains("contract outcome") && l.Contains("reFlySuppressedRows=1"));
        }

        [Fact]
        public void Apply_ANonTerminalContractRow_IsNotAnOutcome()
        {
            int calls = 0;
            CommittedMilestoneReach.ContractOutcomeMirrorForTesting = (o, clock) => { calls++; return 0; };

            CommittedMilestoneReach.Apply(new List<GameAction> { Accept(Mun, 10.0) }, 500.0, "flight-clock");

            Assert.Equal(0, calls);
            Assert.False(CommittedMilestoneReach.IsMirroredRow(Accept(Mun, 10.0)));
            Assert.True(CommittedMilestoneReach.IsMirroredRow(Fail(Mun, 10.0, 1)));
            Assert.True(CommittedMilestoneReach.IsMirroredRow(Cancel(Mun, 10.0, false)));
        }

        // The incident: the clock crosses the committed completion at 1x while recording.
        [Fact]
        public void ClockCursor_CrossingTheCommittedCompletion_RunsThePass()
        {
            var rows = new List<GameAction> { Accept(Mun, 1200000.0), Complete(Mun, 1210645.92) };
            var reasons = new List<string>();
            var cursor = new CommittedMilestoneClockCursor("flight",
                after => CommittedMilestoneReach.NextRowUTAfter(rows, after),
                (ut, why) => reasons.Add(why), () => KspStatePatcher.ContractMirrorSeedReadiness.Ready);

            Assert.False(cursor.Advance(1210600.0));   // seeds; the completion is ahead
            Assert.False(cursor.SeedPassPending);
            Assert.False(cursor.Advance(1210640.0));
            Assert.True(cursor.Advance(1210646.0));

            Assert.Equal(new List<string> { "flight-clock" }, reasons);
        }

        // catches: a flight that starts past the committed completion (the load deferred the
        // patch and ran no pass with a clock) keeping the contract Active until a later row.
        [Fact]
        public void ClockCursor_StartingPastACommittedRow_RunsTheSeedPassOnceTheContractsLoad()
        {
            var rows = new List<GameAction> { Complete(Mun, 1210645.92) };
            var reasons = new List<string>();
            bool ready = false;
            var cursor = new CommittedMilestoneClockCursor("flight",
                after => CommittedMilestoneReach.NextRowUTAfter(rows, after),
                (ut, why) => reasons.Add(why),
                () => ready ? KspStatePatcher.ContractMirrorSeedReadiness.Ready
                    : KspStatePatcher.ContractMirrorSeedReadiness.WaitListLoading);

            Assert.False(cursor.Advance(1210700.0));   // past the row, the contract list not loaded
            Assert.True(cursor.SeedPassPending);
            Assert.False(cursor.Advance(1210701.0));
            ready = true;
            Assert.True(cursor.Advance(1210702.0));
            Assert.False(cursor.SeedPassPending);
            Assert.False(cursor.Advance(1210703.0));   // once only

            Assert.Equal(new List<string> { "flight-clock-seed" }, reasons);
            Assert.Single(logLines, l => l.Contains("the seed pass waits for stock's contract list"));
            Assert.Contains(logLines, l => l.Contains("running the seed pass once"));
        }

        [Fact]
        public void ClockCursor_ABackwardClockBeforeTheSeedPass_DropsIt()
        {
            var rows = new List<GameAction> { Complete(Mun, 100.0) };
            var reasons = new List<string>();
            var cursor = new CommittedMilestoneClockCursor("flight",
                after => CommittedMilestoneReach.NextRowUTAfter(rows, after),
                (ut, why) => reasons.Add(why), () => KspStatePatcher.ContractMirrorSeedReadiness.WaitListLoading);

            Assert.False(cursor.Advance(200.0));
            Assert.True(cursor.SeedPassPending);
            Assert.False(cursor.Advance(50.0));        // a load back before the row reseeds
            Assert.False(cursor.SeedPassPending);
            Assert.True(cursor.Advance(101.0));        // and the crossing runs the pass

            Assert.Equal(new List<string> { "flight-clock" }, reasons);
        }

        // CONTRACT-MIRROR-SEED-BEFORE-CONTRACT-SYSTEM: the readiness decision per game mode.
        [Fact]
        public void SeedReadiness_CareerWithNoContractSystemYet_Waits()
        {
            var r = KspStatePatcher.DecideContractMirrorSeedReadiness(Game.Modes.CAREER, false, false);
            Assert.Equal(KspStatePatcher.ContractMirrorSeedReadiness.WaitSystemMissing, r);
            Assert.False(KspStatePatcher.IsSeedReadinessRunnable(r));
            // stock's static loaded flag outlives the previous scene's instance: never trusted alone
            Assert.Equal(KspStatePatcher.ContractMirrorSeedReadiness.WaitSystemMissing,
                KspStatePatcher.DecideContractMirrorSeedReadiness(Game.Modes.CAREER, false, true));
        }

        [Fact]
        public void SeedReadiness_ContractSystemPresent_WaitsForItsListThenRuns()
        {
            var loading = KspStatePatcher.DecideContractMirrorSeedReadiness(Game.Modes.CAREER, true, false);
            var ready = KspStatePatcher.DecideContractMirrorSeedReadiness(Game.Modes.CAREER, true, true);
            Assert.Equal(KspStatePatcher.ContractMirrorSeedReadiness.WaitListLoading, loading);
            Assert.False(KspStatePatcher.IsSeedReadinessRunnable(loading));
            Assert.Equal(KspStatePatcher.ContractMirrorSeedReadiness.Ready, ready);
            Assert.True(KspStatePatcher.IsSeedReadinessRunnable(ready));
            // a save of another mode that carries a contract system still waits for its list
            Assert.Equal(KspStatePatcher.ContractMirrorSeedReadiness.WaitListLoading,
                KspStatePatcher.DecideContractMirrorSeedReadiness(Game.Modes.SANDBOX, true, false));
        }

        [Theory]
        [InlineData(Game.Modes.SANDBOX)]
        [InlineData(Game.Modes.SCIENCE_SANDBOX)]
        public void SeedReadiness_ModeWithoutContracts_RunsAtOnce(Game.Modes mode)
        {
            var r = KspStatePatcher.DecideContractMirrorSeedReadiness(mode, false, false);
            Assert.Equal(KspStatePatcher.ContractMirrorSeedReadiness.NoContractSystem, r);
            Assert.True(KspStatePatcher.IsSeedReadinessRunnable(r));
            Assert.Equal(KspStatePatcher.ContractMirrorSeedReadiness.NoContractSystem,
                KspStatePatcher.DecideContractMirrorSeedReadiness(null, false, false));
        }

        // catches: a career flight whose first frame sees no ContractSystem consuming the seed
        // pass as done, so the contract the committed flight finished stays Active and payable.
        [Fact]
        public void ClockCursor_CareerWithNoContractSystem_KeepsTheSeedPassArmed()
        {
            var rows = new List<GameAction> { Complete(Mun, 100.0) };
            var reasons = new List<string>();
            var readiness = KspStatePatcher.ContractMirrorSeedReadiness.WaitSystemMissing;
            var cursor = new CommittedMilestoneClockCursor("flight",
                after => CommittedMilestoneReach.NextRowUTAfter(rows, after),
                (ut, why) => reasons.Add(why), () => readiness);

            Assert.False(cursor.Advance(200.0));
            Assert.False(cursor.Advance(201.0));
            Assert.True(cursor.SeedPassPending);
            Assert.Empty(reasons);
            Assert.Single(logLines, l => l.Contains("[CommittedMilestones]")
                && l.Contains("the seed pass waits") && l.Contains("readiness=WaitSystemMissing"));

            readiness = KspStatePatcher.ContractMirrorSeedReadiness.WaitListLoading;
            Assert.False(cursor.Advance(202.0));
            Assert.Single(logLines, l => l.Contains("readiness=WaitListLoading"));

            readiness = KspStatePatcher.ContractMirrorSeedReadiness.Ready;
            Assert.True(cursor.Advance(203.0));
            Assert.False(cursor.SeedPassPending);
            Assert.False(cursor.Advance(204.0));
            Assert.Equal(new List<string> { "flight-clock-seed" }, reasons);
            Assert.Single(logLines, l => l.Contains("running the seed pass once (readiness=Ready, waitFrames=3)"));
        }

        [Fact]
        public void ClockCursor_ModeWithoutContracts_RunsTheSeedPassAtOnce()
        {
            var rows = new List<GameAction> { Complete(Mun, 100.0) };
            var reasons = new List<string>();
            var cursor = new CommittedMilestoneClockCursor("flight",
                after => CommittedMilestoneReach.NextRowUTAfter(rows, after),
                (ut, why) => reasons.Add(why),
                () => KspStatePatcher.DecideContractMirrorSeedReadiness(Game.Modes.SANDBOX, false, false));

            Assert.True(cursor.Advance(200.0));
            Assert.False(cursor.SeedPassPending);
            Assert.Equal(new List<string> { "flight-clock-seed" }, reasons);
            Assert.DoesNotContain(logLines, l => l.Contains("the seed pass waits"));
            Assert.Single(logLines, l => l.Contains("running the seed pass once (readiness=NoContractSystem, waitFrames=0)"));
        }

        // The wait is bounded by the scene: each flight scene builds its own cursor (ParsekFlight
        // is a per-scene addon), so a scene that ended still waiting leaves nothing armed and the
        // next scene re-arms from its own first frame.
        [Fact]
        public void ClockCursor_ANewScene_ReArmsTheSeedPassFromItsOwnFirstFrame()
        {
            var rows = new List<GameAction> { Complete(Mun, 100.0) };
            var reasons = new List<string>();
            var first = new CommittedMilestoneClockCursor("flight",
                after => CommittedMilestoneReach.NextRowUTAfter(rows, after),
                (ut, why) => reasons.Add(why), () => KspStatePatcher.ContractMirrorSeedReadiness.WaitSystemMissing);
            Assert.False(first.Advance(200.0));
            Assert.True(first.SeedPassPending);

            var next = new CommittedMilestoneClockCursor("flight",
                after => CommittedMilestoneReach.NextRowUTAfter(rows, after),
                (ut, why) => reasons.Add(why), () => KspStatePatcher.ContractMirrorSeedReadiness.Ready);
            Assert.True(next.Advance(300.0));
            Assert.Equal(new List<string> { "flight-clock-seed" }, reasons);
        }

        [Fact]
        public void ClockCursor_ALongWait_LogsOncePerCadence()
        {
            var rows = new List<GameAction> { Complete(Mun, 100.0) };
            var cursor = new CommittedMilestoneClockCursor("flight",
                after => CommittedMilestoneReach.NextRowUTAfter(rows, after),
                (ut, why) => { }, () => KspStatePatcher.ContractMirrorSeedReadiness.WaitSystemMissing);

            int frames = 2 * CommittedMilestoneClockCursor.SeedWaitLogEveryFrames + 1;
            for (int i = 0; i < frames; i++)
                Assert.False(cursor.Advance(200.0 + i * 0.02));

            Assert.True(cursor.SeedPassPending);
            Assert.Equal(3, logLines.Count(l => l.Contains("the seed pass waits")));
        }
    }

    /// <summary>
    /// CONTRACT-REPAID-IN-FLIGHT-BEFORE-TAKEBACK, the log half: a payment stock made again and
    /// the take-back that reverses it are accounted for, so neither the commit's earnings
    /// reconcile nor the pool patch's drawdown guard reads it as a missing earning channel,
    /// while a genuine mismatch still warns (and the science one still dumps at Error).
    /// </summary>
    [Collection("Sequential")]
    public class TakeBackReconcileLoggingTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public TakeBackReconcileLoggingTests()
        {
            GameStateStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            KspStatePatcher.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            GameStateStore.SuppressLogging = true;
            PostWalkActionReconciler.SetResourceTrackingAvailabilityForTesting(true, true, true);
        }

        public void Dispose()
        {
            PostWalkActionReconciler.SetResourceTrackingAvailabilityForTesting(null, null, null);
            LedgerOrchestrator.ResetForTesting();
            KspStatePatcher.ResetForTesting();
            RecordingStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            GameStateStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static GameStateEvent Changed(GameStateEventType type, double ut, double before, double after,
            string rec) => new GameStateEvent
        {
            ut = ut, eventType = type, valueBefore = before, valueAfter = after, recordingId = rec,
            key = "ContractReward",
        };

        /// <summary>Mun 6's commit: stock paid the contract again (+37950 F, +5 rep, +3 sci) and
        /// the merge's FirstWins zeroed the row and set its take-back.</summary>
        private static List<GameStateEvent> RepaidEvents(string rec) => new List<GameStateEvent>
        {
            Changed(GameStateEventType.FundsChanged, 1210700.0, 200000.0, 237950.0, rec),
            Changed(GameStateEventType.ReputationChanged, 1210700.0, 100.0, 105.0, rec),
            Changed(GameStateEventType.ScienceChanged, 1210700.0, 50.0, 53.0, rec),
        };

        private static GameAction RepaidRow(string rec, bool withTakeBack) => new GameAction
        {
            ActionId = "act-" + rec, Type = GameActionType.ContractComplete, UT = 1210700.0, RecordingId = rec,
            ContractId = "ec1c4d4d-0000-4000-8000-000000000001", FundsReward = 37950f, RepReward = 5f,
            ScienceReward = 3f, Effective = false,
            TakeBackFunds = withTakeBack ? 37950f : 0f,
            TakeBackRep = withTakeBack ? 5f : 0f,
            TakeBackScience = withTakeBack ? 3f : 0f,
            TakeBackWitness = withTakeBack ? "ec1c4d4d@1210645.92" : null,
        };

        [Fact]
        public void AddTakeBackLegs_CountsWhatStockPaidAgain_PreferringTheCurvedRep()
        {
            var deltas = new LedgerOrchestrator.EarningsWindowEmittedDeltas();
            LedgerOrchestrator.AddTakeBackLegs(ref deltas, RepaidRow("rec-a", true),
                new Dictionary<string, double> { { "act-rec-a", 4.5 } });

            Assert.Equal(37950.0, deltas.EmittedFundsDelta, 3);
            Assert.Equal(4.5, deltas.EmittedRepDelta, 3);
            Assert.Equal(3.0, deltas.EmittedSciDelta, 3);
            Assert.Equal(1, deltas.TakeBackRowsFolded);

            var none = new LedgerOrchestrator.EarningsWindowEmittedDeltas();
            LedgerOrchestrator.AddTakeBackLegs(ref none, RepaidRow("rec-b", false), null);
            Assert.Equal(0, none.TakeBackRowsFolded);
            Assert.Equal(0.0, none.EmittedFundsDelta);
        }

        // catches: the take-back's own commit printing the funds / rep / sci WARNs and the
        // science reconcile dump at Error (the incident's misleading lines).
        [Fact]
        public void Reconcile_ARepaymentTakenBack_PrintsNoWarnOrError()
        {
            LedgerOrchestrator.ReconcileEarningsWindow(RepaidEvents("rec-mun6-tb"),
                new List<GameAction> { RepaidRow("rec-mun6-tb", true) }, 1210600.0, 1210800.0, "rec-mun6-tb");

            Assert.DoesNotContain(logLines, l => l.Contains("Earnings reconciliation"));
            Assert.DoesNotContain(logLines, l => l.Contains("[ERROR]"));
            Assert.Contains(logLines, l => l.Contains("ReconcileEarningsWindow:")
                && l.Contains("the take-back of 1 row(s) stock paid again"));
        }

        // catches: the fold hiding a genuine mismatch: with no take-back the same payment is a
        // missing earning channel, and the science one still dumps at Error.
        [Fact]
        public void Reconcile_ARepaymentWithNoTakeBack_StillWarnsAndDumpsAtError()
        {
            LedgerOrchestrator.ReconcileEarningsWindow(RepaidEvents("rec-mun6-none"),
                new List<GameAction> { RepaidRow("rec-mun6-none", false) }, 1210600.0, 1210800.0, "rec-mun6-none");

            Assert.Contains(logLines, l => l.Contains("[WARN]") && l.Contains("Earnings reconciliation (funds)"));
            Assert.Contains(logLines, l => l.Contains("[WARN]") && l.Contains("Earnings reconciliation (rep)"));
            Assert.Contains(logLines, l => l.Contains("Earnings reconciliation (sci)"));
            Assert.Contains(logLines, l => l.Contains("[ERROR]") && l.Contains("Science reconcile dump (commit)"));
        }

        [Fact]
        public void Drawdown_TheTakeBackItself_IsInfo_AnUnexplainedOneStaysWarn()
        {
            Assert.Equal(KspStatePatcher.DrawdownLogKind.None,
                KspStatePatcher.ClassifySuspiciousDrawdownLog(false, -37950, 237950, 37950));
            Assert.Equal(KspStatePatcher.DrawdownLogKind.TakeBack,
                KspStatePatcher.ClassifySuspiciousDrawdownLog(true, -37950, 237950, 37950));
            // The take-back explains only part of the drop: the rest is still suspicious.
            Assert.Equal(KspStatePatcher.DrawdownLogKind.Warn,
                KspStatePatcher.ClassifySuspiciousDrawdownLog(true, -100000, 237950, 37950));
            Assert.Equal(KspStatePatcher.DrawdownLogKind.Warn,
                KspStatePatcher.ClassifySuspiciousDrawdownLog(true, -37950, 237950, 0));
            Assert.Equal(KspStatePatcher.DrawdownLogKind.Warn,
                KspStatePatcher.ClassifySuspiciousDrawdownLog(true, -37950, 237950, double.NaN));
        }

        [Fact]
        public void Drawdown_EmitsOneInfoNamingTheTakeBack_OrTheWarn()
        {
            var m = new StockPoolMeasurement();
            m.TakenBack.Add(new KeyValuePair<string, double>("act-mun6", 37950.0));
            m.TakenBackTotal = 37950.0;

            Assert.Equal(KspStatePatcher.DrawdownLogKind.TakeBack, KspStatePatcher.EmitSuspiciousDrawdownLog(
                "PatchFunds", true, -37950.0, 237950.0, 200000.0, m, true));
            Assert.Contains(logLines, l => l.Contains("[INFO]") && l.Contains("PatchFunds: drawdown delta=-37950.0")
                && l.Contains("is the take-back of 37950.0 stock paid again for 1 row(s)")
                && l.Contains("act-mun6") && l.Contains("not a missing earning channel"));
            Assert.DoesNotContain(logLines, l => l.Contains("suspicious drawdown"));

            Assert.Equal(KspStatePatcher.DrawdownLogKind.Warn, KspStatePatcher.EmitSuspiciousDrawdownLog(
                "PatchScience", true, -400.0, 1500.0, 1100.0, new StockPoolMeasurement(), true));
            Assert.Contains(logLines, l => l.Contains("[WARN]")
                && l.Contains("PatchScience: suspicious drawdown delta=-400.0") && l.Contains("earning channel may be missing"));
        }
    }
}
