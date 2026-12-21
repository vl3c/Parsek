using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// todo WATERMARK-PAST-CLOCK-PRUNES-ACTIVE-TREE: the event prune watermark (the highest
    /// committed milestone end) can lie above the live clock (a committed future after a
    /// rewind, a save's milestone flush, a Re-Fly merge). An award of a flight that is not
    /// committed yet, captured below it, was pruned by ANOTHER tree's commit before its own
    /// commit converted it, and no milestone held it (the other commit's window starts at the
    /// watermark). These tests reproduce that sequence and pin that the award survives to its
    /// own commit.
    /// </summary>
    [Collection("Sequential")]
    public class WatermarkPastClockPruneTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        private const double Watermark = 10000.0;

        public WatermarkPastClockPruneTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            GameStateStore.SuppressLogging = true;
            GameStateStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            RewindContext.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ParsekScenario.SetOnLoadInProgressForTesting(false);
            SessionSuppressionState.ResetForTesting();
            CrewReservationManager.ResetReplacementsForTesting();
            InFlightRecoveryRequest.ResetForTesting();
            KerbalsModule.CrewRespawnPolicyProviderForTesting = null;
        }

        public void Dispose()
        {
            LedgerOrchestrator.ResetForTesting();
            KspStatePatcher.ResetForTesting();
            RecordingStore.ResetForTesting();
            RecordingStore.SuppressLogging = false;
            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            GameStateStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            RewindContext.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ParsekScenario.SetOnLoadInProgressForTesting(false);
            SessionSuppressionState.ResetForTesting();
            CrewReservationManager.ResetReplacementsForTesting();
            InFlightRecoveryRequest.ResetForTesting();
            KerbalsModule.CrewRespawnPolicyProviderForTesting = null;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static void AddEvent(GameStateEventType type, string key, double ut,
            string recordingId, string detail = "")
        {
            var e = new GameStateEvent
            {
                ut = ut,
                eventType = type,
                key = key,
                detail = detail,
                recordingId = recordingId ?? "",
            };
            GameStateStore.AddEvent(ref e);
        }

        /// <summary>A committed milestone ending at <see cref="Watermark"/>, past the clock.</summary>
        private static void AddFutureMilestone()
        {
            MilestoneStore.AddMilestoneForTesting(new Milestone
            {
                MilestoneId = "future-milestone",
                StartUT = 0,
                EndUT = Watermark,
                Committed = true,
                Events = new List<GameStateEvent>
                {
                    new GameStateEvent
                    {
                        ut = Watermark,
                        eventType = GameStateEventType.TechResearched,
                        key = "future-tech",
                        recordingId = "",
                    },
                },
            });
        }

        private static RecordingTree BuildSingleRecordingTree(
            string treeId, string recordingId, double startUT, double endUT)
        {
            var rec = new Recording
            {
                RecordingId = recordingId,
                VesselName = recordingId,
                TreeId = treeId,
                ExplicitStartUT = startUT,
                ExplicitEndUT = endUT,
            };
            var tree = new RecordingTree
            {
                Id = treeId,
                TreeName = treeId,
                RootRecordingId = recordingId,
                ActiveRecordingId = recordingId,
            };
            tree.AddOrReplaceRecording(rec);
            return tree;
        }

        private static void CommitTree(RecordingTree tree)
        {
            foreach (var rec in tree.Recordings.Values)
                RecordingStore.AddRecordingWithTreeForTesting(rec);
            RecordingStore.AddCommittedTreeForTesting(tree);
        }

        private static bool StoreHoldsContract(string guid)
        {
            return GameStateStore.Events.Any(e =>
                e.eventType == GameStateEventType.ContractCompleted && e.key == guid);
        }

        [Fact]
        public void AwardOfUncommittedTree_BelowFutureWatermark_SurvivesAnotherTreesCommit_AndIsBookedAtItsOwn()
        {
            AddFutureMilestone();

            // The flight not committed yet (here the pending tree; the live active tree takes
            // the same path through RecordingStore.IsUncommittedLiveRecordingId) earns a
            // contract award below the watermark.
            RecordingTree newFlight = BuildSingleRecordingTree("new-tree", "new-rec", 400.0, 600.0);
            PendingTreeSlot.StashPendingTree(newFlight);
            AddEvent(GameStateEventType.ContractCompleted, "guid-new", 500.0, "new-rec",
                "fundsReward=3000;repReward=5;sciReward=1");

            // Another tree commits first (an ending rewrite, a split fallback commit...).
            RecordingTree other = BuildSingleRecordingTree("other-tree", "other-rec", 100.0, 200.0);
            CommitTree(other);
            LedgerOrchestrator.NotifyLedgerTreeCommitted(other);

            Assert.True(StoreHoldsContract("guid-new"),
                "the other tree's prune removed an award of the flight not committed yet");
            Assert.Contains(logLines, l => l.Contains("[GameStateStore]")
                && l.Contains("PruneProcessedEvents: kept 1 event(s)")
                && l.Contains("caller=tree commit"));

            // The flight's own commit converts the award, then prunes it.
            RecordingTree popped = PendingTreeSlot.PopPendingTree();
            Assert.Same(newFlight, popped);
            CommitTree(newFlight);
            LedgerOrchestrator.NotifyLedgerTreeCommitted(newFlight);

            Assert.Contains(Ledger.Actions, a => a.Type == GameActionType.ContractComplete
                && a.ContractId == "guid-new" && a.RecordingId == "new-rec");
            Assert.False(StoreHoldsContract("guid-new"),
                "the award stayed in the store after its own commit converted it");
        }

        [Fact]
        public void Prune_KeepsPendingTreeEvent_UnlessThisCommitConvertedIt()
        {
            AddFutureMilestone();
            PendingTreeSlot.StashPendingTree(
                BuildSingleRecordingTree("new-tree", "new-rec", 400.0, 600.0));
            AddEvent(GameStateEventType.ContractCompleted, "guid-new", 500.0, "new-rec");
            AddEvent(GameStateEventType.TechResearched, "untagged-tech", 300.0, "");

            int pruned = GameStateStore.PruneProcessedEvents(
                new HashSet<string> { "other-rec" }, "test");
            Assert.Equal(1, pruned);
            Assert.True(StoreHoldsContract("guid-new"));
            Assert.DoesNotContain(GameStateStore.Events, e => e.key == "untagged-tech");

            pruned = GameStateStore.PruneProcessedEvents(
                new HashSet<string> { "new-rec" }, "test");
            Assert.Equal(1, pruned);
            Assert.False(StoreHoldsContract("guid-new"));
        }

        [Fact]
        public void Prune_NoConvertedSet_KeepsPendingTreeEvent()
        {
            AddFutureMilestone();
            PendingTreeSlot.StashPendingTree(
                BuildSingleRecordingTree("new-tree", "new-rec", 400.0, 600.0));
            AddEvent(GameStateEventType.MilestoneAchieved, "Kerbin/Flyby", 500.0, "new-rec");

            Assert.Equal(0, GameStateStore.PruneProcessedEvents());
            Assert.Single(GameStateStore.Events);
        }

        [Fact]
        public void IsEventAwaitingOwnCommit_DecisionTable()
        {
            Func<string, bool> live = id => id == "active-rec" || id == "pending-rec";
            var converted = new HashSet<string> { "pending-rec" };

            Assert.True(GameStateStore.IsEventAwaitingOwnCommit("active-rec", null, live));
            Assert.True(GameStateStore.IsEventAwaitingOwnCommit("active-rec", converted, live));
            Assert.False(GameStateStore.IsEventAwaitingOwnCommit("pending-rec", converted, live));
            Assert.True(GameStateStore.IsEventAwaitingOwnCommit("pending-rec", null, live));
            Assert.False(GameStateStore.IsEventAwaitingOwnCommit("committed-rec", null, live));
            Assert.False(GameStateStore.IsEventAwaitingOwnCommit("", null, live));
            Assert.False(GameStateStore.IsEventAwaitingOwnCommit(null, null, live));
            Assert.False(GameStateStore.IsEventAwaitingOwnCommit("active-rec", null, null));
        }

        [Fact]
        public void CollectConvertedRecordingIds_TreeRecordingsAndRetiredProvisional()
        {
            RecordingTree tree = BuildSingleRecordingTree("t", "r1", 0, 10);
            tree.AddOrReplaceRecording(new Recording { RecordingId = "r2", TreeId = "t" });

            HashSet<string> ids = LedgerOrchestrator.CollectConvertedRecordingIds(tree, "prov");
            Assert.Equal(new[] { "prov", "r1", "r2" }, ids.OrderBy(x => x, StringComparer.Ordinal));

            Assert.Empty(LedgerOrchestrator.CollectConvertedRecordingIds(null, null));
        }
    }
}
