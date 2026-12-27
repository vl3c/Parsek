using System;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// Centralized time formatting on the game's current calendar.
    /// Stock Kerbin calendar: 6-hour days, 426-day years.
    /// Stock Earth calendar: 24-hour days, 365-day years.
    /// A mod's calendar: whatever its <c>KSPUtil.dateTimeFormatter</c> says.
    /// All time display across the mod should use these methods, so a Parsek duration agrees
    /// with the dates the game prints beside it.
    /// </summary>
    internal static class ParsekTimeFormat
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>Test hook: overrides GameSettings.KERBIN_TIME for unit tests, and with it
        /// the live formatter (a stock calendar, whatever the host has installed).</summary>
        internal static bool? KerbinTimeOverrideForTesting;

        /// <summary>Test hook: stands in for <c>KSPUtil.dateTimeFormatter</c>. Wins over
        /// <see cref="KerbinTimeOverrideForTesting"/>, which then only picks the stock calendar
        /// an unusable formatter falls back to.</summary>
        internal static IDateTimeFormatter FormatterOverrideForTesting;

        // The formatter lengths last written to the log, so each mod calendar is logged once.
        private static (int minute, int hour, int day, int year)? loggedModLengths;

        /// <summary>
        /// The calendar the game shows right now. Read again on every call, never cached: the
        /// player can switch the Kerbin / Earth setting and a mod installs its formatter late.
        /// A cache built from formatted text keeps the value it was built under and compares.
        /// Never throws. A stock formatter reads as stock's two calendars exactly; a mod's
        /// formatter whose lengths are unusable, or that throws, reads as the stock calendar
        /// the player's setting picks.
        /// </summary>
        internal static GameCalendar Calendar
        {
            get
            {
                if (FormatterOverrideForTesting == null && KerbinTimeOverrideForTesting.HasValue)
                    return GameCalendar.Stock(KerbinTimeOverrideForTesting.Value);
                IDateTimeFormatter formatter = ActiveFormatter();
                if (formatter == null || formatter is KSPUtil.DefaultDateTimeFormatter)
                    return StockCalendar();
                return ReadModCalendar(formatter);
            }
        }

        // The hour and the minute follow the formatter as the day and the year do: the date the
        // game prints beside a Parsek duration counts them that way, and so do the Hour and
        // Minute boxes of Warp to time.
        internal static int SecsPerMinute => Calendar.Minute;
        internal static int SecsPerHour => Calendar.Hour;
        internal static int SecsPerDay => Calendar.Day;
        internal static int SecsPerYear => Calendar.Year;

        private static GameCalendar ReadModCalendar(IDateTimeFormatter formatter)
        {
            int minute = 0, hour = 0, day = 0, year = 0;
            string error = null;
            try
            {
                minute = formatter.Minute;
                hour = formatter.Hour;
                day = formatter.Day;
                year = formatter.Year;
            }
            catch (Exception ex)
            {
                error = ex.GetType().Name;
                day = 0;
            }
            bool usable = GameCalendar.TryFromMod(minute, hour, day, year, out GameCalendar calendar);
            LogModCalendar(formatter, minute, hour, day, year, usable, error);
            return usable ? calendar : StockCalendar();
        }

        private static void LogModCalendar(IDateTimeFormatter formatter,
            int minute, int hour, int day, int year, bool usable, string error)
        {
            // -1 marks "threw", which no unread length (0) can stand for.
            var lengths = (minute, hour, day, error != null ? -1 : year);
            if (loggedModLengths.HasValue && lengths.Equals(loggedModLengths.Value))
                return;
            loggedModLengths = lengths;
            string read = string.Format(IC, "formatter={0} minute={1} hour={2} day={3} year={4}",
                formatter.GetType().FullName, minute, hour, day, year);
            if (usable)
                ParsekLog.Info("Calendar", "Following the game's modded calendar: " + read);
            else
                ParsekLog.Warn("Calendar", "Modded calendar unusable, stock lengths used: " + read
                    + " error=" + (error ?? "none"));
        }

        /// <summary>The game's formatter (or the test's), null when it cannot be read.</summary>
        private static IDateTimeFormatter ActiveFormatter()
        {
            if (FormatterOverrideForTesting != null)
                return FormatterOverrideForTesting;
            try { return ReadGameFormatterCore(); }
            catch (Exception) { return null; }
        }

        /// <summary>The object the game prints its dates with: with <see cref="Calendar"/> it is all
        /// a kept date text depends on besides its UT.</summary>
        internal static object FormatterIdentity => ActiveFormatter();

        // Out of line so a headless caller compiles without KSPUtil's own initializer.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static IDateTimeFormatter ReadGameFormatterCore() => KSPUtil.dateTimeFormatter;

        private static GameCalendar StockCalendar()
        {
            if (KerbinTimeOverrideForTesting.HasValue)
                return GameCalendar.Stock(KerbinTimeOverrideForTesting.Value);
            try { return GameCalendar.Stock(ReadKerbinSettingCore()); }
            catch (Exception) { return GameCalendar.StockKerbin; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ReadKerbinSettingCore() => GameSettings.KERBIN_TIME;

        /// <summary>
        /// The game's own compact date for a UT, with the time and without seconds ("Y1, D05,
        /// 2:14" on a stock calendar), or null when it cannot be printed.
        /// </summary>
        internal static string PrintGameDate(double ut)
        {
            IDateTimeFormatter formatter = ActiveFormatter();
            if (formatter == null)
                return null;
            try { return formatter.PrintDateCompact(ut, true, false); }
            catch (Exception) { return null; }
        }

        /// <summary>
        /// Compact duration: top 2 units. "5s", "2m 23s", "2h 0m", "3d 2h", "1y 42d".
        /// </summary>
        internal static string FormatDuration(double seconds)
        {
            if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0) seconds = 0;
            GameCalendar cal = Calendar;
            long total = (long)seconds;
            cal.Split(total, out long y, out long d, out long h, out long m, out long s);
            if (total < cal.Minute) return s.ToString(IC) + "s";
            if (total < cal.Hour) return m.ToString(IC) + "m " + s.ToString(IC) + "s";
            if (total < cal.Day) return h.ToString(IC) + "h " + m.ToString(IC) + "m";
            if (total < cal.Year)
                return h > 0
                    ? d.ToString(IC) + "d " + h.ToString(IC) + "h"
                    : d.ToString(IC) + "d";
            return d > 0
                ? y.ToString(IC) + "y " + d.ToString(IC) + "d"
                : y.ToString(IC) + "y";
        }

        /// <summary>
        /// Full duration: all non-zero components, space-separated like
        /// <see cref="FormatDuration"/>. "1y 2d 3h 4m 5s".
        /// Returns empty string for zero or negative.
        /// </summary>
        internal static string FormatDurationFull(double seconds)
        {
            if (seconds <= 0) return "";

            Calendar.Split((long)seconds, out long y, out long d, out long h, out long m, out long s);

            var parts = new System.Collections.Generic.List<string>(5);
            if (y > 0) parts.Add(y.ToString(IC) + "y");
            if (d > 0) parts.Add(d.ToString(IC) + "d");
            if (h > 0) parts.Add(h.ToString(IC) + "h");
            if (m > 0) parts.Add(m.ToString(IC) + "m");
            if (s > 0) parts.Add(s.ToString(IC) + "s");

            return parts.Count > 0 ? string.Join(" ", parts.ToArray()) : "";
        }

        /// <summary>
        /// Splits a time span into calendar parts for a player-facing jump length. A span of a
        /// minute or more is rounded to the nearest minute and carries no seconds (seconds is
        /// then 0); a shorter span is rounded to the nearest second. NaN, infinity and
        /// negatives read as zero.
        /// </summary>
        internal static void SplitSpanToMinutes(double seconds,
            out long years, out long days, out long hours, out long minutes, out long secs)
        {
            if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0) seconds = 0;
            years = days = hours = minutes = secs = 0;
            GameCalendar cal = Calendar;
            double roundedSeconds = System.Math.Round(seconds, System.MidpointRounding.AwayFromZero);
            if (roundedSeconds < cal.Minute)
            {
                secs = (long)roundedSeconds;
                return;
            }

            // Only the part inside the last day is rounded: on a calendar whose day or year is
            // not a whole number of minutes, rounding the whole span would move the day itself.
            years = (long)(seconds / cal.Year);
            double inYear = seconds - years * (double)cal.Year;
            days = (long)(inYear / cal.Day);
            double inDay = inYear - days * (double)cal.Day;
            long wholeMinutes = (long)System.Math.Round(inDay / cal.Minute, System.MidpointRounding.AwayFromZero);
            // The year's last day is cut short when the year is not a whole number of days.
            long dayLength = System.Math.Min(cal.Day, cal.Year - days * cal.Day);
            if (wholeMinutes * cal.Minute >= dayLength)
            {
                wholeMinutes = 0;
                days++;
                if (days * cal.Day >= cal.Year)
                {
                    days = 0;
                    years++;
                }
            }
            cal.Split(wholeMinutes * cal.Minute, out _, out _, out hours, out minutes, out _);
        }

        /// <summary>
        /// A jump length in words for a confirmation dialog: years (only when there are any),
        /// days, hours and minutes, zero parts left out, joined "2 years, 3 days, 4 hours and
        /// 5 minutes". Under a minute it reads in seconds ("45 seconds"). Follows
        /// <see cref="Calendar"/>.
        /// </summary>
        internal static string FormatSpanWords(double seconds)
        {
            SplitSpanToMinutes(seconds, out long y, out long d, out long h, out long m, out long s);
            var parts = new System.Collections.Generic.List<string>(4);
            AddWordPart(parts, y, "year");
            AddWordPart(parts, d, "day");
            AddWordPart(parts, h, "hour");
            AddWordPart(parts, m, "minute");
            if (parts.Count == 0)
                return s.ToString(IC) + (s == 1 ? " second" : " seconds");
            if (parts.Count == 1)
                return parts[0];
            return string.Join(", ", parts.GetRange(0, parts.Count - 1).ToArray())
                + " and " + parts[parts.Count - 1];
        }

        /// <summary>
        /// The same jump length in short form for a screen message: "2y 3d 4h 5m", zero parts
        /// left out, "45s" under a minute.
        /// </summary>
        internal static string FormatSpanShort(double seconds)
        {
            SplitSpanToMinutes(seconds, out long y, out long d, out long h, out long m, out long s);
            var parts = new System.Collections.Generic.List<string>(4);
            if (y > 0) parts.Add(y.ToString(IC) + "y");
            if (d > 0) parts.Add(d.ToString(IC) + "d");
            if (h > 0) parts.Add(h.ToString(IC) + "h");
            if (m > 0) parts.Add(m.ToString(IC) + "m");
            return parts.Count > 0 ? string.Join(" ", parts.ToArray()) : s.ToString(IC) + "s";
        }

        private static void AddWordPart(System.Collections.Generic.List<string> parts, long value, string unit)
        {
            if (value <= 0) return;
            parts.Add(value.ToString(IC) + " " + unit + (value == 1 ? "" : "s"));
        }

        /// <summary>The prefix of a countdown to a moment still ahead.</summary>
        internal const string CountdownPrefix = "T- ";

        /// <summary>The prefix of the same clock once the moment has passed.</summary>
        internal const string ElapsedPrefix = "T+ ";

        /// <summary>Appended to a countdown whose launch or delivery carries a warning.</summary>
        internal const string CountdownWarningMarker = " (!)";

        /// <summary>
        /// The house countdown, the one form every window draws: "T- 2d 4h" (the prefix,
        /// then <see cref="FormatDuration"/>'s two largest units), "T+ 5m 3s" once the
        /// moment is behind, and <see cref="CountdownWarningMarker"/> appended when
        /// <paramref name="warned"/>. Windows draw it in
        /// <c>ParsekUI.CountdownTextColor</c>. NaN and infinity read as zero.
        /// </summary>
        internal static string FormatCountdown(double deltaSeconds, bool warned = false)
        {
            if (double.IsNaN(deltaSeconds) || double.IsInfinity(deltaSeconds))
                deltaSeconds = 0;
            string text = deltaSeconds < 0
                ? ElapsedPrefix + FormatDuration(-deltaSeconds)
                : CountdownPrefix + FormatDuration(deltaSeconds);
            return warned ? text + CountdownWarningMarker : text;
        }

        /// <summary>Reset test overrides. Call in test Dispose.</summary>
        internal static void ResetForTesting()
        {
            KerbinTimeOverrideForTesting = null;
            FormatterOverrideForTesting = null;
            loggedModLengths = null;
        }
    }
}
