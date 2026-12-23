using System;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The race's real-time stamps (design 6.5): <c>yyyy-MM-ddTHH:mm:ssZ</c>, UTC, the writer's own
    /// PC clock as it was. Nothing corrects a stamp and nothing here compares two.
    /// </summary>
    internal static class RaceTimestamp
    {
        private const string Pattern = "yyyy-MM-dd'T'HH:mm:ss'Z'";
        private const int Length = 20;

        /// <summary>True when <paramref name="text"/> is a stamp in exactly the one format; <paramref name="utc"/> is then UTC.</summary>
        internal static bool TryParse(string text, out DateTime utc)
        {
            utc = default(DateTime);
            return text != null && text.Length == Length
                && DateTime.TryParseExact(text, Pattern, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out utc);
        }

        /// <summary>The stamp of a UTC time; parts of a second are dropped.</summary>
        internal static string Format(DateTime utc)
        {
            return utc.ToString(Pattern, CultureInfo.InvariantCulture);
        }
    }
}
