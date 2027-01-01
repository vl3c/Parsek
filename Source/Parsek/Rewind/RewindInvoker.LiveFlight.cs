namespace Parsek
{
    // The flight being flown when a Re-Fly starts: on the timeline first, or the Re-Fly does not start.
    internal static partial class RewindInvoker
    {
        internal const string ReFlyStartTrigger = "Re-Fly start";

        /// <summary>The sentence of the confirmation while a flight is live.</summary>
        internal const string FlightSavedFirstText =
            "The flight you are flying now is saved first, as flown so far. "
            + "If it never left the pad, it is not kept.";

        private static LeaveFlightResult LeaveFlightForReFly(RewindPoint rp, ChildSlot selected)
        {
            LeaveFlightResult left = LeaveFlightSettle.Run(
                ParsekFlight.FlightBeingLeft(), ReFlyStartTrigger,
                () => WhySavingClosesSlot(rp, selected, ParsekFlight.FlushedLiveTree()), out string message);
            if (left == LeaveFlightResult.Refused)
                ShowUserError(message);
            return left;
        }

        /// <summary>
        /// The player text of why <paramref name="liveTree"/> on the timeline would close the picked
        /// slot (it docked with, used or recovered the ship, or flew its kerbal), or null. Asked
        /// before the save: a Re-Fly refused after it would leave the player in a flight that is
        /// already saved. The slot's own recording is passed as the subject, so its tree, and not
        /// the live one, is the slot's tree.
        /// </summary>
        internal static string WhySavingClosesSlot(RewindPoint rp, ChildSlot selected, RecordingTree liveTree)
        {
            if (rp == null || selected == null || liveTree == null)
                return null;
            Recording origin = EffectiveState.FindCommittedRecordingByIdRaw(selected.OriginChildRecordingId);
            if (origin == null)
                return null;
            return SlotInteractionSeal.IsSlotSealed(rp, selected, origin, liveTree, out SlotInteractionSeal.SealingClaim claim)
                ? claim.PlayerReason
                : null;
        }
    }
}
