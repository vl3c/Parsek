using System;
using System.Collections.Generic;
using System.Globalization;
using Parsek.Logistics;

namespace Parsek
{
    /// <summary>
    /// Phase 8 of Rewind-to-Staging (design §5.3 / §5.5 / §6.6 step 2-3 /
    /// §7.17 / §7.43 / §10.4): commits a re-fly session's supersede relations
    /// for the subtree rooted at the marker's supersede target, falling back
    /// to <c>OriginChildRecordingId</c> for legacy markers,
    /// and flips the provisional's <see cref="MergeState"/> according to
    /// the Unfinished Flights safety policy: safe retry slots stay
    /// <see cref="MergeState.CommittedProvisional"/>, while closed or
    /// career/world-changing outcomes become <see cref="MergeState.Immutable"/>.
    ///
    /// <para>
    /// This commit step is what "hides the origin subtree from ERS" — it
    /// appends one <see cref="RecordingSupersedeRelation"/> per recording in
    /// the closure, all pointing at the provisional's id. The closure is the
    /// same forward-only, merge-guarded walk used by the physical-visibility
    /// layer (<see cref="EffectiveState.ComputeSessionSuppressedSubtree"/>);
    /// after commit, the ERS cache invalidates on the
    /// <see cref="ParsekScenario.BumpSupersedeStateVersion"/> bump and the
    /// subtree flips from "session-suppressed" to "superseded" — same
    /// invisibility, different mechanism.
    /// </para>
    ///
    /// <para>
    /// Phase 8 does NOT write a <see cref="MergeJournal"/>; the journaled
    /// staged commit lands in Phase 10. If this call crashes mid-way, Phase
    /// 13's load-time sweep will clean up the dangling marker + partial
    /// supersede relations.
    /// </para>
    ///
    /// <para>
    /// <see cref="AppendRelations"/> applies a generalized pre-rewind
    /// carve-out covering BOTH pre-rewind debris AND post-split pre-rewind
    /// chain heads (see <see cref="IsPreRewindCarveOut"/>).
    /// </para>
    ///
    /// <para>
    /// As of Task A4 (Split-at-rewind-UT), the merge orchestrator now invokes
    /// <see cref="RecordingTreeSplitter.SplitOriginAtRewindUT"/> BEFORE
    /// <see cref="AppendRelations"/> to split a Re-Fly origin that spans the
    /// rewind UT into HEAD (kept visible) + TIP (superseded). After the split
    /// the marker's <see cref="ReFlySessionMarker.SupersedeTargetId"/> points
    /// at TIP, so the closure walk starts at TIP and naturally enqueues HEAD
    /// as a chain sibling. The carve-out predicate
    /// <see cref="IsPreRewindCarveOut"/> then filters HEAD out of the
    /// supersede write-set (reason
    /// <see cref="PreRewindCarveOutReason.PreRewindChainHead"/>) so HEAD's
    /// row remains in ERS / timeline / Watch / KSC. Debris carve-out
    /// (PR #858 / reason <see cref="PreRewindCarveOutReason.PreRewindDebris"/>)
    /// is preserved unchanged.
    /// </para>
    /// </summary>
    internal static partial class SupersedeCommit
    {
        /// <summary>
        /// Reason a recording was excluded from <see cref="AppendRelations"/>'s
        /// write-set by the pre-rewind carve-out filter. Set as the
        /// <c>out</c> parameter of <see cref="IsPreRewindCarveOut"/>.
        /// </summary>
        internal enum PreRewindCarveOutReason
        {
            /// <summary>The recording does not match the carve-out predicate.</summary>
            None = 0,
            /// <summary>
            /// Debris recording that physically separated strictly before the
            /// rewind point (the original PR #858 carve-out).
            /// </summary>
            PreRewindDebris = 1,
            /// <summary>
            /// Non-debris recording whose <c>EndUT</c> lies at or just past
            /// the rewind UT — the HEAD half of a post-split origin produced
            /// by <see cref="RecordingTreeSplitter.SplitOriginAtRewindUT"/>.
            /// </summary>
            PreRewindChainHead = 2,
        }

        private const string Tag = "Supersede";
        private const string SessionTag = "ReFlySession";

        /// <summary>
        /// Maximum per-row <c>PreRewindTombstoneGuard: keep ...</c> Verbose lines
        /// <see cref="CommitTombstones"/> emits in one pass before falling back to the
        /// summary alone. The kept-row count is unbounded in principle (it is a slice of
        /// <c>Ledger.Actions</c>), so the batch-logging convention's "bounded under ~20"
        /// escape is made explicit rather than assumed.
        /// </summary>
        internal const int PreRewindKeepLogCap = 20;
        private const string LedgerSwapTag = "LedgerSwap";
        private const char WorldActionCacheKeySeparator = '\u001f';

        private static readonly object worldActionSafetyCacheLock = new object();
        private static readonly Dictionary<string, WorldActionSafetyCacheEntry> worldActionSafetyCache
            = new Dictionary<string, WorldActionSafetyCacheEntry>(StringComparer.Ordinal);
        private static object worldActionSafetyCacheScenarioIdentity;
        private static int worldActionSafetyCacheLedgerVersion = int.MinValue;
        private static int worldActionSafetyCacheStoreVersion = int.MinValue;
        private static int worldActionSafetyCacheSupersedeVersion = int.MinValue;
        private static int worldActionSafetyCacheTombstoneVersion = int.MinValue;

        /// <summary>
        /// Idempotent: appends supersede relations for every id in the
        /// forward-only merge-guarded subtree closure of
        /// <paramref name="marker"/>, flips
        /// <paramref name="provisional"/>.<see cref="Recording.MergeState"/>,
        /// clears <see cref="Recording.SupersedeTargetId"/>, and clears
        /// <see cref="ParsekScenario.ActiveReFlySessionMarker"/>.
        ///
        /// <para>
        /// TEST-ONLY entry point (todo GUI-D8, owner ruling 2026-11-06: a test-only
        /// seam is allowed and carries <c>ForTesting</c> in its name). The game never
        /// calls this: a Re-Fly merge commits through
        /// <see cref="MergeJournalOrchestrator.RunMerge"/>, which runs the same
        /// decomposed helpers with durable journal phases between them, so a test that
        /// must prove the shipped ORDER drives RunMerge instead.
        /// </para>
        /// </summary>
        internal static void CommitSupersedeForTesting(ReFlySessionMarker marker, Recording provisional)
        {
            if (marker == null)
            {
                ParsekLog.Warn(Tag, "CommitSupersedeForTesting: marker is null — nothing to commit");
                return;
            }
            if (provisional == null)
            {
                ParsekLog.Warn(Tag, "CommitSupersedeForTesting: provisional is null — nothing to commit");
                return;
            }

            var scenario = ParsekScenario.Instance;
            if (object.ReferenceEquals(null, scenario))
            {
                ParsekLog.Warn(Tag, "CommitSupersedeForTesting: no ParsekScenario instance — nothing to commit");
                return;
            }

            PreflightMergeStateClassification(marker, provisional, scenario);

            if (scenario.RecordingSupersedes == null)
                scenario.RecordingSupersedes = new List<RecordingSupersedeRelation>();
            if (scenario.LedgerTombstones == null)
                scenario.LedgerTombstones = new List<LedgerTombstone>();

            IReadOnlyCollection<string> subtree = AppendRelations(marker, provisional, scenario);

            string newRecordingId = provisional.RecordingId;
            double ut = SafeNow();
            string nowIso = DateTime.UtcNow.ToString("o");

            // Tombstones run AFTER the supersede relations land (so the
            // relations describe "what's superseded" before the ELS recomputes)
            // and BEFORE the MergeState flip's version bump so a single ELS
            // rebuild covers both changes. The subtree is rooted at
            // SupersedeTargetId when present; earlier origin -> prior-tip
            // actions were already handled by the previous merge.
            CommitTombstones(marker, subtree, newRecordingId, ut, nowIso, scenario);

            FlipMergeStateAndClearTransient(marker, provisional, scenario, preserveMarker: false);
        }

        /// <summary>
        /// Phase 10 decomposed helper (design §6.6 step 3): compute the
        /// forward-only merge-guarded subtree closure rooted at the marker's
        /// supersede target (or origin child recording for legacy markers) and append one
        /// <see cref="RecordingSupersedeRelation"/> per descendant pointing at
        /// the provisional. Idempotent: pre-existing relations are skipped
        /// with a Verbose log. Returns the closure so the downstream
        /// tombstone scan reuses the same walk.
        /// </summary>
        internal static IReadOnlyCollection<string> AppendRelations(
            ReFlySessionMarker marker, Recording provisional, ParsekScenario scenario)
            => AppendRelations(marker, provisional, scenario, extraSelfSkipRecordingIds: null);

        /// <summary>
        /// Optimizer-split-aware overload. <paramref name="extraSelfSkipRecordingIds"/>
        /// names additional recording ids whose closure entry must be filtered
        /// out as "self-links" — used by the in-place-continuation branch of
        /// <see cref="MergeDialog.TryCommitReFlySupersede"/> when
        /// <see cref="CommittedListOptimizer.RunOptimizationPass"/> has split the
        /// in-place provisional into a chain HEAD + TIP. The caller passes the
        /// HEAD id here while passing the TIP as the <paramref name="provisional"/>
        /// parameter so <see cref="ValidateSupersedeTarget"/> sees the tip's
        /// non-null terminal state, but neither the head nor the tip ends up
        /// with a row pointing at the other. Both segments are part of the
        /// same in-place flight; superseding either would collapse the chain
        /// in ERS.
        /// </summary>
        internal static IReadOnlyCollection<string> AppendRelations(
            ReFlySessionMarker marker, Recording provisional, ParsekScenario scenario,
            IReadOnlyCollection<string> extraSelfSkipRecordingIds)
        {
            // Use ReferenceEquals to skip Unity's Object == null override,
            // which would treat a destroyed ScenarioModule as null even when
            // the test fixture installed a plain-CLR instance without a
            // Unity lifecycle. The outer CommitSupersedeForTesting / RunMerge call sites
            // have already validated scenario before dispatching here.
            if (marker == null || provisional == null
                || object.ReferenceEquals(null, scenario))
                return new List<string>();

            string closureRoot = marker.SupersedeTargetId ?? marker.OriginChildRecordingId;
            IReadOnlyCollection<string> subtree =
                EffectiveState.ComputeSubtreeClosureInternal(marker, closureRoot);
            int subtreeCount = subtree?.Count ?? 0;
            string newRecordingId = provisional.RecordingId;
            string originId = marker.OriginChildRecordingId;

            double ut = SafeNow();
            string nowIso = DateTime.UtcNow.ToString("o");
            var ic = CultureInfo.InvariantCulture;

            // Invariant: a supersede target is by design a recording with at
            // least one trajectory point AND a non-null terminal state. A
            // placeholder (zero points) cannot validly replace a destroyed
            // origin -- the placeholder-redirect bug class shipped twice in
            // 2026-04 (items 5, 568). Catch it at commit time so the next
            // variant fails loud instead of silently poisoning ERS with a
            // zero-trajectory replacement.
            //
            // Optimizer-split chain-tip note: when the in-place continuation
            // path resolves the chain tip pre-call (see
            // MergeDialog.TryCommitReFlySupersede's chain-tip-resolve block),
            // the recording passed here is the TIP and validation against
            // its terminal payload passes naturally. The HEAD's
            // null-terminal post-split is filtered out via
            // extraSelfSkipRecordingIds so it never reaches the row-write
            // step.
            // R1-EMPTY-PROVISIONAL layer 3: this refusal is a NAMED OUTCOME, not an
            // invariant violation, and BOTH builds take the same branch.
            //
            // The refusal itself is correct and stays: a trajectory-less recording
            // cannot validly replace a real origin (the placeholder-redirect class
            // shipped twice in 2026-04, items 5 and 568). What was wrong was
            // modelling it as "this can never happen". Rewind-then-conclude (rewind,
            // then end the session without flying) reaches it in normal play, and the
            // old `#if DEBUG throw` had two consequences: the shipped release path was
            // never the tested one, and in a developer build the throw escaped
            // MergeJournalOrchestrator.RunMerge at phase=Split, so RunFinisher's
            // drive-forward failed, ParsekScenario.OnLoad aborted at
            // phase=merge-journal, and -- because the input never changes -- EVERY
            // subsequent load repeated it. The abort also skipped LoadTimeSweep.Run,
            // which is exactly the pass that would have discarded the zombie marker.
            // Non-convergence is strictly worse than the condition it signalled.
            //
            // The merge now completes with zero rows: nothing was flown, so there is
            // nothing to supersede the origin with, and the origin correctly stays
            // effective. Warn (not Error) because the outcome is reachable by a
            // legitimate user action; the token below is grep-stable and pairs with
            // the two earlier ReFlyProvisionalBinding raises.
            //
            // REFLY-SESSION-EVA-CANNOT-SUPERSEDE: the check reads the re-flown VESSEL's
            // walked history, not the raw provisional. An EVA (or a stock Switch-To)
            // during the session ends the provisional at that branch point with no
            // terminal; the vessel's ending is on the continuation the slot walk
            // reaches. REFLY-SESSION-UNDOCK-CANNOT-SUPERSEDE: an undock the session
            // performed ends the fork at a separation the walk does not cross; the
            // marker lets the validation accept that as the slot's end. See
            // ValidateReFlySessionSupersedeSource.
            string invariantReason;
            SlotVesselWalk sessionWalk;
            BranchPoint sessionSeparation;
            if (!ValidateReFlySessionSupersedeSource(
                    provisional, null, marker, out invariantReason, out sessionWalk,
                    out sessionSeparation))
            {
                ParsekLog.Warn(Tag,
                    $"AppendRelations outcome=refused-unflown-provisional " +
                    $"provisional={provisional?.RecordingId ?? "<null>"} " +
                    $"reason={invariantReason} sess={marker.SessionId ?? "<no-id>"} " +
                    $"origin={originId ?? "<none>"} supersedeTarget={closureRoot ?? "<none>"} " +
                    $"subtreeCount={subtreeCount.ToString(ic)} " +
                    $"{DescribeSupersedePayload(provisional)} " +
                    $"{DescribeSessionWalk(sessionWalk)} -- the re-fly attempt has no " +
                    $"playable trajectory, so it cannot replace the origin; writing 0 supersede " +
                    $"rows and completing the merge (origin stays effective)");
                return new List<string>();
            }
            if (sessionSeparation != null)
            {
                ParsekLog.Info(Tag,
                    $"AppendRelations outcome=validated-at-session-separation " +
                    $"provisional={provisional.RecordingId ?? "<no-id>"} " +
                    $"sess={marker.SessionId ?? "<no-id>"} " +
                    $"bp={sessionSeparation.Id ?? "<no-id>"} type={sessionSeparation.Type} " +
                    $"bpUT={sessionSeparation.UT.ToString("R", ic)} " +
                    $"{DescribeSessionWalk(sessionWalk)} -- the re-flown vessel's flight for this " +
                    $"slot ended at a separation this session authored (no terminal on the " +
                    $"parent by recorder contract); it replaces the old stretch");
            }
            else if (sessionWalk?.Tip != null && !ReferenceEquals(sessionWalk.Tip, provisional))
            {
                ParsekLog.Info(Tag,
                    $"AppendRelations outcome=validated-through-vessel-walk " +
                    $"provisional={provisional.RecordingId ?? "<no-id>"} " +
                    $"sess={marker.SessionId ?? "<no-id>"} " +
                    $"{DescribeSessionWalk(sessionWalk)} -- the re-flown vessel continued past " +
                    $"the provisional's own end; its ending is read on the walked tip");
            }

            HashSet<string> extraSkip = null;
            if (extraSelfSkipRecordingIds != null && extraSelfSkipRecordingIds.Count > 0)
            {
                extraSkip = new HashSet<string>(StringComparer.Ordinal);
                foreach (var id in extraSelfSkipRecordingIds)
                {
                    if (!string.IsNullOrEmpty(id))
                        extraSkip.Add(id);
                }
            }

            // Pre-rewind carve-out filter (see IsPreRewindCarveOut). Two
            // cases share this filter:
            //   1. Pre-rewind debris (PR #858): debris recordings that
            //      physically separated before the rewind point are
            //      independent vessel histories that the re-fly does not
            //      redo.
            //   2. Pre-rewind chain head (Task A4, dormant until the
            //      split orchestrator lands): the HEAD half of an origin
            //      recording that was split at the rewind UT. HEAD covers
            //      the launch portion (kept visible), TIP covers the
            //      post-rewind portion (becomes the new supersede target).
            // Both are excluded from the supersede write-set AND from the
            // returned subtree so the downstream tombstone scan
            // (CommitSupersedeForTesting / MergeJournalOrchestrator route this return
            // value into CommitTombstones) leaves their attributed ledger
            // actions alone too. The session-suppressed closure walk itself
            // is intentionally unchanged: closure inclusion still drives
            // PR #858's render carve-out and PR #860's watch-mode /
            // map-presence scoping while the active session is live; the
            // write-set filter is the commit-time policy decision.
            var preRewindCarveOutIds = new HashSet<string>(StringComparer.Ordinal);
            // The same filter the design section 2.12 retire set and the journal's
            // RebuildSubtree apply, so the gate, the merge and the resume read one set.
            var carveOutFilter = new PreRewindCarveOutFilter(marker);

            int added = 0;
            int skippedExisting = 0;
            int skippedSelfLink = 0;
            int skippedExtraSelfLink = 0;
            int skippedPreRewindCarveOut = 0;
            var supersededNow = new List<Recording>();
            if (subtree != null)
            {
                foreach (string oldId in subtree)
                {
                    if (string.IsNullOrEmpty(oldId)) continue;
                    // In-place continuation guard: when the marker's
                    // OriginChildRecordingId == ActiveReFlyRecordingId, the
                    // subtree closure includes the origin itself, which is
                    // also the provisional. A row where old==new would form
                    // a 1-node cycle that poisons EffectiveRecordingId
                    // (`cycle detected` WARN every lookup) and pin the
                    // recording invisible to ERS. Skip the trivial self-link
                    // so callers (in particular the in-place-continuation
                    // branch of MergeDialog.TryCommitReFlySupersede) can
                    // safely invoke AppendRelations to write rows for the
                    // sibling/parent recordings without producing the cycle.
                    if (string.Equals(oldId, newRecordingId, StringComparison.Ordinal))
                    {
                        skippedSelfLink++;
                        ParsekLog.Verbose(Tag,
                            $"AppendRelations: skip self-link old={oldId} new={newRecordingId} " +
                            $"(in-place continuation; origin == provisional)");
                        continue;
                    }
                    // Optimizer-split chain-head guard: when the in-place
                    // provisional was split into HEAD + TIP, the caller
                    // passes the TIP as `provisional` so validation passes,
                    // and adds the HEAD's id here. Filter the closure entry
                    // for HEAD so HEAD does not end up with a row pointing
                    // at TIP — both halves of the in-place chain are part
                    // of the new flight; superseding either silently
                    // collapses ERS via EffectiveRecordingId redirect.
                    if (extraSkip != null && extraSkip.Contains(oldId))
                    {
                        skippedExtraSelfLink++;
                        ParsekLog.Verbose(Tag,
                            $"AppendRelations: skip extra-self-link old={oldId} new={newRecordingId} " +
                            $"(in-place continuation chain-head; tip is the supersede target)");
                        continue;
                    }
                    if (RelationExists(scenario.RecordingSupersedes, oldId, newRecordingId))
                    {
                        skippedExisting++;
                        ParsekLog.Verbose(Tag,
                            $"CommitSupersedeForTesting: skip existing relation old={oldId} new={newRecordingId}");
                        continue;
                    }
                    // Pre-rewind carve-out is filtered LAST so the existing
                    // skip-counter contracts (self-link / extra-self-link /
                    // existing-relation) keep their meaning. A closure id not
                    // in `CommittedRecordings` (defensive, the closure walk
                    // builds itself from the same store) is never carved out
                    // and falls through to row-write, the pre-fix default.
                    Recording rec;
                    PreRewindCarveOutReason carveOutReason;
                    if (carveOutFilter.IsCarvedOut(oldId, out rec, out carveOutReason))
                    {
                        skippedPreRewindCarveOut++;
                        preRewindCarveOutIds.Add(oldId);
                        ParsekLog.Verbose(Tag,
                            $"AppendRelations: skip pre-rewind {carveOutReason} old={oldId} new={newRecordingId} " +
                            $"(startUT={rec.StartUT.ToString("R", ic)} endUT={rec.EndUT.ToString("R", ic)} " +
                            $"rewindUT={marker.RewindPointUT.ToString("R", ic)} " +
                            $"debrisParent={rec.ParentAnchorRecordingId ?? "<null>"})");
                        continue;
                    }

                    // Bug fix-refly-abandon-and-fork-persist §Bug1 tertiary
                    // row-write guard: a NotCommitted recording is by contract
                    // a session-provisional that has not yet been committed; it
                    // must never appear as `oldRecordingId` in a supersede row.
                    // The closure-walk guards in EffectiveState already prevent
                    // the enqueue, so reaching this row-write site implies a
                    // synthetic / future caller bypassed those. Mirror
                    // ValidateSupersedeTarget's #if DEBUG / release split so
                    // a developer build crashes loudly while a shipped release
                    // warn-and-skips a single bad row.
                    if (rec != null && rec.MergeState == MergeState.NotCommitted)
                    {
                        string invariantMsg =
                            $"AppendRelations: refusing row old={oldId} new={newRecordingId} " +
                            $"because old is NotCommitted (sess={rec.CreatingSessionId ?? "<none>"} " +
                            $"rp={rec.ProvisionalForRpId ?? "<none>"}); data-model " +
                            $"invariant violated upstream — investigate";
#if DEBUG
                        throw new InvalidOperationException(invariantMsg);
#else
                        ParsekLog.Warn(Tag, invariantMsg);
                        continue;
#endif
                    }

                    var rel = new RecordingSupersedeRelation
                    {
                        RelationId = "rsr_" + Guid.NewGuid().ToString("N"),
                        OldRecordingId = oldId,
                        NewRecordingId = newRecordingId,
                        UT = ut,
                        CreatedRealTime = nowIso,
                    };
                    scenario.RecordingSupersedes.Add(rel);
                    added++;
                    if (rec != null) supersededNow.Add(rec);
                    ParsekLog.Info(Tag,
                        $"rel={rel.RelationId} old={rel.OldRecordingId} new={rel.NewRecordingId}");
                }
            }

            ParsekLog.Info(Tag,
                $"Added {added.ToString(ic)} supersede relations for subtree rooted at {closureRoot ?? "<none>"} " +
                $"(origin={originId ?? "<none>"} subtreeCount={subtreeCount.ToString(ic)} " +
                $"skippedExisting={skippedExisting.ToString(ic)} " +
                $"skippedSelfLink={skippedSelfLink.ToString(ic)} " +
                $"skippedExtraSelfLink={skippedExtraSelfLink.ToString(ic)} " +
                $"skippedPreRewindCarveOut={skippedPreRewindCarveOut.ToString(ic)})");

            // Version 4 (design 5.3): no pass judges a superseded row again, so its pending flag
            // and commit marker are cleared here.
            int v4Cleared = SplitRuleV4.ClearOnSupersede(supersededNow);
            if (v4Cleared > 0)
                ParsekLog.Verbose(Tag,
                    $"Split rules v4: cleared pending on {v4Cleared.ToString(ic)} superseded row(s)");

            // Filter pre-rewind carve-out ids out of the returned subtree so
            // the downstream tombstone scope (CommitTombstones) leaves ledger
            // actions attributed to those recordings alone. The closure
            // itself remains unfiltered.
            if (preRewindCarveOutIds.Count == 0)
                return subtree ?? new List<string>();
            var filtered = new List<string>(subtree.Count - preRewindCarveOutIds.Count);
            foreach (var id in subtree)
                if (!preRewindCarveOutIds.Contains(id))
                    filtered.Add(id);
            return filtered;
        }

        /// <summary>
        /// Generalized pre-rewind carve-out predicate used by
        /// <see cref="AppendRelations"/>. Returns true when
        /// <paramref name="rec"/> must be excluded from the supersede
        /// write-set (and from the subtree fed to
        /// <c>CommitTombstones</c>). Two cases share this filter:
        ///
        /// <list type="bullet">
        /// <item><description>
        /// <b>Pre-rewind debris</b> (PR #858): a debris recording whose
        /// <see cref="Recording.StartUT"/> lies strictly before
        /// <see cref="ComputePreRewindCutoff"/> = <c>rewindUT - epsilon</c>.
        /// Such debris physically separated before the rewind point and
        /// represents an independent vessel history the re-fly does not
        /// redo. Requires a non-null
        /// <see cref="Recording.ParentAnchorRecordingId"/>: legacy v11
        /// debris loaded without the v12 ownership link follows the
        /// unfiltered legacy path.
        /// </description></item>
        /// <item><description>
        /// <b>Pre-rewind chain head</b> (Task A4, dormant until the split
        /// orchestrator lands): a non-debris recording whose
        /// <see cref="Recording.EndUT"/> falls at or just past
        /// <c>marker.RewindPointUT + epsilon</c>. After
        /// <c>SplitOriginAtRewindUT</c> splits an origin recording at the
        /// rewind UT, the HEAD half has <c>EndUT == rewindUT</c> exactly;
        /// this case carves HEAD out of the closure so only the TIP half
        /// (and the subtree below it) receives supersede rows. The two
        /// predicates are <b>not</b> symmetric: debris tests the lower
        /// boundary (<c>StartUT &lt; rewindUT - epsilon</c>) while
        /// chain-head tests the upper boundary
        /// (<c>EndUT &lt;= rewindUT + epsilon</c>). Using
        /// <see cref="ComputePreRewindCutoff"/> for the chain-head test
        /// would fail HEAD's <c>EndUT == rewindUT</c> by exactly one
        /// epsilon and reintroduce the very bug Task A1-A8 exists to fix;
        /// the asymmetric inline cutoff is deliberate.
        /// </description></item>
        /// </list>
        ///
        /// <para>The debris case is checked first. A debris recording that
        /// also happens to satisfy the chain-head predicate is therefore
        /// reported with
        /// <see cref="PreRewindCarveOutReason.PreRewindDebris"/>.</para>
        ///
        /// <para>Closure semantics (PR #858 render carve-out and PR #860
        /// watch-mode / map-presence scoping) are unaffected — carved-out
        /// recordings stay in
        /// <see cref="EffectiveState.ComputeSessionSuppressedSubtree"/>
        /// during the active re-fly session, and only the supersede
        /// write-set is filtered at commit time.</para>
        ///
        /// <para>The carve-out filter walks <c>ChainIndex</c>,
        /// <c>RecordingSupersedeRelation</c>s, and debris parent
        /// relationships only. It does NOT read <c>TrackSection</c> fields,
        /// so the re-fly provisional anchor edge introduced by
        /// <c>ReFlyAnchorSelection</c> (which writes
        /// <c>TrackSection.anchorRecordingId</c> on the provisional's
        /// Relative sections) is invisible to this filter and cannot
        /// reclassify the provisional's parent recording. Covered by
        /// <c>SupersedeCommitTests.IsPreRewindCarveOut_ProvisionalAnchoredOnSupersedeTarget_DoesNotCarveOutParent</c>.</para>
        /// </summary>
        internal static bool IsPreRewindCarveOut(
            Recording rec, ReFlySessionMarker marker,
            out PreRewindCarveOutReason reason)
        {
            return IsPreRewindCarveOut(rec, marker, preResolvedTip: null, out reason);
        }

        /// <summary>
        /// Hot-loop overload of <see cref="IsPreRewindCarveOut(Recording, ReFlySessionMarker, out PreRewindCarveOutReason)"/>
        /// taking a pre-resolved TIP recording so the chain-head case skips its
        /// per-call O(N) <see cref="RecordingStore.CommittedRecordings"/>
        /// linear scan. The TIP id is read from
        /// <see cref="ReFlySessionMarker.SupersedeTargetId"/> and is the
        /// same value across every iteration of <see cref="AppendRelations"/>'s
        /// subtree loop and
        /// <see cref="MergeJournalOrchestrator"/>'s <c>RebuildSubtree</c> loop,
        /// so callers hoist the resolution once. Pass <c>null</c> to fall back
        /// to the internal lookup (single-shot callers, tests, the
        /// <see cref="IsPreRewindDebrisForTesting"/> wrapper).
        /// </summary>
        internal static bool IsPreRewindCarveOut(
            Recording rec, ReFlySessionMarker marker,
            Recording preResolvedTip,
            out PreRewindCarveOutReason reason)
        {
            reason = PreRewindCarveOutReason.None;
            if (rec == null || marker == null) return false;

            // Debris case (PR #858). Uses ComputePreRewindCutoff
            // = rewindUT - epsilon (StartUT < cutoff means "started
            // strictly before the rewind"; the epsilon absorbs
            // sampler jitter forward of the rewind point).
            //
            // Pass 7 review: read bounds from sampled content (not
            // `Recording.StartUT`'s ExplicitStartUT-blended view). Debris
            // recordings frequently carry `ExplicitStartUT` set to the
            // parent's branchUT (the logical/intended start), which can be
            // strictly earlier than the debris's first sampled Point. The
            // blended view would falsely classify post-rewind debris as
            // pre-rewind and escape the supersede write-set. The
            // `TryGetActualTrajectoryBounds` short-circuit also closes the
            // empty-recording case: a recording with no sampled content
            // has no launch portion to protect, so the predicate
            // unconditionally fails — see the
            // `IsPreRewindCarveOut_NoActualTrajectoryBounds_NotCarvedOut`
            // regression test in `SupersedeCommitTests.cs`.
            // KEEP both conjuncts (`rec.IsDebris` and `ParentAnchorRecordingId != null`):
            // this branch is intentionally scoped to genuine debris. Controlled-decoupled
            // children (extension of the parent-anchor contract) carry
            // ParentAnchorRecordingId but have IsDebris=false and must NOT be carved
            // out via this branch - they would lose their re-fly visibility. They go
            // through the chain-head carve-out branch below (which gates on
            // `!rec.IsDebris`) instead.
            double debrisCutoff = ComputePreRewindCutoff(marker);
            if (!double.IsNaN(debrisCutoff)
                && rec.IsDebris
                && !string.IsNullOrEmpty(rec.ParentAnchorRecordingId)
                && rec.TryGetActualTrajectoryBounds(out double recActualStart, out _)
                && recActualStart < debrisCutoff)
            {
                reason = PreRewindCarveOutReason.PreRewindDebris;
                return true;
            }

            // Chain-head case (Task A4, retargeted to chain-shape match in
            // Pass 4 after the id-match form regressed nested Re-Fly).
            //
            // Required for the carve-out to fire:
            //   1. Non-debris (the debris case above handles the lower
            //      boundary).
            //   2. rec.EndUT <= rewindUT + epsilon (upper-boundary cutoff —
            //      HEAD's EndUT is exactly rewindUT after the split).
            //   3. marker.SupersedeTargetId is set (after the split, this
            //      names TIP). NaN/empty disables this case.
            //   4. rec shares TIP's ChainId + ChainBranch.
            //   5. rec.ChainIndex < TIP.ChainIndex.
            //
            // Why chain-shape and NOT marker.OriginChildRecordingId:
            // OriginChildRecordingId is the SLOT'S stable origin id, set when
            // the slot was first created. For the first Re-Fly the slot's
            // origin and the split's HEAD happen to share the id (origin
            // becomes HEAD in place). For the SECOND Re-Fly on the same
            // slot, the marker still carries the slot's original
            // OriginChildRecordingId (= HEAD₁.id), but the split this pass
            // operates on starts at fork₁ (= HEAD₂). HEAD₂.RecordingId is
            // fork₁.id, not HEAD₁.id, so the id-match form failed to fire
            // and HEAD₂ silently got a supersede row → fork₁'s launch
            // portion vanished from the timeline. That's the bug class this
            // PR was created to fix — re-introduced by the over-tightening
            // attempt before Pass 4 corrected the predicate.
            //
            // Chain-shape derives correctly from split-time invariants: every
            // split the splitter produces creates HEAD/TIP as chain siblings
            // sharing a ChainId, with HEAD at the lower index. Pre-existing
            // chain members at lower ChainIndex (e.g. env-class siblings
            // from a prior optimizer split) also satisfy the predicate —
            // they're correctly carved out as part of the same pre-rewind
            // history.
            //
            // Unrelated closure entries (EVA recordings, fairing jettisons,
            // PID peers, BP-children of unrelated recordings) live on
            // different ChainIds and are correctly NOT carved out.
            //
            // Epsilon sign is OPPOSITE the debris case (lower boundary):
            // debris tests StartUT < rewindUT - epsilon; chain-head tests
            // EndUT <= rewindUT + epsilon. Do not unify via
            // ComputePreRewindCutoff — re-introducing the symmetry would
            // fail HEAD's EndUT == rewindUT by exactly one epsilon.
            double headCutoff =
                !double.IsNaN(marker.RewindPointUT) && marker.RewindPointUT > 0.0
                    ? marker.RewindPointUT + EffectiveState.PidPeerStartUtEpsilonSeconds
                    : double.NaN;
            // Pass 7 review: read EndUT from sampled content for the same
            // reason as the debris case above — blended `Recording.EndUT`
            // can carry a stale `ExplicitEndUT` (post-rewind value on a
            // recording whose actual data stops before the rewind) and
            // would erroneously keep the recording visible. The
            // `TryGetActualTrajectoryBounds` predicate also unconditionally
            // fails for a recording with no sampled content (the bug
            // class this PR exists to close at the consumer side too: a
            // post-split empty HEAD whose `EndUT=0` would otherwise
            // tautologically satisfy `EndUT <= rewindUT + epsilon`).
            if (!double.IsNaN(headCutoff)
                && !rec.IsDebris
                && !string.IsNullOrEmpty(marker.SupersedeTargetId)
                && !string.IsNullOrEmpty(rec.ChainId)
                && rec.TryGetActualTrajectoryBounds(out _, out double recActualEnd)
                && recActualEnd <= headCutoff)
            {
                Recording tip = preResolvedTip
                    ?? FindCommittedRecordingByIdForCarveOut(marker.SupersedeTargetId);
                if (tip != null
                    && !string.IsNullOrEmpty(tip.ChainId)
                    && string.Equals(rec.ChainId, tip.ChainId, StringComparison.Ordinal)
                    && rec.ChainBranch == tip.ChainBranch
                    && rec.ChainIndex < tip.ChainIndex)
                {
                    reason = PreRewindCarveOutReason.PreRewindChainHead;
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// The pre-rewind carve-out (<see cref="IsPreRewindCarveOut(Recording, ReFlySessionMarker, Recording, out PreRewindCarveOutReason)"/>)
        /// over the ids of one closure walk, resolving each id against
        /// <see cref="RecordingStore.CommittedRecordings"/> (first entry wins) and the
        /// marker's supersede target once. One instance per walk. Shared by
        /// <see cref="AppendRelations(ReFlySessionMarker, Recording, ParsekScenario, IReadOnlyCollection{string})"/>
        /// (whose returned subtree is what <see cref="CommitTombstones"/> retires), the merge
        /// journal's tombstone-resume rebuild, and the design section 2.12 retire set
        /// (<see cref="ComputeRetireClosure"/>, <see cref="BuildMergeRetireSet"/>), so the
        /// value gate, the dominance check and the merge read one set. An id that is not a
        /// committed recording is never carved out.
        /// </summary>
        internal sealed class PreRewindCarveOutFilter
        {
            private readonly ReFlySessionMarker marker;
            private Dictionary<string, Recording> recById;
            private Recording tip;

            internal PreRewindCarveOutFilter(ReFlySessionMarker marker)
            {
                this.marker = marker;
            }

            internal bool IsCarvedOut(string recordingId, out Recording rec,
                out PreRewindCarveOutReason reason)
            {
                rec = null;
                reason = PreRewindCarveOutReason.None;
                if (marker == null || string.IsNullOrEmpty(recordingId))
                    return false;
                if (recById == null)
                {
                    recById = BuildCommittedRecordingIndex();
                    if (!string.IsNullOrEmpty(marker.SupersedeTargetId))
                        recById.TryGetValue(marker.SupersedeTargetId, out tip);
                }
                return recById.TryGetValue(recordingId, out rec)
                    && IsPreRewindCarveOut(rec, marker, tip, out reason);
            }
        }

        /// <summary>
        /// <paramref name="ids"/> minus the pre-rewind carve-outs of
        /// <paramref name="marker"/> (<see cref="PreRewindCarveOutFilter"/>), in input order;
        /// <paramref name="carvedOut"/> counts the ids removed. Null or empty ids are dropped.
        /// </summary>
        internal static List<string> RemovePreRewindCarveOuts(
            IEnumerable<string> ids, ReFlySessionMarker marker, out int carvedOut)
        {
            carvedOut = 0;
            var kept = new List<string>();
            if (ids == null) return kept;
            var filter = new PreRewindCarveOutFilter(marker);
            foreach (string id in ids)
            {
                if (string.IsNullOrEmpty(id)) continue;
                Recording rec;
                PreRewindCarveOutReason reason;
                if (filter.IsCarvedOut(id, out rec, out reason))
                {
                    carvedOut++;
                    continue;
                }
                kept.Add(id);
            }
            return kept;
        }

        /// <summary>
        /// Linear-scan lookup of a recording by id from
        /// <see cref="RecordingStore.CommittedRecordings"/>, used by
        /// <see cref="IsPreRewindCarveOut"/>'s chain-head case to resolve TIP
        /// from <see cref="ReFlySessionMarker.SupersedeTargetId"/>. Kept
        /// private to this file so the lookup is a single small helper rather
        /// than another index-builder API. AppendRelations already builds its
        /// own id index for the closure-walk loop; for the typical subtree
        /// size (~10 entries) the O(N) lookup per IsPreRewindCarveOut call
        /// adds negligible cost. Returns null when not found or when the
        /// store is empty.
        /// </summary>
        private static Recording FindCommittedRecordingByIdForCarveOut(string recordingId)
        {
            if (string.IsNullOrEmpty(recordingId)) return null;
            var src = RecordingStore.CommittedRecordings;
            if (src == null) return null;
            for (int i = 0; i < src.Count; i++)
            {
                var rec = src[i];
                if (rec == null) continue;
                if (string.Equals(rec.RecordingId, recordingId, StringComparison.Ordinal))
                    return rec;
            }
            return null;
        }

        /// <summary>
        /// Backward-compatibility wrapper around
        /// <see cref="IsPreRewindCarveOut"/>. Returns true only for the
        /// debris case (matching the pre-Task-A3 contract). The
        /// load-bearing logic lives in
        /// <see cref="IsPreRewindCarveOut"/>; this TEST-ONLY wrapper (no production
        /// caller, todo GUI-D8) is the predicate the in-game tests read at
        /// <c>InGameTests/MergeCrashedReFlyCreatesCPSupersedeTest.cs</c>
        /// and <c>InGameTests/MergeLandedReFlyCreatesImmutableSupersedeTest.cs</c>.
        /// </summary>
        internal static bool IsPreRewindDebrisForTesting(Recording rec, ReFlySessionMarker marker)
        {
            return IsPreRewindCarveOut(rec, marker, out var reason)
                && reason == PreRewindCarveOutReason.PreRewindDebris;
        }

        /// <summary>
        /// Computes the cutoff UT below which a debris recording is treated
        /// as pre-rewind by the debris case of <see cref="IsPreRewindCarveOut"/>
        /// (and by its <see cref="IsPreRewindDebrisForTesting"/> back-compat wrapper).
        /// Prefers <see cref="ReFlySessionMarker.RewindPointUT"/> (added in
        /// PR #858 as the stable, drift-immune <c>rp.UT</c> capture — see
        /// <c>RewindInvoker.AtomicMarkerWrite</c>) and falls back to
        /// <see cref="ReFlySessionMarker.InvokedUT"/> for legacy markers
        /// persisted before the field shipped. Both branches subtract
        /// <see cref="EffectiveState.PidPeerStartUtEpsilonSeconds"/> to
        /// absorb sampler-stamped float rounding on
        /// <see cref="Recording.StartUT"/> — same epsilon and rationale as
        /// <see cref="EffectiveState.EnqueuePidPeerSiblings"/>. Returns
        /// <c>double.NaN</c> only when neither field carries a usable
        /// (non-NaN, strictly positive) value; callers must treat NaN as
        /// "no cutoff available" and fall back to legacy behavior.
        ///
        /// <para>Note the asymmetric epsilon sign between cases of
        /// <see cref="IsPreRewindCarveOut"/>: the debris case calls
        /// <c>ComputePreRewindCutoff</c> for a LOWER-boundary cutoff
        /// (<c>rewindUT - epsilon</c>); the chain-head case uses its own
        /// inline UPPER-boundary cutoff (<c>rewindUT + epsilon</c>). Do
        /// not "unify" the two via this helper — re-introducing the
        /// epsilon sign symmetry would fail HEAD's <c>EndUT == rewindUT</c>
        /// by exactly one epsilon and reopen the bug Task A1-A8 exists to
        /// fix.</para>
        /// </summary>
        internal static double ComputePreRewindCutoff(ReFlySessionMarker marker)
        {
            if (marker == null) return double.NaN;
            if (!double.IsNaN(marker.RewindPointUT) && marker.RewindPointUT > 0.0)
                return marker.RewindPointUT - EffectiveState.PidPeerStartUtEpsilonSeconds;
            if (!double.IsNaN(marker.InvokedUT) && marker.InvokedUT > 0.0)
                return marker.InvokedUT - EffectiveState.PidPeerStartUtEpsilonSeconds;
            return double.NaN;
        }

        /// <summary>
        /// TOMBSTONE-SCOPE-HAS-NO-UT-GUARD: the cutoff UT below which a ledger
        /// action attributed to the supersede subtree is treated as pre-rewind and
        /// kept by <see cref="CommitTombstones"/>. Same field preference as
        /// <see cref="ComputePreRewindCutoff"/> (<see cref="ReFlySessionMarker.RewindPointUT"/>
        /// first, <see cref="ReFlySessionMarker.InvokedUT"/> for legacy markers,
        /// <c>NaN</c> when neither is usable) but deliberately WITHOUT the
        /// <see cref="EffectiveState.PidPeerStartUtEpsilonSeconds"/> bias.
        ///
        /// <para>
        /// The epsilon is omitted because this cutoff must agree bit-for-bit with
        /// <c>RecordingTreeSplitter</c>'s step-2.9 retag (<c>a.UT &gt;= rewindUT</c>
        /// moves to TIP, everything earlier stays on the kept HEAD), which is the
        /// same seam viewed from the other side. <see cref="ComputePreRewindCutoff"/>
        /// biases a recording's sampled StartUT, where sampler jitter is real; a
        /// ledger action's UT is stamped from the same clock the rewind point
        /// captured, so no jitter allowance is warranted and one would silently
        /// tombstone rows the splitter kept.
        /// </para>
        ///
        /// <para>
        /// The mirror is EXACT only on the <c>RewindPointUT</c> branch. The splitter
        /// reads that field alone and does not split at all when it is NaN, while this
        /// cutoff falls back to <see cref="ReFlySessionMarker.InvokedUT"/> for a legacy
        /// marker that never persisted one. On that branch the two differ by the time
        /// elapsed between the RP capture and the Re-Fly click (seconds, and
        /// <c>InvokedUT &gt;= RewindPointUT</c>), so the guard keeps slightly MORE than
        /// the splitter would have retagged — the safe direction, on a marker
        /// population the splitter does not act on anyway.
        /// </para>
        /// </summary>
        internal static double ComputeTombstoneRewindCutoffUT(ReFlySessionMarker marker)
        {
            if (marker == null) return double.NaN;
            if (!double.IsNaN(marker.RewindPointUT) && marker.RewindPointUT > 0.0)
                return marker.RewindPointUT;
            if (!double.IsNaN(marker.InvokedUT) && marker.InvokedUT > 0.0)
                return marker.InvokedUT;
            return double.NaN;
        }

        private static Dictionary<string, Recording> BuildCommittedRecordingIndex()
        {
            var index = new Dictionary<string, Recording>(StringComparer.Ordinal);
            var recordings = RecordingStore.CommittedRecordings;
            if (recordings == null) return index;
            for (int i = 0; i < recordings.Count; i++)
            {
                var rec = recordings[i];
                if (rec == null || string.IsNullOrEmpty(rec.RecordingId)) continue;
                // Tolerate duplicate ids (defensive: stale store entries).
                // First-wins here vs. EffectiveState.ComputeSubtreeClosureInternal's
                // last-wins (`recById[id] = r`) is a cosmetic divergence — duplicate
                // ids in CommittedRecordings are pathological and either policy
                // resolves to "some entry"; we just need a stable Recording reference
                // to feed IsPreRewindDebrisForTesting.
                if (!index.ContainsKey(rec.RecordingId))
                    index.Add(rec.RecordingId, rec);
            }
            return index;
        }

        /// <summary>
        /// Phase 10 decomposed helper (design §6.6 steps 2, 5, 6, 11): flip
        /// <paramref name="provisional"/>.<see cref="Recording.MergeState"/>
        /// to <see cref="MergeState.Immutable"/> or
        /// <see cref="MergeState.CommittedProvisional"/> based on terminal
        /// kind, clear the transient <see cref="Recording.SupersedeTargetId"/>,
        /// bump supersede state version so the ERS cache invalidates, and
        /// (unless <paramref name="preserveMarker"/> is set) clear
        /// <see cref="ParsekScenario.ActiveReFlySessionMarker"/>.
        ///
        /// <para>
        /// <paramref name="preserveMarker"/> is set by
        /// <see cref="MergeJournalOrchestrator.RunMerge"/> so the marker
        /// clear is deferred until AFTER Durable Save #1 (design §6.6
        /// step 11). Legacy <see cref="CommitSupersedeForTesting"/> keeps the original
        /// synchronous behavior with <paramref name="preserveMarker"/> =
        /// <c>false</c>.
        /// </para>
        ///
        /// <para>
        /// <paramref name="onLoadContext"/> (route-timeline events): set by
        /// <see cref="MergeJournalOrchestrator.RunFinisher"/>, which re-drives
        /// this flip FROM <see cref="ParsekScenario.OnLoad"/> after a crash -
        /// that path must never write route auto-pause/resume events (on
        /// the scene-change branch Planetarium can report a stale nonzero UT
        /// during OnLoad; on the cold branch UT is 0). The finisher's flips
        /// therefore stay SILENT: a route flip driven by the recovered merge
        /// leaves no marker row. That lost-marker residual is repaired by the
        /// revalidation catch-up net (<c>RouteStore.AutoResumeCatchUpReason</c>)
        /// on the next live pass. The live callers (<see cref="CommitSupersedeForTesting"/>,
        /// <see cref="MergeJournalOrchestrator.RunMerge"/>) leave it false and
        /// emit through <see cref="ParsekScenario.BumpSupersedeStateVersionLive"/>,
        /// whose own OnLoad-in-progress guard is the second net.
        /// </para>
        /// </summary>
        internal static void FlipMergeStateAndClearTransient(
            ReFlySessionMarker marker, Recording provisional, ParsekScenario scenario,
            bool preserveMarker, bool onLoadContext = false)
        {
            if (marker == null || provisional == null
                || object.ReferenceEquals(null, scenario)) return;

            MergeStateClassification classification =
                ClassifyMergeStateOrThrow(
                    marker, provisional, scenario, logFallback: true,
                    isPrediction: false);

            // An attempt that recorded nothing replaces nothing (AppendRelations refuses it), so the
            // slot still holds the flight it held before and the player's chance to fly it stays.
            if (classification.AutoSealSlot
                && !SlotHoldsAttempt(classification.Slot, provisional, scenario, out string slotTipId))
            {
                classification.AutoSealSlot = false;
                ParsekLog.Info(Tag,
                    $"Auto-seal skipped slot={classification.SlotListIndex.ToString(CultureInfo.InvariantCulture)} " +
                    $"rec={provisional.RecordingId ?? "<no-id>"} rp={classification.RewindPointId ?? "<no-rp>"} " +
                    $"slotTip={slotTipId} reason={classification.AutoSealReason ?? "<none>"}: " +
                    "the attempt replaced nothing");
            }

            provisional.MergeState = classification.NewState;
            // Open/closed is read from the slot's WALKED tip (the same recording
            // CommitTree's Site A demotes, Seal / Stash flip and the reaper read). When
            // the session went EVA / switched, that tip is a continuation the recorder
            // created with the default Immutable, so it must carry the verdict too - or
            // a crashed re-fly would read sealed, and a stable one left open by a Site A
            // tip promotion would never seal.
            ApplyMergeStateToSessionVesselTip(provisional, classification.NewState);
            // Re-Fly provisionals are created with PlaybackEnabled=false in
            // RewindInvoker.BuildProvisionalRecording so the in-flight session
            // does not also play the attempt back as a ghost. After merge, the
            // attempt is committed timeline data and must replay normally —
            // restore the default-on flag so the recording is visible during
            // any future Re-Fly of a sibling slot. Without this flip the
            // first Re-Fly's recording sits at PlaybackEnabled=false forever
            // (ghost playback skip reason=playback-disabled), and the second
            // Re-Fly of an adjacent vessel does not see it as a ghost.
            bool restoredPlayback = false;
            if (!provisional.PlaybackEnabled)
            {
                provisional.PlaybackEnabled = true;
                restoredPlayback = true;
            }
            ApplyAutoSealAfterSafetyClose(classification, provisional, scenario);

            string priorTarget = provisional.SupersedeTargetId;
            provisional.SupersedeTargetId = null;

            // Route-timeline events: on the live merge paths (player-driven
            // commit via CommitSupersedeForTesting / RunMerge) emit auto-pause /
            // auto-resume markers for any route whose sources this supersede
            // just retired or restored; the Live helper's OnLoad-in-progress
            // guard plus the explicit onLoadContext flag (RunFinisher re-drives
            // this flip FROM OnLoad after a crash) keep every load-context
            // execution silent. A finisher-silenced flip is repaired by the
            // catch-up net on the next live pass.
            if (onLoadContext)
                scenario.BumpSupersedeStateVersion();
            else
                scenario.BumpSupersedeStateVersionLive();
            if (restoredPlayback)
            {
                ParsekLog.Verbose(Tag,
                    $"FlipMergeStateAndClearTransient: restored PlaybackEnabled=true on " +
                    $"provisional={provisional.RecordingId ?? "<no-id>"} (was suppressed during recording)");
            }

            // Mid-session route revalidation is now driven by the central
            // seam inside ParsekScenario.BumpSupersedeStateVersion above:
            // every ERS-invalidating bump implicitly calls
            // RouteStore.RevalidateSources("SupersedeStateVersion-bump"),
            // covering this path plus the ~12 other bump sites identified in
            // PR #875's P2-1 review. No explicit RevalidateSources call here.

            ParsekLog.Info(Tag,
                $"provisional={provisional.RecordingId ?? "<no-id>"} mergeState={classification.NewState} terminalKind={classification.Kind} " +
                $"qualifies={classification.ClassifierQualifies} " +
                $"slot={(classification.ClassifierResolvedSlot ? classification.SlotListIndex.ToString(System.Globalization.CultureInfo.InvariantCulture) : "<none>")} " +
                $"rp={(classification.ClassifierResolvedSlot ? classification.RewindPointId ?? "<no-rp>" : "<none>")} " +
                $"focusSlot={(classification.ClassifierResolvedSlot ? classification.FocusSlotIndex.ToString(System.Globalization.CultureInfo.InvariantCulture) : "<none>")} " +
                $"focusSlotOverride={(classification.ClassifierResolvedSlot ? classification.SlotListIndex.ToString(System.Globalization.CultureInfo.InvariantCulture) : "<none>")} " +
                $"classifierReason={classification.ClassifierReason ?? "<none>"} " +
                $"autoSeal={classification.AutoSealSlot} " +
                $"autoSealReason={classification.AutoSealReason ?? "<none>"} " +
                $"priorTarget={priorTarget ?? "<none>"}");

            if (preserveMarker) return;

            string sessionId = marker.SessionId;
            CommitSkippedRecoveriesOnMerge(marker, "SupersedeCommit:merged");
            ParsekScenario.KeepSessionTreeReplaying(marker, provisional, duringLoad: false, sessionEnd: "merged");
            scenario.ClearActiveReFlySessionMarker("marker-cleared");
            // The prune's hand-over slot is session-scoped state, so it dies with
            // the marker (dropped by ClearActiveReFlySessionMarker above - the
            // pairing is central now). The S4.1 shape reaches here WITH a live note
            // (the prune retired the provisional, but it was still in the flat
            // committed list so this normal route resolved it and never consumed
            // the note), and a note outliving its own session is exactly the
            // stale-adoption hazard TryTake's session gate cannot see across an F9
            // that re-arms the same SessionId.
            scenario.BumpSupersedeStateVersion();
            // Drop any forced CanRevertToPostInit override now that the
            // session is committed. Normally this commit happens at scene
            // exit (KSC), so it's a no-op there; defensive against any future
            // call site that commits while still in flight.
            ReFlyRevertButtonGate.Apply("SupersedeCommit:marker-cleared");

            // Drop any captured pre-Re-Fly anchor snapshots now that the
            // session is committed. The snapshot was only needed to feed
            // resolver paths while the fork was being
            // populated; post-merge the fork's own data is final.
            ClearPreReFlyAnchorSnapshotsForSession(sessionId);

            ParsekLog.Info(SessionTag,
                $"End reason=merged sess={sessionId ?? "<no-id>"} provisional={provisional.RecordingId ?? "<no-id>"}");
        }

        /// <summary>
        /// Writes the merge verdict onto the re-flown vessel's walked tip when the walk
        /// from <paramref name="provisional"/> hopped (own EVA, same-vessel Board,
        /// switch continuation). Value-write idempotent, so the journal's Finalize
        /// re-run rewrites the same state. Never touches a NotCommitted tip (a live
        /// recorder's row). Returns true when a state changed.
        /// </summary>
        internal static bool ApplyMergeStateToSessionVesselTip(
            Recording provisional, MergeState newState)
        {
            if (provisional == null) return false;
            Recording tip = EffectiveState.ResolveTerminalRecordingAcrossSwitchContinuations(
                provisional, null);
            if (tip == null || ReferenceEquals(tip, provisional)) return false;
            if (tip.MergeState == MergeState.NotCommitted)
            {
                ParsekLog.Warn(Tag,
                    $"FlipMergeStateAndClearTransient: session vessel tip rec={tip.RecordingId ?? "<no-id>"} " +
                    $"is NotCommitted (walked from provisional={provisional.RecordingId ?? "<no-id>"}); " +
                    $"leaving it for its own recorder");
                return false;
            }
            if (tip.MergeState == newState)
            {
                ParsekLog.Verbose(Tag,
                    $"FlipMergeStateAndClearTransient: session vessel tip rec={tip.RecordingId ?? "<no-id>"} " +
                    $"already {newState} (walked from provisional={provisional.RecordingId ?? "<no-id>"})");
                return false;
            }
            MergeState prior = tip.MergeState;
            tip.MergeState = newState;
            tip.MarkFilesDirty();
            ParsekLog.Info(Tag,
                $"FlipMergeStateAndClearTransient: session vessel tip rec={tip.RecordingId ?? "<no-id>"} " +
                $"mergeState {prior}->{newState} (walked from provisional={provisional.RecordingId ?? "<no-id>"}; " +
                $"the slot reads open/closed on this tip)");
            return true;
        }

        internal static int ClearPreReFlyAnchorSnapshotsForSession(string sessionId)
        {
            if (string.IsNullOrEmpty(sessionId)) return 0;
            int cleared = 0;
            var recordings = RecordingStore.CommittedRecordings;
            if (recordings != null)
            {
                for (int i = 0; i < recordings.Count; i++)
                {
                    var rec = recordings[i];
                    if (rec == null) continue;
                    if (!string.Equals(
                            rec.PreReFlyAnchorSessionId, sessionId, StringComparison.Ordinal))
                        continue;
                    rec.ClearPreReFlyAnchorTrajectory();
                    cleared++;
                }
            }
            if (cleared > 0)
            {
                ParsekLog.Verbose(Tag,
                    $"Cleared {cleared} pre-Re-Fly anchor snapshot(s) for sess={sessionId}");
            }
            return cleared;
        }

        /// <summary>
        /// Side-effect-free guard for call sites that will append supersede
        /// relations and tombstones before flipping the provisional state.
        /// Stable-leaf/EVA outcomes need a slot-aware verdict; if that lookup
        /// is impossible, fail before any durable merge mutations land.
        /// </summary>
        internal static void PreflightMergeStateClassification(
            ReFlySessionMarker marker, Recording provisional, ParsekScenario scenario)
        {
            if (marker == null || provisional == null
                || object.ReferenceEquals(null, scenario)) return;
            ClassifyMergeStateOrThrow(marker, provisional, scenario, logFallback: false);
        }

        internal static bool TryPredictReFlyMergeIsPermanent(
            ReFlySessionMarker marker,
            Recording provisional,
            ParsekScenario scenario,
            out bool isPermanent,
            out string reason)
        {
            isPermanent = false;
            reason = null;
            if (marker == null)
            {
                reason = "marker-null";
                return false;
            }
            if (provisional == null)
            {
                reason = "provisional-null";
                return false;
            }
            if (object.ReferenceEquals(null, scenario))
            {
                reason = "scenario-null";
                return false;
            }

            try
            {
                MergeStateClassification classification =
                    ClassifyMergeStateOrThrow(
                        marker, provisional, scenario, logFallback: false,
                        isPrediction: true);
                isPermanent = classification.NewState == MergeState.Immutable;
                reason = classification.ClassifierReason
                    ?? classification.Kind.ToString();
                return true;
            }
            catch (Exception ex)
            {
                reason = ex.GetType().Name;
                return false;
            }
        }

        private struct MergeStateClassification
        {
            public TerminalKind Kind;
            public MergeState NewState;
            public string ClassifierReason;
            public bool ClassifierResolvedSlot;
            public bool ClassifierQualifies;
            public int SlotListIndex;
            public string RewindPointId;
            public int FocusSlotIndex;
            public RewindPoint RewindPoint;
            public ChildSlot Slot;
            public bool AutoSealSlot;
            public string AutoSealReason;
        }

        private enum ReFlyCloseReasonKind
        {
            None,
            ClassifierClosed,
            RecordingAction,
            UnsafeClassifierReason,
            StructuralMutation,
        }

        private struct ReFlyCloseReason
        {
            public ReFlyCloseReasonKind Kind;
            public string Detail;

            public bool HasValue => Kind != ReFlyCloseReasonKind.None;

            public string ToLogString()
            {
                switch (Kind)
                {
                    case ReFlyCloseReasonKind.ClassifierClosed:
                        return "classifierClosed:" + (Detail ?? "<none>");
                    case ReFlyCloseReasonKind.RecordingAction:
                        return "recordingAction:" + (Detail ?? "<none>");
                    case ReFlyCloseReasonKind.UnsafeClassifierReason:
                        return "unsafeClassifierReason:" + (Detail ?? "<none>");
                    case ReFlyCloseReasonKind.StructuralMutation:
                        return "structuralMutation:" + (Detail ?? "<none>");
                    default:
                        return null;
                }
            }
        }

        private struct WorldActionSafetyCacheEntry
        {
            public bool HasAction;
            public string ActionSummary;
        }

        private static MergeStateClassification ClassifyMergeStateOrThrow(
            ReFlySessionMarker marker,
            Recording provisional,
            ParsekScenario scenario,
            bool logFallback,
            bool isPrediction = false)
        {
            // REFLY-QUALIFY-AND-TIP-WALKS-DISAGREE: the fallback kind reads the same
            // walked terminal as the slot-aware path below (an EVA / switch during the
            // session leaves the provisional itself without a terminal).
            Recording walkedTerminal =
                EffectiveState.ResolveTerminalRecordingAcrossSwitchContinuations(provisional, null)
                ?? provisional;
            TerminalKind kind = TerminalKindClassifier.Classify(walkedTerminal);
            var result = new MergeStateClassification
            {
                Kind = kind,
                NewState = FallbackMergeStateForTerminal(walkedTerminal?.TerminalStateValue),
                ClassifierReason = "fallback:" + kind,
                SlotListIndex = -1,
                FocusSlotIndex = -1,
            };

            RewindPoint rp;
            int slotListIndex;
            string slotRejectReason;
            if (TryResolveSlotForMergeClassification(
                    marker, provisional, scenario, out rp, out slotListIndex,
                    out slotRejectReason)
                && rp?.ChildSlots != null
                && slotListIndex >= 0
                && slotListIndex < rp.ChildSlots.Count)
            {
                var slot = rp.ChildSlots[slotListIndex];
                string classifierReason;
                // Treat the merge-time slot as the de-facto focus: the player
                // just Re-Flew this slot themselves, so a stable Orbiting /
                // SubOrbital terminal is a concluded outcome, not a "non-focus
                // unconcluded leaf" left over from background flight. Without
                // this override the classifier would compare against the
                // capture-time rp.FocusSlotIndex (whichever vessel happened to
                // be active when the RP was recorded) and keep the slot
                // re-flyable, blocking auto-seal. Natural / non-Re-Fly call
                // sites do not pass an override and continue to use the
                // static focus.
                bool classifierQualifies = UnfinishedFlightClassifier.TryQualify(
                    provisional, slot, rp, out classifierReason,
                    treeContext: null, allowNotCommitted: true,
                    focusSlotOverride: slotListIndex);

                ReFlyCloseReason closeReason;
                bool keepSlotOpen = ShouldKeepReFlySlotOpenAfterMerge(
                    provisional, marker, rp, slot, classifierQualifies, classifierReason,
                    out closeReason);
                result.NewState = keepSlotOpen
                    ? MergeState.CommittedProvisional
                    : MergeState.Immutable;
                result.ClassifierReason = classifierReason;
                result.ClassifierResolvedSlot = true;
                result.ClassifierQualifies = classifierQualifies;
                result.SlotListIndex = slotListIndex;
                result.RewindPointId = rp.RewindPointId;
                result.FocusSlotIndex = rp.FocusSlotIndex;
                result.RewindPoint = rp;
                result.Slot = slot;
                if (ShouldAutoSealReFlySlotAfterMerge(
                    provisional, classifierQualifies, closeReason))
                {
                    result.AutoSealSlot = true;
                    result.AutoSealReason = closeReason.ToLogString();
                }
                return result;
            }

            string slotLookupFailure =
                $"Site B-1 slot lookup failed for provisional={provisional.RecordingId ?? "<no-id>"} " +
                $"markerOrigin={marker.OriginChildRecordingId ?? "<none>"} " +
                $"markerTarget={marker.SupersedeTargetId ?? "<none>"} " +
                $"rp={marker.RewindPointId ?? "<none>"} reason={slotRejectReason ?? "slot-index-invalid"}; " +
                $"terminal={DescribeTerminalForLogs(provisional)}";
            if (!IsInPlaceContinuation(marker, provisional)
                && RequiresSlotAwareMergeClassification(provisional))
            {
                if (isPrediction)
                {
                    ParsekLog.Warn(Tag,
                        "Prediction fallback: stable-leaf slot lookup failed; using preview label. " +
                        slotLookupFailure);
                }
                else
                {
                    ParsekLog.Error(Tag,
                        slotLookupFailure +
                        "; aborting because stable-leaf classification cannot safely fall back");
                }
                throw new InvalidOperationException(slotLookupFailure);
            }

            if (logFallback)
            {
                if (IsInPlaceContinuation(marker, provisional))
                {
                    ParsekLog.Verbose(Tag,
                        slotLookupFailure +
                        "; in-place continuation: using v0.9 terminalKind classifier");
                }
                else
                {
                    ParsekLog.Error(Tag,
                        slotLookupFailure + "; falling back to v0.9 terminalKind classifier");
                }
            }

            return result;
        }

        /// <summary>
        /// The merge state the slot-less fallback gives a Re-Fly outcome. It agrees
        /// with the slot-aware path's verdict for the same terminal when no seal trigger
        /// fires (design section 4.9): a crash, and a suborbital arc that is still in
        /// flight, keep the slot open (CommittedProvisional); a stable conclusion
        /// (Orbiting, Landed, Splashed and the hard-safety set) and a recording with no
        /// terminal commit Immutable. The fallback cannot read the slot, so the slot-aware
        /// seal triggers (a sealing row in the retire set, a structural mutation) do not
        /// apply here.
        /// </summary>
        internal static MergeState FallbackMergeStateForTerminal(TerminalState? terminal)
        {
            if (!terminal.HasValue) return MergeState.Immutable;
            switch (terminal.Value)
            {
                case TerminalState.Destroyed:
                case TerminalState.SubOrbital:
                    return MergeState.CommittedProvisional;
                default:
                    return MergeState.Immutable;
            }
        }

        internal static bool IsTerminalFailureReFlyOutcome(Recording rec)
        {
            // REFLY-QUALIFY-AND-TIP-WALKS-DISAGREE: a safety/outcome gate that
            // FAILS OPEN on a missing terminal, so it must see the terminal that
            // lives on the switch-continuation segment.
            Recording terminalRec = EffectiveState.ResolveTerminalRecordingAcrossSwitchContinuations(rec, null) ?? rec;
            TerminalState? terminal = terminalRec?.TerminalStateValue;
            // An EVA kerbal is never re-flyable (Re-Fly is for vessel
            // separations only), so only a crash is a terminal failure.
            return terminal.HasValue && terminal.Value == TerminalState.Destroyed;
        }

        private static bool ShouldKeepReFlySlotOpenAfterMerge(
            Recording rec,
            ReFlySessionMarker marker,
            RewindPoint rp,
            ChildSlot slot,
            bool classifierQualifies,
            string classifierReason,
            out ReFlyCloseReason closeReason)
        {
            closeReason = default(ReFlyCloseReason);
            if (!classifierQualifies)
            {
                if (TryBuildRecordingActionCloseReason(
                        classifierReason, out closeReason))
                    return false;

                closeReason = new ReFlyCloseReason
                {
                    Kind = ReFlyCloseReasonKind.ClassifierClosed,
                    Detail = classifierReason,
                };
                return false;
            }

            // Design section 2.12 Rule 1 / Site B-1: after the merge the re-fly is the
            // slot's tip, so its own retire set decides. A re-fly that gained anything
            // seals the slot whatever its terminal; one that only lost (crashed again,
            // earning nothing) falls through and keeps the crash retry open.
            string actionSummary;
            if (RetireSetHoldsSealingRow(rec, rp, slot, out actionSummary))
            {
                closeReason = new ReFlyCloseReason
                {
                    Kind = ReFlyCloseReasonKind.RecordingAction,
                    Detail = actionSummary,
                };
                return false;
            }

            if (IsTerminalFailureReFlyOutcome(rec))
                return true;

            // Structural-mutation seal: a Re-Fly that produced a sibling /
            // child vessel via decouple, stage, undock, joint break, etc. is
            // a concluded re-flight even when the chain tip itself is still
            // a "safe stable retry" leaf (Orbiting / SubOrbital non-focus or
            // a Stashed slot). Player intent, by playtest contract: any
            // shape change to the Re-Fly target during the session means
            // they want to keep the run, not retry — close the slot here.
            // Crashed outcomes return earlier above so the existing
            // terminal-failure retry path is preserved.
            string structuralDetail;
            if (HasReFlySessionStructuralMutation(rec, marker, out structuralDetail))
            {
                closeReason = new ReFlyCloseReason
                {
                    Kind = ReFlyCloseReasonKind.StructuralMutation,
                    Detail = structuralDetail,
                };
                return false;
            }

            if (!IsSafeStableRetryClassifierReason(classifierReason))
            {
                closeReason = new ReFlyCloseReason
                {
                    Kind = ReFlyCloseReasonKind.UnsafeClassifierReason,
                    Detail = classifierReason,
                };
                return false;
            }

            return true;
        }

        /// <summary>
        /// Returns true when the Re-Fly session created at least one
        /// structural-event branch point in the provisional's tree after
        /// the rewind point's UT — i.e. a decouple / stage / undock /
        /// joint-break / EVA produced a sibling vessel during this
        /// Re-Fly. Detection is on tree topology rather than
        /// <see cref="Recording.CreatingSessionId"/> because
        /// <c>CreateBreakupChildRecording</c> does not propagate the
        /// session id to debris / controlled-child recordings, so a
        /// session-tagged-recording scan would miss the most common
        /// structural events (visible in the playtest log as
        /// <c>Coalescer ProcessBreakupEvent: ... child created</c>).
        ///
        /// <para>
        /// The cutoff is the resolved rewind point's <c>UT</c>, NOT
        /// <c>marker.InvokedUT</c>. <c>InvokedUT</c> is the live UT at
        /// the moment the player clicked Re-Fly — typically much later
        /// than the rewind point's UT, because the RP quicksave throws
        /// the player back to an earlier saved state. A player who
        /// clicked Re-Fly at UT=300, was rewound to UT=100, and then
        /// decoupled at UT=150 must trip this gate; using
        /// <c>marker.InvokedUT</c> would incorrectly reject that
        /// branch point as "pre-rewind". If the marker's RP cannot be
        /// resolved on the live scenario (defensive: should not happen
        /// during a normal Re-Fly merge), the helper falls back to
        /// <c>marker.InvokedUT</c> so the gate at least catches the
        /// post-invocation tail.
        /// </para>
        ///
        /// <para>
        /// Non-structural branch-point types
        /// (<see cref="BranchPointType.Dock"/>,
        /// <see cref="BranchPointType.Board"/>,
        /// <see cref="BranchPointType.Launch"/>,
        /// <see cref="BranchPointType.Terminal"/>) are excluded — they
        /// either attach to a pre-existing vessel without creating a
        /// new one, or mark tree boundaries. Caller is expected to gate
        /// by terminal kind (crashed / EVA outcomes use the existing
        /// retry path before this check fires).
        /// </para>
        /// </summary>
        internal static bool HasReFlySessionStructuralMutation(
            Recording rec,
            ReFlySessionMarker marker,
            out string detail)
        {
            detail = null;
            if (!ScanReFlySessionStructuralMutations(
                    rec, marker,
                    out int matchedCount,
                    out int spliceExcludedCount,
                    out int lineageExcludedCount,
                    out string firstBpId,
                    out BranchPointType? firstBpType,
                    out double cutoffSource,
                    out string cutoffOriginLabel,
                    out int baselineCount,
                    out int lineageCount))
            {
                return false;
            }

            var ic = CultureInfo.InvariantCulture;
            detail = $"branchPoints={matchedCount.ToString(ic)}" +
                $" spliceExcluded={spliceExcludedCount.ToString(ic)}" +
                $" lineageExcluded={lineageExcludedCount.ToString(ic)}" +
                $" firstBp={firstBpId ?? "<no-id>"}" +
                $" firstType={(firstBpType.HasValue ? firstBpType.Value.ToString() : "<none>")}" +
                $" sinceUT={cutoffSource.ToString("F2", ic)}" +
                $" cutoffOrigin={cutoffOriginLabel}" +
                $" baseline={baselineCount.ToString(ic)}" +
                $" lineage={lineageCount.ToString(ic)}";
            return true;
        }

        /// <summary>
        /// Read-only typed accessor for the pre-transition merge dialog's
        /// auto-seal preview (<see cref="ReFlyAutoSealPreviewer"/>): returns
        /// the first structural <see cref="BranchPointType"/> encountered
        /// during the same scan that <see cref="HasReFlySessionStructuralMutation"/>
        /// runs. Returns false (and <c>default</c> for <paramref name="firstType"/>)
        /// when no structural mutation has occurred yet, when the marker
        /// pre-session baseline is missing, or when guard conditions match
        /// the production gate's early-return.
        /// </summary>
        internal static bool TryGetFirstReFlySessionStructuralMutationType(
            Recording rec,
            ReFlySessionMarker marker,
            out BranchPointType firstType)
        {
            if (ScanReFlySessionStructuralMutations(
                    rec, marker,
                    out _, out _, out _,
                    out _,
                    out BranchPointType? scannedFirstType,
                    out _, out _, out _, out _)
                && scannedFirstType.HasValue)
            {
                firstType = scannedFirstType.Value;
                return true;
            }
            firstType = default(BranchPointType);
            return false;
        }

        /// <summary>
        /// Shared scan body for <see cref="HasReFlySessionStructuralMutation"/>
        /// and <see cref="TryGetFirstReFlySessionStructuralMutationType"/>.
        /// Pure: walks tree topology and the marker baseline; no mutation.
        /// Returns false when the gate's early-returns trip; the out
        /// parameters are populated only on success.
        /// </summary>
        private static bool ScanReFlySessionStructuralMutations(
            Recording rec,
            ReFlySessionMarker marker,
            out int matchedCount,
            out int spliceExcludedCount,
            out int lineageExcludedCount,
            out string firstBpId,
            out BranchPointType? firstBpType,
            out double cutoffSource,
            out string cutoffOriginLabel,
            out int baselineCount,
            out int lineageCount)
        {
            matchedCount = 0;
            spliceExcludedCount = 0;
            lineageExcludedCount = 0;
            firstBpId = null;
            firstBpType = null;
            cutoffSource = 0.0;
            cutoffOriginLabel = null;
            baselineCount = 0;
            lineageCount = 0;

            if (rec == null || marker == null) return false;
            if (string.IsNullOrEmpty(marker.TreeId)) return false;
            if (string.IsNullOrEmpty(rec.TreeId)) return false;
            if (!string.Equals(rec.TreeId, marker.TreeId,
                    StringComparison.Ordinal))
                return false;

            // Session-local baseline: when the marker was created we
            // snapshotted every existing BranchPoint.Id in the tree.
            // Without that baseline, the load-time splice path
            // (`SpliceMissingCommittedRecordingsIntoLoadedTree`) re-grafts
            // pre-Re-Fly post-RP branch points back into the loaded tree
            // and they look identical to session-authored ones — so the
            // gate would auto-seal a stashed slot the player never
            // mutated. Without a baseline the gate cannot tell them apart,
            // so it is skipped.
            if (marker.PreSessionBranchPointIds == null) return false;

            ParsekScenario scenario = ParsekScenario.Instance;
            double? cutoff = TryResolveReFlyStructuralCutoffUT(
                marker, scenario, out cutoffOriginLabel);
            if (!cutoff.HasValue) return false;
            cutoffSource = cutoff.Value;

            RecordingTree tree = RecordingStore.CommittedTrees != null
                ? RecordingStore.CommittedTrees.Find(t =>
                    t != null
                    && string.Equals(t.Id, marker.TreeId,
                        StringComparison.Ordinal))
                : null;
            if (tree == null || tree.BranchPoints == null) return false;

            HashSet<string> preSessionSet = new HashSet<string>(
                marker.PreSessionBranchPointIds, StringComparer.Ordinal);
            HashSet<string> lineageSet = BuildReFlyTargetLineageRecordingIds(rec);
            baselineCount = marker.PreSessionBranchPointIds.Count;
            lineageCount = lineageSet.Count;

            // A small UT slack absorbs floating-point round-trip drift
            // between the resolved cutoff UT and a branch-point UT that
            // arose from the same physics frame. The rewind point itself
            // does not author its own branch point at its UT, so this is
            // exclusion-safe.
            const double UtSlackSeconds = 0.001;
            double cutoffWithSlack = cutoffSource + UtSlackSeconds;
            int debrisOnlyExcludedCount = 0;

            for (int i = 0; i < tree.BranchPoints.Count; i++)
            {
                var bp = tree.BranchPoints[i];
                if (bp == null) continue;
                if (!IsStructuralBranchPointType(bp.Type)) continue;
                if (bp.UT < cutoffWithSlack) continue;
                if (!string.IsNullOrEmpty(bp.Id)
                    && preSessionSet.Contains(bp.Id))
                {
                    // Pre-existing BP re-spliced into the loaded tree by
                    // SpliceMissingCommittedRecordingsIntoLoadedTree —
                    // not a Re-Fly-session mutation.
                    spliceExcludedCount++;
                    continue;
                }
                if (!IsBranchPointInReFlyTargetLineage(bp, lineageSet))
                {
                    // Same tree, but the BP's parent recordings don't
                    // intersect the Re-Fly target's lineage (provisional +
                    // chain segments). A background vessel that staged /
                    // undocked / joint-broke during this session in the
                    // same tree authored its own BP with its own parent
                    // ids — that's not a mutation of the player-chosen
                    // slot and must not auto-seal it.
                    lineageExcludedCount++;
                    continue;
                }
                // Owner ruling 2026-09-28: a staging that dropped only debris leaves nothing
                // re-flyable, so it does not seal the slot (same shape the classifier's
                // downstream check ignores).
                if (UnfinishedFlightClassifier.IsNonBlockingDownstreamBranch(bp, rec, tree))
                {
                    debrisOnlyExcludedCount++;
                    continue;
                }

                matchedCount++;
                if (firstBpId == null)
                {
                    firstBpId = bp.Id;
                    firstBpType = bp.Type;
                }
            }

            if (debrisOnlyExcludedCount > 0)
                ParsekLog.Verbose("Supersede",
                    $"StructuralMutation scan: rec={rec?.RecordingId ?? "<null>"} ignored " +
                    $"{debrisOnlyExcludedCount.ToString(CultureInfo.InvariantCulture)} debris-only staging branch point(s) " +
                    $"matched={matchedCount.ToString(CultureInfo.InvariantCulture)}");

            return matchedCount > 0;
        }

        /// <summary>
        /// Builds the set of recording ids that count as the Re-Fly target's
        /// lineage for structural-mutation detection: the provisional itself
        /// plus every committed recording in the same tree / chain /
        /// chain-branch as the provisional. Optimizer-split tails of the
        /// in-place chain share the provisional's <see cref="Recording.ChainId"/>
        /// + <see cref="Recording.ChainBranch"/> and are therefore included.
        /// A BranchPoint whose <see cref="BranchPoint.ParentRecordingIds"/>
        /// does not intersect this set was authored by an unrelated vessel
        /// (background sibling in the same tree) and must not trip the gate.
        /// </summary>
        private static HashSet<string> BuildReFlyTargetLineageRecordingIds(Recording provisional)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            if (provisional == null) return set;
            if (!string.IsNullOrEmpty(provisional.RecordingId))
                set.Add(provisional.RecordingId);

            string treeId = provisional.TreeId;
            string chainId = provisional.ChainId;
            int chainBranch = provisional.ChainBranch;
            if (string.IsNullOrEmpty(treeId) || string.IsNullOrEmpty(chainId))
                return set;

            var committed = RecordingStore.CommittedRecordings;
            if (committed == null) return set;
            for (int i = 0; i < committed.Count; i++)
            {
                var cand = committed[i];
                if (cand == null) continue;
                if (object.ReferenceEquals(cand, provisional)) continue;
                if (string.IsNullOrEmpty(cand.RecordingId)) continue;
                if (!string.Equals(cand.TreeId, treeId, StringComparison.Ordinal))
                    continue;
                if (!string.Equals(cand.ChainId, chainId, StringComparison.Ordinal))
                    continue;
                if (cand.ChainBranch != chainBranch) continue;
                set.Add(cand.RecordingId);
            }
            return set;
        }

        private static bool IsBranchPointInReFlyTargetLineage(
            BranchPoint bp, HashSet<string> lineageSet)
        {
            if (bp == null || lineageSet == null || lineageSet.Count == 0)
                return false;
            var parents = bp.ParentRecordingIds;
            if (parents == null || parents.Count == 0)
                return false;
            for (int i = 0; i < parents.Count; i++)
            {
                string pid = parents[i];
                if (!string.IsNullOrEmpty(pid) && lineageSet.Contains(pid))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Resolves the UT cutoff used by structural-mutation detection.
        /// Prefers the marker's rewind point UT (where the player was
        /// placed back to by the RP quicksave); falls back to
        /// <c>marker.InvokedUT</c> if the RP cannot be located on the
        /// live scenario. Returns null only when neither source supplies
        /// a finite, non-negative UT.
        /// </summary>
        private static double? TryResolveReFlyStructuralCutoffUT(
            ReFlySessionMarker marker,
            ParsekScenario scenario,
            out string originLabel)
        {
            originLabel = "<none>";
            if (marker == null) return null;

            if (!object.ReferenceEquals(null, scenario)
                && scenario.RewindPoints != null
                && !string.IsNullOrEmpty(marker.RewindPointId))
            {
                for (int i = 0; i < scenario.RewindPoints.Count; i++)
                {
                    var candidate = scenario.RewindPoints[i];
                    if (candidate == null) continue;
                    if (!string.Equals(candidate.RewindPointId,
                            marker.RewindPointId, StringComparison.Ordinal))
                        continue;
                    if (double.IsNaN(candidate.UT)
                        || double.IsInfinity(candidate.UT)
                        || candidate.UT < 0)
                        break;
                    originLabel = "rpUT";
                    return candidate.UT;
                }
            }

            if (!double.IsNaN(marker.InvokedUT)
                && !double.IsInfinity(marker.InvokedUT)
                && marker.InvokedUT >= 0)
            {
                originLabel = "invokedUT";
                return marker.InvokedUT;
            }

            return null;
        }

        private static bool IsStructuralBranchPointType(BranchPointType type)
        {
            // Dock / Board / Launch / Terminal are not "the player changed
            // the vessel's shape": Dock and Board attach to a pre-existing
            // vessel without spawning a new one mid-flight; Launch is the
            // tree root; Terminal marks the recording's end. Everything
            // else (Undock, EVA, JointBreak, Breakup) creates a new
            // sibling vessel and counts as structural mutation.
            switch (type)
            {
                case BranchPointType.Undock:
                case BranchPointType.EVA:
                case BranchPointType.JointBreak:
                case BranchPointType.Breakup:
                    return true;
                default:
                    return false;
            }
        }

        private static bool ShouldAutoSealReFlySlotAfterMerge(
            Recording rec,
            bool classifierQualifies,
            ReFlyCloseReason closeReason)
        {
            if (!closeReason.HasValue)
                return false;
            if (closeReason.Kind == ReFlyCloseReasonKind.RecordingAction)
                return true;
            if (closeReason.Kind == ReFlyCloseReasonKind.StructuralMutation)
                return true;
            if (classifierQualifies)
                return true;

            if (closeReason.Kind != ReFlyCloseReasonKind.ClassifierClosed)
                return false;

            if (string.Equals(closeReason.Detail, "downstreamBp",
                    StringComparison.Ordinal))
                return true;
            // Owner ruling 2026-09-27 rule 2: an own-EVA crew member joined a foreign
            // vessel, the same kind of downstream world interaction as downstreamBp.
            if (string.Equals(closeReason.Detail,
                    UnfinishedFlightClassifier.EvaCrewJoinedForeignVesselReason,
                    StringComparison.Ordinal))
                return true;
            if (string.Equals(closeReason.Detail, "stableTerminal",
                    StringComparison.Ordinal))
                return IsHardSafetyTerminal(rec);
            // The Re-Fly target slot (player-chosen, either static focus or
            // promoted via focusSlotOverride) reached a stable Orbiting /
            // SubOrbital terminal. Per playtest contract: a successful
            // Re-Fly to stable state seals the slot — the player is done
            // with that line of flight, no further retry expected.
            if (string.Equals(closeReason.Detail, "stableTerminalFocusSlot",
                    StringComparison.Ordinal))
                return true;

            return false;
        }

        private static bool TryBuildRecordingActionCloseReason(
            string classifierReason,
            out ReFlyCloseReason closeReason)
        {
            closeReason = default(ReFlyCloseReason);
            if (string.IsNullOrEmpty(classifierReason)
                || !classifierReason.StartsWith(
                    UnfinishedFlightClassifier.RecordingActionReasonPrefix,
                    StringComparison.Ordinal))
                return false;

            closeReason = new ReFlyCloseReason
            {
                Kind = ReFlyCloseReasonKind.RecordingAction,
                Detail = classifierReason.Substring(
                    UnfinishedFlightClassifier.RecordingActionReasonPrefix.Length),
            };
            return true;
        }

        internal static bool IsHardSafetyTerminal(Recording rec)
        {
            // REFLY-QUALIFY-AND-TIP-WALKS-DISAGREE: hard-safety gate; the bare chain
            // walk would miss a Recovered / Docked / Boarded terminal stamped on a
            // switch-continuation segment and let the re-fly through.
            Recording terminalRec = EffectiveState.ResolveTerminalRecordingAcrossSwitchContinuations(rec, null) ?? rec;
            TerminalState? terminal = terminalRec?.TerminalStateValue;
            if (!terminal.HasValue)
                return false;

            return terminal.Value == TerminalState.Recovered
                || terminal.Value == TerminalState.Docked
                || terminal.Value == TerminalState.Boarded;
        }

        private static bool IsSafeStableRetryClassifierReason(string classifierReason)
        {
            return string.Equals(classifierReason, "stableLeafUnconcluded",
                    StringComparison.Ordinal)
                || string.Equals(classifierReason, "stashedStableLeaf",
                    StringComparison.Ordinal)
                || string.Equals(classifierReason, UnfinishedFlightClassifier.PredictedTouchdownReason,
                    StringComparison.Ordinal);
        }

        // Strict mode stays available as the tested world-state contract. Re-Fly
        // eligibility reads the design section 2.12 value gate instead
        // (TryFindRetryBlockingWorldAction / RetireSetHoldsSealingRow).
        internal static bool TryFindRecordingScopedWorldAction(
            Recording rec,
            out string actionSummary)
        {
            actionSummary = null;
            string cacheKey = BuildWorldActionSafetyCacheKey(rec);
            if (cacheKey == null)
                return false;

            ParsekScenario scenario = ParsekScenario.Instance;
            WorldActionSafetyCacheEntry cached;
            if (TryGetCachedWorldActionSafetyVerdict(
                    cacheKey, scenario, out cached))
            {
                actionSummary = cached.ActionSummary;
                return cached.HasAction;
            }

            var computed = ComputeRecordingScopedWorldAction(rec);
            CacheWorldActionSafetyVerdict(cacheKey, scenario, computed);
            actionSummary = computed.ActionSummary;
            return computed.HasAction;
        }

        /// <summary>
        /// Design section 2.12 Rule 1 for a caller that holds only a recording: resolves
        /// the recording's rewind-point slot and reads
        /// <see cref="RetireSetHoldsSealingRow(Recording, RewindPoint, ChildSlot, out string)"/>.
        /// A recording with no resolvable slot is gated over its own retire set with no
        /// rewind cutoff (every row it carries counts).
        /// </summary>
        internal static bool TryFindRetryBlockingWorldAction(
            Recording rec,
            out string actionSummary)
        {
            actionSummary = null;
            if (rec == null)
                return false;
            RewindPoint rp;
            int slotListIndex;
            ChildSlot slot = null;
            if (UnfinishedFlightClassifier.TryResolveRewindPointForRecording(
                    rec, out rp, out slotListIndex)
                && rp?.ChildSlots != null
                && slotListIndex >= 0
                && slotListIndex < rp.ChildSlots.Count)
            {
                slot = rp.ChildSlots[slotListIndex];
            }
            else
            {
                rp = null;
            }
            return RetireSetHoldsSealingRow(rec, rp, slot, out actionSummary);
        }

        private static WorldActionSafetyCacheEntry ComputeRecordingScopedWorldAction(
            Recording rec)
        {
            var result = new WorldActionSafetyCacheEntry();
            var recordingIds = CollectRecordingIdsForSafetyGate(rec);
            if (recordingIds.Count == 0)
                return result;

            var actions = Ledger.Actions;
            for (int i = 0; i < actions.Count; i++)
            {
                var action = actions[i];
                if (action == null || string.IsNullOrEmpty(action.RecordingId))
                    continue;
                if (!recordingIds.Contains(action.RecordingId))
                    continue;
                if (!IsWorldStateChangingRecordingAction(action, actions))
                    continue;

                result.HasAction = true;
                result.ActionSummary = action.Type + ":" + (action.ActionId ?? "<no-action-id>");
                return result;
            }

            return result;
        }

        private static bool TryGetCachedWorldActionSafetyVerdict(
            string cacheKey,
            ParsekScenario scenario,
            out WorldActionSafetyCacheEntry entry)
        {
            lock (worldActionSafetyCacheLock)
            {
                EnsureWorldActionSafetyCacheCurrent(scenario);
                return worldActionSafetyCache.TryGetValue(cacheKey, out entry);
            }
        }

        private static void CacheWorldActionSafetyVerdict(
            string cacheKey,
            ParsekScenario scenario,
            WorldActionSafetyCacheEntry entry)
        {
            lock (worldActionSafetyCacheLock)
            {
                EnsureWorldActionSafetyCacheCurrent(scenario);
                worldActionSafetyCache[cacheKey] = entry;
            }
        }

        internal static void ResetWorldActionSafetyCacheForTesting()
        {
            lock (worldActionSafetyCacheLock)
            {
                worldActionSafetyCache.Clear();
                cachedSealCreditWalk = null;
                cachedPendingSealCreditWalk = null;
                cachedPendingSealCreditRows = null;
                SealCreditWalkerForTesting = null;
                SealCreditWalkCountForTesting = 0;
                worldActionSafetyCacheScenarioIdentity = null;
                worldActionSafetyCacheLedgerVersion = int.MinValue;
                worldActionSafetyCacheStoreVersion = int.MinValue;
                worldActionSafetyCacheSupersedeVersion = int.MinValue;
                worldActionSafetyCacheTombstoneVersion = int.MinValue;
            }
        }

        private static void EnsureWorldActionSafetyCacheCurrent(
            ParsekScenario scenario)
        {
            int supersedeVersion = !object.ReferenceEquals(null, scenario)
                ? scenario.SupersedeStateVersion
                : 0;
            // The retire set skips already-tombstoned rows, so a tombstone write
            // changes the value gate's answer (design section 2.12).
            int tombstoneVersion = !object.ReferenceEquals(null, scenario)
                ? scenario.TombstoneStateVersion
                : 0;
            if (ReferenceEquals(worldActionSafetyCacheScenarioIdentity, scenario)
                && worldActionSafetyCacheLedgerVersion == Ledger.StateVersion
                && worldActionSafetyCacheStoreVersion == RecordingStore.StateVersion
                && worldActionSafetyCacheSupersedeVersion == supersedeVersion
                && worldActionSafetyCacheTombstoneVersion == tombstoneVersion)
                return;

            worldActionSafetyCache.Clear();
            cachedSealCreditWalk = null;
            cachedPendingSealCreditWalk = null;
            cachedPendingSealCreditRows = null;
            worldActionSafetyCacheScenarioIdentity = scenario;
            worldActionSafetyCacheLedgerVersion = Ledger.StateVersion;
            worldActionSafetyCacheStoreVersion = RecordingStore.StateVersion;
            worldActionSafetyCacheSupersedeVersion = supersedeVersion;
            worldActionSafetyCacheTombstoneVersion = tombstoneVersion;
        }

        private static string BuildWorldActionSafetyCacheKey(Recording rec)
        {
            if (rec == null || string.IsNullOrEmpty(rec.RecordingId))
                return null;

            return "strict"
                + WorldActionCacheKeySeparator
                + rec.RecordingId
                + WorldActionCacheKeySeparator
                + (rec.SupersedeTargetId ?? string.Empty)
                + WorldActionCacheKeySeparator
                + (rec.TreeId ?? string.Empty)
                + WorldActionCacheKeySeparator
                + (rec.ChainId ?? string.Empty)
                + WorldActionCacheKeySeparator
                + rec.ChainBranch.ToString(CultureInfo.InvariantCulture);
        }

        // Internal so the pre-transition merge dialog's auto-seal preview
        // (ReFlyAutoSealPreviewer) can build the same lineage set the
        // production retry-blocking science check uses.
        internal static HashSet<string> CollectRecordingIdsForSafetyGate(Recording rec)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            AddRecordingId(ids, rec);
            AddRecordingId(ids, rec?.SupersedeTargetId);

            Recording terminalRec = EffectiveState.ResolveChainTerminalRecording(rec) ?? rec;
            AddRecordingId(ids, terminalRec);

            AddMatchingChainRecordingIds(ids, rec, RecordingStore.CommittedRecordings);
            for (int i = 0; i < RecordingStore.CommittedTrees.Count; i++)
            {
                var tree = RecordingStore.CommittedTrees[i];
                if (tree?.Recordings == null) continue;
                AddMatchingChainRecordingIds(ids, rec, tree.Recordings.Values);
            }

            // Owner ruling 2026-09-27: the slot follows its vessel through its own
            // EVA / same-vessel Board (and switch-continuation) branch points, and the
            // sealing rules apply across that walked history. Credited science a crew
            // member earned on his EVA (EVA Report, Surface Sample, ...) or aboard a
            // later vessel segment is a retry-blocking recording-linked action for the
            // slot, exactly like science earned aboard the origin segment. The ground
            // parts the crew placed are part of the same history.
            int walkedAdded = AddSlotVesselWalkRecordingIds(ids, rec);
            AddSupersedeLineageRecordingIds(
                ids, ParsekScenario.Instance?.RecordingSupersedes);

            if (walkedAdded > 0)
            {
                ParsekLog.VerboseRateLimited(Tag,
                    $"safety-gate-walk|{rec?.RecordingId}",
                    $"CollectRecordingIdsForSafetyGate: rec={rec?.RecordingId ?? "<no-id>"} " +
                    $"walkedRecordings={walkedAdded.ToString(CultureInfo.InvariantCulture)} " +
                    $"total={ids.Count.ToString(CultureInfo.InvariantCulture)}");
            }
            return ids;
        }

        /// <summary>
        /// Adds every recording the slot-vessel walk from <paramref name="rec"/>
        /// crossed (vessel segments, own EVA crew, their placed parts) to
        /// <paramref name="ids"/>. Returns how many were new.
        /// </summary>
        private static int AddSlotVesselWalkRecordingIds(HashSet<string> ids, Recording rec)
        {
            if (ids == null || rec == null) return 0;
            if (string.IsNullOrEmpty(rec.ChildBranchPointId) && string.IsNullOrEmpty(rec.ChainId))
                return 0;
            SlotVesselWalk walk = EffectiveState.WalkSlotVessel(
                rec, null, followOwnEvaBoard: true, collectDetail: true);
            if (walk == null) return 0;
            int added = 0;
            foreach (var id in walk.CollectStretchRecordingIds())
            {
                if (!string.IsNullOrEmpty(id) && ids.Add(id))
                    added++;
            }
            return added;
        }

        private static void AddRecordingId(HashSet<string> ids, Recording rec)
        {
            if (ids == null || rec == null || string.IsNullOrEmpty(rec.RecordingId))
                return;
            ids.Add(rec.RecordingId);
        }

        private static void AddRecordingId(HashSet<string> ids, string recordingId)
        {
            if (ids == null || string.IsNullOrEmpty(recordingId))
                return;
            ids.Add(recordingId);
        }

        private static void AddMatchingChainRecordingIds(
            HashSet<string> ids,
            Recording anchor,
            IEnumerable<Recording> candidates)
        {
            if (ids == null || anchor == null || candidates == null)
                return;
            if (string.IsNullOrEmpty(anchor.ChainId))
                return;

            foreach (var candidate in candidates)
            {
                if (candidate == null || string.IsNullOrEmpty(candidate.RecordingId))
                    continue;
                if (!string.Equals(candidate.ChainId, anchor.ChainId,
                        StringComparison.Ordinal))
                    continue;
                if (candidate.ChainBranch != anchor.ChainBranch)
                    continue;
                if (!string.IsNullOrEmpty(anchor.TreeId)
                    && !string.IsNullOrEmpty(candidate.TreeId)
                    && !string.Equals(candidate.TreeId, anchor.TreeId,
                        StringComparison.Ordinal))
                    continue;

                ids.Add(candidate.RecordingId);
            }
        }

        private static void AddSupersedeLineageRecordingIds(
            HashSet<string> ids,
            IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            if (ids == null || supersedes == null || supersedes.Count == 0)
                return;

            bool added;
            do
            {
                added = false;
                for (int i = 0; i < supersedes.Count; i++)
                {
                    var rel = supersedes[i];
                    if (rel == null
                        || string.IsNullOrEmpty(rel.OldRecordingId)
                        || string.IsNullOrEmpty(rel.NewRecordingId))
                        continue;
                    if (!ids.Contains(rel.NewRecordingId)
                        || ids.Contains(rel.OldRecordingId))
                        continue;

                    ids.Add(rel.OldRecordingId);
                    added = true;
                }
            }
            while (added);
        }

        internal static bool IsWorldStateChangingRecordingAction(
            GameAction action,
            IReadOnlyList<GameAction> sameTimelineActions)
        {
            if (action == null || string.IsNullOrEmpty(action.RecordingId))
                return false;

            switch (action.Type)
            {
                case GameActionType.FundsInitial:
                case GameActionType.ScienceInitial:
                case GameActionType.ReputationInitial:
                // A measured stock pool adjustment: filed untagged and never a world
                // mutation (stock already made the change it records).
                case GameActionType.StockPoolAdjustment:
                    return false;

                // Reserved legacy supply-route ids: supply routes keep their events in the
                // route event log (Logistics.RouteEventLog), never in the ledger, and a row of
                // one is kept verbatim as unreadable at ledger load. The ids stay excluded so a
                // stray row could never fall through to true and strict-block a supersede.
                case GameActionType.RouteDispatched:
                case GameActionType.RouteCargoDebited:
                case GameActionType.RouteCargoDelivered:
                case GameActionType.RoutePaused:
                case GameActionType.RouteEndpointLost:
                case GameActionType.RouteRecoveryCredited:
                case GameActionType.RouteCargoPickedUp:
                case GameActionType.RouteResumed:
                case GameActionType.RouteHeld:
                // KerbalExperience (P9a): a RECORD of career-log entries stock already
                // archived, not a world mutation this predicate should block on. The
                // recovery that produced it already strict-blocks through its own
                // KerbalAssignment(Recovered) row, and the roster re-assert is monotone and
                // re-derives from the surviving ELS on every recalc, so a retry has nothing
                // to undo here. A NEW type does not inherit the exclusions above - with no
                // case it falls through to `return true`.
                case GameActionType.KerbalExperience:
                // KerbalRecovered: a RECORD that stock already returned the kerbal to the
                // roster; the walk re-derives the bounded hold from the surviving ELS on
                // every recalc, and the merge retires the row through
                // IsSupersedeTombstoneEligible. Nothing for a strict block to protect.
                case GameActionType.KerbalRecovered:
                // VesselRecovered: a RECORD that the player recovered the owner's vessel
                // (spawn evidence only, no pool moves); the merge retires it through
                // IsSupersedeTombstoneEligible. A NEW type falls through to `return true`,
                // which would strict-block every supersede over a recovered recording.
                // VesselTerminated is the same record for a terminated vessel, VesselDestroyed
                // for one the flight destroyed, VesselDamaged for one it hit.
                case GameActionType.VesselRecovered:
                case GameActionType.VesselTerminated:
                // VesselEnded: a RECORD that the owner's vessel ended outside a recording (a
                // race fact, no pool moves); the merge retires it through
                // IsSupersedeTombstoneEligible, as it does the recovery above.
                case GameActionType.VesselEnded:
                case GameActionType.VesselDestroyed:
                case GameActionType.VesselDamaged:
                // StrategyScienceDebit (STRATEGY-SCIENCE-CONVERSION-LEAK): the science
                // INPUT leg of a stock currency-exchange strategy. Listed EXPLICITLY,
                // against this method's twice-stated warning that a NEW type falls
                // through to `return true` and would then strict-block / retry-block a
                // supersede on a row that must not block one. The merge itself already
                // RETIRES these rows - IsSupersedeTombstoneEligible returns true for the
                // type - so there is nothing left for a strict block to protect; blocking
                // would only refuse a merge over a row the same merge is about to
                // tombstone. Re-Fly eligibility does not read this predicate: the
                // design section 2.12 value gate counts the row as a sealing row.
                case GameActionType.StrategyScienceDebit:
                // StrategyScienceCredit: the same argument in the OUTPUT direction.
                case GameActionType.StrategyScienceCredit:
                // ResourceScanUnlocked: a RECORD of a scan stock already applied; the
                // patcher re-applies only effective rows, the merge retires this one through
                // IsSupersedeTombstoneEligible, and the rewind quicksave predates the scan,
                // so a strict block would protect nothing.
                case GameActionType.ResourceScanUnlocked:
                // MilestoneKindAchieved: a record of a crew kind stock already set; the merge
                // retires it through IsSupersedeTombstoneEligible, so a strict block would
                // protect nothing.
                case GameActionType.MilestoneKindAchieved:
                // MilestoneRecordReached: an unpaid world record stock already holds; the merge
                // retires it through IsSupersedeTombstoneEligible, so a strict block would
                // protect nothing.
                case GameActionType.MilestoneRecordReached:
                // ModProgress: a record of progress the other mod already holds; the merge
                // retires it through IsSupersedeTombstoneEligible, so a strict block would
                // protect nothing.
                case GameActionType.ModProgress:
                // ScienceLabEarning: the lab's subject-less science credit. The merge
                // retires it through IsSupersedeTombstoneEligible exactly like the
                // StrategyScienceCredit above, so a strict block would only refuse a merge
                // over a row the same merge tombstones; without this arm the new type
                // would strict-block every supersede over a lab that transmitted.
                case GameActionType.ScienceLabEarning:
                    return false;
            }

            if (TombstoneEligibility.IsEligible(action))
                return false;

            GameAction pairedDeathAction;
            if (TombstoneEligibility.TryPairBundledRepPenalty(
                    action, sameTimelineActions, out pairedDeathAction))
                return false;

            return true;
        }

        // Auto-seal-after-safety-close is now encoded entirely in the
        // provisional fork's MergeState: AutoSealSlot == true implies the
        // classifier resolved NewState == Immutable (the slot's effective tip
        // is the provisional fork, which FlipMergeStateAndClearTransient set to
        // Immutable above before this runs). Open/closed is read from that tip
        // MergeState (collapse-seal-into-mergestate plan §7.3). The slot bit set
        // here (SealedForGood) only ends the offer of Fly on the sealed flight.
        private static void ApplyAutoSealAfterSafetyClose(
            MergeStateClassification classification,
            Recording provisional,
            ParsekScenario scenario)
        {
            if (!classification.AutoSealSlot || classification.Slot == null
                || object.ReferenceEquals(null, scenario))
                return;

            int marked = UnfinishedFlightSealHandler.MarkSealedForGood(classification.Slot, scenario);
            ParsekLog.Info(Tag,
                $"Auto-sealed re-fly slot={classification.SlotListIndex.ToString(CultureInfo.InvariantCulture)} " +
                $"rec={provisional?.RecordingId ?? "<no-id>"} " +
                $"rp={classification.RewindPoint?.RewindPointId ?? "<no-rp>"} " +
                $"mergeState={classification.NewState} " +
                $"terminal={DescribeTerminalForLogs(provisional)} " +
                $"reason={classification.AutoSealReason ?? "<none>"} " +
                $"slotsMarked={marked.ToString(CultureInfo.InvariantCulture)}");
        }

        /// <summary>True when the merged attempt is what the slot now leads to: both walk to one
        /// recording. A slot that leads nowhere counts as held, so an unreadable slot seals as
        /// before.</summary>
        private static bool SlotHoldsAttempt(
            ChildSlot slot, Recording attempt, ParsekScenario scenario, out string slotTipId)
        {
            slotTipId = slot?.EffectiveRecordingId(scenario.RecordingSupersedes);
            return string.IsNullOrEmpty(slotTipId)
                || string.Equals(slotTipId,
                    EffectiveState.EffectiveTipRecordingId(attempt.RecordingId, scenario.RecordingSupersedes),
                    StringComparison.Ordinal);
        }

        private static bool TryResolveSlotForMergeClassification(
            ReFlySessionMarker marker,
            Recording provisional,
            ParsekScenario scenario,
            out RewindPoint rp,
            out int slotListIndex,
            out string rejectReason)
        {
            if (UnfinishedFlightClassifier.TryResolveRewindPointForRecording(
                    provisional, out rp, out slotListIndex, out rejectReason))
                return true;

            return TryResolveSlotByMarkerTarget(
                marker, provisional, scenario, out rp, out slotListIndex, out rejectReason);
        }

        private static bool TryResolveSlotByMarkerTarget(
            ReFlySessionMarker marker,
            Recording provisional,
            ParsekScenario scenario,
            out RewindPoint rp,
            out int slotListIndex,
            out string rejectReason)
        {
            rp = null;
            slotListIndex = -1;
            rejectReason = null;
            if (marker == null || provisional == null)
            {
                rejectReason = "marker-or-provisional-null";
                return false;
            }

            string slotTarget = marker.SupersedeTargetId ?? marker.OriginChildRecordingId;
            if (string.IsNullOrEmpty(slotTarget))
            {
                rejectReason = "noMarkerSlotTarget";
                return false;
            }

            string parentBp = provisional.ParentBranchPointId;
            string childBp = provisional.ChildBranchPointId;
            bool hasBranchLink =
                !string.IsNullOrEmpty(parentBp)
                || !string.IsNullOrEmpty(childBp);

            if (object.ReferenceEquals(null, scenario) || scenario.RewindPoints == null)
            {
                rejectReason = "noScenario";
                return false;
            }

            IReadOnlyList<RecordingSupersedeRelation> supersedes =
                scenario.RecordingSupersedes
                ?? (IReadOnlyList<RecordingSupersedeRelation>)Array.Empty<RecordingSupersedeRelation>();
            var targetRec = new Recording { RecordingId = slotTarget };
            bool matchedRp = false;
            for (int i = 0; i < scenario.RewindPoints.Count; i++)
            {
                var candidate = scenario.RewindPoints[i];
                if (candidate == null) continue;
                bool matchesParent = !string.IsNullOrEmpty(parentBp)
                    && string.Equals(candidate.BranchPointId, parentBp, StringComparison.Ordinal);
                bool matchesChild = !string.IsNullOrEmpty(childBp)
                    && string.Equals(candidate.BranchPointId, childBp, StringComparison.Ordinal);
                if (!matchesParent && !matchesChild)
                    continue;

                matchedRp = true;
                int resolved = EffectiveState.ResolveRewindPointSlotIndexForRecording(
                    candidate, targetRec, supersedes);
                if (resolved < 0)
                    continue;

                rp = candidate;
                slotListIndex = resolved;
                return true;
            }

            if (!IsInPlaceContinuation(marker, provisional)
                && TryResolveSlotByOriginTarget(
                    marker,
                    targetRec,
                    scenario,
                    supersedes,
                    out rp,
                    out slotListIndex))
            {
                return true;
            }

            if (!hasBranchLink)
            {
                rejectReason = "noParentBp";
                return false;
            }

            rejectReason = matchedRp ? "noMatchingMarkerTargetSlot" : "noMatchingRP";
            return false;
        }

        private static bool TryResolveSlotByOriginTarget(
            ReFlySessionMarker marker,
            Recording targetRec,
            ParsekScenario scenario,
            IReadOnlyList<RecordingSupersedeRelation> supersedes,
            out RewindPoint rp,
            out int slotListIndex)
        {
            rp = null;
            slotListIndex = -1;
            if (targetRec == null
                || object.ReferenceEquals(null, scenario)
                || scenario.RewindPoints == null)
                return false;

            string markerRpId = marker?.RewindPointId;
            if (!string.IsNullOrEmpty(markerRpId))
            {
                for (int i = 0; i < scenario.RewindPoints.Count; i++)
                {
                    var candidate = scenario.RewindPoints[i];
                    if (candidate == null) continue;
                    if (!string.Equals(candidate.RewindPointId, markerRpId, StringComparison.Ordinal))
                        continue;

                    int resolved = EffectiveState.ResolveRewindPointSlotIndexForRecording(
                        candidate, targetRec, supersedes);
                    if (resolved < 0)
                        return false;

                    rp = candidate;
                    slotListIndex = resolved;
                    return true;
                }
            }

            return UnfinishedFlightClassifier.TryResolveRewindPointByOriginSlot(
                targetRec,
                scenario.RewindPoints,
                supersedes,
                out rp,
                out slotListIndex);
        }

        internal static bool RequiresSlotAwareMergeClassification(Recording rec)
        {
            if (rec == null) return false;
            // REFLY-QUALIFY-AND-TIP-WALKS-DISAGREE: the slot-aware precondition must
            // read the same terminal the slot walk now resolves, or an Orbiting
            // conclusion behind a switch continuation falls back to the v0.9 classifier.
            Recording terminalRec = EffectiveState.ResolveTerminalRecordingAcrossSwitchContinuations(rec, null) ?? rec;
            TerminalState? terminal = terminalRec.TerminalStateValue;
            if (!terminal.HasValue) return false;
            // Orbiting is the only stable terminal that requires slot-aware
            // classification: its slot-close contract reads rp.FocusSlotIndex
            // and would silently mis-classify if slot lookup fell back to the
            // v0.9 TerminalKindClassifier. SubOrbital used to be in this set
            // when the seal contract treated it as stable; the contract was
            // dropped (a suborbital arc is still in flight, not a conclusion)
            // and SubOrbital now falls back through the v0.9 classifier
            // (InFlight kind, no seal) cleanly when slot lookup fails, so it
            // no longer requires the precondition.
            return terminal.Value == TerminalState.Orbiting;
        }

        private static bool IsInPlaceContinuation(ReFlySessionMarker marker, Recording provisional)
        {
            return marker != null
                && provisional != null
                && !string.IsNullOrEmpty(marker.OriginChildRecordingId)
                && string.Equals(
                    marker.OriginChildRecordingId,
                    provisional.RecordingId,
                    StringComparison.Ordinal);
        }

        private static string DescribeTerminalForLogs(Recording rec)
        {
            if (rec == null) return "<null>";
            // REFLY-QUALIFY-AND-TIP-WALKS-DISAGREE: diagnostics must name the same
            // recording the decisions above were taken on.
            Recording terminalRec = EffectiveState.ResolveTerminalRecordingAcrossSwitchContinuations(rec, null) ?? rec;
            return terminalRec.TerminalStateValue.HasValue
                ? terminalRec.TerminalStateValue.Value.ToString()
                : "<none>";
        }

        /// <summary>
        /// Phase 9 of Rewind-to-Staging (design §6.6 step 4 / §7.13-§7.17 /
        /// §7.41 / §7.44 / §10.4): walk <see cref="Ledger.Actions"/> and
        /// append <see cref="LedgerTombstone"/>s for every non-seed,
        /// recording-scoped career action in the supersede subtree.
        ///
        /// <para>
        /// Null-scoped actions still survive because they are not attributable
        /// to one superseded recording branch. Seed rows also survive because
        /// they define the career baseline. Rollout build costs survive because
        /// Re-Fly reuses the already-paid launch rather than asking KSP to charge
        /// a fresh rollout.
        /// </para>
        ///
        /// <para>
        /// Idempotent: an action that already carries a tombstone (matched by
        /// <see cref="GameAction.ActionId"/>) is skipped. Null-scoped actions
        /// (<see cref="GameAction.RecordingId"/> == null) are never tombstoned
        /// (§7.41).
        /// </para>
        ///
        /// <para>
        /// After appending, bumps
        /// <see cref="ParsekScenario.TombstoneStateVersion"/> so the ELS cache
        /// invalidates on the next <see cref="EffectiveState.ComputeELS"/>
        /// call, then asks <see cref="CrewReservationManager.RecomputeAfterTombstones"/>
        /// to re-derive the reservation dictionary from the broad post-merge
        /// ELS rather than retaining old-subtree crew assignments (§7.16), and
        /// refreshes the recalculated KSP state when ledger content was removed.
        /// </para>
        /// </summary>
        internal static void CommitTombstones(
            ReFlySessionMarker marker,
            IReadOnlyCollection<string> subtreeIds,
            string retiringRecordingId,
            double mergeUT,
            string nowIso,
            ParsekScenario scenario,
            LossSwapVariant lossSwapVariant = LossSwapVariant.A)
        {
            // ReferenceEquals to bypass Unity's Object == null override (test
            // fixtures install plain-CLR ParsekScenario instances without a
            // Unity lifecycle; scenario == null would be true there even
            // though the reference is valid).
            if (ReferenceEquals(null, scenario))
            {
                ParsekLog.Warn(LedgerSwapTag, "CommitTombstones: no scenario — skipping");
                return;
            }
            if (scenario.LedgerTombstones == null)
                scenario.LedgerTombstones = new List<LedgerTombstone>();

            string originId = marker != null ? (marker.OriginChildRecordingId ?? "<no-origin>") : "<no-marker>";

            // No subtree means nothing to retire, but still bump the tombstone
            // state version so cache invalidation is unconditional at merge time.
            // Variant B goes on with the empty set: the re-fly's own ReputationPenalty
            // loss rows are tombstoned whatever the replaced side retires, which is what
            // the design section 2.12 dominance check modeled.
            if ((subtreeIds == null || subtreeIds.Count == 0)
                && lossSwapVariant != LossSwapVariant.B)
            {
                ParsekLog.Info(LedgerSwapTag,
                    "Tombstoned 0 career actions (Contract=0, Milestone=0, Facility=0, " +
                    "Strategy=0, ScienceSpending=0, Science=0, Funds=0, Reputation=0, Kerbal=0, Other=0); " +
                    "0 excluded (Seed=0, Rollout=0)");
                ParsekLog.Info(Tag,
                    "Supersede tombstone effects: tombstoned 0 recording-scoped career actions; ELS unchanged.");
                scenario.BumpTombstoneStateVersion();
                CrewReservationManager.RecomputeAfterTombstones();
                return;
            }

            // Steps 2-5 (scope filter, pre-rewind keep, already-tombstoned skip,
            // eligibility) live in BuildRetireSet so the section 2.12 value gate reads
            // exactly the rows this merge writes.
            var alreadyTombstoned = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < scenario.LedgerTombstones.Count; i++)
            {
                var t = scenario.LedgerTombstones[i];
                if (t == null || string.IsNullOrEmpty(t.ActionId)) continue;
                alreadyTombstoned.Add(t.ActionId);
            }

            double rewindCutoffUT = ComputeTombstoneRewindCutoffUT(marker);
            RetireSetScan scan = BuildRetireSet(
                subtreeIds, rewindCutoffUT, Ledger.Actions, alreadyTombstoned, logDecisions: true);
            int preRewindKept = scan.PreRewindKept;
            int deathIntervalsInScopeByEndUT = scan.DeathIntervalsInScopeByEndUT;
            int deathPenaltiesScreenedByDeath = scan.DeathPenaltiesScreenedByDeath;

            int contractCount = 0;
            int milestoneCount = 0;
            int facilityCount = 0;
            int strategyCount = 0;
            int scienceSpendingCount = 0;
            int scienceCount = 0;
            int fundsCount = 0;
            int reputationCount = 0;
            int kerbalCount = 0;
            int otherCount = 0;
            int seedExcluded = scan.SeedExcluded;
            int rolloutExcluded = scan.RolloutExcluded;
            int otherExcluded = scan.OtherExcluded;
            var tombstonedRosterActions = new List<GameAction>();
            HashSet<string> tombstonedScienceSpendingNodeIds = null;

            // Design section 2.12 Rule 2: Variant B keeps the replaced flight's
            // ReputationPenalty loss rows and tombstones the re-fly's own instead.
            bool variantB = lossSwapVariant == LossSwapVariant.B;
            int keptReplacedRepLoss = 0;
            var rowsToTombstone = new List<GameAction>(scan.Rows.Count);
            for (int i = 0; i < scan.Rows.Count; i++)
            {
                var a = scan.Rows[i];
                if (variantB && IsReputationLossRow(a))
                {
                    keptReplacedRepLoss++;
                    continue;
                }
                rowsToTombstone.Add(a);
            }
            // The replaced flight's rows are the head of the list; variant B appends the
            // re-fly attempt's own rows after them, which the undone message must not name.
            int replacedFlightRowCount = rowsToTombstone.Count;
            int tombstonedAttemptRepLoss = 0;
            if (variantB)
            {
                List<GameAction> attemptRepLoss = CollectReFlyAttemptReputationLossRows(
                    CollectCommittedReFlyAttemptRecordingIds(marker));
                for (int i = 0; i < attemptRepLoss.Count; i++)
                {
                    var a = attemptRepLoss[i];
                    if (string.IsNullOrEmpty(a.ActionId) || alreadyTombstoned.Contains(a.ActionId))
                        continue;
                    rowsToTombstone.Add(a);
                    tombstonedAttemptRepLoss++;
                }
            }

            for (int i = 0; i < rowsToTombstone.Count; i++)
            {
                var a = rowsToTombstone[i];
                CountTombstonedByType(a.Type,
                    ref contractCount,
                    ref milestoneCount,
                    ref facilityCount,
                    ref strategyCount,
                    ref scienceSpendingCount,
                    ref scienceCount,
                    ref fundsCount,
                    ref reputationCount,
                    ref kerbalCount,
                    ref otherCount);
                if (a.Type == GameActionType.ScienceSpending &&
                    !string.IsNullOrEmpty(a.NodeId))
                {
                    if (tombstonedScienceSpendingNodeIds == null)
                        tombstonedScienceSpendingNodeIds = new HashSet<string>(
                            StringComparer.Ordinal);
                    tombstonedScienceSpendingNodeIds.Add(a.NodeId);
                }
                string rosterKerbalName;
                if (KerbalsModule.TryGetRosterCreatedKerbalName(a, out rosterKerbalName))
                    tombstonedRosterActions.Add(a);

                var tomb = new LedgerTombstone
                {
                    TombstoneId = "tomb_" + Guid.NewGuid().ToString("N"),
                    ActionId = a.ActionId,
                    RetiringRecordingId = retiringRecordingId,
                    UT = mergeUT,
                    CreatedRealTime = nowIso,
                };
                scenario.LedgerTombstones.Add(tomb);

                ParsekLog.Verbose(LedgerSwapTag,
                    $"tomb={tomb.TombstoneId} action={a.ActionId} type={a.Type} " +
                    $"rec={a.RecordingId} ut={a.UT.ToString("R", CultureInfo.InvariantCulture)}");
            }

            if (variantB)
            {
                ParsekLog.Info(LedgerSwapTag,
                    $"Loss swap variant B applied sess={marker?.SessionId ?? "<no-sess>"} " +
                    $"keptReplacedRepLoss={keptReplacedRepLoss.ToString(CultureInfo.InvariantCulture)} " +
                    $"tombstonedAttemptRepLoss={tombstonedAttemptRepLoss.ToString(CultureInfo.InvariantCulture)} " +
                    $"retiring={retiringRecordingId ?? "<none>"}");
            }

            int tombstoned = contractCount + milestoneCount + facilityCount + strategyCount
                + scienceSpendingCount + scienceCount + fundsCount + reputationCount + kerbalCount + otherCount;
            int excluded = seedExcluded + rolloutExcluded + otherExcluded;

            ParsekLog.Info(LedgerSwapTag,
                $"Tombstoned {tombstoned} career actions " +
                $"(Contract={contractCount}, Milestone={milestoneCount}, " +
                $"Facility={facilityCount}, Strategy={strategyCount}, ScienceSpending={scienceSpendingCount}, " +
                $"Science={scienceCount}, Funds={fundsCount}, Reputation={reputationCount}, " +
                $"Kerbal={kerbalCount}, Other={otherCount}); " +
                $"{excluded} excluded (Seed={seedExcluded}, Rollout={rolloutExcluded}, Other={otherExcluded})");

            // Deliberately a SEPARATE grep-stable line rather than a fourth term in
            // the excluded parens above: the excluded counters report tombstone
            // ELIGIBILITY by action type, while this reports a SCOPE decision taken
            // one step earlier, and the summary line's rendered shape is pinned by
            // harness log contracts.
            ParsekLog.Info(LedgerSwapTag,
                $"PreRewindTombstoneGuard: kept {preRewindKept.ToString(CultureInfo.InvariantCulture)} " +
                $"pre-rewind action(s) attributed to the superseded subtree " +
                $"(cutoffUT={(double.IsNaN(rewindCutoffUT) ? "<none>" : rewindCutoffUT.ToString("R", CultureInfo.InvariantCulture))})");
            ParsekLog.Info(LedgerSwapTag,
                $"PreRewindTombstoneGuard: {deathIntervalsInScopeByEndUT.ToString(CultureInfo.InvariantCulture)} " +
                $"pre-rewind-boarded death interval(s) kept in scope by endUT");
            ParsekLog.Info(LedgerSwapTag,
                $"PreRewindTombstoneGuard: {deathPenaltiesScreenedByDeath.ToString(CultureInfo.InvariantCulture)} " +
                $"KerbalDeath rep penalty row(s) screened by their paired death");
            if (scan.OpenCrewIntervalsInScopeByEndUT > 0)
            {
                ParsekLog.Info(LedgerSwapTag,
                    $"PreRewindTombstoneGuard: {scan.OpenCrewIntervalsInScopeByEndUT.ToString(CultureInfo.InvariantCulture)} " +
                    $"pre-rewind-boarded open-ended crew interval(s) kept in scope by endUT");
            }

            ParsekLog.Info(Tag,
                $"Supersede tombstone effects: tombstoned {tombstoned} recording-scoped career actions; " +
                "contracts/milestones/facilities/strategies/science-spending/science/funds/reputation/kerbals from the old subtree are removed from ELS.");

            AnnounceReFlyUndone(rowsToTombstone.GetRange(0, replacedFlightRowCount), retiringRecordingId);

            scenario.BumpTombstoneStateVersion();

            // Queue tombstoned roster cleanup before the reservation recompute so
            // the next ApplyToRoster pass during RecalculateAndPatchAfterTombstones
            // sees the cleanup work after reservations and ledger-created kerbals
            // have been rebuilt from the post-tombstone ELS.
            if (tombstonedRosterActions.Count > 0)
            {
                if (LedgerOrchestrator.TryEnsureKerbalsModuleForTombstoneRosterCleanup())
                    LedgerOrchestrator.Kerbals.QueueTombstonedRosterKerbals(tombstonedRosterActions);
            }

            // Design §6.6 step 6 / §7.16: reservation walker re-derives so
            // old-subtree crew assignments disappear from reservations.
            CrewReservationManager.RecomputeAfterTombstones();

            RecalculateAfterTombstones(tombstoned, tombstonedScienceSpendingNodeIds);
        }

        private static void RecalculateAfterTombstones(
            int tombstoned,
            IReadOnlyCollection<string> currentTombstonedScienceSpendingNodeIds)
        {
            if (tombstoned <= 0)
                return;

            ParsekLog.Info(Tag,
                $"CommitTombstones: refreshing recalculated KSP state after {tombstoned.ToString(CultureInfo.InvariantCulture)} tombstone(s)");
            LedgerOrchestrator.RecalculateAndPatchAfterTombstones(
                currentTombstonedScienceSpendingNodeIds);
        }

        private static void CountTombstonedByType(
            GameActionType type,
            ref int contract,
            ref int milestone,
            ref int facility,
            ref int strategy,
            ref int scienceSpending,
            ref int science,
            ref int funds,
            ref int reputation,
            ref int kerbal,
            ref int other)
        {
            switch (type)
            {
                case GameActionType.ContractAccept:
                case GameActionType.ContractComplete:
                case GameActionType.ContractParameterComplete:
                case GameActionType.ContractFail:
                case GameActionType.ContractCancel:
                    contract++;
                    break;
                case GameActionType.MilestoneAchievement:
                    milestone++;
                    break;
                case GameActionType.FacilityUpgrade:
                case GameActionType.FacilityRepair:
                case GameActionType.FacilityDestruction:
                    facility++;
                    break;
                case GameActionType.StrategyActivate:
                case GameActionType.StrategyDeactivate:
                    strategy++;
                    break;
                case GameActionType.ScienceSpending:
                // Strategy currency-exchange science leg: counted with the science
                // spendings so the tombstone summary reports it honestly instead of
                // bucketing it into `other`. No log FORMAT change.
                case GameActionType.StrategyScienceDebit:
                    scienceSpending++;
                    break;
                case GameActionType.ScienceEarning:
                // Strategy currency-converter science yield: counted with the science
                // earnings, the direction it actually moves the pool.
                case GameActionType.StrategyScienceCredit:
                // Science lab credit: a science earning without a subject.
                case GameActionType.ScienceLabEarning:
                    science++;
                    break;
                case GameActionType.FundsEarning:
                case GameActionType.FundsSpending:
                    funds++;
                    break;
                case GameActionType.ReputationEarning:
                case GameActionType.ReputationPenalty:
                    reputation++;
                    break;
                case GameActionType.KerbalAssignment:
                case GameActionType.KerbalHire:
                case GameActionType.KerbalDismissal:
                case GameActionType.KerbalRescue:
                case GameActionType.KerbalStandIn:
                case GameActionType.KerbalRecovered:
                    kerbal++;
                    break;
                default:
                    other++;
                    break;
            }
        }

        private static void CountExcludedByType(
            GameAction action,
            ref int seed,
            ref int rollout,
            ref int other)
        {
            if (action == null)
            {
                other++;
                return;
            }

            if (RecalculationEngine.IsSeedType(action.Type))
            {
                seed++;
                return;
            }

            if (action.Type == GameActionType.FundsSpending
                && action.FundsSpendingSource == FundsSpendingSource.VesselBuild)
            {
                rollout++;
                return;
            }

            other++;
        }

        /// <summary>
        /// Design invariant for re-fly merge supersede targets: the recording
        /// pointed at by <see cref="RecordingSupersedeRelation.NewRecordingId"/>
        /// must have playable trajectory payload AND a non-null terminal
        /// state. Returns true iff the target satisfies both clauses;
        /// otherwise <paramref name="reason"/> carries one of "null recording",
        /// "null Points", "empty Points", or "null TerminalState".
        ///
        /// <para>
        /// WHAT THIS MEASURES, precisely (REFLY-CONCLUSION-SKIPS-APPENDRELATIONS,
        /// 2026-08-11). This is a PLAYABLE-PAYLOAD test, not a literal "was it
        /// flown" test, and the two are different predicates:
        /// </para>
        /// <list type="bullet">
        ///   <item><description>
        ///     A provisional CAN be flown and still fail here. S4.2's run flew the
        ///     re-fly vessel for ~0.4 s of game time and attributed GameState
        ///     events (a crew status change, an Orbit milestone) to the recording,
        ///     yet the sampler never emitted a point — <c>points=0</c>, refused.
        ///     "Unflown" in the outcome token is shorthand for "carries nothing the
        ///     timeline could play", which is the property that actually matters.
        ///   </description></item>
        ///   <item><description>
        ///     The pre-Re-Fly anchor trajectory is NOT payload. A refused
        ///     provisional commonly logs <c>PRE_REFLY_ANCHOR written: points=4</c>
        ///     while <c>Points.Count == 0</c>: the anchor is a COPY of the origin's
        ///     pre-rewind tail, held in <c>PreReFlyAnchorPoints</c> for rendering,
        ///     not the attempt's own flight. Reading that 4 as "it flew" is the
        ///     exact misread the finding warned about, which is why the refusal
        ///     line now prints both numbers side by side.
        ///   </description></item>
        ///   <item><description>
        ///     This test and <c>ParsekFlight.IsZeroPointLeaf</c> (Points +
        ///     OrbitSegments + playable sections + SurfacePos) now agree on
        ///     sections: both read payload through
        ///     <c>PlaybackTrajectoryBoundsResolver.HasAuthoredRenderablePayload</c>, so a
        ///     section-authoritative recording can no longer be judged empty by the
        ///     prune while the merge accepts it. The divergence is NARROWED, not
        ///     gone, and remains one-directional: <c>SurfacePos</c> counts as
        ///     "not empty" in the prune and is NOT payload here. A recording whose
        ///     only surface is <c>SurfacePos</c> is therefore still kept by the prune
        ///     and still refused by the merge — the safe direction (keep, don't
        ///     supersede). Any prune that removes a recording the merge would accept
        ///     must defer to this predicate — see
        ///     <c>ReFlyConclusionRoute.ClassifyProvisionalPrune</c>, whose guard
        ///     stays as belt-and-braces even now that the section term is shared.
        ///   </description></item>
        ///   <item><description>
        ///     A section carrying ONLY <c>bodyFixedFrames</c> (no <c>frames</c>, no
        ///     <c>checkpoints</c>) IS payload, at two or more samples — the
        ///     parent-anchored primary playback surface, which
        ///     <c>DebrisRelativeRecorderPolicy</c> has always treated as renderable
        ///     coverage (BODYFIXEDFRAMES-INVISIBLE-TO-BOTH-EMPTINESS-PREDICATES). One
        ///     sample is NOT payload: the shadow renderer interpolates, so a single
        ///     body-fixed point cannot cover a span. Read through the separate
        ///     <c>HasAuthoredRenderablePayload</c> rather than a widened
        ///     <c>HasPlayablePayload</c>, which also gates the bounds walk and would
        ///     then index an empty <c>frames</c> list.
        ///   </description></item>
        /// </list>
        /// </summary>
        internal static bool ValidateSupersedeTarget(Recording rec, out string reason)
        {
            if (rec == null)
            {
                reason = "null recording";
                return false;
            }
            bool hasPlayablePayload = HasPlayableSupersedePayload(rec);
            if (rec.Points == null && !hasPlayablePayload)
            {
                reason = "null Points";
                return false;
            }
            if (!hasPlayablePayload)
            {
                reason = "empty Points";
                return false;
            }
            if (!rec.TerminalStateValue.HasValue)
            {
                reason = "null TerminalState";
                return false;
            }
            reason = null;
            return true;
        }

        /// <summary>
        /// The merge's supersede-source validation for a Re-Fly session's provisional
        /// (REFLY-SESSION-EVA-CANNOT-SUPERSEDE). The provisional is the recording the
        /// marker names: the fork the recorder started on at the rewind point. When the
        /// player goes EVA from it (or a stock Switch-To splits it), the recorder ENDS
        /// the fork at that branch point with no terminal and the vessel flies on as a
        /// continuation, so the vessel's real ending lives where the slot walk
        /// (<see cref="EffectiveState.WalkSlotVessel"/>, the same walk every slot
        /// consumer reads the slot's tip through) lands. This predicate reads:
        /// <list type="bullet">
        ///   <item><description>payload: on the provisional, on the walked tip, or on
        ///   any vessel segment the walk stood on (a fork stepped out of at the rewind
        ///   instant holds no sample; the flight is on the continuation);</description></item>
        ///   <item><description>terminal: on the walked tip.</description></item>
        /// </list>
        /// When the walk takes no hop it is exactly <see cref="ValidateSupersedeTarget"/>
        /// on the provisional (same reasons), so a placeholder, an unflown provisional,
        /// a docked fork (closed <c>Docked</c>) and a staging fork (keeps its id through a
        /// tree-branching split) decide as before. A walk that STOPS at a real separation
        /// (Undock / JointBreak / Breakup / a foreign Board) leaves the tip on the fork;
        /// the marker overload below decides whether that stop concludes the slot.
        /// <para>
        /// Rows still name the provisional as <c>NewRecordingId</c>: it is the HEAD of
        /// the new flight, and the slot tip is reached from it through the same walk
        /// (<c>EffectiveState.EffectiveTipRecordingId</c>).
        /// </para>
        /// <para>
        /// The marker overload adds one more way to conclude
        /// (REFLY-SESSION-UNDOCK-CANNOT-SUPERSEDE): a walked tip with no terminal whose
        /// walk STOPPED at a separation THIS session authored
        /// (<see cref="IsSessionSeparationStop"/>). An undock ends the parent recording
        /// at the Undock split with its terminal untouched, and the slot walk stops at a
        /// separation by design (section 1.6), so the vessel's flight for this slot ends
        /// there. Without a marker (or with a legacy marker carrying no pre-session
        /// baseline) the rule cannot prove the separation belongs to the session and
        /// the refusal stands.
        /// </para>
        /// </summary>
        internal static bool ValidateReFlySessionSupersedeSource(
            Recording provisional, RecordingTree treeContext,
            out string reason, out SlotVesselWalk walk)
            => ValidateReFlySessionSupersedeSource(
                provisional, treeContext, null, out reason, out walk, out _);

        internal static bool ValidateReFlySessionSupersedeSource(
            Recording provisional, RecordingTree treeContext, ReFlySessionMarker marker,
            out string reason, out SlotVesselWalk walk, out BranchPoint sessionSeparation)
        {
            walk = null;
            sessionSeparation = null;
            if (provisional == null)
            {
                reason = "null recording";
                return false;
            }

            walk = EffectiveState.WalkSlotVessel(
                provisional, treeContext, followOwnEvaBoard: true, collectDetail: true);
            Recording tip = walk?.Tip;
            if (tip == null || ReferenceEquals(tip, provisional))
            {
                if (ValidateSupersedeTarget(provisional, out reason))
                    return true;
                // Only the missing-terminal refusal can be answered by a session
                // separation; a payload refusal (placeholder / unflown) always stands.
                if (string.Equals(reason, "null TerminalState", StringComparison.Ordinal)
                    && IsSessionSeparationStop(walk, marker, treeContext, out sessionSeparation))
                {
                    reason = null;
                    return true;
                }
                return false;
            }

            if (!HasPlayableSupersedePayload(provisional)
                && !HasPlayableSupersedePayload(tip)
                && !WalkedVesselSegmentHasPayload(walk, provisional, treeContext))
            {
                reason = provisional.Points == null ? "null Points" : "empty Points";
                return false;
            }
            if (!tip.TerminalStateValue.HasValue
                && !IsSessionSeparationStop(walk, marker, treeContext, out sessionSeparation))
            {
                reason = "null TerminalState";
                return false;
            }
            reason = null;
            return true;
        }

        /// <summary>
        /// True when <paramref name="walk"/> stopped, on its tip, at a vessel SEPARATION
        /// (<see cref="BranchPointType.Undock"/>, <see cref="BranchPointType.JointBreak"/>,
        /// <see cref="BranchPointType.Breakup"/>) that the live Re-Fly session authored:
        /// the branch point is not in <see cref="ReFlySessionMarker.PreSessionBranchPointIds"/>
        /// and names the tip as a parent. Those are exactly the section 4.9 rule 2
        /// structural mutations, so a merge that concludes here also seals the slot.
        /// False for a null walk / marker, a legacy marker with no baseline, a walk that
        /// stopped at no branch point, a Dock / Board / EVA stop, or an unresolved point.
        /// </summary>
        internal static bool IsSessionSeparationStop(
            SlotVesselWalk walk, ReFlySessionMarker marker, RecordingTree treeContext,
            out BranchPoint separation)
        {
            separation = null;
            if (walk?.Tip == null || marker == null) return false;
            if (marker.PreSessionBranchPointIds == null) return false;
            string bpId = walk.StopBranchPointId;
            if (string.IsNullOrEmpty(bpId)) return false;
            if (marker.PreSessionBranchPointIds.Contains(bpId)) return false;

            RecordingTree tree = EffectiveState.ResolveOwningTree(walk.Tip, treeContext);
            BranchPoint bp = EffectiveState.FindBranchPointByIdInTree(tree, bpId);
            if (bp == null) return false;
            if (bp.Type != BranchPointType.Undock
                && bp.Type != BranchPointType.JointBreak
                && bp.Type != BranchPointType.Breakup)
                return false;
            if (bp.ParentRecordingIds == null
                || !bp.ParentRecordingIds.Contains(walk.Tip.RecordingId))
                return false;
            separation = bp;
            return true;
        }

        private static bool WalkedVesselSegmentHasPayload(
            SlotVesselWalk walk, Recording provisional, RecordingTree treeContext)
        {
            if (walk == null) return false;
            RecordingTree tree = EffectiveState.ResolveOwningTree(provisional, treeContext);
            var ids = walk.VesselRecordingIds;
            for (int i = 0; i < ids.Count; i++)
            {
                Recording segment = null;
                if (tree?.Recordings != null)
                    tree.Recordings.TryGetValue(ids[i], out segment);
                if (segment == null)
                    segment = EffectiveState.FindCommittedRecordingByIdRaw(ids[i]);
                if (HasPlayableSupersedePayload(segment))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Grep-stable walk evidence for the Re-Fly session supersede decision:
        /// which recording carried the ending, which hops the walk took, and why it
        /// stopped. Safe on a null walk.
        /// </summary>
        internal static string DescribeSessionWalk(SlotVesselWalk walk)
        {
            var ic = CultureInfo.InvariantCulture;
            if (walk == null)
                return "terminalRec=<none> walkStop=<none>";
            Recording tip = walk.Tip;
            return $"terminalRec={tip?.RecordingId ?? "<none>"} " +
                   $"terminal={(tip != null && tip.TerminalStateValue.HasValue ? tip.TerminalStateValue.Value.ToString() : "<null>")} " +
                   $"evaHops={walk.EvaHops.ToString(ic)} " +
                   $"boardHops={walk.BoardHops.ToString(ic)} " +
                   $"switchHops={walk.SwitchHops.ToString(ic)} " +
                   $"walkStop={walk.StopReason ?? "<none>"} " +
                   $"walkStopBp={walk.StopBranchPointId ?? "<none>"}";
        }

        /// <summary>
        /// Grep-stable measured evidence for a supersede-target decision: exactly
        /// the surfaces <see cref="ValidateSupersedeTarget"/> reads, plus the
        /// pre-Re-Fly anchor point count that is easy to mistake for flight data.
        /// Pure and allocation-light; safe on a null recording.
        /// </summary>
        internal static string DescribeSupersedePayload(Recording rec)
        {
            var ic = CultureInfo.InvariantCulture;
            if (rec == null)
                return "points=<null-rec>";

            int points = rec.Points != null ? rec.Points.Count : 0;
            int orbitSegments = rec.OrbitSegments != null ? rec.OrbitSegments.Count : 0;
            int trackSections = rec.TrackSections != null ? rec.TrackSections.Count : 0;
            int playableSections = 0;
            // Body-fixed-primary sections are counted SEPARATELY rather than folded into
            // playableSections: that token's rendered meaning ("sections the frames /
            // checkpoints walk can read") is measured in an archived run, and the merge
            // verdict now also turns on the body-fixed surface. Two numbers explain the
            // decision; one redefined number would silently restate it.
            int bodyFixedSections = 0;
            if (rec.TrackSections != null)
            {
                for (int i = 0; i < rec.TrackSections.Count; i++)
                {
                    if (PlaybackTrajectoryBoundsResolver.HasPlayablePayload(rec.TrackSections[i]))
                        playableSections++;
                    else if (PlaybackTrajectoryBoundsResolver.HasAuthoredRenderablePayload(
                                 rec.TrackSections[i]))
                        bodyFixedSections++;
                }
            }
            int anchorPoints = rec.PreReFlyAnchorPoints != null
                ? rec.PreReFlyAnchorPoints.Count
                : 0;

            return $"points={points.ToString(ic)} " +
                   $"orbitSegments={orbitSegments.ToString(ic)} " +
                   $"trackSections={trackSections.ToString(ic)} " +
                   $"playableSections={playableSections.ToString(ic)} " +
                   $"bodyFixedSections={bodyFixedSections.ToString(ic)} " +
                   $"preReFlyAnchorPoints={anchorPoints.ToString(ic)} " +
                   $"terminal={(rec.TerminalStateValue.HasValue ? rec.TerminalStateValue.Value.ToString() : "<null>")}";
        }

        /// <summary>
        /// REFLY-CONCLUSION-SKIPS-APPENDRELATIONS: the INTENTIONAL conclusion for a
        /// Re-Fly session whose provisional was retired by a leaf-prune pass
        /// because it carried nothing the merge could accept.
        ///
        /// <para>
        /// It runs the same machinery the journaled merge runs — the caller has
        /// already established, through <c>ReFlyConclusionRoute.Classify</c>, that
        /// <paramref name="retired"/> cannot pass
        /// <see cref="ValidateSupersedeTarget"/>, so
        /// <see cref="AppendRelations"/> takes its named
        /// <c>outcome=refused-unflown-provisional</c> branch and returns before
        /// touching a single row, and <see cref="CommitTombstones"/> then scans an
        /// empty subtree. The point of routing through them anyway is that the log
        /// tells the truth: the supersede/tombstone decision was MADE, and made the
        /// same way it would have been made had the recording survived the prune.
        /// </para>
        ///
        /// <para>
        /// NO merge journal, deliberately. <see cref="MergeJournalOrchestrator"/>'s
        /// checkpoints exist to make a multi-step DURABLE mutation atomic
        /// (migrate → split → rows → tombstones → MergeState flip → RP reap). This
        /// route writes none of those. Its mutations are clearing the marker, dropping the
        /// retired provisional's crew rows and re-homing its other ledger tags
        /// (<see cref="Ledger.ClearRecordingTagForRecording"/>), all in memory until the ONE
        /// save the merge dialog makes after them, so disk holds either the state before the
        /// merge, with the session still live, or the finished one. Opening
        /// a journal for it would add five synchronous saves and a Begin-rollback
        /// window around a no-op — and the origin split it performs at step 1.5 would
        /// carve HEAD / TIP out of a recording that nothing is going to supersede.
        /// </para>
        ///
        /// <para>
        /// RewindPoints are deliberately left untouched: nothing was flown, so the
        /// separation is exactly as re-flyable as it was before the attempt, and
        /// this route must not delete a quicksave the player never spent.
        /// </para>
        ///
        /// <para>
        /// Returns false without clearing the marker if the refusal did NOT hold
        /// (rows were written) — that would mean the classification was wrong, and
        /// leaving the marker sends the session back to the load-time sweep rather
        /// than half-concluding it.
        /// </para>
        /// </summary>
        internal static bool ConcludeRetiredProvisional(
            ReFlySessionMarker marker, Recording retired, string retireReason,
            LossSwapVariant lossSwapVariant = LossSwapVariant.A)
        {
            if (marker == null || retired == null)
            {
                ParsekLog.Warn(Tag,
                    "ConcludeRetiredProvisional: null marker or retired provisional — nothing to conclude");
                return false;
            }

            var scenario = ParsekScenario.Instance;
            if (ReferenceEquals(null, scenario))
            {
                ParsekLog.Warn(Tag,
                    "ConcludeRetiredProvisional: no ParsekScenario instance — nothing to conclude");
                return false;
            }

            string sessionId = marker.SessionId ?? "<no-id>";
            string retiredId = retired.RecordingId ?? "<no-id>";
            var ic = CultureInfo.InvariantCulture;

            // Refuse BEFORE AppendRelations, not after: a retired recording that
            // validates would have rows written for it, and there is no clean way
            // to unwind those outside the merge journal. The caller's
            // ReFlyConclusionRoute.Classify already screens this; the duplicate
            // check is what makes "this route never writes a row" a property of
            // this method rather than of its call site.
            // Same predicate AppendRelations applies below, so "this route never writes
            // a row" holds by construction (a retired provisional has left its tree, so
            // the walk takes no hop and this is the raw check).
            string validationReason;
            if (ValidateReFlySessionSupersedeSource(
                    retired, null, marker, out validationReason, out _, out _))
            {
                ParsekLog.Warn(Tag,
                    $"ConcludeRetiredProvisional: refusing the no-op route — provisional " +
                    $"{retiredId} validates as a supersede target ({DescribeSupersedePayload(retired)}) " +
                    $"sess={sessionId}; leaving the marker in place for the load-time sweep");
                return false;
            }

            if (scenario.RecordingSupersedes == null)
                scenario.RecordingSupersedes = new List<RecordingSupersedeRelation>();
            if (scenario.LedgerTombstones == null)
                scenario.LedgerTombstones = new List<LedgerTombstone>();

            int rowsBefore = scenario.RecordingSupersedes.Count;
            int tombstonesBefore = scenario.LedgerTombstones.Count;

            IReadOnlyCollection<string> subtree = AppendRelations(marker, retired, scenario);
            int rowsWritten = scenario.RecordingSupersedes.Count - rowsBefore;
            if (rowsWritten != 0 || (subtree != null && subtree.Count != 0))
            {
                // Unreachable given the pre-check above validates the same
                // object with the same deterministic predicate and nothing
                // mutates it in between. If it ever fires, the rows point at a
                // recording that is detached from every tree, which is exactly
                // the ERS-poisoning shape ValidateSupersedeTarget exists to
                // stop — so undo them rather than bailing on top of them.
                if (rowsWritten > 0)
                    scenario.RecordingSupersedes.RemoveRange(rowsBefore, rowsWritten);
                ParsekLog.Warn(Tag,
                    $"ConcludeRetiredProvisional: expected a refusal but AppendRelations wrote " +
                    $"{rowsWritten.ToString(ic)} row(s) over subtree={(subtree?.Count ?? 0).ToString(ic)} " +
                    $"sess={sessionId} provisional={retiredId} — rolled the rows back and left the " +
                    "marker in place for the load-time sweep instead of concluding");
                return false;
            }

            double ut = SafeNow();
            string nowIso = DateTime.UtcNow.ToString("o");
            CommitTombstones(marker, subtree, retiredId, ut, nowIso, scenario, lossSwapVariant);
            int tombstonesWritten = scenario.LedgerTombstones.Count - tombstonesBefore;

            // Retire-time tag re-home. The provisional is being retired and will not exist
            // after this, so any ledger row still tagged to it is untagged HERE. NOT cosmetic
            // tidying: RecordingId is the tombstone scoping key
            // (TombstoneAttributionHelper.InSupersedeScope — bare subtree-id containment, no UT
            // guard of its own; the write-set's separate pre-rewind screen protects only rows
            // earned before the rewind point) and FundsEarning / ScienceEarning are
            // tombstone-eligible, so a row left
            // pointing at a retired id can be swept into a later supersede subtree and a REAL
            // payout tombstoned away. Clearing the tag keeps the row and its career effect —
            // the same shape PreserveIrreversibleLiveGameplayOnDiscard produces. Accepted
            // exposure: the untagged row becomes eligible for PruneOrphanActionsAfterUT,
            // identical to the exposure the existing discard re-home already accepts.
            // A crew row says who flew the recording, so it goes with it: untagged it would
            // hold the crew for a flight that never was.
            int crewRowsRemoved = string.IsNullOrEmpty(retired.RecordingId)
                ? 0
                : Ledger.RemoveWhere(
                    a => a.Type == GameActionType.KerbalAssignment
                        && string.Equals(a.RecordingId, retired.RecordingId, StringComparison.Ordinal),
                    "refly-concluded-no-supersede").Count;
            int tagsCleared = Ledger.ClearRecordingTagForRecording(retired.RecordingId);

            ClearPreReFlyAnchorSnapshotsForSession(marker.SessionId);
            CommitSkippedRecoveriesOnMerge(marker, "SupersedeCommit:concluded-no-supersede");
            ParsekScenario.KeepSessionTreeReplaying(marker, null, duringLoad: false, sessionEnd: "concluded-no-supersede");
            scenario.ClearActiveReFlySessionMarker("marker-cleared");
            scenario.BumpSupersedeStateVersion();
            ReFlyRevertButtonGate.Apply("SupersedeCommit:concluded-no-supersede");

            ParsekLog.Info(Tag,
                $"ConcludeRetiredProvisional outcome=concluded-no-supersede " +
                $"sess={sessionId} provisional={retiredId} " +
                $"origin={marker.OriginChildRecordingId ?? "<none>"} " +
                $"supersedeTarget={marker.SupersedeTargetId ?? "<none>"} " +
                $"retireReason={retireReason ?? "<none>"} " +
                $"rows={rowsWritten.ToString(ic)} " +
                $"tombstones={tombstonesWritten.ToString(ic)} " +
                $"ledgerTagsCleared={tagsCleared.ToString(ic)} " +
                $"crewRowsRemoved={crewRowsRemoved.ToString(ic)} " +
                $"{DescribeSupersedePayload(retired)} — the attempt produced nothing the " +
                "timeline could play, so the origin stays effective and the session is " +
                "concluded here rather than left for the load-time sweep");
            ParsekLog.Info("ReFlySession",
                $"End reason=concluded-no-supersede sess={sessionId} provisional={retiredId} " +
                $"origin={marker.OriginChildRecordingId ?? "<none>"}");
            return true;
        }

        /// <summary>
        /// The merge's emptiness predicate. Section payload is read through
        /// <see cref="PlaybackTrajectoryBoundsResolver.HasAuthoredRenderablePayload"/>,
        /// which counts a parent-anchored section's <c>bodyFixedFrames</c> primary
        /// surface (>= 2 samples) alongside <c>frames</c> / <c>checkpoints</c>
        /// (BODYFIXEDFRAMES-INVISIBLE-TO-BOTH-EMPTINESS-PREDICATES). Kept identical to
        /// the prune's <c>ParsekFlight.HasPlayableTrackSection</c> so the two predicates
        /// keep agreeing on sections; the remaining one-directional divergence is
        /// <c>SurfacePos</c>, which is payload to the prune only (keep, don't supersede).
        /// </summary>
        private static bool HasPlayableSupersedePayload(Recording rec)
        {
            if (rec == null)
                return false;
            if (rec.Points != null && rec.Points.Count > 0)
                return true;
            if (rec.OrbitSegments != null && rec.OrbitSegments.Count > 0)
                return true;
            if (rec.TrackSections != null)
            {
                for (int i = 0; i < rec.TrackSections.Count; i++)
                {
                    if (PlaybackTrajectoryBoundsResolver.HasAuthoredRenderablePayload(rec.TrackSections[i]))
                        return true;
                }
            }

            return false;
        }

        private static bool RelationExists(
            List<RecordingSupersedeRelation> relations, string oldId, string newId)
        {
            if (relations == null || relations.Count == 0) return false;
            for (int i = 0; i < relations.Count; i++)
            {
                var rel = relations[i];
                if (rel == null) continue;
                if (string.Equals(rel.OldRecordingId, oldId, StringComparison.Ordinal)
                    && string.Equals(rel.NewRecordingId, newId, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        private static double SafeNow()
        {
            try
            {
                return Planetarium.GetUniversalTime();
            }
            catch
            {
                // Unit tests outside Unity: Planetarium is unavailable.
                return 0.0;
            }
        }

        /// <summary>
        /// Called on every path that ends a Re-Fly session as MERGED, before its marker is
        /// cleared: the recoveries the session skipped
        /// (<see cref="ReFlySessionMarker.SkippedRecoveries"/>) happened in the timeline the
        /// merge keeps, so each becomes a <see cref="GameActionType.VesselRecovered"/> row on the
        /// committed predicted endings of its launch
        /// (<see cref="LedgerOrchestrator.RecordMergedSessionRecovery"/>), which the
        /// predicted-crash pass converts (todo ABANDONED-STAGE-CRASH-PASS-SKIPPED-RECOVERY).
        /// A Discard never calls it. Idempotent (the rows dedup per recording). Returns rows written.
        /// </summary>
        internal static int CommitSkippedRecoveriesOnMerge(ReFlySessionMarker marker, string context)
        {
            List<ReFlySkippedRecovery> skipped = marker?.SkippedRecoveries;
            if (skipped == null || skipped.Count == 0)
                return 0;
            string sess = marker.SessionId ?? "<no-id>";
            int written = 0;
            for (int i = 0; i < skipped.Count; i++)
            {
                ReFlySkippedRecovery r = skipped[i];
                if (r == null) continue;
                try
                {
                    written += LedgerOrchestrator.RecordMergedSessionRecovery(
                        r.LaunchGuid, r.RecoveryUT, r.VesselName, r.VesselPersistentId,
                        (context ?? "merge") + ":sess=" + sess);
                }
                catch (Exception ex)
                {
                    // A merge must never fail on this bookkeeping.
                    ParsekLog.Warn("Supersede",
                        $"Skipped recovery not recorded on merge: sess={sess} " +
                        $"guid={r.LaunchGuid} {ex.GetType().Name}: {ex.Message}");
                }
            }
            ParsekLog.Info("Supersede",
                $"Skipped recoveries recorded on merge: sess={sess} " +
                $"entries={skipped.Count.ToString(CultureInfo.InvariantCulture)} " +
                $"rowsWritten={written.ToString(CultureInfo.InvariantCulture)} context={context ?? "(none)"}");
            return written;
        }
    }
}
