using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>The live body's bare ground height.</summary>
    internal static class LiveGround
    {
        /// <summary>
        /// The height of the bare ground (PQS terrain, without placed buildings) at a spot,
        /// negative where it lies below the sea-level datum (basins of the Mun, Vall and Eeloo,
        /// every sea floor). Stock <c>CelestialBody.TerrainAltitude</c> answers 0 there unless
        /// <c>allowNegative</c> is passed, which put landed vessels in the air (todo
        /// SPAWN-BELOW-ZERO-ALTITUDE). Every reader that places something on the ground, or ends
        /// a fall on it, reads this; only a reader that asks "is this the sea" wants the clamped
        /// form. Kept out of line so callers JIT headless.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static double ReadAltitude(CelestialBody body, double latitude, double longitude)
        {
            return body.TerrainAltitude(latitude, longitude, true);
        }
    }
}
