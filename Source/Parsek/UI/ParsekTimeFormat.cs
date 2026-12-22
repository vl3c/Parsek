using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Centralized time formatting that respects KSP's calendar settings.
    /// Kerbin calendar: 6-hour days, 426-day years.
    /// Earth calendar: 24-hour days, 365-day years.
    /// All time display across the mod should use these methods to ensure
    /// consistency with the player's GameSettings.KERBIN_TIME choice.
    /// </summary>
    internal static class ParsekTimeFormat
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>Test hook: overrides GameSettings.KERBIN_TIME for unit tests.</summary>
        internal static bool? KerbinTimeOverrideForTesting;

        internal static bool UseKerbinTime =>
            KerbinTimeOverrideForTesting ?? GameSettings.KERBIN_TIME;

        internal static int SecsPerDay => UseKerbinTime ? 21600 : 86400;
        internal static int DaysPerYear => UseKerbinTime ? 426 : 365;
        internal static int SecsPerYear => DaysPerYear * SecsPerDay;

        internal static void GetDayAndYearConstants(out int daySec, out int yearDays)
        {
            if (UseKerbinTime)
            {
                daySec = 21600;
                yearDays = 426;
            }
            else
            {
                daySec = 86400;
                yearDays = 365;
            }
        }

        /// <summary>
        /// Compact duration: top 2 units. "5s", "2m 23s", "2h 0m", "3d 2h", "1y 42d".
        /// </summary>
        internal static string FormatDuration(double seconds)
        {
            if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0) seconds = 0;
            long total = (long)seconds;
            if (total < 60) return total.ToString(IC) + "s";
            if (total < 3600) return (total / 60).ToString(IC) + "m " + (total % 60).ToString(IC) + "s";

            long secsPerDay = SecsPerDay;
            long secsPerYear = SecsPerYear;

            if (total < secsPerDay)
                return (total / 3600).ToString(IC) + "h " + ((total % 3600) / 60).ToString(IC) + "m";

            if (total < secsPerYear)
            {
                long days = total / secsPerDay;
                long hours = (total % secsPerDay) / 3600;
                return hours > 0
                    ? days.ToString(IC) + "d " + hours.ToString(IC) + "h"
                    : days.ToString(IC) + "d";
            }

            long years = total / secsPerYear;
            long remDays = (total % secsPerYear) / secsPerDay;
            return remDays > 0
                ? years.ToString(IC) + "y " + remDays.ToString(IC) + "d"
                : years.ToString(IC) + "y";
        }

        /// <summary>
        /// Full duration: all non-zero components, space-separated like
        /// <see cref="FormatDuration"/>. "1y 2d 3h 4m 5s".
        /// Returns empty string for zero or negative.
        /// </summary>
        internal static string FormatDurationFull(double seconds)
        {
            if (seconds <= 0) return "";

            GetDayAndYearConstants(out int daySec, out int yearDays);
            int hoursPerDay = daySec / 3600;

            long totalSeconds = (long)seconds;
            long s = totalSeconds % 60;
            long totalMinutes = totalSeconds / 60;
            long m = totalMinutes % 60;
            long totalHours = totalMinutes / 60;
            long h = totalHours % hoursPerDay;
            long totalDays = totalHours / hoursPerDay;
            long d = totalDays % yearDays;
            long y = totalDays / yearDays;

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
            double roundedSeconds = System.Math.Round(seconds, System.MidpointRounding.AwayFromZero);
            if (roundedSeconds < 60)
            {
                secs = (long)roundedSeconds;
                return;
            }

            GetDayAndYearConstants(out int daySec, out int yearDays);
            long minutesPerDay = daySec / 60;
            long totalMinutes = (long)System.Math.Round(seconds / 60.0, System.MidpointRounding.AwayFromZero);
            minutes = totalMinutes % 60;
            long totalHours = totalMinutes / 60;
            hours = totalHours % (minutesPerDay / 60);
            long totalDays = totalMinutes / minutesPerDay;
            days = totalDays % yearDays;
            years = totalDays / yearDays;
        }

        /// <summary>
        /// A jump length in words for a confirmation dialog: years (only when there are any),
        /// days, hours and minutes, zero parts left out, joined "2 years, 3 days, 4 hours and
        /// 5 minutes". Under a minute it reads in seconds ("45 seconds"). Follows the
        /// player's calendar setting (Kerbin 6 h days and 426 d years, or Earth).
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
        }
    }
}
