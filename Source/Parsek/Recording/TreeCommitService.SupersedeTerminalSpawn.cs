using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    internal static partial class TreeCommitService
    {
        /// <summary>
        /// When a newly committed tree continues a vessel that was previously
        /// materialized from another recording, the older recording is an intermediate
        /// endpoint. Its ghost should still play, but its terminal real-vessel spawn
        /// must be suppressed so the later continuation owns the final vessel spawn.
        /// A recording is never superseded by one of its own ancestors in the tree
        /// (<see cref="IsTreeAncestorOf"/>): an ancestor ends where its descendants start,
        /// so it never carries the ship past them. A recording a Re-Fly replaced never
        /// supersedes one either: it no longer plays and spawns nothing, so a mark that names it
        /// leaves the ship with no spawn at all, and the flight that replaced it is the one that
        /// marks. Marks of both kinds a save already holds are cleared first
        /// (<see cref="ClearImpossibleTerminalSpawnSupersedeMarks"/>).
        /// </summary>
        internal static int MarkSupersededTerminalSpawnsForContinuedSources(
            RecordingTree tree,
            string logContext = "CommitTree")
        {
            if (tree == null || tree.Recordings == null || tree.Recordings.Count == 0)
                return 0;
            if (RecordingStore.CommittedRecordings == null || RecordingStore.CommittedRecordings.Count == 0)
                return 0;
            IReadOnlyList<RecordingSupersedeRelation> supersedes = EffectiveState.CurrentSupersedesOrEmpty();
            ClearImpossibleTerminalSpawnSupersedeMarks(
                tree, RecordingStore.CommittedRecordings, supersedes, logContext);

            double treeStartUT = GetTreeStartUT(tree);
            if (double.IsNaN(treeStartUT))
                ParsekLog.Verbose("RecordingStore",
                    $"{logContext ?? "MarkSupersededTerminalSpawns"}: tree '{tree.Id ?? "<no-id>"}' " +
                    "has no recording with a start; only the spawned-pid match can mark a " +
                    "terminal spawn superseded");
            int marked = 0, refusedAncestor = 0, refusedReplaced = 0;
            foreach (Recording continued in tree.Recordings.Values)
            {
                if (continued == null || continued.VesselPersistentId == 0)
                    continue;
                if (string.IsNullOrEmpty(continued.RecordingId))
                    continue;
                bool continuedWasReplaced = EffectiveState.IsSupersededByRelation(continued, supersedes);

                for (int i = 0; i < RecordingStore.CommittedRecordings.Count; i++)
                {
                    Recording prior = RecordingStore.CommittedRecordings[i];
                    if (prior == null || ReferenceEquals(prior, continued))
                        continue;
                    if (string.Equals(prior.RecordingId, continued.RecordingId, StringComparison.Ordinal))
                        continue;
                    if (!string.IsNullOrEmpty(prior.TerminalSpawnSupersededByRecordingId))
                        continue;
                    if (!ShouldMarkSupersededTerminalSpawn(
                            prior,
                            continued,
                            treeStartUT,
                            out string matchReason))
                        continue;
                    if (IsTreeAncestorOf(tree, continued.RecordingId, prior.RecordingId))
                    {
                        refusedAncestor++;
                        continue;
                    }
                    if (continuedWasReplaced)
                    {
                        refusedReplaced++;
                        continue;
                    }

                    // .sfs metadata only (written by every OnSave): not FilesDirty, which
                    // would rewrite the sidecars and advance the epoch a supply route built
                    // from this recording compares (todo ROUTE-SOURCE-EPOCH-ON-METADATA-REWRITE).
                    prior.TerminalSpawnSupersededByRecordingId = continued.RecordingId;
                    marked++;
                    ParsekLog.Info("RecordingStore",
                        string.Format(CultureInfo.InvariantCulture,
                            "{0}: terminal spawn for recording '{1}' vessel='{2}' " +
                            "superseded by continuation '{3}' vesselPid={4} reason={5}",
                            logContext ?? "MarkSupersededTerminalSpawns",
                            prior.RecordingId ?? "<no-id>",
                            prior.VesselName ?? "<unnamed>",
                            continued.RecordingId,
                            continued.VesselPersistentId,
                            matchReason ?? "unknown"));
                }
            }

            if (refusedAncestor > 0)
                ParsekLog.Verbose("RecordingStore",
                    string.Format(CultureInfo.InvariantCulture,
                        "{0}: tree '{1}' refused {2} terminal spawn supersede mark(s) whose continuation is " +
                        "an ancestor of the recording (it ends where the recording's own line starts)",
                        logContext ?? "MarkSupersededTerminalSpawns", tree.Id ?? "<no-id>", refusedAncestor));
            if (refusedReplaced > 0)
                ParsekLog.Verbose("RecordingStore",
                    string.Format(CultureInfo.InvariantCulture,
                        "{0}: tree '{1}' refused {2} terminal spawn supersede mark(s) whose continuation " +
                        "a Re-Fly replaced (it no longer plays, so it spawns no ship)",
                        logContext ?? "MarkSupersededTerminalSpawns", tree.Id ?? "<no-id>", refusedReplaced));
            if (marked > 0)
                RecordingStore.BumpStateVersion();
            return marked;
        }

        /// <summary>
        /// Whether <paramref name="ancestorId"/> is an ancestor of <paramref name="descendantId"/> in
        /// <paramref name="tree"/>: reached walking up from the descendant through the branch point
        /// each recording starts at (its <see cref="BranchPoint.ParentRecordingIds"/>) and through the
        /// earlier pieces of its own chain (same <see cref="Recording.ChainId"/> and branch, a lower
        /// index). False when either id is missing from the tree or both are the same. Pure.
        /// </summary>
        internal static bool IsTreeAncestorOf(RecordingTree tree, string ancestorId, string descendantId)
        {
            if (tree?.Recordings == null || string.IsNullOrEmpty(ancestorId) || string.IsNullOrEmpty(descendantId)
                || string.Equals(ancestorId, descendantId, StringComparison.Ordinal)
                || !tree.Recordings.ContainsKey(ancestorId)
                || !tree.Recordings.TryGetValue(descendantId, out Recording start) || start == null)
                return false;
            var visited = new HashSet<string>(StringComparer.Ordinal) { descendantId };
            var queue = new Queue<Recording>();
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                Recording r = queue.Dequeue();
                if (!string.IsNullOrEmpty(r.ParentBranchPointId) && tree.BranchPoints != null)
                {
                    for (int b = 0; b < tree.BranchPoints.Count; b++)
                    {
                        BranchPoint bp = tree.BranchPoints[b];
                        if (bp == null || bp.ParentRecordingIds == null
                            || !string.Equals(bp.Id, r.ParentBranchPointId, StringComparison.Ordinal))
                            continue;
                        for (int p = 0; p < bp.ParentRecordingIds.Count; p++)
                        {
                            string pid = bp.ParentRecordingIds[p];
                            if (string.Equals(pid, ancestorId, StringComparison.Ordinal))
                                return true;
                            if (!string.IsNullOrEmpty(pid) && visited.Add(pid)
                                && tree.Recordings.TryGetValue(pid, out Recording parent) && parent != null)
                                queue.Enqueue(parent);
                        }
                    }
                }
                if (string.IsNullOrEmpty(r.ChainId))
                    continue;
                foreach (Recording o in tree.Recordings.Values)
                {
                    if (o == null || ReferenceEquals(o, r) || string.IsNullOrEmpty(o.RecordingId)
                        || !string.Equals(o.ChainId, r.ChainId, StringComparison.Ordinal)
                        || o.ChainBranch != r.ChainBranch || o.ChainIndex >= r.ChainIndex)
                        continue;
                    if (string.Equals(o.RecordingId, ancestorId, StringComparison.Ordinal))
                        return true;
                    if (visited.Add(o.RecordingId))
                        queue.Enqueue(o);
                }
            }
            return false;
        }

        /// <summary>
        /// Whether a Re-Fly replaced <paramref name="continuationId"/> with
        /// <paramref name="recordingId"/> itself or with the flight that recording continues in
        /// <paramref name="tree"/> (<see cref="IsTreeAncestorOf"/>: a later chain piece, or the ship
        /// flown on). The replaced flight is then the old version of the recording's own flight,
        /// never something that carries its ship further. False for a replaced continuation whose
        /// replacement is another ship's line: there the replacement still carries the ship. Pure.
        /// </summary>
        internal static bool WasReplacedByOwnLine(
            RecordingTree tree, string continuationId, string recordingId,
            IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            if (string.IsNullOrEmpty(continuationId) || string.IsNullOrEmpty(recordingId)
                || supersedes == null || supersedes.Count == 0)
                return false;
            string replacedBy = EffectiveState.EffectiveRecordingId(continuationId, supersedes);
            return !string.Equals(replacedBy, continuationId, StringComparison.Ordinal)
                && (string.Equals(replacedBy, recordingId, StringComparison.Ordinal)
                    || IsTreeAncestorOf(tree, replacedBy, recordingId));
        }

        /// <summary>
        /// Clears every terminal spawn supersede mark (<see cref="Recording.TerminalSpawnSupersededByRecordingId"/>)
        /// that can not be true and that <see cref="MarkSupersededTerminalSpawnsForContinuedSources"/>
        /// never writes. Either it names an ancestor of the marked recording in <paramref name="tree"/>
        /// (<see cref="IsTreeAncestorOf"/>): an ancestor whose predicted ending outlived its continuation
        /// (todo PREDICTED-DROP-LOST-AT-COMMIT-SELF-SUPERSEDE) marked its own descendants. Or it names
        /// the old flight a Re-Fly replaced with the marked one (<see cref="WasReplacedByOwnLine"/>,
        /// todo REFLOWN-SHIP-LOST-AFTER-A-REWIND). Such a ship never spawns again. Checks the tree's
        /// recordings and, when given, the instances in <paramref name="alsoCheck"/> that carry an id of
        /// the tree (the committed copies a commit replaces). A mark is .sfs metadata, not recording
        /// content. One Info line per cleared mark. Returns how many were cleared.
        /// </summary>
        internal static int ClearImpossibleTerminalSpawnSupersedeMarks(
            RecordingTree tree, IReadOnlyList<Recording> alsoCheck,
            IReadOnlyList<RecordingSupersedeRelation> supersedes, string logContext)
        {
            if (tree?.Recordings == null || tree.Recordings.Count == 0)
                return 0;
            var candidates = new List<Recording>(tree.Recordings.Values);
            if (alsoCheck != null)
                for (int i = 0; i < alsoCheck.Count; i++)
                {
                    Recording r = alsoCheck[i];
                    if (r != null && !string.IsNullOrEmpty(r.RecordingId)
                        && tree.Recordings.TryGetValue(r.RecordingId, out Recording own) && !ReferenceEquals(own, r))
                        candidates.Add(r);
                }
            int cleared = 0;
            for (int i = 0; i < candidates.Count; i++)
            {
                Recording rec = candidates[i];
                string by = rec?.TerminalSpawnSupersededByRecordingId;
                if (string.IsNullOrEmpty(by))
                    continue;
                string why = IsTreeAncestorOf(tree, by, rec.RecordingId) ? "that recording is its own ancestor"
                    : WasReplacedByOwnLine(tree, by, rec.RecordingId, supersedes)
                        ? "a Re-Fly replaced that recording with this flight"
                        : null;
                if (why == null)
                    continue;
                rec.TerminalSpawnSupersededByRecordingId = null;
                cleared++;
                ParsekLog.Info("RecordingStore",
                    $"{logContext ?? "ClearImpossibleTerminalSpawnSupersedeMarks"}: terminal spawn of recording " +
                    $"'{rec.RecordingId}' vessel='{rec.VesselName ?? "<unnamed>"}' is no longer superseded by " +
                    $"'{by}' (tree '{tree.Id ?? "<no-id>"}'): {why}");
            }
            if (cleared > 0)
                RecordingStore.BumpStateVersion();
            return cleared;
        }

        /// <summary>
        /// What <see cref="ClassifyDanglingSupersedeMark"/> decided about one recording's mark.
        /// </summary>
        internal enum DanglingSupersedeMark
        {
            /// <summary>The recording carries no mark.</summary>
            None,
            /// <summary>The marking recording exists: the mark stands.</summary>
            TargetExists,
            /// <summary>The marking recording is gone, but the loaded world may still hold the
            /// joined ship (a discard in flight does not undo a docking): the mark stands.</summary>
            WorldHoldsTheDocking,
            /// <summary>The marking recording is gone and the loaded world is older than the
            /// docking, so the ship is needed again: the mark goes.</summary>
            Clear
        }

        /// <summary>
        /// Whether a terminal spawn supersede mark still says something true (todo
        /// DOCK-MARK-SURVIVES-UNDONE-DOCK). Pure.
        /// </summary>
        internal static DanglingSupersedeMark ClassifyDanglingSupersedeMark(
            string supersededById, bool targetExists, bool worldPredatesMark)
        {
            if (string.IsNullOrEmpty(supersededById))
                return DanglingSupersedeMark.None;
            if (targetExists)
                return DanglingSupersedeMark.TargetExists;
            return worldPredatesMark
                ? DanglingSupersedeMark.Clear
                : DanglingSupersedeMark.WorldHoldsTheDocking;
        }

        /// <summary>
        /// Clears the terminal spawn supersede marks whose docking a load undid: the recording
        /// the mark names exists nowhere (<paramref name="recordingExists"/>) and the loaded
        /// world is older than the mark (<paramref name="worldPredatesMark"/>). Without it the
        /// marked ship never spawns again in any replay (todo DOCK-MARK-SURVIVES-UNDONE-DOCK).
        /// A mark is .sfs metadata, not recording content. One Info line per cleared mark and one
        /// summary when any recording carried a dangling one. Returns how many were cleared.
        /// </summary>
        internal static int ClearDanglingTerminalSpawnSupersedeMarks(
            IReadOnlyList<Recording> recordings,
            Func<string, bool> recordingExists,
            Func<Recording, bool> worldPredatesMark,
            string logContext)
        {
            if (recordings == null)
                return 0;
            int cleared = 0, kept = 0;
            for (int i = 0; i < recordings.Count; i++)
            {
                Recording rec = recordings[i];
                string by = rec?.TerminalSpawnSupersededByRecordingId;
                if (string.IsNullOrEmpty(by))
                    continue;
                bool exists = recordingExists(by);
                DanglingSupersedeMark verdict = ClassifyDanglingSupersedeMark(
                    by, exists, !exists && worldPredatesMark(rec));
                if (verdict == DanglingSupersedeMark.WorldHoldsTheDocking)
                    kept++;
                if (verdict != DanglingSupersedeMark.Clear)
                    continue;
                rec.TerminalSpawnSupersededByRecordingId = null;
                cleared++;
                ParsekLog.Info("RecordingStore",
                    $"{logContext}: terminal spawn of recording '{rec.RecordingId ?? "<no-id>"}' " +
                    $"vessel='{rec.VesselName ?? "<unnamed>"}' is no longer superseded by '{by}': " +
                    "that recording is gone and the loaded world is older than the docking");
            }
            if (cleared > 0 || kept > 0)
                ParsekLog.Info("RecordingStore",
                    string.Format(CultureInfo.InvariantCulture,
                        "{0}: dangling terminal spawn supersede marks cleared={1} kept={2}",
                        logContext, cleared, kept));
            if (cleared > 0)
                RecordingStore.BumpStateVersion();
            return cleared;
        }

        internal static int MarkSupersededTerminalSpawnsForCommittedContinuations(
            string logContext = "CommittedContinuationRepair")
        {
            if (RecordingStore.CommittedTrees == null || RecordingStore.CommittedTrees.Count == 0)
                return 0;

            int marked = 0;
            for (int i = 0; i < RecordingStore.CommittedTrees.Count; i++)
                marked += MarkSupersededTerminalSpawnsForContinuedSources(
                    RecordingStore.CommittedTrees[i],
                    logContext);

            return marked;
        }

        /// <summary>
        /// Dock-merge terminal-spawn supersession (phantom-rover fix). When a dock/board
        /// merge absorbs a Parsek-spawned or adopted vessel that has a committed terminal
        /// leaf (e.g. a landed rover a logistics transport docked into), that leaf's live
        /// vessel disappears from FlightGlobals (its pid is absorbed into the surviving
        /// merged vessel) WITHOUT dying. The pid-equality / name+UT branches of
        /// <see cref="ShouldMarkSupersededTerminalSpawn"/> never link the two because the
        /// merged continuation carries the SURVIVOR's pid, not the absorbed one. Left
        /// unmarked, the per-frame spawn-death check resets the leaf for re-spawn and
        /// KSCSpawn later materialises a duplicate "out of thin air" at the runway.
        ///
        /// Mark the absorbed leaf's terminal spawn superseded by the merged continuation so
        /// neither the flight nor the KSC spawn path re-materialises it, and clear its spawn
        /// state so the spawn-death loop goes quiet.
        ///
        /// Identity is keyed on the absorbed live vessel's pid (<paramref name="absorbedPid"/>,
        /// the dock branch point's TargetVesselPersistentId):
        ///   - a genuine Parsek spawn carries a KSP-unique spawn pid
        ///     (SpawnedVesselPersistentId != VesselPersistentId) -> pid-only match, collision-free;
        ///   - an adopted / originally-recorded leaf carries the craft-baked VesselPersistentId,
        ///     which a relaunch of the same craft reuses, so that route is guid-gated against the
        ///     absorbed vessel's live launch guid (#976-class).
        /// The VesselPersistentId route is durable: it does NOT depend on the spawn-death check
        /// having not yet zeroed SpawnedVesselPersistentId earlier in the same frame.
        ///
        /// Two accepted limitations:
        ///   - When the absorbed vessel's launch guid is unknown (e.g. snapshot guid backfill
        ///     failed) the baked-pid route falls back to pid-only, so several committed leaves
        ///     that share the same craft-baked pid could all be superseded by one dock. This is
        ///     benign over-suppression of historical duplicates and only arises in the abnormal
        ///     no-guid state; with guids present the gate disambiguates to the one launch.
        ///   - The unique-spawn-pid route is durable only while the merge runs before the same-
        ///     frame spawn-death reset (the normal one-frame-deferred dock ordering). The
        ///     reported bug is the adoption / baked-pid case, which is durable regardless.
        /// </summary>
        internal static int MarkTerminalSpawnSupersededByDockMerge(
            uint absorbedPid,
            string absorbedLaunchGuid,
            uint mergedPid,
            string mergedContinuationRecordingId,
            string logContext = "DockMerge")
        {
            // 0 = no resolvable target; == merged means the "target" survived AS the merged
            // vessel (its terminal spawn is owned by the live merged continuation, not lost).
            if (absorbedPid == 0 || absorbedPid == mergedPid)
                return 0;
            if (string.IsNullOrEmpty(mergedContinuationRecordingId))
                return 0;
            if (RecordingStore.CommittedRecordings == null || RecordingStore.CommittedRecordings.Count == 0)
                return 0;

            int marked = 0;
            for (int i = 0; i < RecordingStore.CommittedRecordings.Count; i++)
            {
                Recording prior = RecordingStore.CommittedRecordings[i];
                if (!IsDockMergeAbsorbedLeaf(
                        prior, absorbedPid, absorbedLaunchGuid, mergedContinuationRecordingId,
                        out bool uniqueSpawnMatch))
                    continue;

                prior.TerminalSpawnSupersededByRecordingId = mergedContinuationRecordingId;
                prior.VesselSpawned = false;
                prior.SpawnedVesselPersistentId = 0;
                // .sfs metadata only, so not FilesDirty (see the continuation mark above).
                marked++;
                ParsekLog.Info("RecordingStore",
                    string.Format(CultureInfo.InvariantCulture,
                        "{0}: terminal spawn for recording '{1}' vessel='{2}' superseded by " +
                        "dock-merge continuation '{3}' absorbedPid={4} mergedPid={5} " +
                        "match={6} guid={7}",
                        logContext ?? "DockMerge",
                        prior.RecordingId,
                        prior.VesselName ?? "<unnamed>",
                        mergedContinuationRecordingId,
                        absorbedPid,
                        mergedPid,
                        uniqueSpawnMatch ? "spawn-pid" : "baked-pid",
                        absorbedLaunchGuid ?? "<unknown>"));
            }

            if (marked > 0)
                RecordingStore.BumpStateVersion();
            return marked;
        }

        /// <summary>
        /// The identity test of <see cref="MarkTerminalSpawnSupersededByDockMerge"/> for one
        /// committed recording: it has an id, is not the merged continuation, is not already
        /// superseded, and its terminal spawn is the absorbed vessel - by a unique spawn pid
        /// (pid-only, <paramref name="uniqueSpawnMatch"/> true) or by the craft-baked recorded
        /// pid, which a launch guid that conclusively differs rejects. Pure.
        /// </summary>
        internal static bool IsDockMergeAbsorbedLeaf(
            Recording prior,
            uint absorbedPid,
            string absorbedLaunchGuid,
            string mergedContinuationRecordingId,
            out bool uniqueSpawnMatch)
        {
            uniqueSpawnMatch = false;
            if (prior == null || string.IsNullOrEmpty(prior.RecordingId))
                return false;
            if (string.Equals(prior.RecordingId, mergedContinuationRecordingId,
                    StringComparison.Ordinal))
                return false;
            if (!string.IsNullOrEmpty(prior.TerminalSpawnSupersededByRecordingId))
                return false;

            uniqueSpawnMatch = prior.SpawnedVesselPersistentId != 0
                && prior.SpawnedVesselPersistentId == absorbedPid
                && prior.SpawnedVesselPersistentId != prior.VesselPersistentId;
            bool bakedPidMatch = prior.VesselPersistentId != 0
                && prior.VesselPersistentId == absorbedPid;
            if (!uniqueSpawnMatch && !bakedPidMatch)
                return false;

            // Guid-gate the craft-baked-pid identity (reusable across relaunches of the
            // same craft); a unique spawn pid cannot collide so it stays pid-only. A
            // null/unknown guid is not conclusive -> falls back to pid-only. The identity links
            // are read: a ship resumed after Parsek spawned it keeps its pid under a fresh guid
            // and is still the absorbed vessel.
            if (!uniqueSpawnMatch
                && VesselLaunchIdentity.GuidsConclusivelyDifferAllowingLinks(
                    prior.RecordedVesselGuid, absorbedLaunchGuid))
                return false;
            return true;
        }

        internal static bool ShouldMarkSupersededTerminalSpawn(
            Recording prior,
            Recording continued,
            double continuationTreeStartUT,
            out string reason)
        {
            reason = null;
            if (prior == null || continued == null)
                return false;
            if (continued.VesselPersistentId == 0)
                return false;
            if (prior.SpawnedVesselPersistentId == 0)
                return false;
            if (prior.EndUT > continued.EndUT + 1e-3)
                return false;

            // #976-class: an adoption-stamped prior carries SpawnedVesselPersistentId == its
            // craft-baked VesselPersistentId, which a relaunch of the same craft reuses as its own
            // VesselPersistentId, so a bare pid match would mark an unrelated later launch as
            // superseding this prior's terminal spawn. Guid-disambiguate only the adoption-stamp
            // case (real spawns use a KSP-unique spawn pid that cannot collide). A relaunch then
            // falls through to the identity+UT-contiguity branch below, which rejects it (its
            // launch guid differs, and its tree starts after prior ends). Null/unknown guid keeps
            // today's pid-only behavior. A guid that continues the prior's through an identity
            // link (the spawned ship resumed) is the same ship, not a relaunch.
            bool spawnedPidMatch = prior.SpawnedVesselPersistentId == continued.VesselPersistentId;
            bool adoptionRelaunchCollision = spawnedPidMatch
                && prior.SpawnedVesselPersistentId == prior.VesselPersistentId
                && VesselLaunchIdentity.GuidsConclusivelyDifferAllowingLinks(
                    prior.RecordedVesselGuid, continued.RecordedVesselGuid);
            if (spawnedPidMatch && !adoptionRelaunchCollision)
            {
                reason = "spawned-pid-match";
                return true;
            }

            if (string.Equals(prior.TreeId, continued.TreeId, StringComparison.Ordinal))
                return false;
            if (continued.TreeOrder <= 0)
                return false;
            if (double.IsNaN(continuationTreeStartUT))
                return false;
            if (continuationTreeStartUT > prior.EndUT + 1e-3)
                return false;
            if (prior.EndUT > continued.StartUT + 1e-3)
                return false;
            if (!IsSameVesselForContinuationRepair(prior, continued, out reason))
                return false;

            return true;
        }

        /// <summary>
        /// The vessel-identity half of the UT-contiguity repair branch of
        /// <see cref="ShouldMarkSupersededTerminalSpawn"/> (the already-polluted shape where
        /// the prior endpoint was spawned a second time and no longer carries the pid the
        /// continuation used). Identity first: when both recordings carry a known launch guid
        /// the guid decides alone - equal is the same launch whatever either is named
        /// (<c>same-launch-overlapping-continuation-tree</c>), different is never a match even
        /// under the same name (a relaunch of the same craft, or a spawned continuation whose
        /// re-keyed guid no record links yet). Only when a guid is unknown on either side does
        /// the legacy name rule decide (<c>same-name-overlapping-continuation-tree</c>). Pure.
        /// </summary>
        internal static bool IsSameVesselForContinuationRepair(
            Recording prior, Recording continued, out string reason)
        {
            reason = null;
            if (prior == null || continued == null)
                return false;

            string priorGuid = VesselLaunchIdentity.NormalizeGuid(prior.RecordedVesselGuid);
            string continuedGuid = VesselLaunchIdentity.NormalizeGuid(continued.RecordedVesselGuid);
            if (priorGuid != null && continuedGuid != null)
            {
                if (!string.Equals(priorGuid, continuedGuid, StringComparison.OrdinalIgnoreCase))
                    return false;
                reason = "same-launch-overlapping-continuation-tree";
                return true;
            }

            if (string.IsNullOrEmpty(prior.VesselName)
                || !string.Equals(prior.VesselName, continued.VesselName, StringComparison.Ordinal))
                return false;

            reason = "same-name-overlapping-continuation-tree";
            return true;
        }

        /// <summary>
        /// The committed recording (other than <paramref name="rec"/>) whose terminal spawn is
        /// the live vessel <paramref name="livePid"/> / <paramref name="liveGuid"/>, when that
        /// recording ends after <paramref name="rec"/> does; null otherwise. Finalization uses it
        /// to keep a recording from reading its end off a vessel that later committed history
        /// owns: a chain-tip spawn keeps the craft-baked pid AND the launch guid, so the same
        /// physical vessel matches every earlier recording of it by pid. Spawn identity goes
        /// through <see cref="VesselLaunchIdentity.LiveVesselIsRecordedSpawn"/> (a unique spawn
        /// pid matches alone, an adoption stamp also needs the guid not to conclusively differ).
        /// </summary>
        internal static Recording FindLaterCommittedSpawnOwner(
            Recording rec,
            uint livePid,
            string liveGuid)
        {
            if (rec == null || livePid == 0)
                return null;
            if (RecordingStore.CommittedRecordings == null || RecordingStore.CommittedRecordings.Count == 0)
                return null;

            double recEndUT = rec.EndUT;
            for (int i = 0; i < RecordingStore.CommittedRecordings.Count; i++)
            {
                Recording owner = RecordingStore.CommittedRecordings[i];
                if (owner == null || ReferenceEquals(owner, rec))
                    continue;
                if (!string.IsNullOrEmpty(rec.RecordingId)
                    && string.Equals(owner.RecordingId, rec.RecordingId, StringComparison.Ordinal))
                    continue;
                if (!VesselLaunchIdentity.LiveVesselIsRecordedSpawn(owner, livePid, liveGuid))
                    continue;
                if (owner.EndUT <= recEndUT + LaterSpawnOwnerEndToleranceSeconds)
                    continue;
                return owner;
            }
            return null;
        }

        internal const double LaterSpawnOwnerEndToleranceSeconds = 1e-3;

        /// <summary>
        /// Owner ruling Q1b at a dock, a claw grab or a boarding with a vessel of an EARLIER
        /// committed mission: joining an abandoned vessel whose committed recording kept a
        /// predicted ending counts as flying it again. For each Dock / Board branch point of
        /// <paramref name="tree"/> whose partner stamp (<c>TargetVesselPersistentId</c> +
        /// <c>TargetVesselGuid</c>) names exactly one committed vessel-line end of another tree
        /// that still carries a predicted ending and whose real data ends at or before the
        /// merge, the prediction is dropped at the merge UT (coast kept to the merge when the
        /// merged vessel's orbit, captured at the merge, shows it stayed on the predicted
        /// conic), the recording ends Docked / Boarded at the merge, and its crew rows are
        /// re-derived (the predicted crash had killed them, owner ruling Q6c; they now live on
        /// the combined ship). Runs at the commit, not at the merge: a Discard of the flight, or
        /// a revert that puts the vessel back on its fall, leaves the committed mission as it
        /// was. Returns how many partner recordings it took over.
        /// </summary>
        internal static int TakeOverPredictedEndingsOfMergePartners(
            RecordingTree tree, string logContext = "CommitTree")
        {
            if (tree?.BranchPoints == null || tree.BranchPoints.Count == 0)
                return 0;
            if (RecordingStore.CommittedRecordings == null || RecordingStore.CommittedRecordings.Count == 0)
                return 0;

            int taken = 0;
            for (int b = 0; b < tree.BranchPoints.Count; b++)
            {
                BranchPoint bp = tree.BranchPoints[b];
                if (bp == null || (bp.Type != BranchPointType.Dock && bp.Type != BranchPointType.Board))
                    continue;
                if (bp.TargetVesselPersistentId == 0u || double.IsNaN(bp.UT) || double.IsInfinity(bp.UT))
                    continue;

                Recording partner = FindCommittedPredictedMergePartner(tree, bp, out int candidates);
                if (partner == null)
                {
                    if (candidates > 1)
                        ParsekLog.Info("RecordingStore",
                            string.Format(CultureInfo.InvariantCulture,
                                "{0}: merge partner of bp={1} pid={2} ambiguous ({3} committed predicted " +
                                "endings match), none taken over",
                                logContext ?? "CommitTree", bp.Id ?? "(null)", bp.TargetVesselPersistentId, candidates));
                    continue;
                }

                TerminalState? previousTerminal = partner.TerminalStateValue;
                bool previousPredicted = partner.TerminalPredicted;
                TakeoverCoastEvidence? coast = null;
                if (tree.MergePartnerCoastEvidence != null && bp.Id != null
                    && tree.MergePartnerCoastEvidence.TryGetValue(bp.Id, out TakeoverCoastEvidence captured))
                    coast = captured;

                PredictedEndingDropResult drop = PredictedEndingTakeover.DropPredictedEndingForTakeover(
                    partner, bp.UT, "MergePartner." + bp.Type, coast);
                if (!drop.TerminalCleared)
                    continue;

                TerminalState mergedEnding = bp.Type == BranchPointType.Dock
                    ? TerminalState.Docked : TerminalState.Boarded;
                if (!PredictedEndingTakeover.TryGetLastRealUT(partner, out double lastRealUT)
                    || bp.UT > lastRealUT)
                    partner.ExplicitEndUT = bp.UT;
                partner.StampTerminalState(mergedEnding, (logContext ?? "CommitTree") + ".MergePartner");
                partner.MarkFilesDirty();
                int crewRows = LedgerOrchestrator.RefreshTakenOverMergePartnerCrewRows(
                    partner, previousTerminal, previousPredicted, (logContext ?? "CommitTree") + ".MergePartner");
                taken++;
                ParsekLog.Info("RecordingStore",
                    string.Format(CultureInfo.InvariantCulture,
                        "{0}: merge partner's predicted ending taken over: partner='{1}' vessel='{2}' " +
                        "tree={3} by bp={4} type={5} in tree={6} ut={7} previousTerminal={8} " +
                        "previousPredicted={9} terminal={10} coast={11} crewRows={12} (owner ruling Q1b)",
                        logContext ?? "CommitTree",
                        partner.RecordingId,
                        partner.VesselName ?? "",
                        partner.TreeId ?? "(null)",
                        bp.Id ?? "(null)",
                        bp.Type,
                        tree.Id ?? "(null)",
                        bp.UT.ToString("F3", CultureInfo.InvariantCulture),
                        previousTerminal.HasValue ? previousTerminal.Value.ToString() : "null",
                        previousPredicted ? "true" : "false",
                        mergedEnding,
                        drop.CoastKeptToTakeover ? "kept-to-merge" : (drop.Reason ?? "cut"),
                        crewRows));
            }

            if (taken > 0)
                RecordingStore.BumpStateVersion();
            return taken;
        }

        /// <summary>
        /// The committed recording <see cref="TakeOverPredictedEndingsOfMergePartners"/> takes
        /// over for <paramref name="bp"/>: a recording of another tree that is the partner's
        /// launch or its Parsek spawn (<see cref="VesselLaunchIdentity.CandidateMatchesRecording"/>),
        /// ends its vessel line (no child branch point), still carries a predicted ending, and
        /// whose real data ends at or before the merge. Null unless exactly one matches
        /// (<paramref name="candidates"/> counts them). Read-only.
        /// </summary>
        internal static Recording FindCommittedPredictedMergePartner(
            RecordingTree tree, BranchPoint bp, out int candidates)
        {
            candidates = 0;
            if (tree == null || bp == null || bp.TargetVesselPersistentId == 0u)
                return null;
            Recording found = null;
            for (int i = 0; i < RecordingStore.CommittedRecordings.Count; i++)
            {
                Recording rec = RecordingStore.CommittedRecordings[i];
                if (rec == null || string.IsNullOrEmpty(rec.RecordingId))
                    continue;
                if (string.Equals(rec.TreeId, tree.Id, StringComparison.Ordinal))
                    continue;
                if (tree.Recordings != null && tree.Recordings.ContainsKey(rec.RecordingId))
                    continue;
                if (!string.IsNullOrEmpty(rec.ChildBranchPointId))
                    continue;
                // Version 4 (design 5.4): an old tip a later flight extended keeps its terminal
                // fields as commit evidence, not an ending; read as a chain middle, never taken over.
                if (SplitRuleV4.IsLinkedOldTip(rec, RecordingStore.CommittedRecordings))
                    continue;
                if (!VesselLaunchIdentity.CandidateMatchesRecording(
                        rec, bp.TargetVesselPersistentId, bp.TargetVesselGuid, matchSource: true, matchSpawn: true))
                    continue;
                if (!PredictedEndingTakeover.HasPredictedEnding(rec))
                    continue;
                if (PredictedEndingTakeover.TryGetLastRealUT(rec, out double lastRealUT)
                    && lastRealUT > bp.UT + PredictedEndingTakeover.PredictedTerminalUTToleranceSeconds)
                    continue;
                candidates++;
                found = rec;
            }
            return candidates == 1 ? found : null;
        }

        /// <summary>
        /// The earliest start of any recording in the tree that has a start at all: trajectory
        /// bounds or an explicit start. A recording with neither reads <c>StartUT</c> 0.0, which
        /// is not a start and would pull the tree to UT 0, so it is skipped. NaN when no
        /// recording has a start; the contiguity branch of
        /// <see cref="ShouldMarkSupersededTerminalSpawn"/> then refuses.
        /// </summary>
        internal static double GetTreeStartUT(RecordingTree tree)
        {
            if (tree == null || tree.Recordings == null || tree.Recordings.Count == 0)
                return double.NaN;

            double min = double.PositiveInfinity;
            foreach (Recording rec in tree.Recordings.Values)
            {
                if (rec == null)
                    continue;
                if (!rec.TryGetActualTrajectoryBounds(out _, out _)
                    && double.IsNaN(rec.ExplicitStartUT))
                    continue;
                double startUT = rec.StartUT;
                if (startUT < min)
                    min = startUT;
            }

            return double.IsPositiveInfinity(min) ? double.NaN : min;
        }
    }
}
