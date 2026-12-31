using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Tree commit (RecordingStore services plan, service L): commits a recording or a whole
    /// tree to the committed timeline (<see cref="CommitTree"/>, <see cref="CommitPendingTree"/>,
    /// <see cref="CommitRecordingDirect"/>): the session merge, the rewind-provisional merge
    /// states, the staging rewind-point promotion, the tree group assignment, the replace-in-place
    /// of an already committed recording or tree with its live runtime fields preserved, the
    /// active Re-Fly tree union, and the terminal-spawn supersede marks a continuation sets on
    /// older recordings. It changes the committed lists only through the store's primitives
    /// (<see cref="RecordingStore.AddCommittedInternal"/>, <see cref="RecordingStore.ReplaceCommittedAt"/>
    /// and their unbumped batch forms, <see cref="RecordingStore.ReplaceCommittedTreeAt"/>);
    /// <see cref="SessionMerger"/> stays its merge core. No state.
    /// </summary>
    internal static partial class TreeCommitService
    {
        /// <summary>The one-shot message of a tree committed without a question.</summary>
        internal const string FlightSavedMessage = "Flight saved to the timeline.";

        /// <summary>
        /// Commits an already-built Recording to the flat committed list.
        /// Replaces the StashPending/CommitPending two-step — no pending slot involved.
        /// Sets FilesDirty, adds to committedRecordings, flushes to disk, commits science,
        /// captures baseline, and creates a milestone.
        /// </summary>
        public static void CommitRecordingDirect(Recording rec)
        {
            if (rec == null)
            {
                ParsekLog.Warn("RecordingStore", "CommitRecordingDirect called with null recording");
                return;
            }

            ParsekScenario.FlushRecordedShipDamage("CommitRecordingDirect");
            rec.FilesDirty = true;
            // The split recorder's fallback commit: a new recording judged by the current
            // split rules, like the tree commit's append (owner ruling Q5).
            RecordingOptimizer.StampSplitRulesAtCommit(rec, "direct commit");
            RecordingStore.AddCommittedInternal(rec);
            // Version 4 (design 1.5): the commit's marker, after the stamp, before any pass.
            RecordingTree directTree = RecordingStore.FindCommittedTreeById(rec.TreeId);
            LogCommitEnds(directTree != null
                ? SplitRuleV4.MarkCommitEnds(directTree, ParsekScenario.Instance?.RecordingSupersedes)
                : SplitRuleV4.MarkCommitEndAlone(rec), rec.TreeId ?? rec.RecordingId, "direct commit");
            RecordingStore.Log($"[Parsek] Committed recording from {rec.VesselName} " +
                $"({rec.Points.Count} points). Total committed: {RecordingStore.CommittedRecordings.Count}");
            ParsekLog.Verbose("RecordingStore", $"CommitRecordingDirect: {rec.DebugName}");

            // Flush to disk immediately to close the crash window.
            RecordingStore.FlushDirtyCommittedFiles();

            // Capture a game state baseline at each commit (single funnel point)
            GameStateStore.CaptureBaselineIfNeeded();

            // Create a milestone bundling game state events since the previous milestone,
            // up to the recording's last recorded instant (never its predicted tail).
            CreateCommitMilestone(rec.RecordingId, ResolveMilestoneRecordedEndUT(rec), "direct commit");
        }

        /// <summary>
        /// Commits <paramref name="tree"/> into <see cref="CommittedTrees"/>.
        /// Adds all recordings to <see cref="CommittedRecordings"/> (for ghost
        /// playback) and the tree itself to <see cref="CommittedTrees"/> (for
        /// tree-specific queries).
        ///
        /// <para><b>Active-Re-Fly union side-effect (Bug fix-refly-abandon-and-fork-persist
        /// §Bug2a)</b>: when a live <c>ParsekScenario.Instance?.ActiveReFlySessionMarker</c>
        /// references the same tree id as <paramref name="tree"/>, the
        /// duplicate-tree path takes a UNION rather than the strict skip-as-
        /// duplicate. That changes the contract for any caller other than the
        /// merge orchestrator: if a future code path commits a deliberately-
        /// pruned tree (e.g. trim-scope=ActiveRecOnly view) while a Re-Fly
        /// session is active, this method will merge it into the committed
        /// copy instead of rejecting it. New callers that rely on the strict-
        /// skip semantics MUST either (a) clear the live marker first, or
        /// (b) confirm their use case wants the union semantics.</para>
        /// </summary>
        /// <returns>
        /// False only when a different tree object with the same id is already committed, the
        /// incoming tree is not a richer topology to replace it with, and it carries no flight
        /// the committed tree lacks (the duplicate skip; a copy that does is a committed vessel
        /// flown again and is unioned in, owner RULE 3, <see cref="IsCommittedTreeFlownAgain"/>):
        /// nothing of <paramref name="tree"/> reached the timeline. True when the tree is on
        /// the timeline after the call, an already-committed reference-equal tree included.
        /// </returns>
        public static bool CommitTree(RecordingTree tree, TreeCommitKind kind = TreeCommitKind.Flight)
        {
            if (tree == null) return false;
            // The commit turns the flight's events into rows: a hit still being gathered is one too.
            ParsekScenario.FlushRecordedShipDamage("CommitTree");
            // A recording kept although its files could not be read is settled before the tree is
            // history. Never dropped from the committed object itself or from an ending rewrite.
            ParsekScenario.SettleUnreadableKeptRecordings(tree, "CommitTree",
                settleLosses: kind == TreeCommitKind.Flight && !RecordingStore.CommittedTrees.Contains(tree));
            // A predicted chute touchdown committed while stock still holds its craft records
            // that fact, so a later disappearance reads as stock's deletion, not as a timeline
            // that has not reached the craft yet (PredictedTouchdownStockFate).
            // A ground-science controller's recording keeps a copy of stock's cluster, so a later
            // end spawn can register it again with its progress (GroundScienceClusterCopy).
            if (tree.Recordings != null)
                foreach (Recording rec in tree.Recordings.Values)
                {
                    PredictedTouchdownStockFate.StampIfStockHoldsVesselNow(rec, "CommitTree");
                    GroundScienceClusterCopy.StampAtCommit(rec, "CommitTree");
                }
            bool committed = CommitTreeCore(tree, kind);
            // Rewind design section 1.8 rule 3: a tree that uses the vessel of another flight's
            // Re-Fly slot seals that slot for good; write it into the slot tip's MergeState.
            // Skipped while a Re-Fly marker is live (the merge's marker clear writes it).
            if (committed)
                SupersedeCommit.PersistInteractionSeals(ParsekScenario.Instance, "commit-tree");
            // A commit (a merge, a Re-Fly union swapping older recordings in by reference, a
            // replace commit of a copy-on-write clone) can put back older names on legs a
            // vessel name decision covers; re-apply them (design-vessel-and-mission-names.md 7.4).
            VesselNameStore.ApplyAll("commit-tree");
            return committed;
        }

        private static bool CommitTreeCore(RecordingTree tree, TreeCommitKind kind)
        {

            // First-commit guard data (collapse-seal-into-mergestate plan §4.1):
            // snapshot recording ids already committed AS PART OF A TREE, taken at
            // the LITERAL TOP of CommitTree, BEFORE the union/replace path
            // (TryUnionActiveReFlyTreeIntoCommitted mutates committedTrees[i].Recordings)
            // and BEFORE FinalizeTreeCommit swaps. ApplyRewindProvisionalMergeStates
            // uses this (plus supersede-fork identity) so it never re-derives an
            // already-concluded recording's MergeState. Keyed on committed-TREE
            // membership, NOT the flat committedRecordings list (which is polluted
            // mid-flight by CommitRecordingDirect).
            var alreadyCommittedRecordingIds = CollectCommittedTreeRecordingIds(RecordingStore.CommittedTrees);

            // What the ships of this flight drove while unloaded (BonVoyage), ahead of every decision
            // below: to them it is flown like the rest.
            List<AwayDriveInsert.Covered> drivesCovered =
                AwayDriveInsert.AddDrives(tree, RecordingStore.FindCommittedTreeById(tree.Id), DescribeLaterFlightRemnant);

            int replaceCommittedTreeIndex = -1;
            // Version 4 (design 5.4): the committed version-4 rows a live copy holds, kept as they
            // are (no session re-merge, no forced rewrite); a later flight is appended after them.
            HashSet<string> keptVersion4Ids = null;
            Dictionary<string, string> keptLiveLinks = null;
            for (int i = 0; i < RecordingStore.CommittedTrees.Count; i++)
            {
                if (RecordingStore.CommittedTrees[i].Id == tree.Id)
                {
                    if (ShouldRunLaterFlightAppend(RecordingStore.CommittedTrees[i], tree, kind,
                            ParsekScenario.Instance?.ActiveReFlySessionMarker?.TreeId, out string appendSkip))
                    {
                        keptVersion4Ids = AppendLaterFlightsOfVersion4Rows(
                            RecordingStore.CommittedTrees[i], tree, out List<LaterFlightLink> version4Links,
                            out keptLiveLinks);
                        // The link writes the committed old tips: only once the commit is certain
                        // to go through (the replace gate or the flown-again union below; both
                        // read the same pure predicates, which the link's writes do not move).
                        if (version4Links.Count > 0)
                        {
                            if (ShouldReplaceCommittedTree(RecordingStore.CommittedTrees[i], tree, out _)
                                || IsCommittedTreeFlownAgain(RecordingStore.CommittedTrees[i], tree, out _))
                                ApplyLaterFlightLinks(version4Links, tree.Id);
                            else
                                ParsekLog.Warn("RecordingStore",
                                    $"CommitTree: split rules v4 links not written for tree={tree.Id}: the commit will " +
                                    $"be refused, so the committed old tips stay as they are " +
                                    $"(links={version4Links.Count.ToString(CultureInfo.InvariantCulture)})");
                        }
                    }
                    else if (appendSkip == "ending-rewrite")
                        ParsekLog.Verbose("RecordingStore",
                            $"CommitTree: split rules v4 append skipped for tree={tree.Id}: an ending rewrite of the " +
                            "committed tree, not a later flight - the clone replaces the committed rows");
                    if (ReferenceEquals(RecordingStore.CommittedTrees[i], tree))
                    {
                        RecordingStore.Log($"[Parsek] WARNING: Tree '{tree.Id}' already committed — skipping duplicate");
                        // Scoped-drop only THIS already-committed tree's own pending science
                        // subjects (the helper skips committed ids, so this is a no-op in the
                        // common case), PRESERVING a DIFFERENT live recording's still-
                        // uncommitted tagged science. A blanket PendingScienceSubjects.Clear()
                        // here wiped the WHOLE list, and the post-CommitTree
                        // NotifyLedgerTreeCommitted then ran on an empty list and silently lost
                        // the other recording's science. Mirrors the scoped discard cores
                        // (LedgerOrchestrator.RemovePendingScienceSubjectsForRecordings).
                        LedgerOrchestrator.RemovePendingScienceSubjectsForRecordings(
                            tree.Recordings?.Keys,
                            $"CommitTree duplicate-skip (reference-equal) tree '{tree.Id}'");
                        SceneEntryVesselScope.ClearRewindReplayTargetScope();
                        return true;
                    }

                    if (!ShouldReplaceCommittedTree(RecordingStore.CommittedTrees[i], tree, out var replaceReason))
                    {
                        // Bug fix-refly-abandon-and-fork-persist §Bug2a: when
                        // an active Re-Fly session references this tree id,
                        // the incoming tree is by construction a partial
                        // view (the active session may have pruned BPs
                        // / recordings via trim-scope=ActiveRecOnly). The
                        // strict ShouldReplaceCommittedTree gate then
                        // rejects the merge as "incoming-missing-existing-
                        // ids" and the session's fork — which lives only
                        // in the incoming/active tree — is silently
                        // dropped at OnSave time. Union the incoming's new
                        // recordings/BPs into the existing committed tree
                        // instead, then reassign `tree` to that merged
                        // object so the downstream helpers
                        // (ApplySessionMergeToRecordings through
                        // MarkSupersededTerminalSpawnsForContinuedSources)
                        // operate on the canonical post-union view.
                        var liveMarker = ParsekScenario.Instance?.ActiveReFlySessionMarker;
                        if (liveMarker != null
                            && string.Equals(liveMarker.TreeId, tree.Id, StringComparison.Ordinal)
                            && TryUnionActiveReFlyTreeIntoCommitted(
                                RecordingStore.CommittedTrees[i], tree, liveMarker,
                                out int addedRecs, out int addedBps, out bool activeIdSwapped))
                        {
                            ParsekLog.Info("RecordingStore",
                                $"CommitTree: unioned active-Re-Fly incoming tree id='{tree.Id}' " +
                                $"into existing committed tree " +
                                $"(strictGateReason={replaceReason}, " +
                                $"addedRecordings={addedRecs} " +
                                $"addedBranchPoints={addedBps} " +
                                $"activeRecordingIdSwapped={activeIdSwapped} " +
                                $"sess={liveMarker.SessionId ?? "<no-id>"})");
                            // Reassign so downstream helpers see the
                            // canonical merged tree, and route through the
                            // "updated committed tree" branch of
                            // FinalizeTreeCommit by pointing
                            // replaceCommittedTreeIndex at the existing slot.
                            // The strict-replace branch below would copy
                            // group identity from existing → incoming here;
                            // we don't need to because `tree` IS the
                            // existing committed tree after the reassign.
                            tree = RecordingStore.CommittedTrees[i];
                            replaceCommittedTreeIndex = i;
                            break;
                        }

                        // Owner RULE 3 ("my live flight wins"): a copy of this committed tree
                        // that carries flight the committed tree does not have is a committed
                        // vessel flown again, not a duplicate. The committed side may hold ids
                        // the copy lacks (an optimizer pass re-cut it while the copy lived), so
                        // the strict gate refuses; union instead (TryUnionFlownAgainCopy).
                        if (TryUnionFlownAgainCopy(
                                RecordingStore.CommittedTrees[i], tree, replaceReason, out string flownEvidence))
                        {
                            tree = RecordingStore.CommittedTrees[i];
                            replaceCommittedTreeIndex = i;
                            break;
                        }

                        RecordingStore.Log($"[Parsek] WARNING: Tree '{tree.Id}' already committed — skipping duplicate");
                        ParsekLog.Verbose("RecordingStore",
                            $"CommitTree: duplicate tree id='{tree.Id}' skipped reason={replaceReason} " +
                            $"flownAgain=false evidence={flownEvidence}");
                        // Scoped-drop only the incoming duplicate tree's own pending science
                        // subjects (the helper skips committed ids), PRESERVING a DIFFERENT
                        // live recording's still-uncommitted tagged science. See the
                        // reference-equal branch above: a blanket Clear() here let the
                        // post-CommitTree NotifyLedgerTreeCommitted run on an empty list and
                        // silently drop another recording's science.
                        LedgerOrchestrator.RemovePendingScienceSubjectsForRecordings(
                            tree.Recordings?.Keys,
                            $"CommitTree duplicate-skip (reason={replaceReason}) tree '{tree.Id}'");
                        SceneEntryVesselScope.ClearRewindReplayTargetScope();
                        return false;
                    }

                    replaceCommittedTreeIndex = i;
                    // Preserve the existing committed tree's group identity on a
                    // topology-update commit (e.g. Re-Fly merge). Without this,
                    // AutoGroupTreeRecordings sees the incoming tree's empty
                    // AutoGenerated*GroupName fields and routes through
                    // GenerateUniqueGroupName, which appends a "#2", "#3", …
                    // suffix because the previous commit already added "Kerbal X"
                    // to a committed recording — every Re-Fly merge would then
                    // create a fresh "Kerbal X #N" tree-row group instead of
                    // staying in the original mission's group.
                    CopyAutoGeneratedGroupNames(RecordingStore.CommittedTrees[i], tree);
                    // Info, not Warn: ShouldReplaceCommittedTree only accepts an incoming tree
                    // that keeps every committed recording and branch point id (a committed
                    // vessel flown again, a Re-Fly merge), so this is a designed update.
                    ParsekLog.Info("RecordingStore",
                        $"Tree '{tree.Id}' already committed with a different topology; " +
                        $"updating committed tree (oldRecordings={RecordingStore.CommittedTrees[i].Recordings.Count}, " +
                        $"newRecordings={tree.Recordings.Count}, reason={replaceReason}) " +
                        $"preservedRootGroup='{tree.AutoGeneratedRootGroupName ?? "<none>"}'");
                    break;
                }
            }

            // Here the commit is certain and `tree` is the object that stays committed: a row kept
            // whole takes the link its live copy got when the vessel was flown on from it.
            KeepLiveChildLinks(tree, keptLiveLinks, ParsekScenario.Instance?.RecordingSupersedes);

            // Read before the session merge touches the tree: a route source this commit
            // carries unchanged keeps its sidecars and epoch (design 4.7 / 10.16).
            HashSet<string> unchangedRouteSourceIds =
                CommittedListOptimizer.CollectUnchangedRouteSourceIds(tree);
            if (keptVersion4Ids != null && keptVersion4Ids.Count > 0)
            {
                unchangedRouteSourceIds = unchangedRouteSourceIds != null
                    ? new HashSet<string>(unchangedRouteSourceIds, StringComparer.Ordinal)
                    : new HashSet<string>(StringComparer.Ordinal);
                unchangedRouteSourceIds.UnionWith(keptVersion4Ids);
            }
            ApplySessionMergeToRecordings(tree, unchangedRouteSourceIds);
            ApplyRewindProvisionalMergeStates(tree, alreadyCommittedRecordingIds);
            PromoteNormalStagingRewindPoints(tree);
            RecordingStore.AutoGroupTreeRecordings(tree);
            RecordingStore.AdoptOrphanedRecordingsIntoTreeGroup(tree);
            MarkSupersededTerminalSpawnsForContinuedSources(tree);
            TakeOverPredictedEndingsOfMergePartners(tree);
            FinalizeTreeCommit(tree, replaceCommittedTreeIndex, unchangedRouteSourceIds);
            AwayDriveInsert.TakeOutOfLog(drivesCovered, tree);
            CommittedTreeRestoreAttempt.ClearCommittedTreeRestoreAttemptForTree(tree.Id, "CommitTree accepted restored active tree");
            SceneEntryVesselScope.ClearRewindReplayTargetScope();
            return true;
        }

        /// <summary>
        /// The ids of every recording already committed AS PART OF A TREE (the first-commit
        /// guard of <see cref="ApplyRewindProvisionalMergeStates"/>): keyed on committed-tree
        /// membership, never the flat committed list. Null trees, trees without recordings and
        /// empty ids are skipped. Pure.
        /// </summary>
        internal static HashSet<string> CollectCommittedTreeRecordingIds(IReadOnlyList<RecordingTree> trees)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (int ci = 0; ci < trees.Count; ci++)
            {
                var ctSnapshot = trees[ci];
                if (ctSnapshot?.Recordings == null) continue;
                foreach (var committedId in ctSnapshot.Recordings.Keys)
                    if (!string.IsNullOrEmpty(committedId))
                        ids.Add(committedId);
            }
            return ids;
        }

        /// <summary>
        /// A topology-update commit keeps the committed tree's group identity: the three
        /// auto-generated group names copy from <paramref name="existingTree"/> onto
        /// <paramref name="tree"/>, null included.
        /// </summary>
        internal static void CopyAutoGeneratedGroupNames(RecordingTree existingTree, RecordingTree tree)
        {
            tree.AutoGeneratedRootGroupName = existingTree.AutoGeneratedRootGroupName;
            tree.AutoGeneratedDebrisGroupName = existingTree.AutoGeneratedDebrisGroupName;
            tree.AutoGeneratedCrewGroupName = existingTree.AutoGeneratedCrewGroupName;
        }

        /// <summary>
        /// The ids of the recordings of <paramref name="tree"/> that a route names
        /// (<paramref name="routeSourceIds"/>) and that this commit carries unchanged from the
        /// committed timeline (<see cref="IsUnchangedCommittedRecording"/>). A re-commit of a
        /// route's tree (a resumed committed vessel merged back, a Re-Fly union) re-merges and
        /// marks dirty every member it holds; for these the rewrite changes no byte the route
        /// read, yet it would advance their sidecar epoch and pause the route as
        /// SourceChanged for good. A source with no committed copy (the tree came back from a
        /// save that held it only as the active tree) is kept when it is clean and
        /// <paramref name="matchesCapturedRouteSource"/> says it still equals a route's captured
        /// ref: its sidecars are the ones the route read, and only the rewrite would move them.
        /// Never null. One Verbose summary when a source is examined.
        /// </summary>
        internal static HashSet<string> CollectUnchangedRouteSourceIds(
            RecordingTree tree, ICollection<string> routeSourceIds,
            Func<Recording, bool> matchesCapturedRouteSource = null)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            if (tree?.Recordings == null || routeSourceIds == null || routeSourceIds.Count == 0)
                return ids;

            int examined = 0, changed = 0, notCommitted = 0, keptAtRouteCapture = 0;
            foreach (var rec in tree.Recordings.Values)
            {
                if (rec == null || string.IsNullOrEmpty(rec.RecordingId)
                    || !routeSourceIds.Contains(rec.RecordingId))
                    continue;
                examined++;
                int existingIndex = FindCommittedRecordingIndex(rec);
                if (existingIndex < 0)
                {
                    if (IsUncommittedSourceAtRouteCapture(rec, matchesCapturedRouteSource))
                    {
                        ids.Add(rec.RecordingId);
                        keptAtRouteCapture++;
                    }
                    else
                    {
                        notCommitted++;
                    }
                    continue;
                }
                if (IsUnchangedCommittedRecording(rec, RecordingStore.CommittedRecordings[existingIndex]))
                    ids.Add(rec.RecordingId);
                else
                    changed++;
            }

            if (examined > 0)
                ParsekLog.Verbose("RecordingStore",
                    $"CommitTree: route sources in tree '{tree.Id ?? "<none>"}' examined={examined} " +
                    $"keptUnchanged={ids.Count} changed={changed} notCommitted={notCommitted} " +
                    $"keptAtRouteCapture={keptAtRouteCapture} " +
                    "(an unchanged source is not re-merged or rewritten, so its sidecar epoch holds)");
            return ids;
        }

        /// <summary>
        /// True when <paramref name="rec"/>, a route source with no committed copy, is clean
        /// (not dirty, no deferred epoch advance) and
        /// <paramref name="matchesCapturedRouteSource"/> reports it equal to a route's captured
        /// source ref (epoch, span, tree slot and proof hash). False with no predicate. Pure
        /// apart from the predicate.
        /// </summary>
        internal static bool IsUncommittedSourceAtRouteCapture(
            Recording rec, Func<Recording, bool> matchesCapturedRouteSource)
        {
            if (rec == null || matchesCapturedRouteSource == null)
                return false;
            if (rec.FilesDirty || rec.SidecarEpochAdvancePending)
                return false;
            return matchesCapturedRouteSource(rec);
        }

        /// <summary>
        /// True when <paramref name="incoming"/> holds exactly the content
        /// <paramref name="existing"/>, its committed copy, already has on disk: neither is
        /// dirty or owes a deferred epoch advance, and either they are the same instance or
        /// they name the same sidecar bytes (epoch and the three content hashes) over the same
        /// time span. A clone that was extended, trimmed or re-saved since it was taken fails
        /// one of those. Pure.
        /// </summary>
        internal static bool IsUnchangedCommittedRecording(Recording incoming, Recording existing)
        {
            if (incoming == null || existing == null)
                return false;
            if (incoming.FilesDirty || incoming.SidecarEpochAdvancePending)
                return false;
            if (ReferenceEquals(incoming, existing))
                return true;
            if (existing.FilesDirty || existing.SidecarEpochAdvancePending)
                return false;
            return incoming.SidecarEpoch == existing.SidecarEpoch
                && string.Equals(incoming.PrecHash, existing.PrecHash, StringComparison.Ordinal)
                && string.Equals(incoming.VesselSnapshotHash, existing.VesselSnapshotHash, StringComparison.Ordinal)
                && string.Equals(incoming.GhostSnapshotHash, existing.GhostSnapshotHash, StringComparison.Ordinal)
                && incoming.StartUT.Equals(existing.StartUT)
                && incoming.EndUT.Equals(existing.EndUT);
        }

        /// <summary>
        /// Merges overlapping data sources into the tree's recordings in-place.
        /// Strategy: start from the original recording (preserves ALL fields by default),
        /// then overwrite only the merge-produced fields. A recording in
        /// <paramref name="keepUnchangedIds"/> keeps its committed content as it is: the merge
        /// skips it before it could add checkpoint sections or mark it dirty.
        /// </summary>
        private static void ApplySessionMergeToRecordings(
            RecordingTree tree, ICollection<string> keepUnchangedIds = null)
        {
            var mergedRecordings = SessionMerger.MergeTree(tree, keepUnchangedIds);
            foreach (var kvp in mergedRecordings)
            {
                Recording original;
                if (tree.Recordings.TryGetValue(kvp.Key, out original))
                {
                    Recording merged = kvp.Value;

                    // Overwrite only the merge-produced fields on the original
                    original.TrackSections = merged.TrackSections;
                    original.PartEvents = merged.PartEvents;
                    original.SegmentEvents = merged.SegmentEvents;
                    original.Points = merged.Points;
                    original.OrbitSegments = merged.OrbitSegments;
                    ParsekLog.Verbose("Merger",
                        $"CommitTree: merged recording '{kvp.Key}' in-place " +
                        $"(sections={original.TrackSections?.Count ?? 0} events={original.PartEvents?.Count ?? 0})");
                }
            }
        }

        /// <summary>
        /// Test seam: re-runs the slot-driven MergeState promotion + clobber
        /// guard (collapse-seal-into-mergestate) against the already-committed
        /// trees, exactly as a later CommitTree would. Builds the committed-TREE
        /// membership snapshot from the current committed trees so the
        /// first-commit guard treats already-committed recordings as concluded.
        /// </summary>
        internal static void ApplyRewindProvisionalMergeStatesForTesting(RecordingTree tree)
        {
            var snapshot = new HashSet<string>(StringComparer.Ordinal);
            for (int ci = 0; ci < RecordingStore.CommittedTrees.Count; ci++)
            {
                var ct = RecordingStore.CommittedTrees[ci];
                if (ct?.Recordings == null) continue;
                foreach (var id in ct.Recordings.Keys)
                    if (!string.IsNullOrEmpty(id))
                        snapshot.Add(id);
            }
            ApplyRewindProvisionalMergeStates(tree, snapshot);
        }

        /// <summary>
        /// A child under a Rewind Point that qualifies as an unfinished flight
        /// is committed, but its rewind slot stays open until a later successful
        /// re-fly or explicit Seal closes it. Legacy/default recordings are born
        /// Immutable, so stamp that precise shape during the normal tree commit
        /// path. An EVA kerbal never qualifies (Re-Fly is for vessel separations
        /// only), so it is never promoted.
        /// </summary>
        private static void ApplyRewindProvisionalMergeStates(
            RecordingTree tree, HashSet<string> alreadyCommittedRecordingIds)
        {
            if (tree == null || tree.Recordings == null || tree.Recordings.Count == 0)
                return;
            if (tree.BranchPoints == null || tree.BranchPoints.Count == 0)
                return;

            var scenario = ParsekScenario.Instance;
            IReadOnlyList<RecordingSupersedeRelation> supersedes =
                !object.ReferenceEquals(null, scenario) && scenario.RecordingSupersedes != null
                    ? scenario.RecordingSupersedes
                    : (IReadOnlyList<RecordingSupersedeRelation>)Array.Empty<RecordingSupersedeRelation>();

            // Supersede forks (NewRecordingId) get their MergeState authoritatively from
            // SupersedeCommit, never from promotion (plan §4.1). Skipping them also covers
            // non-in-place forks that never enter a committed tree.
            var supersedeForkIds = CollectSupersedeForkIds(supersedes);

            // First-commit guard: a recording is "already concluded as canon" (its
            // MergeState must NOT be re-derived) if it was already committed as part of a
            // tree, or it is a supersede fork. Open-UF tips committed mid-flight via
            // CommitRecordingDirect are in neither set on their tree's first commit, so
            // they ARE demoted here.
            var committedSnapshot = alreadyCommittedRecordingIds
                ?? new HashSet<string>(StringComparer.Ordinal);

            int promoted = 0;
            int tipsPromoted = 0;
            int deferredToCarry = 0;
            List<GameAction> pendingRows = null;
            bool pendingRowsBuilt = false;
            foreach (var rec in tree.Recordings.Values)
            {
                if (rec == null) continue;
                if (rec.MergeState != MergeState.Immutable) continue;
                if (!UnfinishedFlightClassifier.IsUnfinishedFlightCandidateShape(rec, tree)) continue;

                RewindPoint rp;
                int slotListIndex;
                string slotRejectReason;
                if (!UnfinishedFlightClassifier.TryResolveRewindPointForRecording(
                        rec, out rp, out slotListIndex, out slotRejectReason))
                {
                    ParsekLog.Verbose("UnfinishedFlights",
                        $"CommitTree: RP child rec={rec.RecordingId ?? "<no-id>"} " +
                        $"vessel='{rec.VesselName ?? "<unnamed>"}' not promoted reason={slotRejectReason} " +
                        $"parentBp={rec.ParentBranchPointId ?? "<none>"} childBp={rec.ChildBranchPointId ?? "<none>"}");
                    continue;
                }

                if (rp.ChildSlots == null || slotListIndex < 0 || slotListIndex >= rp.ChildSlots.Count)
                    continue;

                var slot = rp.ChildSlots[slotListIndex];
                // A slot committed before this commit keeps the open / closed state that
                // commit gave it; only a new continuation tip is at stake now, and the
                // carry pass below decides it from the slot's previous tip.
                if (!IsFirstCommitForPromotion(slot.OriginChildRecordingId, committedSnapshot, supersedeForkIds))
                {
                    deferredToCarry++;
                    continue;
                }
                if (!pendingRowsBuilt)
                {
                    pendingRows = BuildPendingCommitRowsForPromotion(tree);
                    pendingRowsBuilt = true;
                }
                string qualifyReason;
                bool qualifies;
                using (SupersedeCommit.UsePendingCommitRows(pendingRows))
                    qualifies = UnfinishedFlightClassifier.TryQualify(
                        rec, slot, rp, out qualifyReason, tree);
                if (!qualifies)
                {
                    ParsekLog.Verbose("UnfinishedFlights",
                        $"CommitTree: RP child rec={rec.RecordingId ?? "<no-id>"} " +
                        $"vessel='{rec.VesselName ?? "<unnamed>"}' not promoted reason={qualifyReason} " +
                        $"rp={rp.RewindPointId ?? "<no-rp>"} slot={slotListIndex}");
                    continue;
                }

                // Demote the qualifying HEAD on first commit. The first-commit guard
                // keeps a manually-sealed HEAD==tip (Immutable) from being re-opened on a
                // later re-commit (plan §4.1).
                if (IsFirstCommitForPromotion(rec.RecordingId, committedSnapshot, supersedeForkIds))
                {
                    rec.MergeState = MergeState.CommittedProvisional;
                    rec.FilesDirty = true;
                    promoted++;
                    ParsekLog.Info("UnfinishedFlights",
                        $"CommitTree promoted rec={rec.RecordingId ?? "<no-id>"} " +
                        $"vessel='{rec.VesselName ?? "<unnamed>"}' slot={slotListIndex} " +
                        $"rp={rp.RewindPointId ?? "<no-rp>"} reason={qualifyReason} " +
                        $"to CommittedProvisional");
                }
                else
                {
                    ParsekLog.Verbose("UnfinishedFlights",
                        $"CommitTree: rec={rec.RecordingId ?? "<no-id>"} already committed/fork — " +
                        $"not re-deriving MergeState (slot={slotListIndex} rp={rp.RewindPointId ?? "<no-rp>"})");
                }

                // Reach the slot's effective chain TIP. A continuation crash tip is born
                // Immutable and may not itself resolve to the RP (no branch link), so the
                // HEAD-driven demotion above misses it; the reaper's legacy
                // Immutable-qualifies workaround currently compensates. Demote the tip so
                // open/closed can be read directly from MergeState (plan §4.2). Tips are
                // disjoint across slots, so this cannot cross-close another slot.
                // REFLY-QUALIFY-AND-TIP-WALKS-DISAGREE: resolved with the PENDING
                // tree as context rather than through slot.EffectiveRecordingId.
                // The tip walk now hops VesselSwitchContinuation branch points, and
                // reading those needs the owning tree, which is not in
                // CommittedTrees yet at this point in CommitTree. Same id the
                // slot-facing surface returns once the tree is committed.
                string tipId = EffectiveState.EffectiveTipRecordingId(
                    slot.OriginChildRecordingId, supersedes, recById: null, treeContext: tree);
                if (!string.IsNullOrEmpty(tipId)
                    && !string.Equals(tipId, rec.RecordingId, StringComparison.Ordinal)
                    && tree.Recordings.TryGetValue(tipId, out var tipRec)
                    && tipRec != null
                    && tipRec.MergeState == MergeState.Immutable
                    && IsFirstCommitForPromotion(tipId, committedSnapshot, supersedeForkIds))
                {
                    tipRec.MergeState = MergeState.CommittedProvisional;
                    tipRec.FilesDirty = true;
                    tipsPromoted++;
                    ParsekLog.Info("UnfinishedFlights",
                        $"CommitTree promoted chain-tip rec={tipId} (head={rec.RecordingId ?? "<no-id>"}) " +
                        $"slot={slotListIndex} rp={rp.RewindPointId ?? "<no-rp>"} reason={qualifyReason} " +
                        $"to CommittedProvisional");
                }
            }

            if (deferredToCarry > 0)
                ParsekLog.Verbose("UnfinishedFlights",
                    $"CommitTree: {deferredToCarry.ToString(CultureInfo.InvariantCulture)} recording(s) " +
                    $"of slots committed before left to the continuation-tip carry tree={tree.Id ?? "<no-id>"}");

            int carried = CarryCommittedSlotsToNewContinuationTips(
                tree, committedSnapshot, supersedeForkIds, supersedes,
                ref pendingRows, ref pendingRowsBuilt);

            if (promoted > 0 || tipsPromoted > 0 || carried > 0)
                RecordingStore.BumpStateVersion();
        }

        /// <summary>
        /// The fork ids (<c>NewRecordingId</c>) of every supersede row: a fork's MergeState comes
        /// from SupersedeCommit, never from promotion. Null rows and empty ids are skipped. Pure.
        /// </summary>
        internal static HashSet<string> CollectSupersedeForkIds(
            IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            var supersedeForkIds = new HashSet<string>(StringComparer.Ordinal);
            for (int r = 0; r < supersedes.Count; r++)
            {
                string forkId = supersedes[r]?.NewRecordingId;
                if (!string.IsNullOrEmpty(forkId)) supersedeForkIds.Add(forkId);
            }
            return supersedeForkIds;
        }

        /// <summary>
        /// The first-commit guard of <see cref="ApplyRewindProvisionalMergeStates"/>: a
        /// recording's MergeState may be re-derived only when it has an id, was not already
        /// committed as part of a tree, and is not a supersede fork. Pure.
        /// </summary>
        internal static bool IsFirstCommitForPromotion(
            string id, HashSet<string> alreadyCommittedRecordingIds, HashSet<string> supersedeForkIds)
        {
            return !string.IsNullOrEmpty(id)
                && !alreadyCommittedRecordingIds.Contains(id)
                && !supersedeForkIds.Contains(id);
        }

        /// <summary>
        /// The rows <c>LedgerOrchestrator.NotifyLedgerTreeCommitted</c> will file for
        /// <paramref name="tree"/> (its pure preview), so promotion reads the same retire
        /// set the slot has once they land. Null when the build fails: promotion then
        /// reads the ledger alone, and the load-time value-seal sweep concludes the slot.
        /// </summary>
        private static List<GameAction> BuildPendingCommitRowsForPromotion(RecordingTree tree)
        {
            try
            {
                var preview = LedgerOrchestrator.BuildTreeCommitRowsPreview(tree);
                ParsekLog.Verbose("UnfinishedFlights",
                    $"CommitTree: promotion reads pending commit rows tree={tree?.Id ?? "<no-id>"} " +
                    $"rows={(preview?.Rows.Count ?? 0).ToString(CultureInfo.InvariantCulture)}");
                return preview?.Rows;
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("UnfinishedFlights",
                    $"CommitTree: pending commit row build failed tree={tree?.Id ?? "<no-id>"} " +
                    $"({ex.GetType().Name}: {ex.Message}); promotion reads the ledger alone");
                return null;
            }
        }

        /// <summary>
        /// Rewind Points captured during ordinary staging are born
        /// SessionProvisional with no CreatingSessionId. They must survive the
        /// scene load that presents the merge dialog, but once the owning tree
        /// is accepted they are persistent timeline artifacts and the reaper
        /// may delete them when every slot resolves Immutable.
        /// </summary>
        private static void PromoteNormalStagingRewindPoints(RecordingTree tree)
        {
            if (tree == null || tree.BranchPoints == null || tree.BranchPoints.Count == 0)
                return;

            var scenario = ParsekScenario.Instance;
            if (object.ReferenceEquals(null, scenario) || scenario.RewindPoints == null)
                return;

            HashSet<string> treeRpIds = CollectBranchPointRewindPointIds(tree);
            if (treeRpIds == null || treeRpIds.Count == 0)
                return;

            int promoted = 0;
            for (int i = 0; i < scenario.RewindPoints.Count; i++)
            {
                var rp = scenario.RewindPoints[i];
                if (!IsNormalStagingRewindPointOfTree(rp, treeRpIds)) continue;

                rp.SessionProvisional = false;
                rp.CreatingSessionId = null;
                promoted++;
                ParsekLog.Info("Rewind",
                    $"CommitTree: promoted normal staging rp={rp.RewindPointId} " +
                    $"tree={tree.Id ?? "<no-tree>"} to persistent");
            }

            if (promoted > 0)
                ParsekLog.Info("Rewind",
                    $"CommitTree: promoted {promoted.ToString(CultureInfo.InvariantCulture)} normal staging RP(s)");
        }

        /// <summary>
        /// The rewind point ids the tree's branch points name, or null when none names one
        /// (a null tree or branch point list, null branch points and empty ids name none).
        /// Pure.
        /// </summary>
        internal static HashSet<string> CollectBranchPointRewindPointIds(RecordingTree tree)
        {
            HashSet<string> treeRpIds = null;
            if (tree?.BranchPoints == null) return treeRpIds;
            for (int b = 0; b < tree.BranchPoints.Count; b++)
            {
                var bp = tree.BranchPoints[b];
                if (bp == null || string.IsNullOrEmpty(bp.RewindPointId)) continue;
                if (treeRpIds == null)
                    treeRpIds = new HashSet<string>(StringComparer.Ordinal);
                treeRpIds.Add(bp.RewindPointId);
            }
            return treeRpIds;
        }

        /// <summary>
        /// True for a normal staging rewind point the accepted tree owns: still
        /// session-provisional, no creating Re-Fly session, an id, and named by one of the
        /// tree's branch points. Pure.
        /// </summary>
        internal static bool IsNormalStagingRewindPointOfTree(RewindPoint rp, HashSet<string> treeRpIds)
        {
            if (rp == null) return false;
            if (!rp.SessionProvisional) return false;
            if (!string.IsNullOrEmpty(rp.CreatingSessionId)) return false;
            if (string.IsNullOrEmpty(rp.RewindPointId)) return false;
            if (!treeRpIds.Contains(rp.RewindPointId)) return false;
            return true;
        }

        private static void LogCommitEnds(int marked, string id, string path)
        {
            if (marked > 0)
                ParsekLog.Verbose("Optimizer",
                    $"Split rules v4: commit ends marked={marked.ToString(CultureInfo.InvariantCulture)} " +
                    $"at {path} id={id ?? "<none>"}");
        }

        /// <summary>
        /// Adds tree recordings to committed list, flushes to disk, rebuilds background map,
        /// captures baseline, and creates a milestone.
        /// </summary>
        internal static void FinalizeTreeCommit(
            RecordingTree tree,
            int replaceCommittedTreeIndex = -1,
            ICollection<string> unchangedRouteSourceIds = null)
        {
            // Add all tree recordings to committedRecordings (enables ghost playback).
            // Skip recordings already present (chain segments committed mid-flight
            // by CommitRecordingDirect).
            int addedFromTree;
            int replacedFromTree;
            int preservedRewindSaves;
            int preservedRuntimeFields;
            // Live-vessel PID set for the stale-spawn-stamp guard in
            // PreserveLiveRuntimeFieldsOnReplace. Built once per commit (the set
            // is the same for every recording in the tree). null when no
            // populated vessel set is available, in which case the guard stays
            // inert and preserves spawn state as before (drop only on evidence).
            Dictionary<uint, string> liveVesselGuidsByPid;
            ICollection<uint> liveVesselPids = CollectLiveVesselPidsForReplaceGate(out liveVesselGuidsByPid);
            MergeTreeRecordingsIntoCommitted(
                tree, liveVesselPids, liveVesselGuidsByPid,
                out addedFromTree, out replacedFromTree, out preservedRewindSaves, out preservedRuntimeFields,
                unchangedRouteSourceIds,
                ReFlownSlotRecordingIds(ParsekScenario.Instance?.ActiveReFlySessionMarker, tree.Id));
            if (addedFromTree > 0 || replacedFromTree > 0)
                RecordingStore.BumpStateVersion();
            // Version 4 (design 1.5): the commit's marker on the committed tree (a tree commit
            // and a Re-Fly merge alike), after the stamps of the append and before the pass.
            LogCommitEnds(SplitRuleV4.MarkCommitEnds(tree, ParsekScenario.Instance?.RecordingSupersedes),
                tree.Id, "tree commit");

            // Flush to disk immediately to close the crash window.
            // If RunOptimizationPass runs after this, it will re-dirty modified
            // recordings and flush again with the final optimized state.
            RecordingStore.FlushDirtyCommittedFiles();

            // Ensure RecordedVesselPids is populated (covers runtime-created trees
            // that never went through RecordingTree.Load)
            tree.RebuildBackgroundMap();

            bool updatedCommittedTree = IsCommittedTreeIndex(
                replaceCommittedTreeIndex, RecordingStore.CommittedTrees.Count);
            if (updatedCommittedTree)
            {
                RecordingStore.ReplaceCommittedTreeAt(replaceCommittedTreeIndex, tree);
                RecordingStore.BumpStateVersion();
            }
            else
            {
                RecordingStore.AppendCommittedTreeUnbumped(tree);
            }

            // Every committed tree has its default mission from the commit on, so the first save
            // after it writes the MISSION node with one stable id; the cold-load reconcile stays
            // the backstop. Seeded after AutoGroupTreeRecordings named the root group, through
            // the same seeder that load uses, so the name matches the folder.
            MissionStore.EnsureDefaultForCommittedTree(tree, updatedCommittedTree ? "update" : "commit");

            string commitVerb = updatedCommittedTree ? "Updated committed tree" : "Committed tree";
            RecordingStore.Log($"[Parsek] {commitVerb} '{tree.TreeName}' ({tree.Recordings.Count} recordings). " +
                $"Total committed: {RecordingStore.CommittedRecordings.Count} recordings, {RecordingStore.CommittedTrees.Count} trees");
            if (updatedCommittedTree)
                ParsekLog.Verbose("RecordingStore",
                    $"CommitTree: replaced committed tree index={replaceCommittedTreeIndex} " +
                    $"addedRecordings={addedFromTree} replacedRecordings={replacedFromTree} " +
                    $"preservedRewindSaves={preservedRewindSaves} " +
                    $"preservedRuntimeFields={preservedRuntimeFields}");
            foreach (var rec in tree.Recordings.Values)
                ParsekLog.Verbose("RecordingStore", $"CommitTree: child {rec.DebugName}");

            // Capture a game state baseline at each commit
            GameStateStore.CaptureBaselineIfNeeded();

            // Create a milestone bundling game state events since the previous milestone,
            // up to the tree's last recorded instant (never a predicted tail).
            CreateCommitMilestone(tree.Id, ComputeTreeRecordedEndUT(tree), "tree commit");
        }

        /// <summary>
        /// Puts every recording of <paramref name="tree"/> into the committed list, marked
        /// dirty: one already committed under its id (or as the same instance) is replaced in
        /// place when it is another instance, carrying the live runtime fields over from the
        /// committed copy; any other is appended unbumped. Counts what it added, replaced and
        /// carried. A recording in <paramref name="unchangedRouteSourceIds"/> (an unchanged
        /// route source, <see cref="CollectUnchangedRouteSourceIds"/>) is not forced dirty: its
        /// sidecars already hold its content, and a rewrite would advance the epoch its route
        /// compares. A replaced recording keeps the player's settings of the committed copy
        /// (owner RULE 1, <see cref="PreservePlayerOwnedFieldsOnReplace"/>); ids in
        /// <paramref name="mergeStateFromIncomingIds"/> (the re-flown slot) keep the incoming
        /// merge state.
        /// </summary>
        internal static void MergeTreeRecordingsIntoCommitted(
            RecordingTree tree,
            ICollection<uint> liveVesselPids,
            Dictionary<uint, string> liveVesselGuidsByPid,
            out int addedFromTree,
            out int replacedFromTree,
            out int preservedRewindSaves,
            out int preservedRuntimeFields,
            ICollection<string> unchangedRouteSourceIds = null,
            ICollection<string> mergeStateFromIncomingIds = null)
        {
            addedFromTree = 0;
            replacedFromTree = 0;
            preservedRewindSaves = 0;
            preservedRuntimeFields = 0;
            int keptPlayerSettings = 0;
            foreach (var rec in tree.Recordings.Values)
            {
                if (unchangedRouteSourceIds == null
                    || rec.RecordingId == null
                    || !unchangedRouteSourceIds.Contains(rec.RecordingId))
                    rec.FilesDirty = true;
                int existingIndex = FindCommittedRecordingIndex(rec);
                if (existingIndex >= 0)
                {
                    if (!ReferenceEquals(RecordingStore.CommittedRecordings[existingIndex], rec))
                    {
                        var existing = RecordingStore.CommittedRecordings[existingIndex];
                        bool savePreserved;
                        int otherPreserved;
                        PreserveLiveRuntimeFieldsOnReplace(
                            existing, rec, out savePreserved, out otherPreserved,
                            liveVesselPids, liveVesselGuidsByPid);
                        if (savePreserved) preservedRewindSaves++;
                        preservedRuntimeFields += otherPreserved;
                        if (KeepPlayerOwnedFieldsOnReplace(
                                existing, rec, mergeStateFromIncomingIds, "CommitTree replace") > 0)
                            keptPlayerSettings++;
                        // A predicted crash the player flew again (owner ruling Q1b): its crew
                        // rows go, so the ledger commit after this files the real flight's.
                        LedgerOrchestrator.RetireTakenOverPredictedCrashCrewRows(
                            existing, rec, "CommitTree replace");
                        RecordingStore.ReplaceCommittedAt(existingIndex, rec);
                        replacedFromTree++;
                    }
                    continue;
                }

                RecordingStore.AppendCommittedUnbumped(rec);
                addedFromTree++;
            }
            if (keptPlayerSettings > 0)
                ParsekLog.Info("RecordingStore",
                    $"CommitTree: tree '{tree.Id ?? "<no-id>"}' kept the player's settings " +
                    $"(seal, hide, ghost, loop, groups) on {keptPlayerSettings} replaced committed recording(s)");
        }

        /// <summary>True when <paramref name="index"/> names an existing committed tree slot.</summary>
        internal static bool IsCommittedTreeIndex(int index, int count)
        {
            return index >= 0 && index < count;
        }

        internal static int FindCommittedRecordingIndex(Recording rec)
        {
            if (rec == null) return -1;

            if (!string.IsNullOrEmpty(rec.RecordingId))
            {
                for (int i = 0; i < RecordingStore.CommittedRecordings.Count; i++)
                {
                    var existing = RecordingStore.CommittedRecordings[i];
                    if (existing != null &&
                        string.Equals(existing.RecordingId, rec.RecordingId, StringComparison.Ordinal))
                    {
                        return i;
                    }
                }
            }

            for (int i = 0; i < RecordingStore.CommittedRecordings.Count; i++)
            {
                if (ReferenceEquals(RecordingStore.CommittedRecordings[i], rec))
                    return i;
            }

            return -1;
        }

        /// <summary>
        /// Builds the live-vessel PID set the stale-spawn-stamp guard in
        /// <see cref="PreserveLiveRuntimeFieldsOnReplace"/> consults: the union
        /// of live loaded vessels (<c>FlightGlobals.Vessels</c>) and the
        /// save-shape mirror (<c>HighLogic.CurrentGame.flightState.protoVessels</c>).
        /// The union avoids false "vessel gone" verdicts for both loaded
        /// in-flight vessels (which may not yet be mirrored into
        /// <c>protoVessels</c>) and unloaded background vessels (absent from
        /// <c>FlightGlobals.Vessels</c>).
        ///
        /// <para>Returns <c>null</c> when no populated vessel set is available
        /// (no game / scene without vessels / collection failure). The guard
        /// treats <c>null</c> as "liveness unknown" and preserves spawn state
        /// exactly as before: a stale stamp is dropped only on positive
        /// evidence the vessel is gone, never on missing context. An empty
        /// collected set is normalized to <c>null</c> for the same reason (an
        /// empty set during a transition window must not reset every spawned
        /// recording).</para>
        /// </summary>
        private static HashSet<uint> CollectLiveVesselPidsForReplaceGate(
            out Dictionary<uint, string> guidsByPid)
        {
            HashSet<uint> pids = null;
            guidsByPid = null;
            try
            {
                var vessels = FlightGlobals.Vessels;
                if (vessels != null)
                {
                    pids = new HashSet<uint>();
                    guidsByPid = new Dictionary<uint, string>();
                    for (int i = 0; i < vessels.Count; i++)
                    {
                        var v = vessels[i];
                        if (v != null && v.persistentId != 0u)
                        {
                            pids.Add(v.persistentId);
                            AddLiveVesselGuidForReplaceGate(guidsByPid, v.persistentId,
                                v.id != Guid.Empty ? v.id.ToString("N") : null);
                        }
                    }
                }

                var protoVessels = HighLogic.CurrentGame?.flightState?.protoVessels;
                if (protoVessels != null)
                {
                    if (pids == null) pids = new HashSet<uint>();
                    if (guidsByPid == null) guidsByPid = new Dictionary<uint, string>();
                    for (int i = 0; i < protoVessels.Count; i++)
                    {
                        var pv = protoVessels[i];
                        if (pv != null && pv.persistentId != 0u)
                        {
                            pids.Add(pv.persistentId);
                            AddLiveVesselGuidForReplaceGate(guidsByPid, pv.persistentId,
                                VesselLaunchIdentity.ReadLaunchGuid(pv));
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("RecordingStore",
                    $"CollectLiveVesselPidsForReplaceGate: failed to collect live PIDs " +
                    $"({ex.GetType().Name}); spawn-stamp guard inert for this commit");
                guidsByPid = null;
                return null;
            }

            if (pids == null || pids.Count == 0)
            {
                guidsByPid = null;
                return null;
            }
            return pids;
        }

        /// <summary>
        /// Records one live vessel's launch guid for the replace gate. Two sources disagreeing on
        /// one pid (the loaded vessel and a stale proto mirror) record the guid as unknown, which
        /// keeps the gate on its pid-only behavior for that pid.
        /// </summary>
        internal static void AddLiveVesselGuidForReplaceGate(
            Dictionary<uint, string> guidsByPid, uint pid, string guid)
        {
            if (guidsByPid == null || pid == 0u) return;
            string normalized = VesselLaunchIdentity.NormalizeGuid(guid);
            string prior;
            if (!guidsByPid.TryGetValue(pid, out prior))
            {
                guidsByPid[pid] = normalized;
                return;
            }
            if (prior == null) return;
            if (normalized == null || !string.Equals(prior, normalized, StringComparison.OrdinalIgnoreCase))
                guidsByPid[pid] = null;
        }

        /// <summary>
        /// Pure stale-spawn-stamp test for <see cref="PreserveLiveRuntimeFieldsOnReplace"/>: the
        /// recording's spawn pid names no vessel in <paramref name="liveVesselPids"/>, or it is an
        /// adoption stamp (spawn pid == recorded pid, the craft-baked pid) and the live vessel
        /// with that pid is a conclusively different launch with no link to the recording's
        /// guid and the recording's end snapshot names another launch
        /// (<see cref="VesselLaunchIdentity.SpawnClaimStillHeld"/>): a relaunch of the same
        /// craft does not keep an older launch's stamp alive. A null set means liveness is
        /// unknown (never stale); an unknown live or snapshot guid keeps the stamp.
        /// </summary>
        internal static bool IsSpawnStampStaleForReplace(
            Recording existing,
            ICollection<uint> liveVesselPids,
            IDictionary<uint, string> liveVesselGuidsByPid,
            out bool heldByOtherLaunch,
            Func<Recording, string> snapshotGuidReader = null)
        {
            heldByOtherLaunch = false;
            if (existing == null || liveVesselPids == null || existing.SpawnedVesselPersistentId == 0u)
                return false;
            uint spawnedPid = existing.SpawnedVesselPersistentId;
            if (!liveVesselPids.Contains(spawnedPid))
                return true;
            string liveGuid = null;
            if (liveVesselGuidsByPid != null)
                liveVesselGuidsByPid.TryGetValue(spawnedPid, out liveGuid);
            if (VesselLaunchIdentity.SpawnClaimStillHeld(existing, spawnedPid, liveGuid, snapshotGuidReader))
                return false;
            heldByOtherLaunch = true;
            return true;
        }

        /// <summary>True for a terminal after which the recorded vessel no longer exists.</summary>
        internal static bool EndsWithNoVessel(TerminalState? terminal)
        {
            return terminal == TerminalState.Recovered
                || terminal == TerminalState.Destroyed
                || terminal == TerminalState.Disassembled;
        }

        /// <summary>
        /// Topology-update commits replace <c>committedRecordings[i]</c> wholesale
        /// with the pending tree's instance. The pending-tree path during a
        /// Re-Fly merge does not propagate runtime / spawn-state fields the
        /// live committed instance carries, so without this helper a merge
        /// silently drops:
        /// <list type="bullet">
        ///   <item>The launch-row Rewind save filename + the rewind-reserved
        ///         resource ledger (#573).</item>
        ///   <item>Spawn-state cluster from #264 (`VesselSpawned`,
        ///         `SpawnedVesselPersistentId`, `TerminalSpawnSupersededByRecordingId`,
        ///         spawn attempt / collision / death / abandon / walkback /
        ///         duplicate-blocker counters and flags).</item>
        ///   <item>Terminal-spawn safety state (`TerminalSpawnSafety*`).</item>
        ///   <item>Plain-Rewind-to-Launch suppression metadata
        ///         (`SpawnSuppressedByRewind*`, #573 / #589).</item>
        ///   <item>Diagnostic peaks: `MaxDistanceFromLaunch`,
        ///         `LastAppliedResourceIndex`, `SceneExitSituation`,
        ///         `VesselDestroyed`, `DistanceFromLaunch`, `VesselSituation`.</item>
        /// </list>
        /// Each field copies from <paramref name="existing"/> to
        /// <paramref name="incoming"/> only when the incoming value is at its
        /// default (null/empty/0/-1/NaN/false), so legitimate updates from the
        /// pending tree (e.g. a spawn flag the merge produced) win over the
        /// stale prior value.
        ///
        /// <para><paramref name="liveVesselPids"/> is the stale-spawn-stamp
        /// guard. When supplied (non-null) and <paramref name="existing"/>'s
        /// <c>SpawnedVesselPersistentId</c> names no vessel in the set, the
        /// spawn claim (<c>VesselSpawned</c> + <c>SpawnedVesselPersistentId</c>)
        /// is NOT re-installed onto the replacement, which keeps a Re-Fly merge
        /// from re-stamping a stripped vessel's PID. A stale stamp would
        /// otherwise poison the pid-keyed committed-tree matcher
        /// (<c>ParsekFlight.TryFindCommittedTreeForSpawnedVessel</c>'s
        /// <c>spawnedMatch</c> branch) when a later relaunch of the same craft
        /// recycles the craft-baked PID. Mirrors
        /// <c>ParsekScenario.ReconcileSpawnStateAfterStrip</c>. <c>null</c>
        /// disables the guard (preserve as before) for contexts that cannot
        /// determine liveness.</para>
        /// </summary>
        internal static void PreserveLiveRuntimeFieldsOnReplace(
            Recording existing, Recording incoming,
            out bool savePreserved, out int otherPreserved,
            ICollection<uint> liveVesselPids = null,
            IDictionary<uint, string> liveVesselGuidsByPid = null)
        {
            savePreserved = false;
            otherPreserved = 0;
            if (existing == null || incoming == null) return;

            savePreserved = PreserveRewindLaunchFieldsOnReplace(existing, incoming, ref otherPreserved);

            // A deferred epoch advance from an out-of-band flush of the replaced object
            // must not be lost with it, or the next OnSave would skip the rewrite and keep
            // the preserved epoch for good. Not counted: it is bookkeeping, not a field
            // the pending tree lost, and carrying it costs at most one extra rewrite.
            if (existing.SidecarEpochAdvancePending)
                incoming.SidecarEpochAdvancePending = true;

            // Playback resource cursor.
            if (incoming.LastAppliedResourceIndex == -1
                && existing.LastAppliedResourceIndex != -1)
            {
                incoming.LastAppliedResourceIndex = existing.LastAppliedResourceIndex;
                otherPreserved++;
            }

            PreserveSpawnClaimOnReplace(
                existing, incoming, liveVesselPids, liveVesselGuidsByPid, ref otherPreserved);
            PreserveSpawnCountersOnReplace(existing, incoming, ref otherPreserved);
            PreserveTerminalSpawnSafetyOnReplace(existing, incoming, ref otherPreserved);
            PreserveRewindSuppressionOnReplace(existing, incoming, ref otherPreserved);
            PreserveFinalStateDiagnosticsOnReplace(existing, incoming, ref otherPreserved);
        }

        /// <summary>
        /// The launch save filename and the rewind-reserved resource ledger (#573) of
        /// <see cref="PreserveLiveRuntimeFieldsOnReplace"/>: each copies only when the
        /// replacement is at its default. Returns whether the save filename was copied; every
        /// other copy increments <paramref name="otherPreserved"/>.
        /// </summary>
        internal static bool PreserveRewindLaunchFieldsOnReplace(
            Recording existing, Recording incoming, ref int otherPreserved)
        {
            bool savePreserved = false;
            if (string.IsNullOrEmpty(incoming.RewindSaveFileName)
                && !string.IsNullOrEmpty(existing.RewindSaveFileName))
            {
                incoming.RewindSaveFileName = existing.RewindSaveFileName;
                savePreserved = true;
            }
            if (incoming.RewindReservedFunds == 0
                && existing.RewindReservedFunds != 0)
            {
                incoming.RewindReservedFunds = existing.RewindReservedFunds;
                otherPreserved++;
            }
            if (incoming.RewindReservedScience == 0
                && existing.RewindReservedScience != 0)
            {
                incoming.RewindReservedScience = existing.RewindReservedScience;
                otherPreserved++;
            }
            if (incoming.RewindReservedRep == 0f
                && existing.RewindReservedRep != 0f)
            {
                incoming.RewindReservedRep = existing.RewindReservedRep;
                otherPreserved++;
            }
            return savePreserved;
        }

        /// <summary>
        /// The spawn claim (<c>VesselSpawned</c> + <c>SpawnedVesselPersistentId</c>, #264) of
        /// <see cref="PreserveLiveRuntimeFieldsOnReplace"/>, behind the vesselless-terminal and
        /// stale-spawn-stamp guards.
        /// </summary>
        internal static void PreserveSpawnClaimOnReplace(
            Recording existing, Recording incoming,
            ICollection<uint> liveVesselPids,
            IDictionary<uint, string> liveVesselGuidsByPid,
            ref int otherPreserved)
        {
            // Spawn-state cluster (#264).
            // Each field is preserved only when incoming is at its default for it
            // (the pending tree lost the field) and existing carries a value to
            // propagate. Computed once so the stale-stamp guard's log and the
            // copies below share one source of truth.
            bool copyVesselSpawned = !incoming.VesselSpawned && existing.VesselSpawned;
            bool copySpawnedPid =
                incoming.SpawnedVesselPersistentId == 0u
                && existing.SpawnedVesselPersistentId != 0u;

            // Stale-spawn-stamp guard: when a live-PID set is supplied and the
            // existing recording's spawned PID no longer names any live or
            // save-shape vessel, do NOT re-install the spawn claim. The
            // replacement keeps its default spawn state (VesselSpawned=false,
            // SpawnedVesselPersistentId=0) so the pid-keyed committed-tree
            // matcher cannot mistake a recycled craft pid for this recording.
            // An adoption stamp held by another launch of the craft (same baked pid, a
            // conclusively different launch guid) is stale too.
            bool stampHeldByOtherLaunch;
            bool existingSpawnPidIsStale = IsSpawnStampStaleForReplace(
                existing, liveVesselPids, liveVesselGuidsByPid, out stampHeldByOtherLaunch);
            // A replacement whose own terminal leaves no vessel (Recovered, Destroyed,
            // Disassembled) is never represented by a live spawned vessel, so it never
            // inherits a spawn claim. An in-flight Recover of a resumed spawned vessel
            // commits Recovered at the Space Center BEFORE stock removes the vessel, so the
            // stale guard above still sees the pid live; re-installing the claim there made
            // the next flight's spawn-death pass read the recovery as a death.
            bool incomingEndsVesselless = EndsWithNoVessel(incoming.TerminalStateValue);
            if (incomingEndsVesselless)
            {
                if (copyVesselSpawned || copySpawnedPid)
                    ParsekLog.Info("RecordingStore",
                        $"PreserveLiveRuntimeFieldsOnReplace: spawn stamp " +
                        $"pid={existing.SpawnedVesselPersistentId} not re-installed for recording " +
                        $"\"{incoming.VesselName}\" id={incoming.RecordingId ?? "<none>"}: its terminal " +
                        $"{incoming.TerminalStateValue} leaves no vessel");
            }
            else if (existingSpawnPidIsStale)
            {
                // Log only when the suppression actually prevented a copy, so a
                // recording that already carries its own spawn claim does not
                // produce a false-alarm "dropped" line.
                if (copyVesselSpawned || copySpawnedPid)
                    ParsekLog.Info("RecordingStore",
                        $"PreserveLiveRuntimeFieldsOnReplace: dropped stale spawn stamp " +
                        $"pid={existing.SpawnedVesselPersistentId} for recording " +
                        $"\"{incoming.VesselName}\" id={incoming.RecordingId ?? "<none>"} " +
                        (stampHeldByOtherLaunch
                            ? "(adoption stamp now held by another launch of the craft): "
                            : "(vessel no longer live): ") +
                        $"not re-installed on replacement " +
                        $"(incoming VesselSpawned={incoming.VesselSpawned} " +
                        $"spawnedPid={incoming.SpawnedVesselPersistentId})");
            }
            else
            {
                if (copyVesselSpawned)
                {
                    incoming.VesselSpawned = true;
                    otherPreserved++;
                }
                if (copySpawnedPid)
                {
                    incoming.SpawnedVesselPersistentId = existing.SpawnedVesselPersistentId;
                    otherPreserved++;
                }
            }
        }

        /// <summary>
        /// The terminal-spawn supersede mark and the spawn attempt / collision / abandon /
        /// walkback / duplicate-blocker / death counters and flags (#264) of
        /// <see cref="PreserveLiveRuntimeFieldsOnReplace"/>.
        /// </summary>
        internal static void PreserveSpawnCountersOnReplace(
            Recording existing, Recording incoming, ref int otherPreserved)
        {
            if (string.IsNullOrEmpty(incoming.TerminalSpawnSupersededByRecordingId)
                && !string.IsNullOrEmpty(existing.TerminalSpawnSupersededByRecordingId))
            {
                incoming.TerminalSpawnSupersededByRecordingId =
                    existing.TerminalSpawnSupersededByRecordingId;
                otherPreserved++;
            }
            if (incoming.SpawnAttempts == 0 && existing.SpawnAttempts != 0)
            {
                incoming.SpawnAttempts = existing.SpawnAttempts;
                otherPreserved++;
            }
            if (incoming.CollisionBlockCount == 0 && existing.CollisionBlockCount != 0)
            {
                incoming.CollisionBlockCount = existing.CollisionBlockCount;
                otherPreserved++;
            }
            if (!incoming.SpawnAbandoned && existing.SpawnAbandoned)
            {
                incoming.SpawnAbandoned = true;
                otherPreserved++;
            }
            if (!incoming.WalkbackExhausted && existing.WalkbackExhausted)
            {
                incoming.WalkbackExhausted = true;
                otherPreserved++;
            }
            if (!incoming.DuplicateBlockerRecovered && existing.DuplicateBlockerRecovered)
            {
                incoming.DuplicateBlockerRecovered = true;
                otherPreserved++;
            }
            if (incoming.SpawnDeathCount == 0 && existing.SpawnDeathCount != 0)
            {
                incoming.SpawnDeathCount = existing.SpawnDeathCount;
                otherPreserved++;
            }
        }

        /// <summary>
        /// The terminal-spawn safety state (<c>TerminalSpawnSafety*</c>,
        /// <c>TerminalSpawnNextAttemptUT</c>) of <see cref="PreserveLiveRuntimeFieldsOnReplace"/>.
        /// </summary>
        internal static void PreserveTerminalSpawnSafetyOnReplace(
            Recording existing, Recording incoming, ref int otherPreserved)
        {
            // Terminal-spawn safety state.
            if (!incoming.TerminalSpawnSafetyDeferred && existing.TerminalSpawnSafetyDeferred)
            {
                incoming.TerminalSpawnSafetyDeferred = true;
                otherPreserved++;
            }
            if (!incoming.TerminalSpawnCannotSpawnSafely
                && existing.TerminalSpawnCannotSpawnSafely)
            {
                incoming.TerminalSpawnCannotSpawnSafely = true;
                otherPreserved++;
            }
            if (string.IsNullOrEmpty(incoming.TerminalSpawnSafetyReasonCode)
                && !string.IsNullOrEmpty(existing.TerminalSpawnSafetyReasonCode))
            {
                incoming.TerminalSpawnSafetyReasonCode = existing.TerminalSpawnSafetyReasonCode;
                otherPreserved++;
            }
            if (string.IsNullOrEmpty(incoming.TerminalSpawnSafetyReason)
                && !string.IsNullOrEmpty(existing.TerminalSpawnSafetyReason))
            {
                incoming.TerminalSpawnSafetyReason = existing.TerminalSpawnSafetyReason;
                otherPreserved++;
            }
            if (double.IsNaN(incoming.TerminalSpawnSafetyDecisionUT)
                && !double.IsNaN(existing.TerminalSpawnSafetyDecisionUT))
            {
                incoming.TerminalSpawnSafetyDecisionUT = existing.TerminalSpawnSafetyDecisionUT;
                otherPreserved++;
            }
            if (double.IsNaN(incoming.TerminalSpawnNextAttemptUT)
                && !double.IsNaN(existing.TerminalSpawnNextAttemptUT))
            {
                incoming.TerminalSpawnNextAttemptUT = existing.TerminalSpawnNextAttemptUT;
                otherPreserved++;
            }
        }

        /// <summary>
        /// The Plain-Rewind-to-Launch spawn suppression metadata (#573 / #589) of
        /// <see cref="PreserveLiveRuntimeFieldsOnReplace"/>.
        /// </summary>
        internal static void PreserveRewindSuppressionOnReplace(
            Recording existing, Recording incoming, ref int otherPreserved)
        {
            // Plain-Rewind-to-Launch suppression metadata (#573 / #589).
            if (!incoming.SpawnSuppressedByRewind && existing.SpawnSuppressedByRewind)
            {
                incoming.SpawnSuppressedByRewind = true;
                otherPreserved++;
            }
            if (string.IsNullOrEmpty(incoming.SpawnSuppressedByRewindReason)
                && !string.IsNullOrEmpty(existing.SpawnSuppressedByRewindReason))
            {
                incoming.SpawnSuppressedByRewindReason = existing.SpawnSuppressedByRewindReason;
                otherPreserved++;
            }
            if (double.IsNaN(incoming.SpawnSuppressedByRewindUT)
                && !double.IsNaN(existing.SpawnSuppressedByRewindUT))
            {
                incoming.SpawnSuppressedByRewindUT = existing.SpawnSuppressedByRewindUT;
                otherPreserved++;
            }
        }

        /// <summary>
        /// The diagnostic peaks and final-state metadata (situation, distances, destroyed flag)
        /// of <see cref="PreserveLiveRuntimeFieldsOnReplace"/>. A Destroyed replacement never
        /// takes back a cleared situation. The destroyed flag copies only onto a replacement
        /// that has no terminal yet or ends Destroyed itself: a replacement whose own terminal
        /// says the vessel survived (or was recovered, docked, ...) keeps its own verdict. The
        /// destroyed state the replacement ends with is decided once, before any copy, so both
        /// situation guards read the same answer.
        /// </summary>
        internal static void PreserveFinalStateDiagnosticsOnReplace(
            Recording existing, Recording incoming, ref int otherPreserved)
        {
            bool copyDestroyed = ShouldCopyDestroyedFlagOnReplace(existing, incoming);
            if (!incoming.VesselDestroyed && existing.VesselDestroyed && !copyDestroyed)
                ParsekLog.Info("RecordingStore",
                    $"PreserveLiveRuntimeFieldsOnReplace: destroyed flag not copied onto recording " +
                    $"\"{incoming.VesselName}\" id={incoming.RecordingId ?? "<none>"}: its own terminal " +
                    $"{incoming.TerminalStateValue} is not Destroyed");
            bool endsDestroyed = incoming.VesselDestroyed || copyDestroyed;

            // Diagnostic peaks / final-state metadata.
            // SceneExitSituation: do not resurrect a stale pre-destruction value when
            // the incoming recording carries a Destroyed terminal. MarkDestroyedAtTerminal
            // intentionally clears the field to -1, and treating that as "incoming
            // hasn't set it" would copy stale "Landed/Orbiting" data back over the
            // sealed Destroyed verdict on every commit/replace cycle.
            if (incoming.SceneExitSituation == -1
                && existing.SceneExitSituation != -1
                && !endsDestroyed)
            {
                incoming.SceneExitSituation = existing.SceneExitSituation;
                otherPreserved++;
            }
            if (incoming.MaxDistanceFromLaunch == 0
                && existing.MaxDistanceFromLaunch != 0)
            {
                incoming.MaxDistanceFromLaunch = existing.MaxDistanceFromLaunch;
                otherPreserved++;
            }
            if (incoming.DistanceFromLaunch == 0 && existing.DistanceFromLaunch != 0)
            {
                incoming.DistanceFromLaunch = existing.DistanceFromLaunch;
                otherPreserved++;
            }
            if (copyDestroyed)
            {
                incoming.VesselDestroyed = true;
                otherPreserved++;
            }
            // VesselSituation: same rationale as SceneExitSituation above —
            // MarkDestroyedAtTerminal clears the human-readable string and a commit
            // cycle would otherwise copy "Landed on Kerbin" back from the existing
            // pre-destruction recording.
            if (string.IsNullOrEmpty(incoming.VesselSituation)
                && !string.IsNullOrEmpty(existing.VesselSituation)
                && !endsDestroyed)
            {
                incoming.VesselSituation = existing.VesselSituation;
                otherPreserved++;
            }
        }

        /// <summary>
        /// Whether a replace commit copies <c>VesselDestroyed</c> from the committed recording
        /// onto its replacement: only when the replacement does not carry it, the committed
        /// copy does, and the replacement's own terminal is unset or Destroyed. A set terminal
        /// that is not Destroyed is the replacement's own verdict that the vessel did not die.
        /// </summary>
        internal static bool ShouldCopyDestroyedFlagOnReplace(Recording existing, Recording incoming)
        {
            if (existing == null || incoming == null) return false;
            if (incoming.VesselDestroyed || !existing.VesselDestroyed) return false;
            return !incoming.TerminalStateValue.HasValue
                || incoming.TerminalStateValue.Value == TerminalState.Destroyed;
        }

        /// <summary>
        /// Bug fix-refly-abandon-and-fork-persist §Bug2a: union the active-
        /// Re-Fly incoming tree's NEW recordings and branch points into the
        /// existing committed tree IN PLACE. Used by <see cref="CommitTree"/>
        /// when <see cref="ShouldReplaceCommittedTree"/> rejected the
        /// incoming as "not richer" / "missing-existing-ids" but the live
        /// Re-Fly session marker (<paramref name="marker"/>) names this
        /// tree — that combination means the incoming is a legitimate
        /// active-session partial view (trim-scope=ActiveRecOnly may have
        /// pruned BPs/recordings) and we want to keep the pre-existing
        /// content alongside the session's new fork.
        ///
        /// <para><b>Union semantics</b>:
        /// <list type="bullet">
        ///   <item><description>
        ///     Recordings keyed by <c>RecordingId</c>: incoming-only ids
        ///     are added to <paramref name="existing"/>; ids present in
        ///     both have the incoming value swapped in (the active session
        ///     authored the more recent state); existing-only ids are
        ///     kept untouched (the pre-Re-Fly debris / pre-rewind chain
        ///     content that the session never touched).
        ///     <para><b>Player-owned fields</b>: the shared-id swap is
        ///     by-reference, so every field the existing committed copy
        ///     gained after the live copy was taken would be replaced with
        ///     the live copy's older value. The settings the player owns
        ///     (seal / stash, hide, ghost on / off, loop, groups) are copied
        ///     back from the existing copy first (owner RULE 1,
        ///     <see cref="PreservePlayerOwnedFieldsOnReplace"/>); the
        ///     re-flown slot's own recordings keep the incoming merge state.
        ///     A new field the player can change on a committed recording
        ///     belongs in that list.</para>
        ///   </description></item>
        ///   <item><description>
        ///     <c>BranchPoints</c> keyed by <c>Id</c>: same union shape.
        ///   </description></item>
        ///   <item><description>
        ///     <c>RootRecordingId</c>: keep existing if non-null, else
        ///     adopt incoming.
        ///   </description></item>
        ///   <item><description>
        ///     <c>ActiveRecordingId</c>: when the live marker is present,
        ///     prefer the incoming value (the active session is the
        ///     authority on what "active recording" means right now);
        ///     report whether the swap happened via the out parameter.
        ///   </description></item>
        /// </list>
        /// </para>
        ///
        /// Returns true on success. Returns false (with all out params
        /// zeroed) only when inputs are null or fundamentally
        /// inconsistent — the strict-replace fallback below handles
        /// duplicate-skip semantics in that case.
        /// </summary>
        internal static bool TryUnionActiveReFlyTreeIntoCommitted(
            RecordingTree existing,
            RecordingTree incoming,
            ReFlySessionMarker marker,
            out int addedRecs,
            out int addedBps,
            out bool activeIdSwapped)
        {
            addedRecs = 0;
            addedBps = 0;
            activeIdSwapped = false;
            if (marker == null) return false;
            return TryUnionLiveCopyIntoCommitted(
                existing, incoming, ReFlownSlotRecordingIds(marker, existing?.Id ?? incoming?.Id),
                out addedRecs, out addedBps, out activeIdSwapped);
        }

        /// <summary>
        /// The union both live-copy commits share (an active Re-Fly tree,
        /// <see cref="TryUnionActiveReFlyTreeIntoCommitted"/>, and a committed vessel flown
        /// again, owner RULE 3): incoming-only recordings and branch points are added, shared
        /// recordings take the incoming instance with the player's settings kept
        /// (<see cref="UnionRecordingsInto"/>), existing-only ids stay, the root id is adopted
        /// only when missing and the incoming active id wins. False (outs zeroed) on null input.
        /// </summary>
        internal static bool TryUnionLiveCopyIntoCommitted(
            RecordingTree existing,
            RecordingTree incoming,
            ICollection<string> mergeStateFromIncomingIds,
            out int addedRecs,
            out int addedBps,
            out bool activeIdSwapped)
        {
            addedRecs = 0;
            addedBps = 0;
            activeIdSwapped = false;
            if (existing == null || incoming == null) return false;
            if (existing.Recordings == null || incoming.Recordings == null) return false;

            addedRecs = UnionRecordingsInto(existing, incoming, mergeStateFromIncomingIds);
            addedBps = UnionBranchPointsInto(existing, incoming);
            AdoptMissingRootRecordingId(existing, incoming);
            activeIdSwapped = AdoptIncomingActiveRecordingId(existing, incoming);

            // RebuildBackgroundMap: the recordings dict just changed.
            existing.RebuildBackgroundMap();
            return true;
        }

        /// <summary>
        /// Union of the recordings: adds incoming-only ids, overwrites a shared id with the
        /// incoming instance, keeps existing-only ids. Skips empty keys and null values.
        /// A shared id keeps the player's settings of the replaced instance (owner RULE 1,
        /// <see cref="PreservePlayerOwnedFieldsOnReplace"/>); ids in
        /// <paramref name="mergeStateFromIncomingIds"/> keep the incoming merge state.
        /// Returns how many ids were added.
        /// </summary>
        internal static int UnionRecordingsInto(RecordingTree existing, RecordingTree incoming,
            ICollection<string> mergeStateFromIncomingIds = null)
        {
            int addedRecs = 0;
            // Union recordings: add incoming-only, overwrite shared, keep
            // existing-only.
            foreach (var kvp in incoming.Recordings)
            {
                if (string.IsNullOrEmpty(kvp.Key) || kvp.Value == null) continue;
                if (existing.Recordings.ContainsKey(kvp.Key))
                {
                    if (!ReferenceEquals(existing.Recordings[kvp.Key], kvp.Value))
                    {
                        KeepPlayerOwnedFieldsOnReplace(
                            existing.Recordings[kvp.Key], kvp.Value, mergeStateFromIncomingIds,
                            "UnionRecordingsInto");
                        existing.Recordings[kvp.Key] = kvp.Value;
                    }
                }
                else
                {
                    existing.Recordings.Add(kvp.Key, kvp.Value);
                    addedRecs++;
                }
            }
            return addedRecs;
        }

        /// <summary>
        /// Owner RULE 1 ("Always keep them"): the settings the player owns on a committed
        /// recording win over the copy that replaces it. A live copy of a committed tree (a
        /// Re-Fly tree, a resumed committed vessel, a quicksave of either) holds the values
        /// from before the player changed them, so without this a union or replace commit
        /// reverts a Seal or Stash (<see cref="Recording.MergeState"/>), hide, ghost on / off,
        /// loop and group changes made meanwhile. The fields, copied from
        /// <paramref name="existing"/> onto <paramref name="incoming"/>:
        /// <see cref="Recording.MergeState"/> (unless <paramref name="keepIncomingMergeState"/>,
        /// set for the re-flown slot's own recordings, whose merge state the Re-Fly commit
        /// owns), <see cref="Recording.Hidden"/>, <see cref="Recording.PlaybackEnabled"/>,
        /// <see cref="Recording.LoopPlayback"/>, <see cref="Recording.LoopIntervalSeconds"/>,
        /// <see cref="Recording.LoopTimeUnit"/>, <see cref="Recording.LoopStartUT"/>,
        /// <see cref="Recording.LoopEndUT"/>, <see cref="Recording.LoopAnchorVesselId"/>,
        /// <see cref="Recording.LoopAnchorBodyName"/> and <see cref="Recording.RecordingGroups"/>
        /// (a copy of the list); the folder and settings holds are kept (a bit set on either side
        /// stays set). Returns how many fields differed and were restored, and names
        /// them in <paramref name="fields"/> (comma-separated, empty when none). Pure.
        /// </summary>
        internal static int PreservePlayerOwnedFieldsOnReplace(
            Recording existing, Recording incoming, bool keepIncomingMergeState, out string fields)
        {
            fields = "";
            if (existing == null || incoming == null || ReferenceEquals(existing, incoming))
                return 0;

            var restored = new List<string>();
            if (!keepIncomingMergeState && incoming.MergeState != existing.MergeState)
            {
                incoming.MergeState = existing.MergeState;
                restored.Add("MergeState");
            }
            if (incoming.Hidden != existing.Hidden)
            {
                incoming.Hidden = existing.Hidden;
                restored.Add("Hidden");
            }
            if (incoming.PlaybackEnabled != existing.PlaybackEnabled)
            {
                incoming.PlaybackEnabled = existing.PlaybackEnabled;
                restored.Add("PlaybackEnabled");
            }
            if (incoming.LoopPlayback != existing.LoopPlayback)
            {
                incoming.LoopPlayback = existing.LoopPlayback;
                restored.Add("LoopPlayback");
            }
            if (!SameDouble(incoming.LoopIntervalSeconds, existing.LoopIntervalSeconds))
            {
                incoming.LoopIntervalSeconds = existing.LoopIntervalSeconds;
                restored.Add("LoopIntervalSeconds");
            }
            if (incoming.LoopTimeUnit != existing.LoopTimeUnit)
            {
                incoming.LoopTimeUnit = existing.LoopTimeUnit;
                restored.Add("LoopTimeUnit");
            }
            if (!SameDouble(incoming.LoopStartUT, existing.LoopStartUT))
            {
                incoming.LoopStartUT = existing.LoopStartUT;
                restored.Add("LoopStartUT");
            }
            if (!SameDouble(incoming.LoopEndUT, existing.LoopEndUT))
            {
                incoming.LoopEndUT = existing.LoopEndUT;
                restored.Add("LoopEndUT");
            }
            if (incoming.LoopAnchorVesselId != existing.LoopAnchorVesselId)
            {
                incoming.LoopAnchorVesselId = existing.LoopAnchorVesselId;
                restored.Add("LoopAnchorVesselId");
            }
            if (!string.Equals(incoming.LoopAnchorBodyName, existing.LoopAnchorBodyName, StringComparison.Ordinal))
            {
                incoming.LoopAnchorBodyName = existing.LoopAnchorBodyName;
                restored.Add("LoopAnchorBodyName");
            }
            if (!SameOrderedStrings(incoming.RecordingGroups, existing.RecordingGroups))
            {
                incoming.RecordingGroups = existing.RecordingGroups != null
                    ? new List<string>(existing.RecordingGroups)
                    : null;
                restored.Add("RecordingGroups");
            }
            if (existing.FolderMergeHold && !incoming.FolderMergeHold)
            {
                incoming.FolderMergeHold = true;
                restored.Add("FolderMergeHold");
            }
            if ((existing.SettingsHold & ~incoming.SettingsHold) != 0)
            {
                incoming.SettingsHold |= existing.SettingsHold;
                restored.Add("SettingsHold");
            }

            fields = string.Join(",", restored.ToArray());
            return restored.Count;
        }

        private static bool SameOrderedStrings(List<string> left, List<string> right)
        {
            int leftCount = left?.Count ?? 0;
            int rightCount = right?.Count ?? 0;
            if (leftCount != rightCount) return false;
            for (int i = 0; i < leftCount; i++)
                if (!string.Equals(left[i], right[i], StringComparison.Ordinal))
                    return false;
            return true;
        }

        /// <summary>
        /// The recordings of the slot a live Re-Fly re-flies (the marker's provisional, origin
        /// and supersede target) when <paramref name="marker"/> names <paramref name="treeId"/>:
        /// the Re-Fly commit owns their merge state, so the player-field carry leaves it alone.
        /// Null when there is no marker or it names another tree. Pure.
        /// </summary>
        internal static HashSet<string> ReFlownSlotRecordingIds(ReFlySessionMarker marker, string treeId)
        {
            if (marker == null || string.IsNullOrEmpty(treeId)
                || !string.Equals(marker.TreeId, treeId, StringComparison.Ordinal))
                return null;
            var ids = new HashSet<string>(StringComparer.Ordinal);
            if (!string.IsNullOrEmpty(marker.ActiveReFlyRecordingId)) ids.Add(marker.ActiveReFlyRecordingId);
            if (!string.IsNullOrEmpty(marker.OriginChildRecordingId)) ids.Add(marker.OriginChildRecordingId);
            if (!string.IsNullOrEmpty(marker.SupersedeTargetId)) ids.Add(marker.SupersedeTargetId);
            return ids;
        }

        /// <summary>
        /// Runs <see cref="PreservePlayerOwnedFieldsOnReplace"/> for one replaced recording and
        /// logs what it kept (one Verbose line per recording that had something to keep; a
        /// tree commit replaces at most the tree's recordings). Returns the restored count.
        /// </summary>
        private static int KeepPlayerOwnedFieldsOnReplace(
            Recording existing, Recording incoming, ICollection<string> mergeStateFromIncomingIds,
            string context)
        {
            bool keepIncomingMergeState = mergeStateFromIncomingIds != null
                && incoming?.RecordingId != null
                && mergeStateFromIncomingIds.Contains(incoming.RecordingId);
            int restored = PreservePlayerOwnedFieldsOnReplace(
                existing, incoming, keepIncomingMergeState, out string fields);
            if (restored > 0)
                ParsekLog.Verbose("RecordingStore",
                    $"{context}: kept the player's settings of the committed copy " +
                    $"rec={incoming.RecordingId ?? "<no-id>"} fields=[{fields}] " +
                    $"mergeStateFromIncoming={keepIncomingMergeState}");
            return restored;
        }

        /// <summary>
        /// Union of the branch points by id: appends each incoming branch point whose id the
        /// existing list does not hold (creating the list when it is null). Returns how many
        /// were appended.
        /// </summary>
        internal static int UnionBranchPointsInto(RecordingTree existing, RecordingTree incoming)
        {
            int addedBps = 0;
            // Union branch points (by Id).
            if (incoming.BranchPoints != null)
            {
                if (existing.BranchPoints == null)
                    existing.BranchPoints = new List<BranchPoint>();
                var existingBpIds = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < existing.BranchPoints.Count; i++)
                {
                    var bp = existing.BranchPoints[i];
                    if (bp != null && !string.IsNullOrEmpty(bp.Id))
                        existingBpIds.Add(bp.Id);
                }
                for (int i = 0; i < incoming.BranchPoints.Count; i++)
                {
                    var bp = incoming.BranchPoints[i];
                    if (bp == null || string.IsNullOrEmpty(bp.Id)) continue;
                    if (!existingBpIds.Contains(bp.Id))
                    {
                        existing.BranchPoints.Add(bp);
                        addedBps++;
                    }
                }
            }
            return addedBps;
        }

        /// <summary>Keeps the existing root id when set; else adopts a set incoming one.</summary>
        internal static void AdoptMissingRootRecordingId(RecordingTree existing, RecordingTree incoming)
        {
            // Root id: keep existing if set; else adopt incoming.
            if (string.IsNullOrEmpty(existing.RootRecordingId)
                && !string.IsNullOrEmpty(incoming.RootRecordingId))
            {
                existing.RootRecordingId = incoming.RootRecordingId;
            }
        }

        /// <summary>
        /// Adopts a set incoming active id that differs from the existing one; returns whether
        /// it did.
        /// </summary>
        internal static bool AdoptIncomingActiveRecordingId(RecordingTree existing, RecordingTree incoming)
        {
            // Active id: prefer incoming when an active marker exists. The
            // marker is the authority on "what the user is doing now". The
            // splitter's Step 2.12 promotion may have already promoted
            // incoming.ActiveRecordingId from HEAD to TIP; the migrate
            // helper (§Bug2b) may further promote it to the fork. Either
            // way the incoming value is what we want.
            if (!string.IsNullOrEmpty(incoming.ActiveRecordingId)
                && !string.Equals(existing.ActiveRecordingId,
                                  incoming.ActiveRecordingId,
                                  StringComparison.Ordinal))
            {
                existing.ActiveRecordingId = incoming.ActiveRecordingId;
                return true;
            }
            return false;
        }

        /// <summary>
        /// Internal shim that lets <c>MergeJournalOrchestrator.
        /// MigrateActiveReFlyForkIntoCommittedTree</c> call the
        /// union helper. The same union logic is used by
        /// <see cref="CommitTree"/>'s active-Re-Fly path and by the
        /// merge journal's new <c>TreeMerge</c> phase; centralizing the
        /// semantics in <see cref="TryUnionActiveReFlyTreeIntoCommitted"/>
        /// keeps the two call sites consistent. Returns whether the helper
        /// produced a successful union; the shim drops the
        /// <c>activeIdSwapped</c> out param because the merge-phase caller
        /// reads <c>committedTree.ActiveRecordingId</c> directly to build
        /// its log line.
        ///
        /// <para><b>Only caller</b>:
        /// <c>MergeJournalOrchestrator.MigrateActiveReFlyForkIntoCommittedTree</c>
        /// at the <c>TreeMerge</c> phase. If you're adding a third caller
        /// or generalizing the union semantics, audit both call sites for
        /// the "marker present + tree id matches" precondition this
        /// helper inherits from the callee.</para>
        /// </summary>
        internal static bool UnionActiveReFlyTreeIntoCommittedForMerge(
            RecordingTree existing, RecordingTree incoming, ReFlySessionMarker marker,
            out int addedRecs, out int addedBps)
        {
            return TryUnionActiveReFlyTreeIntoCommitted(
                existing, incoming, marker, out addedRecs, out addedBps, out _);
        }

        internal static bool ShouldReplaceCommittedTree(
            RecordingTree existing,
            RecordingTree incoming,
            out string reason)
        {
            reason = "no-topology-change";
            if (existing == null || incoming == null)
                return false;

            int existingRecordingCount = existing.Recordings?.Count ?? 0;
            int incomingRecordingCount = incoming.Recordings?.Count ?? 0;
            int existingBranchCount = existing.BranchPoints?.Count ?? 0;
            int incomingBranchCount = incoming.BranchPoints?.Count ?? 0;
            if (incomingRecordingCount < existingRecordingCount ||
                incomingBranchCount < existingBranchCount)
            {
                reason =
                    $"incoming-not-richer oldRecordings={existingRecordingCount} " +
                    $"newRecordings={incomingRecordingCount} oldBranchPoints={existingBranchCount} " +
                    $"newBranchPoints={incomingBranchCount}";
                return false;
            }

            int missingRecordingIds = CountMissingRecordingIds(existing, incoming);
            int missingBranchPointIds = CountMissingBranchPointIds(existing, incoming);
            if (missingRecordingIds > 0 || missingBranchPointIds > 0)
            {
                reason =
                    $"incoming-missing-existing-ids missingRecordingIds={missingRecordingIds} " +
                    $"missingBranchPointIds={missingBranchPointIds}";
                return false;
            }

            int newRecordingIds = CountNewRecordingIds(existing, incoming);
            int newBranchPointIds = CountNewBranchPointIds(existing, incoming);
            bool rootChanged = !string.Equals(
                existing.RootRecordingId,
                incoming.RootRecordingId,
                StringComparison.Ordinal);
            bool activeChanged = !string.Equals(
                existing.ActiveRecordingId,
                incoming.ActiveRecordingId,
                StringComparison.Ordinal);
            bool recordingTopologyChanged = HasRecordingTopologyDifference(existing, incoming);
            bool branchTopologyChanged = HasBranchPointTopologyDifference(existing, incoming);
            bool recordingPayloadChanged = HasRecordingPayloadDifference(existing, incoming);

            bool replace =
                newRecordingIds > 0 ||
                newBranchPointIds > 0 ||
                rootChanged ||
                activeChanged ||
                recordingTopologyChanged ||
                branchTopologyChanged ||
                recordingPayloadChanged;

            reason =
                $"newRecordingIds={newRecordingIds} newBranchPointIds={newBranchPointIds} " +
                $"rootChanged={rootChanged} activeChanged={activeChanged} " +
                $"recordingTopologyChanged={recordingTopologyChanged} " +
                $"branchTopologyChanged={branchTopologyChanged} " +
                $"recordingPayloadChanged={recordingPayloadChanged}";
            return replace;
        }

        internal static int CountNewRecordingIds(RecordingTree existing, RecordingTree incoming)
        {
            if (existing?.Recordings == null || incoming?.Recordings == null)
                return 0;

            int count = 0;
            foreach (var id in incoming.Recordings.Keys)
            {
                if (!existing.Recordings.ContainsKey(id))
                    count++;
            }

            return count;
        }

        internal static int CountMissingRecordingIds(RecordingTree existing, RecordingTree incoming)
        {
            if (existing?.Recordings == null || incoming?.Recordings == null)
                return 0;

            int count = 0;
            foreach (var id in existing.Recordings.Keys)
            {
                if (!incoming.Recordings.ContainsKey(id))
                    count++;
            }

            return count;
        }

        internal static int CountNewBranchPointIds(RecordingTree existing, RecordingTree incoming)
        {
            if (existing?.BranchPoints == null || incoming?.BranchPoints == null)
                return 0;

            var existingIds = new HashSet<string>(
                existing.BranchPoints
                    .Where(bp => bp != null && !string.IsNullOrEmpty(bp.Id))
                    .Select(bp => bp.Id),
                StringComparer.Ordinal);

            int count = 0;
            foreach (var bp in incoming.BranchPoints)
            {
                if (bp != null &&
                    !string.IsNullOrEmpty(bp.Id) &&
                    !existingIds.Contains(bp.Id))
                {
                    count++;
                }
            }

            return count;
        }

        internal static int CountMissingBranchPointIds(RecordingTree existing, RecordingTree incoming)
        {
            if (existing?.BranchPoints == null || incoming?.BranchPoints == null)
                return 0;

            var incomingIds = new HashSet<string>(
                incoming.BranchPoints
                    .Where(bp => bp != null && !string.IsNullOrEmpty(bp.Id))
                    .Select(bp => bp.Id),
                StringComparer.Ordinal);

            int count = 0;
            foreach (var bp in existing.BranchPoints)
            {
                if (bp != null &&
                    !string.IsNullOrEmpty(bp.Id) &&
                    !incomingIds.Contains(bp.Id))
                {
                    count++;
                }
            }

            return count;
        }

        /// <summary>
        /// Commits the pending tree to the timeline. Returns false when nothing was committed:
        /// no pending tree, or <see cref="CommitTree"/> skipped it as a duplicate of a committed
        /// tree. A skipped tree is dropped from the slot all the same: kept pending it would be
        /// skipped again by every route (the dialog, both outside-flight auto-commits) and would
        /// hold the rewind / fast-forward gates for good with nothing to discard it. The caller
        /// must not report a merge on false.
        /// </summary>
        public static bool CommitPendingTree()
        {
            var pending = PendingTreeSlot.PendingTree;
            if (pending == null)
            {
                ParsekLog.Verbose("RecordingStore", "CommitPendingTree called with no pending tree");
                return false;
            }

            if (!CommitTree(pending))
            {
                ParsekLog.Warn("RecordingStore",
                    $"CommitPendingTree: tree id='{pending.Id}' name='{pending.TreeName}' " +
                    $"recordings={pending.Recordings?.Count ?? 0} was skipped as a duplicate of the " +
                    "committed tree - nothing committed, pending slot cleared");
                PendingTreeSlot.ClearSlot();
                return false;
            }
            PendingTreeSlot.ClearSlot();
            return true;
        }

        /// <summary>
        /// The committed tree a caller must use after <see cref="CommitTree"/> /
        /// <see cref="CommitPendingTree"/>: the committed tree with <paramref name="tree"/>'s id,
        /// else <paramref name="tree"/> itself. A RULE 3 union folds the incoming copy INTO the
        /// existing committed object and drops the copy, so the optimizer pass that follows adds
        /// its split tails only to the committed tree; the ledger notify and the leaf spawn must
        /// read that one. One Info line when the two differ.
        /// </summary>
        internal static RecordingTree ResolveCommittedTreeAfterCommit(RecordingTree tree, string context)
        {
            if (tree == null) return null;
            RecordingTree committed = RecordingStore.FindCommittedTreeById(tree.Id);
            if (committed == null || ReferenceEquals(committed, tree))
                return tree;
            ParsekLog.Info("RecordingStore",
                $"ResolveCommittedTreeAfterCommit ({context ?? "<none>"}): tree id='{tree.Id}' was " +
                $"unioned into the committed tree; using it (incomingRecordings=" +
                $"{(tree.Recordings?.Count ?? 0).ToString(CultureInfo.InvariantCulture)} " +
                $"committedRecordings={(committed.Recordings?.Count ?? 0).ToString(CultureInfo.InvariantCulture)})");
            return committed;
        }
    }
}
