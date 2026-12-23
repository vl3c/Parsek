namespace Parsek
{
    /// <summary>Where a rival's flight can be seen, as seen from the running scene and date.</summary>
    internal enum RivalFlightSight
    {
        /// <summary>Nothing to say: an own date, a hidden rival, or no flight that can be drawn here.</summary>
        None,
        /// <summary>Its ghost flies now, in this scene.</summary>
        FlyingNow,
        /// <summary>It flies now, but only a flight draws rivals' ghosts (owner, 2026-11-15).</summary>
        FlyingInFlight,
        /// <summary>The game has not come to it yet.</summary>
        FliesLater,
        /// <summary>It is over at this date.</summary>
        FlewBefore,
    }

    /// <summary>
    /// How the local player gets to see the flight behind a date of the board (multiplayer R4-11,
    /// design 7.13). Words only: a cell does not lead anywhere by itself.
    /// </summary>
    internal static class WatchCellDecision
    {
        internal static RivalFlightSight Decide(RaceDateView date, RacePlayerBlock player, bool inFlight, double now)
        {
            if (player.IsLocal || !player.FlightsShown || !date.FlightDay.IsKnown
                || (date.Entry.Marks & ClaimStatus.CannotWatchHere) != 0)
                return RivalFlightSight.None;
            if (now < date.Flight.StartUT)
                return RivalFlightSight.FliesLater;
            if (now > date.Flight.EndUT)
                return RivalFlightSight.FlewBefore;
            return inFlight ? RivalFlightSight.FlyingNow : RivalFlightSight.FlyingInFlight;
        }
    }
}
