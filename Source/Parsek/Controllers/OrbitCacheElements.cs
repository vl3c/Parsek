namespace Parsek
{
    /// <summary>
    /// The orbit elements a kept playback <c>Orbit</c> was built from (<see cref="FlightOrbitCache"/>). A segment's
    /// place in its recording does not tell its orbit: a re-aimed loop member gets a new heliocentric segment every
    /// loop window at the same index (todo REAIM-STALE-ORBIT-CACHE-SEAM-JUMP).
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
    }
}
