using System;
using System.Collections.Generic;

namespace Parsek
{
    internal struct StatStep
    {
        internal double UT;
        internal double Value;
    }

    /// <summary>
    /// The best of a flight so far, by date. What came before a tool or a part that does not count stays when the rest falls away, so the
    /// best up to any date must be known. Kept coarse: a new step only for a clearly better value, and the exact best as the last one.
    /// An answer for a date before the end is therefore at most one step short, and never too good.
    /// </summary>
    internal sealed class StatSteps
    {
        private const double Share = 0.02;

        private readonly bool least;
        private readonly double grain;
        private readonly List<StatStep> steps = new List<StatStep>();
        private StatStep? exact;

        /// <param name="least">The lowest value is the best.</param>
        /// <param name="grain">No step is smaller than this.</param>
        internal StatSteps(bool least = false, double grain = 0)
        {
            this.least = least;
            this.grain = grain;
        }

        internal int Count => steps.Count + (exact == null ? 0 : 1);

        internal void Add(double ut, double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
                return;
            var step = new StatStep { UT = ut, Value = value };
            if (steps.Count > 0)
            {
                StatStep last = steps[steps.Count - 1];
                if (!IsBetter(value, (exact ?? last).Value))
                    return;
                if (Math.Abs(value - last.Value) < Math.Max(grain, Share * Math.Abs(last.Value)))
                {
                    exact = step;
                    return;
                }
            }
            steps.Add(step);
            exact = null;
        }

        /// <summary>The best of what was done before the date; null for nothing.</summary>
        internal StatStep? Before(double ut)
        {
            if (exact?.UT < ut)
                return exact;
            for (int i = steps.Count - 1; i >= 0; i--)
            {
                if (steps[i].UT < ut)
                    return steps[i];
            }
            return null;
        }

        internal bool IsBetter(double value, double than) => least ? value < than : value > than;
    }
}
