using System;

namespace Parsek
{
    // A finished flight that waits undecided when a Re-Fly starts: it goes on the timeline before the running game is saved and the rewind point loads.
    internal static partial class RewindInvoker
    {
        /// <summary>
        /// Saves the finished flight that waits in the pending slot before a Re-Fly leaves the
        /// running game (design 5.4 game rule 11). It has to leave the slot before the load: the
        /// load keeps a finished tree it finds there over the rewind point's own, and the Re-Fly
        /// would record in the wrong mission. It has to be committed before
        /// <see cref="ReconciliationBundle.Capture"/>: the bundle puts the committed lists back to
        /// what they were then. <paramref name="saveInFlight"/> is the save of a deliberate switch
        /// (<c>ParsekFlight.SaveWaitingFlightToLeave</c>); what it declines (auto-merge off, a live
        /// session) the slot's own backstop keeps, committed or parked beside the slot.
        /// A Rewind settles it the same way, for the same two reasons. Returns true when a flight waited.
        /// </summary>
        internal static bool SettleWaitingFlight(Func<bool> saveInFlight, string trigger)
        {
            RecordingTree waiting = PendingTreeSlot.PendingTree;
            if (waiting == null || PendingTreeSlot.PendingTreeStateValue != PendingTreeState.Finalized)
                return false;

            bool saved = saveInFlight != null && saveInFlight();
            if (ReferenceEquals(PendingTreeSlot.PendingTree, waiting))
                TreeCommitService.KeepFlightWaitingInSlot(null, PendingTreeState.Finalized);
            bool stillWaiting = ReferenceEquals(PendingTreeSlot.PendingTree, waiting);
            string line = $"{trigger}: the finished flight that waited is settled first tree='{waiting.TreeName}' " +
                $"id={waiting.Id} savedInFlight={saved} " +
                $"onTimeline={RecordingStore.FindCommittedTreeById(waiting.Id) != null} " +
                $"parked={ReferenceEquals(PendingTreeSlot.SavedPendingTreeDuringActiveRestore, waiting)} " +
                $"stillWaiting={stillWaiting}";
            if (stillWaiting)
                ParsekLog.Warn(InvokeTag, line);
            else
                ParsekLog.Info(InvokeTag, line);
            return true;
        }
    }
}
