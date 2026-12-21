using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// What a tree commit is (<see cref="TreeCommitService.CommitTree"/>). It decides one thing:
    /// whether a copy of a committed tree (same id, another object) is read as a later flight of
    /// its committed ships (split rule version 4, design-split-rule-v4.md 5.4).
    /// </summary>
    internal enum TreeCommitKind
    {
        /// <summary>A flight: a new tree, the pending tree, or the live copy a restore or a
        /// resumed committed vessel flew on. A copy of a committed tree holding version-4 rows
        /// gets the later-flight append.</summary>
        Flight = 0,

        /// <summary>A deliberate rewrite of a committed ending: a deep clone of a committed tree
        /// whose ending the caller changed (a recovery of a predicted ending, owner ruling Q13;
        /// a predicted ending stock contradicted; a predicted touchdown stock deleted, P-STOCK /
        /// Q4d). No flight happened, so nothing is appended and no committed row is kept in
        /// place of the clone: the clone replaces the committed tree as under split rules 1 to 3.</summary>
        EndingRewrite = 1,
    }

    internal static partial class TreeCommitService
    {
        /// <summary>
        /// One link of the version-4 append (design 5.4), planned before the commit decides and
        /// written by <see cref="ApplyLaterFlightLinks"/> only once the commit is certain to go
        /// through, so a refused commit leaves the committed old tip as it was.
        /// </summary>
        internal sealed class LaterFlightLink
        {
            internal Recording OldTip;
            internal Recording Piece;
            internal double CommitEnd;
            /// <summary>The chain id the old tip takes when it was no chain piece yet (index 0);
            /// null when it already was one.</summary>
            internal string ChainIdForUnchainedOldTip;
        }

        /// <summary>
        /// Whether the commit of <paramref name="incoming"/> runs the version-4 later-flight
        /// append against <paramref name="committed"/> (design 5.4): only a copy of a committed
        /// tree (same id, another object) committed as a flight (<see cref="TreeCommitKind.Flight"/>)
        /// outside a Re-Fly session on that tree (5.3 governs a Re-Fly tree). An ending rewrite
        /// (<see cref="TreeCommitKind.EndingRewrite"/>) is never a later flight: its clone's
        /// predicted descent samples would read as flown data, and the kept committed row would
        /// make the rewrite a no-op duplicate. <paramref name="reason"/> names a refusal (null
        /// when it runs). Pure.
        /// </summary>
        internal static bool ShouldRunLaterFlightAppend(
            RecordingTree committed, RecordingTree incoming, TreeCommitKind kind,
            string activeReFlyTreeId, out string reason)
        {
            reason = null;
            if (committed == null || incoming == null || ReferenceEquals(committed, incoming))
                reason = "not-a-copy";
            else if (!string.Equals(committed.Id, incoming.Id, StringComparison.Ordinal))
                reason = "other-tree";
            else if (string.Equals(activeReFlyTreeId, incoming.Id, StringComparison.Ordinal))
                reason = "re-fly-session";
            else if (kind == TreeCommitKind.EndingRewrite)
                reason = "ending-rewrite";
            else if (kind != TreeCommitKind.Flight)
                reason = "unknown-kind";
            return reason == null;
        }

        /// <summary>
        /// Split rule version 4, a later flight of a committed ship (docs/dev/design-split-rule-v4.md
        /// 5.4, "append, never fold"). Runs at the commit of a live copy of
        /// <paramref name="committed"/> (<paramref name="incoming"/>: same tree id, another object;
        /// not a Re-Fly tree, which 5.3 governs), before the replace or union decision. For every
        /// recording id both trees hold whose committed row is version 4
        /// (<see cref="SplitRuleV4.AppendKeepsWhole"/>):
        /// <list type="bullet">
        ///   <item><description>the committed instance goes back into <paramref name="incoming"/>
        ///   in place of the live copy, so the commit keeps the committed row and never replaces
        ///   it with the clone;</description></item>
        ///   <item><description>when the live copy's recorded data runs past the row's commit end
        ///   (<see cref="SplitRuleV4.CommitEndOf"/>) and the row ends its chain, the live data from
        ///   the commit end on becomes a NEW recording (<see cref="CommittedListOptimizer.SplitLaterFlightOffLiveCopy"/>,
        ///   the optimizer split's bookkeeping for a second half), started through
        ///   <see cref="SplitRuleV4.StartAppendedPiece"/> (version 4, pending, no commit marker) and
        ///   appended to the old tip's chain (same chain id and branch, the next index); the clone's
        ///   copy of the committed data is dropped (a difference from the committed data Warns and
        ///   the committed rows are kept anyway);</description></item>
        ///   <item><description>the link (written later, by <see cref="ApplyLaterFlightLinks"/>)
        ///   writes the old tip in exactly the ways 5.4 lists: the
        ///   chain id and index 0 when it was no chain piece yet, the predicted part after the
        ///   commit end (<see cref="SplitRuleV4.DropPredictedPartAtLink"/>), and its derived crew
        ///   end states cleared so the next population reads it as a chain middle; the spawn
        ///   stamp moves at the pass (<see cref="RecordingOptimizer.MoveChainSpawnStampsToTip"/>).</description></item>
        /// </list>
        /// When the cut is refused the live copy stays (the version 1 to 3 path, Warn). One Info
        /// summary when anything was kept or appended. Returns the ids whose committed instance
        /// the incoming tree now holds (the commit keeps their content as it is). The old tip
        /// is not written here: the link's writes on it come back in <paramref name="links"/>,
        /// for <see cref="ApplyLaterFlightLinks"/> once the commit is certain to go through.
        /// A row kept whole comes back in <paramref name="liveLinks"/> with the child link its live
        /// copy holds, for <see cref="KeepLiveChildLinks"/> at the same point: a
        /// ship flown on in a recording of its own (a Tracking Station Fly) wrote that link only.
        /// Run only when <see cref="ShouldRunLaterFlightAppend"/> says so.
        /// </summary>
        internal static HashSet<string> AppendLaterFlightsOfVersion4Rows(
            RecordingTree committed, RecordingTree incoming, out List<LaterFlightLink> links,
            out Dictionary<string, string> liveLinks)
        {
            var kept = new HashSet<string>(StringComparer.Ordinal);
            links = new List<LaterFlightLink>();
            liveLinks = new Dictionary<string, string>(StringComparer.Ordinal);
            if (committed?.Recordings == null || incoming?.Recordings == null || ReferenceEquals(committed, incoming)
                || !string.Equals(committed.Id, incoming.Id, StringComparison.Ordinal))
                return kept;

            var ids = new List<string>(incoming.Recordings.Keys);
            ids.Sort(StringComparer.Ordinal);
            int appended = 0, keptWhole = 0, refused = 0, mismatched = 0, remnants = 0;
            foreach (string id in ids)
            {
                if (string.IsNullOrEmpty(id) || !committed.Recordings.TryGetValue(id, out Recording oldTip)) continue;
                Recording live = incoming.Recordings[id];
                if (live == null || oldTip == null || ReferenceEquals(live, oldTip) || !SplitRuleV4.AppendKeepsWhole(oldTip))
                    continue;

                double commitEnd = SplitRuleV4.CommitEndOf(oldTip);
                bool laterData = !double.IsNaN(commitEnd)
                    && TryGetLatestRecordedDataUT(live, out double liveLatest)
                    && liveLatest > commitEnd + SplitRuleV4.LaterFlightToleranceSeconds;
                // Only when the flight goes on in another recording (the live copy names a child
                // branch point): a copy that ends in its own stretch keeps it, whatever its length,
                // because that stretch may carry the ship's new ending.
                string remnant = laterData && !string.IsNullOrEmpty(live.ChildBranchPointId)
                    ? DescribeLaterFlightRemnant(live, commitEnd) : null;
                if (remnant != null)
                {
                    // Not a flight: the boundary sample a recorder flushes when a switch segment
                    // takes over at once (todo CHAIN-PIECE-ONE-POINT-REMNANT). A piece of it would
                    // be a zero-length chain piece; the row is kept whole and takes the child link.
                    laterData = false;
                    remnants++;
                    ParsekLog.Info("RecordingStore",
                        $"CommitTree: split rules v4 append for '{id}' (tree={committed.Id}): the live copy's data past " +
                        $"the commit end {commitEnd.ToString("R", CultureInfo.InvariantCulture)} is a remnant ({remnant}), " +
                        "not a later flight - dropped it and kept the committed row whole");
                }
                if (!laterData)
                {
                    if (!string.IsNullOrEmpty(live.ChildBranchPointId))
                        liveLinks[id] = live.ChildBranchPointId;
                    incoming.Recordings[id] = oldTip;
                    kept.Add(id);
                    keptWhole++;
                    continue;
                }
                if (SplitRuleV4.HasChainSuccessor(oldTip, committed.Recordings.Values))
                {
                    // Not its path's end: the live copy cannot have flown on from it. The committed
                    // row stays; the later data is not taken from a chain middle.
                    ParsekLog.Warn("RecordingStore",
                        $"CommitTree: split rules v4 append refused for '{id}' (tree={committed.Id}): the committed row " +
                        "has a chain successor, so its live copy's later data is not a later flight of it - kept the committed row");
                    incoming.Recordings[id] = oldTip;
                    kept.Add(id);
                    refused++;
                    continue;
                }
                string mismatch = SplitRuleV4.LiveHeadMismatch(oldTip, live, commitEnd);
                if (mismatch != null)
                {
                    mismatched++;
                    ParsekLog.Warn("RecordingStore",
                        $"CommitTree: split rules v4 append for '{id}' (tree={committed.Id}): the live copy's data up to the " +
                        $"commit end {commitEnd.ToString("R", CultureInfo.InvariantCulture)} differs from the committed row " +
                        $"({mismatch}) - kept the committed rows, appending from the commit end anyway");
                }

                Recording piece = CommittedListOptimizer.SplitLaterFlightOffLiveCopy(incoming, live, commitEnd);
                if (piece == null)
                {
                    refused++;
                    ParsekLog.Warn("RecordingStore",
                        $"CommitTree: split rules v4 append for '{id}' (tree={committed.Id}) could not cut the live copy at " +
                        $"the commit end {commitEnd.ToString("R", CultureInfo.InvariantCulture)} - the live copy replaces " +
                        "the committed row as under split rules 1 to 3");
                    continue;
                }

                // The link (5.4): chain fields on an old tip that was no chain piece yet; the new
                // piece is the chain's next index. The old tip itself is written only by
                // ApplyLaterFlightLinks, after the commit's replace / union decision.
                bool unchained = string.IsNullOrEmpty(oldTip.ChainId);
                piece.ChainId = unchained ? live.ChainId : oldTip.ChainId;
                piece.ChainBranch = oldTip.ChainBranch;
                piece.ChainIndex = (unchained ? 0 : oldTip.ChainIndex) + 1;
                piece.TreeId = incoming.Id;
                piece.SegmentRole = null;
                SplitRuleV4.StartAppendedPiece(piece);
                links.Add(new LaterFlightLink
                {
                    OldTip = oldTip,
                    Piece = piece,
                    CommitEnd = commitEnd,
                    ChainIdForUnchainedOldTip = unchained ? live.ChainId : null,
                });

                incoming.Recordings[id] = oldTip;
                incoming.Recordings[piece.RecordingId] = piece;
                kept.Add(id);
                appended++;
                ParsekLog.Info("RecordingStore",
                    $"CommitTree: split rules v4 append: later flight of '{id}' (tree={committed.Id}) appended as " +
                    $"'{piece.RecordingId}' chain={piece.ChainId}:{piece.ChainIndex.ToString(CultureInfo.InvariantCulture)} " +
                    $"from the commit end {commitEnd.ToString("R", CultureInfo.InvariantCulture)} " +
                    $"[{piece.StartUT.ToString("R", CultureInfo.InvariantCulture)},{piece.EndUT.ToString("R", CultureInfo.InvariantCulture)}]");
            }
            if (appended > 0)
                incoming.RebuildBackgroundMap();
            if (appended > 0 || keptWhole > 0 || refused > 0)
                ParsekLog.Info("RecordingStore",
                    $"CommitTree: split rules v4 append summary tree={committed.Id} appended={appended} " +
                    $"keptWhole={keptWhole} refused={refused} headMismatch={mismatched} remnantsDropped={remnants}");
            return kept;
        }

        /// <summary>
        /// Whether the live copy's data past <paramref name="commitEnd"/> is a remnant rather than
        /// a later flight: fewer than two distinct sample instants (flat points, section frames and
        /// body-fixed frames) and no non-predicted orbit stretch (an orbit segment or a section
        /// checkpoint) that covers time past the commit end. Such a stretch has no length to play;
        /// cut off as a chain piece it would be a one-point, zero-duration row. Returns a short
        /// description of the remnant, or null when the stretch is a flight (or there is none).
        /// Pure.
        /// </summary>
        internal static string DescribeLaterFlightRemnant(Recording live, double commitEnd)
        {
            if (live == null || double.IsNaN(commitEnd)) return null;
            double after = commitEnd + SplitRuleV4.LaterFlightToleranceSeconds;
            var instants = new HashSet<double>();
            if (live.Points != null)
                for (int i = 0; i < live.Points.Count; i++)
                    if (live.Points[i].ut > after) instants.Add(live.Points[i].ut);
            if (live.TrackSections != null)
                for (int s = 0; s < live.TrackSections.Count; s++)
                {
                    TrackSection section = live.TrackSections[s];
                    if (section.frames != null)
                        for (int i = 0; i < section.frames.Count; i++)
                            if (section.frames[i].ut > after) instants.Add(section.frames[i].ut);
                    if (section.bodyFixedFrames != null)
                        for (int i = 0; i < section.bodyFixedFrames.Count; i++)
                            if (section.bodyFixedFrames[i].ut > after) instants.Add(section.bodyFixedFrames[i].ut);
                    if (CoversTimePast(section.checkpoints, commitEnd))
                        return null;
                }
            if (instants.Count >= 2 || CoversTimePast(live.OrbitSegments, commitEnd))
                return null;
            return "samplesPastEnd=" + instants.Count.ToString(CultureInfo.InvariantCulture) + " orbitTimePastEnd=0";
        }

        private static bool CoversTimePast(List<OrbitSegment> segments, double commitEnd)
        {
            if (segments == null) return false;
            double tol = SplitRuleV4.LaterFlightToleranceSeconds;
            for (int i = 0; i < segments.Count; i++)
            {
                OrbitSegment seg = segments[i];
                if (seg.isPredicted || double.IsNaN(seg.startUT) || double.IsNaN(seg.endUT)) continue;
                double from = Math.Max(seg.startUT, commitEnd);
                if (seg.endUT > commitEnd + tol && seg.endUT - from > tol)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// The link's writes on each old tip (design 5.4), made once the commit of the appended
        /// tree is certain to go through: the chain id and index 0 on an old tip that was no
        /// chain piece yet, the predicted part after the commit end
        /// (<see cref="SplitRuleV4.DropPredictedPartAtLink"/>), and its derived crew end states
        /// cleared so the next population reads it as a chain middle. One Info summary when any
        /// link was written.
        /// </summary>
        internal static void ApplyLaterFlightLinks(List<LaterFlightLink> links, string treeId)
        {
            if (links == null || links.Count == 0) return;
            int written = 0, chained = 0, predictedDropped = 0, crewCleared = 0;
            for (int i = 0; i < links.Count; i++)
            {
                LaterFlightLink link = links[i];
                Recording oldTip = link?.OldTip;
                if (oldTip == null) continue;
                if (link.ChainIdForUnchainedOldTip != null && string.IsNullOrEmpty(oldTip.ChainId))
                {
                    oldTip.ChainId = link.ChainIdForUnchainedOldTip;
                    oldTip.ChainIndex = 0;
                    oldTip.MarkFilesDirty();
                    chained++;
                }
                string dropped = SplitRuleV4.DropPredictedPartAtLink(oldTip, link.CommitEnd);
                if (dropped != null) predictedDropped++;
                if (oldTip.CrewEndStates != null || oldTip.CrewEndStatesResolved)
                {
                    oldTip.CrewEndStates = null;
                    oldTip.CrewEndStatesResolved = false;
                    oldTip.MarkFilesDirty();
                    crewCleared++;
                }
                written++;
                ParsekLog.Verbose("RecordingStore",
                    $"CommitTree: split rules v4 link written on old tip '{oldTip.RecordingId}' (tree={treeId}) " +
                    $"next='{link.Piece?.RecordingId}' chain={oldTip.ChainId}:{oldTip.ChainIndex.ToString(CultureInfo.InvariantCulture)} " +
                    $"predictedPartDropped={(dropped ?? "none")}");
            }
            ParsekLog.Info("RecordingStore",
                $"CommitTree: split rules v4 links written tree={treeId} links={written.ToString(CultureInfo.InvariantCulture)} " +
                $"chained={chained.ToString(CultureInfo.InvariantCulture)} " +
                $"predictedPartsDropped={predictedDropped.ToString(CultureInfo.InvariantCulture)} " +
                $"crewEndStatesCleared={crewCleared.ToString(CultureInfo.InvariantCulture)}");
        }

        /// <summary>
        /// The link of a ship flown on in a recording of its own (design 5.4): each committed row the commit
        /// kept in place of its live copy takes the child link the live copy holds
        /// (<paramref name="liveLinks"/>: recording id to <see cref="Recording.ChildBranchPointId"/>),
        /// when that branch point is in <paramref name="tree"/>, the tree that stays committed, and
        /// names the row as a parent. A row with a later chain piece ends at that piece and is
        /// skipped, and so is a row that a supersede row names as replaced: its Re-Fly slot goes on in the
        /// recording that replaced it, and a link would lead the slot past that one, which can close it and
        /// delete its rewind point. Only the link is written: no file is marked dirty. Returns the links written.
        /// </summary>
        internal static int KeepLiveChildLinks(RecordingTree tree, Dictionary<string, string> liveLinks,
            IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            if (tree?.Recordings == null || tree.BranchPoints == null || liveLinks == null || liveLinks.Count == 0)
                return 0;
            var ic = CultureInfo.InvariantCulture;
            int written = 0;
            for (int b = 0; b < tree.BranchPoints.Count; b++)
            {
                BranchPoint bp = tree.BranchPoints[b];
                if (bp?.ParentRecordingIds == null || string.IsNullOrEmpty(bp.Id)) continue;
                for (int p = 0; p < bp.ParentRecordingIds.Count; p++)
                {
                    string id = bp.ParentRecordingIds[p];
                    if (string.IsNullOrEmpty(id) || !liveLinks.TryGetValue(id, out string link)
                        || !string.Equals(link, bp.Id, StringComparison.Ordinal)
                        || !tree.Recordings.TryGetValue(id, out Recording rec) || rec == null
                        || string.Equals(rec.ChildBranchPointId, bp.Id, StringComparison.Ordinal)
                        || SplitRuleV4.HasChainSuccessor(rec, tree.Recordings.Values))
                        continue;
                    if (RecordingOptimizer.IsSupersededForOptimizer(rec, supersedes))
                    {
                        ParsekLog.Info("RecordingStore",
                            $"CommitTree: kept rec={id} does not take its live copy's child link '{bp.Id}': " +
                            "a Re-Fly replaced the recording");
                        continue;
                    }
                    string old = rec.ChildBranchPointId;
                    rec.ChildBranchPointId = bp.Id;
                    written++;
                    ParsekLog.Verbose("RecordingStore",
                        $"CommitTree: kept rec={id} takes its live copy's child link '{bp.Id}' " +
                        $"type={bp.Type} ut={bp.UT.ToString("R", ic)} was={(string.IsNullOrEmpty(old) ? "none" : old)}");
                }
            }
            if (written > 0)
                ParsekLog.Info("RecordingStore",
                    $"CommitTree: tree={tree.Id} kept rows linked to the later flight={written.ToString(ic)}");
            return written;
        }
    }
}
