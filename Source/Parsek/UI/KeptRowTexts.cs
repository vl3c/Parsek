using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// The number, date and duration cells of a table, kept by the exact figure they print. A date
    /// and a duration also follow the game's calendar (Settings, or a mod's formatter), so
    /// <see cref="BeginPass"/> drops them all when it changes.
    /// </summary>
    internal sealed class KeptRowTexts
    {
        // More figures than any table shows at once; past it a table that keeps making new ones
        // (a span that grows with the clock) starts over.
        private const int Cap = 4096;

        private readonly Func<double, string> printDate;
        private readonly Dictionary<double, string> dates = new Dictionary<double, string>();
        private readonly Dictionary<double, string> durations = new Dictionary<double, string>();
        private readonly List<string> numbers = new List<string>();
        private GameCalendar calendar;
        private object formatter;
        private bool calendarRead;

        /// <summary><paramref name="datePrinter"/> is for tests; the game's own compact date
        /// without one.</summary>
        internal KeptRowTexts(Func<double, string> datePrinter = null)
        {
            printDate = datePrinter ?? PrintGameDateCore;
        }

        internal void BeginPass()
        {
            GameCalendar current = ParsekTimeFormat.Calendar;
            object currentFormatter = ParsekTimeFormat.FormatterIdentity;
            if (calendarRead && current.Equals(calendar) && ReferenceEquals(currentFormatter, formatter))
                return;
            if (calendarRead)
                ParsekLog.Verbose("UI", "Kept date and duration texts dropped: the calendar changed "
                    + $"(dates={dates.Count} durations={durations.Count})");
            calendar = current;
            formatter = currentFormatter;
            calendarRead = true;
            dates.Clear();
            durations.Clear();
        }

        /// <summary>A small non-negative whole number.</summary>
        internal string Number(int value)
        {
            if (value < 0 || value >= Cap) return value.ToString(CultureInfo.InvariantCulture);
            while (numbers.Count <= value) numbers.Add(null);
            return numbers[value] ?? (numbers[value] = value.ToString(CultureInfo.InvariantCulture));
        }

        internal string Date(double ut)
        {
            if (dates.TryGetValue(ut, out string text)) return text;
            if (dates.Count >= Cap) dates.Clear();
            text = printDate(ut);
            dates[ut] = text;
            return text;
        }

        internal string Duration(double seconds)
        {
            if (durations.TryGetValue(seconds, out string text)) return text;
            if (durations.Count >= Cap) durations.Clear();
            text = ParsekTimeFormat.FormatDuration(seconds);
            durations[seconds] = text;
            return text;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string PrintGameDateCore(double ut) => KSPUtil.PrintDateCompact(ut, true);
    }
}
