using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The decision <see cref="TreeCommitService.DecideSlotContinuationTipCarry"/> takes for a
    /// Rewind Point slot that an earlier commit already decided, when this commit brings a new
    /// continuation tip for it (a Switch-To, Tracking Station Fly or KSC marker Fly segment,
    /// or a later chain piece of the same vessel).
    /// </summary>
    internal enum SlotContinuationTipCarry
    {
        /// <summary>The slot has no new tip in this commit; nothing to decide.</summary>
        NoNewTip,
        /// <summary>No committed recording of the slot leads to the new tip; left as it is.</summary>
        NoCommittedPredecessor,
        /// <summary>The slot was closed (its previous tip Immutable); the new tip stays closed.</summary>
        SlotClosedBefore,
        /// <summary>The slot was open (its previous tip CommittedProvisional): qualify the new tip.</summary>
        QualifyNewTip,
    }

    internal static partial class TreeCommitService
    {
        /// <summary>
        /// A slot committed before keeps the open / closed state that commit gave it, and a new
        /// continuation tip inherits it: the reaper and the Unfinished Flights list read only
        /// the slot's effective tip, so an open slot whose new tip were left Immutable would
        /// close and lose its rewind point (rewind design 4.9 Site A and the GS-3 resolution:
        /// flying the vessel again by Switch-To or Fly does not close its slot). A closed slot
        /// (sealed, concluded, or never promoted) stays closed: a later commit never re-opens
        /// it. An open slot's new tip is promoted only when the slot still qualifies, so a
        /// recovery, a dock or a sealing row filed by the new segment concludes the slot. Pure
        /// over its inputs.
        /// </summary>
        internal static SlotContinuationTipCarry DecideSlotContinuationTipCarry(
            Recording newTip, bool newTipIsFirstCommit, Recording previousTip)
        {
            if (newTip == null || !newTipIsFirstCommit || newTip.MergeState != MergeState.Immutable)
                return SlotContinuationTipCarry.NoNewTip;
            if (previousTip == null)
                return SlotContinuationTipCarry.NoCommittedPredecessor;
            if (previousTip.MergeState != MergeState.CommittedProvisional)
                return SlotContinuationTipCarry.SlotClosedBefore;
            return SlotContinuationTipCarry.QualifyNewTip;
        }

        /// <summary>
        /// The slot's tip as an earlier commit left it: walking back from
        /// <paramref name="newTip"/> through the vessel's own history in
        /// <paramref name="tree"/> (earlier pieces of its chain, then the switch-continuation,
        /// own-EVA and same-vessel-Board hops the slot tip walk follows forward), the first
        /// recording in <paramref name="committedIds"/>. Null when none is reached. Pure.
        /// </summary>
        internal static Recording FindPreviousCommittedSlotTip(
            Recording newTip, RecordingTree tree, ICollection<string> committedIds)
        {
            if (newTip == null || tree?.Recordings == null || committedIds == null)
                return null;

            Recording found = LatestCommittedChainPredecessor(newTip, tree, committedIds);
            if (found != null) return found;

            List<Recording> back = EffectiveState.CollectOwnVesselStretchBackward(
                newTip, tree, null, double.NaN,
                stopBeforeSpanningRewind: false, alsoStopAtRecordingIds: committedIds);
            for (int i = 0; i < back.Count; i++)
            {
                Recording parent = back[i];
                if (parent == null) continue;
                if (!string.IsNullOrEmpty(parent.RecordingId) && committedIds.Contains(parent.RecordingId))
                    return parent;
                found = LatestCommittedChainPredecessor(parent, tree, committedIds);
                if (found != null) return found;
            }
            return null;
        }

        private static Recording LatestCommittedChainPredecessor(
            Recording rec, RecordingTree tree, ICollection<string> committedIds)
        {
            if (rec == null || string.IsNullOrEmpty(rec.ChainId)) return null;
            Recording best = null;
            List<Recording> members = EffectiveState.CollectChainMembersInTree(rec, tree);
            for (int i = 0; i < members.Count; i++)
            {
                Recording member = members[i];
                if (member == null || ReferenceEquals(member, rec)) continue;
                if (member.ChainIndex >= rec.ChainIndex) continue;
                if (string.IsNullOrEmpty(member.RecordingId) || !committedIds.Contains(member.RecordingId))
                    continue;
                if (best == null || member.ChainIndex > best.ChainIndex)
                    best = member;
            }
            return best;
        }

        /// <summary>
        /// The recording whose MergeState says whether the slot was open before this commit: the
        /// COMMITTED instance of <paramref name="previousTip"/>. On the replace path the tree
        /// under commit holds the live copy, whose MergeState can predate a Seal or a Stash the
        /// player pressed during this flight (the player-field carry restores the committed
        /// state only later, in FinalizeTreeCommit).
        /// </summary>
        private static Recording ReadCommittedSlotState(Recording previousTip, out string source)
        {
            source = "tree";
            if (previousTip == null || string.IsNullOrEmpty(previousTip.RecordingId))
                return previousTip;
            Recording committedPrevious = EffectiveState.FindCommittedRecordingByIdRaw(previousTip.RecordingId);
            if (committedPrevious == null)
                return previousTip;
            source = ReferenceEquals(committedPrevious, previousTip) ? "committed" : "committedInstance";
            return committedPrevious;
        }

        /// <summary>The qualification subject: the slot's origin, or the re-fly fork the
        /// vessel's stretch starts at when a re-fly replaced the origin's history.</summary>
        private static Recording ResolveCarrySubject(
            Recording previousTip, ChildSlot slot, RecordingTree tree, string originId,
            HashSet<string> supersedeForkIds)
        {
            Recording subject = UnfinishedFlightClassifier.ResolveSlotStretchHead(previousTip, slot, tree);
            if (subject != null
                && !string.IsNullOrEmpty(subject.RecordingId)
                && supersedeForkIds != null
                && supersedeForkIds.Contains(subject.RecordingId))
                return subject;
            Recording origin;
            if (!tree.Recordings.TryGetValue(originId, out origin) || origin == null)
                origin = EffectiveState.FindCommittedRecordingByIdRaw(originId);
            return origin;
        }

        /// <summary>
        /// The first commit's qualification for the carried slot: the candidate-shape gate,
        /// except for a stashed slot (a Stash keeps a stable landed or splashed leaf open and
        /// TryQualify's own stashed branch decides it; rewind design, Stash is monotonic), then
        /// <see cref="UnfinishedFlightClassifier.TryQualify"/> over the pending commit rows.
        /// </summary>
        private static bool QualifyCarrySubject(
            Recording subject, ChildSlot slot, RewindPoint rp, RecordingTree tree,
            ref List<GameAction> pendingRows, ref bool pendingRowsBuilt, out string reason)
        {
            if (!slot.Stashed && !UnfinishedFlightClassifier.IsUnfinishedFlightCandidateShape(subject, tree))
            {
                reason = "notCandidateShape";
                return false;
            }
            if (!pendingRowsBuilt)
            {
                pendingRows = BuildPendingCommitRowsForPromotion(tree);
                pendingRowsBuilt = true;
            }
            using (SupersedeCommit.UsePendingCommitRows(pendingRows))
                return UnfinishedFlightClassifier.TryQualify(subject, slot, rp, out reason, tree);
        }

        /// <summary>A recording's MergeState as log text (no enum boxing).</summary>
        private static string MergeStateName(Recording rec)
        {
            if (rec == null) return "<none>";
            if (rec.MergeState == MergeState.Immutable) return "Immutable";
            if (rec.MergeState == MergeState.CommittedProvisional) return "CommittedProvisional";
            return "NotCommitted";
        }

        /// <summary>
        /// For every Rewind Point slot whose origin an earlier commit already committed, decides
        /// the new continuation tip this commit brings (see
        /// <see cref="DecideSlotContinuationTipCarry"/>). Returns the number of tips promoted to
        /// CommittedProvisional.
        /// </summary>
        private static int CarryCommittedSlotsToNewContinuationTips(
            RecordingTree tree,
            HashSet<string> committedSnapshot,
            HashSet<string> supersedeForkIds,
            IReadOnlyList<RecordingSupersedeRelation> supersedes,
            ref List<GameAction> pendingRows,
            ref bool pendingRowsBuilt)
        {
            if (tree?.Recordings == null || tree.Recordings.Count == 0 || committedSnapshot == null)
                return 0;
            var scenario = ParsekScenario.Instance;
            if (object.ReferenceEquals(null, scenario) || scenario.RewindPoints == null
                || scenario.RewindPoints.Count == 0)
                return 0;

            var stopIds = new HashSet<string>(committedSnapshot, StringComparer.Ordinal);
            if (supersedeForkIds != null) stopIds.UnionWith(supersedeForkIds);

            int slotsChecked = 0, carried = 0, concluded = 0, keptClosed = 0, noPredecessor = 0;
            int skippedTipIsOrigin = 0, skippedTipNotInTree = 0, skippedTipNotNew = 0;
            for (int r = 0; r < scenario.RewindPoints.Count; r++)
            {
                RewindPoint rp = scenario.RewindPoints[r];
                if (rp?.ChildSlots == null) continue;
                for (int s = 0; s < rp.ChildSlots.Count; s++)
                {
                    ChildSlot slot = rp.ChildSlots[s];
                    string originId = slot?.OriginChildRecordingId;
                    if (string.IsNullOrEmpty(originId) || !committedSnapshot.Contains(originId))
                        continue;

                    bool originInTree = tree.Recordings.ContainsKey(originId);
                    // The tree's own instances first: on the replace path (split rules 1 to 3)
                    // the committed origin does not carry the switch link its live copy got.
                    string tipId = EffectiveState.EffectiveTipRecordingId(
                        originId, supersedes, recById: tree.Recordings, treeContext: tree);
                    if (string.IsNullOrEmpty(tipId)
                        || string.Equals(tipId, originId, StringComparison.Ordinal))
                    {
                        skippedTipIsOrigin++;
                        if (originInTree)
                            ParsekLog.Verbose("UnfinishedFlights",
                                $"CommitTree: continuation-tip carry skipped origin={originId} " +
                                $"rp={rp.RewindPointId ?? "<no-rp>"} slot={s.ToString(CultureInfo.InvariantCulture)} " +
                                "reason=tipIsOrigin");
                        continue;
                    }
                    Recording tipRec;
                    if (!tree.Recordings.TryGetValue(tipId, out tipRec) || tipRec == null)
                    {
                        skippedTipNotInTree++;
                        if (originInTree)
                            ParsekLog.Verbose("UnfinishedFlights",
                                $"CommitTree: continuation-tip carry skipped origin={originId} tip={tipId} " +
                                $"rp={rp.RewindPointId ?? "<no-rp>"} slot={s.ToString(CultureInfo.InvariantCulture)} " +
                                "reason=tipNotInTree");
                        continue;
                    }
                    bool tipIsNew = IsFirstCommitForPromotion(tipId, committedSnapshot, supersedeForkIds);
                    if (!tipIsNew || tipRec.MergeState != MergeState.Immutable)
                    {
                        skippedTipNotNew++;
                        ParsekLog.Verbose("UnfinishedFlights",
                            $"CommitTree: continuation-tip carry skipped origin={originId} tip={tipId} " +
                            $"rp={rp.RewindPointId ?? "<no-rp>"} slot={s.ToString(CultureInfo.InvariantCulture)} " +
                            $"reason={(tipIsNew ? "tipNotImmutable" : "tipNotNew")} tipState={MergeStateName(tipRec)}");
                        continue;
                    }

                    slotsChecked++;
                    Recording previousTip = FindPreviousCommittedSlotTip(tipRec, tree, stopIds);
                    Recording previousTipState = ReadCommittedSlotState(previousTip, out string previousStateSource);
                    SlotContinuationTipCarry decision =
                        DecideSlotContinuationTipCarry(tipRec, tipIsNew, previousTipState);
                    string slotText =
                        $"rec={tipId} vessel='{tipRec.VesselName ?? "<unnamed>"}' " +
                        $"previousTip={previousTip?.RecordingId ?? "<none>"} " +
                        $"previousState={MergeStateName(previousTipState)} " +
                        $"previousStateFrom={previousStateSource} " +
                        $"stashed={(slot.Stashed ? "true" : "false")} " +
                        $"origin={originId} slot={s.ToString(CultureInfo.InvariantCulture)} " +
                        $"rp={rp.RewindPointId ?? "<no-rp>"}";

                    if (decision == SlotContinuationTipCarry.NoCommittedPredecessor)
                    {
                        noPredecessor++;
                        ParsekLog.Verbose("UnfinishedFlights",
                            $"CommitTree: continuation tip {slotText} not carried reason=noCommittedPredecessor");
                        continue;
                    }
                    if (decision == SlotContinuationTipCarry.SlotClosedBefore)
                    {
                        keptClosed++;
                        ParsekLog.Verbose("UnfinishedFlights",
                            $"CommitTree: continuation tip {slotText} stays Immutable reason=slotClosedBefore");
                        continue;
                    }
                    if (decision != SlotContinuationTipCarry.QualifyNewTip)
                        continue;

                    // The qualification subject is the slot's origin, or the re-fly fork the
                    // vessel's stretch starts at when a re-fly replaced the origin's history.
                    Recording subject = ResolveCarrySubject(previousTip, slot, tree, originId, supersedeForkIds);
                    if (subject == null)
                    {
                        noPredecessor++;
                        ParsekLog.Verbose("UnfinishedFlights",
                            $"CommitTree: continuation tip {slotText} not carried reason=originUnresolved");
                        continue;
                    }

                    bool qualifies = QualifyCarrySubject(subject, slot, rp, tree,
                        ref pendingRows, ref pendingRowsBuilt, out string qualifyReason);

                    if (qualifies)
                    {
                        tipRec.MergeState = MergeState.CommittedProvisional;
                        tipRec.FilesDirty = true;
                        carried++;
                        ParsekLog.Info("UnfinishedFlights",
                            $"CommitTree carried open slot to continuation tip {slotText} " +
                            $"subject={subject.RecordingId} reason={qualifyReason} to CommittedProvisional");
                    }
                    else
                    {
                        concluded++;
                        ParsekLog.Info("UnfinishedFlights",
                            $"CommitTree: continuation tip {slotText} concludes the open slot " +
                            $"subject={subject.RecordingId} reason={qualifyReason} (stays Immutable)");
                    }
                }
            }

            if (slotsChecked > 0 || skippedTipIsOrigin > 0 || skippedTipNotInTree > 0 || skippedTipNotNew > 0)
                ParsekLog.Verbose("UnfinishedFlights",
                    $"CommitTree: continuation-tip carry tree={tree.Id ?? "<no-id>"} " +
                    $"skippedTipIsOrigin={skippedTipIsOrigin.ToString(CultureInfo.InvariantCulture)} " +
                    $"skippedTipNotInTree={skippedTipNotInTree.ToString(CultureInfo.InvariantCulture)} " +
                    $"skippedTipNotNew={skippedTipNotNew.ToString(CultureInfo.InvariantCulture)} " +
                    $"slots={slotsChecked.ToString(CultureInfo.InvariantCulture)} " +
                    $"carried={carried.ToString(CultureInfo.InvariantCulture)} " +
                    $"concluded={concluded.ToString(CultureInfo.InvariantCulture)} " +
                    $"keptClosed={keptClosed.ToString(CultureInfo.InvariantCulture)} " +
                    $"noPredecessor={noPredecessor.ToString(CultureInfo.InvariantCulture)}");
            return carried;
        }
    }
}
