using System;

namespace Parsek.Reaim
{
    /// <summary>
    /// The smallest distance between a leg and a planet over evenly spaced instants, without reading them all. Each
    /// instant costs two Kepler solves, and one launch of a slow planet asks for thousands of legs. Neither side can move
    /// faster than at its lowest point, so from one distance on none of the next instants can be nearer than the smallest
    /// one so far until enough time has passed, and those are left out. The answer is the same to the last bit as over all
    /// of them. Pure.
    /// </summary>
    internal static class ClosestSample
    {
        // Room for the rounding of the positions, which is metres, and of the speeds.
        private const double SpeedRoom = 1.001, DistanceRoom = 0.001;

        /// <summary>Test-only: reads every instant.</summary>
        internal static bool ReadsAllForTesting;

        /// <summary>
        /// The smallest distance over <paramref name="radius"/> at the instants <paramref name="fromUT"/> +
        /// <paramref name="span"/> * k / <paramref name="samples"/>, k from <paramref name="firstK"/> on for that many;
        /// infinite with no planet to measure to. The leg is <paramref name="first"/> before
        /// <paramref name="foldUT"/> and <paramref name="second"/> from then on (NaN: second throughout).
        /// <paramref name="planetPos"/> and <paramref name="planetVel"/> are the planet's state round the same parent at
        /// any one instant.
        /// </summary>
        internal static double MinRatio(
            in BallisticExtrapolator.TwoBodyOrbit first, in BallisticExtrapolator.TwoBodyOrbit second, double foldUT,
            Func<double, Vector3d> planetAtUT, double mu, Vector3d planetPos, Vector3d planetVel,
            double fromUT, double span, int firstK, int samples, double radius)
        {
            double min = double.PositiveInfinity;
            if (planetAtUT == null)
                return min;
            double untilUT = fromUT + span * (firstK + samples) / samples;
            double speed = TopSpeed(second, fromUT, untilUT);
            if (fromUT < foldUT)
                speed = Math.Max(speed, TopSpeed(first, fromUT, untilUT));
            speed = SpeedRoom * (speed + TopSpeed(planetPos, planetVel, mu));
            // False on NaN: then nothing is left out.
            bool mayLeaveOut = !NearlyOpen(first) && !NearlyOpen(second) && speed > 0.0 && !double.IsInfinity(speed) && radius > 0.0 && span > 0.0 && !ReadsAllForTesting;
            int last = firstK + samples - 1;
            // The nearest one is most often the last, so that is asked first.
            if (mayLeaveOut)
            {
                double ratio = RatioAt(last, first, second, foldUT, planetAtUT, fromUT, span, samples, radius);
                if (ratio < min) // not a NaN, which nothing after it would be smaller than
                    min = ratio;
            }
            for (int k = firstK; k <= last;)
            {
                double ratio = RatioAt(k, first, second, foldUT, planetAtUT, fromUT, span, samples, radius);
                if (ratio < min)
                    min = ratio;
                double leftOut = mayLeaveOut
                    ? Math.Floor((ratio - min - DistanceRoom) * radius / speed / (span / samples)) : 0.0;
                k += leftOut >= 1.0 ? (int)Math.Min(leftOut, samples) : 1;
            }
            return min;
        }

        /// <summary>
        /// The first of the instants <paramref name="fromUT"/> + <paramref name="span"/> * i / <paramref name="samples"/>, i from
        /// 1 on, at which <paramref name="distanceAtUT"/> is at most <paramref name="radius"/>; NaN when there is none. The
        /// instants by which the two cannot have come that near at <paramref name="topSpeed"/>, the most their distance changes
        /// in a second, are not read. An infinite or NaN speed leaves none out. Pure.
        /// </summary>
        internal static double FirstInside(Func<double, double> distanceAtUT, double topSpeed, double radius, double fromUT, double span, int samples)
        {
            for (int i = 1; i <= samples; i++)
            {
                double t = fromUT + span * i / samples, distance = distanceAtUT(t);
                if (distance <= radius)
                    return t;
                // A thousandth of the distance is room for the rounding of the positions.
                double tooFar = ReadsAllForTesting ? 0.0 : Math.Floor((0.999 * distance - radius) / topSpeed / (span / samples));
                if (tooFar >= 1.0)
                    i += (int)Math.Min(tooFar, samples);
            }
            return double.NaN;
        }

        /// <summary>The speed of an orbit at its lowest point. Infinite next to a parabola, where the computed places jump by
        /// more than any speed allows. Pure.</summary>
        internal static double TopSpeed(double semiMajorAxis, double eccentricity, double meanMotion)
            => Math.Abs(eccentricity - 1.0) < 1e-5 ? double.PositiveInfinity
                : Math.Abs(semiMajorAxis) * meanMotion * Math.Sqrt((1.0 + eccentricity) / Math.Abs(1.0 - eccentricity));

        // At the edge between a closed and an open orbit the computed places jump by more than any speed allows.
        private static bool NearlyOpen(in BallisticExtrapolator.TwoBodyOrbit o) => Math.Abs(o.Eccentricity - 1.0) < 1e-5;

        private static double RatioAt(
            int k, in BallisticExtrapolator.TwoBodyOrbit first, in BallisticExtrapolator.TwoBodyOrbit second, double foldUT,
            Func<double, Vector3d> planetAtUT, double fromUT, double span, int samples, double radius)
        {
            double t = fromUT + span * k / samples;
            return ((t < foldUT ? first : second).GetPositionAtUT(t).xzy - planetAtUT(t)).magnitude / radius;
        }

        // The highest speed of an orbit between two instants: at the lower one of the two, or at the lowest point of the
        // orbit where that lies between them.
        private static double TopSpeed(in BallisticExtrapolator.TwoBodyOrbit o, double fromUT, double untilUT)
        {
            double mean = o.GetMeanAnomalyAtUT(fromUT), swept = o.GetMeanMotion() * (untilUT - fromUT);
            double toLowest = mean < 0.0 || !o.IsElliptic ? -mean : 2.0 * Math.PI - mean;
            double lowest = o.SemiMajorAxis * (1.0 - o.Eccentricity);
            if (!(toLowest >= 0.0 && toLowest <= swept) && mean != 0.0)
                lowest = Math.Max(lowest, Math.Min(o.GetPositionAtUT(fromUT).magnitude, o.GetPositionAtUT(untilUT).magnitude));
            return Math.Sqrt(o.GravitationalParameter * (2.0 / lowest - 1.0 / o.SemiMajorAxis));
        }

        // The same over a planet's whole round: mu (1 + e) / h.
        private static double TopSpeed(Vector3d pos, Vector3d vel, double mu)
        {
            Vector3d h = Vector3d.Cross(pos, vel);
            double ecc = (Vector3d.Cross(vel, h) / mu - pos / pos.magnitude).magnitude;
            return mu * (1.0 + ecc) / h.magnitude;
        }
    }
}
