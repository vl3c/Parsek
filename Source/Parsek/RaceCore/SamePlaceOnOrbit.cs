using System;

namespace Parsek
{
    /// <summary>
    /// Whether two orbits of one planet are the same to the eye. Not angle by angle: where an orbit is nearly a circle its low
    /// point goes round with every shake, where it lies on the equator its node does, and both leave the ship where it was.
    /// Compared are the size, the plane, the ellipse in space and the place on it at the epoch. Pure.
    /// </summary>
    internal static class SamePlaceOnOrbit
    {
        /// <param name="ofOrbit">How much the size, as a share of it, and the shape (the eccentricity, drawn as an arrow to the low
        /// point) may differ.</param>
        /// <param name="degrees">How much the plane and the place at the epoch may, seen from the planet.</param>
        internal static bool IsSame(OrbitSegment a, OrbitSegment b, double ofOrbit, double degrees, double epochSeconds)
        {
            if (a.bodyName != b.bodyName || !(Math.Abs(a.epoch - b.epoch) <= epochSeconds)
                || !(Math.Abs(a.semiMajorAxis - b.semiMajorAxis) <= ofOrbit * Math.Min(Math.Abs(a.semiMajorAxis), Math.Abs(b.semiMajorAxis))))
                return false;
            double off = degrees * Rad;
            double[] planeA, lowA, placeA, planeB, lowB, placeB;
            Read(a, out planeA, out lowA, out placeA);
            Read(b, out planeB, out lowB, out placeB);
            return Apart(planeA, planeB) <= off && Apart(lowA, lowB) <= ofOrbit && Apart(placeA, placeB) <= off * Math.Min(Length(placeA), Length(placeB));
        }

        private const double Rad = Math.PI / 180.0;

        // The place is in semi-major axes.
        private static void Read(OrbitSegment o, out double[] plane, out double[] low, out double[] place)
        {
            double sinI = Math.Sin(o.inclination * Rad), cosI = Math.Cos(o.inclination * Rad);
            double sinN = Math.Sin(o.longitudeOfAscendingNode * Rad), cosN = Math.Cos(o.longitudeOfAscendingNode * Rad);
            double sinP = Math.Sin(o.argumentOfPeriapsis * Rad), cosP = Math.Cos(o.argumentOfPeriapsis * Rad);
            double[] toLow = { cosN * cosP - sinN * sinP * cosI, sinN * cosP + cosN * sinP * cosI, sinP * sinI };
            double[] ahead = { -cosN * sinP - sinN * cosP * cosI, -sinN * sinP + cosN * cosP * cosI, cosP * sinI };
            plane = new[] { sinN * sinI, -cosN * sinI, cosI };
            double e = o.eccentricity, x, y;
            if (e < 1.0)
            {
                double at = Elliptic(Math.IEEERemainder(o.meanAnomalyAtEpoch, 2.0 * Math.PI), e);
                x = Math.Cos(at) - e;
                y = Math.Sqrt(1.0 - e * e) * Math.Sin(at);
            }
            else
            {
                double at = Hyperbolic(o.meanAnomalyAtEpoch, e);
                x = e - Math.Cosh(at);
                y = Math.Sqrt(e * e - 1.0) * Math.Sinh(at);
            }
            low = new[] { e * toLow[0], e * toLow[1], e * toLow[2] };
            place = new[] { x * toLow[0] + y * ahead[0], x * toLow[1] + y * ahead[1], x * toLow[2] + y * ahead[2] };
        }

        // Halving: always ends, whatever a file says. From -pi to pi the mean anomaly grows with the eccentric one.
        private static double Elliptic(double mean, double e)
        {
            double from = -Math.PI - 1e-9, to = Math.PI + 1e-9;
            for (int i = 0; i < Halvings; i++)
            {
                double at = 0.5 * (from + to);
                if (at - e * Math.Sin(at) < mean)
                    from = at;
                else
                    to = at;
            }
            return 0.5 * (from + to);
        }

        private static double Hyperbolic(double mean, double e)
        {
            double most = 1.0;
            while (most < 700.0 && e * Math.Sinh(most) - most < Math.Abs(mean))
                most *= 2.0;
            double from = -most, to = most;
            for (int i = 0; i < Halvings; i++)
            {
                double at = 0.5 * (from + to);
                if (e * Math.Sinh(at) - at < mean)
                    from = at;
                else
                    to = at;
            }
            return 0.5 * (from + to);
        }

        private const int Halvings = 60;

        private static double Length(double[] v) => Math.Sqrt(v[0] * v[0] + v[1] * v[1] + v[2] * v[2]);

        private static double Apart(double[] a, double[] b) => Length(new[] { a[0] - b[0], a[1] - b[1], a[2] - b[2] });
    }
}
