using System;

namespace Parsek
{
    /// <summary>What <see cref="LeaveFlightSettle.Run"/> did with the flight being flown.</summary>
    internal enum LeaveFlightResult
    {
        /// <summary>No flight is being flown: nothing to settle.</summary>
        NothingFlown = 0,
        /// <summary>It is on the timeline now.</summary>
        Saved = 1,
        /// <summary>It held nothing (never left the pad, a visit that changed nothing): dropped.</summary>
        Discarded = 2,
        /// <summary>Nothing was touched, the player flies on; the caller must not leave.</summary>
        Refused = 3,
    }

    /// <summary>The live flight as <see cref="LeaveFlightSettle"/> needs it.</summary>
    internal interface IFlightBeingLeft
    {
        /// <summary>A flight is live. Not one whose recorder the command seam stopped.</summary>
        bool IsFlown { get; }
        /// <summary>A restore coroutine, a Re-Fly session or a merge journal owns the trees.</summary>
        bool IsBusy { get; }
        /// <summary>Stock's own message when it refuses to switch away now, or null.</summary>
        string ReadStockRefusal(out string status);
        /// <summary>Drops a flight that holds nothing, as a scene exit does. False: it is kept.</summary>
        bool DiscardIfEmpty(string trigger);
        /// <summary>The flight's name and id, for the log.</summary>
        string Describe();
        /// <summary>Commits the flight as a switch to an unloaded ship does.</summary>
        void Save(string trigger);
    }

    /// <summary>
    /// Settles the flight being flown before something takes the player out of it to another time
    /// (owner ruling 2027-01-01: "save it, but same limitations as stock game puts on exiting /
    /// switching during flight"). The order is the contract: stock's refusal first, then an empty
    /// flight is dropped, then the caller says whether the save would close what the player is going
    /// to, and only then is anything committed. A refusal therefore leaves the flight as it was.
    /// </summary>
    internal static class LeaveFlightSettle
    {
        private const string Tag = "LeaveFlight";

        internal const string BusyMessage = "Your flight is busy for a moment. Try again.";
        internal const string SaveFailedMessage = "Your flight could not be saved, so nothing was started.";

        /// <param name="flight">Null outside the flight scene.</param>
        /// <param name="trigger">What the player does, for the log.</param>
        /// <param name="whySavingIsRefused">The player text of why this flight on the timeline would make
        /// the trip impossible (the caller reads <c>ParsekFlight.FlushedLiveTree</c>), or null. Asked
        /// once, right before the save.</param>
        /// <param name="playerMessage">What to show on <see cref="LeaveFlightResult.Refused"/>.</param>
        internal static LeaveFlightResult Run(
            IFlightBeingLeft flight, string trigger, Func<string> whySavingIsRefused,
            out string playerMessage)
        {
            if (IsRefusedNow(flight, trigger, out playerMessage))
                return LeaveFlightResult.Refused;
            if (flight == null || !flight.IsFlown)
                return LeaveFlightResult.NothingFlown;

            if (flight.DiscardIfEmpty(trigger))
            {
                ParsekLog.Info(Tag, $"Flight being flown dropped, it held nothing: trigger={trigger}");
                return LeaveFlightResult.Discarded;
            }

            string treeText = flight.Describe();
            playerMessage = whySavingIsRefused?.Invoke();
            if (!string.IsNullOrEmpty(playerMessage))
            {
                ParsekLog.Info(Tag,
                    $"Flight being flown not saved: trigger={trigger} reason=closes-the-target {treeText} text='{playerMessage}'");
                return LeaveFlightResult.Refused;
            }

            try
            {
                flight.Save(trigger);
            }
            catch (Exception ex)
            {
                ParsekLog.Error(Tag,
                    $"Flight being flown not saved: trigger={trigger} the commit threw {ex.GetType().Name}: {ex.Message} {treeText}");
                playerMessage = SaveFailedMessage;
                return LeaveFlightResult.Refused;
            }
            ParsekLog.Info(Tag, $"Flight being flown saved first: trigger={trigger} {treeText}");
            return LeaveFlightResult.Saved;
        }

        /// <summary>
        /// The refusals that need no look at the target: stock would not let the player switch away
        /// now, or Parsek is in the middle of something. A confirmation asks this before it opens.
        /// </summary>
        internal static bool IsRefusedNow(IFlightBeingLeft flight, string trigger, out string playerMessage)
        {
            playerMessage = null;
            if (flight == null || !flight.IsFlown)
                return false;
            string status = null;
            if (flight.IsBusy)
                playerMessage = BusyMessage;
            else
                playerMessage = flight.ReadStockRefusal(out status);
            if (string.IsNullOrEmpty(playerMessage))
                return false;
            ParsekLog.Info(Tag,
                $"Leaving the flight refused: trigger={trigger} reason={(status ?? "busy")} text='{playerMessage}'");
            return true;
        }
    }
}
