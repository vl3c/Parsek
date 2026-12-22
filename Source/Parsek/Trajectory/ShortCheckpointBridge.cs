using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// The one short-checkpoint rule every map surface reads: an orbit checkpoint section the
    /// recorder writes when the vessel goes on rails for a moment between two other sections
    /// (0.66 s at Eve in lane V3L, between two Absolute sections) is a hand-off the recorded
    /// samples on both sides bridge, not a conic phase. The icon resolver places it from the
    /// flat samples (<c>GhostMapPlacementResolver.Plan</c>, todo MAP-ICON-STALE-FLIGHT-MESH-POSE),
    /// and the map chain and the trajectory polyline keep its conic out of their orbit cover so
    /// the traced line runs across it (todo MAP-LINE-SHORT-CHECKPOINT-STOCKCONIC-FLASH). A
    /// longer checkpoint, or one at either end of the recording, stays a conic phase. Pure.
    /// </summary>
    internal static class ShortCheckpointBridge
    {
        /// <summary>
        /// The longest stretch (recorded seconds, from the end of the section before an orbit
        /// checkpoint section to the start of the one after it) the flat samples bridge across
        /// that checkpoint (<see cref="IsShortCheckpointBridge"/>).
        /// </summary>
        internal const double MaxSeconds = 2.0;

        /// <summary>The slack (s) with which a segment counts as inside a checkpoint section's
        /// span (<see cref="IsBridgeSegment"/>): the checkpoint's segments carry the section's
        /// own bounds, copied, so this only absorbs rounding.</summary>
        internal const double SegmentContainmentSlackSeconds = 1e-3;

        /// <summary>
        /// PURE: is the orbit checkpoint section at <paramref name="sectionIdx"/> a short hand-off
        /// the flat samples place across, rather than a conic phase? True when it sits between two
        /// sections that are not orbit checkpoints and the stretch from the end of the one before
        /// to the start of the one after is at most <see cref="MaxSeconds"/>. The caller has
        /// already established that the section is an orbit checkpoint.
        /// </summary>
        internal static bool IsShortCheckpointBridge(List<TrackSection> sections, int sectionIdx)
        {
            if (sections == null || sectionIdx <= 0 || sectionIdx >= sections.Count - 1)
                return false;
            TrackSection before = sections[sectionIdx - 1];
            TrackSection after = sections[sectionIdx + 1];
            if (before.referenceFrame == ReferenceFrame.OrbitalCheckpoint
                || after.referenceFrame == ReferenceFrame.OrbitalCheckpoint)
                return false;
            double span = after.startUT - before.endUT;
            return !double.IsNaN(span) && span >= 0.0 && span <= MaxSeconds;
        }

        /// <summary>
        /// PURE: does <paramref name="segment"/> lie inside an orbit checkpoint section of
        /// <paramref name="sections"/> that <see cref="IsShortCheckpointBridge"/> calls a short
        /// hand-off? Such a segment is the on-rails moment's conic, which no map surface draws as
        /// a phase of its own. A segment reaching outside the section (a coalesced coast, a
        /// re-aimed transfer) is never one. False for null or empty sections.
        /// </summary>
        internal static bool IsBridgeSegment(OrbitSegment segment, List<TrackSection> sections)
        {
            if (sections == null || sections.Count < 3 || !(segment.endUT > segment.startUT))
                return false;
            for (int i = 1; i < sections.Count - 1; i++)
            {
                TrackSection s = sections[i];
                if (s.referenceFrame != ReferenceFrame.OrbitalCheckpoint)
                    continue;
                if (segment.startUT < s.startUT - SegmentContainmentSlackSeconds
                    || segment.endUT > s.endUT + SegmentContainmentSlackSeconds)
                    continue;
                if (IsShortCheckpointBridge(sections, i))
                    return true;
            }
            return false;
        }
    }
}
