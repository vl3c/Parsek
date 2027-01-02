using System;
using System.Globalization;

namespace Parsek
{
    internal enum StatUnit
    {
        Count,
        /// <summary>Metres.</summary>
        Distance,
        /// <summary>Seconds of the game.</summary>
        Duration,
        /// <summary>Metres a second.</summary>
        Speed,
        /// <summary>Tonnes.</summary>
        Mass,
        Funds,
        /// <summary>Times the gravity at the home world's ground.</summary>
        GForce,
        /// <summary>Kelvin, as KSP's thermometer shows it.</summary>
        Temperature,
        /// <summary>kPa, as KSP's barometer shows it.</summary>
        Pressure,
        /// <summary>100 for all of it.</summary>
        Percent,
        /// <summary>When it was done, as the Milestones tab shows a date: the time of the game in seconds.</summary>
        Date,
        /// <summary>kN.</summary>
        Force,
        /// <summary>Metres a second squared, as KSP's gravity detector shows it.</summary>
        Gravity,
        Science,
    }

    /// <summary>
    /// How a number is shown, and the rounding to it. A value is rounded before it is shared, so what a player reads is what is
    /// compared: two values that look the same are the same.
    /// </summary>
    internal static class StatUnits
    {
        /// <summary>No game has a number this high, and a longer one would fill a tab.</summary>
        internal const double Most = 1e15;

        /// <summary>So many days and more are told without the hours.</summary>
        private const int DaysWithHours = 10;

        /// <summary>How values below a limit are shown: divided by <see cref="Scale"/>, with so many decimals.</summary>
        private struct Band
        {
            internal double Below, Scale;
            internal int Decimals;
            internal string Suffix;

            internal Band(double below, double scale, int decimals, string suffix)
            {
                Below = below;
                Scale = scale;
                Decimals = decimals;
                Suffix = suffix;
            }
        }

        private const double Any = double.PositiveInfinity;

        private static Band[] BandsOf(StatUnit unit)
        {
            switch (unit)
            {
                case StatUnit.Distance: return new[] { new Band(1e4, 1, 0, " m"), new Band(1e6, 1e3, 1, " km"), new Band(1e9, 1e6, 2, " Mm"), new Band(Any, 1e9, 2, " Gm") };
                case StatUnit.Speed: return new[] { new Band(100, 1, 1, " m/s"), new Band(Any, 1, 0, " m/s") };
                case StatUnit.Mass: return new[] { new Band(10, 1, 3, " t"), new Band(100, 1, 2, " t"), new Band(Any, 1, 1, " t") };
                case StatUnit.Funds: return new[] { new Band(Any, 1, 0, " funds") };
                case StatUnit.GForce: return new[] { new Band(Any, 1, 1, " g") };
                case StatUnit.Temperature: return new[] { new Band(100, 1, 1, " K"), new Band(Any, 1, 0, " K") };
                case StatUnit.Pressure: return new[] { new Band(10, 1, 3, " kPa"), new Band(100, 1, 2, " kPa"), new Band(Any, 1, 1, " kPa") };
                case StatUnit.Percent: return new[] { new Band(Any, 1, 1, "%") };
                case StatUnit.Force: return new[] { new Band(1000, 1, 1, " kN"), new Band(Any, 1, 0, " kN") };
                case StatUnit.Gravity: return new[] { new Band(Any, 1, 2, " m/s2") };
                case StatUnit.Science: return new[] { new Band(Any, 1, 1, " science") };
                default: return new[] { new Band(Any, 1, 0, "") };
            }
        }

        /// <summary>The value as <see cref="Show"/> shows it. To round it again changes nothing.</summary>
        /// <param name="calendar">The game's; of a <see cref="StatUnit.Duration"/> alone.</param>
        internal static double Round(StatUnit unit, double value, GameCalendar calendar)
        {
            if (unit == StatUnit.Duration)
                return RoundTime(value, calendar.OrKerbin);
            // Two dates within one second are one (RaceCalendar.SameSecond).
            if (unit == StatUnit.Date)
                return Math.Floor(value);
            Band band;
            return Round(unit, value, out band);
        }

        /// <param name="isShort">For a narrow column: funds and science without their word, which the row's name and its hover say.</param>
        internal static string Show(StatUnit unit, double value, GameCalendar calendar, bool isShort = false)
        {
            if (unit == StatUnit.Duration)
                return ShowTime(value, calendar.OrKerbin);
            if (unit == StatUnit.Date)
                return ShowDate(value, calendar.OrKerbin);
            Band band;
            double rounded = Round(unit, value, out band);
            return (rounded / band.Scale).ToString("N" + band.Decimals.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture)
                + (isShort && (unit == StatUnit.Funds || unit == StatUnit.Science) ? "" : band.Suffix);
        }

        private static double Round(StatUnit unit, double value, out Band band)
        {
            Band[] bands = BandsOf(unit);
            int at = Array.FindIndex(bands, b => Math.Abs(value) < b.Below);
            // 9,999.7 m rounds to what is told in kilometres.
            for (at = at < 0 ? bands.Length - 1 : at; ; at++)
            {
                band = bands[at];
                double rounded = ToStep(value, band);
                if (at == bands.Length - 1 || Math.Abs(rounded) < band.Below)
                    return rounded;
            }
        }

        private static double ToStep(double value, Band band)
        {
            double step = band.Scale / Math.Pow(10, band.Decimals);
            double rounded = step >= 1 ? Math.Round(value / step, MidpointRounding.AwayFromZero) * step
                : Math.Round(value, band.Decimals, MidpointRounding.AwayFromZero);
            // There is a minus zero.
            return rounded + 0.0;
        }

        private static string ShowDate(double ut, GameCalendar calendar)
        {
            RaceDate date = RaceDate.Of(ut, calendar);
            return date.IsKnown ? string.Format(CultureInfo.InvariantCulture, "Day {0}, {1}:{2:00}:{3:00}", date.Day, date.Hour, date.Minute, date.Second) : "";
        }

        // ------------------------------------------------------------------ lengths of time

        /// <summary>A length of time in its two largest units: 3 min 20 s, 2 h 10 min, 4 days 2 h, 12 days.</summary>
        private struct TimeInUnits
        {
            internal long Whole, Rest;
            internal int Unit, Part;
            internal string UnitWord, PartWord;

            internal double Seconds => (double)Whole * Unit + Rest * Part;
        }

        private static double RoundTime(double seconds, GameCalendar calendar) => InUnits(seconds, calendar).Seconds;

        private static string ShowTime(double seconds, GameCalendar calendar)
        {
            TimeInUnits span = InUnits(seconds, calendar);
            string rest = span.Rest.ToString(CultureInfo.InvariantCulture) + " " + span.PartWord;
            if (span.Whole == 0)
                return rest;
            string unit = span.UnitWord == "day" && span.Whole != 1 ? "days" : span.UnitWord;
            return span.Whole.ToString("N0", CultureInfo.InvariantCulture) + " " + unit + (span.Rest > 0 ? " " + rest : "");
        }

        private static TimeInUnits InUnits(double seconds, GameCalendar calendar)
        {
            seconds = Math.Max(0, Math.Min(seconds, Most));
            TimeInUnits span = Split(seconds, calendar.Minute, 1, "min", "s");
            if (span.Seconds >= calendar.Hour)
                span = Split(seconds, calendar.Hour, calendar.Minute, "h", "min");
            if (span.Seconds >= calendar.Day)
                span = Split(seconds, calendar.Day, calendar.Hour, "day", "h");
            if (span.Seconds >= (double)DaysWithHours * calendar.Day)
                span = new TimeInUnits { Whole = (long)Math.Round(seconds / calendar.Day, MidpointRounding.AwayFromZero), Unit = calendar.Day, UnitWord = "day", PartWord = "h" };
            return span;
        }

        /// <summary>A day need not be a whole number of hours, so the rest is rounded by itself.</summary>
        private static TimeInUnits Split(double seconds, int unit, int part, string unitWord, string partWord)
        {
            var span = new TimeInUnits { Whole = (long)Math.Floor(seconds / unit), Unit = unit, Part = part, UnitWord = unitWord, PartWord = partWord };
            span.Rest = (long)Math.Round((seconds - (double)span.Whole * unit) / part, MidpointRounding.AwayFromZero);
            if (span.Rest * part >= unit)
            {
                span.Whole++;
                span.Rest = 0;
            }
            return span;
        }
    }
}
