using System.Collections.Generic;

namespace Parsek
{
    /// <summary>Everything a rule may read of this PC's player.</summary>
    internal sealed class OwnFacts
    {
        internal IReadOnlyList<StandingRecording> Recordings = new StandingRecording[0];
        internal IReadOnlyList<StandingMilestone> Milestones = new StandingMilestone[0];
        internal IReadOnlyList<StandingFlag> Flags = new StandingFlag[0];
        internal IReadOnlyList<StandingLeftover> Leftovers = new StandingLeftover[0];
        /// <summary>Null while the flights are still being read.</summary>
        internal IReadOnlyList<ShipFacts> Ships;
        /// <summary>The names of the game's own worlds.</summary>
        internal IReadOnlyCollection<string> Worlds = new string[0];
    }
}
