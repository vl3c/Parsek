using System;

namespace Parsek
{
    /// <summary>The PC's clock as it is, right or wrong. Only <see cref="RaceSync.GameTime"/> corrects it, around an end (design 6.5).</summary>
    internal sealed class RaceClock : IRaceClock
    {
        /// <summary>A test in which the end of the game passes does not wait for it.</summary>
        internal static TimeSpan AheadForTesting;

        public DateTime UtcNow => DateTime.UtcNow + AheadForTesting;
    }
}
