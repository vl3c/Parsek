using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    internal static partial class GhostPlaybackLogic
    {
        #region Watch Mode Decisions

        /// <summary>
        /// Determines whether a ghost is within the camera cutoff distance
        /// (eligible for Watch button). Only checks distance against the
        /// user-configurable cutoff — zone is irrelevant because watch mode
        /// moves the camera to the ghost (T39).
        /// </summary>
        internal static bool IsWithinWatchRange(double distanceMeters, float cutoffKm)
        {
            return distanceMeters < cutoffKm * 1000.0;
        }

        /// <summary>
        /// Bug #382: result of advancing a group's watch-rotation cursor. Returned by
        /// <see cref="AdvanceGroupWatchCursor"/>. When <see cref="NextRecordingId"/> is
        /// null there are no eligible descendants in the group (button should be
        /// disabled). When <see cref="IsToggleOff"/> is true the only eligible
        /// descendant is the one currently being watched, and the caller should call
        /// ExitWatchMode rather than re-enter the same target.
        /// </summary>
        internal readonly struct GroupWatchAdvanceResult
        {
            public readonly string NextRecordingId;   // null == empty eligible set
            public readonly int Position;             // 1-based index in eligible list (0 when NextRecordingId is null)
            public readonly int TotalEligible;        // count of eligible descendants
            public readonly bool IsToggleOff;         // single-entry rotation where that entry IS currently watched
            public readonly bool IsWrap;              // advance wrapped past the end of the eligible list

            public GroupWatchAdvanceResult(string nextId, int pos, int total, bool toggleOff, bool wrap)
            {
                NextRecordingId = nextId;
                Position = pos;
                TotalEligible = total;
                IsToggleOff = toggleOff;
                IsWrap = wrap;
            }

            public static GroupWatchAdvanceResult Empty => new GroupWatchAdvanceResult(null, 0, 0, false, false);
        }

        /// <summary>
        /// Bug #382: advances the rotation cursor for a group's W button. Builds a
        /// stable eligible list from <paramref name="descendants"/> (sorted by
        /// <c>StartUT</c> ascending, with <c>RecordingId</c> ordinal ascending as
        /// a deterministic tiebreaker), locates <paramref name="cursorRecordingId"/>
        /// in that list, and advances one step forward (wrapping) to the first entry
        /// whose <c>RecordingId</c> differs from <paramref name="currentlyWatchedRecId"/>.
        ///
        /// The <paramref name="isEligible"/> predicate is the single source of truth
        /// for "watchable" — callers are expected to fold
        /// <c>hasGhost &amp;&amp; sameBody &amp;&amp; inRange &amp;&amp; !IsDebris</c>
        /// (plus any non-null RecordingId filter they need) into it.
        ///
        /// If every eligible entry equals <paramref name="currentlyWatchedRecId"/>
        /// (only possible when the rotation reduces to a single entry and that entry
        /// is already the watched one), the result has
        /// <see cref="GroupWatchAdvanceResult.IsToggleOff"/> = true and
        /// <see cref="GroupWatchAdvanceResult.NextRecordingId"/> set to the watched
        /// id, so the caller can detect the identity and invoke ExitWatchMode.
        ///
        /// <paramref name="backward"/> walks the same list one step back (wrapping) instead:
        /// the previous entry, a cursor not in the list reading as after-last.
        /// </summary>
        internal static GroupWatchAdvanceResult AdvanceGroupWatchCursor(
            HashSet<int> descendants,
            IReadOnlyList<Recording> committed,
            Func<int, bool> isEligible,
            string cursorRecordingId,
            string currentlyWatchedRecId,
            bool backward = false)
        {
            if (descendants == null || committed == null || isEligible == null || descendants.Count == 0)
                return GroupWatchAdvanceResult.Empty;

            // 1. Build eligible list. Only Recording refs are needed from here on;
            // the UI re-resolves index by RecordingId after the call.
            var eligible = new List<Recording>(descendants.Count);
            foreach (int idx in descendants)
            {
                if (idx < 0 || idx >= committed.Count) continue;
                var rec = committed[idx];
                if (rec == null) continue;
                if (string.IsNullOrEmpty(rec.RecordingId)) continue;
                if (!isEligible(idx)) continue;
                eligible.Add(rec);
            }

            if (eligible.Count == 0)
                return GroupWatchAdvanceResult.Empty;

            // 2. Stable sort: StartUT asc, then RecordingId ordinal asc.
            eligible.Sort((a, b) =>
            {
                int c = a.StartUT.CompareTo(b.StartUT);
                return c != 0 ? c : string.CompareOrdinal(a.RecordingId, b.RecordingId);
            });
            int count = eligible.Count;

            // 3. Locate cursor by RecordingId. -1 means "before-first".
            int cursorPos = -1;
            if (!string.IsNullOrEmpty(cursorRecordingId))
            {
                for (int i = 0; i < count; i++)
                {
                    if (eligible[i].RecordingId == cursorRecordingId)
                    {
                        cursorPos = i;
                        break;
                    }
                }
            }

            // Backward: a cursor not in the list reads as after-last, so the first probe is the last entry.
            if (backward && cursorPos < 0)
                cursorPos = count;

            // 4. Walk forward (or back), wrapping, skipping the currently-watched id.
            for (int step = 1; step <= count; step++)
            {
                // (((cursorPos + step) % count) + count) % count handles the
                // cursorPos=-1 "before-first" sentinel: with step=1 the first
                // probe is 0 (first eligible entry). The double-mod also keeps
                // a backward probe below 0 in range.
                int probe = (((backward ? cursorPos - step : cursorPos + step) % count) + count) % count;
                var candidate = eligible[probe];
                if (candidate.RecordingId != currentlyWatchedRecId)
                {
                    // stepping wrapped past the end (or, backward, past the start).
                    bool wrap = backward
                        ? cursorPos < count && probe >= cursorPos
                        : cursorPos >= 0 && probe <= cursorPos;
                    return new GroupWatchAdvanceResult(candidate.RecordingId, probe + 1, count, toggleOff: false, wrap: wrap);
                }
            }

            // 5. All eligible entries equal currentlyWatchedRecId → single-entry rotation
            //    that IS watched. Return the watched id with IsToggleOff = true.
            //    Because step 1's filter rejects rows with null/empty RecordingId, every
            //    candidate.RecordingId in the loop is a non-null string. If
            //    currentlyWatchedRecId is null, every iteration's inequality check is true
            //    and the loop returns on the first probe. So this trailing return only
            //    fires when currentlyWatchedRecId is a non-null string equal to every
            //    eligible entry — guaranteed-safe toggle-off.
            return new GroupWatchAdvanceResult(currentlyWatchedRecId, 1, count, toggleOff: true, wrap: false);
        }

        internal static int FindRecordingIndexById(
            IReadOnlyList<Recording> committed,
            string recordingId)
        {
            if (committed == null || string.IsNullOrEmpty(recordingId))
                return -1;

            for (int i = 0; i < committed.Count; i++)
            {
                Recording candidate = committed[i];
                if (candidate != null && candidate.RecordingId == recordingId)
                    return i;
            }

            return -1;
        }

        /// <summary>
        /// Resolves the slot index of the chain continuation for the given
        /// slot, or -1 if none. Used by
        /// <see cref="ChainHandoffLogic"/> via the engine callback wired in
        /// <see cref="ParsekPlaybackPolicy"/> to coordinate the chain-seam
        /// handoff between a chain HEAD and its continuation.
        ///
        /// <para>Resolution shape mirrors <see cref="FindNextWatchTarget"/>'s
        /// Case 1 chain-next lookup: same ChainId, ChainBranch == 0, ChainIndex
        /// == current + 1; result is supersede-walked through
        /// <see cref="ResolveSupersedeIndex"/> so a continuation that was
        /// superseded by a fork resolves to the fork's index.</para>
        ///
        /// <para>Returns -1 on any of: invalid <paramref name="slotIndex"/>;
        /// the slot's recording has no ChainId or is on a parallel branch
        /// (ChainBranch &gt; 0); no candidate matches the next index;
        /// supersede resolution lands back on the same slot (defensive,
        /// indicates a cycle or self-supersede edge).</para>
        /// </summary>
        internal static int ResolveChainNextSlotIndex(
            int slotIndex,
            IReadOnlyList<Recording> committed,
            IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            if (committed == null || slotIndex < 0 || slotIndex >= committed.Count)
                return -1;
            Recording current = committed[slotIndex];
            if (current == null
                || string.IsNullOrEmpty(current.ChainId)
                || current.ChainIndex < 0
                || current.ChainBranch != 0)
                return -1;
            int nextChainIndex = RecordingChainQueries.NextChainIndexAfter(current, committed);
            // Ordinal string compare here is deliberately stricter than
            // FindNextWatchTarget's plain `==` operator (same effect for
            // System.String today, but Ordinal is unambiguous about the
            // contract — chain ids are opaque guid-like tokens, never
            // locale-sensitive). Same convention as
            // EffectiveState.ResolveChainTerminalRecording.
            int firstMatchIdx = -1;
            for (int j = 0; j < committed.Count; j++)
            {
                Recording candidate = committed[j];
                if (candidate == null) continue;
                if (!string.Equals(candidate.ChainId, current.ChainId, StringComparison.Ordinal))
                    continue;
                if (candidate.ChainBranch != 0) continue;
                if (candidate.ChainIndex != nextChainIndex) continue;
                if (firstMatchIdx < 0)
                {
                    firstMatchIdx = j;
                    continue;
                }
                // Two committed recordings sharing (ChainId, ChainBranch=0,
                // ChainIndex+1) is a data anomaly — chain coordinates are
                // supposed to be a 1:1 identifier within a tree. Warn the
                // first time it shows up per (chain, index) so the recorder
                // bug or merge conflict that produced the duplicate gets a
                // breadcrumb in KSP.log without spamming on every frame.
                ParsekLog.WarnRateLimited(
                    "ChainHandoff",
                    "duplicate-chain-next-" + current.ChainId + "-" + nextChainIndex.ToString(CultureInfo.InvariantCulture),
                    "ResolveChainNextSlotIndex: duplicate branch-0 successor at chainId=" + current.ChainId
                        + " chainIndex=" + nextChainIndex.ToString(CultureInfo.InvariantCulture)
                        + " firstMatch=" + firstMatchIdx.ToString(CultureInfo.InvariantCulture)
                        + " duplicateMatch=" + j.ToString(CultureInfo.InvariantCulture)
                        + " — picking firstMatch; recorder produced a chain-index collision",
                    30.0);
                break;
            }
            if (firstMatchIdx < 0) return -1;
            int resolvedIdx = ResolveSupersedeIndex(firstMatchIdx, committed, supersedes);
            if (resolvedIdx < 0 || resolvedIdx == slotIndex)
                return -1;
            return resolvedIdx;
        }

        // Re-fly forks attach the canonical post-rewind continuation under a
        // tree branch point and emit a RECORDING_SUPERSEDES row pointing the
        // pre-rewind chain-next at the fork. The chain-next slot is then
        // skipped from playback (skip=superseded-by-relation) while the fork
        // (which is NOT a chain member of the rewind origin) carries the live
        // ghost. Watch-target search has to follow that supersede edge or it
        // sees only the inactive chain slot and returns -1.
        internal static int ResolveSupersedeIndex(
            int candidateIdx,
            IReadOnlyList<Recording> committed,
            IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            if (committed == null || candidateIdx < 0 || candidateIdx >= committed.Count)
                return candidateIdx;
            if (supersedes == null || supersedes.Count == 0)
                return candidateIdx;
            Recording rec = committed[candidateIdx];
            if (rec == null || string.IsNullOrEmpty(rec.RecordingId))
                return candidateIdx;
            string effectiveId = EffectiveState.EffectiveRecordingId(rec.RecordingId, supersedes);
            if (string.IsNullOrEmpty(effectiveId)
                || string.Equals(effectiveId, rec.RecordingId, StringComparison.Ordinal))
            {
                return candidateIdx;
            }
            int resolvedIdx = FindRecordingIndexById(committed, effectiveId);
            return resolvedIdx >= 0 ? resolvedIdx : candidateIdx;
        }

        /// <summary>
        /// Searches committed recordings for the next watch target after the current
        /// recording completes. Handles chain continuation (same chainId, next index)
        /// and tree branching (childBranchPointId → child with same vessel PID).
        /// When <paramref name="supersedes"/> is non-null, each chain-next / tree-child
        /// candidate is resolved through the supersede graph before the activity check,
        /// so a re-fly fork still produces a watch target after the original chain
        /// slot was superseded out of playback.
        /// </summary>
        /// <param name="currentRec">The recording that just completed.</param>
        /// <param name="committed">All committed recordings.</param>
        /// <param name="trees">All committed trees (for branch point lookup).</param>
        /// <param name="isGhostActive">Predicate: is there an active ghost at index j?</param>
        /// <param name="supersedes">RecordingSupersede relations (nullable; live callers pass <c>ParsekScenario.RecordingSupersedes</c>).</param>
        /// <param name="watchedIdentityGuid">Launch guid of the vessel the watch session started on
        /// (nullable). At an Undock branch point the child that continues it
        /// (<see cref="FindWatchedIdentityChild"/>) replaces the same-PID child as the preferred
        /// continuation (owner ruling 2026-11-20: follow the ship I was watching).</param>
        /// <param name="depth">Internal recursion depth.</param>
        /// <returns>Index into committed, or -1 if no target found.</returns>
        internal static int FindNextWatchTarget(
            Recording currentRec,
            IReadOnlyList<Recording> committed,
            IReadOnlyList<RecordingTree> trees,
            Func<int, bool> isGhostActive,
            IReadOnlyList<RecordingSupersedeRelation> supersedes = null,
            string watchedIdentityGuid = null,
            int depth = 0)
        {
            const int MaxRecursionDepth = 10;
            if (currentRec == null || committed == null || depth > MaxRecursionDepth) return -1;

            // Case 1: Chain continuation (same chainId, next chainIndex, branch 0)
            if (!string.IsNullOrEmpty(currentRec.ChainId) && currentRec.ChainIndex >= 0
                && currentRec.ChainBranch == 0)
            {
                int nextChainIndex = RecordingChainQueries.NextChainIndexAfter(currentRec, committed);
                for (int j = 0; j < committed.Count; j++)
                {
                    var candidate = committed[j];
                    if (candidate.ChainId == currentRec.ChainId
                        && candidate.ChainBranch == 0
                        && candidate.ChainIndex == nextChainIndex)
                    {
                        int resolvedIdx = ResolveSupersedeIndex(j, committed, supersedes);
                        if (resolvedIdx >= 0 && isGhostActive(resolvedIdx))
                            return resolvedIdx;
                        // Warp crossed the next row before its ghost was built: the vessel flies
                        // on in a later one (a row that has not started has no live successor).
                        if (resolvedIdx >= 0 && resolvedIdx < committed.Count)
                        {
                            int deeper = FindNextWatchTarget(committed[resolvedIdx], committed, trees,
                                isGhostActive, supersedes, watchedIdentityGuid, depth + 1);
                            if (deeper >= 0)
                                return deeper;
                        }
                    }
                }
            }

            // Case 2: Tree branching via ChildBranchPointId
            if (!string.IsNullOrEmpty(currentRec.ChildBranchPointId)
                && currentRec.IsTreeRecording
                && trees != null)
            {
                BranchPoint bp = null;
                for (int t = 0; t < trees.Count; t++)
                {
                    var tree = trees[t];
                    if (tree.Id != currentRec.TreeId) continue;
                    for (int b = 0; b < tree.BranchPoints.Count; b++)
                    {
                        if (tree.BranchPoints[b].Id == currentRec.ChildBranchPointId)
                        {
                            bp = tree.BranchPoints[b];
                            break;
                        }
                    }
                    break;
                }

                if (bp != null)
                {
                    int identityIdx = FindWatchedIdentityChild(
                        "FindNextWatchTarget", currentRec, bp, committed, supersedes, watchedIdentityGuid);
                    int fallbackIdx = -1;
                    int skippedMergeIdx = -1;
                    bool pidMatchFound = false;
                    bool allowDifferentPidFallback = bp.Type != BranchPointType.Breakup;
                    bool blockedDifferentPidActiveChildFound = false;
                    for (int c = 0; c < bp.ChildRecordingIds.Count; c++)
                    {
                        string childId = bp.ChildRecordingIds[c];
                        for (int j = 0; j < committed.Count; j++)
                        {
                            if (committed[j].RecordingId != childId) continue;

                            int resolvedIdx = ResolveSupersedeIndex(j, committed, supersedes);
                            if (resolvedIdx < 0 || resolvedIdx >= committed.Count)
                                continue;
                            Recording resolved = committed[resolvedIdx];
                            if (resolved == null) continue;

                            // PID-match keys off the *resolved* recording so we
                            // ask "does the fork represent the same vessel as
                            // currentRec?" rather than "did the now-stale
                            // chain slot start with the same vessel?". In-place
                            // re-fly continuations inherit the origin's PID;
                            // the new-recording re-fly path may carry a different
                            // PID, and only the resolved id reflects what is
                            // actually rendering.
                            // At an undock the child continuing the watched identity, when one
                            // does, is the preferred continuation instead of the same-PID child.
                            bool isPidMatch = identityIdx >= 0
                                ? resolvedIdx == identityIdx
                                : RecordingTree.ChildFliesVesselOn(bp, currentRec, resolved);

                            if (isGhostActive(resolvedIdx))
                            {
                                // Prefer child with same vessel PID (same vessel continues)
                                if (isPidMatch)
                                    return PreferControlledChildAtSplit(
                                        resolvedIdx, currentRec, bp, committed, isGhostActive, supersedes);

                                // Bug #321: breakup/crash watch recovery should stay with
                                // the preserved live vessel context unless the same vessel
                                // actually continues. Non-breakup branches may still fall
                                // back to the first active non-debris child.
                                if (allowDifferentPidFallback
                                    && !resolved.IsDebris
                                    && fallbackIdx < 0)
                                {
                                    fallbackIdx = resolvedIdx;
                                }
                                else if (!allowDifferentPidFallback)
                                {
                                    blockedDifferentPidActiveChildFound = true;
                                }
                            }
                            else if (isPidMatch)
                            {
                                // #158: PID-matched continuation has no ghost (boundary seed
                                // with insufficient data). Recursively descend through its
                                // children to find a deeper target with an active ghost.
                                pidMatchFound = true;
                                int deeper = FindNextWatchTarget(
                                    resolved, committed, trees, isGhostActive, supersedes, watchedIdentityGuid, depth + 1);
                                if (deeper >= 0)
                                    return deeper;
                            }
                            else if ((bp.Type == BranchPointType.Dock || bp.Type == BranchPointType.Board)
                                && !resolved.IsDebris && skippedMergeIdx < 0)
                            {
                                skippedMergeIdx = resolvedIdx;
                            }
                        }
                    }
                    // #158: If we found the PID-matched continuation but it (and its
                    // descendants) have no ghost, don't fall through to debris — there's
                    // no good target. The watch hold timer will expire naturally.
                    if (pidMatchFound)
                        return -1;
                    if (!allowDifferentPidFallback && blockedDifferentPidActiveChildFound)
                    {
                        ParsekLog.VerboseRateLimited("Watch",
                            $"breakup-watch-no-fallback-{currentRec.RecordingId}",
                            $"FindNextWatchTarget: breakup branch {bp.Id} for rec '{currentRec.VesselName}' " +
                            "has no same-PID continuation — preserving live vessel context");
                    }
                    if (fallbackIdx >= 0)
                    {
                        if (WatchRefusesDifferentVesselPastBranch("FindNextWatchTarget", currentRec, bp))
                        {
                            LogContinuedPastBranchPointSkip("FindNextWatchTarget", currentRec, bp);
                            return -1;
                        }
                        return fallbackIdx;
                    }
                    // The vessel merged into another one whose first recording warp crossed before
                    // its ghost was built: follow the merged vessel to its live recording.
                    if (skippedMergeIdx >= 0
                        && !WatchRefusesDifferentVesselPastBranch("FindNextWatchTarget", currentRec, bp))
                        return FindNextWatchTarget(committed[skippedMergeIdx], committed, trees,
                            isGhostActive, supersedes, watchedIdentityGuid, depth + 1);
                }
            }

            return -1;
        }

        /// <summary>
        /// The mirror of <see cref="FindControlCarrierAtContinuingSplit"/> at a split that closes
        /// the watched recording (owner 2026-12-19: the camera never moves onto a piece with no
        /// controller). At an Undock or JointBreak the child the watch prefers (same PID, or the
        /// watched identity) can be the side KSP left with the craft's root part and no
        /// controller. When that child's Controllers is a captured EMPTY list and exactly one
        /// other active non-debris child carries controllers, that child is the ship. Otherwise
        /// (the preferred child has controllers, or its list is unknown, or the choice is not
        /// one ship) the preferred child stays. Every other branch type (EVA, Board, Dock,
        /// Breakup) keeps its own rule unchanged.
        /// </summary>
        internal static int PreferControlledChildAtSplit(
            int preferredIdx,
            Recording currentRec,
            BranchPoint bp,
            IReadOnlyList<Recording> committed,
            Func<int, bool> isGhostActive,
            IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            if (bp == null || committed == null || isGhostActive == null
                || preferredIdx < 0 || preferredIdx >= committed.Count
                || (bp.Type != BranchPointType.Undock && bp.Type != BranchPointType.JointBreak)
                || bp.ChildRecordingIds == null)
                return preferredIdx;
            Recording preferred = committed[preferredIdx];
            if (preferred == null || preferred.Controllers == null || preferred.Controllers.Count > 0)
                return preferredIdx;

            int controlledIdx = -1;
            int controlled = 0;
            for (int c = 0; c < bp.ChildRecordingIds.Count; c++)
            {
                int rawIdx = FindRecordingIndexById(committed, bp.ChildRecordingIds[c]);
                if (rawIdx < 0) continue;
                int resolvedIdx = ResolveSupersedeIndex(rawIdx, committed, supersedes);
                if (resolvedIdx < 0 || resolvedIdx >= committed.Count
                    || resolvedIdx == preferredIdx || resolvedIdx == controlledIdx)
                    continue;
                Recording child = committed[resolvedIdx];
                if (child == null || child.IsDebris || child.Controllers == null
                    || child.Controllers.Count == 0 || !isGhostActive(resolvedIdx))
                    continue;
                controlled++;
                if (controlledIdx < 0) controlledIdx = resolvedIdx;
            }

            var ic = CultureInfo.InvariantCulture;
            string recName = currentRec != null ? currentRec.VesselName : "?";
            if (controlled == 1)
            {
                ParsekLog.VerboseRateLimited("Watch",
                    "watch-controlled-child-" + bp.Id,
                    "FindNextWatchTarget: split " + bp.Id + " type=" + bp.Type + " for rec '" + recName
                        + "': preferred child #" + preferredIdx.ToString(ic) + " (" + preferred.RecordingId
                        + ") has no controller - following the controlled child #" + controlledIdx.ToString(ic)
                        + " (" + committed[controlledIdx].RecordingId + ") instead");
                return controlledIdx;
            }

            ParsekLog.VerboseRateLimited("Watch",
                "watch-controlled-child-none-" + bp.Id,
                "FindNextWatchTarget: split " + bp.Id + " type=" + bp.Type + " for rec '" + recName
                    + "': preferred child #" + preferredIdx.ToString(ic) + " has no controller and "
                    + (controlled == 0 ? "no other active child has one" : controlled.ToString(ic) + " others have one")
                    + " - keeping the preferred child");
            return preferredIdx;
        }

        internal const string ControlSplitMoved = "moved";
        internal const string ControlSplitNoneCrossed = "no-split-crossed";
        internal const string ControlSplitParentKeepsControl = "parent-keeps-control";
        internal const string ControlSplitNoControlLeft = "no-control-left";
        internal const string ControlSplitNoCarrier = "no-carrier";
        internal const string ControlSplitAmbiguousCarrier = "ambiguous-carrier";
        internal const string ControlSplitControllersUnknown = "controllers-unknown";
        internal const string ControlSplitCarrierNoGhost = "carrier-no-ghost";

        /// <summary>The answer of <see cref="FindControlCarrierAtContinuingSplit"/>.</summary>
        internal struct WatchControlSplitDecision
        {
            /// <summary>The committed index the watch moves to (reason <c>moved</c>), else -1.</summary>
            internal int TargetIndex;
            /// <summary>The carrier's committed index, resolved through the supersede graph (-1 when none).</summary>
            internal int CarrierIndex;
            /// <summary>The carrier child's launch guid (the watch session's identity after the move).</summary>
            internal string CarrierGuid;
            internal string BranchPointId;
            internal double BranchPointUT;
            /// <summary>One of the <c>ControlSplit*</c> tokens.</summary>
            internal string Reason;
            /// <summary>The controllers the carrier took, as <c>part:pid,...</c> (null when none).</summary>
            internal string Carried;

            internal bool IsMove => string.Equals(Reason, ControlSplitMoved, StringComparison.Ordinal);
            internal bool IsPending => string.Equals(Reason, ControlSplitCarrierNoGhost, StringComparison.Ordinal);

            internal static WatchControlSplitDecision None(string reason, BranchPoint bp)
            {
                return new WatchControlSplitDecision
                {
                    TargetIndex = -1,
                    CarrierIndex = -1,
                    BranchPointId = bp != null ? bp.Id : null,
                    BranchPointUT = bp != null ? bp.UT : double.NaN,
                    Reason = reason,
                };
            }
        }

        /// <summary>
        /// A separation the parent recording flies on past (<see cref="BranchPoint.ParentContinues"/>):
        /// a decouple, an undock or a breakup that leaves the parent recording going.
        /// </summary>
        internal static bool IsContinuingSplit(BranchPoint bp)
        {
            return bp != null && bp.ParentContinues
                && (bp.Type == BranchPointType.JointBreak
                    || bp.Type == BranchPointType.Undock
                    || bp.Type == BranchPointType.Breakup);
        }

        /// <summary>
        /// Owner ruling 2026-12-19: when the watched vessel drops a piece with no controller the
        /// camera stays on the vessel being watched. A split the parent recording flies on past
        /// can leave the PARENT the uncontrolled piece: KSP keeps the original vessel on the side
        /// of the craft's root part, so a lander whose root was a science module on a
        /// pre-attached docking port goes on as the science module, and the lander with its
        /// cabin and probe core becomes the child (Steam play test 2026-12-19, Duna). This asks,
        /// for each such split of the watched recording crossed since the last frame
        /// (<paramref name="fromUT"/> &lt; UT &lt;= <paramref name="toUT"/>), whether control left the
        /// watched vessel there: every controller part the parent still had (its
        /// <see cref="Recording.Controllers"/>, captured at its start, less the ones earlier such
        /// splits of its line carried away) is now in a child's Controllers, and exactly one
        /// non-debris child took any (two: the one with a crewed pod; still two: no move). The
        /// carrier is resolved through the supersede graph. Unknown Controllers mean no move.
        /// Pure: no log line; the caller logs the decision.
        /// </summary>
        internal static WatchControlSplitDecision FindControlCarrierAtContinuingSplit(
            Recording watched,
            double fromUT,
            double toUT,
            IReadOnlyList<Recording> committed,
            IReadOnlyList<RecordingTree> trees,
            Func<int, bool> isGhostActive,
            IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            if (watched == null || committed == null || isGhostActive == null
                || double.IsNaN(fromUT) || double.IsNaN(toUT) || !(toUT > fromUT))
                return WatchControlSplitDecision.None(ControlSplitNoneCrossed, null);
            RecordingTree tree = FindTreeById(trees, watched.TreeId);
            if (tree == null || tree.BranchPoints == null)
                return WatchControlSplitDecision.None(ControlSplitNoneCrossed, null);

            HashSet<string> line = CollectWatchedLineIds(watched, committed);
            List<BranchPoint> crossed = null;
            for (int b = 0; b < tree.BranchPoints.Count; b++)
            {
                BranchPoint bp = tree.BranchPoints[b];
                if (!IsContinuingSplitOfLine(bp, line)) continue;
                if (!(bp.UT > fromUT) || bp.UT > toUT) continue;
                if (crossed == null) crossed = new List<BranchPoint>();
                crossed.Add(bp);
            }
            if (crossed == null)
                return WatchControlSplitDecision.None(ControlSplitNoneCrossed, null);
            crossed.Sort((x, y) => x.UT.CompareTo(y.UT));

            WatchControlSplitDecision last = default(WatchControlSplitDecision);
            for (int i = 0; i < crossed.Count; i++)
            {
                last = EvaluateControlSplit(watched, crossed[i], tree, line, toUT, committed, trees,
                    isGhostActive, supersedes);
                if (last.IsMove || last.IsPending)
                    return last;
            }
            return last;
        }

        /// <summary>
        /// The warp mesh hide's question (above 50x only the watched ghost and the exempt
        /// successors are built): the carrier of a split of the watched recording where control
        /// leaves it, due within <paramref name="leadSeconds"/> of game time or already crossed
        /// while the carrier still flies, so its ghost exists when the watch moves to it.
        /// Returns the carrier's committed index or -1. Pure: no log line.
        /// </summary>
        internal static int FindControlSplitCarrierForWarp(
            Recording watched,
            double currentUT,
            double leadSeconds,
            IReadOnlyList<Recording> committed,
            IReadOnlyList<RecordingTree> trees,
            IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            if (watched == null || committed == null || double.IsNaN(currentUT) || watched.Controllers == null)
                return -1;
            RecordingTree tree = FindTreeById(trees, watched.TreeId);
            if (tree == null || tree.BranchPoints == null)
                return -1;
            HashSet<string> line = CollectWatchedLineIds(watched, committed);
            for (int b = 0; b < tree.BranchPoints.Count; b++)
            {
                BranchPoint bp = tree.BranchPoints[b];
                if (!IsContinuingSplitOfLine(bp, line)) continue;
                if (bp.UT - leadSeconds > currentUT) continue;
                WatchControlSplitDecision d = EvaluateControlSplit(watched, bp, tree, line, currentUT,
                    committed, trees, _ => true, supersedes);
                if (!d.IsMove || d.CarrierIndex < 0 || d.CarrierIndex >= committed.Count)
                    continue;
                Recording carrier = committed[d.CarrierIndex];
                if (carrier == null || carrier.EndUT < currentUT)
                    continue;
                return d.CarrierIndex;
            }
            return -1;
        }

        private static WatchControlSplitDecision EvaluateControlSplit(
            Recording watched,
            BranchPoint bp,
            RecordingTree tree,
            HashSet<string> line,
            double toUT,
            IReadOnlyList<Recording> committed,
            IReadOnlyList<RecordingTree> trees,
            Func<int, bool> isGhostActive,
            IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            if (watched.Controllers == null)
                return WatchControlSplitDecision.None(ControlSplitControllersUnknown, bp);

            // The controllers the parent still had at this split.
            var left = new HashSet<uint>();
            for (int i = 0; i < watched.Controllers.Count; i++)
            {
                uint pid = watched.Controllers[i].partPersistentId;
                if (pid != 0) left.Add(pid);
            }
            for (int b = 0; b < tree.BranchPoints.Count && left.Count > 0; b++)
            {
                BranchPoint earlier = tree.BranchPoints[b];
                if (ReferenceEquals(earlier, bp) || !(earlier.UT < bp.UT)
                    || !IsContinuingSplitOfLine(earlier, line))
                    continue;
                for (int c = 0; c < earlier.ChildRecordingIds.Count; c++)
                {
                    int idx = FindRecordingIndexById(committed, earlier.ChildRecordingIds[c]);
                    Recording child = idx >= 0 ? committed[idx] : null;
                    if (child == null || child.Controllers == null) continue;
                    for (int k = 0; k < child.Controllers.Count; k++)
                        left.Remove(child.Controllers[k].partPersistentId);
                }
            }
            if (left.Count == 0)
                return WatchControlSplitDecision.None(ControlSplitNoControlLeft, bp);

            var covered = new HashSet<uint>();
            int carrierRaw = -1;
            int carriers = 0;
            int crewedRaw = -1;
            int crewed = 0;
            string carriedText = null;
            string crewedCarriedText = null;
            for (int c = 0; c < bp.ChildRecordingIds.Count; c++)
            {
                int rawIdx = FindRecordingIndexById(committed, bp.ChildRecordingIds[c]);
                Recording child = rawIdx >= 0 ? committed[rawIdx] : null;
                if (child == null || child.Controllers == null) continue;
                bool takesAny = false;
                bool takesCrewed = false;
                string text = null;
                for (int k = 0; k < child.Controllers.Count; k++)
                {
                    ControllerInfo ci = child.Controllers[k];
                    if (!left.Contains(ci.partPersistentId)) continue;
                    covered.Add(ci.partPersistentId);
                    takesAny = true;
                    if (string.Equals(ci.type, "CrewedPod", StringComparison.Ordinal))
                        takesCrewed = true;
                    string one = (ci.partName ?? "?") + ":"
                        + ci.partPersistentId.ToString(CultureInfo.InvariantCulture);
                    text = text == null ? one : text + "," + one;
                }
                if (!takesAny || child.IsDebris) continue;
                carriers++;
                if (carrierRaw < 0)
                {
                    carrierRaw = rawIdx;
                    carriedText = text;
                }
                if (takesCrewed)
                {
                    crewed++;
                    if (crewedRaw < 0)
                    {
                        crewedRaw = rawIdx;
                        crewedCarriedText = text;
                    }
                }
            }
            if (!covered.IsSupersetOf(left))
                return WatchControlSplitDecision.None(ControlSplitParentKeepsControl, bp);
            if (carriers == 0)
                return WatchControlSplitDecision.None(ControlSplitNoCarrier, bp);
            if (carriers > 1)
            {
                if (crewed != 1)
                    return WatchControlSplitDecision.None(ControlSplitAmbiguousCarrier, bp);
                carrierRaw = crewedRaw;
                carriedText = crewedCarriedText;
            }

            int resolved = ResolveSupersedeIndex(carrierRaw, committed, supersedes);
            var decision = WatchControlSplitDecision.None(ControlSplitMoved, bp);
            decision.CarrierIndex = resolved;
            decision.CarrierGuid = VesselLaunchIdentity.NormalizeGuid(committed[carrierRaw].RecordedVesselGuid);
            decision.Carried = carriedText;
            if (resolved < 0 || resolved >= committed.Count || committed[resolved] == null)
            {
                decision.CarrierIndex = -1;
                decision.Reason = ControlSplitNoCarrier;
                return decision;
            }
            if (isGhostActive(resolved))
            {
                decision.TargetIndex = resolved;
                return decision;
            }
            // Warp crossed the carrier's whole recording before its ghost was built: the ship
            // flies on in a later one.
            if (committed[resolved].EndUT < toUT)
            {
                int deeper = FindNextWatchTarget(committed[resolved], committed, trees, isGhostActive,
                    supersedes, decision.CarrierGuid);
                if (deeper >= 0)
                {
                    decision.TargetIndex = deeper;
                    return decision;
                }
            }
            decision.Reason = ControlSplitCarrierNoGhost;
            return decision;
        }

        private static bool IsContinuingSplitOfLine(BranchPoint bp, HashSet<string> line)
        {
            if (!IsContinuingSplit(bp) || bp.ParentRecordingIds == null || bp.ChildRecordingIds == null)
                return false;
            for (int p = 0; p < bp.ParentRecordingIds.Count; p++)
            {
                if (bp.ParentRecordingIds[p] != null && line.Contains(bp.ParentRecordingIds[p]))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// The watched recording and the chain pieces before it on its line: a later piece
        /// inherits the head's start-captured Controllers, so a split of an earlier piece that
        /// carried a controller away counts against it too.
        /// </summary>
        private static HashSet<string> CollectWatchedLineIds(Recording watched, IReadOnlyList<Recording> committed)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            if (!string.IsNullOrEmpty(watched.RecordingId))
                ids.Add(watched.RecordingId);
            if (string.IsNullOrEmpty(watched.ChainId) || watched.ChainIndex <= 0)
                return ids;
            for (int i = 0; i < committed.Count; i++)
            {
                Recording r = committed[i];
                if (r == null || string.IsNullOrEmpty(r.RecordingId)
                    || !string.Equals(r.TreeId, watched.TreeId, StringComparison.Ordinal)
                    || !string.Equals(r.ChainId, watched.ChainId, StringComparison.Ordinal)
                    || r.ChainBranch != watched.ChainBranch
                    || r.ChainIndex < 0 || r.ChainIndex >= watched.ChainIndex)
                    continue;
                ids.Add(r.RecordingId);
            }
            return ids;
        }

        /// <summary>
        /// The loop-unit counterpart of the end-of-recording follow: the recording a watched
        /// looped member's vessel went to when the member ended at a Dock, Board or Undock branch
        /// point, by the same rules (<see cref="FindNextWatchTarget"/>), or -1. Only those three
        /// types: there the vessel goes on under another launch guid (a merge keeps the
        /// partner's, an undock gives the ship that leaves a fresh one), which the unit's own
        /// same-guid handoff cannot see. Every other split keeps the guid, and the unit handoff
        /// must go on refusing its peeled-off siblings.
        /// </summary>
        internal static int FindUnitBranchWatchTarget(
            Recording watched,
            IReadOnlyList<Recording> committed,
            IReadOnlyList<RecordingTree> trees,
            Func<int, bool> isLive,
            IReadOnlyList<RecordingSupersedeRelation> supersedes,
            string watchedIdentityGuid)
        {
            BranchPoint bp = FindChildBranchPoint(watched, trees);
            if (bp == null
                || (bp.Type != BranchPointType.Dock && bp.Type != BranchPointType.Board
                    && bp.Type != BranchPointType.Undock))
                return -1;

            return FindNextWatchTarget(watched, committed, trees, isLive, supersedes, watchedIdentityGuid);
        }

        private static BranchPoint FindChildBranchPoint(Recording rec, IReadOnlyList<RecordingTree> trees)
        {
            if (rec == null || trees == null || string.IsNullOrEmpty(rec.ChildBranchPointId)
                || !rec.IsTreeRecording)
                return null;
            for (int t = 0; t < trees.Count; t++)
            {
                if (trees[t].Id != rec.TreeId) continue;
                for (int b = 0; b < trees[t].BranchPoints.Count; b++)
                {
                    if (trees[t].BranchPoints[b].Id == rec.ChildBranchPointId)
                        return trees[t].BranchPoints[b];
                }
                return null;
            }
            return null;
        }

        /// <summary>
        /// The child of an Undock branch point that continues the vessel the watch session
        /// started on: the one child (resolved through the supersede graph) whose launch guid is
        /// <paramref name="watchedIdentityGuid"/> or continues it through a link row
        /// (<see cref="VesselLaunchIdentity.GuidsPositivelySameIdentity"/>; KSP gives the ship
        /// that leaves a dock a fresh guid, which the undock-return link joins back). Returns its
        /// committed index, or -1 (keep the same-PID rule) when the branch is not an Undock, the
        /// identity is unknown, no child continues it, or more than one does. Logs the decision.
        /// </summary>
        internal static int FindWatchedIdentityChild(
            string site,
            Recording currentRec,
            BranchPoint bp,
            IReadOnlyList<Recording> committed,
            IReadOnlyList<RecordingSupersedeRelation> supersedes,
            string watchedIdentityGuid)
        {
            if (bp == null || bp.Type != BranchPointType.Undock || committed == null
                || bp.ChildRecordingIds == null)
                return -1;
            string recName = currentRec != null ? currentRec.VesselName : "?";
            if (string.IsNullOrEmpty(VesselLaunchIdentity.NormalizeGuid(watchedIdentityGuid)))
            {
                ParsekLog.VerboseRateLimited("Watch",
                    "watch-identity-unknown-" + site + "-" + bp.Id,
                    site + ": undock " + bp.Id + " for rec '" + recName
                        + "': watched identity unknown - keeping the same-PID rule");
                return -1;
            }

            int matchIdx = -1;
            int matches = 0;
            for (int c = 0; c < bp.ChildRecordingIds.Count; c++)
            {
                int rawIdx = FindRecordingIndexById(committed, bp.ChildRecordingIds[c]);
                if (rawIdx < 0) continue;
                int resolvedIdx = ResolveSupersedeIndex(rawIdx, committed, supersedes);
                if (resolvedIdx < 0 || resolvedIdx >= committed.Count) continue;
                Recording child = committed[resolvedIdx];
                if (child == null) continue;
                if (!VesselLaunchIdentity.GuidsPositivelySameIdentity(child.RecordedVesselGuid, watchedIdentityGuid))
                    continue;
                if (resolvedIdx == matchIdx) continue;
                matches++;
                if (matchIdx < 0) matchIdx = resolvedIdx;
            }

            var ic = CultureInfo.InvariantCulture;
            if (matches == 1)
            {
                ParsekLog.VerboseRateLimited("Watch",
                    "watch-identity-follow-" + site + "-" + bp.Id,
                    site + ": undock " + bp.Id + " for rec '" + recName + "': following the watched vessel identity="
                        + VesselLaunchIdentity.NormalizeGuid(watchedIdentityGuid)
                        + " -> child '" + committed[matchIdx].VesselName + "' (#" + matchIdx.ToString(ic)
                        + ", id=" + committed[matchIdx].RecordingId + ") over the same-PID rule");
                return matchIdx;
            }

            ParsekLog.VerboseRateLimited("Watch",
                "watch-identity-nomatch-" + site + "-" + bp.Id,
                site + ": undock " + bp.Id + " for rec '" + recName + "': "
                    + (matches == 0 ? "no child continues" : matches.ToString(ic) + " children continue")
                    + " the watched vessel identity="
                    + VesselLaunchIdentity.NormalizeGuid(watchedIdentityGuid)
                    + " - keeping the same-PID rule");
            return -1;
        }

        /// <summary>
        /// Slack past the branch point's coalesce window within which a recording still
        /// counts as having ended AT the split (frame and deferred-split jitter).
        /// </summary>
        internal const double WatchSplitEndSlackSeconds = 1.0;

        /// <summary>
        /// True when <paramref name="rec"/> kept recording past <paramref name="bp"/>.
        /// A focused-vessel breakup or decouple (<c>ParsekFlight.WireBreakupIntoTree</c>)
        /// stamps <c>ChildBranchPointId</c> on a recording that keeps sampling after the
        /// split and reaches its own terminal later, while a split that closes its parent
        /// (<c>CreateSplitBranch</c>, <c>BackgroundRecorder.CloseParentRecording</c>) trims
        /// the parent to the branch UT. So <c>ChildBranchPointId</c> alone does not say the
        /// flight ended at that branch, and a different-vessel child of it is not where the
        /// watched flight went. Unknown UTs answer false (the old ended-at-split reading).
        /// </summary>
        internal static bool RecordingContinuedPastBranchPoint(Recording rec, BranchPoint bp)
        {
            if (rec == null || bp == null || double.IsNaN(bp.UT) || double.IsInfinity(bp.UT))
                return false;

            double coalesce = double.IsNaN(bp.CoalesceWindow) || bp.CoalesceWindow < 0.0
                ? 0.0
                : bp.CoalesceWindow;
            double endUT = rec.EndUT;
            if (double.IsNaN(endUT) || double.IsInfinity(endUT))
                return false;

            return endUT > bp.UT + coalesce + WatchSplitEndSlackSeconds;
        }

        /// <summary>
        /// True when <paramref name="rec"/> ended by merging into another vessel at
        /// <paramref name="bp"/>: an EVA kerbal that boarded (terminal Boarded at a Board point) or
        /// a ship absorbed at a dock (terminal Docked at a Dock point). Such a recording has no
        /// flight of its own after the merge, so the vessel it merged into is where the watched
        /// flight went, even when its last samples run past the branch UT (a board's recording
        /// keeps the kerbal's climb into the hatch, seconds after the Board point).
        /// </summary>
        internal static bool EndedByMergeAtBranchPoint(Recording rec, BranchPoint bp)
        {
            if (rec == null || bp == null || !rec.TerminalStateValue.HasValue)
                return false;
            TerminalState t = rec.TerminalStateValue.Value;
            return (t == TerminalState.Boarded && bp.Type == BranchPointType.Board)
                || (t == TerminalState.Docked && bp.Type == BranchPointType.Dock);
        }

        /// <summary>
        /// The watch's refusal to follow a different-vessel child of <paramref name="bp"/>: the
        /// recording flew on past the branch (<see cref="RecordingContinuedPastBranchPoint"/>)
        /// and did not end by merging there (<see cref="EndedByMergeAtBranchPoint"/>, owner
        /// request 2026-12-12: a boarding hands the camera to the boarded vessel at once).
        /// </summary>
        internal static bool WatchRefusesDifferentVesselPastBranch(string site, Recording rec, BranchPoint bp)
        {
            if (!RecordingContinuedPastBranchPoint(rec, bp))
                return false;
            if (!EndedByMergeAtBranchPoint(rec, bp))
                return true;
            var ic = CultureInfo.InvariantCulture;
            ParsekLog.VerboseRateLimited("Watch",
                "merge-past-branch-" + site + "-" + rec.RecordingId,
                site + ": rec '" + rec.VesselName + "' (" + rec.RecordingId + ") ended "
                    + rec.TerminalStateValue.Value + " at branch " + bp.Id + " type=" + bp.Type
                    + " bpUT=" + bp.UT.ToString("F2", ic)
                    + " recEndUT=" + rec.EndUT.ToString("F2", ic)
                    + " - following the vessel it merged into");
            return false;
        }

        private static void LogContinuedPastBranchPointSkip(string site, Recording rec, BranchPoint bp)
        {
            var ic = CultureInfo.InvariantCulture;
            ParsekLog.VerboseRateLimited("Watch",
                "continued-past-branch-" + site + "-" + rec.RecordingId,
                site + ": rec '" + rec.VesselName + "' (" + rec.RecordingId + ") continued past branch "
                    + bp.Id + " type=" + bp.Type
                    + " bpUT=" + bp.UT.ToString("F2", ic)
                    + " recEndUT=" + rec.EndUT.ToString("F2", ic)
                    + " - no same-PID continuation, not following a different-vessel child");
        }

        /// <summary>
        /// Returns the earliest UT at which a preferred watch continuation could become
        /// ghost-active, even if it is not active yet. This is used to extend the
        /// watch-end hold timer for quickload-resumed branches whose continuation data
        /// starts later than the parent branch boundary. When <paramref name="supersedes"/>
        /// is non-null, candidates are resolved through the supersede graph before the
        /// activity / activation-UT check so re-fly forks extend the hold timer until
        /// the canonical fork ghost becomes active. <paramref name="watchedIdentityGuid"/> picks the
        /// preferred continuation at an Undock exactly as in <see cref="FindNextWatchTarget"/>.
        /// </summary>
        internal static bool TryGetPendingWatchActivationUT(
            Recording currentRec,
            IReadOnlyList<Recording> committed,
            IReadOnlyList<RecordingTree> trees,
            Func<int, bool> isGhostActive,
            out double activationUT,
            IReadOnlyList<RecordingSupersedeRelation> supersedes = null,
            string watchedIdentityGuid = null,
            int depth = 0)
        {
            activationUT = double.NaN;
            const int MaxRecursionDepth = 10;
            if (currentRec == null || committed == null || depth > MaxRecursionDepth)
                return false;

            // Case 1: Chain continuation.
            if (!string.IsNullOrEmpty(currentRec.ChainId)
                && currentRec.ChainIndex >= 0
                && currentRec.ChainBranch == 0)
            {
                int nextChainIndex = RecordingChainQueries.NextChainIndexAfter(currentRec, committed);
                for (int j = 0; j < committed.Count; j++)
                {
                    var candidate = committed[j];
                    if (candidate.ChainId != currentRec.ChainId
                        || candidate.ChainBranch != 0
                        || candidate.ChainIndex != nextChainIndex)
                    {
                        continue;
                    }

                    int resolvedIdx = ResolveSupersedeIndex(j, committed, supersedes);
                    if (resolvedIdx < 0 || resolvedIdx >= committed.Count)
                        continue;
                    Recording resolved = committed[resolvedIdx];
                    if (resolved == null)
                        continue;

                    if (isGhostActive != null && isGhostActive(resolvedIdx))
                        return false;

                    return resolved.TryGetGhostActivationStartUT(out activationUT);
                }
            }

            // Case 2: Tree branching via ChildBranchPointId. Mirror FindNextWatchTarget:
            // prefer same-PID continuation, otherwise allow non-debris fallback on
            // non-breakup branches.
            if (!string.IsNullOrEmpty(currentRec.ChildBranchPointId)
                && currentRec.IsTreeRecording
                && trees != null)
            {
                BranchPoint bp = null;
                for (int t = 0; t < trees.Count; t++)
                {
                    var tree = trees[t];
                    if (tree.Id != currentRec.TreeId)
                        continue;

                    for (int b = 0; b < tree.BranchPoints.Count; b++)
                    {
                        if (tree.BranchPoints[b].Id == currentRec.ChildBranchPointId)
                        {
                            bp = tree.BranchPoints[b];
                            break;
                        }
                    }
                    break;
                }

                if (bp != null)
                {
                    double samePidActivationUT = double.NaN;
                    double fallbackActivationUT = double.NaN;
                    bool sawSamePidContinuation = false;
                    bool sawActiveFallback = false;
                    bool allowDifferentPidFallback = bp.Type != BranchPointType.Breakup;
                    int identityIdx = FindWatchedIdentityChild(
                        "TryGetPendingWatchActivationUT", currentRec, bp, committed, supersedes, watchedIdentityGuid);
                    for (int c = 0; c < bp.ChildRecordingIds.Count; c++)
                    {
                        string childId = bp.ChildRecordingIds[c];
                        for (int j = 0; j < committed.Count; j++)
                        {
                            var raw = committed[j];
                            if (raw.RecordingId != childId)
                            {
                                continue;
                            }

                            int resolvedIdx = ResolveSupersedeIndex(j, committed, supersedes);
                            if (resolvedIdx < 0 || resolvedIdx >= committed.Count)
                                continue;
                            Recording candidate = committed[resolvedIdx];
                            if (candidate == null)
                                continue;

                            bool isPidMatch = identityIdx >= 0
                                ? resolvedIdx == identityIdx
                                : RecordingTree.ChildFliesVesselOn(bp, currentRec, candidate);
                            bool isAllowedFallback = allowDifferentPidFallback && !candidate.IsDebris;
                            if (!isPidMatch && !isAllowedFallback)
                                continue;

                            if (isPidMatch)
                            {
                                sawSamePidContinuation = true;

                                if (isGhostActive != null && isGhostActive(resolvedIdx))
                                    return false;

                                if (candidate.TryGetGhostActivationStartUT(out double candidateActivationUT))
                                    samePidActivationUT = MinPendingActivationUT(samePidActivationUT, candidateActivationUT);

                                if (TryGetPendingWatchActivationUT(
                                        candidate, committed, trees, isGhostActive, out double deeperActivationUT, supersedes, watchedIdentityGuid, depth + 1))
                                {
                                    samePidActivationUT = MinPendingActivationUT(samePidActivationUT, deeperActivationUT);
                                }
                                continue;
                            }

                            if (isGhostActive != null && isGhostActive(resolvedIdx))
                            {
                                sawActiveFallback = true;
                                continue;
                            }

                            if (candidate.TryGetGhostActivationStartUT(out double candidateActivationFallbackUT))
                                fallbackActivationUT = MinPendingActivationUT(fallbackActivationUT, candidateActivationFallbackUT);
                        }
                    }

                    if (sawSamePidContinuation && !double.IsNaN(samePidActivationUT))
                    {
                        activationUT = samePidActivationUT;
                        return true;
                    }
                    if (sawSamePidContinuation)
                        return false;
                    if (sawActiveFallback)
                        return false;
                    if (!double.IsNaN(fallbackActivationUT)
                        && WatchRefusesDifferentVesselPastBranch("TryGetPendingWatchActivationUT", currentRec, bp))
                    {
                        LogContinuedPastBranchPointSkip("TryGetPendingWatchActivationUT", currentRec, bp);
                        return false;
                    }
                    if (!double.IsNaN(fallbackActivationUT))
                    {
                        activationUT = fallbackActivationUT;
                        return true;
                    }
                }
            }

            return false;
        }

        internal static float ComputePendingWatchHoldSeconds(
            float baseHoldSeconds,
            double currentUT,
            double continuationActivationUT,
            float warpRate)
        {
            if (baseHoldSeconds < 0f)
                baseHoldSeconds = 0f;

            if (double.IsNaN(continuationActivationUT) || continuationActivationUT <= currentUT)
                return baseHoldSeconds;

            // #369: harden against NaN warp rate — Mathf.Ceil((x / NaN) + grace) is
            // NaN and Mathf.Clamp on NaN silently falls through to the base hold.
            float effectiveWarpRate = (!float.IsNaN(warpRate) && warpRate > 0.01f) ? warpRate : 1f;
            float requiredSeconds = Mathf.Ceil((float)((continuationActivationUT - currentUT) / effectiveWarpRate)
                + WatchMode.PendingPostActivationGraceSeconds);
            return Mathf.Clamp(Mathf.Max(baseHoldSeconds, requiredSeconds), baseHoldSeconds, WatchMode.MaxPendingHoldSeconds);
        }

        internal static void ComputePendingWatchHoldWindow(
            float baseHoldSeconds,
            float currentRealtime,
            double currentUT,
            double continuationActivationUT,
            float warpRate,
            out float holdUntilRealTime,
            out float holdMaxRealTime)
        {
            float holdSeconds = ComputePendingWatchHoldSeconds(
                baseHoldSeconds,
                currentUT,
                continuationActivationUT,
                warpRate);

            holdUntilRealTime = currentRealtime + holdSeconds;
            if (!double.IsNaN(continuationActivationUT) && continuationActivationUT > currentUT)
            {
                holdMaxRealTime = currentRealtime + WatchMode.MaxPendingHoldSeconds;
                holdUntilRealTime = Mathf.Min(holdUntilRealTime, holdMaxRealTime);
            }
            else
            {
                holdMaxRealTime = holdUntilRealTime;
            }
        }

        private static double MinPendingActivationUT(double currentBest, double candidate)
        {
            if (double.IsNaN(candidate))
                return currentBest;
            if (double.IsNaN(currentBest))
                return candidate;
            return Math.Min(currentBest, candidate);
        }

        #endregion
    }
}
