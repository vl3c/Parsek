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

    /// <summary>What takes the player out of the flight.</summary>
    internal sealed class LeaveFlightTrip
    {
        internal static readonly LeaveFlightTrip ReFly = new LeaveFlightTrip("Re-Fly start", "re-fly");
        internal static readonly LeaveFlightTrip Rewind = new LeaveFlightTrip("Rewind", "rewind");
        internal static readonly LeaveFlightTrip WarpToTime = new LeaveFlightTrip("Warp to time", "warp");

        private LeaveFlightTrip(string trigger, string stockVerb)
        {
            Trigger = trigger;
            StockVerb = stockVerb;
        }

        /// <summary>The log's word for it.</summary>
        internal string Trigger { get; }

        /// <summary>The word stock puts into its refusal: "Cannot {word} while flying in atmosphere."</summary>
        internal string StockVerb { get; }
    }

    /// <summary>The live flight as <see cref="LeaveFlightSettle"/> needs it.</summary>
    internal interface IFlightBeingLeft
    {
        /// <summary>A flight is live. Not one whose recorder the command seam stopped.</summary>
        bool IsFlown { get; }
        /// <summary>A ship is flown that no recording covers. Stock's refusals bind it too.</summary>
        bool IsFlownUnrecorded { get; }
        /// <summary>A restore coroutine, a Re-Fly session or a merge journal owns the trees.</summary>
        bool IsBusy { get; }
        /// <summary>Stock's own message, with <paramref name="stockVerb"/> in it, when it refuses to
        /// switch away now, or null.</summary>
        string ReadStockRefusal(string stockVerb, out string status);
        /// <summary>The body the ship hits when nobody flies it on, or null.</summary>
        string ReadImpactBody();
        /// <summary>Drops a flight that holds nothing, as a scene exit does. False: it is kept.</summary>
        bool DiscardIfEmpty(string trigger);
        /// <summary>The flight's name and id, for the log.</summary>
        string Describe();
        /// <summary>Commits the flight as a switch to an unloaded ship does.</summary>
        void Save(string trigger);
        /// <summary>Writes persistent.sfs, and answers whether it holds the running game now.</summary>
        bool WriteGame();
    }

    /// <summary>
    /// Settles the flight being flown before something takes the player out of it to another time
    /// (owner ruling 2027-01-01: "save it, but same limitations as stock game puts on exiting /
    /// switching during flight"): a Re-Fly, a Rewind, a Warp to time. The order is the contract:
    /// stock's refusal first, then an empty flight is dropped, then the caller says whether the save
    /// would close what the player is going to, and only then is anything committed. A refusal
    /// therefore leaves the flight as it was.
    /// </summary>
    internal static class LeaveFlightSettle
    {
        private const string Tag = "LeaveFlight";

        internal const string BusyMessage = "Your flight is busy for a moment. Try again.";
        internal const string SaveFailedMessage = "Your flight could not be saved, so nothing was started.";
        internal const string GameNotWrittenMessage = "The game could not be saved, so nothing was started.";

        /// <param name="flight">Null outside the flight scene.</param>
        /// <param name="trip">What the player does.</param>
        /// <param name="whySavingIsRefused">The player text of why this flight on the timeline would make
        /// the trip impossible (the caller reads <c>ParsekFlight.FlushedLiveTree</c>), or null. Asked
        /// once, right before the save.</param>
        /// <param name="playerMessage">What to show on <see cref="LeaveFlightResult.Refused"/>.</param>
        internal static LeaveFlightResult Run(
            IFlightBeingLeft flight, LeaveFlightTrip trip, Func<string> whySavingIsRefused,
            out string playerMessage)
        {
            if (IsRefusedNow(flight, trip, out playerMessage))
                return LeaveFlightResult.Refused;
            if (flight == null || !flight.IsFlown)
                return LeaveFlightResult.NothingFlown;

            string trigger = trip.Trigger;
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
        /// now, or Parsek is in the middle of something. A confirmation asks this before it opens,
        /// and the trip asks again, because the game runs on behind the question.
        /// </summary>
        internal static bool IsRefusedNow(IFlightBeingLeft flight, LeaveFlightTrip trip, out string playerMessage)
        {
            playerMessage = null;
            if (flight == null || !flight.IsFlown || !flight.IsBusy)
                return IsRefusedByStock(flight, trip, out playerMessage);
            playerMessage = BusyMessage;
            LogRefusal(trip, "busy", playerMessage);
            return true;
        }

        /// <summary>
        /// Stock's refusal alone. A Warp to time asks only this: it leaves through the Space Center,
        /// where the scene exit saves or drops the flight and a Re-Fly asks its Merge or Discard.
        /// </summary>
        internal static bool IsRefusedByStock(IFlightBeingLeft flight, LeaveFlightTrip trip, out string playerMessage)
        {
            playerMessage = null;
            if (flight == null || (!flight.IsFlown && !flight.IsFlownUnrecorded))
                return false;
            playerMessage = flight.ReadStockRefusal(trip.StockVerb, out string status);
            if (string.IsNullOrEmpty(playerMessage))
                return false;
            LogRefusal(trip, status, playerMessage);
            return true;
        }

        private static void LogRefusal(LeaveFlightTrip trip, string reason, string playerMessage)
        {
            ParsekLog.Info(Tag,
                $"Leaving the flight refused: trigger={trip.Trigger} reason={reason} text='{playerMessage}'");
        }

        /// <summary>
        /// What a confirmation says about the flight being flown, or null when there is none to save
        /// (a Re-Fly is not: its own Merge or Discard ends it). A ship that coasts into the ground
        /// is saved with that end, and stock lets the player leave it there, so the question says it.
        /// </summary>
        internal static string DescribeSavedFirst(IFlightBeingLeft flight)
        {
            if (flight == null || !flight.IsFlown || flight.IsBusy)
                return null;
            return ComposeSavedFirst(flight.ReadImpactBody());
        }

        internal static string ComposeSavedFirst(string impactBody)
        {
            return "The flight you are flying now is saved first, as flown so far. "
                + (string.IsNullOrEmpty(impactBody)
                    ? "If it never left the pad, it is not kept."
                    : "It is on course to crash on " + impactBody + ", so its saved flight ends there.");
        }
    }
}
