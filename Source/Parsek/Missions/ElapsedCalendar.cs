using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The years and days in front of an elapsed clock, shared by the Mission Log's and
    /// Mission Profile's Time cells (StructureTimeFormatter.FormatElapsed), the
    /// Profile's durations and the Mission Rewatch clock. The calendar comes in as numbers:
    /// this module is headless, so the callers in the UI read KSP's setting. A type of its own,
    /// naming no other Parsek type, so the pure rewatch rules can call it without joining the
    /// Missions model's dependency cycle.
    /// </summary>
    internal static class ElapsedCalendar
    {
        /// <summary>The Kerbin calendar: the default wherever a caller hands in none.</summary>
        internal const int KerbinSecondsPerDay = 21600;
        internal const int KerbinDaysPerYear = 426;

        /// <summary>
        /// Splits whole seconds into the calendar prefix of an elapsed time ("" under a day,
        /// "40d ", "2y 371d ", "1y 0d ") and the seconds left inside the day. A day or year
        /// length of zero or less reads as Kerbin's. Pure, InvariantCulture.
        /// </summary>
        internal static string Prefix(long totalSeconds, int secondsPerDay, int daysPerYear,
            out long secondsInDay)
        {
            long day = secondsPerDay > 0 ? secondsPerDay : KerbinSecondsPerDay;
            long year = daysPerYear > 0 ? daysPerYear : KerbinDaysPerYear;
            long days = totalSeconds / day;
            secondsInDay = totalSeconds % day;
            if (days == 0) return "";
            string dayPart = (days % year).ToString(CultureInfo.InvariantCulture) + "d ";
            return days < year
                ? dayPart
                : (days / year).ToString(CultureInfo.InvariantCulture) + "y " + dayPart;
        }
    }
}
