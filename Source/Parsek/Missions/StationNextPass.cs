using System;

namespace Parsek
{
    /// <summary>The first pass of a station from an instant on, for a ship that stands on the ground until then
    /// (<see cref="GroundWaitLaunch"/>, <see cref="TurnedStationsLaunch"/>). It keeps what it found: the launches of a flight
    /// ask for the same passes in order. Answers are pure.</summary>
    internal sealed class StationNextPass
    {
        // Passes looked at for one launch; without a good one among them the launch is left out.
        private const int PassesPerLaunch = 4096;

        private readonly StationOverhead passes;
        // The last pass found, for every instant from `soughtFrom` up to it.
        private double soughtFrom = double.NaN;
        private double foundAt = double.NaN;
        // Passes looked at in a row without a good one, so that the next launch does not ask them again.
        private long emptyFrom, emptyTo;

        internal StationNextPass(StationOverhead passes)
        {
            this.passes = passes;
        }

        /// <summary>The first pass at or after <paramref name="from"/>, in seconds after the recorded one.</summary>
        internal bool TryFind(double from, out double arrives)
        {
            if (from >= soughtFrom && from <= foundAt)
            {
                arrives = foundAt;
                return true;
            }
            long first = (long)Math.Floor((from + passes.BiasSeconds) / passes.PeriodSeconds);
            if (first < emptyFrom || first > emptyTo)
                emptyFrom = emptyTo = first;
            for (long k = emptyTo; k < first + PassesPerLaunch; k++)
            {
                if (!passes.TryReadExactPass(k, out arrives))
                {
                    if (k == emptyTo)
                        emptyTo++;
                    continue;
                }
                if (arrives < from)
                {
                    emptyFrom = emptyTo = k + 1;
                    continue;
                }
                soughtFrom = from;
                foundAt = arrives;
                return true;
            }
            arrives = double.NaN;
            return false;
        }
    }
}
