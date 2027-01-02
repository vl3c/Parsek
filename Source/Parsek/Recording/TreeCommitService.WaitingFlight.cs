using System;
using System.Globalization;

namespace Parsek
{
    internal static partial class TreeCommitService
    {
        /// <summary>
        /// Pure: true when <paramref name="waiting"/> is another flight than
        /// <paramref name="incoming"/>. Two objects of one tree id are two views of one flight,
        /// and the newer view may replace the older; a tree with no recording holds no flight.
        /// </summary>
        internal static bool IsDifferentFlight(RecordingTree waiting, RecordingTree incoming)
        {
            if (waiting == null || ReferenceEquals(waiting, incoming))
                return false;
            if (waiting.Recordings == null || waiting.Recordings.Count == 0)
                return false;
            return incoming == null
                || !string.Equals(waiting.Id, incoming.Id, StringComparison.Ordinal);
        }

        /// <summary>
        /// Stashes a flight in the pending slot. The one way in for the mod: the slot holds one
        /// tree, so a DIFFERENT flight still waiting in it is kept first
        /// (<see cref="KeepFlightWaitingInSlot"/>: committed, or parked in the side slot), and no
        /// stash drops a finished flight. See
        /// <see cref="PendingTreeSlot.StashPendingTree(RecordingTree, PendingTreeState)"/> for the
        /// states.
        /// </summary>
        internal static void StashPendingTree(
            RecordingTree tree, PendingTreeState state = PendingTreeState.Finalized)
        {
            if (tree != null && IsDifferentFlight(PendingTreeSlot.PendingTree, tree))
                KeepFlightWaitingInSlot(tree, state);
            PendingTreeSlot.StashPendingTree(tree, state);
        }

        /// <summary>
        /// Keeps the flight waiting in the pending slot when another flight is about to take the
        /// slot (<see cref="StashPendingTree"/>).
        /// It is committed with the steps of the in-flight commit
        /// (<c>ParsekFlightMergeFlow.CommitTreeFlight</c>): everything it changed is live in the
        /// game already. While a Re-Fly or a merge journal is live, or when the commit throws, it
        /// is parked in the side slot instead. The flight scene saves a waiting flight before
        /// another ship records (<c>ParsekFlightMergeFlow.TrySaveWaitingFlight</c>), so this is the
        /// backstop for every other order of events, auto-merge off included.
        /// </summary>
        internal static void KeepFlightWaitingInSlot(RecordingTree incoming, PendingTreeState incomingState)
        {
            RecordingTree waiting = PendingTreeSlot.PendingTree;
            if (waiting == null)
                return;
            PendingTreeState waitingState = PendingTreeSlot.PendingTreeStateValue;
            string names = $"waiting='{waiting.TreeName}' id={waiting.Id} state={waitingState} " +
                $"recordings={waiting.Recordings.Count.ToString(CultureInfo.InvariantCulture)} " +
                $"incoming='{incoming?.TreeName}' id={incoming?.Id} state={incomingState}";
            // A stock revert is leaving this scene: it undoes the flight that waits as it undoes the
            // one that takes the slot, which the load drops.
            if (ParsekScenario.IsStockRevertPending(out string revert))
            {
                ParsekLog.Info("RecordingStore",
                    $"Pending slot taken over: a revert ({revert}) undoes the waiting flight too, not committed {names}");
                PendingTreeSlot.UnstashPendingTreeOnRevert();
                return;
            }
            bool reFlyLive = ParsekScenario.IsReFlyOrMergeJournalLive();
            if (reFlyLive && PendingTreeSlot.TryParkPendingTree("another flight takes the slot during a Re-Fly"))
            {
                ParsekLog.Warn("RecordingStore", "Pending slot taken over: the waiting flight is parked " + names);
                return;
            }

            try
            {
                if (!CommitPendingTree())
                {
                    ParsekLog.Warn("RecordingStore",
                        "Pending slot taken over: the waiting flight was on the timeline already " + names);
                    return;
                }
                RecordingStore.MarkTreeAsApplied(waiting);
                CommittedListOptimizer.RunOptimizationPass();
                LedgerOrchestrator.NotifyLedgerTreeCommitted(
                    ResolveCommittedTreeAfterCommit(waiting, "pending-slot-takeover"));
                ParsekLog.Warn("RecordingStore",
                    $"Pending slot taken over: the waiting flight is committed first " +
                    $"(reFlyLive={reFlyLive}) {names}");
                ParsekLog.ScreenMessage(FlightSavedMessage, 3f);
            }
            catch (Exception ex)
            {
                bool parked = ReferenceEquals(PendingTreeSlot.PendingTree, waiting)
                    && PendingTreeSlot.TryParkPendingTree("commit threw");
                ParsekLog.Error("RecordingStore",
                    $"Pending slot taken over: committing the waiting flight threw {ex.GetType().Name}: " +
                    $"{ex.Message} parked={parked} {names}");
            }
        }
    }
}
