using System;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    /// <summary>
    /// When a ship on one orbit enters a body's sphere of influence, both on orbits around the same
    /// body. As stock's <c>OrbitDriver.OnRailsSOITransition</c> asks it (decompiled KSP 1.12.5): where their
    /// distance is the sphere's radius.
    ///
    /// <para>Both orbits are read in the frame they are stored in, so neither the live game nor
    /// <c>Planetarium.Zup</c> is asked and every PC gets the same answer. One of them may come out of
    /// another player's file: <see cref="StockOrbitLimits"/> is asked first, and no call searches without an
    /// end.</para>
    /// </summary>
    internal static class SphereEntry
    {
        /// <summary>Looks at the span of <see cref="TryFind"/>.</summary>
        private const int Samples = 256;
        private const double SolvedToSeconds = 1e-4;

        /// <summary>Whether the ship comes in through the border within <paramref name="slack"/> seconds of the date.</summary>
        internal static bool IsAt(OrbitSegment ship, OrbitSegment body, double gravParameter, double radius, double ut, double slack)
        {
            TwoBodyOrbit own, other;
            return TryRead(ship, body, gravParameter, radius, ut - slack, ut + slack, out own, out other)
                && Distance(own, other, ut - slack) >= radius && Distance(own, other, ut + slack) <= radius;
        }

        /// <summary>The way in that is nearest to a date and at most so many seconds from it; false with none.</summary>
        internal static bool TryFind(OrbitSegment ship, OrbitSegment body, double gravParameter, double radius, double near, double within,
            out double entryUT)
        {
            entryUT = double.NaN;
            TwoBodyOrbit own, other;
            double from = near - within, step = 2 * within / Samples;
            if (!(within > 0) || !TryRead(ship, body, gravParameter, radius, from, near + within, out own, out other))
                return false;
            double before = Distance(own, other, from);
            for (int i = 1; i <= Samples; i++)
            {
                double at = from + i * step, distance = Distance(own, other, at);
                if (before > radius && distance <= radius)
                {
                    double entry = Solve(own, other, radius, at - step, at);
                    if (double.IsNaN(entryUT) || Math.Abs(entry - near) < Math.Abs(entryUT - near))
                        entryUT = entry;
                }
                before = distance;
            }
            return !double.IsNaN(entryUT);
        }

        private static double Solve(TwoBodyOrbit own, TwoBodyOrbit other, double radius, double outside, double inside)
        {
            while (inside - outside > SolvedToSeconds)
            {
                double middle = outside + (inside - outside) / 2;
                // A late date has no number left between the two.
                if (middle <= outside || middle >= inside)
                    break;
                if (Distance(own, other, middle) > radius)
                    outside = middle;
                else
                    inside = middle;
            }
            return inside;
        }

        private static bool TryRead(OrbitSegment ship, OrbitSegment body, double gravParameter, double radius, double from, double to,
            out TwoBodyOrbit own, out TwoBodyOrbit other)
        {
            other = own = default(TwoBodyOrbit);
            ship.startUT = body.startUT = from;
            ship.endUT = body.endUT = to;
            return gravParameter > 0 && radius > 0
                && StockOrbitLimits.CanSolve(ship, gravParameter) && StockOrbitLimits.CanSolve(body, gravParameter)
                && TwoBodyOrbit.TryCreateFromSegmentStoredFrame(ship, gravParameter, out own)
                && TwoBodyOrbit.TryCreateFromSegmentStoredFrame(body, gravParameter, out other);
        }

        private static double Distance(TwoBodyOrbit own, TwoBodyOrbit other, double ut)
        {
            return (own.GetPositionAtUT(ut) - other.GetPositionAtUT(ut)).magnitude;
        }
    }
}
