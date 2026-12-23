using System;
using System.Collections.Generic;

namespace Parsek.Reaim
{
    internal sealed partial class ReaimPlaybackResolver
    {
        /// <summary>
        /// True when <paramref name="recordedUT"/> is an instant where a window built for
        /// <paramref name="memberId"/> goes from one orbit to the next around the same body, as a
        /// folded transfer does (docs/dev/plans/plan-reaim-transfer-plane.md). A map orbit applied up
        /// to that instant ends there: the recorded coast around it says nothing about the drawn arc
        /// (<c>GhostMapPresence.TryGetVisibleOrbitBoundsForGhostVessel</c>). Two pieces of one orbit that
        /// touch (a flown coast and its predicted rest) are not a change: the line runs on over them.
        /// Reads built windows only.
        /// </summary>
        internal bool IsBuiltOrbitChange(string memberId, double recordedUT)
        {
            const double toleranceSeconds = 1.0e-3; // the seed match of the stored-window expansion
            if (string.IsNullOrEmpty(memberId))
                return false;
            foreach (KeyValuePair<(string memberId, ulong digest, long window), CacheEntry> kvp in cacheByKey)
            {
                List<OrbitSegment> segs = kvp.Key.memberId == memberId ? kvp.Value.Segments : null;
                for (int i = 1; segs != null && i < segs.Count; i++)
                    if (Math.Abs(segs[i].startUT - recordedUT) <= toleranceSeconds
                        && segs[i - 1].endUT == segs[i].startUT
                        && segs[i - 1].bodyName == segs[i].bodyName
                        && !TrajectoryMath.AreOrbitSegmentsEquivalentForMapDisplay(segs[i - 1], segs[i]))
                        return true;
            }
            return false;
        }
    }
}
