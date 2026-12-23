using System;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The race's calendar (design 6.6): how long a displayed day is, and the rule that game dates
    /// are compared to the exact second. The calendar is the creator's, stock's or a planet pack's, and
    /// travels in the race file, so every player reads one board whatever their own game shows. It is for
    /// display only: <see cref="SameSecond"/> does not ask it.
    /// </summary>
    internal static class RaceCalendar
    {
        internal const string Kerbin = "KERBIN";
        internal const string Earth = "EARTH";

        /// <summary>
        /// The <c>calendar</c> value of a race file: a stock name, else the seconds of a minute, an hour,
        /// a day and a year (<c>60 3600 36000 15768000</c>). A mod's calendar with stock's lengths gets
        /// stock's name, so equal lengths are one text.
        /// </summary>
        internal static string Write(GameCalendar calendar)
        {
            string lengths = Lengths(calendar);
            return lengths == Lengths(GameCalendar.StockKerbin) ? Kerbin
                : lengths == Lengths(GameCalendar.StockEarth) ? Earth
                : lengths;
        }

        /// <summary>False for a text <see cref="Write"/> never makes.</summary>
        internal static bool TryRead(string text, out GameCalendar calendar)
        {
            calendar = GameCalendar.Stock(text != Earth);
            if (text == Kerbin || text == Earth)
                return true;
            string[] parts = (text ?? "").Split(' ');
            int minute, hour, day, year;
            return parts.Length == 4
                && TryReadLength(parts[0], out minute) && TryReadLength(parts[1], out hour)
                && TryReadLength(parts[2], out day) && TryReadLength(parts[3], out year)
                && GameCalendar.TryFromMod(minute, hour, day, year, out calendar)
                && Write(calendar) == text;
        }

        /// <summary>
        /// False for a race that compares dates in a unit this build does not know, or shows them in a
        /// calendar it cannot read.
        /// </summary>
        internal static bool TryAcceptDateRule(string dateUnit, string calendar, out string reason)
        {
            GameCalendar read;
            reason = dateUnit != RaceFormat.DateUnitSecond ? RaceSetupReasons.DateUnitNotSecond
                : !TryRead(calendar, out read) ? RaceSetupReasons.CalendarUnknown
                : null;
            return reason == null;
        }

        /// <summary>
        /// Two dates are equal when they fall in the same whole second of game time (design 6.6), whatever
        /// calendar shows them.
        /// </summary>
        internal static bool SameSecond(double a, double b)
        {
            return Math.Floor(a) == Math.Floor(b);
        }

        /// <summary>False for a date no game has.</summary>
        internal static bool IsValidDate(double ut)
        {
            return ut >= 0 && !double.IsInfinity(ut);
        }

        private static string Lengths(GameCalendar calendar)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0} {1} {2} {3}",
                calendar.Minute, calendar.Hour, calendar.Day, calendar.Year);
        }

        private static bool TryReadLength(string text, out int seconds)
        {
            return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out seconds);
        }
    }
}
