using System;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Pure helpers of the Timeline's Funds and Science columns (owner request 2026-12-12):
    /// what each row shows, which columns a game mode has, and when a cell is left blank.
    /// The values come from the ledger's <see cref="SpendableCurve"/>: what the player could
    /// spend at the row's time, after holding back what later committed rows spend.
    /// </summary>
    internal static class TimelineResourceColumns
    {
        internal const string FundsHeader = "Funds";
        internal const string ScienceHeader = "Science";

        internal const string FundsHeaderTooltip =
            "Funds you could spend at that time; what later rows spend is held back, as after a rewind.";
        internal const string ScienceHeaderTooltip =
            "Science you could spend at that time; what later rows spend is held back, as after a rewind.";

        /// <summary>The widest cell text the compact format produces below a billion.</summary>
        internal const string WidestCellText = "99.9k";

        /// <summary>Funds exist in Career only.</summary>
        internal static bool ShowsFunds(Game.Modes? mode)
            => mode.HasValue && mode.Value == Game.Modes.CAREER;

        /// <summary>Science exists in Career and Science mode.</summary>
        internal static bool ShowsScience(Game.Modes? mode)
            => mode.HasValue
               && (mode.Value == Game.Modes.CAREER || mode.Value == Game.Modes.SCIENCE_SANDBOX);

        /// <summary>
        /// Short number with three significant digits, always rounded DOWN so a cell never
        /// shows more than can be spent: 0 .. 9999 as is, then 12.5k, 250k, 1.52m, 15.2m,
        /// 152m, 1.52b. Empty for NaN; negatives read 0 (the curve floors at 0 already).
        /// </summary>
        internal static string FormatCompact(double value)
        {
            if (double.IsNaN(value))
                return "";
            if (double.IsInfinity(value))
                return value > 0 ? "inf" : "0";
            double v = Math.Floor(value);
            if (v < 0)
                v = 0;
            if (v < 10000)
                return v.ToString("0", CultureInfo.InvariantCulture);
            if (v < 1e6)
                return Scaled(v, 1e3, "k");
            if (v < 1e9)
                return Scaled(v, 1e6, "m");
            return Scaled(v, 1e9, "b");
        }

        // Three significant digits of v / unit, floored: 12.5 / 152 / 1.52.
        private static string Scaled(double v, double unit, string suffix)
        {
            double scaled = v / unit;
            int decimals = scaled < 10 ? 2 : (scaled < 100 ? 1 : 0);
            double factor = Math.Pow(10, decimals);
            // A tiny epsilon keeps 1.52 from flooring to 1.51 through binary representation.
            double floored = Math.Floor(scaled * factor + 1e-9) / factor;
            string text = floored.ToString("F" + decimals.ToString(CultureInfo.InvariantCulture),
                CultureInfo.InvariantCulture);
            if (decimals > 0)
            {
                text = text.TrimEnd('0');
                if (text.EndsWith(".", StringComparison.Ordinal))
                    text = text.Substring(0, text.Length - 1);
            }
            return text + suffix;
        }

        /// <summary>
        /// Whether a cell prints its text or is left blank: blank only when it repeats the
        /// cell drawn on the row above (<paramref name="previousDrawn"/>, null at the top of
        /// the list or right after the now divider) and nothing forces it (the first row in
        /// view prints even inside a run, so a scrolled list always shows its numbers).
        /// </summary>
        internal static bool ShouldPrint(string text, string previousDrawn, bool force)
        {
            if (string.IsNullOrEmpty(text))
                return false;
            if (force || previousDrawn == null)
                return true;
            return !string.Equals(text, previousDrawn, StringComparison.Ordinal);
        }

        /// <summary>
        /// Index of the first drawn row whose bottom lies below the scroll offset, from the
        /// row tops and heights measured on the last Repaint; 0 when nothing was measured.
        /// </summary>
        internal static int FirstRowInView(
            System.Collections.Generic.IReadOnlyList<float> rowTops,
            System.Collections.Generic.IReadOnlyList<float> rowHeights,
            float scrollY)
        {
            if (rowTops == null || rowHeights == null)
                return 0;
            int n = Math.Min(rowTops.Count, rowHeights.Count);
            for (int i = 0; i < n; i++)
            {
                if (rowTops[i] + rowHeights[i] > scrollY + 0.5f)
                    return i;
            }
            return 0;
        }
    }
}
