using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    internal static partial class TreeCommitService
    {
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
        ///   <item><description>the link writes the old tip in exactly the ways 5.4 lists: the
        ///   chain id and index 0 when it was no chain piece yet, the predicted part after the
        ///   commit end (<see cref="SplitRuleV4.DropPredictedPartAtLink"/>), and its derived crew
        ///   end states cleared so the next population reads it as a chain middle; the spawn
        ///   stamp moves at the pass (<see cref="RecordingOptimizer.MoveChainSpawnStampsToTip"/>).</description></item>
        /// </list>
        /// When the cut is refused the live copy stays (the version 1 to 3 path, Warn). One Info
        /// summary when anything was kept or appended. Returns the ids whose committed instance
        /// the incoming tree now holds (the commit keeps their content as it is).
        /// </summary>
        internal static HashSet<string> AppendLaterFlightsOfVersion4Rows(RecordingTree committed, RecordingTree incoming)
        {
            var kept = new HashSet<string>(StringComparer.Ordinal);
            if (committed?.Recordings == null || incoming?.Recordings == null || ReferenceEquals(committed, incoming)
                || !string.Equals(committed.Id, incoming.Id, StringComparison.Ordinal))
                return kept;

            var ids = new List<string>(incoming.Recordings.Keys);
            ids.Sort(StringComparer.Ordinal);
            int appended = 0, keptWhole = 0, refused = 0, mismatched = 0, linked = 0;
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
                if (!laterData)
                {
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
                // piece is the chain's next index.
                if (string.IsNullOrEmpty(oldTip.ChainId))
                {
                    oldTip.ChainId = live.ChainId;
                    oldTip.ChainIndex = 0;
                    oldTip.MarkFilesDirty();
                }
                piece.ChainId = oldTip.ChainId;
                piece.ChainBranch = oldTip.ChainBranch;
                piece.ChainIndex = oldTip.ChainIndex + 1;
                piece.TreeId = incoming.Id;
                piece.SegmentRole = null;
                SplitRuleV4.StartAppendedPiece(piece);
                string dropped = SplitRuleV4.DropPredictedPartAtLink(oldTip, commitEnd);
                if (oldTip.CrewEndStates != null || oldTip.CrewEndStatesResolved)
                {
                    oldTip.CrewEndStates = null;
                    oldTip.CrewEndStatesResolved = false;
                    oldTip.MarkFilesDirty();
                }

                incoming.Recordings[id] = oldTip;
                incoming.Recordings[piece.RecordingId] = piece;
                kept.Add(id);
                appended++;
                if (dropped != null) linked++;
                ParsekLog.Info("RecordingStore",
                    $"CommitTree: split rules v4 append: later flight of '{id}' (tree={committed.Id}) appended as " +
                    $"'{piece.RecordingId}' chain={piece.ChainId}:{piece.ChainIndex.ToString(CultureInfo.InvariantCulture)} " +
                    $"from the commit end {commitEnd.ToString("R", CultureInfo.InvariantCulture)} " +
                    $"[{piece.StartUT.ToString("R", CultureInfo.InvariantCulture)},{piece.EndUT.ToString("R", CultureInfo.InvariantCulture)}]" +
                    $" predictedPartDropped={(dropped ?? "none")}");
            }
            if (appended > 0)
                incoming.RebuildBackgroundMap();
            if (appended > 0 || keptWhole > 0 || refused > 0)
                ParsekLog.Info("RecordingStore",
                    $"CommitTree: split rules v4 append summary tree={committed.Id} appended={appended} " +
                    $"keptWhole={keptWhole} refused={refused} headMismatch={mismatched} predictedPartsDropped={linked}");
            return kept;
        }
    }
}
