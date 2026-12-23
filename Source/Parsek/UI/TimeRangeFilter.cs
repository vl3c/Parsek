using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Shared time-range filter state read by TimelineWindowUI and RecordingsTableUI.
    /// Owned by ParsekUI. Not persisted across sessions.
    /// </summary>
    internal class TimeRangeFilterState
    {
        /// <summary>Inclusive lower bound in UT seconds. Null = unbounded.</summary>
        internal double? MinUT;

        /// <summary>Inclusive upper bound in UT seconds. Null = unbounded.</summary>
        internal double? MaxUT;

        /// <summary>True when any bound is set.</summary>
        internal bool IsActive => MinUT.HasValue || MaxUT.HasValue;

        /// <summary>Name of the active preset ("Last Day", "This Year", etc.), or null for custom/cleared.</summary>
        internal string ActivePresetName;

        internal void Clear()
        {
            MinUT = null;
            MaxUT = null;
            ActivePresetName = null;
        }

        internal void SetRange(double min, double max, string presetName = null)
        {
            MinUT = min;
            MaxUT = max;
            ActivePresetName = presetName;
        }
    }

    /// <summary>
    /// Pure static predicates for time-range filtering.
    /// All methods are testable without Unity.
    /// </summary>
    internal static class TimeRangeFilterLogic
    {
        /// <summary>
        /// The unclamped [min, max] a named time-range PRESET covers at a given UT, or
        /// false for the clear button ("All", which sets no range).
        ///
        /// <para>ONE COPY, two callers: <c>TimelineWindowUI.DrawTimeRangeFilterBar</c>'s
        /// preset row and the automation-only <c>UiAction op=state key=preset</c> applier.
        /// The op could not have recomputed these four windows for itself - a second copy of
        /// the year-boundary expression is exactly the drift that makes a census capture
        /// prove nothing about the button - and it could not have clicked the button either,
        /// so the arithmetic moved here where both can call it and a cell can pin it.</para>
        ///
        /// <para>The caller still owns the CLAMP to its own slider bounds and the
        /// <c>SetRange</c> call, because those need window state this class does not
        /// see.</para>
        /// </summary>
        /// <param name="presetName">The preset button's own label, which is also the name
        /// stored in <see cref="TimeRangeFilterState.ActivePresetName"/>.</param>
        internal static bool TryResolvePresetRange(string presetName, double currentUT,
                                                   out double minUT, out double maxUT)
        {
            minUT = 0;
            maxUT = 0;
            int secsPerDay = ParsekTimeFormat.SecsPerDay;
            int secsPerYear = ParsekTimeFormat.SecsPerYear;
            switch (presetName)
            {
                case "Last Day":
                    minUT = currentUT - secsPerDay;
                    maxUT = currentUT;
                    return true;
                case "Last 7d":
                    minUT = currentUT - 7.0 * secsPerDay;
                    maxUT = currentUT;
                    return true;
                case "Last 30d":
                    minUT = currentUT - 30.0 * secsPerDay;
                    maxUT = currentUT;
                    return true;
                case "This Year":
                    // Current KSP calendar year boundaries.
                    minUT = System.Math.Floor(currentUT / secsPerYear) * secsPerYear;
                    maxUT = minUT + secsPerYear;
                    return true;
                default:
                    // "All" and anything unknown: no range. The preset row's All button
                    // calls Clear() rather than SetRange, so it has no bounds to report.
                    return false;
            }
        }

        /// <summary>
        /// Returns true if a single UT value falls within the filter range.
        /// Null bounds are treated as unbounded (always pass).
        /// </summary>
        internal static bool IsUTInRange(double ut, double? minUT, double? maxUT)
        {
            if (minUT.HasValue && ut < minUT.Value) return false;
            if (maxUT.HasValue && ut > maxUT.Value) return false;
            return true;
        }

        /// <summary>
        /// Returns true if a recording's [startUT, endUT] interval overlaps the filter range.
        /// A recording with endUT &lt; startUT is treated as in-progress (unbounded end),
        /// so it overlaps any range whose min is before the current moment.
        /// </summary>
        internal static bool DoesRecordingOverlapRange(double startUT, double endUT,
            double? filterMinUT, double? filterMaxUT)
        {
            // No filter active — everything passes
            if (!filterMinUT.HasValue && !filterMaxUT.HasValue) return true;

            // In-progress recording (endUT not yet set or invalid): treat end as +∞
            bool inProgress = endUT < startUT;

            // Standard overlap test: two intervals [a,b] and [c,d] overlap iff a <= d && b >= c
            // With null bounds treated as ±∞
            if (filterMaxUT.HasValue && startUT > filterMaxUT.Value) return false;
            if (!inProgress && filterMinUT.HasValue && endUT < filterMinUT.Value) return false;

            return true;
        }

        /// <summary>
        /// Returns true if any recording in the collection overlaps the filter range.
        /// Used for group/chain visibility — if any descendant overlaps, show the container.
        /// </summary>
        internal static bool DoesAnyRecordingOverlapRange(IReadOnlyList<Recording> recordings,
            IEnumerable<int> indices, double? filterMinUT, double? filterMaxUT)
        {
            // No filter active — everything passes
            if (!filterMinUT.HasValue && !filterMaxUT.HasValue) return true;

            foreach (int idx in indices)
            {
                var rec = recordings[idx];
                if (DoesRecordingOverlapRange(rec.StartUT, rec.EndUT, filterMinUT, filterMaxUT))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// The Custom sliders' bounds: the recordings' span up to now
        /// (<see cref="ComputeSliderBounds(IReadOnlyList{Recording},double,out double,out double)"/>)
        /// widened to every Timeline row. Space Center rows can stand before the first flight,
        /// after the last one, or in a career with no flight at all, and a bound that stops short
        /// of them makes a drag of ONE thumb drop the rows past the other one.
        /// Returns (0, 0) with no recording and no row.
        /// </summary>
        internal static void ComputeSliderBounds(IReadOnlyList<Recording> committed,
            IReadOnlyList<TimelineEntry> rows, double currentUT,
            out double minBound, out double maxBound)
        {
            ComputeSliderBounds(committed, currentUT, out minBound, out maxBound);
            if (rows == null) return;
            bool any = committed != null && committed.Count > 0;
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i] == null) continue;
                double ut = rows[i].UT;
                if (double.IsNaN(ut) || double.IsInfinity(ut)) continue;
                if (!any)
                {
                    any = true;
                    minBound = ut;
                    maxBound = System.Math.Max(ut, currentUT);
                    continue;
                }
                if (ut < minBound) minBound = ut;
                if (ut > maxBound) maxBound = ut;
            }
        }

        /// <summary>
        /// Computes the slider bounds from the committed recording set.
        /// Returns (minBound, maxBound). If no recordings exist, returns (0, 0).
        /// </summary>
        internal static void ComputeSliderBounds(IReadOnlyList<Recording> committed,
            double currentUT, out double minBound, out double maxBound)
        {
            if (committed == null || committed.Count == 0)
            {
                minBound = 0;
                maxBound = 0;
                return;
            }

            minBound = double.MaxValue;
            maxBound = double.MinValue;

            for (int i = 0; i < committed.Count; i++)
            {
                var rec = committed[i];
                if (rec.StartUT < minBound) minBound = rec.StartUT;
                if (rec.EndUT > maxBound) maxBound = rec.EndUT;
            }

            if (currentUT > maxBound) maxBound = currentUT;
            if (minBound > maxBound) minBound = maxBound;
        }

        /// <summary>
        /// Formats a UT value for slider labels, omitting seconds to mask float quantization.
        /// Falls back to raw UT string on error.
        /// </summary>
        internal static string FormatSliderLabel(double ut)
        {
            try
            {
                // KSPUtil.PrintDateCompact includes seconds — trim to just Y/D/H:M
                // Stock format: "Y1, D5, 2:14:03" → strip the last ":SS" segment
                string full = KSPUtil.PrintDateCompact(ut, true);
                int lastColon = full.LastIndexOf(':');
                if (lastColon > 0)
                {
                    int prevColon = full.LastIndexOf(':', lastColon - 1);
                    if (prevColon >= 0)
                        return full.Substring(0, lastColon);
                }
                return full;
            }
            catch (System.Exception)
            {
                return ut.ToString("F0", System.Globalization.CultureInfo.InvariantCulture);
            }
        }
    }
}
