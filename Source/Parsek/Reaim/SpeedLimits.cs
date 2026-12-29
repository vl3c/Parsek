using System;
using System.Globalization;

namespace Parsek.Reaim
{
    /// <summary>
    /// The limits of loops and supply routes that are speeds (route-and-loop-rules.md, G9). They grow with the home planet:
    /// by how much faster a ship goes round it, low down, than round stock's Kerbin (owner, 2026-12-28). A default value
    /// has the numbers of the rules, which hold in the stock system and round a smaller home.
    /// </summary>
    internal readonly struct SpeedLimits
    {
        // Kerbin's own numbers: 3.5316e12 m3/s2 at a radius of 600 km.
        private const double StockGravParameter = 3.5316e12, StockRadius = 600000.0;
        // A home this near to stock's is stock's: planet packs round its numbers.
        private const double SameAsStock = 0.05;

        // How much more than stock's they are, as a share of them, so that a default value is stock's.
        private readonly double more;

        private SpeedLimits(double more)
        {
            this.more = more;
        }

        /// <summary>The limits of a game whose home planet has these numbers; stock's when they are not known. Pure.</summary>
        internal static SpeedLimits OfHome(double gravParameter, double radius)
        {
            double scale = Math.Sqrt(gravParameter / radius / (StockGravParameter / StockRadius));
            return new SpeedLimits(scale > 1.0 + SameAsStock && !double.IsInfinity(scale) ? scale - 1.0 : 0.0);
        }

        internal bool AreStock => more == 0.0;
        internal double Scale => 1.0 + more;

        /// <summary>What aiming a path may cost (owner, 2026-12-24 11:15).</summary>
        internal double Aiming => 100.0 * Scale;
        /// <summary>By how much the speeds at the corners of a clean launch may differ, together (owner, 2026-12-23 23:15).</summary>
        internal double CleanLaunch => 1000.0 * Scale;
        /// <summary>A burn this strong far from any planet is no correction that the aim of an arc makes up for: the corrections
        /// of recorded flights go up to 484 m/s, their big burns begin at 840.</summary>
        internal double KeptBurn => 700.0 * Scale;

        public override string ToString()
            => string.Format(CultureInfo.InvariantCulture, "{0:F2}x aiming={1:F0} keptBurn={2:F0} cleanLaunch={3:F0}", Scale, Aiming, KeptBurn, CleanLaunch);
    }
}
