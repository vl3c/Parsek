using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// The orbit elements a cached playback <c>Orbit</c> was built from. The flight orbit cache
    /// is keyed by committed index and segment index (<c>index * 10000 + segIdx</c>), and that key
    /// does not change when the segment under it does: a re-aimed loop member gets a new
    /// heliocentric segment every loop window at the same index. A cached orbit is only reused
    /// while the segment it is asked for carries the same elements, body and epoch; otherwise
    /// the window's ghost would be placed on the first window's conic (todo
    /// REAIM-STALE-ORBIT-CACHE-SEAM-JUMP).
    /// </summary>
    internal struct OrbitCacheElements
    {
        public double Inclination, Eccentricity, SemiMajorAxis;
        public double LongitudeOfAscendingNode, ArgumentOfPeriapsis;
        public double MeanAnomalyAtEpoch, Epoch;
        public string BodyName;

        internal static OrbitCacheElements From(OrbitSegment seg)
        {
            return new OrbitCacheElements
            {
                Inclination = seg.inclination,
                Eccentricity = seg.eccentricity,
                SemiMajorAxis = seg.semiMajorAxis,
                LongitudeOfAscendingNode = seg.longitudeOfAscendingNode,
                ArgumentOfPeriapsis = seg.argumentOfPeriapsis,
                MeanAnomalyAtEpoch = seg.meanAnomalyAtEpoch,
                Epoch = seg.epoch,
                BodyName = seg.bodyName,
            };
        }

        // Exact compare: a segment replayed unchanged carries bit-identical doubles, and any
        // other difference means another conic.
        internal bool Matches(OrbitSegment seg)
        {
            return Inclination == seg.inclination
                && Eccentricity == seg.eccentricity
                && SemiMajorAxis == seg.semiMajorAxis
                && LongitudeOfAscendingNode == seg.longitudeOfAscendingNode
                && ArgumentOfPeriapsis == seg.argumentOfPeriapsis
                && MeanAnomalyAtEpoch == seg.meanAnomalyAtEpoch
                && Epoch == seg.epoch
                && string.Equals(BodyName, seg.bodyName, System.StringComparison.Ordinal);
        }

        /// <summary>
        /// Whether the orbit cached under <paramref name="cacheKey"/> was built from
        /// <paramref name="seg"/>'s elements. An entry with no recorded source is not current.
        /// </summary>
        internal static bool IsCurrent(
            Dictionary<long, OrbitCacheElements> sources, long cacheKey, OrbitSegment seg)
        {
            return sources != null
                && sources.TryGetValue(cacheKey, out OrbitCacheElements stored)
                && stored.Matches(seg);
        }
    }
}
