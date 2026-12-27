using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// A looped ship that flies a little faster or slower on its way, so that it meets its station: from <see cref="FromUT"/> to <see cref="UntilUT"/> it gains <see cref="Seconds"/> on its clock, less than 0 for one
    /// that falls behind, slowly at first and at the end. It keeps them until another such stretch takes them back.
    /// </summary>
    internal struct StationHurry
    {
        internal double Seconds, FromUT, UntilUT;

        // The most that Eased rises by for one.
        private const double PeakSlope = 1.5;
        // No station is waited for so long: a day of the Earth.
        private const double MostSeconds = 86400.0;

        /// <summary>Its clock always goes on, at a twentieth of the speed at least.</summary>
        internal bool IsFlown => Math.Abs(Seconds) <= MostSeconds && UntilUT > FromUT && PeakSlope * Math.Abs(Seconds) <= 0.95 * (UntilUT - FromUT);

        /// <summary>From 0 to 1, slowly at both ends: the step the game brings its ships to a station with.</summary>
        internal static double Eased(double x) => !(x > 0.0) ? 0.0 : x >= 1.0 ? 1.0 : x * x * (3.0 - 2.0 * x);

        /// <summary>How far the ship is ahead of its clock at a date.</summary>
        internal static double At(List<StationHurry> of, double ut)
        {
            double ahead = 0.0;
            for (int i = 0; of != null && i < of.Count; i++)
                ahead += of[i].Seconds * Eased((ut - of[i].FromUT) / (of[i].UntilUT - of[i].FromUT));
            return ahead;
        }

        /// <summary>The largest error of a place that is asked for every <paramref name="step"/> seconds and is on the line
        /// between, as a time.</summary>
        internal double Curves(double step) => 6.0 * Math.Abs(Seconds) / ((UntilUT - FromUT) * (UntilUT - FromUT)) * step * step / 8.0;

        /// <summary>The date at which the ship is where it would be at <paramref name="clockUT"/> without any.</summary>
        internal static double WhenAt(List<StationHurry> of, double clockUT)
        {
            if (of == null || of.Count == 0)
                return clockUT;
            double most = 0.0;
            foreach (StationHurry hurry in of)
                most += Math.Abs(hurry.Seconds);
            double low = clockUT - most, high = clockUT + most;
            // Exact where nothing is gained any more, which is nearly everywhere.
            double at = clockUT - At(of, low);
            if (at + At(of, at) == clockUT)
                return at;
            while (high - low > 1e-7)
            {
                double middle = 0.5 * (low + high);
                if (middle <= low || middle >= high)
                    break;
                if (middle + At(of, middle) < clockUT) low = middle; else high = middle;
            }
            return 0.5 * (low + high);
        }
    }
}
