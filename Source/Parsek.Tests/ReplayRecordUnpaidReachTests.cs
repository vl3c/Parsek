using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// REPLAY-RECORD-UNPAID-REACH-LOST (lane RFF-1 on the operator's career): a world record
    /// reached only in its unpaid first band (<c>RecordsDepth { reached = 1059.0 record = 0.987 }</c>,
    /// a dive under 1 m) wrote no ledger row, so a rewind and a fast-forward past that dive lost
    /// the record. Owner ruling 2026-12-01 ("1. record"): the first unpaid reach is saved as one
    /// zero-money <see cref="GameActionType.MilestoneRecordReached"/> row of its flight (value and
    /// date) and the replay restores the node reached with that value and date, never into a
    /// paid band and never moving money.
    /// </summary>
    [Collection("Sequential")]
    public class ReplayRecordUnpaidReachTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        private static readonly FieldInfo ReachedField =
            typeof(ProgressNode).GetField("reached", BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo CompleteField =
            typeof(ProgressNode).GetField("complete", BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo AchieveDateField =
            typeof(ProgressNode).GetField("AchieveDate", BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly PropertyInfo MannedProp =
            typeof(ProgressNode).GetProperty("IsCompleteManned", BindingFlags.Public | BindingFlags.Instance);
        private static readonly PropertyInfo UnmannedProp =
            typeof(ProgressNode).GetProperty("IsCompleteUnmanned", BindingFlags.Public | BindingFlags.Instance);

        private const string Depth = "RecordsDepth";
        private const double DiveUT = 1059.0;
        private const double DiveRecord = 0.987;

        public ReplayRecordUnpaidReachTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            GameStateRecorder.ResetForTesting();
            RecordingStore.SuppressLogging = true;
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            GameStateStore.SuppressLogging = true;
            GameStateStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            RecordingStore.ResetForTesting();
            CommittedMilestoneReach.ResetForTesting();
            MilestoneNodeDetails.ResetForTesting();
            CameraDroneIdentity.ResetForTesting();
            FarWatchAwardScope.Clear();
        }

        public void Dispose()
        {
            RecordingStore.ClearCommittedTreeRestoreAttempt("test-teardown");
            FarWatchAwardScope.Clear();
            CameraDroneIdentity.ResetForTesting();
            MilestoneNodeDetails.ResetForTesting();
            CommittedMilestoneReach.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            RecordingStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            KspStatePatcher.ResetForTesting();
            RecordingStore.SuppressLogging = false;
            GameStateStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ================================================================
        // Helpers
        // ================================================================

        private static void SetPrivate(object node, string name, object value)
        {
            FieldInfo f = node.GetType().GetField(name,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.NotNull(f);
            f.SetValue(node, value);
        }

        private static object GetPrivate(object node, string name)
        {
            return node.GetType().GetField(name,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).GetValue(node);
        }

        private static double Date(ProgressNode node) => (double)AchieveDateField.GetValue(node);

        private static double FirstThreshold(ProgressNode node)
        {
            Assert.True(KspStatePatcher.TryGetFirstRecordThreshold(node, out double t));
            return t;
        }

        /// <summary>A depth node as stock holds it mid-dive in the unpaid first band.</summary>
        private static KSPAchievements.RecordsDepth DivingNode(double record)
        {
            var node = new KSPAchievements.RecordsDepth();
            node.record = record;
            SetPrivate(node, "rewardInterval", 1);
            SetPrivate(node, "rewardThreshold", FirstThreshold(node));
            ReachedField.SetValue(node, true);
            return node;
        }

        private static GameAction ReachRow(double value, double ut, string recordingId)
        {
            return new GameAction
            {
                ActionId = "act-reach-" + recordingId + "-" + ut.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
                Type = GameActionType.MilestoneRecordReached,
                UT = ut,
                RecordingId = recordingId,
                MilestoneId = Depth,
                MilestoneRecordReach = value
            };
        }

        private static GameAction PaidRow(double ut)
        {
            return new GameAction
            {
                ActionId = "act-depth-paid",
                Type = GameActionType.MilestoneAchievement,
                UT = ut,
                RecordingId = "rec-deep",
                MilestoneId = Depth,
                MilestoneFundsAwarded = 2000f,
                MilestoneRecordThresholds = 1
            };
        }

        private static MilestonesModule Walk(params GameAction[] rows)
        {
            var module = new MilestonesModule();
            module.SetPreLedgerProgressSeed(PreLedgerProgressSeed.CreateCaptured(null, null));
            module.Reset();
            foreach (GameAction row in rows)
                module.ProcessAction(row);
            return module;
        }

        private static ProgressTree TreeOf(ProgressNode node)
        {
            var tree = new ProgressTree();
            tree.AddNode(node);
            return tree;
        }

        private static void Patch(ProgressTree tree, MilestonesModule module, bool authoritative)
        {
            int credited = 0, unreached = 0, skipped = 0, seedKept = 0, seedBands = 0;
            KspStatePatcher.PatchProgressNodeTree(tree, module, ReachedField, CompleteField,
                MannedProp, UnmannedProp, "", authoritative,
                ref credited, ref unreached, ref skipped, ref seedKept, ref seedBands);
        }

        private static void FlyKsc()
        {
            GameStateRecorder.TagResolverForTesting = () => "";
            GameStateRecorder.HasLiveRecorderProviderForTesting = () => false;
        }

        private static void FlyRecording(string recordingId)
        {
            GameStateRecorder.TagResolverForTesting = () => recordingId;
            GameStateRecorder.HasLiveRecorderProviderForTesting = () => true;
        }

        private static List<GameStateEvent> ReachEvents()
        {
            return GameStateStore.Events.Where(e => e.eventType == GameStateEventType.MilestoneRecordReached).ToList();
        }

        // ================================================================
        // Capture
        // ================================================================

        [Theory]
        // isRecord, replaying, complete, interval, record, threshold, expected
        [InlineData(true, false, false, 1, 0.987, 10.0, (int)GameStateRecorder.RecordReachDecision.Capture)]
        [InlineData(false, false, false, 1, 0.987, 10.0, (int)GameStateRecorder.RecordReachDecision.NotRecordNode)]
        [InlineData(true, true, false, 1, 0.987, 10.0, (int)GameStateRecorder.RecordReachDecision.Replaying)]
        [InlineData(true, false, true, 1, 0.987, 10.0, (int)GameStateRecorder.RecordReachDecision.Complete)]
        [InlineData(true, false, false, 2, 12.0, 30.0, (int)GameStateRecorder.RecordReachDecision.ThresholdPaid)]
        [InlineData(true, false, false, 0, 0.987, 10.0, (int)GameStateRecorder.RecordReachDecision.ThresholdPaid)]
        [InlineData(true, false, false, 1, 0.0, 10.0, (int)GameStateRecorder.RecordReachDecision.NoValue)]
        [InlineData(true, false, false, 1, 0.987, double.NaN, (int)GameStateRecorder.RecordReachDecision.NoThreshold)]
        [InlineData(true, false, false, 1, 10.0, 10.0, (int)GameStateRecorder.RecordReachDecision.CrossingFrame)]
        [InlineData(true, false, false, 1, 10.4, 10.0, (int)GameStateRecorder.RecordReachDecision.CrossingFrame)]
        public void DecideRecordReach_TruthTable(bool isRecord, bool replaying, bool complete, int interval,
            double record, double threshold, int expected)
        {
            Assert.Equal((GameStateRecorder.RecordReachDecision)expected, GameStateRecorder.DecideRecordReach(isRecord,
                replaying, complete, interval, record, threshold));
        }

        [Fact]
        public void UnpaidDive_InFlight_IsStagedOnTheLiveRecordingNotWrittenToTheLedger()
        {
            LedgerOrchestrator.Initialize();
            FlyRecording("rec-dive");

            Assert.True(GameStateRecorder.CaptureRecordReach(DivingNode(DiveRecord), DiveUT));

            GameStateEvent evt = Assert.Single(ReachEvents());
            Assert.Equal(29, (int)evt.eventType);
            Assert.Equal(Depth, evt.key);
            Assert.Equal("record=0.987", evt.detail);
            Assert.Equal("rec-dive", evt.recordingId);
            Assert.Equal(DiveUT, evt.ut);
            Assert.DoesNotContain(Ledger.Actions, a => a.Type == GameActionType.MilestoneRecordReached);
            Assert.Contains(logLines, l => l.Contains("[GameStateRecorder]")
                && l.Contains("Game state: MilestoneRecordReached 'RecordsDepth' record=0.987"));
        }

        [Fact]
        public void Capture_Guards_PaidReplayCompleteAndCrossingFrame()
        {
            FlyRecording("rec-dive");

            // Stock already paid the first threshold of this node: not an unpaid reach.
            var paid = DivingNode(DiveRecord);
            SetPrivate(paid, "rewardInterval", 2);
            Assert.False(GameStateRecorder.CaptureRecordReach(paid, DiveUT));
            Assert.Contains(logLines, l => l.Contains("MilestoneRecordReached skipped: the record node has paid a threshold"));

            // The frame that reaches the first threshold is the award's.
            var crossing = DivingNode(DiveRecord);
            crossing.record = FirstThreshold(crossing) + 0.2;
            Assert.False(GameStateRecorder.CaptureRecordReach(crossing, DiveUT));
            Assert.Contains(logLines, l => l.Contains("CrossingFrame"));

            var complete = DivingNode(DiveRecord);
            CompleteField.SetValue(complete, true);
            Assert.False(GameStateRecorder.CaptureRecordReach(complete, DiveUT));

            GameStateRecorder.IsReplayingActions = true;
            try
            {
                Assert.False(GameStateRecorder.CaptureRecordReach(DivingNode(DiveRecord), DiveUT));
                Assert.False(GameStateRecorder.RegisterRecordReach(Depth, DiveRecord, DiveUT));
            }
            finally
            {
                GameStateRecorder.IsReplayingActions = false;
            }
            Assert.Contains(logLines, l => l.Contains("MilestoneRecordReached suppressed during action replay"));

            // A one-shot node and a non-record id write nothing.
            Assert.False(GameStateRecorder.CaptureRecordReach(new ProgressNode("FirstLaunch", false), DiveUT));
            Assert.False(GameStateRecorder.RegisterRecordReach("FirstLaunch", DiveRecord, DiveUT));
            Assert.Empty(ReachEvents());
        }

        [Fact]
        public void Capture_ACameraDronesRecord_IsRefused_AndTheHandlersAreSubscribed()
        {
            // FarWatchAwardScope reads Unity's frame count and the active vessel, which the
            // headless host cannot, so the wiring is pinned by its source: the capture asks the
            // far-watch belt before it records, and both stock events reach it.
            string dir = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "GameActions");
            string src = SourceScanText.StripCSharpComments(SourceScanText.ReadSourceText(System.IO.Path.Combine(dir, "GameStateRecorder.RecordReach.cs")));
            int start = src.IndexOf("internal static bool CaptureRecordReach(ProgressNode node, double ut)", StringComparison.Ordinal);
            Assert.True(start >= 0, "CaptureRecordReach not found");
            int end = src.IndexOf("\n        }\n", start, StringComparison.Ordinal);
            string body = src.Substring(start, end - start);
            int refuse = body.IndexOf("FarWatchAwardScope.ShouldRefuseAward(node, \"MilestoneRecordReached\", milestoneId)", StringComparison.Ordinal);
            int register = body.IndexOf("RegisterRecordReach(milestoneId, record, ut)", StringComparison.Ordinal);
            Assert.True(refuse >= 0 && register > refuse, "the far-watch refusal must run before the reach is recorded");

            string recorder = SourceScanText.StripCSharpComments(SourceScanText.ReadSourceText(System.IO.Path.Combine(dir, "GameStateRecorder.cs")));
            Assert.Contains("GameEvents.OnProgressReached.Add(OnProgressReachedForRecord);", recorder);
            Assert.Contains("GameEvents.OnProgressAchieved.Add(OnProgressAchievedForRecord);", recorder);
            Assert.Contains("GameEvents.OnProgressReached.Remove(OnProgressReachedForRecord);", recorder);
            Assert.Contains("GameEvents.OnProgressAchieved.Remove(OnProgressAchievedForRecord);", recorder);
        }

        [Fact]
        public void LaterImprovements_RaiseTheOneSeedInPlace_PerScope()
        {
            FlyRecording("rec-dive");
            Assert.True(GameStateRecorder.RegisterRecordReach(Depth, 0.3, 1050.0));
            Assert.True(GameStateRecorder.RegisterRecordReach(Depth, 0.6, 1052.5));
            Assert.True(GameStateRecorder.RegisterRecordReach(Depth, DiveRecord, DiveUT));
            // Never lowered, never moved back.
            Assert.False(GameStateRecorder.RegisterRecordReach(Depth, 0.5, 1070.0));

            GameStateEvent seed = Assert.Single(ReachEvents());
            Assert.Equal("record=0.987", seed.detail);
            Assert.Equal(DiveUT, seed.ut);
            Assert.Equal(1, logLines.Count(l => l.Contains("Game state: MilestoneRecordReached")));
            Assert.Contains(logLines, l => l.Contains("raised in place") && l.Contains("(no new event, no new row, no recalc)"));
            Assert.Contains(logLines, l => l.Contains("is not above the seed's 0.987 - kept"));

            // Another recording is another scope; a store rebuilt under the cache still finds it.
            FlyRecording("rec-second");
            Assert.True(GameStateRecorder.RegisterRecordReach(Depth, 0.2, 2000.0));
            Assert.Equal(2, ReachEvents().Count);
            Assert.True(GameStateRecorder.RegisterRecordReach(Depth, 0.4, 2001.0));
            Assert.Equal(2, ReachEvents().Count);
            Assert.Equal("record=0.4", ReachEvents().Single(e => e.recordingId == "rec-second").detail);
        }

        [Fact]
        public void PreRecordingDive_WritesOneLedgerRowAtOnce_AndRaisesItInPlace()
        {
            LedgerOrchestrator.Initialize();
            FlyKsc();

            GameStateRecorder.RegisterRecordReach(Depth, 0.3, 1050.0);
            GameAction row = Assert.Single(Ledger.Actions, a => a.Type == GameActionType.MilestoneRecordReached);
            Assert.Equal(0.3, row.MilestoneRecordReach);
            Assert.Equal(1050.0, row.UT);

            GameStateRecorder.RegisterRecordReach(Depth, DiveRecord, DiveUT);

            GameAction after = Assert.Single(Ledger.Actions, a => a.Type == GameActionType.MilestoneRecordReached);
            Assert.Same(row, after);
            Assert.Equal(DiveRecord, after.MilestoneRecordReach);
            Assert.Equal(DiveUT, after.UT);
            Assert.Contains(logLines, l => l.Contains("raised in place") && l.Contains("ledgerRow=updated"));
            Assert.Equal(0f, after.FundsAwarded);
        }

        [Fact]
        public void RestoreAttempt_HistoryAtOrBeforeTheCutoff_IsNeverTheSeed()
        {
            const string tail = "rec-tail";
            var rec = new Recording
            {
                RecordingId = tail, TreeId = "tree-x", VesselName = "Diver",
                ExplicitStartUT = 1000.0, ExplicitEndUT = 1100.0,
            };
            var tree = new RecordingTree { Id = "tree-x", TreeName = "Diver" };
            tree.AddOrReplaceRecording(rec);
            var history = GameStateRecorder.BuildRecordReachEvent(1059.0, Depth, 0.9);
            history.recordingId = tail;
            GameStateStore.AddEvent(ref history);
            CommittedTreeRestoreAttempt.ArmCommittedTreeRestoreAttempt(tree, "test-arm");
            FlyRecording(tail);

            GameStateRecorder.RegisterRecordReach(Depth, 0.95, 1150.0);

            List<GameStateEvent> events = ReachEvents();
            Assert.Equal(2, events.Count);
            Assert.Equal("record=0.9", events.Single(e => e.ut == 1059.0).detail);
            Assert.Equal("record=0.95", events.Single(e => e.ut == 1150.0).detail);
        }

        // Review of PR #2973: a cutoff ahead of the clock (a non-resumed recording of the armed
        // tree, its committed end still ahead) must not turn every improvement frame into a
        // new event: the commit reads only events after the cutoff, so none is recorded.
        [Fact]
        public void RestoreAttempt_ACutoffAheadOfTheClock_RecordsNothing_NotOneEventPerFrame()
        {
            const string tail = "rec-tail";
            var rec = new Recording
            {
                RecordingId = tail, TreeId = "tree-x", VesselName = "Diver",
                ExplicitStartUT = 1000.0, ExplicitEndUT = 1100.0,
            };
            var tree = new RecordingTree { Id = "tree-x", TreeName = "Diver" };
            tree.AddOrReplaceRecording(rec);
            CommittedTreeRestoreAttempt.ArmCommittedTreeRestoreAttempt(tree, "test-arm");
            FlyRecording(tail);
            logLines.Clear();

            Assert.False(GameStateRecorder.RegisterRecordReach(Depth, 0.5, 1060.0));
            Assert.False(GameStateRecorder.RegisterRecordReach(Depth, 0.6, 1061.0));
            Assert.False(GameStateRecorder.RegisterRecordReach(Depth, 0.7, 1062.0));

            Assert.Empty(ReachEvents());
            Assert.DoesNotContain(logLines, l => l.Contains("Game state: MilestoneRecordReached"));
            Assert.Contains(logLines, l => l.Contains("is at or before the restore attempt's cutoff 1100 - not recorded"));

            // Past the cutoff the scope records one seed and raises it in place.
            Assert.True(GameStateRecorder.RegisterRecordReach(Depth, 0.8, 1150.0));
            Assert.True(GameStateRecorder.RegisterRecordReach(Depth, 0.9, 1151.0));
            GameStateEvent seed = Assert.Single(ReachEvents());
            Assert.Equal("record=0.9", seed.detail);
        }

        // Review of PR #2973: a direct row the held window dated at the held-through UT is still
        // the scope's row (matched by its capture moment) and keeps that dating when raised.
        [Fact]
        public void PreRecordingDive_InsideTheHeldWindow_RaisesItsHeldDatedRow()
        {
            LedgerOrchestrator.Initialize();
            LedgerHeldWindow.SetForTesting(2000.0);
            try
            {
                FlyKsc();
                GameStateRecorder.RegisterRecordReach(Depth, 0.3, 1050.0);
                GameAction row = Assert.Single(Ledger.Actions, a => a.Type == GameActionType.MilestoneRecordReached);
                Assert.Equal(2000.0, row.UT);
                Assert.Equal(1050.0, row.CapturedUT);

                GameStateRecorder.RegisterRecordReach(Depth, DiveRecord, DiveUT);

                GameAction after = Assert.Single(Ledger.Actions, a => a.Type == GameActionType.MilestoneRecordReached);
                Assert.Same(row, after);
                Assert.Equal(DiveRecord, after.MilestoneRecordReach);
                Assert.Equal(DiveUT, after.CapturedUT);
                Assert.Equal(2000.0, after.UT);
                Assert.Contains(logLines, l => l.Contains("raised in place") && l.Contains("ledgerRow=updated"));
            }
            finally
            {
                LedgerHeldWindow.ResetForTesting();
            }
        }

        [Fact]
        public void StagedReach_ConvertsAtTheCommit_AndADiscardLeavesNothing()
        {
            FlyRecording("rec-dive");
            GameStateRecorder.RegisterRecordReach(Depth, DiveRecord, DiveUT);

            List<GameAction> committed = GameStateEventConverter.ConvertEvents(
                GameStateStore.Events, "rec-dive", 0.0, 1e9);
            GameAction row = Assert.Single(committed, a => a.Type == GameActionType.MilestoneRecordReached);
            Assert.Equal(44, (int)row.Type);
            Assert.Equal(Depth, row.MilestoneId);
            Assert.Equal(DiveRecord, row.MilestoneRecordReach);
            Assert.Equal(DiveUT, row.UT);
            Assert.Equal("rec-dive", row.RecordingId);

            GameStateStore.PurgeEventsForRecordings(new[] { "rec-dive" }, "test discard");
            Assert.Empty(ReachEvents());
            Assert.DoesNotContain(GameStateEventConverter.ConvertEvents(GameStateStore.Events, "rec-dive", 0.0, 1e9),
                a => a.Type == GameActionType.MilestoneRecordReached);
        }

        [Fact]
        public void Converter_RefusesANonRecordIdAndABadValue()
        {
            Assert.Null(GameStateEventConverter.ConvertEvent(
                GameStateRecorder.BuildRecordReachEvent(1.0, "FirstLaunch", 0.5), null));
            var bad = GameStateRecorder.BuildRecordReachEvent(1.0, Depth, 0.5);
            bad.detail = "record=abc";
            Assert.Null(GameStateEventConverter.ConvertEvent(bad, null));
            bad.detail = "record=0";
            Assert.Null(GameStateEventConverter.ConvertEvent(bad, null));
            Assert.Contains(logLines, l => l.Contains("is not an unpaid world record - skipping"));
        }

        // ================================================================
        // Replay: the walk and the patch
        // ================================================================

        [Fact]
        public void Walk_KeepsTheHighestReachAndItsRowsUT()
        {
            MilestonesModule module = Walk(ReachRow(0.5, 900.0, "rec-a"), ReachRow(DiveRecord, DiveUT, "rec-b"),
                ReachRow(DiveRecord, 1200.0, "rec-c"), ReachRow(0.7, 1300.0, "rec-d"));
            Assert.True(module.TryGetRecordReach(Depth, out MilestonesModule.RecordReach reach));
            Assert.Equal(DiveRecord, reach.Value);
            Assert.Equal(DiveUT, reach.UT);
            Assert.False(module.TryGetRecordReach("RecordsSpeed", out _));
            // A reach row is no milestone credit and moves no money.
            Assert.Equal(0, module.GetEffectiveMilestoneCount(Depth));
            Assert.False(module.IsMilestoneCredited(Depth));
        }

        [Fact]
        public void RewindAndJumpPastTheDive_RestoresTheUnpaidRecordWithItsDate()
        {
            // The rewind save's node: never reached. The jump walks the dive's reach row.
            var node = new KSPAchievements.RecordsDepth();
            Patch(TreeOf(node), Walk(ReachRow(DiveRecord, DiveUT, "rec-dive")), authoritative: true);

            Assert.True(node.IsReached);
            Assert.False(node.IsComplete);
            Assert.Equal(DiveRecord, node.record, 6);
            Assert.Equal(DiveUT, Date(node));
            Assert.Equal(1, (int)GetPrivate(node, "rewardInterval"));
            Assert.Equal(FirstThreshold(node), (double)GetPrivate(node, "rewardThreshold"), 6);
            Assert.Contains(logLines, l => l.Contains("[KspStatePatcher]")
                && l.Contains("synced repeatable record 'RecordsDepth'") && l.Contains("unpaidReach=0.987"));
            Assert.Contains(logLines, l => l.Contains("set date of unpaid record 'RecordsDepth' ut=1059"));
        }

        [Fact]
        public void RewindShortOfTheDive_LeavesTheRecordUnreached()
        {
            var node = new KSPAchievements.RecordsDepth();
            Patch(TreeOf(node), Walk(), authoritative: true);
            Assert.False(node.IsReached);
            Assert.Equal(0.0, node.record);
        }

        [Fact]
        public void APaidThreshold_IgnoresTheReach()
        {
            var node = new KSPAchievements.RecordsDepth();
            Assert.True(KspStatePatcher.TryComputeRepeatableRecordState(node, 1, out var oneBand));

            Patch(TreeOf(node), Walk(ReachRow(DiveRecord, DiveUT, "rec-dive"), PaidRow(2000.0)), authoritative: true);

            Assert.True(node.IsReached);
            Assert.Equal(oneBand.Record, node.record, 6);
            Assert.Equal(2000.0, Date(node));
            Assert.DoesNotContain(logLines, l => l.Contains("unpaidReach="));
        }

        [Fact]
        public void AReachAtOrPastTheFirstThreshold_IsRefused_NeverReachingIntoAPaidBand()
        {
            var node = new KSPAchievements.RecordsDepth();
            double first = FirstThreshold(node);

            Patch(TreeOf(node), Walk(ReachRow(first + 1.0, DiveUT, "rec-bad")), authoritative: true);

            Assert.False(node.IsReached);
            Assert.Equal(0.0, node.record);
            Assert.Contains(logLines, l => l.Contains("unpaid reach of record 'RecordsDepth' refused"));

            Assert.True(double.IsNaN(KspStatePatcher.ClampUnpaidReach(0, first, first)));
            Assert.True(double.IsNaN(KspStatePatcher.ClampUnpaidReach(1, 0.5, first)));
            Assert.True(double.IsNaN(KspStatePatcher.ClampUnpaidReach(0, 0.0, first)));
            Assert.Equal(0.5, KspStatePatcher.ClampUnpaidReach(0, 0.5, first));
        }

        [Fact]
        public void SameBranchPatch_RaisesALowerLiveRecord_AndKeepsAHigherOne()
        {
            var lower = DivingNode(0.5);
            AchieveDateField.SetValue(lower, 500.0);
            Patch(TreeOf(lower), Walk(ReachRow(DiveRecord, DiveUT, "rec-dive")), authoritative: false);
            Assert.Equal(DiveRecord, lower.record, 6);
            Assert.Equal(DiveUT, Date(lower));

            var higher = DivingNode(1.5);
            AchieveDateField.SetValue(higher, 3000.0);
            Patch(TreeOf(higher), Walk(ReachRow(DiveRecord, DiveUT, "rec-dive")), authoritative: false);
            Assert.Equal(1.5, higher.record, 6);
            Assert.Equal(3000.0, Date(higher));
        }

        // ================================================================
        // The add-only pass the flight clock runs
        // ================================================================

        [Fact]
        public void CommittedReach_ClockPassesTheRow_SetsTheNodeReachedWithoutReward()
        {
            var node = new KSPAchievements.RecordsDepth();
            CommittedMilestoneReach.ProgressTreeProviderForTesting = () => TreeOf(node);
            CommittedMilestoneReach.SeedRecordCountsProviderForTesting = () => new Dictionary<string, int>();
            CommittedMilestoneReach.SuppressedRecordingIdsProviderForTesting = () => new HashSet<string>();
            var rows = new List<GameAction> { ReachRow(DiveRecord, DiveUT, "rec-dive") };

            Assert.Equal(0, CommittedMilestoneReach.Apply(rows, 1000.0, "test-short"));
            Assert.False(node.IsReached);

            Assert.Equal(1, CommittedMilestoneReach.Apply(rows, 2000.0, "test-past"));
            Assert.True(node.IsReached);
            Assert.False(node.IsComplete);
            Assert.Equal(DiveRecord, node.record, 6);
            Assert.Equal(DiveUT, Date(node));
            Assert.Contains(logLines, l => l.Contains("[CommittedMilestones]")
                && l.Contains("unpaidRecordReaches=[RecordsDepth:0->0.987]"));

            // A second pass finds it already there: add-only, nothing moves.
            Assert.Equal(0, CommittedMilestoneReach.Apply(rows, 2100.0, "test-again"));
            Assert.Contains(logLines, l => l.Contains("recordReachesAtOrAbove=1"));
        }

        [Fact]
        public void CommittedReach_NeverLowers_NeverTouchesAPaidBand_AndSkipsASuppressedFlight()
        {
            CommittedMilestoneReach.SeedRecordCountsProviderForTesting = () => new Dictionary<string, int>();
            var rows = new List<GameAction> { ReachRow(DiveRecord, DiveUT, "rec-dive") };

            // A live record above the committed reach stays.
            var higher = DivingNode(1.4);
            AchieveDateField.SetValue(higher, 3000.0);
            CommittedMilestoneReach.ProgressTreeProviderForTesting = () => TreeOf(higher);
            CommittedMilestoneReach.SuppressedRecordingIdsProviderForTesting = () => new HashSet<string>();
            CommittedMilestoneReach.Apply(rows, 4000.0, "test-higher");
            Assert.Equal(1.4, higher.record, 6);
            Assert.Equal(3000.0, Date(higher));

            // A live paid band is the rows' own: untouched.
            var paid = new KSPAchievements.RecordsDepth();
            Assert.True(KspStatePatcher.TryComputeRepeatableRecordState(paid, 1, out var oneBand));
            paid.record = oneBand.Record + 0.5;
            ReachedField.SetValue(paid, true);
            SetPrivate(paid, "rewardInterval", oneBand.RewardInterval);
            SetPrivate(paid, "rewardThreshold", oneBand.RewardThreshold);
            CommittedMilestoneReach.ProgressTreeProviderForTesting = () => TreeOf(paid);
            CommittedMilestoneReach.Apply(rows, 4000.0, "test-paid");
            Assert.Equal(oneBand.Record + 0.5, paid.record, 6);
            Assert.Contains(logLines, l => l.Contains("recordReachesSkipped=1"));

            // A committed threshold at the clock: the band raise owns the node.
            var unreached = new KSPAchievements.RecordsDepth();
            CommittedMilestoneReach.ProgressTreeProviderForTesting = () => TreeOf(unreached);
            CommittedMilestoneReach.Apply(new List<GameAction> { ReachRow(DiveRecord, DiveUT, "rec-dive"), PaidRow(1500.0) },
                4000.0, "test-threshold");
            Assert.Equal(oneBand.Record, unreached.record, 6);

            // A live Re-Fly session's suppressed flight adds nothing.
            var fresh = new KSPAchievements.RecordsDepth();
            CommittedMilestoneReach.ProgressTreeProviderForTesting = () => TreeOf(fresh);
            CommittedMilestoneReach.SuppressedRecordingIdsProviderForTesting = () => new HashSet<string> { "rec-dive" };
            CommittedMilestoneReach.Apply(rows, 4000.0, "test-refly");
            Assert.False(fresh.IsReached);
        }

        [Fact]
        public void TheFlightClockCursor_FiresAtAReachRow()
        {
            var rows = new List<GameAction> { ReachRow(DiveRecord, DiveUT, "rec-dive") };
            Assert.Equal(DiveUT, CommittedMilestoneReach.NextRowUTAfter(rows, 1000.0));
            Assert.True(double.IsPositiveInfinity(CommittedMilestoneReach.NextRowUTAfter(rows, DiveUT)));
            Assert.True(CommittedMilestoneReach.IsRecordReachRow(rows[0]));
            Assert.False(CommittedMilestoneReach.IsRecordReachRow(ReachRow(double.NaN, DiveUT, "rec-dive")));
        }

        // ================================================================
        // Ledger identity: supersede, money, codec, display
        // ================================================================

        [Fact]
        public void ReachRow_IsRetiredByASupersede_NeverBlocks_AndMovesNoMoney()
        {
            GameAction row = ReachRow(DiveRecord, DiveUT, "rec-dive");
            Assert.True(TombstoneEligibility.IsSupersedeTombstoneEligible(row));
            Assert.False(SupersedeCommit.IsWorldStateChangingRecordingAction(row, new List<GameAction>()));
            Assert.False(LedgerOrchestrator.IsResourceImpactingAction(GameActionType.MilestoneRecordReached));
            Assert.False(RecalculationEngine.IsEarningType(GameActionType.MilestoneRecordReached));
            Assert.False(RecalculationEngine.IsSpendingType(GameActionType.MilestoneRecordReached));
        }

        [Fact]
        public void ReachRow_RoundTrips_AnOlderRowReadsNoValue_AndShowsNoTimelineEntry()
        {
            GameAction row = ReachRow(DiveRecord, DiveUT, "rec-dive");
            var parent = new ConfigNode("LEDGER");
            row.SerializeInto(parent);
            ConfigNode written = parent.GetNode("GAME_ACTION");
            Assert.Equal("0.987", written.GetValue(GameAction.MilestoneRecordReachKey));
            GameAction back = GameAction.DeserializeFrom(written);
            Assert.Equal(GameActionType.MilestoneRecordReached, back.Type);
            Assert.Equal(Depth, back.MilestoneId);
            Assert.Equal(DiveRecord, back.MilestoneRecordReach);
            Assert.Equal("rec-dive", back.RecordingId);

            written.RemoveValue(GameAction.MilestoneRecordReachKey);
            Assert.True(double.IsNaN(GameAction.DeserializeFrom(written).MilestoneRecordReach));

            Assert.Equal("Record reached: RecordsDepth 0.987", GameActionDisplay.GetDescription(row, null));
            Assert.Equal("Record reached: RecordsDepth 0.987", GameStateEventDisplay.GetDisplayDescription(
                GameStateRecorder.BuildRecordReachEvent(DiveUT, Depth, DiveRecord)));
            TimelineEntryDisplay.MapGameActionType(GameActionType.MilestoneRecordReached);
            Assert.DoesNotContain(logLines, l => l.Contains("Unknown GameActionType"));
            Assert.NotEqual(
                LedgerOrchestrator.GetActionKey(ReachRow(DiveRecord, DiveUT, "rec-a")),
                LedgerOrchestrator.GetActionKey(ReachRow(DiveRecord, DiveUT, "rec-b")));
        }
    }
}
