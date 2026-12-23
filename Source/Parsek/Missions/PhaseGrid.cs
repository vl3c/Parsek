using System;

namespace Parsek
{
    /// <summary>The arithmetic of a launch grid (<c>origin + k * period</c>) and of an error in a
    /// repeating thing's phase. Names no other type, so a search that uses it stays free of the
    /// schedule that calls it. Pure.</summary>
    internal static class PhaseGrid
    {
        // Rounding slack, in grid steps: a launch exactly at a bound is on the bound.
        private const double GridEpsilon = 1e-9;

        /// <summary>The first grid step whose UT is at or after <paramref name="ut"/>, to
        /// rounding.</summary>
        internal static long Ceil(double ut, double origin, double period)
            => (long)Math.Ceiling((ut - origin) / period - GridEpsilon);

        /// <summary>The last grid step whose UT is at or before <paramref name="ut"/>.</summary>
        internal static long Floor(double ut, double origin, double period)
            => (long)Math.Floor((ut - origin) / period + GridEpsilon);

        /// <summary><paramref name="deltaSeconds"/> wrapped into (-period/2, period/2]. NaN for a
        /// degenerate period or a non-finite delta.</summary>
        internal static double SignedWrap(double deltaSeconds, double period)
        {
            if (double.IsNaN(period) || double.IsInfinity(period) || period <= 0.0
                || double.IsNaN(deltaSeconds) || double.IsInfinity(deltaSeconds))
                return double.NaN;
            double m = deltaSeconds % period;
            if (m < 0.0)
                m += period;
            if (m > 0.5 * period)
                m -= period;
            return m;
        }
    }
}
