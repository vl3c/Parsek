using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// A recording can leave a moment out where it goes over from samples to a recorded orbit or back: the
    /// recorder closes the one with its last physics frame and opens the other a few frames later. No section
    /// and no orbit holds that moment, and the flat points would hold the ship on its last sample over it, then
    /// let it jump by what it flew meanwhile (307 m in 0.18 s). The orbit beside the hole is flown on across it.
    /// A hole of more than <see cref="DebrisRelativePlaybackPolicy.SectionSeamMaxGapSeconds"/> is missing coverage
    /// and none of this rule's, and the orbit of a ship on the ground is a path through it. Pure.
    /// </summary>
    internal static class OrbitAcrossShortHole
    {
        /// <summary>The recorded orbit that carries <paramref name="traj"/> over the short hole at
        /// <paramref name="ut"/>, its span stretched over the hole, its index in the
        /// list it is from, and the section that holds it.</summary>
        internal static bool TryFind(IPlaybackTrajectory traj, double ut, out OrbitSegment orbit, out int orbitIndex, out int orbitSection)
            => TryFind(traj?.TrackSections, traj?.OrbitSegments, ut, out orbit, out orbitIndex, out orbitSection);

        /// <summary>The same over the recorded <paramref name="sections"/> with the <paramref name="orbits"/> the ship is
        /// drawn on: a launch that is turned or aimed again has its own, and the recorded one beside the hole can be a
        /// thousand km from them.</summary>
        internal static bool TryFind(List<TrackSection> sections, List<OrbitSegment> orbits, double ut,
            out OrbitSegment orbit, out int orbitIndex, out int orbitSection)
        {
            orbit = default(OrbitSegment);
            orbitIndex = orbitSection = -1;
            if (sections == null || orbits == null || orbits.Count == 0)
                return false;
            for (int i = 0; i + 1 < sections.Count; i++)
            {
                double from = sections[i].endUT, to = sections[i + 1].startUT;
                if (!(ut >= from && ut < to)
                    || to - from > DebrisRelativePlaybackPolicy.SectionSeamMaxGapSeconds + DebrisRelativeCoveragePrimitives.UtEpsilon)
                    continue;
                bool leaves = sections[i].referenceFrame == ReferenceFrame.OrbitalCheckpoint;
                if (!leaves && sections[i + 1].referenceFrame != ReferenceFrame.OrbitalCheckpoint
                    || IsOnSurface(sections[i]) || IsOnSurface(sections[i + 1])
                    || TrajectoryMath.FindTrackSectionForUT(sections, ut) >= 0)
                    return false;

                int beside = leaves ? LastEndingAt(orbits, from) : TrajectoryMath.FindOrbitSegmentIndex(orbits, to);
                int here = TrajectoryMath.FindOrbitSegmentIndex(orbits, ut);
                if (beside < 0 || here >= 0 && here != beside || !TrajectoryMath.HasUsableOrbitSegmentElements(orbits[beside]))
                    return false;
                orbit = orbits[beside];
                orbitIndex = beside;
                orbitSection = leaves ? i : i + 1;
                if (leaves)
                    orbit.endUT = to;
                else
                    orbit.startUT = from;
                return true;
            }
            return false;
        }

        private static int LastEndingAt(List<OrbitSegment> orbits, double ut)
        {
            for (int i = orbits.Count - 1; i >= 0; i--)
                if (System.Math.Abs(orbits[i].endUT - ut) <= DebrisRelativeCoveragePrimitives.UtEpsilon)
                    return i;
            return -1;
        }

        private static bool IsOnSurface(TrackSection section)
            => section.environment == SegmentEnvironment.SurfaceMobile
                || section.environment == SegmentEnvironment.SurfaceStationary;
    }
}
