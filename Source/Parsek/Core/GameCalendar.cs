using System;

namespace Parsek
{
    /// <summary>
    /// The lengths, in seconds, of the units the game counts time in. Stock has two (Kerbin and
    /// Earth); a mod that installs its own <c>KSPUtil.dateTimeFormatter</c> (Kronometer, RSS
    /// DateTimeFormatter) can set any four. A day need not be a whole number of hours, nor a
    /// year a whole number of days, so a length in one unit is never derived from another:
    /// <see cref="Split"/> takes the units off one after the other, as stock's own
    /// <c>get_date_from_UT</c> does with the year and the day.
    /// </summary>
    internal readonly struct GameCalendar : IEquatable<GameCalendar>
    {
        // Decompiled KSPUtil.DefaultDateTimeFormatter, KSP 1.12.5: Minute 60, Hour 3600,
        // KerbinDay 21600, KerbinYear 9201600, EarthDay 86400, EarthYear 31536000.
        internal static readonly GameCalendar StockKerbin = new GameCalendar(60, 3600, 21600, 9201600, false);
        internal static readonly GameCalendar StockEarth = new GameCalendar(60, 3600, 86400, 31536000, false);

        internal readonly int Minute;
        internal readonly int Hour;
        internal readonly int Day;
        internal readonly int Year;

        /// <summary>True when a mod's formatter gave these lengths. Part of the equality: a mod
        /// that keeps stock's lengths can still print its dates differently.</summary>
        internal readonly bool FromMod;

        private GameCalendar(int minute, int hour, int day, int year, bool fromMod)
        {
            Minute = minute;
            Hour = hour;
            Day = day;
            Year = year;
            FromMod = fromMod;
        }

        internal static GameCalendar Stock(bool kerbin) => kerbin ? StockKerbin : StockEarth;

        /// <summary>
        /// The calendar a mod's formatter describes, or false when it cannot be used: every
        /// length must be positive and no unit longer than the next one. A formatter whose hour
        /// and minute alone are unusable keeps its day and year over stock's 60 s and 3600 s.
        /// Pure.
        /// </summary>
        internal static bool TryFromMod(int minute, int hour, int day, int year, out GameCalendar calendar)
        {
            if (minute <= 0 || hour < minute || day < hour)
            {
                minute = StockKerbin.Minute;
                hour = StockKerbin.Hour;
            }
            bool usable = day >= hour && year >= day;
            calendar = usable ? new GameCalendar(minute, hour, day, year, true) : default(GameCalendar);
            return usable;
        }

        /// <summary>This calendar, or stock's Kerbin one for a <c>default</c> nobody set.</summary>
        internal GameCalendar OrKerbin => Day > 0 ? this : StockKerbin;

        /// <summary>Whole seconds into calendar units, each remainder passed down to the next.</summary>
        internal void Split(long totalSeconds,
            out long years, out long days, out long hours, out long minutes, out long secs)
        {
            years = totalSeconds / Year;
            long rest = totalSeconds % Year;
            days = rest / Day;
            rest %= Day;
            hours = rest / Hour;
            rest %= Hour;
            minutes = rest / Minute;
            secs = rest % Minute;
        }

        public bool Equals(GameCalendar other)
            => Minute == other.Minute && Hour == other.Hour && Day == other.Day
               && Year == other.Year && FromMod == other.FromMod;

        public override bool Equals(object obj) => obj is GameCalendar c && Equals(c);

        public override int GetHashCode()
        {
            unchecked
            {
                int h = 17;
                h = h * 31 + Minute;
                h = h * 31 + Hour;
                h = h * 31 + Day;
                h = h * 31 + Year;
                h = h * 31 + (FromMod ? 1 : 0);
                return h;
            }
        }
    }
}
