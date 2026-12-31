using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>The ways over that ships on their way take from the path they were drawn on to the one their loop or route is
    /// built with now. It reads where the scene draws them, so the builder calls it through this seam.</summary>
    internal interface IPathCrossOvers
    {
        /// <summary>
        /// Lets the ships of <paramref name="units"/>, whose paths these are, go over from where <paramref name="before"/> draws
        /// them at <paramref name="liveUT"/>. <paramref name="members"/> are the rows to look at, <paramref name="rowBefore"/> gives
        /// the row a recording had then, -1 for none.
        /// </summary>
        void GoOverFrom(
            GhostPlaybackLogic.LoopUnitSet before, IReadOnlyList<Recording> rowsBefore, Func<string, int> rowBefore,
            GhostPlaybackLogic.LoopUnitSet units, IEnumerable<int> members, double liveUT);

        /// <summary>The way over of row <paramref name="index"/> goes on as it was saved in <paramref name="node"/>, where the ship is
        /// still on that launch.</summary>
        void TakeUpCrossOver(GhostPlaybackLogic.LoopUnitSet units, int index, ConfigNode node, double liveUT);
    }
}
