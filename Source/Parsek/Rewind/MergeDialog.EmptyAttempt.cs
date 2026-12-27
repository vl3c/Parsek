using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// The merge of a Re-Fly attempt that recorded nothing
    /// (todo EMPTY-REFLY-LEAVES-A-ROW).
    ///
    /// <para>
    /// <c>RewindInvoker</c> puts the attempt's provisional into the flat committed list at the
    /// start, so after the scene-exit prune retired it from its tree it is still a recording of
    /// the timeline: the journaled merge would write it back into the tree and commit it as an
    /// empty row with a crew row of its own. The merge therefore takes it off the committed
    /// surfaces right after the tree commit, before the optimizer and the ledger read them, and
    /// the session is concluded by <see cref="SupersedeCommit.ConcludeRetiredProvisional"/>,
    /// the route an attempt takes that a quickload had already dropped from the list.
    /// </para>
    ///
    /// <para>
    /// Crash safety without a journal: everything up to the one save of
    /// <see cref="FinishEmptyReFlyConclusion"/> happens in memory, so a crash before it loads
    /// the save the merge found (the session live, as after any crash during a Re-Fly), and a
    /// crash after it loads the finished state.
    /// The attempt's own files go only after that save.
    /// </para>
    /// </summary>
    public static partial class MergeDialog
    {
        /// <summary>
        /// Takes the live session's empty, already pruned provisional off the committed list and
        /// out of every committed tree. Returns false, and touches nothing, for an attempt that
        /// has anything the timeline holds: payload, a branch of its own, or a second recording
        /// the session made.
        /// </summary>
        internal static bool DetachEmptyReFlyAttempt(ReFlySessionMarker marker)
        {
            Recording retired = ReFlyProvisionalRetirement.Peek(marker);
            if (retired == null || string.IsNullOrEmpty(retired.RecordingId)
                || !string.Equals(retired.RecordingId, marker.ActiveReFlyRecordingId,
                    System.StringComparison.Ordinal))
                return false;

            Recording listed = FindCommittedRecording(retired.RecordingId);
            string keepReason = DescribeEmptyAttemptKeepReason(marker, retired, listed);
            if (keepReason != null)
            {
                ParsekLog.Info("MergeDialog",
                    $"Empty Re-Fly attempt kept for the journaled merge rec={retired.RecordingId} " +
                    $"sess={marker.SessionId ?? "<no-id>"} reason={keepReason}");
                return false;
            }

            var ids = new HashSet<string> { retired.RecordingId };
            string fallbackActiveId = !string.IsNullOrEmpty(marker.SupersedeTargetId)
                ? marker.SupersedeTargetId
                : marker.OriginChildRecordingId;
            int fromTrees = 0;
            List<RecordingTree> trees = RecordingStore.CommittedTrees;
            for (int i = 0; trees != null && i < trees.Count; i++)
            {
                if (trees[i] == null) continue;
                fromTrees += TreeDiscardService.PruneTaggedRecordingsFromTree(
                    trees[i], ids, fallbackActiveId, out _, out _, out _);
                // The scene-exit prune takes the attempt out of a tree and leaves it named as
                // the active recording; the helper above resets only what it removed itself.
                if (string.Equals(trees[i].ActiveRecordingId, retired.RecordingId,
                        System.StringComparison.Ordinal))
                    trees[i].ActiveRecordingId =
                        fallbackActiveId != null && trees[i].Recordings.ContainsKey(fallbackActiveId)
                            ? fallbackActiveId
                            : null;
            }
            bool fromList = RecordingStore.RemoveCommittedInternal(listed);

            ParsekLog.Info("MergeDialog",
                $"Empty Re-Fly attempt taken off the timeline rec={retired.RecordingId} " +
                $"sess={marker.SessionId ?? "<no-id>"} fromList={fromList} fromTrees={fromTrees}");
            return true;
        }

        /// <summary>Why the attempt is not empty after all, or null when it is.</summary>
        private static string DescribeEmptyAttemptKeepReason(
            ReFlySessionMarker marker, Recording retired, Recording listed)
        {
            string reason = DescribeHeldContent(marker, retired)
                ?? DescribeHeldContent(marker, listed);
            if (reason != null)
                return reason;

            List<RecordingTree> trees = RecordingStore.CommittedTrees;
            for (int i = 0; trees != null && i < trees.Count; i++)
            {
                if (trees[i]?.Recordings == null) continue;
                foreach (Recording rec in trees[i].Recordings.Values)
                {
                    if (rec == null) continue;
                    if (string.Equals(rec.RecordingId, retired.RecordingId,
                            System.StringComparison.Ordinal))
                    {
                        reason = DescribeHeldContent(marker, rec);
                        if (reason != null)
                            return reason;
                    }
                    else if (IsCreatedByReFlySession(rec, marker))
                    {
                        return "session-recorded-" + (rec.RecordingId ?? "<no-id>");
                    }
                }
            }
            return null;
        }

        private static string DescribeHeldContent(ReFlySessionMarker marker, Recording rec)
        {
            if (rec == null)
                return null;
            if (!string.IsNullOrEmpty(rec.ChildBranchPointId))
                return "has-child-branch";
            return SupersedeCommit.ValidateReFlySessionSupersedeSource(
                       rec, null, marker, out _, out _, out _)
                   || !ParsekFlight.IsZeroPointLeaf(rec)
                ? "has-payload"
                : null;
        }

        /// <summary>
        /// The steps after <see cref="SupersedeCommit.ConcludeRetiredProvisional"/> cleared the
        /// marker: what the journaled merge does after its own marker clear, one save, then the
        /// attempt's files. <paramref name="playerRequestedSeal"/> closes the slot through the
        /// flight that still holds it, since the attempt replaced nothing.
        /// </summary>
        private static void FinishEmptyReFlyConclusion(
            ReFlySessionMarker marker, Recording retired, bool playerRequestedSeal)
        {
            var scenario = ParsekScenario.Instance;
            string sessionId = marker.SessionId;
            MergeJournalOrchestrator.SettleAfterConclusionWithoutJournal(marker, scenario);

            bool saved = SaveReFlyStateDurably("Empty Re-Fly conclusion", sessionId);
            if (saved)
                RecordingFileJanitor.DeleteRecordingFiles(retired);
            ParsekLog.Info("MergeDialog",
                $"Empty Re-Fly attempt concluded sess={sessionId ?? "<no-id>"} " +
                $"rec={retired.RecordingId} saved={saved} filesRemoved={saved} " +
                $"sealRequested={playerRequestedSeal}");

            if (playerRequestedSeal)
            {
                ApplyPlayerRequestedSeal(
                    FindCommittedRecording(marker.SupersedeTargetId)
                    ?? FindCommittedRecording(marker.OriginChildRecordingId));
            }
        }
    }
}
