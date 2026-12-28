using System;

namespace Parsek
{
    /// <summary>
    /// Which stored orbits stock's <c>Orbit</c> can answer for. An orbit out of another player's file
    /// goes through this before anything reads it, wherever it is stored: a segment, a checkpoint, the
    /// terminal orbit of a tree file. The range comes from the loops of the decompiled
    /// <c>Orbit</c> (KSP 1.12.5) that have no iteration cap:
    /// <list type="bullet">
    /// <item><c>solveEccentricAnomalyStd</c> (eccentricity below 0.8) repeats a Newton step until it is
    /// under 1e-7. From 0 to 0.8 that takes at most five steps. At -1 and below it need not end, and a
    /// mean anomaly from about 1e9 radians up is too coarse a number to be 1e-7 from anything.</item>
    /// <item><c>solveEccentricAnomalyHyp</c> (1 and above) is the same loop. Closer to 1 than about
    /// 2.5e-7 one step can pass the largest sinh a double holds, and at a mean anomaly below about -3e7
    /// times the eccentricity its first guess is the logarithm of zero: both end in a position that is
    /// not a number. No positive mean anomaly troubles it.</item>
    /// <item><c>PhaseAngle</c>, which the transfer tools ask, takes whole turns off the node plus the
    /// periapsis angle one by one.</item>
    /// </list>
    /// The solver from 0.8 to 1 (<c>solveEccentricAnomalyExtremeEcc</c>) runs eight times and stops.
    /// Pure.
    /// </summary>
    internal static class StockOrbitLimits
    {
        /// <summary>A closed orbit nearer to 1 than this has no size left in <c>a (1 - e^2)</c>. A landed
        /// craft's is about 0.995.</summary>
        internal const double MinBelowParabola = 1e-9;
        internal const double MinAboveParabola = 1e-6;
        /// <summary>A fast pass of a very light moon has an axis under a metre on a path kilometres wide (mu / v^2: 0.7 m at 340 m/s
        /// from Gilly), so an open orbit is measured by its periapsis distance too, as
        /// <see cref="TrajectoryMath.HasUsableOrbitSegmentElements"/> does. Below this axis none is taken: no ship is that fast.</summary>
        internal const double MinOpenAxisMeters = 1e-6;
        /// <summary>For the mean anomaly in radians (of an open orbit, over its eccentricity) and the other
        /// angles in degrees.</summary>
        internal const double MaxAngle = 1e6;
        /// <summary>Farthest an open orbit may lie from its body at the times it is asked for, in metres. An
        /// ellipse stays within twice its axis; a hyperbola's axis says nothing about where it is.</summary>
        internal const double MaxReachMeters = 1e18;

        /// <param name="segment">Its start and end are the times the orbit is asked for: an open orbit's
        /// mean anomaly grows with time and is not wrapped.</param>
        /// <param name="gravParameter">The body's, or 0 when this install does not have the body, which
        /// leaves out the test that needs it.</param>
        internal static bool CanSolve(OrbitSegment segment, double gravParameter)
        {
            double e = segment.eccentricity;
            double a = segment.semiMajorAxis;
            // Written so that a value that is not a number fails.
            bool closed = e >= 0.0 && e <= 1.0 - MinBelowParabola && a >= TrajectoryMath.MinUsableOrbitSemiMajorAxisMeters;
            bool open = e >= 1.0 + MinAboveParabola && (a <= -TrajectoryMath.MinUsableOrbitSemiMajorAxisMeters
                || (a <= -MinOpenAxisMeters && a * (1.0 - e) >= TrajectoryMath.MinUsableOrbitSemiMajorAxisMeters));
            if (!(closed || open)
                || !IsAngle(segment.inclination) || !IsAngle(segment.longitudeOfAscendingNode)
                || !IsAngle(segment.argumentOfPeriapsis))
                return false;
            if (closed)
                return IsAngle(segment.meanAnomalyAtEpoch);
            double meanMotion = gravParameter > 0.0 ? Math.Sqrt(gravParameter / (-a * a * a)) : 0.0;
            return CanReach(segment.meanAnomalyAtEpoch, e, a)
                && CanReach(segment.meanAnomalyAtEpoch + meanMotion * (segment.startUT - segment.epoch), e, a)
                && CanReach(segment.meanAnomalyAtEpoch + meanMotion * (segment.endUT - segment.epoch), e, a);
        }

        // The distance is |a| (e cosh H - 1) where e sinh H = M + H, so it is |a| (e + |M|) to within the
        // logarithm H.
        private static bool CanReach(double meanAnomaly, double e, double a)
            => meanAnomaly >= -MaxAngle * e && -a * (e + Math.Abs(meanAnomaly)) <= MaxReachMeters;

        private static bool IsAngle(double value) => Math.Abs(value) <= MaxAngle;
    }
}
