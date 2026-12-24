using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Which of the crafts the rivals left behind are close enough to the player to have their files opened. A
    /// flight under way is opened wherever it is; what flights left adds up over a career, and most of it is
    /// never flown to.
    /// </summary>
    internal sealed class RivalLeftoverRange
    {
        /// <summary>A ghost has a mesh from <see cref="DistanceThresholds.GhostFlight.LoopSimplifiedMeters"/> on; the
        /// rest is the way a craft goes while the files are read.</summary>
        internal const double OpenMeters = DistanceThresholds.GhostFlight.LoopSimplifiedMeters + 30000.0;
        internal const double TickSeconds = 0.5;

        private readonly HashSet<RivalFlight> near = new HashSet<RivalFlight>();
        private double nextTick = double.NegativeInfinity;

        internal bool IsNear(RivalFlight flight) => near.Contains(flight);

        /// <summary>Once a frame; it looks every <see cref="TickSeconds"/>.</summary>
        /// <param name="realSeconds">The clock that no time warp moves.</param>
        /// <param name="distanceOf">How far a leftover is from the player, NaN when it cannot be said.</param>
        internal void Tick(IReadOnlyList<RivalFlight> flights, double ut, double realSeconds, Func<RivalFlight, double, double> distanceOf)
        {
            if (realSeconds < nextTick)
                return;
            nextTick = realSeconds + TickSeconds;
            near.Clear();
            for (int i = 0; i < flights.Count; i++)
                try
                {
                    if (!flights[i].HasPayload && flights[i].Playable && flights[i].IsLeftoverAt(ut) && distanceOf(flights[i], ut) <= OpenMeters)
                        near.Add(flights[i]);
                }
                catch (Exception ex)
                {
                    // Far away then; the others go on.
                    ParsekLog.WarnRateLimited(RivalFlight.LogTag, "range-failed-" + flights[i].RecordingId, "distance threw player="
                        + flights[i].Header.PlayerId + " rec=" + flights[i].Header.RecordingId + " " + ParsekLog.DescribeException(ex), 60.0);
                }
        }
    }
}
