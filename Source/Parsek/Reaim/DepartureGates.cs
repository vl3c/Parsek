using System;

namespace Parsek.Reaim
{
    /// <summary>
    /// The gates a leg must pass to start at a turned SOI exit, read by the one-arc departure solve
    /// (OrbitDepartureTurn) and by the folded solve (OrbitArrivalTurn.Fold.cs), which stands below it:
    /// a type of their own keeps the two from depending on each other. Pure.
    /// </summary>
    internal static class DepartureGates
    {
        /// <summary>Above this latitude (from the launch body's equator) a departure v-infinity has
        /// no usable bearing: the solve would chase it from pass to pass. It is a conditioning
        /// limit only. The part of the direction a turn about the pole cannot give is reported as
        /// <c>ResidualDeg</c> and declines nothing (plan section 5).</summary>
        internal const double MaxVinfLatitudeDeg = 80.0;

        /// <summary>How far inside the recorded exit radius (as a fraction) the arc may read after
        /// the seam before the window declines: rounding only.</summary>
        internal const double OutsideRadiusMargin = 1e-6;

        private const double OutsideRadiusSampleFraction = 0.2;
        private const int OutsideRadiusSamples = 192;

        internal const string ReasonVinfLatitude = "departure-vinf-latitude";
        internal const string ReasonNotOutbound = "not-outbound";
        internal const string ReasonInsideExitRadius = "inside-exit-radius";

        // Closest sampled approach to the launch planet over the first fifth of the leg, over |rExit|;
        // the arc drawn at the sample's own time is the one measured (one arc: both the same conic and
        // a NaN fold).
        internal static double MinExitRatio(in BallisticExtrapolator.TwoBodyOrbit first,
            in BallisticExtrapolator.TwoBodyOrbit second, double foldUT, double departureUT, double tofSeconds,
            Func<double, Vector3d> launchPositionAtUT, double exitRadius)
        {
            double minRatio = double.PositiveInfinity;
            if (launchPositionAtUT == null)
                return minRatio;
            double span = OutsideRadiusSampleFraction * tofSeconds;
            for (int k = 1; k <= OutsideRadiusSamples; k++)
            {
                double t = departureUT + span * k / OutsideRadiusSamples;
                minRatio = Math.Min(minRatio,
                    ((t >= foldUT ? second : first).GetPositionAtUT(t).xzy - launchPositionAtUT(t)).magnitude / exitRadius);
            }
            return minRatio;
        }
    }
}
