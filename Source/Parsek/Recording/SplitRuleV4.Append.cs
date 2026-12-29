using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Split rule version 4, the later flight of a committed ship (docs/dev/design-split-rule-v4.md
    /// 5.4, "append, never fold"): the pure parts of the append. Which committed rows the append
    /// keeps whole, where the commit end of an old tip lies, whether the live copy's head is the
    /// committed data, and the one write of the link that touches trajectory data (the predicted
    /// part dropped). The commit side that cuts the live copy and wires the new piece is
    /// <c>TreeCommitService.AppendLaterFlightsOfVersion4Rows</c>.
    /// </summary>
    internal static partial class SplitRuleV4
    {
        /// <summary>How far past the commit end the live copy's recorded data must run to be a
        /// later flight (the flown-again evidence uses the same tolerance).</summary>
        internal const double LaterFlightToleranceSeconds = 0.001;

        /// <summary>A committed row the append keeps whole (5.4): any version-4 row, organized
        /// or still pending (a pending row held by a live copy is judged as it stands, its end
        /// a commit end, and the later flight is appended after it, 1.6).</summary>
        internal static bool AppendKeepsWhole(Recording committed)
            => committed != null && IsCausalVersion(committed.SplitRuleVersion);

        /// <summary>
        /// The commit end of an old tip (3.1, 5.4): its last flown instant, where the later
        /// flight starts. The recorded end the loop and route timing read
        /// (<see cref="PredictedEndingTakeover.ResolveRecordedEndUT"/>): the end itself when the
        /// row has no predicted tail, else the last real sample. NaN when the row holds no
        /// recorded time.
        /// </summary>
        internal static double CommitEndOf(Recording committed)
            => committed == null ? double.NaN : PredictedEndingTakeover.ResolveRecordedEndUT(committed);

        /// <summary>A later piece of the row's own chain (same <c>ChainId</c> and branch, a higher
        /// index) among <paramref name="rows"/>: the row is no path end, so a live copy that runs
        /// past it is not its later flight.</summary>
        internal static bool HasChainSuccessor(Recording rec, IEnumerable<Recording> rows)
        {
            if (rec == null || string.IsNullOrEmpty(rec.ChainId) || rows == null) return false;
            foreach (Recording o in rows)
                if (o != null && !ReferenceEquals(o, rec) && string.Equals(o.ChainId, rec.ChainId, StringComparison.Ordinal)
                    && o.ChainBranch == rec.ChainBranch && o.ChainIndex > rec.ChainIndex)
                    return true;
            return false;
        }

        /// <summary>
        /// Whether the live copy's data up to the commit end is the committed row's (5.4: the
        /// clone's copy of the committed data, which the append drops). Compares the flown points
        /// at or before <paramref name="commitEnd"/> (UT, position, body) and the track sections
        /// that start before it (bounds clipped at the commit end, environment, frame). The
        /// sample the resumed recorder takes at the commit end itself is no difference. Returns
        /// null when they are equal, else a short reason naming the first difference. Pure.
        /// </summary>
        internal static string LiveHeadMismatch(Recording committed, Recording live, double commitEnd)
        {
            if (committed == null || live == null) return "missing";
            const double eps = 1e-6;
            List<TrajectoryPoint> a = FlownPointsUntil(committed, commitEnd), b = FlownPointsUntil(live, commitEnd);
            if (b.Count == a.Count + 1 && b[a.Count].ut >= commitEnd - eps) b.RemoveAt(a.Count);
            if (a.Count != b.Count)
                return "points " + a.Count.ToString(CultureInfo.InvariantCulture) + "!=" + b.Count.ToString(CultureInfo.InvariantCulture);
            for (int i = 0; i < a.Count; i++)
                if (Math.Abs(a[i].ut - b[i].ut) > eps || Math.Abs(a[i].latitude - b[i].latitude) > eps
                    || Math.Abs(a[i].longitude - b[i].longitude) > eps || Math.Abs(a[i].altitude - b[i].altitude) > 1e-3
                    || !string.Equals(a[i].bodyName, b[i].bodyName, StringComparison.Ordinal))
                    return "point " + i.ToString(CultureInfo.InvariantCulture) + " at ut=" + a[i].ut.ToString("R", CultureInfo.InvariantCulture);
            List<TrackSection> sa = SectionsBefore(committed, commitEnd), sb = SectionsBefore(live, commitEnd);
            if (sa.Count != sb.Count)
                return "sections " + sa.Count.ToString(CultureInfo.InvariantCulture) + "!=" + sb.Count.ToString(CultureInfo.InvariantCulture);
            for (int i = 0; i < sa.Count; i++)
                if (Math.Abs(sa[i].startUT - sb[i].startUT) > eps
                    || Math.Abs(Math.Min(sa[i].endUT, commitEnd) - Math.Min(sb[i].endUT, commitEnd)) > eps
                    || sa[i].environment != sb[i].environment || sa[i].referenceFrame != sb[i].referenceFrame)
                    return "section " + i.ToString(CultureInfo.InvariantCulture) + " at ut=" + sa[i].startUT.ToString("R", CultureInfo.InvariantCulture);
            return null;
        }

        private static List<TrajectoryPoint> FlownPointsUntil(Recording rec, double until)
        {
            var result = new List<TrajectoryPoint>();
            if (rec.Points == null) return result;
            double predictedFrom = RecordingFinalizationCacheApplier.TryGetPredictedSectionStartUT(rec, out double ps)
                ? ps : double.PositiveInfinity;
            foreach (TrajectoryPoint p in rec.Points)
                if (p.ut <= until + 1e-6 && p.ut <= predictedFrom + 1e-6) result.Add(p);
            return result;
        }

        private static List<TrackSection> SectionsBefore(Recording rec, double until)
        {
            var result = new List<TrackSection>();
            if (rec.TrackSections == null) return result;
            foreach (TrackSection s in rec.TrackSections)
                if (s.startUT < until - 1e-6 && !RecordingFinalizationCacheApplier.IsPredictedSection(s)) result.Add(s);
            return result;
        }

        /// <summary>
        /// The link's one trajectory write on the old tip (5.4, THE PREDICTED PART): the
        /// predicted orbit segments after <paramref name="commitEnd"/> (a straddling one clipped
        /// there), the predicted descent sections with their points, the orbital checkpoint
        /// sections that hold only predicted checkpoints after the commit end, and an explicit
        /// end past the commit end (the predicted ending's UT; the row then ends at its last
        /// flown instant, the commit end the line reads). The flown data, the boundaries, the role
        /// and the terminal fields (state, orbit, predicted flag) stay. Returns what it removed,
        /// or null when the row had no predicted part.
        /// </summary>
        internal static string DropPredictedPartAtLink(Recording oldTip, double commitEnd)
        {
            if (oldTip == null || double.IsNaN(commitEnd) || double.IsInfinity(commitEnd)) return null;
            const double eps = 1e-6;
            int removedSegs = 0, clippedSegs = 0, removedCheckpointSections = 0;
            if (oldTip.OrbitSegments != null)
                for (int i = oldTip.OrbitSegments.Count - 1; i >= 0; i--)
                {
                    OrbitSegment seg = oldTip.OrbitSegments[i];
                    if (!seg.isPredicted || seg.endUT <= commitEnd + eps) continue;
                    if (seg.startUT < commitEnd - eps)
                    {
                        seg.endUT = commitEnd;
                        oldTip.OrbitSegments[i] = seg;
                        clippedSegs++;
                        continue;
                    }
                    oldTip.OrbitSegments.RemoveAt(i);
                    removedSegs++;
                }
            if (oldTip.TrackSections != null)
                for (int i = oldTip.TrackSections.Count - 1; i >= 0; i--)
                {
                    TrackSection s = oldTip.TrackSections[i];
                    if (s.startUT < commitEnd - eps || s.checkpoints == null || s.checkpoints.Count == 0
                        || (s.frames != null && s.frames.Count > 0) || (s.bodyFixedFrames != null && s.bodyFixedFrames.Count > 0))
                        continue;
                    bool allPredicted = true;
                    foreach (OrbitSegment c in s.checkpoints) allPredicted &= c.isPredicted;
                    if (!allPredicted) continue;
                    oldTip.TrackSections.RemoveAt(i);
                    removedCheckpointSections++;
                }
            int removedDescentPoints = RecordingFinalizationCacheApplier.RemovePredictedDescent(oldTip, "SplitRuleV4.Link");
            bool explicitEndClamped = false;
            if (!double.IsNaN(oldTip.ExplicitEndUT) && oldTip.ExplicitEndUT > commitEnd + eps)
            {
                oldTip.ExplicitEndUT = commitEnd;
                explicitEndClamped = true;
            }
            if (removedSegs == 0 && clippedSegs == 0 && removedCheckpointSections == 0 && removedDescentPoints == 0 && !explicitEndClamped)
                return null;
            oldTip.CachedStats = null;
            oldTip.CachedStatsPointCount = 0;
            oldTip.MarkFilesDirty();
            return string.Format(CultureInfo.InvariantCulture,
                "removedSegments={0} clippedSegments={1} removedCheckpointSections={2} removedDescentPoints={3} explicitEndClamped={4}",
                removedSegs, clippedSegs, removedCheckpointSections, removedDescentPoints, explicitEndClamped);
        }
    }
}
