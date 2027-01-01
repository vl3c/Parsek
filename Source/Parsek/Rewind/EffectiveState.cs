using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    internal enum TimelineInactiveReason
    {
        None,
        SupersededByRelation,
        RewindRetired,
    }

    /// <summary>
    /// Phase 2 of Rewind-to-Staging (design doc sections 3.1 / 3.2 / 3.3).
    ///
    /// Central helper for the two derived, read-only sets every subsystem routes
    /// its "is this in effect?" questions through:
    ///
    /// <list type="bullet">
    ///   <item><description><c>ERS</c> (Effective Recording Set): committed, visible (not superseded), not <c>NotCommitted</c>, minus the active re-fly's <c>SessionSuppressedSubtree</c>.</description></item>
    ///   <item><description><c>ELS</c> (Effective Ledger Set): <see cref="GameActions.Ledger.Actions"/> minus any action whose <see cref="GameAction.ActionId"/> appears in <see cref="ParsekScenario.LedgerTombstones"/>.</description></item>
    /// </list>
    ///
    /// Read-only. Never mutates the source collections. Values are cached and
    /// invalidated via version counters on the three source surfaces:
    /// <see cref="RecordingStore.StateVersion"/>,
    /// <see cref="ParsekScenario.SupersedeStateVersion"/> /
    /// <see cref="ParsekScenario.TombstoneStateVersion"/>, and
    /// <see cref="Ledger.StateVersion"/>.
    /// Also invalidated by identity of the active <see cref="ReFlySessionMarker"/> —
    /// switching marker identity (or null -> non-null) changes the
    /// <see cref="SessionSuppressedSubtree(ReFlySessionMarker)"/> closure.
    /// </summary>
    public static partial class EffectiveState
    {
        private static readonly object syncRoot = new object();

        private static int ersCacheStoreVersion = int.MinValue;
        private static int ersCacheSupersedeVersion = int.MinValue;
        private static object ersCacheMarkerIdentity;
        private static IReadOnlyList<Recording> ersCache;

        private static int elsCacheLedgerVersion = int.MinValue;
        private static int elsCacheTombstoneVersion = int.MinValue;
        private static IReadOnlyList<GameAction> elsCache;

        private static object suppressionCacheMarkerIdentity;
        private static int suppressionCacheStoreVersion = int.MinValue;
        // Runtime suppression uses the marker origin. Merge-time append can
        // walk from SupersedeTargetId for one commit, so the root participates
        // in the single-slot cache discriminator.
        private static string suppressionCacheRootOverride;
        private static HashSet<string> suppressionCache;

        // Cache for the cascade overload of ComputeRewindRetiredRecordingIds
        // when called with the live store + scenario lists. Per-frame
        // consumers (RecordingsTableUI per-row, ParsekKSC.Update per-rec) hit
        // this path with the same inputs every frame; without the cache, each
        // call recomputes the fixed-point closure over the full recordings
        // list and would also re-emit the Verbose cascade log on every call.
        // Same versioning shape as the ERS cache (StateVersion +
        // SupersedeStateVersion) because every retirement-list mutation site
        // (LoadTimeSweep, TreeDiscardPurge) bumps SupersedeStateVersion
        // alongside the write.
        private static int retiredCacheStoreVersion = int.MinValue;
        private static int retiredCacheSupersedeVersion = int.MinValue;
        private static HashSet<string> retiredCache;

        // The timeline-inactive map of the live lists, read every frame by the flight flags pass.
        // Keyed like retiredCache, plus the three lists' identity and length, so a row added or
        // dropped ahead of its version bump is a miss too.
        private static int inactiveCacheStoreVersion = int.MinValue;
        private static int inactiveCacheSupersedeVersion = int.MinValue;
        private static object inactiveCacheSupersedes;
        private static object inactiveCacheRetirements;
        private static int inactiveCacheRecordingCount = -1;
        private static int inactiveCacheSupersedeCount = -1;
        private static int inactiveCacheRetirementCount = -1;
        private static Dictionary<string, TimelineInactiveReason> inactiveCache;

        /// <summary>Resets all caches. For unit tests only.</summary>
        internal static void ResetCachesForTesting()
        {
            lock (syncRoot)
            {
                ersCacheStoreVersion = int.MinValue;
                ersCacheSupersedeVersion = int.MinValue;
                ersCacheMarkerIdentity = null;
                ersCache = null;

                elsCacheLedgerVersion = int.MinValue;
                elsCacheTombstoneVersion = int.MinValue;
                elsCache = null;

                suppressionCacheMarkerIdentity = null;
                suppressionCacheStoreVersion = int.MinValue;
                suppressionCacheRootOverride = null;
                suppressionCache = null;

                retiredCacheStoreVersion = int.MinValue;
                retiredCacheSupersedeVersion = int.MinValue;
                retiredCache = null;

                inactiveCache = null;
                inactiveCacheSupersedes = null;
                inactiveCacheRetirements = null;
            }

            SupersedeCommit.ResetWorldActionSafetyCacheForTesting();
            SlotInteractionSeal.ResetCacheForTesting();
        }

        /// <summary>
        /// Walks forward through <paramref name="supersedes"/> starting at
        /// <paramref name="originRecordingId"/>. For each current id, looks
        /// for a supersede relation with <c>OldRecordingId == current</c>; if
        /// found, advances to <c>NewRecordingId</c>. Returns the last id
        /// reached when no relation matches (the "orphan endpoint" in design
        /// §5.2: the final <c>NewRecordingId</c> IS the effective id).
        /// Cycle guard via visited HashSet: A -> B -> A logs Warn tagged
        /// <c>[Supersede]</c> and returns the last-visited id. Null / empty
        /// origin returns null. Null / empty supersede list is treated as
        /// chain-length 0 (origin is already effective).
        /// </summary>
        // TODO(phase >=3): halt walk at cross-tree boundaries once cross-tree supersedes are producible (design §5.2).
        // Tracked in docs/dev/todo-and-known-bugs.md (Phase 3+ work).
        public static string EffectiveRecordingId(
            string originRecordingId,
            IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            if (string.IsNullOrEmpty(originRecordingId))
                return null;

            if (supersedes == null || supersedes.Count == 0)
                return originRecordingId;

            var visited = new HashSet<string>(StringComparer.Ordinal);
            string current = originRecordingId;
            visited.Add(current);

            while (true)
            {
                string next = null;
                for (int i = 0; i < supersedes.Count; i++)
                {
                    var rel = supersedes[i];
                    if (rel == null) continue;
                    if (string.Equals(rel.OldRecordingId, current, StringComparison.Ordinal))
                    {
                        next = rel.NewRecordingId;
                        break;
                    }
                }

                if (string.IsNullOrEmpty(next))
                    return current; // orphan endpoint / chain terminus

                if (visited.Contains(next))
                {
                    ParsekLog.Warn("Supersede",
                        $"EffectiveRecordingId: cycle detected in supersede chain starting from {originRecordingId} " +
                        $"at current={current} next={next}; returning last-visited={current}");
                    return current;
                }

                visited.Add(next);
                current = next;
            }
        }

        /// <summary>
        /// Composite chain-then-supersede walker. From <paramref name="originRecordingId"/>,
        /// hops alternately through chain links (via <see cref="ResolveChainTerminalRecording"/>)
        /// and supersede edges (via <paramref name="supersedes"/>) until neither hop
        /// advances. Cycle-safe via a single <see cref="HashSet{T}"/> shared across BOTH
        /// hop kinds — a cross-edge cycle (e.g., chain hop A-&gt;B plus supersede hop
        /// B-&gt;A) is rejected by the visited guard, logs a Warn under the
        /// <c>[Supersede]</c> tag, and returns the last-visited id. Null / empty origin
        /// returns null.
        /// <para>
        /// Used by callers that must follow a slot's logical tip through both
        /// chain splits (e.g., rewind-UT split into HEAD + TIP) AND subsequent
        /// supersede rewrites (e.g., supersede TIP -&gt; fork): <see cref="ChildSlot.EffectiveRecordingId"/>,
        /// the <c>ResolveRewindPointSlotIndexForRecording</c> comparison hop, and the
        /// <c>IsInSupersedeForwardTrail</c> BFS chain extension. Pure-supersede readers
        /// (<see cref="IsVisible"/>, <see cref="IsSupersededByRelation"/>,
        /// <see cref="ComputeERS"/>) stay on the id-local <see cref="EffectiveRecordingId(string, IReadOnlyList{RecordingSupersedeRelation})"/>
        /// walker because chain membership alone does NOT hide a recording.
        /// </para>
        /// </summary>
        internal static string EffectiveTipRecordingId(
            string originRecordingId,
            IReadOnlyList<RecordingSupersedeRelation> supersedes)
            => EffectiveTipRecordingId(originRecordingId, supersedes, recById: null);

        /// <summary>
        /// Hot-loop overload of
        /// <see cref="EffectiveTipRecordingId(string, IReadOnlyList{RecordingSupersedeRelation})"/>
        /// taking a pre-built id → recording index. The walker's chain-hop
        /// branch does a <see cref="FindRecordingById"/> call on every
        /// iteration; without the index that's an O(N) linear scan of
        /// <see cref="RecordingStore.CommittedRecordings"/>. A pass over many
        /// recordings (<see cref="RewindSlotClaims"/>) builds the index once
        /// and passes it in. Pass <c>null</c> to fall back to the linear
        /// scan (single-shot callers, tests, the legacy overload above).
        /// Pass 5 review M2.
        /// </summary>
        internal static string EffectiveTipRecordingId(
            string originRecordingId,
            IReadOnlyList<RecordingSupersedeRelation> supersedes,
            IReadOnlyDictionary<string, Recording> recById)
            => EffectiveTipRecordingId(originRecordingId, supersedes, recById, treeContext: null);

        /// <summary>
        /// Tree-context overload. The switch-continuation hop added for
        /// REFLY-QUALIFY-AND-TIP-WALKS-DISAGREE needs the OWNING TREE to read
        /// branch points, and <see cref="TreeCommitService.CommitTree"/> runs the
        /// promotion pass BEFORE the tree is in
        /// <see cref="RecordingStore.CommittedTrees"/> (the recordings are not in
        /// <see cref="RecordingStore.CommittedRecordings"/> yet either). Callers
        /// holding the pending tree pass it here exactly as they do for
        /// <see cref="ResolveChainTerminalRecording(Recording, RecordingTree)"/>;
        /// everyone else keeps the null-context overload, which resolves the tree
        /// from the committed store.
        /// </summary>
        internal static string EffectiveTipRecordingId(
            string originRecordingId,
            IReadOnlyList<RecordingSupersedeRelation> supersedes,
            IReadOnlyDictionary<string, Recording> recById,
            RecordingTree treeContext)
            => EffectiveTipRecordingId(
                originRecordingId, supersedes, recById, treeContext, followOwnEvaBoard: true);

        /// <summary>
        /// Core overload. <paramref name="followOwnEvaBoard"/> selects whether the
        /// chain hop follows the vessel through its own EVA / same-vessel Board branch
        /// points (owner ruling 2026-09-27, every slot consumer) or only through switch
        /// continuations (the map-presence chain-tip segment borrow, a rendering read).
        /// </summary>
        internal static string EffectiveTipRecordingId(
            string originRecordingId,
            IReadOnlyList<RecordingSupersedeRelation> supersedes,
            IReadOnlyDictionary<string, Recording> recById,
            RecordingTree treeContext,
            bool followOwnEvaBoard)
        {
            if (string.IsNullOrEmpty(originRecordingId))
                return null;

            var visited = new HashSet<string>(StringComparer.Ordinal);
            string current = originRecordingId;
            visited.Add(current);

            while (true)
            {
                // Chain hop: only fires when current is a chain member with a
                // resolvable tip distinct from itself. Uses the existing tree
                // scan in ResolveChainTerminalRecording.
                //
                // Pass 6 review M1 — mid-chain supersede invariant:
                // This walker hops chain-tip BEFORE checking the supersede
                // table. For a chain {A0, A1, A2} with a supersede edge
                // anchored at the chain TIP (A2 → B), the walker correctly
                // hops A0 → A2 → B. But for a supersede edge anchored at a
                // NON-tip chain member (e.g. A1 → B), the walker would hop
                // A0 → A2 and exit (A2 has no supersede edge), silently
                // routing past B. This is currently safe because every
                // splitter-produced supersede targets the chain TIP by
                // design: RecordingTreeSplitter.SplitOriginAtRewindUT
                // creates HEAD/TIP as chain siblings with TIP at the higher
                // index, and AppendRelations writes the row at TIP. The
                // assumption holds for nested Re-Fly because each Re-Fly
                // creates a fresh chain with TIP at the highest ChainIndex.
                //
                // If a future feature introduces a mid-chain supersede
                // (e.g. retro-active history surgery, branch-edit), the
                // walker must be reworked to enumerate supersede edges on
                // every chain member, not just the tip — see the test
                // EffectiveTipRecordingId_MidChainSupersede_AssumptionHolds
                // for a concrete fixture showing the current (correct-by-
                // assumption) behavior.
                //
                // REFLY-QUALIFY-AND-TIP-WALKS-DISAGREE (2026-09-15): the hop
                // routes through ResolveTerminalRecordingAcrossSwitchContinuations
                // rather than the bare chain walk, so this walker answers over the
                // SAME recording as UnfinishedFlightClassifier.TryQualify and the
                // candidate-shape gate. PR #1427's contract is that a flight
                // continued through a stock Switch-To is ONE flight, so the tip
                // identity every slot consumer reads (ChildSlot.EffectiveRecordingId,
                // IsSlotEffectiveTipOpen, the CommitTree tip promotion,
                // RewindInvoker's slot resolution) must name what qualify named.
                // The cheap-exit gate widens from "has a ChainId" to "has a ChainId
                // OR a child branch point": a switch-continuation segment carries no
                // ChainId, and those two fields are the only ways the combined walk
                // can advance, so a recording with neither still skips the
                // owning-tree scan the combined walker would otherwise run.
                Recording currentRec = LookupRecordingId(current, recById);
                if (currentRec == null && treeContext?.Recordings != null)
                    treeContext.Recordings.TryGetValue(current, out currentRec);
                if (currentRec != null
                    && (!string.IsNullOrEmpty(currentRec.ChainId)
                        || !string.IsNullOrEmpty(currentRec.ChildBranchPointId)))
                {
                    Recording chainTip = ResolveTerminalRecordingAcrossSwitchContinuations(
                        currentRec, treeContext, followOwnEvaBoard);
                    if (chainTip != null
                        && !string.IsNullOrEmpty(chainTip.RecordingId)
                        && !string.Equals(chainTip.RecordingId, current, StringComparison.Ordinal))
                    {
                        string nextChain = chainTip.RecordingId;
                        if (!visited.Add(nextChain))
                        {
                            ParsekLog.Warn("Supersede",
                                $"EffectiveTipRecordingId: cycle detected at chain-hop from {current} to {nextChain}; returning last-visited={current}");
                            return current;
                        }
                        current = nextChain;
                        continue;
                    }
                }

                // Supersede hop: scan supersedes for OldRecordingId == current.
                string next = null;
                if (supersedes != null)
                {
                    for (int i = 0; i < supersedes.Count; i++)
                    {
                        var rel = supersedes[i];
                        if (rel == null) continue;
                        if (string.Equals(rel.OldRecordingId, current, StringComparison.Ordinal))
                        {
                            next = rel.NewRecordingId;
                            break;
                        }
                    }
                }

                if (string.IsNullOrEmpty(next))
                    return current; // neither hop advanced; current is the tip

                if (!visited.Add(next))
                {
                    ParsekLog.Warn("Supersede",
                        $"EffectiveTipRecordingId: cycle detected at supersede-hop from {current} to {next}; returning last-visited={current}");
                    return current;
                }
                current = next;
            }
        }

        /// <summary>
        /// Looks up a recording in <see cref="RecordingStore.CommittedRecordings"/>
        /// by id (ordinal compare). Returns null on null/empty id, or when no
        /// recording matches. Used by <see cref="EffectiveTipRecordingId"/> to
        /// resolve the chain hop without taking a dependency on
        /// <c>SupersedeCommit.BuildCommittedRecordingIndex</c>.
        /// </summary>
        private static Recording FindRecordingById(string recordingId)
        {
            if (string.IsNullOrEmpty(recordingId))
                return null;
            var source = RecordingStore.CommittedRecordings;
            if (source == null)
                return null;
            for (int i = 0; i < source.Count; i++)
            {
                var rec = source[i];
                if (rec == null) continue;
                if (string.Equals(rec.RecordingId, recordingId, StringComparison.Ordinal))
                    return rec;
            }
            return null;
        }

        /// <summary>
        /// Raw committed lookup by id, exposed so the open/closed read in
        /// <see cref="UnfinishedFlightClassifier.IsSlotEffectiveTipOpen"/> can
        /// inspect a slot's effective tip MergeState (CommittedProvisional =
        /// open, Immutable = closed) without the classifier itself touching
        /// <c>RecordingStore.CommittedRecordings</c> (which the ERS/ELS grep
        /// gate would flag). The open/closed signal must see NotCommitted /
        /// CommittedProvisional states that ERS would filter out. Scans the flat
        /// committed list first, then falls back to the committed trees so a
        /// chain-tip recording that lives in a committed tree (the same source
        /// <see cref="ResolveChainTerminalRecording"/> walks) resolves even when
        /// it has not been mirrored into the flat list.
        /// </summary>
        internal static Recording FindCommittedRecordingByIdRaw(string recordingId)
        {
            if (string.IsNullOrEmpty(recordingId)) return null;
            var direct = FindRecordingById(recordingId);
            if (direct != null) return direct;

            var trees = RecordingStore.CommittedTrees;
            if (trees != null)
            {
                for (int t = 0; t < trees.Count; t++)
                {
                    var tree = trees[t];
                    if (tree?.Recordings == null) continue;
                    if (tree.Recordings.TryGetValue(recordingId, out var rec) && rec != null)
                        return rec;
                }
            }
            return null;
        }

        /// <summary>
        /// Pass 5 review M2: dict-aware lookup. Returns
        /// <paramref name="recById"/>[<paramref name="recordingId"/>] when
        /// the index is present, falling back to
        /// <see cref="FindRecordingById"/>'s linear scan otherwise. A pass over
        /// many recordings (<see cref="RewindSlotClaims"/>) builds the index
        /// once; a single question scans.
        /// </summary>
        private static Recording LookupRecordingId(
            string recordingId,
            IReadOnlyDictionary<string, Recording> recById)
        {
            if (string.IsNullOrEmpty(recordingId)) return null;
            if (recById != null && recById.TryGetValue(recordingId, out var rec))
                return rec;
            return FindRecordingById(recordingId);
        }

        /// <summary>
        /// Pass 5 review M2: fills the id → recording index used by the
        /// walker / forward-trail dict overloads. Equivalent to
        /// <see cref="SupersedeCommit"/>'s internal builder but lives here
        /// so a <see cref="RewindSlotClaims"/> pass doesn't need
        /// to cross-reference another file's private helper. Building it costs
        /// a walk of the whole committed list, so build it once per pass, never
        /// per recording. Adds nothing on a null store.
        /// </summary>
        internal static void FillRecordingIdIndex(Dictionary<string, Recording> index)
        {
            var source = RecordingStore.CommittedRecordings;
            if (source == null) return;
            for (int i = 0; i < source.Count; i++)
            {
                var rec = source[i];
                if (rec == null || string.IsNullOrEmpty(rec.RecordingId)) continue;
                if (!index.ContainsKey(rec.RecordingId))
                    index.Add(rec.RecordingId, rec);
            }
        }

        /// <summary>
        /// True iff <paramref name="rec"/> is visible per design §3.1:
        /// <c>MergeState != NotCommitted</c> AND walking forward from
        /// <c>rec.RecordingId</c> via <paramref name="supersedes"/> lands on
        /// <c>rec.RecordingId</c> itself (i.e. nothing supersedes it).
        /// Null / empty inputs are safe-false / safe-pass-through.
        /// </summary>
        public static bool IsVisible(Recording rec, IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            if (rec == null) return false;
            if (rec.MergeState == MergeState.NotCommitted) return false;
            if (string.IsNullOrEmpty(rec.RecordingId)) return false;

            if (supersedes == null || supersedes.Count == 0)
                return true;

            string effective = EffectiveRecordingId(rec.RecordingId, supersedes);
            return string.Equals(effective, rec.RecordingId, StringComparison.Ordinal);
        }

        internal static int ResolveRewindPointSlotIndexForRecording(
            RewindPoint rp,
            Recording rec,
            IReadOnlyList<RecordingSupersedeRelation> supersedes,
            RewindSlotClaims claims = null)
        {
            return ResolveRewindPointSlotIndexForRecording(rp, rec, supersedes, out _, claims);
        }

        /// <summary>
        /// The FIRST slot of <paramref name="rp"/> that claims <paramref name="rec"/>
        /// (its origin, the origin's supersede walk, the composite chain+supersede
        /// tip walk, or the origin's supersede forward trail), or -1.
        /// <paramref name="secondClaimantIndex"/> is the next slot that also claims
        /// it, or -1: two claimants mean the slot a Re-Fly picks for this
        /// recording is decided by slot order alone, so a second claimant is
        /// logged (rate-limited: the recordings table resolves per draw). The
        /// returned index is the first claimant either way. A caller that asks for many
        /// recordings in one synchronous pass passes one <paramref name="claims"/>, so each
        /// slot's walks run once instead of once per recording.
        /// </summary>
        internal static int ResolveRewindPointSlotIndexForRecording(
            RewindPoint rp,
            Recording rec,
            IReadOnlyList<RecordingSupersedeRelation> supersedes,
            out int secondClaimantIndex,
            RewindSlotClaims claims = null)
        {
            secondClaimantIndex = -1;
            if (rp == null || rp.ChildSlots == null || rec == null)
                return -1;
            if (string.IsNullOrEmpty(rec.RecordingId))
                return -1;

            var effectiveSupersedes = supersedes ?? Array.Empty<RecordingSupersedeRelation>();
            int first = -1;
            for (int i = 0; i < rp.ChildSlots.Count; i++)
            {
                var slot = rp.ChildSlots[i];
                if (slot == null) continue;
                bool claimed = claims != null
                    ? claims.ClaimedBy(slot.OriginChildRecordingId, effectiveSupersedes)
                        .Contains(rec.RecordingId)
                    : SlotClaimsRecording(slot.OriginChildRecordingId, rec.RecordingId, effectiveSupersedes);
                if (!claimed)
                    continue;
                if (first < 0)
                {
                    first = i;
                    continue;
                }
                secondClaimantIndex = i;
                ParsekLog.WarnRateLimited("Supersede",
                    "slot-double-claim|" + (rp.RewindPointId ?? "") + "|" + rec.RecordingId,
                    string.Format(CultureInfo.InvariantCulture,
                        "Rewind point {0}: slots {1} and {2} both claim recording {3} " +
                        "(origins {4} / {5}); resolving to slot {1}",
                        rp.RewindPointId ?? "<no-rp>", first, i, rec.RecordingId,
                        rp.ChildSlots[first].OriginChildRecordingId ?? "<null>",
                        slot.OriginChildRecordingId ?? "<null>"));
                break;
            }

            return first;
        }

        private static bool SlotClaimsRecording(
            string origin,
            string recordingId,
            IReadOnlyList<RecordingSupersedeRelation> effectiveSupersedes)
        {
            if (string.Equals(origin, recordingId, StringComparison.Ordinal))
                return true;
            string effective = EffectiveRecordingId(origin, effectiveSupersedes);
            if (string.Equals(effective, recordingId, StringComparison.Ordinal))
                return true;
            // Composite tip match: follows the chain-then-supersede walker so
            // a fork can match its slot's origin even when a rewind-UT split
            // separates the slot's origin id (HEAD) from the supersede target
            // (TIP) via a chain hop before the supersede edge to fork.
            // The walks look up two or three ids each: a scan of the committed list per id costs
            // far less than an id index of the whole list built for one question.
            string compositeEffective = EffectiveTipRecordingId(origin, effectiveSupersedes, recById: null);
            if (!string.IsNullOrEmpty(compositeEffective)
                && !string.Equals(compositeEffective, effective, StringComparison.Ordinal)
                && string.Equals(compositeEffective, recordingId, StringComparison.Ordinal))
                return true;
            return IsInSupersedeForwardTrail(origin, recordingId, effectiveSupersedes);
        }

        /// <summary>
        /// The recording ids each rewind point slot claims, collected once per slot origin for one
        /// synchronous pass that asks about many recordings (the Unfinished Flights member list, the
        /// timeline build). Made at the start of the pass and dropped with it, never kept: the walks
        /// read chain links, branch points and supersede rows, and no version moves with all of them.
        /// A window that passes over every recording twice a frame keeps the object for its storage
        /// and calls <see cref="Forget"/> at both ends of the pass.
        /// A pass uses one supersede list throughout. The pass also remembers each recording's
        /// unfinished-flight answer: a table row asks up to four times, and one of the questions
        /// (<see cref="IsChainMemberOfUnfinishedFlight(Recording, RewindSlotClaims)"/>) is about
        /// every recording of the career.
        /// </summary>
        internal sealed class RewindSlotClaims
        {
            private struct Verdict
            {
                internal bool Unfinished;
                internal RewindPoint Point;
                internal int SlotListIndex;
                /// <summary>Null until <see cref="IsListed"/> asks.</summary>
                internal bool? Listed;
            }

            /// <summary>How many recordings with no rewind point a pass names one by one the
            /// first time it meets them; the rest are counted in one line.</summary>
            internal const int FirstSeenLinesPerPass = 20;

            private readonly Dictionary<Recording, Verdict> verdicts = new Dictionary<Recording, Verdict>();
            private readonly HashSet<(string chainId, int branch)> unfinishedChains =
                new HashSet<(string chainId, int branch)>();
            private bool unfinishedChainsKnown;
            private int firstSeenLines;
            private int firstSeenCounted;

            /// <summary>Drops every answer and count, so the next pass works them out anew.</summary>
            internal void Forget()
            {
                verdicts.Clear();
                unfinishedChains.Clear();
                unfinishedChainsKnown = false;
                claimedByOrigin.Clear();
                recordingsById.Clear();
                recordingsByIdKnown = false;
                firstSeenLines = 0;
                firstSeenCounted = 0;
            }

            /// <summary><see cref="TryResolveUnfinishedFlight"/>, worked out once a pass.</summary>
            internal bool Resolve(Recording rec, out RewindPoint rp, out int slotListIndex)
            {
                if (rec == null)
                {
                    rp = null;
                    slotListIndex = -1;
                    return false;
                }
                if (!verdicts.TryGetValue(rec, out Verdict verdict))
                {
                    verdict.Unfinished = ResolveUnfinishedFlight(
                        rec, this, out verdict.Point, out verdict.SlotListIndex);
                    verdicts[rec] = verdict;
                }
                rp = verdict.Point;
                slotListIndex = verdict.SlotListIndex;
                return verdict.Unfinished;
            }

            /// <summary><see cref="IsListedUnfinishedFlight"/>, worked out once a pass.</summary>
            internal bool IsListed(Recording rec)
            {
                if (!Resolve(rec, out RewindPoint rp, out int slotListIndex))
                    return false;
                Verdict verdict = verdicts[rec];
                if (!verdict.Listed.HasValue)
                {
                    verdict.Listed = NeedsAttention(rec, rp, slotListIndex);
                    verdicts[rec] = verdict;
                }
                return verdict.Listed.Value;
            }

            /// <summary>Whether any effective recording of this chain and branch is an
            /// unfinished flight.</summary>
            internal bool IsUnfinishedChain(string chainId, int branch)
            {
                if (!unfinishedChainsKnown)
                {
                    unfinishedChainsKnown = true;
                    IReadOnlyList<Recording> ers = ComputeERS();
                    for (int i = 0; ers != null && i < ers.Count; i++)
                        if (ers[i] != null && !string.IsNullOrEmpty(ers[i].ChainId)
                            && Resolve(ers[i], out _, out _))
                            unfinishedChains.Add((ers[i].ChainId, ers[i].ChainBranch));
                }
                return unfinishedChains.Contains((chainId, branch));
            }

            /// <summary>True when the line about a recording with no rewind point is left to
            /// <see cref="LogFirstSeenSummary"/>.</summary>
            internal bool FoldsFirstLine(string recId, string reason)
            {
                if (!ParsekLog.IsFirstState("UnfinishedFlights", recId)
                    || firstSeenLines++ < FirstSeenLinesPerPass)
                    return false;
                ParsekLog.NoteState("UnfinishedFlights", recId, reason);
                firstSeenCounted++;
                return true;
            }

            /// <summary>At the end of the pass: one line for the recordings whose first line
            /// was left out. Nothing when there were none.</summary>
            internal void LogFirstSeenSummary()
            {
                if (firstSeenCounted == 0)
                    return;
                ParsekLog.Verbose("UnfinishedFlights",
                    "IsUnfinishedFlight=false for " + firstSeenCounted.ToString(CultureInfo.InvariantCulture)
                    + " more recordings with no rewind point, seen for the first time; a change is written per recording");
                firstSeenCounted = 0;
            }

            private readonly Dictionary<string, HashSet<string>> claimedByOrigin =
                new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            private readonly Dictionary<string, Recording> recordingsById =
                new Dictionary<string, Recording>(StringComparer.Ordinal);
            private bool recordingsByIdKnown;

            /// <summary>What <see cref="CollectSlotClaimedIds"/> returns for this origin.</summary>
            internal HashSet<string> ClaimedBy(
                string origin, IReadOnlyList<RecordingSupersedeRelation> supersedes)
            {
                string key = origin ?? string.Empty;
                if (claimedByOrigin.TryGetValue(key, out HashSet<string> claimed))
                    return claimed;
                if (!recordingsByIdKnown)
                {
                    FillRecordingIdIndex(recordingsById);
                    recordingsByIdKnown = true;
                }
                claimed = CollectSlotClaimedIds(origin, supersedes, recordingsById);
                claimedByOrigin[key] = claimed;
                return claimed;
            }
        }

        /// <summary>
        /// Every recording id <see cref="SlotClaimsRecording"/> answers true for with this origin:
        /// the origin, its supersede walk, its composite tip and its whole forward trail. None of
        /// them depends on the recording asked about, so one set answers every recording.
        /// </summary>
        internal static HashSet<string> CollectSlotClaimedIds(
            string origin,
            IReadOnlyList<RecordingSupersedeRelation> supersedes,
            IReadOnlyDictionary<string, Recording> recById)
        {
            var claimed = new HashSet<string>(StringComparer.Ordinal);
            if (string.IsNullOrEmpty(origin))
                return claimed;
            WalkSupersedeForwardTrail(origin, null, supersedes, recById, claimed);
            claimed.Add(EffectiveRecordingId(origin, supersedes));
            claimed.Add(EffectiveTipRecordingId(origin, supersedes, recById));
            return claimed;
        }

        private static bool IsInSupersedeForwardTrail(
            string originRecordingId,
            string targetRecordingId,
            IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            if (string.IsNullOrEmpty(originRecordingId)
                || string.IsNullOrEmpty(targetRecordingId))
                return false;
            return WalkSupersedeForwardTrail(originRecordingId, targetRecordingId, supersedes,
                recById: null, visited: new HashSet<string>(StringComparer.Ordinal));
        }

        /// <summary>
        /// Walks the forward trail of <paramref name="originRecordingId"/> into
        /// <paramref name="visited"/>, stopping with true at
        /// <paramref name="targetRecordingId"/>; a null target walks the whole trail.
        /// <paramref name="recById"/> replaces the committed-list scan per id when given.
        /// </summary>
        private static bool WalkSupersedeForwardTrail(
            string originRecordingId,
            string targetRecordingId,
            IReadOnlyList<RecordingSupersedeRelation> supersedes,
            IReadOnlyDictionary<string, Recording> recById,
            HashSet<string> visited)
        {
            // Needed for hybrid legacy-star plus new-linear graphs where a
            // mid-chain recording is still part of the slot even when it is no
            // longer the EffectiveRecordingId tip. Now extended with chain hops
            // so the BFS frontier includes both supersede children AND the
            // chain tip of each dequeued node — required after rewind-UT splits
            // separate the slot's origin (HEAD) from the supersede edge target
            // (TIP) via a chain link.
            bool hasSupersedes = supersedes != null && supersedes.Count > 0;

            var queue = new Queue<string>();
            visited.Add(originRecordingId);
            queue.Enqueue(originRecordingId);

            while (queue.Count > 0)
            {
                string current = queue.Dequeue();

                // Chain hop: before walking supersede edges, enqueue current's
                // chain tip if it's a distinct recording id. Visited guard
                // prevents revisiting; reaching the target via chain alone
                // counts as in-trail.
                // Same combined chain + switch-continuation hop as
                // EffectiveTipRecordingId (REFLY-QUALIFY-AND-TIP-WALKS-DISAGREE):
                // this BFS is the sibling walker that decides slot membership, so
                // it must reach the same tip the composite walker returns or a
                // fork behind a switch continuation would fail to match its slot.
                Recording currentRec = LookupRecordingId(current, recById);
                if (currentRec != null
                    && (!string.IsNullOrEmpty(currentRec.ChainId)
                        || !string.IsNullOrEmpty(currentRec.ChildBranchPointId)))
                {
                    Recording chainTip = ResolveTerminalRecordingAcrossSwitchContinuations(
                        currentRec, null);
                    if (chainTip != null
                        && !string.IsNullOrEmpty(chainTip.RecordingId)
                        && !string.Equals(chainTip.RecordingId, current, StringComparison.Ordinal))
                    {
                        string nextChain = chainTip.RecordingId;
                        if (string.Equals(nextChain, targetRecordingId, StringComparison.Ordinal))
                            return true;
                        if (visited.Add(nextChain))
                            queue.Enqueue(nextChain);
                    }
                }

                if (!hasSupersedes) continue;

                for (int i = 0; i < supersedes.Count; i++)
                {
                    var rel = supersedes[i];
                    if (rel == null) continue;
                    if (!string.Equals(rel.OldRecordingId, current, StringComparison.Ordinal))
                        continue;
                    string next = rel.NewRecordingId;
                    if (string.IsNullOrEmpty(next)) continue;
                    if (string.Equals(next, targetRecordingId, StringComparison.Ordinal))
                        return true;
                    if (visited.Add(next))
                        queue.Enqueue(next);
                }
            }

            return false;
        }

        /// <summary>
        /// True iff <paramref name="rec"/> is replaced by an explicit supersede
        /// relation. Unlike <see cref="IsVisible"/>, this does not filter
        /// NotCommitted rows; raw-indexed UI and ghost systems use it to hide
        /// old committed timeline entries without changing their index space.
        /// </summary>
        public static bool IsSupersededByRelation(
            Recording rec,
            IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            if (rec == null) return false;
            if (string.IsNullOrEmpty(rec.RecordingId)) return false;
            if (supersedes == null || supersedes.Count == 0) return false;

            string effective = EffectiveRecordingId(rec.RecordingId, supersedes);
            return !string.Equals(effective, rec.RecordingId, StringComparison.Ordinal);
        }

        /// <summary>
        /// Computes the subset of <paramref name="recordings"/> replaced by an
        /// explicit supersede relation. This is the raw-index compatibility
        /// helper for systems that still iterate <see cref="RecordingStore.CommittedRecordings"/>
        /// but must suppress old recordings consistently with ERS.
        /// </summary>
        internal static HashSet<string> ComputeSupersededRecordingIdsByRelation(
            IReadOnlyList<Recording> recordings,
            IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            var result = new HashSet<string>(StringComparer.Ordinal);
            if (recordings == null || recordings.Count == 0)
                return result;
            if (supersedes == null || supersedes.Count == 0)
                return result;

            var liveIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < recordings.Count; i++)
            {
                var rec = recordings[i];
                if (rec == null || string.IsNullOrEmpty(rec.RecordingId))
                    continue;
                liveIds.Add(rec.RecordingId);
            }

            for (int i = 0; i < supersedes.Count; i++)
            {
                var rel = supersedes[i];
                if (!IsHidingSupersedeRow(rel))
                    continue;
                if (!liveIds.Contains(rel.OldRecordingId))
                    continue;
                result.Add(rel.OldRecordingId);
            }

            return result;
        }

        /// <summary>
        /// Whether a supersede row hides its old recording from playback: both ids set and
        /// different. The new recording need not exist (a one-sided orphan row still hides
        /// the old one). The one row predicate behind
        /// <see cref="ComputeSupersededRecordingIdsByRelation"/>; a consumer that must agree
        /// with playback on which recordings no longer play reads it too.
        /// </summary>
        internal static bool IsHidingSupersedeRow(RecordingSupersedeRelation rel)
        {
            return rel != null
                && !string.IsNullOrEmpty(rel.OldRecordingId)
                && !string.IsNullOrEmpty(rel.NewRecordingId)
                && !string.Equals(rel.OldRecordingId, rel.NewRecordingId, StringComparison.Ordinal);
        }

        internal static HashSet<string> ComputeRewindRetiredRecordingIds(
            IReadOnlyList<RecordingRewindRetirement> retirements)
        {
            var result = new HashSet<string>(StringComparer.Ordinal);
            if (retirements == null || retirements.Count == 0)
                return result;

            for (int i = 0; i < retirements.Count; i++)
            {
                var retirement = retirements[i];
                if (retirement == null || string.IsNullOrEmpty(retirement.RecordingId))
                    continue;
                result.Add(retirement.RecordingId);
            }

            return result;
        }

        /// <summary>
        /// Cascade overload: returns the retired id set plus every recording
        /// reachable by two edges. (1) Parent-anchor: any recording whose
        /// <see cref="Recording.ParentAnchorRecordingId"/> resolves
        /// (transitively) to a retired id. (2) Rolled-back-fork chain
        /// continuation: a rolled-back Re-Fly retires only its fork's chain
        /// HEAD (the dropped supersede relation's <c>NewRecordingId</c>), so a
        /// higher-<see cref="Recording.ChainIndex"/> member sharing the head's
        /// <see cref="Recording.ChainId"/> AND
        /// <see cref="Recording.ProvisionalForRpId"/> is part of the same
        /// rolled-back fork and is retired too (otherwise it survives and renders
        /// as a duplicate ghost alongside the restored original). The
        /// ProvisionalForRpId match scopes the chain edge so a legitimate
        /// committed chain that merely shares a ChainId is never over-retired.
        /// Fixed-point closure walks both edges until no more are added; bounded
        /// by the recording count and acyclic by the parent-anchor contract
        /// (a child cannot be its own ancestor) and the strictly-increasing
        /// ChainIndex direction of the chain edge.
        ///
        /// <para>Visibility consumers (ERS, timeline-inactive map, ghost
        /// playback skip-state, KSC marker gate, tracking-station spawn
        /// suppression, recordings-table inactive predicate) must use this
        /// overload so that parent-anchored debris of a retired recording
        /// inherits the retirement and does not render as an orphan ghost
        /// alongside the restored recording's own debris.</para>
        ///
        /// <para>The raw per-retirement overload stays the cascade's seed: it
        /// reads rows, not visibility-derived cascade ids.</para>
        /// </summary>
        internal static HashSet<string> ComputeRewindRetiredRecordingIds(
            IReadOnlyList<Recording> recordings,
            IReadOnlyList<RecordingRewindRetirement> retirements)
        {
            // Per-frame consumers (RecordingsTableUI per-row,
            // ParsekKSC.Update per-rec, GhostMapPresence) call this every
            // frame with the live store + scenario lists. Fast-path the
            // call so each per-frame loop pays the cascade closure cost
            // once across the (StateVersion, SupersedeStateVersion) window
            // instead of N times per frame. Pure-function tests (which
            // construct ad-hoc lists) miss reference equality and run the
            // compute path directly, which keeps the testable contract honest.
            var scenario = ParsekScenario.Instance;
            // Prefix difference is deliberate and matches the file-wide
            // convention (see ComputeERS): object.ReferenceEquals(null, x)
            // for the Unity-null bypass (Object overloads ==), bare
            // ReferenceEquals(a, b) for pure reference identity.
            bool isLiveStoreCall = !object.ReferenceEquals(null, scenario)
                && ReferenceEquals(recordings, RecordingStore.CommittedRecordings)
                && ReferenceEquals(retirements, scenario.RecordingRewindRetirements);
            int storeVersion = 0;
            int supersedeVersion = 0;
            if (isLiveStoreCall)
            {
                // Capture versions BEFORE compute and stamp the cache with
                // those same captured values after compute, matching the
                // ERS cache contract above. If we re-read at store time, a
                // bump that interleaved with compute would stamp the cache
                // with the post-bump version while the result reflects
                // pre-bump inputs, a stale entry that would survive until
                // the next bump.
                storeVersion = RecordingStore.StateVersion;
                supersedeVersion = scenario.SupersedeStateVersion;
                lock (syncRoot)
                {
                    if (retiredCache != null
                        && retiredCacheStoreVersion == storeVersion
                        && retiredCacheSupersedeVersion == supersedeVersion)
                    {
                        return retiredCache;
                    }
                }
            }

            var result = ComputeRewindRetiredRecordingIdsUncached(recordings, retirements);

            if (isLiveStoreCall)
            {
                lock (syncRoot)
                {
                    retiredCache = result;
                    retiredCacheStoreVersion = storeVersion;
                    retiredCacheSupersedeVersion = supersedeVersion;
                }
            }
            return result;
        }

        private static HashSet<string> ComputeRewindRetiredRecordingIdsUncached(
            IReadOnlyList<Recording> recordings,
            IReadOnlyList<RecordingRewindRetirement> retirements)
        {
            // Seed: the raw per-retirement set. This allocation is NOT
            // memoized by the caller's cache (only the cascade-expanded
            // result HashSet is); the seed scan is O(retirements) and runs
            // on every cache miss, which is fine because misses only happen
            // when StateVersion / SupersedeStateVersion actually changed.
            var result = ComputeRewindRetiredRecordingIds(retirements);
            int seedCount = result.Count;
            if (seedCount == 0 || recordings == null || recordings.Count == 0)
                return result;

            // Dropped-fork chain lookup. A rolled-back Re-Fly drops the fork's
            // supersede relation and retires only the relation's NewRecordingId,
            // which names the fork CHAIN HEAD. The head's chain continuations
            // (the post-seam tail that carries the predicted orbit / later
            // segments) are never named, so without this they survive and render
            // as a duplicate ghost alongside the restored original. Key the seed
            // dropped-fork heads by (ChainId, ProvisionalForRpId) -> minimum
            // ChainIndex; a higher-index member sharing that key is part of the
            // same rolled-back provisional fork. The ProvisionalForRpId match is
            // the load-bearing guard: it scopes the cascade to recordings that
            // are provisional-for-the-same-rolled-back-RP, so a legitimate
            // committed chain that merely shares a ChainId (or a kept origin-split
            // HEAD) is never over-retired.
            var seedForkChains = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < recordings.Count; i++)
            {
                var rec = recordings[i];
                if (rec == null
                    || string.IsNullOrEmpty(rec.RecordingId)
                    || !result.Contains(rec.RecordingId)
                    || string.IsNullOrEmpty(rec.ChainId)
                    || string.IsNullOrEmpty(rec.ProvisionalForRpId))
                    continue;
                string key = rec.ChainId + "|" + rec.ProvisionalForRpId;
                if (!seedForkChains.TryGetValue(key, out int minIndex) || rec.ChainIndex < minIndex)
                    seedForkChains[key] = rec.ChainIndex;
            }

            int parentAnchorAdded = 0;
            int chainContinuationAdded = 0;
            int cascadeAdded;
            do
            {
                cascadeAdded = 0;
                for (int i = 0; i < recordings.Count; i++)
                {
                    var rec = recordings[i];
                    if (rec == null || string.IsNullOrEmpty(rec.RecordingId))
                        continue;
                    if (result.Contains(rec.RecordingId))
                        continue;

                    // Parent-anchor edge: debris of a retired recording inherits
                    // the retirement.
                    if (!string.IsNullOrEmpty(rec.ParentAnchorRecordingId)
                        && result.Contains(rec.ParentAnchorRecordingId))
                    {
                        result.Add(rec.RecordingId);
                        cascadeAdded++;
                        parentAnchorAdded++;
                        continue;
                    }

                    // Chain-continuation edge: a higher-index continuation of a
                    // rolled-back re-fly fork head, sharing the fork's RP.
                    if (!string.IsNullOrEmpty(rec.ChainId)
                        && !string.IsNullOrEmpty(rec.ProvisionalForRpId)
                        && seedForkChains.TryGetValue(
                            rec.ChainId + "|" + rec.ProvisionalForRpId, out int seedIndex)
                        && rec.ChainIndex > seedIndex)
                    {
                        result.Add(rec.RecordingId);
                        cascadeAdded++;
                        chainContinuationAdded++;
                    }
                }
            }
            while (cascadeAdded > 0);

            int totalAdded = result.Count - seedCount;
            if (totalAdded > 0)
            {
                // Log fires only on cache miss for live-store callers
                // (above) or on every call for ad-hoc/test callers; both
                // paths naturally rate-limit because the work itself is
                // gated on the same condition. Stable per-frame repeats
                // never reach this site.
                ParsekLog.Verbose("ERS",
                    $"Rewind-retirement cascade: seed={seedCount.ToString(CultureInfo.InvariantCulture)} " +
                    $"parentAnchorAdded={parentAnchorAdded.ToString(CultureInfo.InvariantCulture)} " +
                    $"chainContinuationAdded={chainContinuationAdded.ToString(CultureInfo.InvariantCulture)} " +
                    $"finalRetired={result.Count.ToString(CultureInfo.InvariantCulture)} " +
                    $"recordingsScanned={recordings.Count.ToString(CultureInfo.InvariantCulture)} " +
                    "(parent-anchored descendants and rolled-back-fork chain continuations hidden via cascade)");
            }
            return result;
        }

        /// <summary>
        /// Every recording id that no longer plays on the timeline, with why: superseded by a relation,
        /// or rewind-retired (the cascade, which wins when both hold). Called with the live store and
        /// scenario lists it answers from a cache, so a caller must not change the result; any other
        /// lists are computed afresh.
        /// </summary>
        internal static Dictionary<string, TimelineInactiveReason> ComputeTimelineInactiveRecordingIds(
            IReadOnlyList<Recording> recordings,
            IReadOnlyList<RecordingSupersedeRelation> supersedes,
            IReadOnlyList<RecordingRewindRetirement> retirements)
        {
            var scenario = ParsekScenario.Instance;
            bool isLiveStoreCall = !object.ReferenceEquals(null, scenario)
                && ReferenceEquals(recordings, RecordingStore.CommittedRecordings)
                && ReferenceEquals(supersedes, scenario.RecordingSupersedes)
                && ReferenceEquals(retirements, scenario.RecordingRewindRetirements);
            if (!isLiveStoreCall)
                return ComputeTimelineInactiveRecordingIdsUncached(recordings, supersedes, retirements);

            // Versions are read before the compute, as in ComputeRewindRetiredRecordingIds.
            int storeVersion = RecordingStore.StateVersion;
            int supersedeVersion = scenario.SupersedeStateVersion;
            int recordingCount = recordings?.Count ?? 0;
            int supersedeCount = supersedes?.Count ?? 0;
            int retirementCount = retirements?.Count ?? 0;
            lock (syncRoot)
            {
                if (inactiveCache != null
                    && inactiveCacheStoreVersion == storeVersion
                    && inactiveCacheSupersedeVersion == supersedeVersion
                    && ReferenceEquals(inactiveCacheSupersedes, supersedes)
                    && ReferenceEquals(inactiveCacheRetirements, retirements)
                    && inactiveCacheRecordingCount == recordingCount
                    && inactiveCacheSupersedeCount == supersedeCount
                    && inactiveCacheRetirementCount == retirementCount)
                {
                    return inactiveCache;
                }
            }

            var result = ComputeTimelineInactiveRecordingIdsUncached(recordings, supersedes, retirements);
            lock (syncRoot)
            {
                inactiveCache = result;
                inactiveCacheStoreVersion = storeVersion;
                inactiveCacheSupersedeVersion = supersedeVersion;
                inactiveCacheSupersedes = supersedes;
                inactiveCacheRetirements = retirements;
                inactiveCacheRecordingCount = recordingCount;
                inactiveCacheSupersedeCount = supersedeCount;
                inactiveCacheRetirementCount = retirementCount;
            }
            return result;
        }

        private static Dictionary<string, TimelineInactiveReason> ComputeTimelineInactiveRecordingIdsUncached(
            IReadOnlyList<Recording> recordings,
            IReadOnlyList<RecordingSupersedeRelation> supersedes,
            IReadOnlyList<RecordingRewindRetirement> retirements)
        {
            var result = new Dictionary<string, TimelineInactiveReason>(StringComparer.Ordinal);
            var superseded = ComputeSupersededRecordingIdsByRelation(recordings, supersedes);
            foreach (string id in superseded)
                result[id] = TimelineInactiveReason.SupersededByRelation;

            var retired = ComputeRewindRetiredRecordingIds(recordings, retirements);
            foreach (string id in retired)
                result[id] = TimelineInactiveReason.RewindRetired;

            return result;
        }

        /// <summary>
        /// <see cref="ComputeTimelineInactiveRecordingIds"/> over the loaded scenario's
        /// supersede and rewind-retirement rows (none when no scenario is loaded).
        /// </summary>
        internal static Dictionary<string, TimelineInactiveReason> ComputeLiveTimelineInactiveRecordingIds(
            IReadOnlyList<Recording> recordings)
        {
            var scenario = ParsekScenario.Instance;
            bool hasScenario = !object.ReferenceEquals(null, scenario);
            return ComputeTimelineInactiveRecordingIds(
                recordings,
                hasScenario ? scenario.RecordingSupersedes : null,
                hasScenario ? scenario.RecordingRewindRetirements : null);
        }

        /// <summary>
        /// <see cref="ComputeLiveTimelineInactiveRecordingIds"/> for a reader of one tree that asks
        /// about once a second. A committed tree (or a joined view of several) is answered from the
        /// whole committed list, whose answer is kept until a row or a recording changes; a tree with
        /// a recording that is not committed is computed afresh.
        /// </summary>
        internal static Dictionary<string, TimelineInactiveReason> ComputeLiveTimelineInactiveRecordingIdsFor(
            RecordingTree tree)
        {
            foreach (KeyValuePair<string, Recording> kv in tree.Recordings)
            {
                if (RecordingStore.FindCommittedTreeOf(kv.Value)?.Recordings?.ContainsKey(kv.Key) != true)
                    return ComputeLiveTimelineInactiveRecordingIds(new List<Recording>(tree.Recordings.Values));
            }
            return ComputeLiveTimelineInactiveRecordingIds(RecordingStore.CommittedRecordings);
        }

        /// <summary>Whether the recording still counts: neither replaced by a Re-Fly nor retired by a rewind
        /// (<see cref="ComputeLiveTimelineInactiveRecordingIds"/>).</summary>
        internal static bool IsOnLiveTimeline(IReadOnlyList<Recording> recordings, string recordingId)
            => !ComputeLiveTimelineInactiveRecordingIds(recordings).ContainsKey(recordingId);

        /// <summary>
        /// Cascade overload: true when <paramref name="rec"/> is directly
        /// retired OR is a parent-anchored descendant of a retired recording.
        /// Use at every visibility site that has access to the recordings
        /// list; orphan debris of a retired re-fly fork would otherwise
        /// render alongside the restored recording's own debris.
        /// </summary>
        internal static bool IsRewindRetired(
            Recording rec,
            IReadOnlyList<Recording> recordings,
            IReadOnlyList<RecordingRewindRetirement> retirements)
        {
            if (rec == null || string.IsNullOrEmpty(rec.RecordingId))
                return false;
            if (retirements == null || retirements.Count == 0)
                return false;
            var retired = ComputeRewindRetiredRecordingIds(recordings, retirements);
            return retired.Contains(rec.RecordingId);
        }

        /// <summary>
        /// True iff <paramref name="rec"/> is an OPEN Unfinished Flight:
        /// committed visible, mapped to a RewindPoint child slot, with a
        /// qualifying terminal shape per <see cref="UnfinishedFlightClassifier"/>,
        /// AND the slot's effective tip MergeState is CommittedProvisional
        /// (open). A sealed / concluded tip (Immutable) is closed and returns
        /// false.
        /// </summary>
        public static bool IsUnfinishedFlight(Recording rec)
        {
            return IsUnfinishedFlight(rec, null);
        }

        /// <summary><see cref="IsUnfinishedFlight(Recording)"/> inside a pass over many
        /// recordings that shares one <paramref name="claims"/>.</summary>
        internal static bool IsUnfinishedFlight(Recording rec, RewindSlotClaims claims)
        {
            RewindPoint rp;
            int slotListIndex;
            return TryResolveUnfinishedFlight(rec, out rp, out slotListIndex, claims);
        }

        /// <summary>
        /// True iff <paramref name="rec"/> is an open Unfinished Flight that is also listed as
        /// one (owner ruling 2026-12-29, rewind design 1.9): it crashed, is falling, or its
        /// landing is only predicted (<see cref="UnfinishedFlightClassifier.NeedsAttention"/>).
        /// Read by what names or protects the list: the group's members, both Archive refusals,
        /// the Rewind button's suppression and the Timeline's wording. What may be flown or
        /// sealed, and what keeps a rewind point, reads
        /// <see cref="IsUnfinishedFlight(Recording)"/>.
        /// </summary>
        internal static bool IsListedUnfinishedFlight(Recording rec, RewindSlotClaims claims = null)
        {
            return TryResolveUnfinishedFlight(rec, out _, out _, out bool listed, claims) && listed;
        }

        /// <summary><see cref="TryResolveUnfinishedFlight(Recording, out RewindPoint, out int,
        /// RewindSlotClaims)"/> that also says whether the open flight is listed
        /// (<see cref="IsListedUnfinishedFlight"/>), for a caller that needs both.</summary>
        internal static bool TryResolveUnfinishedFlight(
            Recording rec, out RewindPoint rp, out int slotListIndex, out bool listed,
            RewindSlotClaims claims = null)
        {
            listed = false;
            if (!TryResolveUnfinishedFlight(rec, out rp, out slotListIndex, claims))
                return false;
            listed = claims != null ? claims.IsListed(rec) : NeedsAttention(rec, rp, slotListIndex);
            return true;
        }

        private static bool NeedsAttention(Recording rec, RewindPoint rp, int slotListIndex)
        {
            ChildSlot slot = rp?.ChildSlots != null
                && slotListIndex >= 0 && slotListIndex < rp.ChildSlots.Count
                ? rp.ChildSlots[slotListIndex]
                : null;
            return UnfinishedFlightClassifier.NeedsAttention(rec, slot, rp);
        }

        /// <summary>
        /// Consumer-facing wrapper used by every site that asks "is this
        /// recording the row that carries an open unfinished flight's Fly and
        /// Seal?" (whether it is also listed as one is
        /// <see cref="IsListedUnfinishedFlight"/>).
        /// <para>
        /// Slot-anchor dedupe: every recording that resolves to the same
        /// (RewindPoint, slot) tuple via the chain-and-supersede walker in
        /// <see cref="ResolveRewindPointSlotIndexForRecording"/> passes the
        /// raw classifier — that lookup is load-bearing for
        /// <see cref="RewindPointReaper.IsReapEligible"/>, which feeds the
        /// classifier one slot's chain-tip recording at a time and must
        /// keep getting <c>true</c> so the rewind point stays alive
        /// (pinned by
        /// <c>RewindPointReaperTests.Reap_ImmutableDestroyedChainTipSlot_KeepsRpAlive</c>).
        /// The consumer-facing predicate has the opposite need: emit one
        /// row per logical flight, not one row per chain or supersede peer.
        /// We pick a single anchor recording per slot — the slot's
        /// <c>OriginChildRecordingId</c> when that recording is itself
        /// ERS-visible, otherwise the chain-and-supersede-walked
        /// <see cref="EffectiveTipRecordingId"/> from the origin. Every
        /// other peer that maps to the same slot suppresses. This covers
        /// both classical optimizer-split chain shapes (HEAD + TIP in the
        /// same ChainId, slot.Origin == HEAD wins) and re-fly supersede
        /// shapes where the supersede target has no ChainId (slot.Origin
        /// still wins; the supersede target suppresses). Asymmetric chain
        /// shapes where only the chain TIP carries BP linkage and the HEAD
        /// fails Raw (pinned by
        /// <c>ChainContinuationWhoseHeadFailsRaw_StillSurfacesAsUnfinishedFlight</c>)
        /// are unaffected: HEAD fails Raw and never enters this dedupe;
        /// whichever recording the rewind point lists as <c>slot.Origin</c>
        /// (the BP-linked TIP in the fixture) becomes the anchor directly
        /// because it's ERS-visible.
        /// </para>
        /// <para>
        /// Malformed-slot safety: if the slot's origin id points at a
        /// recording that no longer exists in <see cref="RecordingStore"/>
        /// (or whose effective tip walker collapses to a hidden /
        /// NotCommitted target), the anchor cannot be resolved to a
        /// visible recording and we admit <paramref name="rec"/> rather
        /// than silently suppress every peer. Better to surface a
        /// (possibly duplicate) row than to make the slot disappear
        /// entirely from the UI.
        /// </para>
        /// <para>
        /// A pass over many recordings passes one <paramref name="claims"/>: the slot walks then
        /// run once per slot instead of once per recording and slot (todo
        /// RECORDINGS-WINDOW-SLOW-REFLY). The answer itself is not kept between passes: it reads
        /// merge states, terminal states, slots and the ledger, which no one version covers.
        /// </para>
        /// </summary>
        internal static bool TryResolveUnfinishedFlight(
            Recording rec,
            out RewindPoint rp,
            out int slotListIndex,
            RewindSlotClaims claims = null)
        {
            return claims != null
                ? claims.Resolve(rec, out rp, out slotListIndex)
                : ResolveUnfinishedFlight(rec, null, out rp, out slotListIndex);
        }

        private static bool ResolveUnfinishedFlight(
            Recording rec,
            RewindSlotClaims claims,
            out RewindPoint rp,
            out int slotListIndex)
        {
            if (!TryResolveUnfinishedFlightRaw(rec, claims, out rp, out slotListIndex))
                return false;

            string origin, anchorId;
            SlotRowAnchor anchor = ClassifySlotRowAnchor(rec, rp, slotListIndex, out origin, out anchorId);
            if (anchor == SlotRowAnchor.IsAnchor)
                return true;

            if (anchor == SlotRowAnchor.AnchorUnresolved)
            {
                LogUnfinishedFlightVerdict(rec.RecordingId ?? "<no-id>", "slotAnchorUnresolved",
                    $"IsUnfinishedFlight=true rec={rec.RecordingId ?? "<no-id>"} " +
                    $"reason=slotAnchorUnresolved rp={rp?.RewindPointId ?? "<no-rp>"} " +
                    $"slot={slotListIndex} slotOrigin={origin ?? "<no-origin>"} " +
                    $"anchorRec={anchorId} (admitted; anchor not ERS-visible)");
                return true;
            }

            LogUnfinishedFlightVerdict(rec.RecordingId ?? "<no-id>", "slotPeerAnchored",
                $"IsUnfinishedFlight=false rec={rec.RecordingId ?? "<no-id>"} " +
                $"reason=slotPeerAnchored rp={rp?.RewindPointId ?? "<no-rp>"} " +
                $"slot={slotListIndex} slotOrigin={origin} anchorRec={anchorId}");
            rp = null;
            slotListIndex = -1;
            return false;
        }

        /// <summary>What <see cref="ClassifySlotRowAnchor"/> found about a recording.</summary>
        internal enum SlotRowAnchor
        {
            /// <summary>The recording's row carries the slot's Fly and Seal.</summary>
            IsAnchor,
            /// <summary>No visible recording can carry them, so every peer is admitted.</summary>
            AnchorUnresolved,
            /// <summary>Another visible recording's row carries them.</summary>
            PeerAnchored
        }

        /// <summary>
        /// One row per (rewind point, slot) carries the slot's Fly and Seal, however many
        /// ERS-visible recordings map to it: the slot's origin recording when it is itself
        /// ERS-visible (the launch / origin row), else the chain-and-supersede-walked tip from
        /// it. When that anchor is not a visible recording (a malformed slot: the origin id
        /// matches no recording, or the tip is hidden / NotCommitted), suppressing every peer
        /// would hide the slot from the UI, so the caller admits the recording.
        /// </summary>
        internal static SlotRowAnchor ClassifySlotRowAnchor(
            Recording rec, RewindPoint rp, int slotListIndex,
            out string originId, out string anchorId)
        {
            var slot = rp != null && rp.ChildSlots != null
                && slotListIndex >= 0 && slotListIndex < rp.ChildSlots.Count
                ? rp.ChildSlots[slotListIndex]
                : null;
            originId = slot?.OriginChildRecordingId;
            anchorId = null;
            if (string.IsNullOrEmpty(originId))
                return SlotRowAnchor.IsAnchor; // origin-less slot: nothing to dedupe against

            var supersedes = ParsekScenario.Instance?.RecordingSupersedes
                ?? (IReadOnlyList<RecordingSupersedeRelation>)Array.Empty<RecordingSupersedeRelation>();
            anchorId = IsRecordingIdErsVisible(originId, supersedes)
                ? originId
                : EffectiveTipRecordingId(originId, supersedes);

            if (string.IsNullOrEmpty(anchorId)
                || string.Equals(rec?.RecordingId, anchorId, StringComparison.Ordinal))
                return SlotRowAnchor.IsAnchor;

            return IsRecordingIdErsVisible(anchorId, supersedes)
                ? SlotRowAnchor.PeerAnchored
                : SlotRowAnchor.AnchorUnresolved;
        }

        /// <summary>
        /// One line when a recording's verdict changes: a window that lists the unfinished
        /// flights asks about every recording once per draw, and a time-limited line would
        /// repeat every unchanged verdict for as long as it stays open.
        /// <paramref name="recId"/> alone is the identity; the classifier's own lines
        /// (<see cref="UnfinishedFlightClassifier"/>) use prefixed ones, so two lines about one
        /// recording in one pass never overwrite each other's state.
        /// </summary>
        private static void LogUnfinishedFlightVerdict(string recId, string reason, string message)
        {
            ParsekLog.VerboseOnChange("UnfinishedFlights", recId, reason, message);
        }

        private static bool IsRecordingIdErsVisible(
            string recordingId,
            IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            if (string.IsNullOrEmpty(recordingId)) return false;
            var source = RecordingStore.CommittedRecordings;
            if (source == null) return false;
            for (int i = 0; i < source.Count; i++)
            {
                var candidate = source[i];
                if (candidate == null) continue;
                if (!string.Equals(candidate.RecordingId, recordingId, StringComparison.Ordinal))
                    continue;
                return IsVisible(candidate, supersedes);
            }
            return false;
        }

        private static bool TryResolveUnfinishedFlightRaw(
            Recording rec,
            RewindSlotClaims claims,
            out RewindPoint rp,
            out int slotListIndex)
        {
            rp = null;
            slotListIndex = -1;
            if (rec == null) return false;

            string recId = rec.RecordingId ?? "<no-id>";

            var scenario = ParsekScenario.Instance;
            // Use object.ReferenceEquals to bypass Unity.Object's overloaded
            // == null, which returns true for MonoBehaviour instances whose
            // native side hasn't been created (unit-test fixtures that new up
            // a ParsekScenario without going through Unity's AddComponent).
            if (object.ReferenceEquals(null, scenario) || scenario.RewindPoints == null)
            {
                LogUnfinishedFlightVerdict(recId, "noScenario",
                    $"IsUnfinishedFlight=false rec={recId} reason=noScenario");
                return false;
            }

            string resolveReason;
            if (!UnfinishedFlightClassifier.TryResolveRewindPointForRecording(
                    rec, out rp, out slotListIndex, out resolveReason, claims))
            {
                // Nearly every recording of a career ends here on every draw: the text is built
                // only when it prints, and the first draw does not write one line for each.
                if (claims == null || !claims.FoldsFirstLine(recId, resolveReason))
                    ParsekLog.VerboseOnChange("UnfinishedFlights", recId, resolveReason,
                        $"IsUnfinishedFlight=false rec={recId} reason={resolveReason} " +
                        $"parentBp={rec.ParentBranchPointId ?? "<none>"} childBp={rec.ChildBranchPointId ?? "<none>"} " +
                        $"rpCount={scenario.RewindPoints.Count}");
                return false;
            }

            var slot = rp.ChildSlots[slotListIndex];
            string qualifyReason;
            bool qualifies = UnfinishedFlightClassifier.TryQualify(
                rec, slot, rp, out qualifyReason);
            Recording openReFlight;
            if (!qualifies && UnfinishedFlightClassifier.HoldsOpenReFlight(rec, slot, rp, out openReFlight))
            {
                qualifies = true;
                LogUnfinishedFlightVerdict(recId, "openReFlight",
                    $"IsUnfinishedFlight=true rec={recId} reason=openReFlight " +
                    $"replaced={qualifyReason} reFlight={openReFlight.RecordingId} " +
                    $"terminal={(openReFlight.TerminalStateValue.HasValue ? openReFlight.TerminalStateValue.Value.ToString() : "<none>")} " +
                    $"rp={rp.RewindPointId ?? "<no-rp>"} slot={slotListIndex}");
            }
            if (!qualifies)
            {
                rp = null;
                slotListIndex = -1;
                return false;
            }

            // Open/closed filter: a slot is an OPEN unfinished flight only when
            // its effective chain+supersede tip is CommittedProvisional. A
            // sealed / concluded tip (Immutable) is closed and must not surface
            // as a UF row, even though its terminal shape still qualifies. This
            // filter runs BEFORE the anchor-dedupe admit-on-unresolved fallback
            // in TryResolveUnfinishedFlight so an Immutable peer cannot slip
            // through the malformed-slot path (collapse-seal-into-mergestate
            // plan §7.7).
            if (!UnfinishedFlightClassifier.IsSlotEffectiveTipOpen(slot, rec))
            {
                LogUnfinishedFlightVerdict(recId, "sealedTipClosed",
                    $"IsUnfinishedFlight=false rec={recId} reason=sealedTipClosed " +
                    $"rp={rp.RewindPointId ?? "<no-rp>"} slot={slotListIndex}");
                rp = null;
                slotListIndex = -1;
                return false;
            }

            return true;
        }

        /// <summary>
        /// True iff <paramref name="rec"/> is part of a chain whose head
        /// (the segment carrying the <c>ParentBranchPointId</c> link to a
        /// RewindPoint) qualifies as an Unfinished Flight. Used by the
        /// recordings-table row rendering to suppress the legacy
        /// rewind-to-launch <c>R</c> button on chain continuations: a booster
        /// that re-flies via its chain-head Rewind-to-Staging button should
        /// NOT also offer a chain-continuation row another R that silently
        /// rewinds the entire mission to the pad. The chain head itself also
        /// trips this check, which is fine — its new Rewind-to-Staging button
        /// already takes over, so the legacy branch would never run.
        /// </summary>
        public static bool IsChainMemberOfUnfinishedFlight(Recording rec)
            => IsChainMemberOfUnfinishedFlight(rec, null);

        /// <summary><see cref="IsChainMemberOfUnfinishedFlight(Recording)"/> inside a pass over
        /// many recordings that shares one <paramref name="claims"/>: the career is then walked
        /// once a pass, not once a recording.</summary>
        internal static bool IsChainMemberOfUnfinishedFlight(Recording rec, RewindSlotClaims claims)
        {
            if (rec == null || string.IsNullOrEmpty(rec.ChainId)) return false;
            return (claims ?? new RewindSlotClaims()).IsUnfinishedChain(rec.ChainId, rec.ChainBranch);
        }

        /// <summary>
        /// Resolves the recording whose <c>TerminalStateValue</c> actually
        /// represents the ending of <paramref name="rec"/>'s vessel. For a
        /// chained recording, merge-time <c>Optimizer.SplitAtSection</c>
        /// splits a single live recording at environment boundaries (atmo→exo,
        /// etc.) into two or more chained segments: the HEAD keeps the
        /// parent-branch-point link back to the Rewind Point, and the TIP
        /// carries the terminal state. Callers asking "did this vessel end
        /// crashed?" must consult the tip, not the head. Non-chained
        /// recordings return themselves.
        ///
        /// <para>
        /// The tip is chosen as the recording with the same
        /// <c>ChainId</c> / <c>ChainBranch</c> and the largest
        /// <c>ChainIndex</c> found in the same committed tree. Chain members
        /// live in the same <see cref="RecordingTree"/> so the scan is
        /// bounded by the tree's recording dictionary.
        /// </para>
        /// </summary>
        internal static Recording ResolveChainTerminalRecording(Recording rec)
            => ResolveChainTerminalRecording(rec, null);

        /// <summary>
        /// Resolves the chain terminal using an optional tree context. Merge
        /// dialogs run before the pending tree is committed, so callers there
        /// must not depend on <see cref="RecordingStore.CommittedTrees"/>.
        /// </summary>
        internal static Recording ResolveChainTerminalRecording(
            Recording rec,
            RecordingTree treeContext)
        {
            if (rec == null) return null;
            if (string.IsNullOrEmpty(rec.ChainId)) return rec;

            RecordingTree owningTree = ResolveOwningTree(rec, treeContext);

            if (owningTree?.Recordings == null) return rec;

            Recording tip = rec;
            int maxIdx = rec.ChainIndex;
            foreach (var candidate in owningTree.Recordings.Values)
            {
                if (candidate == null || ReferenceEquals(candidate, rec)) continue;
                if (!string.Equals(candidate.ChainId, rec.ChainId, StringComparison.Ordinal)) continue;
                if (candidate.ChainBranch != rec.ChainBranch) continue;
                if (candidate.ChainIndex <= maxIdx) continue;
                tip = candidate;
                maxIdx = candidate.ChainIndex;
            }
            return tip;
        }

        /// <summary>
        /// Resolves the <see cref="RecordingTree"/> that owns
        /// <paramref name="rec"/>. Prefers <paramref name="treeContext"/> when
        /// it plausibly owns the recording (same <c>TreeId</c>, or it actually
        /// contains the recording) — merge dialogs run before the pending tree
        /// is committed, so those callers must not depend on
        /// <see cref="RecordingStore.CommittedTrees"/>. Falls back to a scan of
        /// the committed trees. Returns null when no owner is found.
        /// </summary>
        internal static RecordingTree ResolveOwningTree(
            Recording rec,
            RecordingTree treeContext)
        {
            if (rec == null) return null;

            if (treeContext != null && treeContext.Recordings != null)
            {
                bool sameTreeId = !string.IsNullOrEmpty(rec.TreeId)
                    && string.Equals(treeContext.Id, rec.TreeId, StringComparison.Ordinal);
                bool containsRecording = !string.IsNullOrEmpty(rec.RecordingId)
                    && treeContext.Recordings.ContainsKey(rec.RecordingId);
                if (sameTreeId || containsRecording)
                    return treeContext;
            }

            var trees = RecordingStore.CommittedTrees;
            if (trees == null) return null;

            for (int i = 0; i < trees.Count; i++)
            {
                var tree = trees[i];
                if (tree == null) continue;
                if (!string.IsNullOrEmpty(rec.TreeId)
                    && !string.Equals(tree.Id, rec.TreeId, StringComparison.Ordinal))
                    continue;
                if (tree.Recordings != null
                    && !string.IsNullOrEmpty(rec.RecordingId)
                    && tree.Recordings.ContainsKey(rec.RecordingId))
                {
                    return tree;
                }
            }

            return null;
        }

        /// <summary>
        /// Hard bound on the slot-vessel walk in
        /// <see cref="ResolveTerminalRecordingAcrossSwitchContinuations(Recording, RecordingTree)"/>
        /// and <see cref="WalkSlotVessel"/>. The visited set already makes the walk
        /// cycle-safe; this is the belt-and-braces stop for a pathological (acyclic but
        /// enormous) chain of continuations.
        /// </summary>
        internal const int MaxSwitchContinuationHops = 64;

        /// <summary>
        /// Resolves the recording whose <c>TerminalStateValue</c> represents how
        /// this vessel's engagement actually ENDED. Thin wrapper over
        /// <see cref="WalkSlotVessel"/> that follows the vessel through its own EVA
        /// and same-vessel Board branch points (owner ruling 2026-09-27). See
        /// <see cref="WalkSlotVessel"/> for the hop rules.
        /// </summary>
        internal static Recording ResolveTerminalRecordingAcrossSwitchContinuations(
            Recording rec,
            RecordingTree treeContext)
            => ResolveTerminalRecordingAcrossSwitchContinuations(
                rec, treeContext, followOwnEvaBoard: true);

        /// <summary>
        /// Overload with an explicit <paramref name="followOwnEvaBoard"/> switch.
        /// <c>false</c> restores the switch-continuation-only walk; the only caller
        /// that passes it is the map-presence chain-tip segment borrow in
        /// <c>GhostMapPresence</c>, which is a rendering read, not a slot question.
        /// </summary>
        internal static Recording ResolveTerminalRecordingAcrossSwitchContinuations(
            Recording rec,
            RecordingTree treeContext,
            bool followOwnEvaBoard)
        {
            SlotVesselWalk walk = WalkSlotVessel(
                rec, treeContext, followOwnEvaBoard, collectDetail: false);
            return walk?.Tip;
        }

        /// <summary>
        /// The walk a Rewind Point slot takes from its vessel's recording to the
        /// recording that carries that vessel's real ending.
        ///
        /// <para>
        /// Hops, in order of discovery along <c>ChildBranchPointId</c> (each hop
        /// lands on the chain tip of the child, exactly like the plain chain walk):
        /// </para>
        /// <list type="bullet">
        ///   <item><description><see cref="BranchPointType.VesselSwitchContinuation"/>:
        ///   an observation boundary on the SAME vessel (a stock Fly / Switch-To); the
        ///   sole child continues it.</description></item>
        ///   <item><description><see cref="BranchPointType.EVA"/> from this vessel
        ///   (owner ruling 2026-09-27): a crew member stepped out. The child with the
        ///   SAME <c>VesselPersistentId</c> and no <c>EvaCrewName</c> continues the
        ///   vessel; the kerbal children are recorded as the vessel's OWN EVA crew
        ///   (their chain and switch-continuation segments too) so a later Board can
        ///   be recognised.</description></item>
        ///   <item><description><see cref="BranchPointType.Board"/> that re-merges the
        ///   SAME vessel: the merged child carries this vessel's pid, and every other
        ///   parent is one of this vessel's own EVA crew recordings. A Board by a
        ///   kerbal from ANY other vessel is a merge with a foreign vessel and stops
        ///   the walk (<c>boardForeignParent</c>).</description></item>
        /// </list>
        /// <para>
        /// Every other branch-point type (Undock / Dock / JointBreak / Breakup / a
        /// foreign Board) stops the walk; the <c>downstreamBp</c> reject in
        /// <see cref="UnfinishedFlightClassifier.TryQualify"/> then decides whether that
        /// stop blocks (a debris-only staging and a post-switch Launch do not,
        /// <see cref="UnfinishedFlightClassifier.IsNonBlockingDownstreamBranch"/>). With <paramref name="followOwnEvaBoard"/> false only
        /// switch continuations are followed (the pre-ruling walk).
        /// </para>
        /// <para>
        /// With <paramref name="collectDetail"/> true the result also carries the
        /// visited vessel segments, the vessel's own EVA branch points, the kerbal
        /// recordings hanging off them, the ground parts those kerbals placed, and
        /// the first own-EVA kerbal whose history joins a FOREIGN vessel (a Board or
        /// Dock the vessel walk did not pass through) - owner ruling 2026-09-27 rule
        /// 2, which makes the slot non-re-flyable.
        /// </para>
        /// <para>
        /// A dangling or ambiguous hop (no resolvable child, or more than one claimant)
        /// stops the walk and returns the last resolved tip, so callers see the
        /// un-walked shape and take their existing path. Cycle-safe via a visited set
        /// plus <see cref="MaxSwitchContinuationHops"/>.
        /// </para>
        /// <para>
        /// <paramref name="treeContext"/> plumbing matters exactly as it does for
        /// <see cref="ResolveChainTerminalRecording"/>: merge dialogs and the CommitTree
        /// promotion pass run pre-commit, so the pending tree must be passed in rather
        /// than looked up in <see cref="RecordingStore.CommittedTrees"/>.
        /// </para>
        /// <para>
        /// DELIBERATELY SUPERSEDE-BLIND. This walker follows tree topology only, so a
        /// hop can land on a recording a later re-fly has superseded. That is the same
        /// one-level staleness the chain hop inside
        /// <see cref="ResolveChainTerminalRecording"/> has, and it is safe for the same
        /// reason: visibility / ERS filtering happens ABOVE this call (see
        /// <see cref="IsVisible"/>, <see cref="ComputeERS"/> and the slot-anchor dedupe in
        /// <c>TryResolveUnfinishedFlight</c>), and the composite chain+supersede walk
        /// slots need lives in
        /// <see cref="EffectiveTipRecordingId(string, IReadOnlyList{RecordingSupersedeRelation})"/>.
        /// Do not fold supersede hops in here without re-reading why the two walkers are
        /// separate.
        /// </para>
        /// </summary>
        internal static SlotVesselWalk WalkSlotVessel(
            Recording rec,
            RecordingTree treeContext,
            bool followOwnEvaBoard,
            bool collectDetail)
        {
            if (rec == null) return null;

            Recording current = ResolveChainTerminalRecording(rec, treeContext);
            if (current == null) return null;

            var walk = new SlotVesselWalk { Start = rec, Tip = current };
            RecordingTree tree = ResolveOwningTree(rec, treeContext);
            if (collectDetail)
            {
                AddVesselSegmentWithChain(walk, rec, tree);
                AddVesselSegmentWithChain(walk, current, tree);
            }
            if (tree?.Recordings == null || tree.BranchPoints == null)
                return walk;

            // A walk that starts MID-stretch (the vessel continuation after an EVA, a
            // slot member in its own right) never crossed the EVA that put the crew
            // out, so a later same-vessel Board would read its kerbal as foreign.
            // Register the crew of every own EVA behind the start first, so the walk
            // reaches the same tip from any member of the stretch.
            if (followOwnEvaBoard)
                PreRegisterOwnEvaCrewBehind(rec, tree, walk);

            var visited = new HashSet<string>(StringComparer.Ordinal);
            if (!string.IsNullOrEmpty(current.RecordingId))
                visited.Add(current.RecordingId);

            // Every stop and every hop is logged (rate-limited on the from|to pair,
            // because EffectiveTipRecordingId reaches this walker from per-slot /
            // per-frame readers). The hop line is the grep-stable witness that a
            // slot's tip was resolved THROUGH a continuation rather than at the
            // origin; kind= names which rule took it.
            int hopCount = 0;
            for (int hops = 0; hops < MaxSwitchContinuationHops; hops++)
            {
                string childBpId = current.ChildBranchPointId;
                if (string.IsNullOrEmpty(childBpId)) break;

                BranchPoint bp = FindBranchPointByIdInTree(tree, childBpId);
                Recording child = null;
                string kind = null;
                string stopReason = null;
                if (bp == null)
                {
                    stopReason = "notSwitchBranchPoint";
                }
                else if (bp.Type == BranchPointType.VesselSwitchContinuation)
                {
                    child = FindSoleChildOfBranchPoint(tree, bp.Id);
                    kind = "switch";
                    if (child == null) stopReason = "danglingOrAmbiguousChild";
                }
                else if (followOwnEvaBoard && bp.Type == BranchPointType.EVA)
                {
                    child = FindOwnEvaVesselContinuation(tree, bp, current);
                    kind = "eva";
                    if (child == null) stopReason = "evaNoVesselContinuation";
                }
                else if (followOwnEvaBoard && bp.Type == BranchPointType.Board)
                {
                    child = FindSoleChildOfBranchPoint(tree, bp.Id);
                    kind = "board";
                    if (child == null)
                        stopReason = "danglingOrAmbiguousChild";
                    else
                        stopReason = ClassifySameVesselBoard(bp, current, child, walk);
                    if (stopReason != null) child = null;
                }
                else
                {
                    stopReason = "notSwitchBranchPoint";
                }

                if (child == null)
                {
                    walk.StopReason = stopReason;
                    walk.StopBranchPointId = childBpId;
                    LogSwitchWalkStop(current.RecordingId, childBpId, stopReason);
                    break;
                }

                Recording childTip = ResolveChainTerminalRecording(child, tree);
                if (childTip == null || string.IsNullOrEmpty(childTip.RecordingId))
                {
                    walk.StopReason = "childChainTipUnresolved";
                    walk.StopBranchPointId = childBpId;
                    LogSwitchWalkStop(current.RecordingId, childBpId, "childChainTipUnresolved");
                    break;
                }
                if (!visited.Add(childTip.RecordingId))
                {
                    walk.StopReason = "cycle";
                    walk.StopBranchPointId = childBpId;
                    ParsekLog.Warn("Supersede",
                        "SwitchContinuationWalk: cycle detected at switch-hop from " +
                        $"{current.RecordingId ?? "<no-id>"} to {childTip.RecordingId} " +
                        $"bp={childBpId}; returning last-visited={current.RecordingId ?? "<no-id>"}");
                    break;
                }

                // The EVA hop registers the vessel's own crew BEFORE moving on, so a
                // Board further down the walk can tell its own kerbal from a foreign one.
                if (kind == "eva")
                {
                    walk.EvaHops++;
                    AddOwnEvaKerbals(tree, bp, current, walk, collectDetail);
                }
                else if (kind == "board")
                {
                    walk.BoardHops++;
                    walk.AddHoppedBoardBranchPointId(bp.Id);
                }
                else
                {
                    walk.SwitchHops++;
                }

                // This walker is reached from per-slot / per-frame readers, so a dropped
                // line must build neither string: every operand of the message has to stay
                // an interpolated string.
                if (ParsekLog.IsVerboseEnabled)
                {
                    ParsekLog.VerboseRateLimited("Supersede",
                        $"switchhop|{current.RecordingId}|{childTip.RecordingId}",
                        $"SwitchContinuationWalk: hop from=" +
                        $"{current.RecordingId ?? "<no-id>"} to={childTip.RecordingId} " +
                        $"bp={childBpId} hop={hops + 1} kind={kind}");
                }

                current = childTip;
                walk.Tip = current;
                if (collectDetail)
                    AddVesselSegmentWithChain(walk, current, tree);
                hopCount++;
            }

            if (hopCount >= MaxSwitchContinuationHops)
            {
                walk.StopReason = "hopCap";
                ParsekLog.Warn("Supersede",
                    $"SwitchContinuationWalk: hop cap {MaxSwitchContinuationHops} reached from " +
                    $"origin={rec.RecordingId ?? "<no-id>"}; returning last-visited=" +
                    $"{current.RecordingId ?? "<no-id>"}");
            }

            if (collectDetail)
                ResolveOwnEvaCrewForeignJoin(walk);

            return walk;
        }

        /// <summary>
        /// Walks backward from <paramref name="start"/> across own-vessel hops and
        /// registers, as the vessel's own EVA crew on <paramref name="walk"/>, the
        /// kerbal children of every EVA branch point the backward walk crosses. Cheap
        /// exit for the common start whose parent branch point is not an own-vessel hop.
        /// </summary>
        private static void PreRegisterOwnEvaCrewBehind(
            Recording start, RecordingTree tree, SlotVesselWalk walk)
        {
            if (start == null || tree == null || walk == null) return;
            Recording head = ResolveChainHeadRecording(start, tree);
            if (head == null || string.IsNullOrEmpty(head.ParentBranchPointId)) return;

            List<Recording> back = CollectOwnVesselStretchBackward(
                start, tree, null, double.NaN, stopBeforeSpanningRewind: false);
            Recording child = start;
            for (int i = 0; i < back.Count; i++)
            {
                Recording parent = back[i];
                Recording childHead = ResolveChainHeadRecording(child, tree);
                BranchPoint bp = childHead != null
                    ? FindBranchPointByIdInTree(tree, childHead.ParentBranchPointId)
                    : null;
                if (bp != null && bp.Type == BranchPointType.EVA)
                    AddOwnEvaKerbals(tree, bp, parent, walk, collectDetail: false);
                child = parent;
            }
        }

        private static void AddVesselSegmentWithChain(
            SlotVesselWalk walk, Recording segment, RecordingTree tree)
        {
            if (walk == null || segment == null) return;
            var members = CollectChainMembersInTree(segment, tree);
            for (int i = 0; i < members.Count; i++)
                walk.AddVesselRecordingId(members[i].RecordingId);
        }

        private static void LogSwitchWalkStop(string fromId, string childBpId, string reason)
        {
            // Same rule as the hop line above.
            if (!ParsekLog.IsVerboseEnabled) return;
            ParsekLog.VerboseRateLimited("Supersede",
                $"switchstop|{fromId}|{childBpId}|{reason}",
                $"SwitchContinuationWalk: stop from=" +
                $"{fromId ?? "<no-id>"} bp={childBpId ?? "<none>"} reason={reason}");
        }

        /// <summary>Returns the branch point with <paramref name="branchPointId"/> in
        /// <paramref name="tree"/>, of any type; null when unknown.</summary>
        internal static BranchPoint FindBranchPointByIdInTree(
            RecordingTree tree,
            string branchPointId)
        {
            var bps = tree?.BranchPoints;
            if (bps == null || string.IsNullOrEmpty(branchPointId)) return null;
            for (int i = 0; i < bps.Count; i++)
            {
                var bp = bps[i];
                if (bp != null && string.Equals(bp.Id, branchPointId, StringComparison.Ordinal))
                    return bp;
            }
            return null;
        }

        /// <summary>
        /// Returns the single recording in <paramref name="tree"/> whose
        /// <c>ParentBranchPointId</c> is <paramref name="branchPointId"/>. Returns
        /// null when there is none (dangling branch point) or more than one
        /// (ambiguous - the walk refuses to guess and stops).
        /// </summary>
        private static Recording FindSoleChildOfBranchPoint(
            RecordingTree tree,
            string branchPointId)
        {
            if (tree?.Recordings == null || string.IsNullOrEmpty(branchPointId))
                return null;

            Recording found = null;
            foreach (var candidate in tree.Recordings.Values)
            {
                if (candidate == null) continue;
                if (!string.Equals(candidate.ParentBranchPointId, branchPointId, StringComparison.Ordinal))
                    continue;
                if (found != null) return null;
                found = candidate;
            }
            return found;
        }

        /// <summary>
        /// The vessel continuation of an EVA split this vessel authored: the single
        /// child with the vessel's own <c>VesselPersistentId</c> and no
        /// <c>EvaCrewName</c>. Null when <paramref name="vessel"/> is itself a kerbal,
        /// has no pid, is not a parent of <paramref name="bp"/>, or the continuation is
        /// missing or ambiguous.
        /// </summary>
        internal static Recording FindOwnEvaVesselContinuation(
            RecordingTree tree, BranchPoint bp, Recording vessel)
        {
            if (tree?.Recordings == null || bp == null || vessel == null) return null;
            if (!string.IsNullOrEmpty(vessel.EvaCrewName)) return null;
            if (vessel.VesselPersistentId == 0u) return null;
            if (bp.ParentRecordingIds == null
                || !bp.ParentRecordingIds.Contains(vessel.RecordingId))
                return null;

            Recording found = null;
            foreach (var candidate in tree.Recordings.Values)
            {
                if (candidate == null) continue;
                if (!string.Equals(candidate.ParentBranchPointId, bp.Id, StringComparison.Ordinal))
                    continue;
                if (!string.IsNullOrEmpty(candidate.EvaCrewName)) continue;
                if (candidate.VesselPersistentId != vessel.VesselPersistentId) continue;
                if (found != null) return null;
                found = candidate;
            }
            return found;
        }

        /// <summary>
        /// Decides whether a Board branch point re-merges <paramref name="vessel"/>
        /// with its OWN EVA crew. Returns null when it does (the walk hops), or the
        /// stop reason: <c>boardNotSameVessel</c> (the merged child is not this
        /// vessel, or this vessel is not a parent) or <c>boardForeignParent</c> (some
        /// other parent is not one of this vessel's own EVA crew recordings - a merge
        /// with a foreign vessel).
        /// </summary>
        internal static string ClassifySameVesselBoard(
            BranchPoint bp, Recording vessel, Recording mergedChild, SlotVesselWalk walk)
        {
            if (bp == null || vessel == null || mergedChild == null)
                return "boardNotSameVessel";
            if (!string.IsNullOrEmpty(vessel.EvaCrewName)
                || vessel.VesselPersistentId == 0u
                || mergedChild.VesselPersistentId != vessel.VesselPersistentId
                || !string.IsNullOrEmpty(mergedChild.EvaCrewName))
                return "boardNotSameVessel";
            if (bp.ParentRecordingIds == null
                || !bp.ParentRecordingIds.Contains(vessel.RecordingId))
                return "boardNotSameVessel";

            for (int i = 0; i < bp.ParentRecordingIds.Count; i++)
            {
                string parentId = bp.ParentRecordingIds[i];
                if (string.IsNullOrEmpty(parentId)) continue;
                if (string.Equals(parentId, vessel.RecordingId, StringComparison.Ordinal))
                    continue;
                if (walk == null || !walk.IsOwnKerbalRecording(parentId))
                    return "boardForeignParent";
            }
            return null;
        }

        /// <summary>
        /// Registers the kerbal children of an EVA split <paramref name="vessel"/>
        /// authored as the vessel's own EVA crew: each kerbal's recording, its chain
        /// siblings, and every switch-continuation segment after it. With
        /// <paramref name="collectDetail"/> it also records how each kerbal's history
        /// ENDS (for the foreign-join rule) and the ground parts the kerbal placed
        /// (<see cref="BranchPointType.GroundPartPlaced"/> children, found by parent
        /// id like <c>SwitchSegmentAttempts.EnqueueParentedBranchChildren</c>).
        /// </summary>
        private static void AddOwnEvaKerbals(
            RecordingTree tree, BranchPoint evaBp, Recording vessel,
            SlotVesselWalk walk, bool collectDetail)
        {
            if (tree?.Recordings == null || evaBp == null || vessel == null) return;

            var queue = new Queue<Recording>();
            foreach (var candidate in tree.Recordings.Values)
            {
                if (candidate == null) continue;
                if (!string.Equals(candidate.ParentBranchPointId, evaBp.Id, StringComparison.Ordinal))
                    continue;
                if (string.IsNullOrEmpty(candidate.EvaCrewName)) continue;
                queue.Enqueue(candidate);
            }

            int guard = 0;
            while (queue.Count > 0 && guard++ < MaxSwitchContinuationHops * 4)
            {
                Recording kerbal = queue.Dequeue();
                if (kerbal == null || string.IsNullOrEmpty(kerbal.RecordingId)) continue;
                if (walk.IsOwnKerbalRecording(kerbal.RecordingId)) continue;

                walk.AddOwnKerbalRecordingId(kerbal.RecordingId);
                var members = CollectChainMembersInTree(kerbal, tree);
                for (int m = 0; m < members.Count; m++)
                {
                    walk.AddOwnKerbalRecordingId(members[m].RecordingId);
                    if (collectDetail)
                        AddGroundPartPlacedProducts(tree, members[m].RecordingId, walk);
                }

                Recording kerbalTip = ResolveChainTerminalRecording(kerbal, tree) ?? kerbal;
                string endBpId = kerbalTip.ChildBranchPointId;
                if (string.IsNullOrEmpty(endBpId)) continue;
                BranchPoint endBp = FindBranchPointByIdInTree(tree, endBpId);
                if (endBp == null) continue;

                if (endBp.Type == BranchPointType.VesselSwitchContinuation)
                {
                    Recording next = FindSoleChildOfBranchPoint(tree, endBp.Id);
                    if (next != null) queue.Enqueue(next);
                    continue;
                }

                if (collectDetail)
                    walk.AddKerbalEnd(kerbalTip.RecordingId, endBp);
            }
        }

        private static void AddGroundPartPlacedProducts(
            RecordingTree tree, string placingRecordingId, SlotVesselWalk walk)
        {
            if (tree?.BranchPoints == null || string.IsNullOrEmpty(placingRecordingId)) return;
            for (int b = 0; b < tree.BranchPoints.Count; b++)
            {
                BranchPoint bp = tree.BranchPoints[b];
                if (bp == null || bp.Type != BranchPointType.GroundPartPlaced) continue;
                if (bp.ParentRecordingIds == null || !bp.ParentRecordingIds.Contains(placingRecordingId))
                    continue;
                if (bp.ChildRecordingIds == null) continue;
                for (int i = 0; i < bp.ChildRecordingIds.Count; i++)
                    walk.AddOwnKerbalProductRecordingId(bp.ChildRecordingIds[i]);
            }
        }

        /// <summary>
        /// Owner ruling 2026-09-27 rule 2: a kerbal who went EVA from the vessel and
        /// did NOT come back to it - his history ends in a Board or Dock the vessel
        /// walk did not pass through - joined a foreign vessel. The first such kerbal
        /// is recorded on the walk. A kerbal left standing, or dead, ends in no merge
        /// and does not count.
        /// </summary>
        private static void ResolveOwnEvaCrewForeignJoin(SlotVesselWalk walk)
        {
            if (walk?.KerbalEnds == null) return;
            for (int i = 0; i < walk.KerbalEnds.Count; i++)
            {
                SlotVesselWalk.KerbalEnd end = walk.KerbalEnds[i];
                if (end.BranchPointType != BranchPointType.Board
                    && end.BranchPointType != BranchPointType.Dock)
                    continue;
                if (end.BranchPointType == BranchPointType.Board
                    && walk.HasHoppedBoard(end.BranchPointId))
                    continue;
                walk.ForeignJoinKerbalRecordingId = end.KerbalRecordingId;
                walk.ForeignJoinBranchPointId = end.BranchPointId;
                walk.ForeignJoinBranchPointType = end.BranchPointType;
                return;
            }
        }

        /// <summary>
        /// Every recording in <paramref name="tree"/> sharing <paramref name="rec"/>'s
        /// <c>ChainId</c> / <c>ChainBranch</c> (the recording itself included), or just
        /// the recording when it is not chained.
        /// </summary>
        internal static List<Recording> CollectChainMembersInTree(Recording rec, RecordingTree tree)
        {
            var members = new List<Recording>();
            if (rec == null) return members;
            members.Add(rec);
            if (string.IsNullOrEmpty(rec.ChainId) || tree?.Recordings == null) return members;
            foreach (var candidate in tree.Recordings.Values)
            {
                if (candidate == null || ReferenceEquals(candidate, rec)) continue;
                if (!string.Equals(candidate.ChainId, rec.ChainId, StringComparison.Ordinal)) continue;
                if (candidate.ChainBranch != rec.ChainBranch) continue;
                members.Add(candidate);
            }
            return members;
        }

        /// <summary>
        /// The chain member of <paramref name="rec"/> with the lowest
        /// <c>ChainIndex</c> in its owning tree - the segment that carries the
        /// <c>ParentBranchPointId</c> link. Non-chained recordings return themselves.
        /// </summary>
        internal static Recording ResolveChainHeadRecording(Recording rec, RecordingTree tree)
        {
            if (rec == null) return null;
            if (string.IsNullOrEmpty(rec.ChainId) || tree?.Recordings == null) return rec;
            Recording head = rec;
            foreach (var candidate in tree.Recordings.Values)
            {
                if (candidate == null || ReferenceEquals(candidate, rec)) continue;
                if (!string.Equals(candidate.ChainId, rec.ChainId, StringComparison.Ordinal)) continue;
                if (candidate.ChainBranch != rec.ChainBranch) continue;
                if (candidate.ChainIndex >= head.ChainIndex) continue;
                head = candidate;
            }
            return head;
        }

        /// <summary>
        /// Walks BACKWARD from <paramref name="rec"/> along the own-vessel hops
        /// <see cref="WalkSlotVessel"/> follows forward (switch continuation, the
        /// vessel continuation of an own EVA, a same-vessel Board) and returns the
        /// vessel recordings passed, nearest first (<paramref name="rec"/> itself
        /// excluded). Each returned recording is the chain tip whose
        /// <c>ChildBranchPointId</c> is the hop's branch point.
        ///
        /// <para>Stops at <paramref name="stopAtRecordingId"/> and at any id in
        /// <paramref name="alsoStopAtRecordingIds"/> (included when reached), at any
        /// other branch-point type, at a NotCommitted recording, and
        /// - when <paramref name="stopBeforeSpanningRewind"/> is set and
        /// <paramref name="rewindUT"/> is valid - BEFORE a recording whose sampled
        /// content starts strictly before <paramref name="rewindUT"/> (the same strict
        /// test <c>RecordingTreeSplitter.SplitOriginAtRewindUT</c> splits on: such a
        /// recording carries pre-rewind history the splitter owns).</para>
        /// </summary>
        internal static List<Recording> CollectOwnVesselStretchBackward(
            Recording rec,
            RecordingTree treeContext,
            string stopAtRecordingId,
            double rewindUT,
            bool stopBeforeSpanningRewind,
            ICollection<string> alsoStopAtRecordingIds = null)
        {
            var result = new List<Recording>();
            if (rec == null) return result;
            RecordingTree tree = ResolveOwningTree(rec, treeContext);
            if (tree?.Recordings == null || tree.BranchPoints == null) return result;

            var visited = new HashSet<string>(StringComparer.Ordinal);
            if (!string.IsNullOrEmpty(rec.RecordingId)) visited.Add(rec.RecordingId);
            Recording cur = rec;
            for (int hops = 0; hops < MaxSwitchContinuationHops; hops++)
            {
                if (!string.IsNullOrEmpty(stopAtRecordingId)
                    && string.Equals(cur.RecordingId, stopAtRecordingId, StringComparison.Ordinal))
                    break;
                if (alsoStopAtRecordingIds != null
                    && !string.IsNullOrEmpty(cur.RecordingId)
                    && alsoStopAtRecordingIds.Contains(cur.RecordingId))
                    break;

                Recording head = ResolveChainHeadRecording(cur, tree);
                if (head == null || string.IsNullOrEmpty(head.ParentBranchPointId)) break;
                BranchPoint bp = FindBranchPointByIdInTree(tree, head.ParentBranchPointId);
                if (bp == null || bp.ParentRecordingIds == null) break;

                string parentId = ResolveOwnVesselParentId(bp, head, tree);
                if (string.IsNullOrEmpty(parentId)) break;
                Recording parent;
                if (!tree.Recordings.TryGetValue(parentId, out parent) || parent == null) break;
                if (!string.Equals(parent.ChildBranchPointId, bp.Id, StringComparison.Ordinal)) break;
                if (parent.MergeState == MergeState.NotCommitted) break;
                if (!visited.Add(parent.RecordingId)) break;

                if (stopBeforeSpanningRewind
                    && StartsStrictlyBeforeRewind(parent, rewindUT))
                    break;

                result.Add(parent);
                cur = parent;
            }
            return result;
        }

        /// <summary>
        /// The vessel-side parent of an own-vessel hop branch point, seen from its
        /// vessel child <paramref name="child"/>; null when <paramref name="bp"/> is
        /// not such a hop.
        /// </summary>
        private static string ResolveOwnVesselParentId(
            BranchPoint bp, Recording child, RecordingTree tree)
        {
            if (bp == null || child == null || bp.ParentRecordingIds == null) return null;
            switch (bp.Type)
            {
                case BranchPointType.VesselSwitchContinuation:
                    return bp.ParentRecordingIds.Count == 1 ? bp.ParentRecordingIds[0] : null;
                case BranchPointType.EVA:
                case BranchPointType.Board:
                {
                    if (!string.IsNullOrEmpty(child.EvaCrewName) || child.VesselPersistentId == 0u)
                        return null;
                    string vesselParent = null;
                    for (int i = 0; i < bp.ParentRecordingIds.Count; i++)
                    {
                        string id = bp.ParentRecordingIds[i];
                        Recording p;
                        if (string.IsNullOrEmpty(id)
                            || !tree.Recordings.TryGetValue(id, out p) || p == null)
                            return null;
                        bool isKerbal = !string.IsNullOrEmpty(p.EvaCrewName);
                        if (!isKerbal && p.VesselPersistentId == child.VesselPersistentId)
                        {
                            if (vesselParent != null) return null;
                            vesselParent = id;
                        }
                        else if (!isKerbal)
                        {
                            // A second VESSEL parent is a foreign merge, not a re-board.
                            return null;
                        }
                    }
                    return vesselParent;
                }
                default:
                    return null;
            }
        }

        /// <summary>
        /// True when <paramref name="rec"/>'s sampled content starts strictly before
        /// <paramref name="rewindUT"/> (by more than
        /// <see cref="PidPeerStartUtEpsilonSeconds"/>). False for an invalid UT or a
        /// recording with no sampled content.
        /// </summary>
        internal static bool StartsStrictlyBeforeRewind(Recording rec, double rewindUT)
        {
            if (rec == null) return false;
            if (double.IsNaN(rewindUT) || double.IsInfinity(rewindUT) || rewindUT <= 0.0)
                return false;
            double start;
            if (!rec.TryGetActualTrajectoryBounds(out start, out _)) return false;
            return start < rewindUT - PidPeerStartUtEpsilonSeconds;
        }

        /// <summary>
        /// The recordings a Re-Fly of <paramref name="slot"/> would rewrite: the
        /// vessel's walked stretch from the last attempt that reached the slot (its
        /// origin, or the latest re-fly fork) to its effective tip, plus the EVA crew
        /// hanging off that stretch and the parts they placed. Empty when the slot's
        /// tip does not resolve. Owner ruling 2026-09-27: a kerbal killed aboard the
        /// vessel, or on an EVA from it, inside this stretch is brought back by the
        /// re-fly (the death row is tombstoned with the rest of the stretch).
        /// </summary>
        internal static HashSet<string> CollectSlotReFlyRewriteRecordingIds(
            ChildSlot slot,
            IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            if (slot == null) return ids;
            string tipId = slot.EffectiveRecordingId(supersedes);
            Recording tip = FindCommittedRecordingByIdRaw(tipId);
            if (tip == null) return ids;

            // The stretch the NEXT re-fly rewrites starts at the slot origin or at the
            // latest supersede destination (an earlier re-fly's fork); the history
            // before a fork was already rewritten by that fork's merge.
            HashSet<string> forkIds = CollectSupersedeDestinationIds(supersedes);
            List<Recording> backward = CollectOwnVesselStretchBackward(
                tip, null, slot.OriginChildRecordingId, double.NaN,
                stopBeforeSpanningRewind: false, alsoStopAtRecordingIds: forkIds);
            Recording head = backward.Count > 0 ? backward[backward.Count - 1] : tip;
            SlotVesselWalk walk = WalkSlotVessel(
                head, null, followOwnEvaBoard: true, collectDetail: true);
            if (walk != null)
            {
                foreach (var id in walk.CollectStretchRecordingIds())
                    ids.Add(id);
            }
            ids.Add(tip.RecordingId);
            return ids;
        }

        /// <summary>The <c>NewRecordingId</c> of every supersede relation: the re-fly
        /// forks. A backward stretch walk stops at one, because the history before a
        /// fork was already rewritten by that fork's merge.</summary>
        internal static HashSet<string> CollectSupersedeDestinationIds(
            IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            if (supersedes == null) return ids;
            for (int i = 0; i < supersedes.Count; i++)
            {
                string newId = supersedes[i]?.NewRecordingId;
                if (!string.IsNullOrEmpty(newId)) ids.Add(newId);
            }
            return ids;
        }

        /// <summary>
        /// Union of <see cref="CollectSlotReFlyRewriteRecordingIds"/> over every
        /// Rewind Point slot that is OPEN right now (its effective tip is
        /// CommittedProvisional: a re-flyable Unfinished Flight or an open stash).
        /// The Kerbals window's Lost hover and the stock-screen Lost explanation offer
        /// the Re-Fly remedy only when the kerbal's death recording is in this set.
        /// </summary>
        internal static HashSet<string> ComputeOpenSlotReFlyReachRecordingIds()
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var scenario = ParsekScenario.Instance;
            if (object.ReferenceEquals(null, scenario) || scenario.RewindPoints == null)
                return ids;
            IReadOnlyList<RecordingSupersedeRelation> supersedes =
                scenario.RecordingSupersedes
                ?? (IReadOnlyList<RecordingSupersedeRelation>)Array.Empty<RecordingSupersedeRelation>();

            int openSlots = 0;
            for (int r = 0; r < scenario.RewindPoints.Count; r++)
            {
                RewindPoint rp = scenario.RewindPoints[r];
                if (rp?.ChildSlots == null) continue;
                for (int s = 0; s < rp.ChildSlots.Count; s++)
                {
                    ChildSlot slot = rp.ChildSlots[s];
                    if (slot == null || !UnfinishedFlightClassifier.IsSlotEffectiveTipOpen(slot))
                        continue;
                    openSlots++;
                    foreach (var id in CollectSlotReFlyRewriteRecordingIds(slot, supersedes))
                        ids.Add(id);
                }
            }

            ParsekLog.VerboseRateLimited("UnfinishedFlights", "reflyReach",
                $"ComputeOpenSlotReFlyReachRecordingIds: openSlots={openSlots} " +
                $"reachableRecordings={ids.Count}");
            return ids;
        }

        /// <summary>
        /// Live predicate over <see cref="ComputeOpenSlotReFlyReachRecordingIds"/>,
        /// computed once per call of this factory: true when an open Re-Fly would
        /// rewrite the given (death) recording.
        /// </summary>
        internal static Func<string, bool> BuildLossReFlyReachablePredicate()
        {
            HashSet<string> reach = ComputeOpenSlotReFlyReachRecordingIds();
            return id => !string.IsNullOrEmpty(id) && reach.Contains(id);
        }

        /// <summary>
        /// Computes the Effective Recording Set per design §3.1: committed
        /// recordings that are visible (not superseded), not <c>NotCommitted</c>,
        /// minus the active re-fly's <c>SessionSuppressedSubtree</c>.
        /// Cached; rebuilds only when the underlying
        /// <see cref="RecordingStore.StateVersion"/>,
        /// <see cref="ParsekScenario.SupersedeStateVersion"/>, or active
        /// <see cref="ReFlySessionMarker"/> identity change.
        /// </summary>
        public static IReadOnlyList<Recording> ComputeERS()
        {
            var scenario = ParsekScenario.Instance;
            bool hasScenario = !object.ReferenceEquals(null, scenario);
            IReadOnlyList<RecordingSupersedeRelation> supersedes = hasScenario ? scenario.RecordingSupersedes : null;
            IReadOnlyList<RecordingRewindRetirement> retirements = hasScenario ? scenario.RecordingRewindRetirements : null;
            ReFlySessionMarker marker = hasScenario ? scenario.ActiveReFlySessionMarker : null;
            int storeVersion = RecordingStore.StateVersion;
            int supersedeVersion = hasScenario ? scenario.SupersedeStateVersion : 0;

            lock (syncRoot)
            {
                if (ersCache != null
                    && ersCacheStoreVersion == storeVersion
                    && ersCacheSupersedeVersion == supersedeVersion
                    && ReferenceEquals(ersCacheMarkerIdentity, marker))
                {
                    return ersCache;
                }

                var suppressed = ComputeSubtreeClosureInternal(
                    marker, marker?.OriginChildRecordingId);
                var source = RecordingStore.CommittedRecordings;
                var retiredIds = ComputeRewindRetiredRecordingIds(source, retirements);
                var result = new List<Recording>(source.Count);
                int raw = source.Count;
                int skippedNotCommitted = 0;
                int skippedSuperseded = 0;
                int skippedRewindRetired = 0;
                int skippedSuppressed = 0;

                for (int i = 0; i < source.Count; i++)
                {
                    var rec = source[i];
                    if (rec == null) continue;
                    if (rec.MergeState == MergeState.NotCommitted)
                    {
                        skippedNotCommitted++;
                        continue;
                    }
                    if (!IsVisible(rec, supersedes))
                    {
                        skippedSuperseded++;
                        continue;
                    }
                    if (!string.IsNullOrEmpty(rec.RecordingId)
                        && retiredIds.Contains(rec.RecordingId))
                    {
                        skippedRewindRetired++;
                        continue;
                    }
                    if (suppressed != null && !string.IsNullOrEmpty(rec.RecordingId)
                        && suppressed.Contains(rec.RecordingId))
                    {
                        skippedSuppressed++;
                        continue;
                    }
                    result.Add(rec);
                }

                ersCache = result;
                ersCacheStoreVersion = storeVersion;
                ersCacheSupersedeVersion = supersedeVersion;
                ersCacheMarkerIdentity = marker;

                ParsekLog.Verbose("ERS",
                    $"Rebuilt: {result.Count} entries from {raw} committed " +
                    $"(skippedNotCommitted={skippedNotCommitted} skippedSuperseded={skippedSuperseded} " +
                    $"skippedRewindRetired={skippedRewindRetired} skippedSuppressed={skippedSuppressed} " +
                    $"marker={(marker != null ? marker.SessionId ?? "<no-id>" : "none")})");

                return ersCache;
            }
        }

        /// <summary>
        /// Computes the Effective Ledger Set per design §3.2: ledger actions
        /// whose <see cref="GameAction.ActionId"/> is NOT in any
        /// <see cref="LedgerTombstone"/>. There is no generic recording-level
        /// filter here; broad supersede retirement is expressed by explicit
        /// tombstone rows written only for reviewed eligible action types.
        /// Cached; rebuilds only when the underlying
        /// <see cref="Ledger.StateVersion"/> or
        /// <see cref="ParsekScenario.TombstoneStateVersion"/> change.
        /// </summary>
        public static IReadOnlyList<GameAction> ComputeELS()
        {
            var scenario = ParsekScenario.Instance;
            bool hasScenario = !object.ReferenceEquals(null, scenario);
            var tombstones = hasScenario ? scenario.LedgerTombstones : null;
            int ledgerVersion = Ledger.StateVersion;
            int tombstoneVersion = hasScenario ? scenario.TombstoneStateVersion : 0;

            lock (syncRoot)
            {
                if (elsCache != null
                    && elsCacheLedgerVersion == ledgerVersion
                    && elsCacheTombstoneVersion == tombstoneVersion)
                {
                    return elsCache;
                }

                // Collect tombstoned ActionIds into a set (ordinal compare).
                HashSet<string> retiredIds = null;
                int tombCount = 0;
                if (tombstones != null && tombstones.Count > 0)
                {
                    retiredIds = new HashSet<string>(StringComparer.Ordinal);
                    for (int i = 0; i < tombstones.Count; i++)
                    {
                        var t = tombstones[i];
                        if (t == null) continue;
                        if (string.IsNullOrEmpty(t.ActionId)) continue;
                        retiredIds.Add(t.ActionId);
                        tombCount++;
                    }
                }

                var source = Ledger.Actions;
                var result = new List<GameAction>(source.Count);
                int raw = source.Count;
                int skippedTombstoned = 0;

                for (int i = 0; i < source.Count; i++)
                {
                    var a = source[i];
                    if (a == null) continue;
                    if (retiredIds != null && !string.IsNullOrEmpty(a.ActionId)
                        && retiredIds.Contains(a.ActionId))
                    {
                        skippedTombstoned++;
                        continue;
                    }
                    result.Add(a);
                }

                elsCache = result;
                elsCacheLedgerVersion = ledgerVersion;
                elsCacheTombstoneVersion = tombstoneVersion;

                ParsekLog.Verbose("ELS",
                    $"Rebuilt: {result.Count} entries from {raw} actions " +
                    $"(skippedTombstoned={skippedTombstoned} tombstonesTotal={tombCount})");

                return elsCache;
            }
        }

        /// <summary>
        /// True when the raw ledger holds no action, so the effective ledger is empty too. A
        /// per-recording reader may answer from it without building the ELS (the build logs a
        /// line, and a reader that runs once per map ghost per tick should not add one).
        /// </summary>
        internal static bool LedgerHoldsNoActions => Ledger.Actions.Count == 0;

        /// <summary>
        /// The complement of <see cref="ComputeELS"/>: the ledger actions a
        /// <see cref="LedgerTombstone"/> retires. Display-only consumers use it to hide what a
        /// retired row would otherwise leave behind (the Timeline's legacy twin of a
        /// tombstoned milestone). Not cached: it is read on a Timeline rebuild only. Empty
        /// when there are no tombstones.
        /// </summary>
        public static List<GameAction> ComputeRetiredLedgerActions()
        {
            var result = new List<GameAction>();
            var scenario = ParsekScenario.Instance;
            var tombstones = object.ReferenceEquals(null, scenario) ? null : scenario.LedgerTombstones;
            if (tombstones == null || tombstones.Count == 0)
                return result;

            var retiredIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < tombstones.Count; i++)
            {
                var t = tombstones[i];
                if (t != null && !string.IsNullOrEmpty(t.ActionId))
                    retiredIds.Add(t.ActionId);
            }
            var source = Ledger.Actions;
            for (int i = 0; i < source.Count; i++)
            {
                var a = source[i];
                if (a != null && !string.IsNullOrEmpty(a.ActionId) && retiredIds.Contains(a.ActionId))
                    result.Add(a);
            }
            return result;
        }

        /// <summary>
        /// Forward-only, merge-guarded closure per design §3.3: starting at
        /// <paramref name="marker"/>'s <c>OriginChildRecordingId</c>, follow
        /// each committed recording's <c>ChildBranchPointId</c> to the
        /// referenced BranchPoint's <c>ChildRecordingIds</c>. Halt at any
        /// BranchPoint whose <c>ParentRecordingIds</c> contains any recording
        /// NOT already in the suppressed set (mixed-parent halt; type-agnostic).
        /// Returns an empty set when <paramref name="marker"/> is null.
        /// The origin recording is always included.
        /// <para>
        /// The returned collection is a DEFENSIVE COPY of the cached closure; callers
        /// may freely iterate without disturbing cross-call cache consistency. The
        /// copy cost is one HashSet allocation per call (acceptable — call frequency
        /// is at most once per ghost-frame, gated by marker presence).
        /// </para>
        /// </summary>
        public static IReadOnlyCollection<string> ComputeSessionSuppressedSubtree(ReFlySessionMarker marker)
        {
            if (marker == null)
                return Array.Empty<string>();
            var cached = ComputeSubtreeClosureInternal(marker, marker.OriginChildRecordingId);
            if (cached == null) return Array.Empty<string>();
            // Defensive copy: callers get an isolated snapshot so mutations (if they
            // ever happened) cannot corrupt the shared cache.
            return new HashSet<string>(cached, StringComparer.Ordinal);
        }

        /// <summary>
        /// True iff <paramref name="marker"/> is non-null AND
        /// <paramref name="rec"/>'s RecordingId appears in the cached
        /// <c>SessionSuppressedSubtree</c> closure.
        /// </summary>
        public static bool IsInSessionSuppressedSubtree(Recording rec, ReFlySessionMarker marker)
        {
            if (rec == null) return false;
            if (marker == null) return false;
            if (string.IsNullOrEmpty(rec.RecordingId)) return false;
            var closure = ComputeSubtreeClosureInternal(marker, marker.OriginChildRecordingId);
            return closure != null && closure.Contains(rec.RecordingId);
        }

        // Internal closure computation that returns the cached HashSet directly
        // so ComputeERS can do O(1) membership checks.
        internal static HashSet<string> ComputeSubtreeClosureInternal(
            ReFlySessionMarker marker, string rootOverride)
        {
            if (marker == null || string.IsNullOrEmpty(rootOverride))
                return null;

            int storeVersion = RecordingStore.StateVersion;

            lock (syncRoot)
            {
                if (suppressionCache != null
                    && ReferenceEquals(suppressionCacheMarkerIdentity, marker)
                    && suppressionCacheStoreVersion == storeVersion
                    && string.Equals(
                        suppressionCacheRootOverride,
                        rootOverride,
                        StringComparison.Ordinal))
                {
                    return suppressionCache;
                }

                HashSet<string> built = BuildSubtreeClosureUncached(marker, rootOverride);
                suppressionCache = built;
                suppressionCacheMarkerIdentity = marker;
                suppressionCacheStoreVersion = storeVersion;
                suppressionCacheRootOverride = rootOverride;
                return suppressionCache;
            }
        }

        /// <summary>
        /// The merge closure walk behind <see cref="ComputeSubtreeClosureInternal"/>,
        /// without touching the single-entry suppression cache. Used by callers that
        /// evaluate a closure for a marker other than the live session's (the
        /// design section 2.12 retire-set gate builds a slot-scoped marker per slot),
        /// so the live session's cached closure is never evicted by a gate read.
        /// Returns a fresh set; null on a null marker or an empty root.
        /// </summary>
        internal static HashSet<string> BuildSubtreeClosureUncached(
            ReFlySessionMarker marker, string rootOverride)
        {
            if (marker == null || string.IsNullOrEmpty(rootOverride))
                return null;

            var result = new HashSet<string>(StringComparer.Ordinal);
            result.Add(rootOverride);

            // Build a recording-id -> Recording lookup so the walk is O(N)
            // rather than O(N^2) per committed recording.
            var source = RecordingStore.CommittedRecordings;
            var recById = new Dictionary<string, Recording>(StringComparer.Ordinal);
            for (int i = 0; i < source.Count; i++)
            {
                var r = source[i];
                if (r != null && !string.IsNullOrEmpty(r.RecordingId))
                    recById[r.RecordingId] = r;
            }

            // The live session's OWN recordings are never supersede sources
            // (design section 1.5 / 6.3). The fork itself is fenced by the
            // NotCommitted guards below, but what the recorder created from it
            // during the session - the vessel continuation after an EVA or a
            // switch, the EVA kerbal, the re-boarded vessel - is ordinary
            // Immutable data carrying the re-flown vessel's pid and starting
            // after the rewind point, so the pid-peer expansion would admit it
            // and the merge would supersede the new flight with its own head.
            // Every walk below reads candidates through recById, so removing
            // them here fences every expansion at once.
            HashSet<string> sessionOwned = CollectActiveSessionOwnedRecordingIds(
                marker, rootOverride, recById);
            int sessionOwnedExcluded = 0;
            if (sessionOwned != null)
            {
                foreach (string ownedId in sessionOwned)
                    if (recById.Remove(ownedId)) sessionOwnedExcluded++;
            }

            // BranchPoint lookup via RewindPoint-persisted branch points is not
            // available directly; BranchPoints are referenced from Recording.
            // The closure walks committed recordings and inspects each's
            // ChildBranchPointId, which — after Phase 1 — is expected to be a
            // weak-link id to the tree's BranchPoint node.
            // Phase 2 implementation: BranchPoints live on RecordingTree; look
            // them up via each recording's tree.
            //
            // Same-PID-only BP-children gate (bug fix-refly-suppress-side-off,
            // 2026-04-27): the BP-children walk only enqueues children whose
            // VesselPersistentId matches the dequeued recording's
            // VesselPersistentId. The re-fly only re-records the SAME-PID
            // linear continuation (e.g. upper-stage U after staging is the
            // same PID as the pre-staging vessel). Side-off branches
            // (different PID — e.g. lower stage L after a Decouple BP) are
            // separate physical vessels with their own ChainId / lineage and
            // are NOT being re-flown by this session. Including them in the
            // closure suppressed every previous side-off ghost during a re-fly
            // (visible symptom: the previous L booster vanished from flight,
            // map view, and ghost playback while re-flying U). The new flight
            // will produce its OWN side-off recordings if it stages, and
            // those will supersede the old ones at that future moment via
            // the standard supersede-row path. PID 0 (legacy / unset) on
            // EITHER side falls back to the prior wide-walk behavior — when
            // one PID is unknown we cannot tell side-off from same-vessel
            // continuation, so we admit the child rather than silently
            // dropping a possibly-legitimate continuation from the closure
            // (and from supersede / tombstone generation). Only the fully
            // known asymmetric case (both PIDs nonzero and different) is
            // confidently a side-off. A vessel-switch continuation is never one: its child
            // is the same vessel, under a new PID when Parsek had put the ship back
            // (RecordingTree.ChildFliesVesselOn).
            //
            // Cross-chain same-PID peers (different ChainId, same PID) are
            // still picked up by EnqueuePidPeerSiblings. Same-chain segments
            // (HEAD/TIP from SplitAtSection) are still picked up by
            // EnqueueChainSiblings — those are by-construction same physical
            // vessel and the chain identity guarantees the same PID.
            var queue = new Queue<string>();
            queue.Enqueue(rootOverride);

            int mixedParentHalts = 0;
            int childrenAdded = 0;
            int siblingsAdded = 0;
            int pidPeersAdded = 0;
            int sideOffSkips = 0;
            int debrisAdded = 0;
            int debrisAnchorOnlySkips = 0;
            int evaKerbalsAdded = 0;
            int sameVesselBoardsAdded = 0;
            int placedPartsAdded = 0;

            // Own-vessel stretch seeding (owner ruling 2026-09-27). The merge-time
            // root is the marker's SupersedeTargetId, which the slot walk resolves
            // to the vessel's REAL tip - past the vessel's own EVA / same-vessel
            // Board / switch-continuation branch points. The forward walk from that
            // tip alone would miss the vessel segments (and the EVA crew hanging off
            // them) between the rewind point and the tip, so seed the closure with
            // the stretch walked BACKWARD from the root. The backward walk stops at
            // the slot origin, and before any recording that starts strictly before
            // the rewind UT (the splitter owns that pre-rewind history).
            int stretchSeedsAdded = SeedOwnVesselStretch(
                marker, rootOverride, recById, result, queue);

            while (queue.Count > 0)
            {
                string currentId = queue.Dequeue();
                if (!recById.TryGetValue(currentId, out var currentRec))
                    continue;

                // Chain-sibling expansion: merge-time SplitAtSection
                // splits one live recording into ChainId-linked siblings
                // where the HEAD keeps the parent-branch-point link
                // (and `ChildBranchPointId = null`) while the TIP carries
                // the terminal state (and the moved `ChildBranchPointId`).
                // Walking only via `ChildBranchPointId` would dequeue the
                // HEAD, hit the early-return below, and never enqueue the
                // TIP — leaving a stale orphan after re-fly merge. Run
                // chain expansion on every dequeued member, BEFORE the
                // null-`ChildBranchPointId` early-return, so a HEAD with
                // no BP descendants still propagates to its siblings.
                EnqueueChainSiblings(
                    currentRec, recById, queue, result, marker, ref siblingsAdded);

                // Cross-chain same-PID peer expansion: in-place re-fly that
                // crosses staging spawns sibling chains for the SAME physical
                // vessel (same VesselPersistentId) but in DIFFERENT ChainIds.
                // Example from KSP.log 2026-04-26: origin f3f1f2e6 (chain
                // 301a95f0) re-flew the probe; staging produced new chain
                // 0a83aee0 (correctly picked up by EnqueueChainSiblings) AND
                // a destroyed sibling 29f1d9a8 in chain 73e8a066 (PID
                // 2450432355 == origin's PID). Without this walk the
                // destroyed sibling never enters the closure, AppendRelations
                // sees subtreeCount=2 with both members chain-skipped, and
                // 0 supersede rows are written → the destroyed run stays
                // visible in mission list / ghost playback. Gated on
                // StartUT >= the rewind point's UT so pre-rewind PID history is
                // not collapsed into the closure.
                EnqueuePidPeerSiblings(
                    currentRec, recById, queue, result, marker, ref pidPeersAdded);

                // Debris-children expansion (v12 `Recording.ParentAnchorRecordingId`):
                // foreground split BPs do not register a back-pointer through
                // `Recording.ChildBranchPointId` on the parent (that field
                // is single-slot and a multi-staging / destroyed parent
                // commonly has many split BPs), and even when it is set the
                // same-PID gate below would cull every debris row because
                // debris is born as a fresh KSP-assigned VesselPersistentId.
                // Use the v12 direct ownership link to admit debris children
                // whose ParentBranchPointId resolves to a Breakup BP (crash)
                // OR a JointBreak BP (intentional decouple) that this
                // recording owns — the topology side of the dual-purpose
                // ParentAnchorRecordingId field. Anchor-only matches
                // (background splits where the field is re-pointed to the
                // parent continuation as a sampling anchor) are gated out
                // here and left to the existing same-PID side-off filter.
                EnqueueDebrisChildren(
                    currentRec, recById, queue, result,
                    ref debrisAdded, ref debrisAnchorOnlySkips);

                // Ground parts an EVA kerbal in the closure placed, and foreign
                // vessels whose inventory he changed, hang off a kerbal side branch
                // (GroundPartPlaced / InventoryTransfer) the still recording kerbal does
                // NOT reference through ChildBranchPointId, so they are found by parent
                // id (SwitchSegmentAttempts.EnqueueParentedBranchChildren's pattern).
                EnqueueGroundPartPlacedChildrenForClosure(
                    currentRec, recById, queue, result, ref placedPartsAdded);

                if (string.IsNullOrEmpty(currentRec.ChildBranchPointId))
                    continue;

                // Look up the BranchPoint via the tree the recording belongs to.
                BranchPoint bp = LookupBranchPoint(currentRec.TreeId, currentRec.ChildBranchPointId);
                if (bp == null) continue;
                if (bp.ChildRecordingIds == null) continue;

                for (int ci = 0; ci < bp.ChildRecordingIds.Count; ci++)
                {
                    string childId = bp.ChildRecordingIds[ci];
                    if (string.IsNullOrEmpty(childId)) continue;
                    if (result.Contains(childId)) continue;
                    // A child fenced out as the live session's own recording (see
                    // CollectActiveSessionOwnedRecordingIds) is absent from recById
                    // but still named here; never admit it.
                    if (sessionOwned != null && sessionOwned.Contains(childId))
                        continue;

                    // Any BranchPoint with a parent outside the suppressed set halts the walk
                    // (dock/board merges are the common case but this is type-agnostic per design §3.3).
                    if (HasOutsideParent(bp, result))
                    {
                        mixedParentHalts++;
                        ParsekLog.Verbose("ReFlySession",
                            $"SessionSuppressedSubtree: mixed-parent halt at bp={bp.Id} type={bp.Type} " +
                            $"child={childId} parents=[{string.Join(",", bp.ParentRecordingIds ?? new List<string>())}]");
                        continue;
                    }

                    // Same-PID-only gate: skip side-off branches (different
                    // VesselPersistentId from the current dequeued recording).
                    // See block comment above for the design rationale.
                    // Gate is bypassed whenever EITHER side's PID is 0
                    // (unknown / unset — legacy data or freshly seeded
                    // pre-PID records). With one side unknown we can't
                    // tell side-off from same-vessel continuation, so we
                    // preserve the prior wide-walk behavior and admit the
                    // child. The fully-known case (both PIDs nonzero and
                    // different) is the only one we can confidently call a
                    // side-off.
                    recById.TryGetValue(childId, out var childRec);

                    // Own-EVA crew admission (owner ruling 2026-09-27): a kerbal who
                    // stepped out of the re-flown vessel after the rewind point was
                    // aboard it at the rewind point, so his EVA is part of the history
                    // the re-fly rewrites. The same-PID gate below would cull him as a
                    // side-off; admit him here instead.
                    string evaAdmitReason;
                    if (IsOwnEvaKerbalClosureChild(
                            bp, currentRec, childRec, marker, out evaAdmitReason))
                    {
                        result.Add(childId);
                        evaKerbalsAdded++;
                        queue.Enqueue(childId);
                        ParsekLog.Verbose("ReFlySession",
                            $"SessionSuppressedSubtree: admitted own-EVA kerbal child={childId} " +
                            $"crew={childRec.EvaCrewName} vessel={currentRec.RecordingId} bp={bp.Id}");
                        continue;
                    }

                    // A Board that re-merges the vessel with its own EVA crew: the merged
                    // child carries the VESSEL's pid, so when the kerbal parent is the
                    // one dequeued (its turn can come after the vessel's) the same-PID
                    // gate must compare against the vessel parent, not the kerbal.
                    if (bp.Type == BranchPointType.Board
                        && childRec != null
                        && childRec.VesselPersistentId != 0
                        && childRec.VesselPersistentId != currentRec.VesselPersistentId
                        && HasClosureParentWithPid(bp, result, recById, childRec.VesselPersistentId))
                    {
                        result.Add(childId);
                        sameVesselBoardsAdded++;
                        queue.Enqueue(childId);
                        ParsekLog.Verbose("ReFlySession",
                            $"SessionSuppressedSubtree: admitted same-vessel board child={childId} " +
                            $"childPid={childRec.VesselPersistentId} via={currentRec.RecordingId} bp={bp.Id}");
                        continue;
                    }

                    if (childRec != null
                        && currentRec.VesselPersistentId != 0
                        && childRec.VesselPersistentId != 0
                        && !RecordingTree.ChildFliesVesselOn(bp, currentRec, childRec))
                    {
                        sideOffSkips++;
                        ParsekLog.Verbose("ReFlySession",
                            $"SessionSuppressedSubtree: skipped side-off child={childId} " +
                            $"childPid={childRec.VesselPersistentId} parent={currentRec.RecordingId} " +
                            $"parentPid={currentRec.VesselPersistentId} bp={bp.Id} type={bp.Type}");
                        continue;
                    }

                    result.Add(childId);
                    childrenAdded++;
                    queue.Enqueue(childId);
                }
            }

            ParsekLog.Verbose("ReFlySession",
                $"SessionSuppressedSubtree: {result.Count} recording(s) closed from root={rootOverride} " +
                $"(childrenAdded={childrenAdded} siblingsAdded={siblingsAdded} pidPeersAdded={pidPeersAdded} " +
                $"debrisAdded={debrisAdded} debrisAnchorOnlySkips={debrisAnchorOnlySkips} " +
                $"mixedParentHalts={mixedParentHalts} sideOffSkips={sideOffSkips} " +
                $"stretchSeeds={stretchSeedsAdded} evaKerbalsAdded={evaKerbalsAdded} " +
                $"sameVesselBoards={sameVesselBoardsAdded} placedPartsAdded={placedPartsAdded} " +
                $"sessionOwnedExcluded={sessionOwnedExcluded})");

            return result;
        }

        private static BranchPoint LookupBranchPoint(string treeId, string branchPointId)
        {
            if (string.IsNullOrEmpty(branchPointId)) return null;

            var trees = RecordingStore.CommittedTrees;
            if (trees == null) return null;

            // Single pass: prefer the tree whose Id matches treeId; otherwise remember
            // the first match in any other tree as a fallback for legacy recordings
            // (treeId == null) or mismatched/stale treeId values.
            BranchPoint fallback = null;
            for (int i = 0; i < trees.Count; i++)
            {
                var tree = trees[i];
                if (tree == null) continue;
                var bp = FindBranchPointInTree(tree, branchPointId);
                if (bp == null) continue;
                if (!string.IsNullOrEmpty(treeId) && string.Equals(tree.Id, treeId, StringComparison.Ordinal))
                    return bp; // short-circuit: preferred tree match
                if (fallback == null) fallback = bp;
            }

            return fallback;
        }

        private static BranchPoint FindBranchPointInTree(RecordingTree tree, string branchPointId)
        {
            if (tree == null || tree.BranchPoints == null) return null;
            for (int i = 0; i < tree.BranchPoints.Count; i++)
            {
                var bp = tree.BranchPoints[i];
                if (bp != null && string.Equals(bp.Id, branchPointId, StringComparison.Ordinal))
                    return bp;
            }
            return null;
        }

        /// <summary>
        /// True when <paramref name="cand"/> is the LIVE Re-Fly session's own
        /// provisional — the fork this session is recording into, i.e. the
        /// supersede DESTINATION, not a candidate supersede source.
        ///
        /// <para>
        /// This is the discriminator the two NotCommitted guards below need in
        /// order to keep their Warn honest. Both guards were written for the
        /// §Bug1 shape, where the NotCommitted candidate is an orphan left by a
        /// DIFFERENT, abandoned session that the primary reap should have
        /// removed. The live session's own fork is also NotCommitted (it only
        /// flips to Immutable / CommittedProvisional at merge), so it matches
        /// the same <c>MergeState</c> test while being the exact opposite
        /// situation: it is supposed to be there, and neither reap may touch
        /// it — <see cref="RewindInvoker.ReapPriorProvisionalsForRp"/>
        /// deliberately skips same-session victims, and
        /// <see cref="LoadTimeSweep"/> keeps any provisional whose session
        /// still has a live marker.
        /// </para>
        ///
        /// <para>
        /// The in-place-continuation shape reaches the guards on every run:
        /// <c>RewindInvoker.CopyInheritedIdentityForFork</c> copies the origin's
        /// <see cref="Recording.VesselPersistentId"/> onto the fork (it IS the
        /// same physical vessel continued), and the fork's StartUT is at the
        /// rewind UT, so the fork satisfies every gate in
        /// <see cref="EnqueuePidPeerSiblings"/> when the walk dequeues the
        /// origin. Excluding it here — silently, since this is the expected
        /// steady state — leaves the Warn armed for genuine foreign-session
        /// orphans, which is the only case that indicates a reap leak.
        /// (Evidence: every CL-3 harness flight logged exactly one such Warn
        /// naming that run's OWN provisional and session.)
        /// </para>
        ///
        /// <para>
        /// Two disjuncts, both meaning "belongs to the live session": the
        /// marker's <see cref="ReFlySessionMarker.ActiveReFlyRecordingId"/>
        /// (the primary identity) and a <see cref="Recording.CreatingSessionId"/>
        /// match on <see cref="ReFlySessionMarker.SessionId"/> (covers any
        /// additional provisional the same session created — e.g. a staging
        /// continuation — which is equally not an orphan).
        /// </para>
        /// </summary>
        internal static bool IsActiveSessionProvisional(
            Recording cand, ReFlySessionMarker marker)
        {
            if (cand == null || marker == null) return false;
            if (string.IsNullOrEmpty(cand.RecordingId)) return false;

            if (!string.IsNullOrEmpty(marker.ActiveReFlyRecordingId)
                && string.Equals(
                    cand.RecordingId,
                    marker.ActiveReFlyRecordingId,
                    StringComparison.Ordinal))
            {
                return true;
            }

            return !string.IsNullOrEmpty(marker.SessionId)
                && string.Equals(
                    cand.CreatingSessionId,
                    marker.SessionId,
                    StringComparison.Ordinal);
        }

        /// <summary>
        /// Adds every committed recording sharing <c>TreeId</c>,
        /// <c>ChainId</c>, AND <c>ChainBranch</c> with <paramref name="rec"/>
        /// to <paramref name="result"/> and enqueues them for further BP
        /// walking. Idempotent via the <paramref name="result"/> HashSet.
        ///
        /// <para>
        /// Same-tree / same-chain / same-branch is the canonical "this is the
        /// same vessel continued at an env boundary" predicate — see
        /// <see cref="IsChainMemberOfUnfinishedFlight"/> and
        /// <see cref="ResolveChainTerminalRecording"/>, which use the same
        /// keys (the terminal-chain resolver scopes by owning tree explicitly;
        /// this helper enforces it via the <see cref="Recording.TreeId"/>
        /// field). The owning-tree gate is defense-in-depth: chain segments
        /// produced by <see cref="RecordingOptimizer.SplitAtSection"/> always
        /// share <c>TreeId</c> by construction, but if a future clone path,
        /// import, or legacy save ever produces colliding <c>ChainId</c>s
        /// across trees, starting a re-fly in one tree must not pull a
        /// different tree's recordings into the suppressed closure (those
        /// recordings would also be supersede-rowed and tombstone-scanned).
        /// Different <c>ChainBranch</c> values stay independent (parallel
        /// ghost-only continuations).
        /// </para>
        ///
        /// <para>
        /// The cache invalidation that wraps the closure builder
        /// (<c>RecordingStore.StateVersion</c>, see line 528) covers chain
        /// siblings automatically — they live in
        /// <c>RecordingStore.CommittedRecordings</c>, the same source the
        /// builder iterates to populate <paramref name="recById"/>.
        /// </para>
        /// </summary>
        private static void EnqueueChainSiblings(
            Recording rec,
            Dictionary<string, Recording> recById,
            Queue<string> queue,
            HashSet<string> result,
            ReFlySessionMarker marker,
            ref int siblingsAdded)
        {
            if (rec == null || string.IsNullOrEmpty(rec.ChainId)) return;
            // Legacy / orphaned recordings without a TreeId: refuse to
            // chain-expand. We cannot prove the candidate is in the same
            // tree, and a false-positive crosses tree boundaries silently.
            if (string.IsNullOrEmpty(rec.TreeId)) return;

            foreach (var cand in recById.Values)
            {
                if (cand == null) continue;
                if (ReferenceEquals(cand, rec)) continue;
                if (string.IsNullOrEmpty(cand.RecordingId)) continue;
                if (!string.Equals(cand.TreeId, rec.TreeId, StringComparison.Ordinal)) continue;
                if (!string.Equals(cand.ChainId, rec.ChainId, StringComparison.Ordinal)) continue;
                if (cand.ChainBranch != rec.ChainBranch) continue;
                if (result.Contains(cand.RecordingId)) continue;

                // Bug fix-refly-abandon-and-fork-persist §Bug1 secondary
                // defense: a NotCommitted recording is by contract a
                // session-provisional that has not yet been committed; it
                // should never appear as a supersede source. Reaching here
                // means RewindInvoker.ReapPriorProvisionalsForRp or
                // LoadTimeSweep failed to remove an orphan from this tree's
                // Recordings dict. Skip the candidate with a Warn so the
                // closure does not enqueue it and AppendRelations does not
                // write an invalid row.
                if (cand.MergeState == MergeState.NotCommitted)
                {
                    // The live session's own fork is NotCommitted by contract
                    // and is the supersede destination — expected, not a leak.
                    // Skip silently (Verbose) so the Warn below stays a true
                    // signal that a foreign-session orphan survived the reap.
                    if (IsActiveSessionProvisional(cand, marker))
                    {
                        ParsekLog.Verbose("Supersede",
                            $"EnqueueChainSiblings: skipped active-session provisional " +
                            $"rec={cand.RecordingId} chain={cand.ChainId} " +
                            $"tree={cand.TreeId} sess={marker.SessionId ?? "<none>"} " +
                            "(expected: this session's own fork is the supersede " +
                            "destination, never a source)");
                        continue;
                    }

                    ParsekLog.Warn("Supersede",
                        $"EnqueueChainSiblings: skipped NotCommitted peer " +
                        $"rec={cand.RecordingId} chain={cand.ChainId} " +
                        $"chainBranch={cand.ChainBranch.ToString(CultureInfo.InvariantCulture)} " +
                        $"tree={cand.TreeId} sess={cand.CreatingSessionId ?? "<none>"} " +
                        $"(should have been reaped by AtomicMarkerWrite's " +
                        $"ReapPriorProvisionalsForRp or by LoadTimeSweep — investigate)");
                    continue;
                }

                result.Add(cand.RecordingId);
                siblingsAdded++;
                // Enqueue so the BP walk runs on this member too — covers
                // a TIP that received the moved `ChildBranchPointId` from
                // RecordingStore.cs:2018-2019, multi-segment chains, and
                // the "origin is itself a TIP" symmetric case (HashSet
                // dedup prevents revisits).
                queue.Enqueue(cand.RecordingId);
            }
        }

        // Same-PID peer expansion across ChainId boundaries. EnqueueChainSiblings
        // only crosses the SplitAtSection boundary (HEAD↔TIP within one chain).
        // In-place re-fly that crosses staging additionally creates entirely
        // separate chains for the same physical vessel — those are the
        // recordings that belong in the suppressed closure but escape both the
        // ChainId walk and the BranchPoint walk because they have neither a
        // parent BP linking back to origin nor a shared ChainId. Match by
        // (TreeId, VesselPersistentId) and gate strictly on StartUT >=
        // rewind UT - epsilon (ResolvePidPeerMinStartUT) so prior-flight history for the same physical
        // vessel — which legitimately predates the rewind point — is never
        // collapsed into the closure.
        //
        // Epsilon picked to absorb float rounding from `Recording.StartUT`
        // (which derives from sampler-stamped UTs) without admitting any real
        // pre-rewind sample. The recorder samples at ≥10 Hz; 0.05 s is half a
        // typical sample interval, so a recording whose first sample is at
        // the rewind UT exactly is treated as part of the closure (it was
        // started by the re-fly resume), while one stamped 0.1+ s before is
        // treated as prior history.
        internal const double PidPeerStartUtEpsilonSeconds = 0.05;

        /// <summary>
        /// The earliest StartUT at which a recording of the same vessel counts as a part of the
        /// flight this session replaces: the rewind point's own UT when the marker has one, less
        /// the sampling epsilon. <see cref="ReFlySessionMarker.InvokedUT"/> is the clock after
        /// the load and the wait for the vessel, a different length each time: compared with it,
        /// an earlier attempt into the slot whose load was quicker read as history from before
        /// the rewind and its ghost played beside the live ship (todo
        /// SECOND-REFLY-SHOWS-FIRST-ATTEMPT). Play writes InvokedUT at or after the rewind
        /// point's UT; a marker holding them the other way round (an injected rewind point) keeps
        /// the smaller one. NaN when the marker has no usable time. Pure.
        /// </summary>
        internal static double ResolvePidPeerMinStartUT(ReFlySessionMarker marker)
        {
            if (marker == null || double.IsNaN(marker.InvokedUT) || double.IsInfinity(marker.InvokedUT))
                return double.NaN;
            double rewindUT = marker.RewindPointUT;
            bool hasRewindUT = !double.IsNaN(rewindUT) && !double.IsInfinity(rewindUT) && rewindUT > 0.0;
            double cutoffUT = hasRewindUT ? Math.Min(rewindUT, marker.InvokedUT) : marker.InvokedUT;
            return cutoffUT - PidPeerStartUtEpsilonSeconds;
        }

        private static void EnqueuePidPeerSiblings(
            Recording rec,
            Dictionary<string, Recording> recById,
            Queue<string> queue,
            HashSet<string> result,
            ReFlySessionMarker marker,
            ref int pidPeersAdded)
        {
            if (rec == null) return;
            if (rec.VesselPersistentId == 0) return;
            if (string.IsNullOrEmpty(rec.TreeId)) return;
            double minStart = ResolvePidPeerMinStartUT(marker);
            if (double.IsNaN(minStart)) return;
            foreach (var cand in recById.Values)
            {
                if (cand == null) continue;
                if (ReferenceEquals(cand, rec)) continue;
                if (string.IsNullOrEmpty(cand.RecordingId)) continue;
                if (cand.VesselPersistentId != rec.VesselPersistentId) continue;
                if (!string.Equals(cand.TreeId, rec.TreeId, StringComparison.Ordinal)) continue;
                if (result.Contains(cand.RecordingId)) continue;

                // Pre-rewind history guard: same physical vessel, same tree, but
                // started before the rewind point — that recording is the prior
                // life of the vessel and must not be superseded. Only post-rewind
                // peers belong in the closure.
                double candStart = cand.StartUT;
                if (double.IsNaN(candStart) || candStart < minStart) continue;

                // Bug fix-refly-abandon-and-fork-persist §Bug1 secondary
                // defense: identical to the EnqueueChainSiblings guard.
                // Reaching here with a NotCommitted candidate means the
                // marker-write-time reap failed and a prior abandoned
                // provisional's still in the store. Skip-with-Warn rather
                // than fail loud so a release build still ships a coherent
                // ERS, but the Warn surfaces the underlying leak.
                if (cand.MergeState == MergeState.NotCommitted)
                {
                    // In-place continuation reaches here on EVERY re-fly: the
                    // fork inherits the origin's pid, so it matches this walk's
                    // (pid, tree, StartUT) gates when the origin is dequeued.
                    // Expected — skip silently, keep the Warn for real orphans.
                    if (IsActiveSessionProvisional(cand, marker))
                    {
                        ParsekLog.Verbose("Supersede",
                            $"EnqueuePidPeerSiblings: skipped active-session provisional " +
                            $"rec={cand.RecordingId} pid={cand.VesselPersistentId} " +
                            $"tree={cand.TreeId} sess={marker.SessionId ?? "<none>"} " +
                            "(expected: this session's own fork is the supersede " +
                            "destination, never a source)");
                        continue;
                    }

                    ParsekLog.Warn("Supersede",
                        $"EnqueuePidPeerSiblings: skipped NotCommitted peer " +
                        $"rec={cand.RecordingId} pid={cand.VesselPersistentId} " +
                        $"tree={cand.TreeId} sess={cand.CreatingSessionId ?? "<none>"} " +
                        $"(should have been reaped by AtomicMarkerWrite's " +
                        $"ReapPriorProvisionalsForRp or by LoadTimeSweep — investigate)");
                    continue;
                }

                result.Add(cand.RecordingId);
                pidPeersAdded++;
                queue.Enqueue(cand.RecordingId);
            }
        }

        // Debris-children expansion via the v12 `Recording.ParentAnchorRecordingId`
        // direct ownership link. Bypasses both the missing-back-pointer gap on
        // destroyed parents (multi-breakup parents cannot fit N BPs into the
        // single-slot `Recording.ChildBranchPointId`) and the same-PID side-off
        // filter (debris is always a fresh KSP-assigned VesselPersistentId by
        // construction). Legacy v11 debris with no `ParentAnchorRecordingId`
        // are not reachable through this edge — accepted under the project's
        // pre-1.0 no-backward-compat-for-old-recordings policy.
        //
        // TreeId is required to match. Debris is always recorded into its
        // parent's tree at breakup time, so a candidate whose TreeId differs
        // from the dequeued parent's would be a corrupted or hand-spliced
        // link and we refuse to cross tree boundaries silently — matching
        // the contract of EnqueueChainSiblings / EnqueuePidPeerSiblings.
        //
        // Topology gate: `ParentAnchorRecordingId` does double duty. The
        // focused-vessel breakup path (`ParsekFlight.CreateBreakupChildRecording`)
        // sets it to the actual breakup parent — a topology edge — while the
        // background-split path (`BackgroundRecorder.RegisterChildRecordingsFromSplit`,
        // anchored at lines 724-741) deliberately re-points it to the parent
        // continuation as a relative-sampling anchor so playback can resolve
        // post-split debris frames against an open parent recording. Walking
        // the anchor link as topology would pull non-PID side-off debris into
        // the closure when the parent continuation is re-flown, defeating the
        // same-PID side-off gate added in `fix-refly-suppress-side-off`.
        // Require the candidate's `ParentBranchPointId` to resolve to a
        // `Breakup` (crash) or `JointBreak` (intentional decouple) BP whose
        // parents include the dequeued recording: the focused-vessel case
        // satisfies it (`ParentBranchPointId == splitBp.Id`,
        // `splitBp.ParentRecordingIds[0] == parentRec.RecordingId`) for both BP
        // types, since `CreateBreakupChildRecording` wires crash and decouple
        // debris identically and only the coalescer's BP type differs; the
        // background-split anchor case fails it because the split BP's parent
        // is the pre-split recording, not the continuation the debris is
        // anchored to. The BP-type half of the gate is the secondary fence;
        // the parents-contains-dequeued-recording check is what actually
        // excludes the background anchor double-duty.
        // The debris anchor names the recording the coalescer split from, and a later
        // recording split (SplitParentLinks) moves the branch point to the segment that holds
        // its UT while the anchor (a playback frame link) stays. The branch point still counts
        // as the anchor's when it names a later segment of the anchor's own chain, unless it
        // is the branch point that segment ends at (a split always moved that one, and it
        // never counted). Different chains (the background-split anchor) never match.
        private static bool NamesLaterSplitSegmentOf(
            BranchPoint bp, Recording rec, Dictionary<string, Recording> recById)
        {
            if (bp?.ParentRecordingIds == null || rec == null || recById == null
                || string.IsNullOrEmpty(rec.ChainId) || rec.ChainIndex < 0)
                return false;
            for (int i = 0; i < bp.ParentRecordingIds.Count; i++)
            {
                string id = bp.ParentRecordingIds[i];
                if (string.IsNullOrEmpty(id) || !recById.TryGetValue(id, out Recording seg) || seg == null)
                    continue;
                if (!string.Equals(seg.ChainId, rec.ChainId, StringComparison.Ordinal)
                    || seg.ChainBranch != rec.ChainBranch
                    || seg.ChainIndex <= rec.ChainIndex)
                    continue;
                if (string.Equals(seg.ChildBranchPointId, bp.Id, StringComparison.Ordinal))
                    continue;
                return true;
            }
            return false;
        }

        private static void EnqueueDebrisChildren(
            Recording rec,
            Dictionary<string, Recording> recById,
            Queue<string> queue,
            HashSet<string> result,
            ref int debrisAdded,
            ref int debrisAnchorOnlySkips)
        {
            if (rec == null || string.IsNullOrEmpty(rec.RecordingId)) return;
            if (string.IsNullOrEmpty(rec.TreeId)) return;

            foreach (var cand in recById.Values)
            {
                if (cand == null) continue;
                // KEEP debris-only: this walker is the supersede-closure expansion
                // for breakup-debris children. Controlled-decoupled children
                // (extension of the parent-anchor contract) also carry
                // ParentAnchorRecordingId, but admitting them here would silently
                // change ERS / ELS closure shapes for re-fly. The BP-type-Breakup
                // gate at the bp.Type check below already fences out the BG-split
                // anchor double-duty case; the `!cand.IsDebris` skip is a stricter
                // filter that also excludes controlled-decoupled children. If a
                // future feature needs controlled children in closure expansion,
                // it is a separate design decision (which BP types qualify, how
                // to fence the anchor double-duty, etc.) - do not collapse this
                // gate as a side effect.
                if (!cand.IsDebris) continue;
                if (string.IsNullOrEmpty(cand.RecordingId)) continue;
                if (string.IsNullOrEmpty(cand.ParentAnchorRecordingId)) continue;
                if (!string.Equals(cand.ParentAnchorRecordingId, rec.RecordingId, StringComparison.Ordinal)) continue;
                if (!string.Equals(cand.TreeId, rec.TreeId, StringComparison.Ordinal)) continue;
                if (result.Contains(cand.RecordingId)) continue;

                if (string.IsNullOrEmpty(cand.ParentBranchPointId))
                {
                    debrisAnchorOnlySkips++;
                    continue;
                }
                BranchPoint bp = LookupBranchPoint(cand.TreeId, cand.ParentBranchPointId);
                // Focused-vessel split debris is admitted for both the Breakup
                // (crash / overstress) and JointBreak (intentional decouple) cases:
                // ParsekFlight.CreateBreakupChildRecording wires both kinds through the
                // same coalescer path, setting the debris' ParentAnchorRecordingId and
                // ParentBranchPointId to the breakup parent + BP. The two now differ only
                // in BP type (a foreground decouple records JointBreak/DECOUPLE), so the
                // type gate must accept both or multi-staging debris would silently drop
                // out of the supersede closure. The background-split anchor case is still
                // fenced out by the topology check below (its BP's parent is the pre-split
                // recording, not the continuation the debris is anchored to), so the
                // anchor double-duty noted on this method's contract stays excluded.
                if (bp == null
                    || (bp.Type != BranchPointType.Breakup && bp.Type != BranchPointType.JointBreak))
                {
                    debrisAnchorOnlySkips++;
                    continue;
                }
                if (bp.ParentRecordingIds == null
                    || (!bp.ParentRecordingIds.Contains(rec.RecordingId)
                        && !NamesLaterSplitSegmentOf(bp, rec, recById)))
                {
                    debrisAnchorOnlySkips++;
                    continue;
                }

                result.Add(cand.RecordingId);
                debrisAdded++;
                queue.Enqueue(cand.RecordingId);
            }
        }

        /// <summary>
        /// The recordings the live Re-Fly session created FROM its fork (the marker's
        /// active provisional): forward along every branch point that names a member
        /// as a parent (EVA, Board, switch continuation, Undock, Breakup,
        /// GroundPartPlaced, ...), across chain segments of a descendant, and to
        /// breakup debris anchored on a member. All of it is the new flight, so none of
        /// it may enter the supersede closure (design section 1.5 / 6.3). The fork
        /// itself is NOT in the set: the closure's NotCommitted guards already fence it
        /// (with their own grep-stable skip lines), and its chain identity may be
        /// shared with the origin after chain promotion, so no chain hop is taken from
        /// the fork. Fail-safe: the closure root and the slot origin are never fenced.
        /// <para>
        /// Returns null (nothing fenced) when there is no distinct active provisional:
        /// no marker, an empty id, or the legacy in-place shape whose marker names the
        /// origin / closure root itself. Pure over <paramref name="recById"/> plus the
        /// owning tree's branch points.
        /// </para>
        /// </summary>
        internal static HashSet<string> CollectActiveSessionOwnedRecordingIds(
            ReFlySessionMarker marker,
            string rootOverride,
            Dictionary<string, Recording> recById)
        {
            if (marker == null || recById == null) return null;
            string activeId = marker.ActiveReFlyRecordingId;
            if (string.IsNullOrEmpty(activeId)) return null;
            if (string.Equals(activeId, rootOverride, StringComparison.Ordinal)
                || string.Equals(activeId, marker.OriginChildRecordingId, StringComparison.Ordinal))
                return null;
            Recording active;
            if (!recById.TryGetValue(activeId, out active) || active == null) return null;

            RecordingTree tree = ResolveOwningTree(active, null);
            var visited = new HashSet<string>(StringComparer.Ordinal) { activeId };
            var owned = new HashSet<string>(StringComparer.Ordinal);
            var queue = new Queue<Recording>();
            queue.Enqueue(active);
            while (queue.Count > 0)
            {
                Recording rec = queue.Dequeue();
                bool isFork = ReferenceEquals(rec, active);

                if (!isFork
                    && !string.IsNullOrEmpty(rec.ChainId) && !string.IsNullOrEmpty(rec.TreeId))
                {
                    foreach (var cand in recById.Values)
                    {
                        if (cand == null || string.IsNullOrEmpty(cand.RecordingId)) continue;
                        if (!string.Equals(cand.TreeId, rec.TreeId, StringComparison.Ordinal)) continue;
                        if (!string.Equals(cand.ChainId, rec.ChainId, StringComparison.Ordinal)) continue;
                        if (cand.ChainBranch != rec.ChainBranch) continue;
                        if (visited.Add(cand.RecordingId)) { owned.Add(cand.RecordingId); queue.Enqueue(cand); }
                    }
                }

                foreach (var cand in recById.Values)
                {
                    if (cand == null || string.IsNullOrEmpty(cand.RecordingId)) continue;
                    if (!cand.IsDebris) continue;
                    if (!string.Equals(cand.ParentAnchorRecordingId, rec.RecordingId, StringComparison.Ordinal))
                        continue;
                    if (visited.Add(cand.RecordingId)) { owned.Add(cand.RecordingId); queue.Enqueue(cand); }
                }

                if (tree?.BranchPoints == null) continue;
                for (int b = 0; b < tree.BranchPoints.Count; b++)
                {
                    BranchPoint bp = tree.BranchPoints[b];
                    if (bp?.ParentRecordingIds == null || bp.ChildRecordingIds == null) continue;
                    bool fromMember = bp.ParentRecordingIds.Contains(rec.RecordingId)
                        || string.Equals(bp.Id, rec.ChildBranchPointId, StringComparison.Ordinal);
                    if (!fromMember) continue;
                    for (int c = 0; c < bp.ChildRecordingIds.Count; c++)
                    {
                        string childId = bp.ChildRecordingIds[c];
                        if (string.IsNullOrEmpty(childId)) continue;
                        Recording child;
                        if (!recById.TryGetValue(childId, out child) || child == null) continue;
                        if (visited.Add(childId)) { owned.Add(childId); queue.Enqueue(child); }
                    }
                }
            }

            // Fail-safe: the history being superseded is never fenced, whatever odd
            // topology put it downstream of the fork.
            bool droppedRoot = !string.IsNullOrEmpty(rootOverride) && owned.Remove(rootOverride);
            bool droppedOrigin = !string.IsNullOrEmpty(marker.OriginChildRecordingId)
                && owned.Remove(marker.OriginChildRecordingId);
            if (droppedRoot || droppedOrigin)
            {
                ParsekLog.Warn("ReFlySession",
                    $"SessionSuppressedSubtree: session-owned walk from provisional={activeId} " +
                    $"reached root={rootOverride ?? "<none>"} (dropped={droppedRoot}) / " +
                    $"origin={marker.OriginChildRecordingId ?? "<none>"} (dropped={droppedOrigin}); " +
                    "kept them in the closure - investigate the tree topology");
            }

            if (owned.Count > 0)
            {
                ParsekLog.Verbose("ReFlySession",
                    $"SessionSuppressedSubtree: fenced live session's own recordings " +
                    $"sess={marker.SessionId ?? "<no-id>"} provisional={activeId} " +
                    $"count={owned.Count.ToString(CultureInfo.InvariantCulture)} " +
                    $"[{string.Join(",", owned)}] (never supersede sources)");
            }
            return owned;
        }

        /// <summary>
        /// Seeds the closure with the own-vessel stretch walked backward from
        /// <paramref name="rootId"/> (see <see cref="CollectOwnVesselStretchBackward"/>).
        /// Skipped for a legacy marker with no <see cref="ReFlySessionMarker.RewindPointUT"/>:
        /// without the cutoff the walk could not tell post-rewind history from the
        /// pre-rewind launch the splitter protects. Returns the number of seeds added.
        /// </summary>
        private static int SeedOwnVesselStretch(
            ReFlySessionMarker marker,
            string rootId,
            Dictionary<string, Recording> recById,
            HashSet<string> result,
            Queue<string> queue)
        {
            if (marker == null || string.IsNullOrEmpty(rootId)) return 0;
            if (string.Equals(rootId, marker.OriginChildRecordingId, StringComparison.Ordinal))
                return 0;
            Recording root;
            if (!recById.TryGetValue(rootId, out root) || root == null) return 0;
            if (string.IsNullOrEmpty(root.ParentBranchPointId) && string.IsNullOrEmpty(root.ChainId))
                return 0;

            double rewindUT = marker.RewindPointUT;
            if (double.IsNaN(rewindUT) || double.IsInfinity(rewindUT) || rewindUT <= 0.0)
            {
                ParsekLog.Verbose("ReFlySession",
                    $"SessionSuppressedSubtree: stretch seeding skipped root={rootId} " +
                    "reason=noRewindPointUT (legacy marker)");
                return 0;
            }

            List<Recording> stretch = CollectOwnVesselStretchBackward(
                root, null, marker.OriginChildRecordingId, rewindUT,
                stopBeforeSpanningRewind: true,
                alsoStopAtRecordingIds: CollectSupersedeDestinationIds(
                    ParsekScenario.Instance?.RecordingSupersedes));
            int added = 0;
            var seededIds = new List<string>();
            for (int i = 0; i < stretch.Count; i++)
            {
                Recording seed = stretch[i];
                if (seed == null || string.IsNullOrEmpty(seed.RecordingId)) continue;
                if (!recById.ContainsKey(seed.RecordingId)) continue;
                if (IsActiveSessionProvisional(seed, marker)) continue;
                if (!result.Add(seed.RecordingId)) continue;
                queue.Enqueue(seed.RecordingId);
                seededIds.Add(seed.RecordingId);
                added++;
            }
            if (added > 0)
            {
                ParsekLog.Verbose("ReFlySession",
                    $"SessionSuppressedSubtree: seeded own-vessel stretch root={rootId} " +
                    $"seeds={added} [{string.Join(",", seededIds)}]");
            }
            return added;
        }

        /// <summary>
        /// Pure closure gate: true when <paramref name="child"/> is an EVA kerbal the
        /// dequeued VESSEL <paramref name="vessel"/> put out at an EVA split after the
        /// rewind point, committed, and not the live session's own recording. Owner
        /// ruling 2026-09-27: re-flying the vessel from its separation rewrites that
        /// EVA, because the kerbal was aboard at the rewind point. The reason names the
        /// failed condition (<c>notEvaBranchPoint</c>, <c>notKerbal</c>,
        /// <c>parentIsKerbal</c>, <c>notParent</c>, <c>notCommitted</c>,
        /// <c>sessionProvisional</c>, <c>beforeRewind</c>) or is <c>admit</c>.
        /// </summary>
        internal static bool IsOwnEvaKerbalClosureChild(
            BranchPoint bp,
            Recording vessel,
            Recording child,
            ReFlySessionMarker marker,
            out string reason)
        {
            reason = "notEvaBranchPoint";
            if (bp == null || bp.Type != BranchPointType.EVA) return false;
            reason = "notKerbal";
            if (child == null || string.IsNullOrEmpty(child.EvaCrewName)) return false;
            reason = "parentIsKerbal";
            if (vessel == null || !string.IsNullOrEmpty(vessel.EvaCrewName)) return false;
            reason = "notParent";
            if (bp.ParentRecordingIds == null
                || !bp.ParentRecordingIds.Contains(vessel.RecordingId))
                return false;
            reason = "notCommitted";
            if (child.MergeState == MergeState.NotCommitted) return false;
            reason = "sessionProvisional";
            if (IsActiveSessionProvisional(child, marker)) return false;
            reason = "beforeRewind";
            if (marker != null
                && !double.IsNaN(marker.RewindPointUT)
                && marker.RewindPointUT > 0.0
                && bp.UT < marker.RewindPointUT - PidPeerStartUtEpsilonSeconds)
                return false;
            reason = "admit";
            return true;
        }

        private static bool HasClosureParentWithPid(
            BranchPoint bp,
            HashSet<string> closure,
            Dictionary<string, Recording> recById,
            uint pid)
        {
            if (bp?.ParentRecordingIds == null || pid == 0u) return false;
            for (int i = 0; i < bp.ParentRecordingIds.Count; i++)
            {
                string id = bp.ParentRecordingIds[i];
                if (string.IsNullOrEmpty(id) || !closure.Contains(id)) continue;
                Recording parent;
                if (recById.TryGetValue(id, out parent)
                    && parent != null
                    && string.IsNullOrEmpty(parent.EvaCrewName)
                    && parent.VesselPersistentId == pid)
                    return true;
            }
            return false;
        }

        private static void EnqueueGroundPartPlacedChildrenForClosure(
            Recording rec,
            Dictionary<string, Recording> recById,
            Queue<string> queue,
            HashSet<string> result,
            ref int placedPartsAdded)
        {
            if (rec == null || string.IsNullOrEmpty(rec.RecordingId)) return;
            if (string.IsNullOrEmpty(rec.EvaCrewName)) return;
            RecordingTree tree = ResolveOwningTree(rec, null);
            if (tree?.BranchPoints == null) return;
            for (int b = 0; b < tree.BranchPoints.Count; b++)
            {
                BranchPoint bp = tree.BranchPoints[b];
                if (bp == null || !RecordingTree.IsKerbalSideBranch(bp.Type)) continue;
                if (bp.ParentRecordingIds == null || !bp.ParentRecordingIds.Contains(rec.RecordingId))
                    continue;
                if (bp.ChildRecordingIds == null) continue;
                for (int i = 0; i < bp.ChildRecordingIds.Count; i++)
                {
                    string childId = bp.ChildRecordingIds[i];
                    if (string.IsNullOrEmpty(childId) || result.Contains(childId)) continue;
                    Recording child;
                    if (!recById.TryGetValue(childId, out child) || child == null) continue;
                    if (child.MergeState == MergeState.NotCommitted) continue;
                    result.Add(childId);
                    queue.Enqueue(childId);
                    placedPartsAdded++;
                    ParsekLog.Verbose("ReFlySession",
                        $"SessionSuppressedSubtree: admitted kerbal side-branch child={childId} " +
                        $"type={bp.Type} by={rec.RecordingId} bp={bp.Id}");
                }
            }
        }

        private static bool HasOutsideParent(BranchPoint bp, HashSet<string> suppressed)
        {
            if (bp == null || bp.ParentRecordingIds == null) return false;
            for (int i = 0; i < bp.ParentRecordingIds.Count; i++)
            {
                string pid = bp.ParentRecordingIds[i];
                if (string.IsNullOrEmpty(pid)) continue;
                if (!suppressed.Contains(pid)) return true;
            }
            return false;
        }
    }
}
