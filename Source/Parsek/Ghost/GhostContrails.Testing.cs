using System.Collections.Generic;

namespace Parsek
{
    // What the in-game category GhostContrails reads.
    internal sealed partial class GhostContrails
    {
        /// <summary>What the last driven frame did.</summary>
        internal static GhostContrailFrame LastFrameForTesting => instance != null ? instance.lastFrame : default;

        /// <summary>The nozzles a trail grows from now; a copy.</summary>
        internal static List<GhostContrailNozzle> GrowingForTesting()
            => instance != null ? new List<GhostContrailNozzle>(instance.growing) : new List<GhostContrailNozzle>();
    }
}
