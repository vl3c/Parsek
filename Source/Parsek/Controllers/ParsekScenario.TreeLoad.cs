using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using Parsek.Logistics;
using UnityEngine;

namespace Parsek
{
    // Loading the committed recording trees from the scenario node and dropping the recordings
    // whose sidecars failed to hydrate.
    public partial class ParsekScenario
    {
        /// <summary>
        /// Per-tree step of <see cref="LoadRecordingTrees"/>: loads every recording's sidecar files,
        /// counting the recordings that failed to hydrate and, of those, the synthetic-fixture markers
        /// (no .prec and no points, the shape of an injected test recording).
        /// </summary>
        internal static void LoadRecordingTreesPhaseHydrateSidecars(RecordingTree tree, out int sidecarHydrationFailures, out int syntheticFixtureFailures)
        {
            sidecarHydrationFailures = 0;
            syntheticFixtureFailures = 0;

            // Load bulk data from external files for each recording in the tree.
            foreach (var rec in tree.Recordings.Values)
            {
                if (!RecordingSidecarStore.LoadRecordingFiles(rec))
                {
                    sidecarHydrationFailures++;
                    // Bug #422: distinguish synthetic-fixture markers (no .prec sidecar,
                    // zero trajectory points — expected for injected test recordings)
                    // from genuine degradations (parse error, id mismatch, stale epoch,
                    // snapshot failure, etc). The per-recording INFO line already
                    // describes the synthetic case; the roll-up WARN would duplicate it.
                    if (IsSyntheticFixtureSidecarMarker(rec))
                        syntheticFixtureFailures++;
                }
            }
        }

        /// <summary>
        /// Per-tree step of <see cref="LoadRecordingTrees"/>: adds the tree's recordings to the committed
        /// list for ghost playback and adds their counts to the load summary's running totals.
        /// </summary>
        internal static void LoadRecordingTreesPhaseAddTreeRecordingsToCommitted(RecordingTree tree, ref int treeRecCount, ref int treeTotalPoints, ref int treeTotalOrbitSegments, ref int treeTotalPartEvents, ref int treeWithTrackSections, ref int treeWithSnapshots)
        {
            foreach (var rec in tree.Recordings.Values)
            {
                RecordingStore.AddCommittedInternal(rec);
                treeRecCount++;
                treeTotalPoints += rec.Points.Count;
                treeTotalOrbitSegments += rec.OrbitSegments.Count;
                treeTotalPartEvents += rec.PartEvents.Count;
                if (rec.TrackSections != null && rec.TrackSections.Count > 0) treeWithTrackSections++;
                if (rec.VesselSnapshot != null) treeWithSnapshots++;
            }
        }

        /// <summary>
        /// After a cold load restored its trees: the FOLDERS membership of every recording now in
        /// memory (committed, pending, the pending tree an active restore parked) is carried by
        /// that recording; only the membership of recordings this build did not load stays
        /// retained, so a recording deleted later never comes back into a folder. Then the
        /// folders a player made by hand fold back into the missions' own folders.
        /// </summary>
        internal static void HandFolderMembershipToLoadedRecordings()
        {
            RecordingTree parked = DropRetainedFolderMembershipOfLoadedRecordings();
            FoldBackManualFoldersAfterColdLoad(parked);
        }

        /// <summary>The membership half of <see cref="HandFolderMembershipToLoadedRecordings"/>;
        /// returns the pending tree an active restore parked (or null).</summary>
        internal static RecordingTree DropRetainedFolderMembershipOfLoadedRecordings()
        {
            var ids = new List<string>();
            foreach (Recording rec in RecordingFileJanitor.BuildKnownRecordingsForCleanup())
            {
                if (rec != null && !string.IsNullOrEmpty(rec.RecordingId))
                    ids.Add(rec.RecordingId);
            }
            RecordingTree parked = PendingTreeSlot.SavedPendingTreeDuringActiveRestore;
            if (parked != null && parked.Recordings != null)
                ids.AddRange(parked.Recordings.Keys);
            GroupHierarchyStore.DropRetainedMembershipOfLoadedRecordings(ids, "cold-load");
            return parked;
        }

        /// <summary>
        /// The Recordings tab has no manual folders (owner ruling 2026-12-09): once the cold load's
        /// trees and their save membership are in memory, every recording goes back into its
        /// mission's own folder and the folders a player made by hand are dropped
        /// (<see cref="ApplyManualFolderFoldBack"/>).
        /// </summary>
        internal static void FoldBackManualFoldersAfterColdLoad(RecordingTree parked)
        {
            var trees = new List<RecordingTree>();
            var treeRecordingIds = new HashSet<string>(StringComparer.Ordinal);
            void AddTree(RecordingTree tree)
            {
                if (tree == null || trees.Contains(tree)) return;
                trees.Add(tree);
                if (tree.Recordings == null) return;
                foreach (var rec in tree.Recordings.Values)
                    if (rec != null && !string.IsNullOrEmpty(rec.RecordingId))
                        treeRecordingIds.Add(rec.RecordingId);
            }
            var committedTrees = RecordingStore.CommittedTrees;
            for (int i = 0; i < committedTrees.Count; i++)
                AddTree(committedTrees[i]);
            AddTree(PendingTreeSlot.PendingTree);
            AddTree(parked);

            var others = new List<Recording>();
            var seen = new HashSet<Recording>();
            foreach (Recording rec in RecordingFileJanitor.BuildKnownRecordingsForCleanup())
            {
                if (rec == null || !seen.Add(rec)) continue;
                if (!string.IsNullOrEmpty(rec.RecordingId) && treeRecordingIds.Contains(rec.RecordingId))
                    continue;
                others.Add(rec);
            }
            ApplyManualFolderFoldBack(trees, others, "cold-load");
        }

        /// <summary>
        /// Folds the folders a player made by hand back into the missions' own folders (owner
        /// ruling 2026-12-09, <see cref="ManualFolderFoldBack"/>): run once a cold load has every
        /// tree in memory. <paramref name="trees"/> are every tree in memory,
        /// <paramref name="otherRecordings"/> the known recordings in none of them. The folders
        /// a recording this build did not load names, and an inert tree's folders, pass through.
        /// One Info line when anything changed. It lives here, not on the folder store, so the
        /// floor-layer store names no tree or model type.
        /// </summary>
        internal static ManualFolderFoldBack.Result ApplyManualFolderFoldBack(
            IEnumerable<RecordingTree> trees,
            IEnumerable<Recording> otherRecordings,
            string reason)
        {
            var protectedNames = new List<string>(GroupHierarchyStore.CollectRetainedFolderNames());
            InertRecordingTrees.AddGroupNamesTo(protectedNames);
            ManualFolderFoldBack.Result result = ManualFolderFoldBack.Apply(
                trees, otherRecordings, GroupHierarchyStore.groupParents, GroupHierarchyStore.hiddenGroups,
                protectedNames);
            if (result.Changed || result.DroppedFolders.Count > 0)
            {
                var ic = CultureInfo.InvariantCulture;
                var names = new List<string>(result.DroppedFolders);
                string shown = names.Count <= 20
                    ? string.Join(", ", names.ToArray())
                    : string.Join(", ", names.GetRange(0, 20).ToArray()) + ", ...";
                ParsekLog.Info("GroupHierarchy",
                    $"Manual folders folded back into mission folders reason={reason ?? "<none>"}: " +
                    $"droppedFolders={result.DroppedFolders.Count.ToString(ic)} " +
                    $"droppedMemberships={result.DroppedMemberships.ToString(ic)} " +
                    $"addedMemberships={result.AddedMemberships.ToString(ic)} " +
                    $"respelledMemberships={result.RespelledMemberships.ToString(ic)} " +
                    $"droppedNestings={result.DroppedNestings.ToString(ic)} " +
                    $"addedNestings={result.AddedNestings.ToString(ic)} " +
                    $"droppedHidden={result.DroppedHidden.ToString(ic)} " +
                    $"recordingsLeftAsIs={result.RecordingsLeftAsIs.ToString(ic)} " +
                    $"heldFromMerge={result.HeldFromMerge.ToString(ic)} " +
                    $"protected={protectedNames.Count.ToString(ic)} folders=[{shown}]");
            }
            else
            {
                ParsekLog.Verbose("GroupHierarchy",
                    $"Manual folder fold-back: nothing to fold reason={reason ?? "<none>"}");
            }
            return result;
        }

        /// <summary>
        /// Loads committed recording trees from RECORDING_TREE ConfigNodes. Clears stale
        /// trees, loads each tree and its bulk data, and adds tree recordings to the
        /// committed recordings list for ghost playback.
        /// </summary>
        internal static void LoadRecordingTrees(ConfigNode node, IReadOnlyList<Recording> recordings)
        {
            // Always clear CommittedTrees — if the new save has no trees, stale trees
            // from the previous save would otherwise persist and contaminate this save.
            ConfigNode[] treeNodes = node.GetNodes("RECORDING_TREE");
            var committedTrees = RecordingStore.CommittedTrees;
            committedTrees.Clear();
            // Inert trees (GC-3) share the committed trees' lifetime: replaced here.
            InertRecordingTrees.BeginLoad();
            var namedCommittedRecordingIds = new HashSet<string>(StringComparer.Ordinal);
            ParsekLog.Info("Scenario",
                $"OnLoad initial: cleared CommittedTrees, loading {treeNodes.Length} tree(s)");

            if (treeNodes.Length > 0)
            {
                int treeRecCount = 0;
                int treeTotalPoints = 0;
                int treeTotalOrbitSegments = 0;
                int treeTotalPartEvents = 0;
                int treeWithTrackSections = 0;
                int treeWithSnapshots = 0;
                int activeTreeCount = 0;
                int pendingTreeCount = 0;
                var lostSwitchLinks = new LostSwitchLinkTally();
                for (int t = 0; t < treeNodes.Length; t++)
                {
                    var treeNode = treeNodes[t];

                    // Active-tree marker: these go into the pending-limbo slot, NOT into
                    // committedTrees. TryRestoreActiveTreeNode earlier in OnLoad may have
                    // already consumed this node, so skip it here either way.
                    if (IsActiveTreeNode(treeNode))
                    {
                        activeTreeCount++;
                        InertRecordingTrees.NoteDroppedParkedNode(treeNode, "active");
                        continue;
                    }
                    if (IsPendingTreeNode(treeNode))
                    {
                        pendingTreeCount++;
                        InertRecordingTrees.NoteDroppedParkedNode(treeNode, "pending");
                        continue;
                    }

                    // A flight held since an earlier load: passes through; ReturnHeldFlights
                    // tries it later in this OnLoad.
                    if (InertRecordingTrees.IsHeldFlightNode(treeNode))
                    {
                        InertRecordingTrees.SetAside(
                            treeNode, InertRecordingTrees.HeldFlightReasonPrefix + "earlier-load");
                        continue;
                    }

                    CollectNamedCommittedRecordingIds(treeNode, namedCommittedRecordingIds);
                    var tree = RecordingTree.Load(treeNode);
                    RecordingGroupStore.ApplyFolderMembershipFromSave(tree, treeNode, node, "committed-tree");
                    // GC-3: a committed tree the schema gate rejected, wholly or in part (T6), is
                    // kept inert and written back verbatim by SaveTreeRecordings (a pass-through,
                    // not a migration); anything else that loaded empty is skipped as before.
                    string inertReason = InertRecordingTrees.ClassifyCommittedTreeSchemaRejection(treeNode, tree);
                    if (inertReason != null)
                    {
                        InertRecordingTrees.SetAside(treeNode, inertReason);
                        ParsekLog.Warn("Scenario",
                            $"LoadRecordingTrees: tree '{tree.TreeName}' id={tree.Id} was rejected by " +
                            $"the schema gate (reason={inertReason}); kept inert, not loaded " +
                            $"(loadedRecordings={(tree.Recordings != null ? tree.Recordings.Count : 0).ToString(CultureInfo.InvariantCulture)})");
                        continue;
                    }
                    if (tree.Recordings == null || tree.Recordings.Count == 0)
                    {
                        ParsekLog.Warn("Scenario",
                            $"LoadRecordingTrees: skipped tree '{tree.TreeName}' id={tree.Id} " +
                            "because it holds no recording");
                        continue;
                    }
                    LoadRecordingTreesPhaseHydrateSidecars(tree, out int sidecarHydrationFailures, out int syntheticFixtureFailures);

                    // Owner ruling 2026-12-05: a committed recording whose sidecar is there but
                    // cannot be read (torn by a power loss, locked by another program) sets the
                    // whole tree aside inert, written back verbatim and read again on the next
                    // cold load, instead of dropping it from the save for good. Not when the save
                    // also holds an active or pending node of the same tree with a readable root:
                    // that node restores against this committed copy, so the per-recording drop
                    // below runs instead.
                    string unreadableReason = ResolveUnreadableSidecarSetAside(tree, treeNodes, out string unreadableExamples);
                    if (unreadableReason != null)
                    {
                        InertRecordingTrees.SetAside(treeNode, unreadableReason);
                        int droppedAnnotations = DropAnnotationsOfSetAsideTree(tree);
                        ParsekLog.Warn("Scenario",
                            $"LoadRecordingTrees: tree '{tree.TreeName}' id={tree.Id} has committed recording(s) " +
                            $"whose sidecar could not be read (reason={unreadableReason} " +
                            $"examples=[{unreadableExamples}]); kept inert, not loaded: its node is written back " +
                            "verbatim and the next cold load reads it again " +
                            $"(recordings={tree.Recordings.Count.ToString(CultureInfo.InvariantCulture)} " +
                            $"hydrationFailures={sidecarHydrationFailures.ToString(CultureInfo.InvariantCulture)} " +
                            $"annotationsDropped={droppedAnnotations.ToString(CultureInfo.InvariantCulture)})");
                        continue;
                    }

                    int droppedHydrationFailures = DropFailedSidecarHydrationRecordings(
                        tree,
                        "LoadRecordingTrees");
                    if (tree.Recordings == null || tree.Recordings.Count == 0)
                    {
                        ParsekLog.Warn("Scenario",
                            $"LoadRecordingTrees: skipped tree '{tree.TreeName}' id={tree.Id} " +
                            $"after dropping {droppedHydrationFailures} recording(s) with incompatible sidecars");
                        continue;
                    }

                    if (RepairMissingContiguousChainPredecessors(tree, "LoadRecordingTrees") > 0)
                        tree.RebuildBackgroundMap();
                    // A tree written before a split moved its parent links names the head for
                    // events on a later segment; point them at the segment that holds them.
                    SplitParentLinks.RepairStaleParents(tree, "LoadRecordingTrees");
                    // Version 1.0.5 dropped the link from a committed recording to the flight that
                    // flew its ship on; put it back where no kerbal or Re-Fly offer changes.
                    lostSwitchLinks.Add(RestoreLostSwitchLinksOnLoad(tree, "LoadRecordingTrees", isCopy: false));
                    // A recording is never superseded by its own ancestor (the commit refuses that
                    // mark); one a save already holds would keep the ship from spawning again.
                    TreeCommitService.ClearAncestorTerminalSpawnSupersedeMarks(tree, null, "LoadRecordingTrees");

                    // Phase 8 review-pass-3: deferred co-bubble sweeps
                    // moved out of the per-tree loop. Cross-tree co-bubble
                    // traces are possible because commit-time DetectAndStore
                    // scans CommittedRecordings (which spans trees), so a
                    // deferred entry in tree T1 may reference a peer in
                    // tree T2. Per-tree sweeps fired before T2 was visible
                    // and silently dropped cross-tree recomputes. The
                    // global sweep runs ONCE after the loop with the full
                    // union of just-hydrated committed recordings — handles
                    // intra-tree AND cross-tree correctly.
                    committedTrees.Add(tree);

                    // Add tree recordings to CommittedRecordings for ghost playback
                    LoadRecordingTreesPhaseAddTreeRecordingsToCommitted(tree, ref treeRecCount, ref treeTotalPoints, ref treeTotalOrbitSegments, ref treeTotalPartEvents, ref treeWithTrackSections, ref treeWithSnapshots);

                    ScenarioLog($"[Parsek Scenario] Loaded tree '{tree.TreeName}': " +
                        $"{tree.Recordings.Count} recordings, {tree.BranchPoints.Count} branch points");
                    EmitSidecarHydrationRollup(
                        tree.TreeName, sidecarHydrationFailures, syntheticFixtureFailures);
                }

                ParsekLog.Verbose("Scenario",
                    $"Loaded {treeNodes.Length} tree nodes ({treeRecCount} committed recordings + " +
                    $"{activeTreeCount} active-tree marker(s) + {pendingTreeCount} pending-tree marker(s)): " +
                    $"{treeTotalPoints} points, " +
                    $"{treeTotalOrbitSegments} orbit segments, {treeTotalPartEvents} part events, " +
                    $"{treeWithTrackSections} with track sections, {treeWithSnapshots} with snapshots");
                LostSwitchLinkRepair.LogSummary("LoadRecordingTrees", lostSwitchLinks, committedTrees.Count);
            }
            InertRecordingTrees.LogLoadSummary();
            BackwardPointRepair.LogLoadSummary();
            NoteLoadDroppedRecordings(namedCommittedRecordingIds, committedTrees);
        }

        /// <summary>
        /// Bug #422: a sidecar-hydration failure is a "synthetic-fixture marker" — not a
        /// genuine degradation — when the <c>.prec</c> trajectory file is simply missing
        /// and the recording carries zero trajectory points. That combination is the
        /// expected shape of an injected test recording whose <c>.prec</c> was never
        /// written. All other failure reasons (parse errors, id mismatches, stale
        /// epochs, snapshot failures, exceptions) indicate real data problems.
        /// </summary>
        internal static bool IsSyntheticFixtureSidecarMarker(Recording rec)
        {
            if (rec == null) return false;
            if (rec.SidecarLoadFailureReason != "trajectory-missing") return false;
            return rec.Points == null || rec.Points.Count == 0;
        }

        /// <summary>
        /// Pure over the hydrated tree: the inert reason
        /// (<see cref="InertRecordingTrees.UnreadableSidecarReasonPrefix"/> + the first failure
        /// reason) when at least one COMMITTED recording failed to hydrate with its sidecar
        /// present but unreadable, else null. Every hydration failure counts except two, which
        /// keep the load's existing handling: a missing trajectory with no points (the recording
        /// loads empty with its named hashes and is retried, <see cref="IsSyntheticFixtureSidecarMarker"/>)
        /// and a never-committed Re-Fly provisional (<c>NotCommitted</c>), which
        /// <see cref="DropFailedSidecarHydrationRecordings"/> drops for the load sweep as before.
        /// <paramref name="examples"/> names up to three failing recordings as <c>id:reason</c>.
        /// </summary>
        internal static string ClassifyUnreadableCommittedSidecars(RecordingTree tree, out string examples)
        {
            examples = "";
            if (tree == null || tree.Recordings == null || tree.Recordings.Count == 0)
                return null;

            string firstReason = null;
            var listed = new List<string>();
            foreach (KeyValuePair<string, Recording> kvp in tree.Recordings)
            {
                Recording rec = kvp.Value;
                if (rec == null || !rec.SidecarLoadFailed)
                    continue;
                if (IsSyntheticFixtureSidecarMarker(rec))
                    continue;
                if (rec.MergeState == MergeState.NotCommitted)
                    continue;
                string reason = string.IsNullOrEmpty(rec.SidecarLoadFailureReason)
                    ? "unknown"
                    : rec.SidecarLoadFailureReason;
                if (firstReason == null)
                    firstReason = reason;
                if (listed.Count < 3)
                    listed.Add((rec.RecordingId ?? kvp.Key ?? "<no-id>") + ":" + reason);
            }
            if (firstReason == null)
                return null;
            examples = string.Join(", ", listed.ToArray());
            return InertRecordingTrees.UnreadableSidecarReasonPrefix + firstReason;
        }

        /// <summary>
        /// The set-aside decision of <see cref="LoadRecordingTrees"/> for an unreadable committed
        /// sidecar: <see cref="ClassifyUnreadableCommittedSidecars"/>, except that a tree whose
        /// id also names an active (<c>isActive=True</c>) or pending (<c>isPending=True</c>)
        /// RECORDING_TREE node of the same save is not set aside (returns null, one Warn). Such
        /// a save was written during a committed-tree restore attempt or a resumed Re-Fly
        /// session: the active clone restores against the committed original (the attempt
        /// re-arm, the Re-Fly keep-beside), so the original must load, and an inert node would
        /// be dropped anyway once the clone commits under the same id. That tree keeps the
        /// load's per-recording drop of the unreadable recording(s), as before the ruling. Unless
        /// the ROOT cannot be read in either copy: both would be dropped whole, so the committed
        /// tree is set aside and its parked copy is not restored
        /// (<see cref="TryDeclineParkedCopyOfSetAsideTree"/>). A parked copy whose root does load
        /// carries the mission on (the committed root can fail alone, on the older epoch the
        /// copy's own write replaced).
        /// </summary>
        internal static string ResolveUnreadableSidecarSetAside(
            RecordingTree tree, ConfigNode[] treeNodes, out string examples)
        {
            string reason = ClassifyUnreadableCommittedSidecars(tree, out examples);
            if (reason == null)
                return null;
            string parkedKind = FindParkedTreeNodeKind(treeNodes, tree.Id);
            if (parkedKind == null)
                return reason;
            if (IsRootUnreadable(tree, out string rootReason) && IsParkedCopyRootUnreadable(treeNodes, tree.Id))
            {
                ParsekLog.Warn("Scenario",
                    $"LoadRecordingTrees: tree '{tree.TreeName}' id={tree.Id}: the root of the committed " +
                    $"mission could not be read (reason={rootReason}), nor could that of the {parkedKind} copy the save " +
                    "also holds; the mission is set aside whole and the copy is not restored");
                return reason;
            }
            ParsekLog.Warn("Scenario",
                $"LoadRecordingTrees: tree '{tree.TreeName}' id={tree.Id} has committed recording(s) " +
                $"whose sidecar could not be read (reason={reason} examples=[{examples}]), but the save " +
                $"also holds the {parkedKind} node of the same tree (a committed-tree restore attempt or a " +
                "resumed Re-Fly session restores against this copy), so it is not set aside: the " +
                "unreadable recording(s) are dropped as before");
            examples = "";
            return null;
        }

        /// <summary>
        /// Reads the root of the active / pending copy of tree <paramref name="treeId"/>: true only
        /// when it is there and cannot be read (<see cref="IsRootUnreadable"/>). Runs only after the
        /// committed root failed; the restore reads the copy again itself.
        /// </summary>
        private static bool IsParkedCopyRootUnreadable(ConfigNode[] treeNodes, string treeId)
        {
            for (int i = 0; i < treeNodes.Length; i++)
            {
                ConfigNode n = treeNodes[i];
                if (n == null || !string.Equals(n.GetValue("id"), treeId, StringComparison.Ordinal)
                    || !(IsActiveTreeNode(n) || IsPendingTreeNode(n)))
                    continue;
                RecordingTree copy = RecordingTree.Load(n);
                if (string.IsNullOrEmpty(copy.RootRecordingId)
                    || !copy.Recordings.TryGetValue(copy.RootRecordingId, out Recording root) || root == null)
                    return false;
                RecordingSidecarStore.LoadRecordingFiles(root);
                return IsRootUnreadable(copy, out _);
            }
            return false;
        }

        /// <summary>
        /// Pure over the save's RECORDING_TREE nodes: "active" or "pending" when a node of that
        /// kind carries <paramref name="treeId"/>, else null (also for an empty id).
        /// </summary>
        internal static string FindParkedTreeNodeKind(ConfigNode[] treeNodes, string treeId)
        {
            if (treeNodes == null || string.IsNullOrEmpty(treeId))
                return null;
            for (int i = 0; i < treeNodes.Length; i++)
            {
                ConfigNode n = treeNodes[i];
                if (n == null || !string.Equals(n.GetValue("id"), treeId, StringComparison.Ordinal))
                    continue;
                if (IsActiveTreeNode(n))
                    return "active";
                if (IsPendingTreeNode(n))
                    return "pending";
            }
            return null;
        }

        /// <summary>
        /// Forgets the section annotations the hydration of a tree that is then set aside put in
        /// memory (nothing plays an inert tree). Returns the number of recordings cleared.
        /// </summary>
        private static int DropAnnotationsOfSetAsideTree(RecordingTree tree)
        {
            int cleared = 0;
            if (tree?.Recordings == null)
                return 0;
            foreach (Recording rec in tree.Recordings.Values)
            {
                if (string.IsNullOrEmpty(rec?.RecordingId))
                    continue;
                Parsek.Rendering.SectionAnnotationStore.RemoveRecording(rec.RecordingId);
                cleared++;
            }
            return cleared;
        }

        /// <summary>
        /// Pure: whether an active or pending tree restore keeps <paramref name="rec"/>, which
        /// failed to hydrate, instead of dropping it (todo LOAD-UNREADABLE-FILE-DROPS-RECORDING):
        /// only for a problem with the file itself
        /// (<see cref="RecordingSidecarStore.IsUnreadableSidecarFailureReason"/>), and never for
        /// the tree's root or active recording or a never-committed Re-Fly provisional, which
        /// keep the drop. A root unreadable at a cold load never gets here: the whole flight is
        /// held (<see cref="TryHoldFlightWithUnreadableRoot"/>).
        /// </summary>
        internal static bool ShouldKeepUnreadableRecordingOnRestore(RecordingTree tree, Recording rec)
        {
            if (tree == null || rec == null || !rec.SidecarLoadFailed)
                return false;
            // Taken over from the live flight with its mark (the pending-tree salvage of an F9):
            // it can hold flying no file has, so it stays whatever its place in the tree.
            if (rec.SidecarUnreadableKept)
                return true;
            if (!RecordingSidecarStore.IsUnreadableSidecarFailureReason(rec.SidecarLoadFailureReason))
                return false;
            if (rec.MergeState == MergeState.NotCommitted)
                return false;
            if (string.Equals(rec.RecordingId, tree.RootRecordingId, StringComparison.Ordinal))
                return false;
            if (string.Equals(rec.RecordingId, tree.ActiveRecordingId, StringComparison.Ordinal))
                return false;
            return true;
        }

        /// <summary>
        /// Drops the recordings of <paramref name="tree"/> whose sidecars failed to hydrate (the
        /// whole tree when the root failed). With <paramref name="keepUnreadableMembers"/> (the
        /// active and pending tree restores), a recording whose files could not be read
        /// (<see cref="ShouldKeepUnreadableRecordingOnRestore"/>) is kept instead, marked
        /// <see cref="Recording.SidecarUnreadableKept"/>, holding only what did load and the
        /// epoch and hashes its save named, so the next save names the same files and a later
        /// load can read them. Returns the number of recordings dropped.
        /// </summary>
        internal static int DropFailedSidecarHydrationRecordings(
            RecordingTree tree, string context, bool keepUnreadableMembers = false)
        {
            if (tree == null || tree.Recordings == null || tree.Recordings.Count == 0)
                return 0;

            HashSet<string> rejectedIds = null;
            var examples = new List<string>();
            List<Recording> keptCandidates = null;
            foreach (KeyValuePair<string, Recording> kvp in tree.Recordings)
            {
                Recording rec = kvp.Value;
                if (rec == null || !rec.SidecarLoadFailed)
                    continue;
                if (IsSyntheticFixtureSidecarMarker(rec))
                    continue;
                if (keepUnreadableMembers && ShouldKeepUnreadableRecordingOnRestore(tree, rec))
                {
                    if (keptCandidates == null)
                        keptCandidates = new List<Recording>();
                    keptCandidates.Add(rec);
                    continue;
                }

                if (rejectedIds == null)
                    rejectedIds = new HashSet<string>(StringComparer.Ordinal);

                if (!string.IsNullOrEmpty(kvp.Key))
                    rejectedIds.Add(kvp.Key);
                if (!string.IsNullOrEmpty(rec.RecordingId))
                    rejectedIds.Add(rec.RecordingId);

                if (examples.Count < 3)
                {
                    examples.Add(
                        $"{rec.RecordingId ?? kvp.Key ?? "<no-id>"}:{rec.SidecarLoadFailureReason ?? "<unknown>"}");
                }
            }

            bool rootRejected = rejectedIds != null
                && !string.IsNullOrEmpty(tree.RootRecordingId)
                && rejectedIds.Contains(tree.RootRecordingId);
            if (keptCandidates != null && !rootRejected)
                KeepUnreadableRecordings(tree, context, keptCandidates);

            if (rejectedIds == null || rejectedIds.Count == 0)
                return 0;

            if (rootRejected)
            {
                int removedRecordings = tree.Recordings.Count;
                int rootRemovedBranchPoints = tree.BranchPoints != null ? tree.BranchPoints.Count : 0;
                string rootRecordingId = tree.RootRecordingId;
                tree.RootRecordingId = string.Empty;
                tree.ActiveRecordingId = null;
                tree.Recordings.Clear();
                if (tree.BranchPoints != null)
                    tree.BranchPoints.Clear();
                if (tree.BackgroundMap != null)
                    tree.BackgroundMap.Clear();
                ParsekLog.Warn("Scenario",
                    $"{context}: dropped entire tree '{tree.TreeName}' id={tree.Id ?? "<none>"} " +
                    $"because root recording '{rootRecordingId}' had an incompatible sidecar; " +
                    $"removedRecordings={removedRecordings} removedBranchPoints={rootRemovedBranchPoints} " +
                    $"examples=[{string.Join(", ", examples.ToArray())}]");
                return removedRecordings;
            }

            int removed = RemoveRecordingsFromTree(tree, rejectedIds, out int removedBranchPoints);
            ParsekLog.Warn("Scenario",
                $"{context}: dropped {removed} recording(s) with incompatible sidecars " +
                $"from tree '{tree.TreeName}' id={tree.Id ?? "<none>"} " +
                $"removedBranchPoints={removedBranchPoints} examples=[{string.Join(", ", examples.ToArray())}]");
            return removed;
        }

        /// <summary>
        /// Takes the named recordings (never the root) out of <paramref name="tree"/> with every
        /// link to them: the active id, the branch points the removal empties, the parent anchors,
        /// the background map. Returns the number removed.
        /// </summary>
        private static int RemoveRecordingsFromTree(
            RecordingTree tree, HashSet<string> rejectedIds, out int removedBranchPoints)
        {
            if (!string.IsNullOrEmpty(tree.ActiveRecordingId)
                && rejectedIds.Contains(tree.ActiveRecordingId))
            {
                tree.ActiveRecordingId = null;
            }

            // Only the branch points the drop empties go: one already childless (a
            // debris-only staging) is history.
            HashSet<string> emptyBeforeDrop = CollectEmptyBranchPointIds(tree);
            int removed = PruneFutureOnlyRecordings(tree, rejectedIds);
            removedBranchPoints = RemoveEmptyBranchPoints(tree, emptyBeforeDrop);
            foreach (Recording rec in tree.Recordings.Values)
            {
                if (rec == null)
                    continue;
                if (!string.IsNullOrEmpty(rec.ParentAnchorRecordingId)
                    && rejectedIds.Contains(rec.ParentAnchorRecordingId))
                {
                    rec.ParentAnchorRecordingId = null;
                }
            }

            tree.RebuildBackgroundMap();
            return removed;
        }

        /// <summary>
        /// Marks each kept recording <see cref="Recording.SidecarUnreadableKept"/> and logs one
        /// line for the tree listing them.
        /// </summary>
        private static void KeepUnreadableRecordings(RecordingTree tree, string context, List<Recording> kept)
        {
            var listed = new List<string>();
            for (int i = 0; i < kept.Count; i++)
            {
                Recording rec = kept[i];
                if (listed.Count < 10)
                    listed.Add((rec.RecordingId ?? "<no-id>") + ":" + (rec.SidecarLoadFailureReason ?? "<unknown>"));
                // Already marked: the live flight's own copy, whose data and size at the keep stand.
                if (rec.SidecarUnreadableKept)
                    continue;
                rec.SidecarUnreadableKept = true;
                // A trajectory that failed partway is not data: the keep holds none of it, so
                // a later read of the files can put them back under what is recorded since.
                if (!IsSnapshotHydrationFailure(rec.SidecarLoadFailureReason))
                {
                    rec.Points?.Clear();
                    rec.OrbitSegments?.Clear();
                    rec.TrackSections?.Clear();
                    rec.PartEvents?.Clear();
                    rec.FlagEvents?.Clear();
                    rec.SegmentEvents?.Clear();
                }
                rec.SidecarUnreadableKeptPayloadSize = RecordingSidecarStore.PayloadSizeForUnreadableKeep(rec);
            }
            if (kept.Count > listed.Count)
                listed.Add("+" + (kept.Count - listed.Count).ToString(CultureInfo.InvariantCulture) + " more");
            ParsekLog.Warn("Scenario",
                $"{context}: kept {kept.Count.ToString(CultureInfo.InvariantCulture)} recording(s) whose files " +
                $"could not be read in tree '{tree.TreeName}' id={tree.Id ?? "<none>"} [{string.Join(", ", listed.ToArray())}]: " +
                "each stays in the flight with only what did load, named by the epoch and hashes the save named, " +
                "and is not written until a later load reads its files or flight data is recorded into it");
        }

        /// <summary>
        /// Reads the files of every kept recording of <paramref name="tree"/>
        /// (<see cref="Recording.SidecarUnreadableKept"/>) again before the tree is used as the
        /// truth. Those that read are whole again. With <paramref name="settleLosses"/> (the
        /// commit) one whose bytes are gone for good is settled, because a committed tree that names
        /// an unreadable file is set aside whole on every cold load: it takes the committed copy's
        /// data when this tree is a copy of a committed one that holds it, keeps what was recorded
        /// since the keep, and else leaves the tree, the drop the load made before such recordings
        /// were kept. One whose file cannot be opened right now stays kept, and so do the root and a
        /// recording the committed copy also names. One Warn line per tree.
        /// </summary>
        internal static void SettleUnreadableKeptRecordings(RecordingTree tree, string context, bool settleLosses)
        {
            if (tree?.Recordings == null)
                return;
            List<Recording> kept = null;
            foreach (Recording rec in tree.Recordings.Values)
            {
                if (rec == null || !rec.SidecarUnreadableKept)
                    continue;
                if (kept == null)
                    kept = new List<Recording>();
                kept.Add(rec);
            }
            if (kept == null)
                return;

            RecordingTree committedTree = FindCommittedTreeById(tree.Id, exclude: tree);
            var dropIds = new HashSet<string>(StringComparer.Ordinal);
            var listed = new List<string>();
            for (int i = 0; i < kept.Count; i++)
            {
                Recording rec = kept[i];
                Recording committedCopy = null;
                committedTree?.Recordings?.TryGetValue(rec.RecordingId ?? "", out committedCopy);
                string outcome = SettleUnreadableKeptRecording(
                    rec, committedCopy,
                    string.Equals(rec.RecordingId, tree.RootRecordingId, StringComparison.Ordinal),
                    settleLosses, out bool drop);
                if (drop)
                    dropIds.Add(rec.RecordingId);
                if (listed.Count < 10)
                    listed.Add((rec.RecordingId ?? "<no-id>") + ":" + outcome);
            }
            int removed = 0;
            int removedBranchPoints = 0;
            if (dropIds.Count > 0)
                removed = RemoveRecordingsFromTree(tree, dropIds, out removedBranchPoints);
            ParsekLog.Warn("Scenario",
                $"{context}: read the files of {kept.Count.ToString(CultureInfo.InvariantCulture)} recording(s) kept " +
                $"although unreadable at load again in tree '{tree.TreeName}' id={tree.Id ?? "<none>"} " +
                $"[{string.Join(", ", listed.ToArray())}] dropped={removed.ToString(CultureInfo.InvariantCulture)} " +
                $"removedBranchPoints={removedBranchPoints.ToString(CultureInfo.InvariantCulture)}");
        }

        private static string SettleUnreadableKeptRecording(
            Recording rec, Recording committedCopy, bool isRoot, bool settleLosses, out bool drop)
        {
            drop = false;
            bool recordedSince = RecordingSidecarStore.PayloadSizeForUnreadableKeep(rec)
                != rec.SidecarUnreadableKeptPayloadSize;
            RecordingSidecarStore.UnreadableKeepOutcome outcome = RecordingSidecarStore.ReadUnreadableKeepAgain(
                rec, settleLosses, out string reasonNow, out bool snapshotLost);
            if (outcome == RecordingSidecarStore.UnreadableKeepOutcome.Held)
            {
                // The commit replaces the committed row with this one before its files answer.
                if (settleLosses && committedCopy != null)
                    RecordingSidecarStore.SetCommittedCopyAside(rec, committedCopy);
                return "still-unreadable";
            }
            bool noVisual = rec.VesselSnapshot == null && rec.GhostVisualSnapshot == null;
            if (outcome == RecordingSidecarStore.UnreadableKeepOutcome.Read && !(snapshotLost && noVisual))
                return snapshotLost ? "read-without-a-snapshot" : "read";
            // Nothing on disk says the file was torn: a missing trajectory loads empty and never
            // sets a committed tree aside.
            if (!settleLosses
                || string.Equals(reasonNow, "trajectory-missing", StringComparison.Ordinal))
                return "left:" + (reasonNow ?? "<none>");

            // New data over a lost trajectory: the committed copy's goes under it, so the merge,
            // which replaces the committed row, never shortens it.
            if (recordedSince && outcome == RecordingSidecarStore.UnreadableKeepOutcome.Gone)
                return RecordingSidecarStore.GiveUpLostTrajectoryOfUnreadableKeep(rec)
                    ? "from-committed-copy-and-new-data"
                    : "kept-new-data-only";
            if (committedCopy != null && !committedCopy.SidecarLoadFailed
                && TakeLostPayloadFrom(rec, committedCopy))
                return "from-committed-copy";
            if (recordedSince)
            {
                RecordingSidecarStore.GiveUpLostTrajectoryOfUnreadableKeep(rec);
                return "kept-new-data-only";
            }
            if (isRoot || committedCopy != null || string.IsNullOrEmpty(rec.RecordingId))
                return "left:" + (reasonNow ?? "<none>");
            drop = true;
            return "dropped:" + (reasonNow ?? "<none>");
        }

        /// <summary>
        /// Bug #422: emits the per-tree sidecar-hydration roll-up. Suppresses the WARN
        /// (downgrades to INFO) when every failure in the batch is the synthetic-fixture
        /// marker — the per-recording INFO lines above already describe those cases and
        /// the WARN would duplicate them, making a clean test save look unhealthy. Any
        /// genuine degradation in the batch still emits the WARN. Internal so unit tests
        /// can exercise both branches without building a full RecordingTree fixture.
        /// </summary>
        internal static void EmitSidecarHydrationRollup(
            string treeName,
            int totalFailures,
            int syntheticFixtureFailures,
            string treeKind = "committed tree")
        {
            if (totalFailures <= 0) return;

            if (syntheticFixtureFailures >= totalFailures)
            {
                ParsekLog.Info("Scenario",
                    $"OnLoad: {treeKind} '{treeName}' had {totalFailures} " +
                    $"synthetic-fixture recording(s) with missing .prec sidecar " +
                    $"(no genuine degradations; per-recording INFO lines above describe each)");
                return;
            }

            int genuineFailures = totalFailures - syntheticFixtureFailures;
            ParsekLog.Warn("Scenario",
                $"OnLoad: {treeKind} '{treeName}' had {totalFailures} " +
                $"recording(s) with sidecar hydration failures " +
                $"({genuineFailures} genuine, {syntheticFixtureFailures} synthetic-fixture)");
        }

        /// <summary>
        /// Returns true if a RECORDING_TREE ConfigNode represents an active (in-flight)
        /// tree written by <c>SaveActiveTreeIfAny</c>, distinguished by the
        /// <c>isActive=True</c> key.
        /// </summary>
        /// <summary>
        /// Collects every recording id the save node declares in ANY RECORDING_TREE -
        /// committed, active-marked and pending-marked alike - as the durable input to the
        /// committed-overlap discard guard. Pure over the ConfigNode, so the guard's input
        /// is unit-testable without a live save.
        ///
        /// <para><b>Why the parked (isActive / isPending) nodes count too.</b> The naming
        /// says "committed", and it is tempting to read the parked nodes as "the tree being
        /// discarded, therefore fair game". They are not: <c>TryRestoreActiveTreeNode</c> /
        /// <c>TryRestorePendingTreeNode</c> restore exactly those nodes LATER IN THIS SAME
        /// OnLoad. The population this hint has to protect is "recordings this save is about
        /// to have", and a parked node's recordings are in it - their sidecars are the ones
        /// the restore will hydrate from. Deleting them in the discard window loses data the
        /// load was seconds away from bringing back. The tree actually being discarded is the
        /// IN-MEMORY stale pending tree left over from a previous save; it is not in this
        /// node at all, so including the parked nodes cannot protect it by accident.</para>
        ///
        /// <para>Feeds <see cref="RecordingStore.SetDurableCommittedRecordingIdHint"/> for
        /// the cold-load window in which <c>DiscardStalePendingState</c> runs before
        /// <c>LoadRecordingTrees</c> - see that call site for the data loss it prevents.</para>
        /// </summary>
        internal static HashSet<string> CollectCommittedRecordingIdsFromScenarioNode(ConfigNode node)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            if (node == null)
                return ids;
            foreach (ConfigNode treeNode in node.GetNodes("RECORDING_TREE"))
            {
                if (treeNode == null) continue;
                foreach (ConfigNode recNode in treeNode.GetNodes("RECORDING"))
                {
                    string recordingId = recNode?.GetValue("recordingId");
                    if (!string.IsNullOrEmpty(recordingId))
                        ids.Add(recordingId);
                }
            }
            return ids;
        }

        /// <summary>
        /// Revert-detection arithmetic over a SCENARIO node: the number of committed
        /// recordings the save claims. All committed recordings are serialized under
        /// RECORDING_TREE nodes, so this is the RECORDING children of every committed
        /// tree node. Active-tree (in-flight) and pending-tree marker nodes are skipped -
        /// their recordings are not committed, and counting them reads a live flight as
        /// extra committed data and suppresses the revert classification. A held flight's node is
        /// skipped for the same reason.
        /// </summary>
        internal static int CountSavedCommittedRecordingNodes(ConfigNode node)
        {
            int savedTreeRecCount = 0;
            if (node == null) return 0;

            ConfigNode[] treeNodes = node.GetNodes("RECORDING_TREE");
            for (int t = 0; t < treeNodes.Length; t++)
            {
                if (IsActiveTreeNode(treeNodes[t])) continue;
                if (IsPendingTreeNode(treeNodes[t])) continue;
                if (InertRecordingTrees.IsHeldFlightNode(treeNodes[t])) continue;
                savedTreeRecCount += treeNodes[t].GetNodes("RECORDING").Length;
            }
            return savedTreeRecCount;
        }
    }
}
