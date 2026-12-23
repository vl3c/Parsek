namespace Parsek
{
    /// <summary>
    /// How many ghosts may stand in a scene at once before no further rival's ghost is built. The player's
    /// own ghosts count and are never refused, so a scene full of them has no rivals. A rival's ghost that
    /// stands stays, also when the player's own fill the room behind it.
    /// </summary>
    internal sealed class RivalGhostRoom
    {
        /// <summary>
        /// Own and rivals' ghosts together: about what fits in a frame at 60 frames a second, by spike S11
        /// (0.6 ms for a ship of 73 parts that is near the player, on the owner's PC).
        /// </summary>
        internal const int MaxGhosts = 24;

        /// <summary><see cref="MaxGhosts"/>, unless a test makes room beside a scene full of own ghosts.</summary>
        internal int Max { get; set; } = MaxGhosts;

        /// <summary>The places that what the rivals left behind never takes: a flight that is about to launch
        /// beside a field of parked rovers is seen.</summary>
        internal const int KeptForFlights = 8;

        private int left;

        /// <summary>Refused since <see cref="Begin"/>.</summary>
        internal int Refused { get; private set; }

        /// <summary>A new frame.</summary>
        /// <param name="built">The player's own ghosts that stand, and the rivals' that stand or are being built.</param>
        internal void Begin(int built)
        {
            left = Max - built;
            Refused = 0;
        }

        /// <param name="counted">The ghost stands or is being built, so it has its place.</param>
        /// <param name="leftover">The flight is over and this is what it left.</param>
        internal bool Take(bool counted, bool leftover = false)
        {
            if (counted)
                return true;
            if (left <= (leftover ? KeptForFlights : 0))
            {
                Refused++;
                return false;
            }
            left--;
            return true;
        }
    }
}
