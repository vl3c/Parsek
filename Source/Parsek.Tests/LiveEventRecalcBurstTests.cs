using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// MAX-PROGRESSION-RECALC-STORM: many progress nodes completed by one stock call (the debug
    /// menu's Max Progression) file several ledger rows each, and every row asks for a
    /// recalculation one frame later. One walk serves them all, and one walk's log-only
    /// post-walk reconciliation stays near linear in the size of the burst.
    /// </summary>
    [Collection("Sequential")]
    public class LiveEventRecalcBurstTests : IDisposable
    {
        private const double ClickUT = 5000.0;

        private readonly List<string> logLines = new List<string>();
        private int walks;

        public LiveEventRecalcBurstTests()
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
            PostWalkActionReconciler.SetResourceTrackingAvailabilityForTesting(null, null, null);
            LedgerOrchestrator.ResetForTesting();
            KspStatePatcher.ResetForTesting();
            RecordingStore.ResetForTesting();
            RecordingStore.SuppressLogging = false;
            GameStateRecorder.ResetForTesting();
            GameStateStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private void ResetAll()
        {
            GameStateStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            RecordingStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            LedgerTimelineSignal.OnTimelineDataChanged = () => walks++;
            walks = 0;
        }

        // ---- the deferred requests of one frame ----

        // MUTATION NOTE: running every deferred request (no DeferredLiveRecalc.Run) reds this
        // cell with one walk per row.
        [Fact]
        public void MaxProgressionClick_OneWalkServesEveryRow_AndLeavesTheSameCareer()
        {
            List<string> perRequest = RunClick(40, frame: null, out int perRequestWalks, out int queued);
            Assert.Equal(80, queued);
            Assert.Equal(80, perRequestWalks);

            List<string> shared = RunClick(40, frame: () => 7, out int sharedWalks, out queued);
            Assert.Equal(80, queued);
            Assert.Equal(1, sharedWalks);
            Assert.Contains(logLines, l => l.Contains("Deferred live-event recalc skipped: reason=ksc-spending")
                && l.Contains("frame=7"));

            List<string> diff = CareerStateDump.Diff(perRequest, shared);
            Assert.True(diff.Count == 0, "career differs:\n" + string.Join("\n", diff.Take(60)));
            Assert.Contains(shared, l => l.Contains("Body39/Orbit"));
        }

        /// <summary>The race reads the ledger itself, so what one walk serves is still every row to it.</summary>
        [Fact]
        public void MaxProgressionClick_SharesEveryMilestoneOfTheBurst()
        {
            RunClick(40, frame: () => 7, out int sharedWalks, out _);
            Assert.Equal(1, sharedWalks);
            var race = new RaceExportSource(new OwnMirrorIndex(), body => 0.0, () => null, () => false);
            Assert.Equal(Enumerable.Range(0, 40).Select(NodeId).OrderBy(x => x, StringComparer.Ordinal),
                race.Snapshot(null).Shared.Milestones.Select(m => m.MilestoneId).OrderBy(x => x, StringComparer.Ordinal));
        }

        [Fact]
        public void Run_ANewFrame_WalksAgain()
        {
            int frame = 7;
            DeferredLiveRecalc.FrameForTesting = () => frame;
            Assert.True(RunOne(ClickUT));
            Assert.False(RunOne(ClickUT));
            frame = 8;
            Assert.True(RunOne(ClickUT));
            Assert.Equal(2, walks);
        }

        [Fact]
        public void Run_AnotherCutoff_WalksAgain()
        {
            DeferredLiveRecalc.FrameForTesting = () => 7;
            Assert.True(RunOne(ClickUT));
            Assert.True(RunOne(ClickUT + 0.02));
            Assert.Equal(2, walks);
        }

        [Fact]
        public void Run_ALedgerRowFiledAfterTheWalk_WalksAgain()
        {
            DeferredLiveRecalc.FrameForTesting = () => 7;
            Assert.True(RunOne(ClickUT));
            Ledger.AddAction(Row("late"));
            Assert.True(RunOne(ClickUT));
            Assert.False(RunOne(ClickUT));
            Assert.Equal(2, walks);
        }

        [Fact]
        public void Run_ARowTheWalkItselfFiled_WalksOnceMore()
        {
            DeferredLiveRecalc.FrameForTesting = () => 7;
            bool filed = false;
            LedgerTimelineSignal.OnTimelineDataChanged = () =>
            {
                walks++;
                if (filed) return;
                filed = true;
                Ledger.AddAction(Row("adjustment"));
            };
            Assert.True(RunOne(ClickUT));
            Assert.True(RunOne(ClickUT));
            Assert.False(RunOne(ClickUT));
            Assert.Equal(2, walks);
        }

        [Fact]
        public void Run_TheRecordingsChangedAfterTheWalk_WalksAgain()
        {
            DeferredLiveRecalc.FrameForTesting = () => 7;
            Assert.True(RunOne(ClickUT));
            RecordingStore.BumpStateVersion();
            Assert.True(RunOne(ClickUT));
            Assert.Equal(2, walks);
        }

        [Fact]
        public void Run_AnotherWalkInBetween_WalksAgain()
        {
            DeferredLiveRecalc.FrameForTesting = () => 7;
            Assert.True(RunOne(ClickUT));
            LedgerOrchestrator.RecalculateAndPatch();
            Assert.True(RunOne(ClickUT));
            Assert.Equal(3, walks);
        }

        [Fact]
        public void Run_AWalkThatThrew_AnswersNothing()
        {
            DeferredLiveRecalc.FrameForTesting = () => 7;
            Assert.Throws<InvalidOperationException>(() => DeferredLiveRecalc.Run(ClickUT, "test",
                Ledger.StateVersion, RecordingStore.StateVersion, (ut, why) =>
            {
                DeferredLiveRecalc.NoteWalkStarted();
                throw new InvalidOperationException("walk failed");
            }));
            Assert.True(RunOne(ClickUT));
            Assert.Equal(1, walks);
        }

        [Fact]
        public void Run_ARequestAnOpenBatchHolds_AnswersNothing()
        {
            DeferredLiveRecalc.FrameForTesting = () => 7;
            int asked = 0;
            Assert.True(DeferredLiveRecalc.Run(ClickUT, "test", 1, 1, (ut, why) => asked++));
            Assert.True(DeferredLiveRecalc.Run(ClickUT, "test", 1, 1, (ut, why) => asked++));
            Assert.Equal(2, asked);
        }

        // ---- the post-walk reconciliation of one burst ----

        // MUTATION NOTE: asking IsOutsidePostWalkLiveCoverage per pair of rows again (no
        // PassAnswers) reads the events about 47 million times here.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ReconcilePostWalk_ABurstAtOneMoment_ScansTheEventsOncePerRow(bool paid)
        {
            const int count = 392;
            PostWalkActionReconciler.SetResourceTrackingAvailabilityForTesting(true, true, true);
            var rows = new CountingList<GameAction>();
            var events = new CountingList<GameStateEvent>();
            for (int i = 0; i < count; i++)
            {
                string node = NodeId(i);
                rows.Items.Add(new GameAction
                {
                    ActionId = "act_" + i.ToString(CultureInfo.InvariantCulture),
                    UT = ClickUT,
                    Type = GameActionType.MilestoneAchievement,
                    MilestoneId = node,
                    MilestoneFundsAwarded = paid ? 1000f : 0f,
                    Effective = true,
                });
                events.Items.Add(new GameStateEvent
                {
                    ut = ClickUT,
                    eventType = GameStateEventType.MilestoneAchieved,
                    key = node,
                    recordingId = "",
                });
            }
            if (paid)
                events.Items.Add(new GameStateEvent
                {
                    ut = ClickUT,
                    eventType = GameStateEventType.FundsChanged,
                    key = "Progression",
                    valueBefore = 0.0,
                    valueAfter = 1000.0 * count,
                    recordingId = "",
                });

            LedgerOrchestrator.ReconcilePostWalk(events, rows, null);

            Assert.Contains(logLines, l =>
                l.Contains("Post-walk reconcile: actions=392, compared=392, matches=392,")
                && l.Contains("mismatches(funds/rep/sci)=0/0/0"));
            // One anchor scan per row, plus one observed sum per compared leg (at most three).
            Assert.InRange(events.Reads, count, 4L * count * events.Count);
            // The pass, one group per leg, and one lab-credit scan per science comparison.
            Assert.InRange(rows.Reads, count, 2L * count * count);
        }

        // Two rows of one window are still one comparison, and a row an epsilon away with its own
        // moment still sums the same window: sharing the answers does not merge windows.
        [Fact]
        public void ReconcilePostWalk_TwoMomentsInsideOneWindow_StillSumTheirOwnWindows()
        {
            PostWalkActionReconciler.SetResourceTrackingAvailabilityForTesting(true, false, false);
            var rows = new List<GameAction>
            {
                Paid("a", 100.00, 10f), Paid("b", 100.08, 20f), Paid("c", 100.16, 40f),
            };
            var events = new List<GameStateEvent>();
            for (int i = 0; i < rows.Count; i++)
            {
                events.Add(new GameStateEvent { ut = rows[i].UT, recordingId = "",
                    eventType = GameStateEventType.MilestoneAchieved, key = rows[i].MilestoneId });
                events.Add(new GameStateEvent { ut = rows[i].UT, recordingId = "",
                    eventType = GameStateEventType.FundsChanged, key = "Progression",
                    valueBefore = 0.0, valueAfter = rows[i].MilestoneFundsAwarded });
            }

            LedgerOrchestrator.ReconcilePostWalk(events, rows, null);

            // a sums {a,b} and owns it; b's window is {a,b,c}, owned by a; c's is {b,c}, owned by b.
            Assert.Contains(logLines, l => l.Contains("ids=[a, b] across 2 action(s)")
                && l.Contains("expected=30.0"));
            Assert.Contains(logLines, l => l.Contains("Post-walk reconcile: actions=3, compared=1,"));
        }

        private static GameAction Paid(string id, double ut, float funds) => new GameAction
        {
            ActionId = "act_" + id, UT = ut, Type = GameActionType.MilestoneAchievement,
            MilestoneId = id, MilestoneFundsAwarded = funds, Effective = true,
        };

        private static GameAction Row(string id) => new GameAction
        {
            ActionId = "act_" + id, UT = ClickUT, Type = GameActionType.ScienceInitial, InitialScience = 1f,
        };

        private static string NodeId(int i) =>
            "Body" + i.ToString(CultureInfo.InvariantCulture) + "/Orbit";

        private static bool RunOne(double cutoffUT) =>
            LedgerOrchestrator.RunDeferredLiveEventRecalc(cutoffUT, "test");

        /// <summary>Completes <paramref name="nodes"/> progress nodes inside one stock call, then
        /// runs the next frame's queue. Returns the career it leaves.</summary>
        private List<string> RunClick(int nodes, Func<int> frame, out int walksRun, out int queued)
        {
            ResetAll();
            logLines.Clear();
            Ledger.AddAction(new GameAction
            {
                ActionId = "act_seed_funds", Type = GameActionType.FundsInitial, InitialFunds = 25000f,
            });
            Ledger.AddAction(new GameAction
            {
                ActionId = "act_seed_science", Type = GameActionType.ScienceInitial, InitialScience = 3f,
            });
            Ledger.AddAction(new GameAction
            {
                ActionId = "act_seed_rep", Type = GameActionType.ReputationInitial, InitialReputation = 5f,
            });
            LedgerOrchestrator.RecalculateAndPatch();

            var deferred = new List<Action>();
            LedgerOrchestrator.DeferOneFrameForTesting = a => deferred.Add(a);
            DeferredLiveRecalc.FrameForTesting = frame;
            for (int i = 0; i < nodes; i++)
            {
                LedgerOrchestrator.OnKscSpending(new GameStateEvent
                {
                    ut = ClickUT,
                    eventType = GameStateEventType.MilestoneAchieved,
                    key = NodeId(i),
                    detail = GameStateRecorder.BuildMilestoneDetail(0.0, 0f, 0.0),
                });
                LedgerOrchestrator.OnKscSpending(GameStateRecorder.BuildMilestoneKindEvent(
                    ClickUT, NodeId(i), MilestoneNodeDetails.Unmanned));
            }

            queued = deferred.Count;
            walks = 0;
            foreach (Action action in deferred)
                action();
            walksRun = walks;

            var lines = CareerStateDump.Capture();
            lines.AddRange(CareerStateDump.CaptureKerbals());
            // The number of walks is what differs by design.
            return lines.Where(l => !l.Contains("postWalkCount"))
                .Select(l => RandomActionId.Replace(l, "act_#")).ToList();
        }

        private static readonly Regex RandomActionId = new Regex("act_[0-9a-f]{32}", RegexOptions.Compiled);

        private sealed class CountingList<T> : IReadOnlyList<T>
        {
            internal readonly List<T> Items = new List<T>();
            internal long Reads;
            public T this[int index] { get { Reads++; return Items[index]; } }
            public int Count => Items.Count;
            public IEnumerator<T> GetEnumerator() => Items.GetEnumerator();
            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }
    }
}
