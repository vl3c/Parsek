using System;

namespace Parsek
{
    /// <summary>
    /// A game date as a race shows it (design 7.13): days counted from day 1 with no year, and the time
    /// of day to the second, in the race's calendar.
    /// </summary>
    internal struct RaceDate
    {
        /// <summary>
        /// Later than any game gets, and still counted exactly to the second. A date beyond it can only
        /// come from a made-up file.
        /// </summary>
        private const double LatestShown = 1e15;

        /// <summary>From 1; 0 for a date that cannot be shown.</summary>
        internal long Day;
        internal int Hour;
        internal int Minute;
        internal int Second;

        internal bool IsKnown => Day > 0;

        internal static bool CanBeShown(double ut) => RaceCalendar.IsValidDate(ut) && ut <= LatestShown;

        internal static RaceDate Of(double ut, GameCalendar calendar)
        {
            if (!CanBeShown(ut))
                return default(RaceDate);
            long seconds = (long)Math.Floor(ut);
            int rest = (int)(seconds % calendar.Day);
            return new RaceDate
            {
                Day = seconds / calendar.Day + 1,
                Hour = rest / calendar.Hour,
                Minute = rest % calendar.Hour / calendar.Minute,
                Second = rest % calendar.Hour % calendar.Minute,
            };
        }
    }
}
