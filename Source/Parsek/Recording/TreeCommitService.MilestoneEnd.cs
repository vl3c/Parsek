using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// The end of the milestone a commit creates (todo MILESTONE-WATERMARK-AT-PREDICTED-TAIL-END).
    /// A committed milestone's EndUT is the event watermark: <c>GameStateStore.PruneProcessedEvents</c>
    /// removes every visible event at or below it, the next milestone's window starts there, and the
    /// post-walk reconcile skips every row at or below it as already pruned. It is the last instant
    /// the commit captured, so it is the latest RECORDED instant of what was committed, never the
    /// end of a predicted tail: a probe left on an escape orbit forecasts up to fifty years ahead,
    /// and a watermark there pruned every later event before any milestone held it.
    /// </summary>
    internal static partial class TreeCommitService
    {
        /// <summary>
        /// The latest recorded (not predicted) end UT of the tree's recordings
        /// (<see cref="PredictedEndingTakeover.ResolveRecordedEndUT"/>); a recording holding
        /// predicted data only adds nothing. 0 when none ends after 0. Pure over the tree.
        /// </summary>
        internal static double ComputeTreeRecordedEndUT(RecordingTree tree)
        {
            double endUT = 0;
            if (tree?.Recordings == null)
                return endUT;
            foreach (var rec in tree.Recordings.Values)
            {
                double recEnd = ResolveMilestoneRecordedEndUT(rec);
                if (recEnd > endUT) endUT = recEnd;
            }
            return endUT;
        }

        /// <summary>
        /// One recording's recorded end for a milestone: its last recorded instant, NaN when it
        /// holds predicted data only (or is null). Pure.
        /// </summary>
        internal static double ResolveMilestoneRecordedEndUT(Recording rec)
        {
            if (rec == null)
                return double.NaN;
            return PredictedEndingTakeover.ResolveRecordedEndUT(rec);
        }

        /// <summary>
        /// The recorded end of the owner a committed milestone names: a committed tree's
        /// <see cref="ComputeTreeRecordedEndUT"/> when the id is a tree id, else a committed
        /// recording's recorded end, else NaN (a save flush milestone, a removed owner).
        /// </summary>
        internal static double ResolveMilestoneOwnerRecordedEndUT(string ownerId)
        {
            if (string.IsNullOrEmpty(ownerId))
                return double.NaN;
            RecordingTree tree = RecordingStore.FindCommittedTreeById(ownerId);
            if (tree != null)
            {
                double treeEnd = ComputeTreeRecordedEndUT(tree);
                return treeEnd > 0 ? treeEnd : double.NaN;
            }
            return ResolveMilestoneRecordedEndUT(RecordingStore.FindRecordingById(ownerId));
        }

        /// <summary>
        /// Creates the commit's milestone ending at <paramref name="recordedEndUT"/>. First lowers
        /// every committed milestone whose end lies past what its owner recorded (one a build
        /// before this fix ended at a predicted tail), so the new milestone's window and the
        /// prune that follows the commit start from a recorded instant again.
        /// </summary>
        internal static Milestone CreateCommitMilestone(string ownerId, double recordedEndUT, string caller)
        {
            var ownerEnds = new Dictionary<string, double>(System.StringComparer.Ordinal);
            MilestoneStore.HealMilestoneEndsPastRecordedEnd(id =>
            {
                double end;
                if (!ownerEnds.TryGetValue(id, out end))
                {
                    end = ResolveMilestoneOwnerRecordedEndUT(id);
                    ownerEnds[id] = end;
                }
                return end;
            }, caller);
            if (double.IsNaN(recordedEndUT) || double.IsInfinity(recordedEndUT))
            {
                ParsekLog.Verbose("MilestoneStore",
                    $"CreateCommitMilestone ({caller}): owner={ownerId ?? "(none)"} has no recorded end " +
                    "(predicted data only) - no milestone created");
                return null;
            }
            return MilestoneStore.CreateMilestone(ownerId, recordedEndUT);
        }
    }
}
