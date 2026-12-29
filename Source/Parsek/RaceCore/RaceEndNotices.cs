using System;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The two messages about the end of a game (design 7.10): one real hour before it, and when it has passed. The
    /// end is a real date, so nothing a player does to the game's time moves it. What was said is kept with the end it was
    /// said of, in <c>local.cfg</c>: a load does not say it again, and another end has its own two messages.
    /// </summary>
    internal sealed class RaceEndNotices
    {
        /// <summary>How long before the end the first message comes.</summary>
        internal static readonly TimeSpan Ahead = TimeSpan.FromHours(1);
        /// <summary>
        /// Outside a flight the look at the shared folder within a minute of the end shows the result
        /// (<see cref="RaceMessages"/>). For so long the second message waits, and is not said when that one is.
        /// </summary>
        internal static readonly TimeSpan ResultWait = TimeSpan.FromSeconds(90);

        /// <summary>The ends whose first and second message are done with, as the stamps of the file; null for none.</summary>
        internal string SoonOf, PassedOf;
        /// <summary>The end at which the player was asked what next (design 7.10), as its stamp; null for none.</summary>
        internal string AskedOf;
        /// <summary>One of them is not in <c>local.cfg</c> yet.</summary>
        internal bool IsUnsaved;

        // The end that was still to come at a look of this visit: who opens a game after its end is told the result only.
        private DateTime? awaited;
        private DateTime? passedSeen;
        private DateTime? resultOf;

        /// <summary>The end that counts now; null when there is none.</summary>
        /// <param name="stages">Null before the players' standings were read in this visit.</param>
        internal static DateTime? CurrentEnd(RaceManifest race, RaceStages stages)
        {
            return race == null ? null : stages != null ? stages.CurrentEnd : race.EndRealTime;
        }

        /// <summary>The player knows the result at that end.</summary>
        internal void NoteResult(DateTime? end)
        {
            resultOf = end;
        }

        /// <summary>The player knows the result at that end and was not asked yet what next.</summary>
        internal bool IsAskDue(DateTime? end)
        {
            return end != null && resultOf == end && AskedOf != RaceTimestamp.Format(end.Value);
        }

        internal void NoteAsked(DateTime? end)
        {
            IsNew(end.Value, ref AskedOf);
        }

        /// <summary>What to say now; null for nothing.</summary>
        internal string Look(DateTime? end, DateTime now, bool inFlight)
        {
            if (end == null)
                return null;
            if (!KeepRule.IsAfterEnd(now, end))
            {
                awaited = end;
                passedSeen = null;
                if (end.Value - now > Ahead || !IsNew(end.Value, ref SoonOf))
                    return null;
                return Soon(end.Value, now);
            }
            if (awaited != end)
                return null;
            if (resultOf != end && !inFlight)
            {
                passedSeen = passedSeen ?? now;
                // A clock that was set back must not hold it for longer.
                if (now >= passedSeen && now - passedSeen < ResultWait)
                    return null;
            }
            awaited = null;
            return IsNew(end.Value, ref PassedOf) && resultOf != end
                ? "Time is up: the end date of this game has passed. The next sync shows the result" : null;
        }

        private bool IsNew(DateTime end, ref string said)
        {
            string stamp = RaceTimestamp.Format(end);
            if (said == stamp)
                return false;
            said = stamp;
            return IsUnsaved = true;
        }

        private static string Soon(DateTime end, DateTime now)
        {
            int minutes = Math.Max(1, (int)Math.Round((end - now).TotalMinutes));
            return "This game ends in " + (minutes == 60 ? "1 hour" : minutes == 1 ? "1 minute"
                    : minutes.ToString(CultureInfo.InvariantCulture) + " minutes")
                + ", at " + end.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture) + ". Only what you have finished by then counts";
        }
    }
}
