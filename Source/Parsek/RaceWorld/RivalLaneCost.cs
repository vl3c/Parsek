using System;

namespace Parsek
{
    /// <summary>What the rival lane's frames cost, summed up over <see cref="PeriodSeconds"/> at a time.</summary>
    internal sealed class RivalLaneCost
    {
        internal const double PeriodSeconds = 10.0;

        private double since = double.NaN;
        private double sumMs;

        internal int Frames { get; private set; }
        internal double LongestMs { get; private set; }
        internal double MeanMs => Frames > 0 ? sumMs / Frames : 0.0;

        /// <summary>One frame.</summary>
        /// <param name="realSeconds">The clock that no time warp moves.</param>
        /// <returns>Whether a period is full: the caller reads the sums and calls <see cref="Restart"/>.</returns>
        internal bool Add(double ms, double realSeconds)
        {
            if (double.IsNaN(since))
                since = realSeconds;
            Frames++;
            sumMs += ms;
            LongestMs = Math.Max(LongestMs, ms);
            return realSeconds - since >= PeriodSeconds;
        }

        internal void Restart()
        {
            since = double.NaN;
            sumMs = 0.0;
            Frames = 0;
            LongestMs = 0.0;
        }
    }
}
