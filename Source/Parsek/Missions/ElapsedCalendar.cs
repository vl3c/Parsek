using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The years and days in front of an elapsed clock, shared by the Mission Log's and
    /// Mission Profile's Time cells (StructureTimeFormatter.FormatElapsed), the
    /// Profile's durations and the Mission Rewatch clock. The calendar is handed in: this
    /// module is headless, so the callers in the UI read the game's (stock's or a mod's). It
    /// names no Parsek type but the leaf <see cref="GameCalendar"/>, so the pure rewatch rules
    /// can call it without joining the Missions model's dependency cycle.
    /// </summary>
    internal static class ElapsedCalendar
    {
        /// <summary>
        /// Splits whole seconds into the calendar prefix of an elapsed time ("" under a day,
        /// "40d ", "2y 371d ", "1y 0d ") and the clock left inside the day. A calendar never
        /// set reads as Kerbin's. Pure, InvariantCulture.
        /// </summary>
        internal static string Prefix(long totalSeconds, GameCalendar calendar,
            out long hours, out long minutes, out long secs)
        {
            calendar.OrKerbin.Split(totalSeconds, out long years, out long days, out hours, out minutes, out secs);
            if (years == 0 && days == 0) return "";
            string dayPart = days.ToString(CultureInfo.InvariantCulture) + "d ";
            return years == 0 ? dayPart : years.ToString(CultureInfo.InvariantCulture) + "y " + dayPart;
        }
    }
}
