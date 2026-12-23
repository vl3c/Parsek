namespace Parsek
{
    /// <summary>
    /// How many ghosts may stand in a scene at once before no further rival's ghost is built. The player's
    /// own ghosts count and are never refused, so a scene full of them has no rivals. A rival's ghost that
    /// stands stays, also when the player's own fill the room behind it.
    /// </summary>
    internal sealed class RivalGhostRoom
    {
        /// <summary>Own and rivals' ghosts together. Set from spike S11's cost of one ghost.</summary>
        internal const int MaxGhosts = 32;

        private int left;

        /// <summary>Refused since <see cref="Begin"/>.</summary>
        internal int Refused { get; private set; }

        /// <summary>A new frame.</summary>
        /// <param name="built">The ghosts that stand or are being built, the player's own and the rivals'.</param>
        internal void Begin(int built)
        {
            left = MaxGhosts - built;
            Refused = 0;
        }

        /// <param name="counted">The ghost stands or is being built, so it has its place.</param>
        internal bool Take(bool counted)
        {
            if (counted)
                return true;
            if (left <= 0)
            {
                Refused++;
                return false;
            }
            left--;
            return true;
        }
    }
}
