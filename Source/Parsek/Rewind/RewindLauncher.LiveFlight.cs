namespace Parsek
{
    // The Rewind button pressed in flight: the flight being flown goes on the timeline first, or nothing starts.
    internal static partial class RewindLauncher
    {
        /// <summary>The flight a rewind has to settle. None during a Re-Fly: a rewind then ends the
        /// attempt (<see cref="InitiateRewind(Recording)"/>, operator ruling 2026-09-24).</summary>
        private static IFlightBeingLeft FlightToSettle()
        {
            return ParsekScenario.IsReFlyOrMergeJournalLive() ? null : ParsekFlight.FlightBeingLeft();
        }

        /// <summary>Stock answers a switch it refuses at the click, so the Rewind button does too.</summary>
        internal static bool RefuseRewindFromFlightNow()
        {
            if (!LeaveFlightSettle.IsRefusedNow(FlightToSettle(), LeaveFlightTrip.Rewind, out string message))
                return false;
            ParsekLog.ScreenMessage(message, 5f);
            return true;
        }

        /// <summary>The question's sentence about the flight being flown, or null.</summary>
        internal static string DescribeFlightSavedFirst() => LeaveFlightSettle.DescribeSavedFirst(FlightToSettle());

        /// <summary>
        /// A confirmed Rewind: settles the flight being flown (<see cref="LeaveFlightSettle"/>) and a
        /// crashed one that waits, writes persistent.sfs, then rewinds. The write comes after the
        /// commit because the rewind carries over the Parsek node of that file
        /// (<see cref="WriteRewindGameAsPersistent"/>), which until then holds the flight as a live
        /// one. Returns whether the rewind's load was requested; when not, the player flies on.
        /// </summary>
        internal static bool LeaveFlightAndRewind(Recording rec)
        {
            // The game ran on behind the question.
            if (!CanRewind(rec, out string reason, ParsekFlight.HasLiveRecorderForTagging()))
            {
                ParsekLog.Warn("Rewind",
                    $"Rewind refused after its question: id={rec?.RecordingId ?? "<none>"} reason='{reason}'");
                ParsekLog.ScreenMessage(reason, 5f);
                return false;
            }
            if (RefuseWhileSaveFileInUse("Rewind"))
                return false;

            IFlightBeingLeft flight = FlightToSettle();
            LeaveFlightResult left = LeaveFlightSettle.Run(
                flight, LeaveFlightTrip.Rewind, null, out string message);
            if (left == LeaveFlightResult.Refused)
            {
                ParsekLog.ScreenMessage(message, 5f);
                return false;
            }
            bool waitingSaved = flight != null
                && RewindInvoker.SettleWaitingFlight(
                    () => ParsekFlight.SaveWaitingFlightToLeave(LeaveFlightTrip.Rewind.Trigger),
                    LeaveFlightTrip.Rewind.Trigger);
            bool settled = left != LeaveFlightResult.NothingFlown || waitingSaved;

            if (settled && !flight.WriteGame())
            {
                ParsekLog.Warn("Rewind",
                    $"Rewind stopped: persistent.sfs was not written after the flight was settled left={left} waitingSaved={waitingSaved}");
                ParsekLog.ScreenMessage(LeaveFlightSettle.GameNotWrittenMessage, 5f);
                if (left == LeaveFlightResult.Saved)
                    ParsekFlight.SavedFlightGoesOn();
                return false;
            }

            // The saved flight can be the newest part of the very mission that is rewound: its tree
            // was put back with recordings of its own.
            Recording target = EffectiveState.FindCommittedRecordingByIdRaw(rec.RecordingId) ?? rec;
            if (InitiateRewind(target))
                return true;
            if (settled)
                VesselIdTables.Refill("rewind-not-started");
            if (left == LeaveFlightResult.Saved)
                ParsekFlight.SavedFlightGoesOn();
            return false;
        }
    }
}
