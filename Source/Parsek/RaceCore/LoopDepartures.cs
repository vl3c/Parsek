using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// What is known of the launches of a flight whose ships do not always leave: which ones stayed home, and whether more are
    /// to come. A launch that has not left is told for as long as its game sends ships; from the share on that finds it
    /// waiting, none is told until one leaves again. Why it waits is nobody's to know (design 4.3), and there is no word for it
    /// here. Pure.
    /// </summary>
    internal sealed class LoopDepartures
    {
        private readonly List<KeyValuePair<double, double>> home = new List<KeyValuePair<double, double>>(); // from, until

        internal LoopDepartures(bool sendsOn) { SendsOn = sendsOn; }

        internal bool SendsOn { get; }

        /// <summary>No ship left from <paramref name="firstUT"/> to <paramref name="lastUT"/>.</summary>
        /// <param name="withinSeconds">How far from it another plan may have the same launch.</param>
        internal void Add(double firstUT, double lastUT, double withinSeconds) => home.Add(new KeyValuePair<double, double>(firstUT - withinSeconds, lastUT + withinSeconds));

        /// <summary>The row with the launches that left or may leave; the same one when that is all of them, null for none.</summary>
        internal StandingLoop Without(StandingLoop row, double nowUT)
        {
            if (row == null || !row.IsListed || !row.Launches.Exists(StaysHome))
                return row;
            StandingLoop left = LoopLaunches.CopyWithout(row, StaysHome);
            return left.IsListed ? left : null;

            bool StaysHome(StandingLoopLaunch launch)
                => !SendsOn && launch.UT > nowUT || home.Exists(h => launch.UT >= h.Key && launch.UT <= h.Value);
        }
    }
}
