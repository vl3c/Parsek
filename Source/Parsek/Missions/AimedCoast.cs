using System;
using System.Collections.Generic;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;

namespace Parsek
{
    /// <summary>
    /// A recording with some of its coasts replaced by others (<see cref="MoonBend"/>): the orbits there are
    /// the new ones, and the recorded samples there are put on them. Nothing else changes, and no section or
    /// sample is added or taken away: other stores name them by their number. The orbits are of the recorded
    /// path; whoever draws them turns them with the rest of it. Pure.
    /// </summary>
    internal static class AimedCoast
    {
        /// <summary>
        /// <paramref name="recorded"/> with <paramref name="coasts"/> in place of what they cover between
        /// <paramref name="fromUT"/> and <paramref name="toUT"/>. A coast is written in as many parts as there
        /// were orbits, each with the attitude of its own. The result is sorted by time.
        /// </summary>
        internal static List<OrbitSegment> Replace(
            IReadOnlyList<OrbitSegment> recorded, IReadOnlyList<OrbitSegment> coasts, double fromUT, double toUT)
        {
            var result = new List<OrbitSegment>();
            for (int i = 0; recorded != null && i < recorded.Count; i++)
                AddOutside(recorded[i], coasts, 0, result);
            for (int c = 0; c < coasts.Count; c++)
            {
                OrbitSegment coast = coasts[c];
                coast.startUT = Math.Max(coast.startUT, fromUT);
                coast.endUT = Math.Min(coast.endUT, toUT);
                if (!(coast.endUT > coast.startUT))
                    continue;
                var starts = new List<OrbitSegment>();
                for (int i = 0; recorded != null && i < recorded.Count; i++)
                    if (recorded[i].endUT > coast.startUT && recorded[i].startUT < coast.endUT)
                        starts.Add(recorded[i]);
                starts.SortCounted((a, b) => a.startUT.CompareTo(b.startUT));
                double from = coast.startUT;
                for (int i = 0; i < starts.Count || i == 0; i++)
                {
                    OrbitSegment part = coast;
                    part.startUT = from;
                    part.endUT = i + 1 < starts.Count ? Math.Max(from, starts[i + 1].startUT) : coast.endUT;
                    if (i < starts.Count)
                    {
                        part.orbitalFrameRotation = starts[i].orbitalFrameRotation;
                        part.angularVelocity = starts[i].angularVelocity;
                        part.isPredicted = starts[i].isPredicted;
                    }
                    from = part.endUT;
                    if (part.endUT > part.startUT)
                        result.Add(part);
                }
            }
            result.SortCounted((a, b) => a.startUT.CompareTo(b.startUT));
            return result;
        }

        private static void AddOutside(
            OrbitSegment segment, IReadOnlyList<OrbitSegment> coasts, int next, List<OrbitSegment> result)
        {
            for (int c = next; c < coasts.Count; c++)
            {
                if (coasts[c].endUT <= segment.startUT || coasts[c].startUT >= segment.endUT)
                    continue;
                OrbitSegment after = segment;
                after.startUT = coasts[c].endUT;
                segment.endUT = coasts[c].startUT;
                if (after.endUT > after.startUT)
                    AddOutside(after, coasts, c + 1, result);
                if (!(segment.endUT > segment.startUT))
                    return;
            }
            result.Add(segment);
        }

        /// <summary>The sections with the coasts in them; null when no section reaches one.</summary>
        internal static List<TrackSection> Replace(
            IReadOnlyList<TrackSection> recorded, IReadOnlyList<OrbitSegment> coasts, in BodyRotation planet,
            IReadOnlyList<double> jointUTs = null)
        {
            List<TrackSection> result = null;
            for (int i = 0; recorded != null && i < recorded.Count; i++)
            {
                TrackSection section = recorded[i];
                bool reaches = false;
                for (int c = 0; c < coasts.Count; c++)
                    reaches |= section.startUT < coasts[c].endUT + TrajectoryMath.EdgeHoleSeconds
                        && section.endUT > coasts[c].startUT - TrajectoryMath.EdgeHoleSeconds;
                if (!reaches || section.referenceFrame == ReferenceFrame.Relative)
                    continue;
                if (section.referenceFrame == ReferenceFrame.OrbitalCheckpoint)
                    section = section.WithLaunchOrbits(Replace(section.checkpoints, coasts, section.startUT, section.endUT));
                section.frames = Replace(section.frames, coasts, planet, jointUTs) ?? section.frames;
                result = result ?? new List<TrackSection>(recorded);
                result[i] = section;
            }
            return result;
        }

        /// <summary>The samples with those on a coast put onto it, over the ground the planet turns below it
        /// at their own time; null when there is none. A sample in the hole at an end of the coast
        /// (<see cref="TrajectoryMath.EdgeHoleSeconds"/>) is on it too: at the moon's edge the recorded place is
        /// where the ship no longer passes. Not one at the other end, <paramref name="jointUTs"/>: it belongs to what is
        /// flown there, which turns by itself.</summary>
        internal static List<TrajectoryPoint> Replace(
            IReadOnlyList<TrajectoryPoint> recorded, IReadOnlyList<OrbitSegment> coasts, in BodyRotation planet,
            IReadOnlyList<double> jointUTs = null)
        {
            List<TrajectoryPoint> result = null;
            for (int c = 0; recorded != null && c < coasts.Count; c++)
            {
                OrbitSegment coast = coasts[c];
                if (!BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                        coast, planet.GravParameter, out BallisticExtrapolator.TwoBodyOrbit orbit))
                    continue;
                // A coast in two pieces (MoonBend.TryAddSegments) has no hole between them.
                bool goesOn = false, wentBefore = false;
                for (int o = 0; o < coasts.Count; o++)
                {
                    goesOn |= o != c && coasts[o].startUT == coast.endUT;
                    wentBefore |= o != c && coasts[o].endUT == coast.startUT;
                }
                double from = coast.startUT - (wentBefore ? 0.0 : TrajectoryMath.EdgeHoleSeconds);
                double to = coast.endUT + (goesOn ? 0.0 : TrajectoryMath.EdgeHoleSeconds);
                for (int j = 0; j < (jointUTs?.Count ?? 0); j++)
                {
                    if (LoopPathTurn.IsAt(jointUTs[j], coast.startUT))
                        from = coast.startUT + LoopPathTurn.JustBeforeSeconds;
                    if (LoopPathTurn.IsAt(jointUTs[j], coast.endUT))
                        to = coast.endUT - LoopPathTurn.JustBeforeSeconds;
                }
                for (int i = 0; i < recorded.Count; i++)
                {
                    TrajectoryPoint p = recorded[i];
                    if (!(p.ut >= from) || !(p.ut <= to) || (goesOn && p.ut == to)
                        || !string.Equals(p.bodyName, coast.bodyName, StringComparison.Ordinal)
                        || !TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(
                            orbit.GetPositionAtUT(p.ut), planet, p.ut, out double lat, out double lon, out double alt))
                        continue;
                    p.latitude = lat;
                    p.longitude = lon;
                    p.altitude = alt;
                    result = result ?? new List<TrajectoryPoint>(recorded);
                    result[i] = p;
                }
            }
            return result;
        }
    }
}
