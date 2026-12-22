using System;

namespace Parsek
{
    /// <summary>The PC's clock as it is, right or wrong: nothing corrects it (design 6.5).</summary>
    internal sealed class RaceClock : IRaceClock
    {
        public DateTime UtcNow => DateTime.UtcNow;
    }
}
