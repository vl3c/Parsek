using System;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// What a shared flight's files may hold. The one who writes them and the one who reads a rival's
    /// go by the same numbers, so a flight that leaves this PC is one that another PC takes.
    /// </summary>
    internal static class RacePayloadLimits
    {
        /// <summary>
        /// Largest value a file may hold. Vectors are floats once they are placed, so a finite number
        /// whose square is not a finite float becomes an infinite length there.
        /// </summary>
        internal const double MaxAbsNumber = 1e18;
        /// <summary>Most track sections and orbit segments together: the scans over them are quadratic.</summary>
        internal const int MaxSpans = 5000;
        /// <summary>Most (spans x samples): what the scans of the points against the spans may take.</summary>
        internal const long MaxSpanSamples = 200L * 1000 * 1000;

        /// <summary>True for a number no file may hold; NaN is one.</summary>
        internal static bool IsBad(double value)
        {
            return !(Math.Abs(value) <= MaxAbsNumber);
        }

        internal static bool IsTooLarge(long spans, long samples)
        {
            return spans > MaxSpans || spans * samples > MaxSpanSamples;
        }

        /// <summary>
        /// Whether a snapshot's value, one number or a comma separated vector of them, holds one that
        /// no file may hold. Text that is no number does not.
        /// </summary>
        internal static bool HoldsBadNumber(string text)
        {
            if (string.IsNullOrEmpty(text))
                return false;
            foreach (string token in text.Split(','))
            {
                string number = token.Trim();
                // NaN and Infinity are the only numbers that begin with a letter.
                if (number.Length == 0 || char.IsLetter(number[0]) && "NnIi".IndexOf(number[0]) < 0)
                    continue;
                double value;
                if (double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                        ? IsBad(value)
                        : IsOverflow(number))
                    return true;
            }
            return false;
        }

        // The Windows runtime refuses a number past the double range where mono reads infinity.
        private static bool IsOverflow(string number)
        {
            int exponent = number.IndexOfAny(new[] { 'e', 'E' });
            if (exponent <= 0 || exponent == number.Length - 1
                || !double.TryParse(number.Substring(0, exponent), NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                return false;
            int from = number[exponent + 1] == '+' ? exponent + 2 : exponent + 1;
            for (int i = from; i < number.Length; i++)
            {
                if (number[i] < '0' || number[i] > '9')
                    return false;
            }
            return from < number.Length;
        }
    }
}
