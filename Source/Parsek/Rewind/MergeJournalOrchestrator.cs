using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Phase 10 of Rewind-to-Staging (design §5.8, §6.6, §6.9 step 2, §10.8):
    /// journaled staged-commit orchestrator for merging a re-fly session. Wraps
    /// the in-memory <see cref="SupersedeCommit"/> steps in named crash-recovery
    /// checkpoints, persists the stable merge-path barriers to disk, and
    /// exposes the load-time finisher that resumes an interrupted merge.
    ///
    /// <para>
    /// The 14 granular design-doc steps are consolidated into the following
    /// named phases (see <see cref="MergeJournal.Phases"/>):
    /// <c>Begin → Split → Supersede → Tombstone → Finalize → Durable1Done →
    /// RpReap → MarkerCleared → Durable2Done</c>. The <b>Split</b> phase was
    /// introduced by Task A5 in <c>fix-supersede-identity-scope</c>; the
    /// remaining phases are unchanged.
    /// </para>
    ///
    /// <para>
    /// Crash-recovery contract (updated by Task A5):
    /// <list type="bullet">
    ///   <item><description><see cref="MergeJournal.Phases.Begin"/> and
    ///   <see cref="MergeJournal.Phases.TreeMerge"/> - drive forward. The attempt's tree
    ///   committed before the journal was written and the fork migration runs before the
    ///   Begin save, so the Begin save already holds the whole committed attempt; nothing
    ///   on disk is a pre-merge snapshot to roll back to.</description></item>
    ///   <item><description><see cref="MergeJournal.Phases.Split"/> through
    ///   <see cref="MergeJournal.Phases.Finalize"/> — drive-forward via idempotent
    ///   re-run inside <see cref="CompleteFromPostDurable"/>. Every step is
    ///   designed to be re-executable: <see cref="RecordingTreeSplitter.SplitOriginAtRewindUT"/>
    ///   detects an existing TIP and skips re-creation; <see cref="SupersedeCommit.AppendRelations"/>
    ///   skips existing rows; <see cref="SupersedeCommit.CommitTombstones"/> dedups via
    ///   <c>alreadyTombstoned</c>; <see cref="SupersedeCommit.FlipMergeStateAndClearTransient"/>
    ///   is value-write idempotent.</description></item>
    ///   <item><description><see cref="MergeJournal.Phases.Durable1Done"/> onward —
    ///   the tail completion path (reap, marker clear, journal clear, durable saves
    ///   2 and 3). Same forward-completion path; the journal is the source of truth
    ///   for where to resume.</description></item>
    /// </list>
    /// </para>
    ///
    /// <para>
    /// Side-effects:
    /// <see cref="RecordingSupersedeRelation"/> append via
    /// <see cref="SupersedeCommit.AppendRelations"/>;
    /// <see cref="LedgerTombstone"/> append via
    /// <see cref="SupersedeCommit.CommitTombstones"/>;
    /// <see cref="Recording.MergeState"/> flip via
    /// <see cref="SupersedeCommit.FlipMergeStateAndClearTransient"/>;
    /// <see cref="CrewReservationManager.RecomputeAfterTombstones"/>;
    /// <see cref="ParsekScenario.ActiveReFlySessionMarker"/> clear;
    /// <see cref="ParsekScenario.ActiveMergeJournal"/> write + clear;
    /// scenario state-version bumps via
    /// <see cref="ParsekScenario.BumpSupersedeStateVersion"/> +
    /// <see cref="ParsekScenario.BumpTombstoneStateVersion"/>;
    /// five persistent saves at the stable barriers (pluggable via
    /// <see cref="DurableSaveForTesting"/> / <see cref="SaveGameForTesting"/>):
    /// Begin (after the fork migration), Split, Durable1Done, Durable2Done, and the
    /// final cleared state.
    /// </para>
    ///
    /// <para>
    /// Phase 11 extends the RpReap checkpoint: after the session-provisional
    /// flag is flipped (<see cref="TagRpsForReap"/>), the reaper
    /// (<see cref="RewindPointReaper.ReapOrphanedRPs"/>) deletes the quicksave
    /// file + scenario entry + BranchPoint back-reference for any RP whose
    /// slots all resolve to <see cref="MergeState.Immutable"/>. RPs with an
    /// open slot (NotCommitted / CommittedProvisional) stay put for a later
    /// pass.
    /// </para>
    /// </summary>
    internal static class MergeJournalOrchestrator
    {
        private const string Tag = "MergeJournal";

        /// <summary>
        /// Phase enum mirroring <see cref="MergeJournal.Phases"/> string
        /// constants. Used for orchestrator-internal decisions + the test-only
        /// <see cref="FaultInjectionPoint"/> hook; the on-disk string is what
        /// ultimately drives the finisher.
        /// </summary>
        internal enum Phase
        {
            None,
            Begin,
            // Bug fix-refly-abandon-and-fork-persist §Bug2b: inserted between
            // Begin and Split. Enum order matches the string-constants order
            // in MergeJournal.Phases so a literal cast of Phase.TreeMerge to
            // the string "TreeMerge" is consistent.
            TreeMerge,
            Split,
            Supersede,
            Tombstone,
            Finalize,
            Durable1Done,
            RpReap,
            MarkerCleared,
            Durable2Done,
            Complete,
        }

        /// <summary>
        /// Test seam: when non-null, <see cref="RunMerge"/> throws
        /// <see cref="FaultInjectionException"/> immediately after advancing
        /// the journal to the matching phase. Unit tests use this to simulate
        /// the five crash-recovery windows defined in §6.6 and then call
        /// <see cref="RunFinisher"/> to exercise the recovery path.
        /// </summary>
        internal static Phase? FaultInjectionPoint;

        /// <summary>
    /// Test seam: when non-null, replaces the durable-checkpoint behavior with
    /// the injected callback.
    ///
    /// <para>
    /// Production <see cref="RunMerge"/> persists the stable barriers
    /// (<c>Begin</c>, <c>Durable1Done</c>, <c>Durable2Done</c>, and
    /// <c>Complete</c>) by synchronously saving <c>persistent.sfs</c>.
    /// <see cref="RunFinisher"/> intentionally does NOT do that because it
    /// executes during <see cref="ParsekScenario.OnLoad"/> and must not
    /// re-enter <c>OnSave</c>.
    /// </para>
    /// </summary>
        internal static Action<string> DurableSaveForTesting;

        /// <summary>
        /// Test seam for the production persistent-save call used by
        /// <see cref="RunMerge"/>'s stable durability barriers.
        /// </summary>
        internal static Func<string, string, SaveMode, string> SaveGameForTesting;

        /// <summary>
        /// Clears all test seams. Called from the <c>Dispose</c> of any test
        /// class that touched <see cref="FaultInjectionPoint"/> or
        /// <see cref="DurableSaveForTesting"/>.
        /// </summary>
        internal static void ResetTestOverrides()
        {
            FaultInjectionPoint = null;
            DurableSaveForTesting = null;
            SaveGameForTesting = null;
            RecalcAfterMarkerClearedForTesting = null;
            PostMergeOptimizationPassForTesting = null;
        }

        /// <summary>
        /// Exception thrown by the fault-injection hook. Only surfaces in
        /// tests; production code never raises this type.
        /// </summary>
        internal sealed class FaultInjectionException : Exception
        {
            public Phase InjectedPhase { get; }
            public FaultInjectionException(Phase phase)
                : base($"MergeJournalOrchestrator fault injected at phase={phase}")
            {
                InjectedPhase = phase;
            }
        }

        /// <summary>
        /// Drives the staged-commit merge sequence (design §6.6 steps 1-14).
        /// Returns <c>true</c> on success, <c>false</c> on early no-op (null
        /// inputs or no live scenario). Exceptions propagate so the caller
        /// (currently <see cref="MergeDialog.MergeCommit"/>) can log-and-toast;
        /// the persisted <see cref="MergeJournal"/> ensures the next load
        /// resumes the merge from the last checkpoint.
        /// </summary>
        internal static bool RunMerge(ReFlySessionMarker marker, Recording provisional)
            => RunMerge(marker, provisional, LossSwapVariant.A);

        /// <summary>
        /// <see cref="RunMerge(ReFlySessionMarker, Recording)"/> with the loss-swap
        /// variant the merge dialog's dominance check chose (design section 2.12 Rule 2).
        /// The variant is written onto the journal before the Begin durable save, so a
        /// finisher that resumes this merge tombstones the same rows.
        /// </summary>
        internal static bool RunMerge(
            ReFlySessionMarker marker, Recording provisional, LossSwapVariant lossSwapVariant)
        {
            if (marker == null)
            {
                ParsekLog.Warn(Tag, "RunMerge: marker is null — nothing to commit");
                return false;
            }
            if (provisional == null)
            {
                ParsekLog.Warn(Tag, "RunMerge: provisional is null — nothing to commit");
                return false;
            }

            var scenario = ParsekScenario.Instance;
            if (ReferenceEquals(null, scenario))
            {
                ParsekLog.Warn(Tag, "RunMerge: no ParsekScenario instance — nothing to commit");
                return false;
            }

            string sessionId = marker.SessionId ?? "<no-id>";
            string provisionalId = provisional.RecordingId ?? "<no-id>";
            double startedUT = SafeNow();
            string startedRealTime = DateTime.UtcNow.ToString("o");

            SupersedeCommit.PreflightMergeStateClassification(marker, provisional, scenario);

            if (scenario.RecordingSupersedes == null)
                scenario.RecordingSupersedes = new List<RecordingSupersedeRelation>();
            if (scenario.LedgerTombstones == null)
                scenario.LedgerTombstones = new List<LedgerTombstone>();

            // Step 1: the journal (phase=Begin), the fork migration, then the Begin
            // durable save (design section 6.6 step 1 / 10.8). The tree already
            // committed before RunMerge was called (MergeDialog.MergeCommit runs
            // CommitPendingTree, the optimizer and the ledger notify first), so the
            // Begin save holds the committed attempt: its fork, its EVA and payload
            // recordings and their ledger rows. A Begin journal on disk therefore
            // never means "nothing happened yet"; the finisher completes the merge
            // forward from it, like every later phase (design section 6.6 failure
            // recovery matrix, todo MERGE-BEGIN-ROLLBACK-LEAKS-ATTEMPT).
            var journal = new MergeJournal
            {
                JournalId = "mj_" + Guid.NewGuid().ToString("N"),
                SessionId = marker.SessionId,
                TreeId = marker.TreeId,
                Phase = MergeJournal.Phases.Begin,
                StartedUT = startedUT,
                StartedRealTime = startedRealTime,
                LossSwapVariant = lossSwapVariant,
            };
            scenario.ActiveMergeJournal = journal;
            ParsekLog.Info(Tag,
                $"sess={sessionId} phase={MergeJournal.Phases.Begin} lossSwapVariant={lossSwapVariant}");

            // Step 1.4: Bug fix-refly-abandon-and-fork-persist §Bug2b -
            // migrate the in-place-continuation fork from the active tree
            // into the committed tree BEFORE the Begin save and before the
            // splitter mutates the committed tree's contents. Without this, the
            // fork's RECORDING node lives only in the active tree (which is
            // about to be discarded), the splitter's TIP supersede row names the
            // fork id, but OnSave writes only the committed tree's
            // RECORDING_TREE - the fork disappears. Running it before the Begin
            // save puts the fork on disk with the journal, so a finisher
            // resuming from Begin never needs the (gone) active tree.
            //
            // Gated on marker.InPlaceContinuation: non-in-place sessions
            // own their fork in a separate (new) tree and don't need
            // migration into marker.TreeId's committed tree.
            MigrateActiveReFlyForkIntoCommittedTree(marker, provisional);
            DurableSave("begin", persistSynchronously: true);
            MaybeInject(Phase.Begin);
            AdvancePhase(scenario, MergeJournal.Phases.TreeMerge);
            MaybeInject(Phase.TreeMerge);

            // Step 1.5: split the origin recording at the rewind UT if it spans
            // the rewind point. Mutates marker.SupersedeTargetId on success so the
            // Supersede step's closure starts at TIP. SplitOriginAtRewindUT is
            // internally transactional: it owns its stack-local SplitSnapshot and
            // uses a try/catch inside its own body to call RollBackInMemory before
            // throwing. The catch here only logs and re-throws.
            RecordingTreeSplitter.SplitOriginResult splitResult;
            try
            {
                splitResult = RecordingTreeSplitter.SplitOriginAtRewindUT(marker, scenario);
            }
            catch (Exception ex)
            {
                // Inner already rolled back via its own catch + RollBackInMemory.
                // The Begin save is the last one on disk (TreeMerge is in memory
                // only until the next ordinary save); the next load's finisher
                // drives forward from either, and gives up per RULE 4 when the
                // split keeps failing.
                ParsekLog.Warn(Tag,
                    $"Split step threw {ex.GetType().Name}: {ex.Message} — inner rolled back; re-throwing");
                throw;
            }
            AdvancePhase(scenario, MergeJournal.Phases.Split);
            DurableSave("split", persistSynchronously: true);
            MaybeInject(Phase.Split);

            // Step 2: supersede relations (§6.6 step 3).
            var subtree = SupersedeCommit.AppendRelations(marker, provisional, scenario);
            AdvancePhase(scenario, MergeJournal.Phases.Supersede);
            MaybeInject(Phase.Supersede);

            // Step 3: tombstone scan (§6.6 step 4).
            string nowIso = startedRealTime;
            SupersedeCommit.CommitTombstones(marker, subtree, provisionalId, startedUT, nowIso, scenario,
                lossSwapVariant);
            AdvancePhase(scenario, MergeJournal.Phases.Tombstone);
            MaybeInject(Phase.Tombstone);

            // Step 4: flip MergeState + clear SupersedeTargetId + bump supersede
            // version so ERS rebuilds; clear active marker is deferred until
            // step 7 so the design §6.6 sequencing matches (marker clears AFTER
            // Durable Save #1).
            SupersedeCommit.FlipMergeStateAndClearTransient(marker, provisional, scenario, preserveMarker: true);
            AdvancePhase(scenario, MergeJournal.Phases.Finalize);
            MaybeInject(Phase.Finalize);

            AdvancePhase(scenario, MergeJournal.Phases.Durable1Done);
            // Step 5: Durable Save #1 (§6.6 step 8). Memory and disk agree on
            // supersedes + tombstones + MergeState + reservation state. Marker
            // + RPs still present.
            DurableSave("durable1", persistSynchronously: true);
            MaybeInject(Phase.Durable1Done);

            // Step 6: tag session-provisional RPs for reap (§6.6 step 9) and
            // run the Phase 11 reaper so any RPs whose slots are all now
            // Immutable have their quicksave file + scenario entry + BP back-
            // reference removed. The tag flips SessionProvisional=false, which
            // is a precondition for reap eligibility; the reaper then scans
            // for RPs whose ChildSlots resolve to Immutable recordings. An RP
            // whose slots are still CommittedProvisional / NotCommitted stays
            // put for a later reap pass (load-time sweep or the next merge).
            TagRpsForReap(marker, scenario);
            RewindPointReaper.ReapOrphanedRPs();
            AdvancePhase(scenario, MergeJournal.Phases.RpReap);
            MaybeInject(Phase.RpReap);

            // Step 7: clear marker (§6.6 step 11). The recoveries the session skipped happened
            // in the timeline this merge keeps.
            SupersedeCommit.CommitSkippedRecoveriesOnMerge(marker, "MergeJournal:marker-cleared");
            // The session's exemption is what let the mission's other ships replay; from here
            // on only the replay scope does. Before the marker clears and Durable Save #2.
            ParsekScenario.KeepSessionTreeReplaying(marker, provisional, duringLoad: false, sessionEnd: "merged");
            scenario.ClearActiveReFlySessionMarker("marker-cleared");
            scenario.BumpSupersedeStateVersion();
            ReFlyRevertButtonGate.Apply("MergeJournal:marker-cleared");
            // #688 follow-up: drop the captured pre-Re-Fly anchor trajectory
            // snapshot now that the journaled merge has reached marker-clear.
            // SupersedeCommit's synchronous path already does this; mirror it
            // here so the journaled commit (which goes through the
            // decomposed FlipMergeStateAndClearTransient with
            // preserveMarker=true) still drops the snapshot.
            SupersedeCommit.ClearPreReFlyAnchorSnapshotsForSession(sessionId);
            ParsekLog.Info("ReFlySession",
                $"End reason=merged sess={sessionId} provisional={provisionalId}");
            AdvancePhase(scenario, MergeJournal.Phases.MarkerCleared);
            RecalcAfterMarkerCleared(sessionId, "merge-journal-marker-cleared");
            // Design section 1.8 rule 3: the merged tree's commit ran while the marker was
            // live, so the interaction seals it made are written now (before Durable Save #2).
            SupersedeCommit.PersistInteractionSeals(scenario, "merge-journal-marker-cleared");
            MaybeInject(Phase.MarkerCleared);

            AdvancePhase(scenario, MergeJournal.Phases.Durable2Done);
            // Step 8: Durable Save #2 (§6.6 step 12).
            DurableSave("durable2", persistSynchronously: true);
            MaybeInject(Phase.Durable2Done);

            // Step 9: clear journal + Durable Save #3 (§6.6 steps 13-14).
            ClearJournalAndFinalSave(scenario, sessionId, persistSynchronously: true);
            return true;
        }

        /// <summary>
        /// Resumes a crashed-mid-merge staged commit (design §6.9 step 2).
        /// Called from <see cref="ParsekScenario.DispatchRewindPostLoadIfPending"/>'s
        /// surrounding OnLoad block when a journal is present on disk.
        ///
        /// <para>
        /// Returns <c>false</c> if no journal is present (no work) or the merge was given
        /// up. Returns <c>true</c> when the completion path drove the journal to cleared
        /// (every phase completes forward). Idempotent: re-entry after completion
        /// observes no journal and returns false.
        /// </para>
        ///
        /// <para>
        /// Never throws (owner ruling 2026-11-18, RULE 4): a failed retry escalates to the
        /// whole-recording fallback, and a failed fallback gives the merge up with the old
        /// flight kept and the journal cleared, so the load always continues to the sweep,
        /// the reaper and the file collector, and Discard is never refused for good.
        /// </para>
        /// </summary>
        internal static bool RunFinisher()
            => RunFinisherCore(startWithWholeRecordingFallback: false);

        /// <summary>
        /// <see cref="RunFinisher()"/> with the RULE 4 escalation state as locals of this one
        /// call: it is never saved, because the finisher always ends with the journal cleared
        /// in the load that started it. <paramref name="startWithWholeRecordingFallback"/> is a
        /// test seam that enters stage 2 directly; production always passes false.
        /// </summary>
        internal static bool RunFinisherCore(bool startWithWholeRecordingFallback)
        {
            var scenario = ParsekScenario.Instance;
            if (ReferenceEquals(null, scenario))
            {
                ParsekLog.Verbose(Tag, "RunFinisher: no ParsekScenario instance — nothing to finish");
                return false;
            }

            var journal = scenario.ActiveMergeJournal;
            if (journal == null)
            {
                ParsekLog.Verbose(Tag, "RunFinisher: no active journal — nothing to finish");
                return false;
            }

            string sessionId = journal.SessionId ?? "<no-id>";
            string phase = journal.Phase ?? MergeJournal.Phases.Begin;
            bool markerPresent = scenario.ActiveReFlySessionMarker != null;
            ParsekLog.Info(Tag,
                $"Finisher sess={sessionId} markerWas={(markerPresent ? "present" : "absent")} phase={phase}");

            // Every phase drives forward, Begin and an unknown phase string included.
            // A journal exists only after the attempt's tree committed (MergeCommit
            // commits it before RunMerge writes the journal), so no phase on disk is
            // a pre-merge snapshot: undoing just the re-flown recording would leave
            // the attempt's EVA kerbals, payloads and their ledger rows committed
            // beside the restored origin (todo MERGE-BEGIN-ROLLBACK-LEAKS-ATTEMPT).
            // Every step is idempotent and safe on a cleared marker, so an unknown
            // phase (a newer build's string) re-runs the whole tail from TreeMerge.
            bool knownPhase = phase == MergeJournal.Phases.Begin
                || MergeJournal.IsKnownPostBeginPhase(phase);
            if (!knownPhase)
            {
                ParsekLog.Warn(Tag,
                    $"Finisher: unknown phase={phase} sess={sessionId} - " +
                    "driving forward from TreeMerge (every step is idempotent)");
                journal.Phase = MergeJournal.Phases.Begin;
            }

            // Owner ruling 2026-11-18 (RULE 4, "Both, in that order"): a merge that keeps
            // failing must never abort the load (the sweep, the reaper and the file collector
            // run after this, and a journal that never clears refuses Discard forever). The
            // retry runs first; after one failed retry the whole old recording is hidden
            // instead of cut (the split is skipped); when that fails too the merge is given
            // up so Discard works again with the old flight as it was. Every attempt starts
            // from the state this load read, so a failed one leaves nothing half-written.
            var entrySupersedes = scenario.RecordingSupersedes != null
                ? new List<RecordingSupersedeRelation>(scenario.RecordingSupersedes) : null;
            var entryTombstones = scenario.LedgerTombstones != null
                ? new List<LedgerTombstone>(scenario.LedgerTombstones) : null;
            var entryMarker = scenario.ActiveReFlySessionMarker;
            string entryMarkerTarget = entryMarker?.SupersedeTargetId;
            Recording entryProvisional = FindCommittedRecordingQuiet(entryMarker?.ActiveReFlyRecordingId);
            MergeState entryProvisionalState = entryProvisional != null
                ? entryProvisional.MergeState : MergeState.NotCommitted;
            string entryProvisionalTarget = entryProvisional?.SupersedeTargetId;
            bool entryProvisionalPlayback = entryProvisional != null && entryProvisional.PlaybackEnabled;
            string entryPhase = journal.Phase;
            bool wholeRecording = startWithWholeRecordingFallback;
            int retryFailures = 0;
            while (true)
            {
                string stage = wholeRecording ? "whole-recording-fallback" : "retry";
                try
                {
                    if (wholeRecording)
                        PrepareWholeRecordingFallback(scenario, journal, entryPhase, sessionId);
                    ParsekLog.Info(Tag,
                        $"Finisher stage={stage} sess={sessionId} fromPhase={journal.Phase} " +
                        $"retryFailures={retryFailures.ToString(CultureInfo.InvariantCulture)}");
                    CompleteFromPostDurable(scenario, journal, sessionId, phase, wholeRecording);
                    return true;
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn(Tag,
                        $"RunFinisher stage={stage} FAILED at phase={journal.Phase ?? "<none>"} " +
                        $"(entered at {entryPhase}): {ex.GetType().Name}: {ex.Message} sess={sessionId} - " +
                        "restoring the state this load read");
                    bool restored;
                    try
                    {
                        RestoreFinisherEntryState(scenario, journal, entryPhase,
                            entrySupersedes, entryTombstones, entryMarker, entryMarkerTarget,
                            entryProvisional, entryProvisionalState, entryProvisionalTarget,
                            entryProvisionalPlayback);
                        restored = true;
                    }
                    catch (Exception restoreEx)
                    {
                        restored = false;
                        ParsekLog.Warn(Tag,
                            $"RunFinisher: restoring the entry state threw {restoreEx.GetType().Name}: " +
                            $"{restoreEx.Message} sess={sessionId} - giving the merge up without a fallback");
                    }
                    if (restored && !wholeRecording && !IsPostFinalizePhase(entryPhase))
                    {
                        retryFailures++;
                        wholeRecording = true;
                        ParsekLog.Warn(Tag,
                            $"Finisher escalating sess={sessionId}: retry failed " +
                            $"(retryFailures={retryFailures.ToString(CultureInfo.InvariantCulture)}); " +
                            "hiding the whole old recording instead of cutting it");
                        continue;
                    }
                    AbandonMerge(scenario, journal, sessionId, entryPhase, stage, retryFailures, ex);
                    return false;
                }
            }
        }

        /// <summary>True for the phases after Finalize: the merge state is already flipped.</summary>
        internal static bool IsPostFinalizePhase(string phase)
        {
            return phase == MergeJournal.Phases.Durable1Done
                || phase == MergeJournal.Phases.RpReap
                || phase == MergeJournal.Phases.MarkerCleared
                || phase == MergeJournal.Phases.Durable2Done
                || phase == MergeJournal.Phases.Complete;
        }

        /// <summary>
        /// Undoes what a failed finisher attempt changed before the next RULE 4 stage runs,
        /// from the state the finisher read at entry: the supersede rows, the tombstones, the
        /// marker (re-installed if the attempt cleared it) and its supersede target, the
        /// journal phase and the provisional's merge fields. The split restores itself (it is
        /// transactional); a split that succeeded before a later step failed stays, and
        /// leaves HEAD and TIP both visible, which is the whole old flight. Plain parameters,
        /// not a holder type, so nothing new joins the type graph's knot.
        /// </summary>
        private static void RestoreFinisherEntryState(
            ParsekScenario scenario, MergeJournal journal, string entryPhase,
            List<RecordingSupersedeRelation> supersedes, List<LedgerTombstone> tombstones,
            ReFlySessionMarker marker, string markerSupersedeTargetId,
            Recording provisional, MergeState provisionalMergeState,
            string provisionalSupersedeTargetId, bool provisionalPlaybackEnabled)
        {
            RestoreList(scenario.RecordingSupersedes, supersedes);
            RestoreList(scenario.LedgerTombstones, tombstones);
            if (marker != null)
            {
                marker.SupersedeTargetId = markerSupersedeTargetId;
                if (!ReferenceEquals(scenario.ActiveReFlySessionMarker, marker))
                    scenario.ActiveReFlySessionMarker = marker;
            }
            if (provisional != null)
            {
                provisional.MergeState = provisionalMergeState;
                provisional.SupersedeTargetId = provisionalSupersedeTargetId;
                provisional.PlaybackEnabled = provisionalPlaybackEnabled;
            }
            if (!ReferenceEquals(scenario.ActiveMergeJournal, journal))
                scenario.ActiveMergeJournal = journal;
            journal.Phase = entryPhase;
            journal.RecoveredSubtreeIds = null;
            scenario.BumpSupersedeStateVersion();
            scenario.BumpTombstoneStateVersion();
        }

        private static void RestoreList<T>(List<T> live, List<T> saved)
        {
            if (live == null || saved == null) return;
            live.Clear();
            live.AddRange(saved);
        }

        /// <summary>
        /// The second RULE 4 stage: the split is skipped (see the Split block of
        /// <see cref="CompleteFromPostDurable"/>), a split an earlier load completed gets
        /// its closure root pointed back at HEAD so the whole old recording is superseded,
        /// and a pre-Finalize entry re-runs every idempotent step from TreeMerge so the rows
        /// and tombstones cover the wider set.
        /// </summary>
        private static void PrepareWholeRecordingFallback(
            ParsekScenario scenario, MergeJournal journal, string entryPhase, string sessionId)
        {
            if (!IsPostFinalizePhase(entryPhase))
                journal.Phase = MergeJournal.Phases.TreeMerge;
            var marker = scenario.ActiveReFlySessionMarker;
            Recording head = RecordingTreeSplitter.TryResolveHeadOfCompletedSplit(marker);
            if (head != null)
            {
                ParsekLog.Info(Tag,
                    $"Whole-recording fallback sess={sessionId}: earlier split left " +
                    $"supersedeTarget={marker.SupersedeTargetId ?? "<none>"}; closure root moved back to " +
                    $"HEAD={head.RecordingId ?? "<no-id>"} so the whole old recording is hidden");
                marker.SupersedeTargetId = head.RecordingId;
            }
            else
            {
                // The closure root can be a later piece of the vessel's flight while the piece
                // the split would have cut is its first one: hide that one too.
                RecordingTreeSplitter.RerootWholeSupersedeAtSpanningAncestor(marker, scenario);
                ParsekLog.Verbose(Tag,
                    $"Whole-recording fallback sess={sessionId}: no completed split on the closure root " +
                    $"({marker?.SupersedeTargetId ?? marker?.OriginChildRecordingId ?? "<none>"}); split will be skipped");
            }
        }

        /// <summary>
        /// The last RULE 4 stage: the merge could not finish in either form. Before
        /// Finalize the old flight is put back as it was (this session's supersede rows and
        /// tombstones are removed, the attempt stays uncommitted) and the journal is cleared
        /// with the marker kept, so Discard is no longer refused; the load-time sweep that
        /// runs next ends the session itself when its marker no longer validates. After
        /// Finalize the merge state is already flipped and saved, so the merge is complete in
        /// substance: the marker and journal are cleared. Never throws.
        /// </summary>
        private static void AbandonMerge(
            ParsekScenario scenario, MergeJournal journal, string sessionId,
            string entryPhase, string stage, int retryFailures, Exception cause)
        {
            var ic = CultureInfo.InvariantCulture;
            try
            {
                var marker = scenario.ActiveReFlySessionMarker;
                if (IsPostFinalizePhase(entryPhase))
                {
                    // The merge state is final, so this is a completed merge: its session
                    // rewind points (the quicksaves of slots the merge left open) are promoted
                    // as the Durable1Done step does, never left session-provisional for the
                    // load-time sweep to delete once the marker is gone.
                    bool rpsPromoted = PromoteSessionRewindPointsOnGiveUp(marker, scenario, sessionId);
                    if (marker != null)
                    {
                        SupersedeCommit.CommitSkippedRecoveriesOnMerge(marker, "MergeJournal:abandon-after-finalize");
                        ParsekScenario.KeepSessionTreeReplaying(
                            marker, ResolveProvisional(scenario), duringLoad: true, sessionEnd: "merge-given-up-after-finalize");
                        scenario.ClearActiveReFlySessionMarker("marker-cleared");
                    }
                    scenario.ActiveMergeJournal = null;
                    scenario.BumpSupersedeStateVersion();
                    ParsekLog.Warn(Tag,
                        $"Finisher gave up sess={sessionId} after phase={entryPhase} (stage={stage}, " +
                        $"{cause?.GetType().Name}: {cause?.Message}): merge state was already final, " +
                        $"marker and journal cleared, session rewind points " +
                        $"{(rpsPromoted ? "promoted like a completed merge" : "NOT promoted (tag pass threw)")}");
                    RecalcAfterMarkerCleared(sessionId, "merge-journal-finisher-gave-up-after-finalize",
                        "Give-up recalc");
                    RunPostMergeOptimizationPass(scenario, sessionId, "finisher-gave-up-after-finalize");
                    return;
                }

                string provisionalId = marker?.ActiveReFlyRecordingId;
                int rowsRemoved = RemoveSessionRows(
                    scenario.RecordingSupersedes, provisionalId, journal.StartedRealTime,
                    r => r.NewRecordingId, r => r.CreatedRealTime);
                int tombstonesRemoved = RemoveSessionRows(
                    scenario.LedgerTombstones, provisionalId, journal.StartedRealTime,
                    t => t.RetiringRecordingId, t => t.CreatedRealTime);
                scenario.ActiveMergeJournal = null;
                scenario.BumpSupersedeStateVersion();
                scenario.BumpTombstoneStateVersion();
                ParsekLog.Warn(Tag,
                    $"Finisher gave up sess={sessionId} at phase={entryPhase} " +
                    $"retryFailures={retryFailures.ToString(ic)} (stage={stage}, " +
                    $"{cause?.GetType().Name}: {cause?.Message}): old flight kept as it was " +
                    $"(rowsRemoved={rowsRemoved.ToString(ic)} tombstonesRemoved={tombstonesRemoved.ToString(ic)} " +
                    $"provisional={provisionalId ?? "<none>"}), journal cleared, " +
                    $"marker {(marker != null ? "kept" : "absent")} - Discard unlocked");
                ParsekLog.ScreenMessage(
                    "Re-Fly merge could not be finished - the old flight is kept", 5f);
                // The load's own recalc ran before the finisher with these tombstones in place,
                // so KSP state still reflects the abandoned attempt until a recalc re-derives it.
                RecalcAfterMarkerCleared(sessionId, "merge-journal-finisher-gave-up", "Give-up recalc");
            }
            catch (Exception ex)
            {
                scenario.ActiveMergeJournal = null;
                ParsekLog.Error(Tag,
                    $"Finisher give-up threw {ex.GetType().Name}: {ex.Message} sess={sessionId} - " +
                    "journal cleared anyway so the load continues");
            }
        }

        /// <summary>
        /// The completed-merge rewind point step for a give-up after Finalize:
        /// <see cref="TagRpsForReap"/> then the reaper. Returns false when the tag pass threw
        /// (logged; the give-up continues).
        /// </summary>
        private static bool PromoteSessionRewindPointsOnGiveUp(
            ReFlySessionMarker marker, ParsekScenario scenario, string sessionId)
        {
            try
            {
                TagRpsForReap(marker, scenario);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag,
                    $"Finisher give-up sess={sessionId}: TagRpsForReap threw {ex.GetType().Name}: " +
                    $"{ex.Message} - session rewind points left as they are");
                return false;
            }
            try
            {
                RewindPointReaper.ReapOrphanedRPs();
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag,
                    $"Finisher give-up sess={sessionId}: ReapOrphanedRPs threw {ex.GetType().Name}: " +
                    $"{ex.Message} - the next reap pass retries");
            }
            return true;
        }

        /// <summary>
        /// Removes the rows this merge wrote: rows naming <paramref name="provisionalId"/>
        /// created at or after the journal's start (an in-place continuation's provisional is
        /// the origin, which older merges may name too). Returns the count removed.
        /// </summary>
        internal static int RemoveSessionRows<T>(
            List<T> rows, string provisionalId, string journalStartedRealTime,
            Func<T, string> newId, Func<T, string> createdRealTime)
        {
            if (rows == null || string.IsNullOrEmpty(provisionalId)) return 0;
            int removed = 0;
            for (int i = rows.Count - 1; i >= 0; i--)
            {
                var row = rows[i];
                if (row == null) continue;
                if (!string.Equals(newId(row), provisionalId, StringComparison.Ordinal)) continue;
                string created = createdRealTime(row);
                if (!string.IsNullOrEmpty(journalStartedRealTime)
                    && !string.IsNullOrEmpty(created)
                    && string.CompareOrdinal(created, journalStartedRealTime) < 0)
                    continue;
                rows.RemoveAt(i);
                removed++;
            }
            return removed;
        }

        private static Recording FindCommittedRecordingQuiet(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            var committed = RecordingStore.CommittedRecordings;
            if (committed == null) return null;
            for (int i = 0; i < committed.Count; i++)
            {
                var r = committed[i];
                if (r != null && string.Equals(r.RecordingId, id, StringComparison.Ordinal))
                    return r;
            }
            return null;
        }

        // ------------------------------------------------------------------
        // Completion path (crash after Durable1).
        // ------------------------------------------------------------------

        private static void CompleteFromPostDurable(
            ParsekScenario scenario, MergeJournal journal, string sessionId, string fromPhase,
            bool wholeRecordingFallback = false)
        {
            int stepsDriven = 0;

            // ------------------------------------------------------------------
            // W2/W5 reclassification (fix-supersede-identity-scope plan §5):
            // Split / Supersede / Tombstone / Finalize used to roll back on
            // crash, but each step is idempotent on re-execution:
            //   - SplitOriginAtRewindUT: own idempotency check on existing TIP.
            //   - AppendRelations: skips existing rows (SupersedeCommit.cs:265-271).
            //   - CommitTombstones: dedup via alreadyTombstoned HashSet.
            //   - FlipMergeStateAndClearTransient: rewrites same fields with
            //     same inputs.
            // Each entry block re-runs its step, advances journal.Phase to
            // the next step, then falls through. Crucially the subsequent
            // checks use journal.Phase (the live value) rather than fromPhase
            // (the entry value), so a resume entering at Split drives all the
            // way through to Complete.
            // ------------------------------------------------------------------

            if (journal.Phase == MergeJournal.Phases.Begin)
            {
                // The Begin save already holds the committed attempt and the
                // migrated fork (RunMerge migrates before it saves), so Begin
                // resumes exactly like TreeMerge.
                AdvancePhase(scenario, MergeJournal.Phases.TreeMerge);
            }

            if (journal.Phase == MergeJournal.Phases.TreeMerge)
            {
                // Bug fix-refly-abandon-and-fork-persist §Bug2b: re-run the
                // active-tree → committed-tree fork migration idempotently.
                // AddOrReplaceRecording overwrites by id, ActiveRecordingId
                // swap is a no-op when the value is already the fork id,
                // and TryUnionActiveReFlyTreeIntoCommitted's per-key skip
                // makes a second invocation a no-op. Drives forward into
                // Split.
                MigrateActiveReFlyForkIntoCommittedTree(
                    scenario.ActiveReFlySessionMarker,
                    ResolveProvisional(scenario));
                AdvancePhase(scenario, MergeJournal.Phases.Split);
                stepsDriven++;
            }

            if (journal.Phase == MergeJournal.Phases.Split && wholeRecordingFallback)
            {
                // RULE 4 second stage: do not cut; the closure root (pointed back at HEAD
                // by PrepareWholeRecordingFallback when an earlier split completed) hides
                // the whole old recording, like a split SplitAtUT refuses.
                ParsekLog.Info(Tag,
                    $"Finisher sess={sessionId}: split skipped (whole-recording fallback) " +
                    $"closureRoot={scenario.ActiveReFlySessionMarker?.SupersedeTargetId ?? scenario.ActiveReFlySessionMarker?.OriginChildRecordingId ?? "<none>"}");
                AdvancePhase(scenario, MergeJournal.Phases.Supersede);
                stepsDriven++;
            }

            if (journal.Phase == MergeJournal.Phases.Split)
            {
                // Re-run the split idempotently. SplitOriginAtRewindUT detects
                // an existing TIP (chain sibling at ChainIndex+1 with
                // StartUT ≈ rewindUT) and skips re-creation; the post-split
                // retag steps are idempotent via "predicate no longer matches"
                // semantics. Keyed on journal.Phase (matching the blocks
                // below) so the symmetry is obvious — at entry time
                // journal.Phase == fromPhase, so the choice is purely stylistic
                // here but consistent with the post-Durable1 cascade.
                RecordingTreeSplitter.SplitOriginAtRewindUT(
                    scenario.ActiveReFlySessionMarker, scenario);
                AdvancePhase(scenario, MergeJournal.Phases.Supersede);
                stepsDriven++;
            }

            if (journal.Phase == MergeJournal.Phases.Supersede)
            {
                // Re-run AppendRelations. Skips existing rows via the
                // already-present-in-scenario.RecordingSupersedes guard at
                // SupersedeCommit.cs:265-271; safe to call twice. Stash the
                // returned subtree on the journal so the next phase can
                // reuse it without recomputing.
                var subtree = SupersedeCommit.AppendRelations(
                    scenario.ActiveReFlySessionMarker,
                    ResolveProvisional(scenario),
                    scenario);
                journal.RecoveredSubtreeIds = subtree;
                AdvancePhase(scenario, MergeJournal.Phases.Tombstone);
                stepsDriven++;
            }

            if (journal.Phase == MergeJournal.Phases.Tombstone)
            {
                // Re-run tombstone scan. CommitTombstones is idempotent via
                // its own dedup pass. Use the subtree threaded by the
                // Supersede block above when present, else recompute via
                // RebuildSubtree (the fresh-load case where no prior block
                // ran in this finisher invocation).
                var marker = scenario.ActiveReFlySessionMarker;
                var subtreeIds = journal.RecoveredSubtreeIds ?? RebuildSubtree(scenario);
                var prov = ResolveProvisional(scenario);
                string provisionalId = prov != null ? prov.RecordingId : null;
                SupersedeCommit.CommitTombstones(
                    marker,
                    subtreeIds,
                    provisionalId,
                    SafeNow(),
                    DateTime.UtcNow.ToString("o"),
                    scenario,
                    journal.LossSwapVariant);
                AdvancePhase(scenario, MergeJournal.Phases.Finalize);
                stepsDriven++;
            }

            if (journal.Phase == MergeJournal.Phases.Finalize)
            {
                // Re-run merge-state flip + transient clear. Idempotent —
                // rewrites the same fields with the same inputs.
                // onLoadContext: RunFinisher executes FROM ParsekScenario.OnLoad
                // (both call sites), so the flip's route revalidation must stay
                // silent - no auto-pause/resume ledger row from load context.
                // The lost-marker residual is repaired by the revalidation
                // catch-up net on the next live pass.
                SupersedeCommit.FlipMergeStateAndClearTransient(
                    scenario.ActiveReFlySessionMarker,
                    ResolveProvisional(scenario),
                    scenario,
                    preserveMarker: true,
                    onLoadContext: true);
                AdvancePhase(scenario, MergeJournal.Phases.Durable1Done);
                DurableSave("finisher-durable1", persistSynchronously: false);
                stepsDriven++;
            }

            // r7 review fix: the existing block was keyed on `fromPhase ==`,
            // which only worked when the entry phase was Durable1Done. Under
            // the new classification, an entry at Split/Supersede/Tombstone/
            // Finalize advances journal.Phase through Durable1Done mid-
            // function — without checking `journal.Phase ==` the tail
            // completion (TagRpsForReap, ReapOrphanedRPs, MarkerCleared,
            // Durable2Done) silently skips. Switch to journal.Phase to
            // match the rest of the blocks below.
            if (journal.Phase == MergeJournal.Phases.Durable1Done)
            {
                TagRpsForReap(scenario.ActiveReFlySessionMarker, scenario);
                RewindPointReaper.ReapOrphanedRPs();
                AdvancePhase(scenario, MergeJournal.Phases.RpReap);
                stepsDriven++;
            }

            if (journal.Phase == MergeJournal.Phases.RpReap)
            {
                if (scenario.ActiveReFlySessionMarker != null)
                {
                    string provisionalId =
                        scenario.ActiveReFlySessionMarker.ActiveReFlyRecordingId ?? "<no-id>";
                    ParsekLog.Info("ReFlySession",
                        $"End reason=merged sess={sessionId} provisional={provisionalId}");
                    SupersedeCommit.CommitSkippedRecoveriesOnMerge(scenario.ActiveReFlySessionMarker, "MergeJournal:finisher");
                    ParsekScenario.KeepSessionTreeReplaying(
                        scenario.ActiveReFlySessionMarker, ResolveProvisional(scenario),
                        duringLoad: true, sessionEnd: "merge-finished-on-load");
                }
                scenario.ClearActiveReFlySessionMarker("marker-cleared");
                scenario.BumpSupersedeStateVersion();
                ReFlyRevertButtonGate.Apply("MergeJournal:complete-marker-cleared");
                // #688 follow-up: mirror the synchronous-merge cleanup so
                // the crash-resumed completion drops the snapshot at the
                // same logical step (marker clear after RpReap).
                SupersedeCommit.ClearPreReFlyAnchorSnapshotsForSession(sessionId);
                AdvancePhase(scenario, MergeJournal.Phases.MarkerCleared);
                stepsDriven++;
            }

            if (journal.Phase == MergeJournal.Phases.MarkerCleared)
            {
                // Same post-marker-clear recalc RunMerge performs, for the same
                // reason. Idempotent, so a re-entered CompleteFromPostDurable
                // re-runs it harmlessly (the roster re-assert only ever APPENDS
                // career-log entries the roster is missing, so a second pass
                // finds nothing to append). ParsekScenario.OnLoad's own recalc
                // runs BEFORE RunFinisher, so it cannot stand in for this one.
                RecalcAfterMarkerCleared(sessionId, "merge-journal-finisher-marker-cleared");
                SupersedeCommit.PersistInteractionSeals(scenario, "merge-journal-finisher-marker-cleared");
                AdvancePhase(scenario, MergeJournal.Phases.Durable2Done);
                DurableSave("finisher-durable2", persistSynchronously: false);
                stepsDriven++;
            }

            ClearJournalAndFinalSave(scenario, sessionId, persistSynchronously: false);
            ParsekLog.Info(Tag,
                $"Completed from phase={fromPhase} sess={sessionId} stepsDriven={stepsDriven.ToString(CultureInfo.InvariantCulture)}");
        }

        // ------------------------------------------------------------------
        // Helpers.
        // ------------------------------------------------------------------

        /// <summary>
        /// Recalculates once AFTER the re-fly marker is cleared, on both merge routes.
        ///
        /// <para>
        /// <b>Why the merge path needs its own recalc.</b> The only recalc inside the merge
        /// runs from <c>SupersedeCommit.CommitTombstones</c> at the Tombstone step, which is
        /// four phases BEFORE the marker clears. Anything whose apply is gated on "no Re-Fly
        /// session is active" therefore never lands on a merge: the P9a monotone career-log
        /// re-assert (<c>KerbalsModule.ReassertCareerLogEntries</c>) defers while the marker
        /// is armed, deliberately, because a career-log append is irreversible and the
        /// superseded branch's <c>KerbalExperience</c> rows are still ELS-effective until the
        /// merge tombstones them. Without a recalc after the clear, the crew keep the XP the
        /// merge just retired (or lose XP the merge just reinstated) until some unrelated
        /// event happens to trigger a recalc. The DISCARD path already has this — it clears
        /// the marker and then recalcs (<c>MergeDialog.ReFlyDiscard</c>) — so this makes the
        /// two routes symmetric.
        /// </para>
        ///
        /// <para>
        /// Placed after the <c>MarkerCleared</c> phase advance and BEFORE Durable Save #2, so
        /// the re-asserted roster is what the save captures. Idempotent under
        /// <see cref="CompleteFromPostDurable"/>'s re-runs: a recalc re-derives KSP state from
        /// the current ELS, and the career-log re-assert appends only entries the roster is
        /// missing.
        /// </para>
        /// </summary>
        private static void RecalcAfterMarkerCleared(
            string sessionId, string reason, string label = "Post-marker-clear recalc")
        {
            var hook = RecalcAfterMarkerClearedForTesting;
            if (hook != null)
            {
                hook(reason);
                return;
            }

            try
            {
                LedgerOrchestrator.RecalculateAndPatchForCurrentTimelineIfFutureActions(
                    ParsekScenario.GetCurrentTimelineUTForLedgerRecalc(),
                    reason);
                ParsekLog.Info(Tag,
                    $"{label} sess={sessionId ?? "<no-id>"} reason={reason}");
            }
            catch (Exception ex)
            {
                // Non-fatal: the merge itself has already committed and been made
                // durable. A failed re-derive is repaired by the next recalc.
                ParsekLog.Warn(Tag,
                    $"{label} threw {ex.GetType().Name}: {ex.Message} " +
                    $"— sess={sessionId ?? "<no-id>"} reason={reason}; merge stands, " +
                    "next recalc repairs the derived state");
            }
        }

        /// <summary>
        /// What <see cref="RunMerge"/> does around its marker clear, for a session concluded
        /// without a journal because its attempt recorded nothing: the session's rewind points
        /// become ordinary ones (they are not reaped: the slot is as flyable as before), the
        /// ledger is recalculated with the marker gone, the interaction seals the tree commit
        /// left for later are written, and the deferred optimizer pass runs. In memory only;
        /// the caller saves once.
        /// </summary>
        internal static void SettleAfterConclusionWithoutJournal(
            ReFlySessionMarker marker, ParsekScenario scenario)
        {
            TagRpsForReap(marker, scenario);
            RecalcAfterMarkerCleared(marker?.SessionId, "refly-concluded-no-supersede");
            SupersedeCommit.PersistInteractionSeals(scenario, "refly-concluded-no-supersede");
            RunPostMergeOptimizationPass(scenario, marker?.SessionId, "concluded-no-supersede");
        }

        /// <summary>
        /// Test seam for <see cref="RecalcAfterMarkerCleared"/>; receives the reason string.
        /// Null = perform the real recalc.
        /// </summary>
        internal static Action<string> RecalcAfterMarkerClearedForTesting;

        private static void AdvancePhase(ParsekScenario scenario, string phase)
        {
            // ReferenceEquals: bypass Unity's Object == null override so a
            // test fixture scenario without a Unity lifecycle still validates.
            if (ReferenceEquals(null, scenario) || scenario.ActiveMergeJournal == null)
            {
                ParsekLog.Warn(Tag, $"AdvancePhase: no active journal at phase={phase}");
                return;
            }
            scenario.ActiveMergeJournal.Phase = phase;
            ParsekLog.Verbose(Tag,
                $"sess={scenario.ActiveMergeJournal.SessionId ?? "<no-id>"} phase={phase}");
        }

        private static void DurableSave(string label, bool persistSynchronously)
        {
            var hook = DurableSaveForTesting;
            if (hook != null)
            {
                hook(label);
                return;
            }

            if (!persistSynchronously)
            {
                ParsekLog.Verbose(Tag,
                    $"DurableSave checkpoint={label} (deferred: load-time finisher avoids SaveGame re-entry)");
                return;
            }

            var saveFn = SaveGameForTesting ?? GamePersistence.SaveGame;
            if (SaveGameForTesting == null)
            {
                if (HighLogic.CurrentGame == null)
                    throw new InvalidOperationException(
                        $"DurableSave checkpoint={label} failed: HighLogic.CurrentGame is null");
                if (string.IsNullOrEmpty(HighLogic.SaveFolder))
                    throw new InvalidOperationException(
                        $"DurableSave checkpoint={label} failed: HighLogic.SaveFolder is empty");
            }

            string result = saveFn("persistent", HighLogic.SaveFolder, SaveMode.OVERWRITE);
            if (string.IsNullOrEmpty(result))
            {
                throw new InvalidOperationException(
                    $"DurableSave checkpoint={label} failed: GamePersistence.SaveGame returned null");
            }

            ParsekLog.Info(Tag,
                $"DurableSave checkpoint={label} persisted via persistent.sfs");
        }

        private static void ClearJournalAndFinalSave(
            ParsekScenario scenario, string sessionId, bool persistSynchronously)
        {
            // §6.6 step 13-14 + §10.8 "Cleared" log.
            //
            // Production RunMerge must durably persist the *cleared* journal
            // state, so clear before the final SaveGame call. The load-time
            // finisher cannot do that because it must not re-enter OnSave;
            // there the journal is marked Complete and cleared only in memory.
            if (persistSynchronously)
            {
                scenario.ActiveMergeJournal = null;
                RunPostMergeOptimizationPass(scenario, sessionId, "merge");
                DurableSave("durable3", persistSynchronously: true);
            }
            else
            {
                if (scenario.ActiveMergeJournal != null)
                    scenario.ActiveMergeJournal.Phase = MergeJournal.Phases.Complete;
                DurableSave("durable3", persistSynchronously: false);
                scenario.ActiveMergeJournal = null;
                RunPostMergeOptimizationPass(scenario, sessionId, "finisher");
            }
            ParsekLog.Verbose(Tag, $"sess={sessionId} cleared");
            ParsekLog.Info(Tag, $"Completed sess={sessionId}");
        }

        /// <summary>
        /// Owner ruling Q6 (2026-11-18, "Yes, right after merge"): once the merge is done
        /// (journal cleared, marker cleared) one committed-list optimizer pass runs at once,
        /// so the new attempt is split into its rows like a normal commit. The merge
        /// dialog's own pass runs before the supersede step while the marker is live, which
        /// defers the fork's split; without this pass the split waited for the next commit
        /// or cold load. Runs before Durable Save #3 on the live merge, so that save holds
        /// the split. Never while a journal or marker is live; never throws (the merge is
        /// already final).
        /// </summary>
        private static void RunPostMergeOptimizationPass(
            ParsekScenario scenario, string sessionId, string route)
        {
            if (!ReferenceEquals(null, scenario)
                && (scenario.ActiveMergeJournal != null || scenario.ActiveReFlySessionMarker != null))
            {
                ParsekLog.Verbose(Tag,
                    $"Post-merge optimization pass skipped sess={sessionId} route={route}: " +
                    $"journal={(scenario.ActiveMergeJournal != null ? "live" : "none")} " +
                    $"marker={(scenario.ActiveReFlySessionMarker != null ? "live" : "none")}");
                return;
            }
            var hook = PostMergeOptimizationPassForTesting;
            try
            {
                if (hook != null) hook(route);
                else CommittedListOptimizer.RunOptimizationPass();
                ParsekLog.Info(Tag,
                    $"Post-merge optimization pass ran sess={sessionId} route={route}");
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag,
                    $"Post-merge optimization pass threw {ex.GetType().Name}: {ex.Message} " +
                    $"sess={sessionId} route={route} - merge stands; the next pass splits the attempt");
            }
        }

        /// <summary>Test seam for <see cref="RunPostMergeOptimizationPass"/>; receives the route.
        /// Null = run the real pass.</summary>
        internal static Action<string> PostMergeOptimizationPassForTesting;

        /// <summary>
        /// Phase 10 scope: tag the session-provisional RPs for reap (design
        /// §6.6 step 9). Phase 11 performs the file deletion; Phase 10 only
        /// clears the <see cref="RewindPoint.SessionProvisional"/> flag that
        /// keeps them restricted to the current session so the load-time sweep
        /// sees them as persistent-but-reap-eligible. Also promotes the marker's
        /// origin RP when it came from a normal staging split with no creating
        /// session id (old saves or pre-merge-dialog promotion windows).
        /// </summary>
        internal static void TagRpsForReap(ReFlySessionMarker marker, ParsekScenario scenario)
        {
            if (ReferenceEquals(null, scenario) || scenario.RewindPoints == null) return;
            string sessionId = marker?.SessionId;
            string markerRpId = marker?.RewindPointId;
            if (string.IsNullOrEmpty(sessionId))
            {
                ParsekLog.Verbose(Tag, "TagRpsForReap: no session id — skipping RP tag pass");
                return;
            }

            int promotedFromSession = 0;
            int promotedFromNormalOrigin = 0;
            for (int i = 0; i < scenario.RewindPoints.Count; i++)
            {
                var rp = scenario.RewindPoints[i];
                if (rp == null) continue;
                if (!rp.SessionProvisional) continue;
                bool sameSession = string.Equals(rp.CreatingSessionId, sessionId, StringComparison.Ordinal);
                bool normalOrigin = string.IsNullOrEmpty(rp.CreatingSessionId)
                    && !string.IsNullOrEmpty(markerRpId)
                    && string.Equals(rp.RewindPointId, markerRpId, StringComparison.Ordinal);
                if (!sameSession && !normalOrigin)
                    continue;
                rp.SessionProvisional = false;
                rp.CreatingSessionId = null;
                if (sameSession) promotedFromSession++;
                else promotedFromNormalOrigin++;
            }
            int taggedTotal = promotedFromSession + promotedFromNormalOrigin;
            ParsekLog.Info(Tag,
                $"TagRpsForReap: promoted {taggedTotal.ToString(CultureInfo.InvariantCulture)} session-provisional RP(s) for sess={sessionId} " +
                $"(fromSession={promotedFromSession.ToString(CultureInfo.InvariantCulture)}, " +
                $"fromNormalOrigin={promotedFromNormalOrigin.ToString(CultureInfo.InvariantCulture)})");
        }

        private static void MaybeInject(Phase current)
        {
            if (FaultInjectionPoint.HasValue && FaultInjectionPoint.Value == current)
            {
                ParsekLog.Warn(Tag, $"Fault injected at phase={current}");
                throw new FaultInjectionException(current);
            }
        }

        private static double SafeNow()
        {
            try { return Planetarium.GetUniversalTime(); }
            catch { return 0.0; }
        }

        /// <summary>
        /// Bug fix-refly-abandon-and-fork-persist §Bug2b: migrate the
        /// in-place-continuation fork's RECORDING node from the active
        /// tree (the live transient one owned by <c>ParsekFlight</c>) into
        /// the committed tree (the one OnSave will serialize). Step 1.4
        /// of <see cref="RunMerge"/> calls this BEFORE the splitter runs
        /// so the splitter and the supersede-row writer can find the fork
        /// in <c>committedTree.Recordings</c>.
        ///
        /// <para><b>Precondition</b>: <paramref name="marker"/>.<c>InPlaceContinuation</c>
        /// must be true. Non-in-place sessions own their fork in a
        /// separate (new) tree and do not need migration into
        /// <c>marker.TreeId</c>'s committed tree — Verbose-skip in that case.</para>
        ///
        /// <para><b>Idempotency</b>: by-id dict insertion +
        /// <c>ActiveRecordingId</c> string assignment + union helper
        /// per-key skip make this a no-op on re-run. The
        /// <see cref="CompleteFromPostDurable"/> path re-invokes the
        /// helper after a mid-merge crash and depends on this contract.</para>
        ///
        /// <para>Operations:</para>
        /// <list type="number">
        ///   <item><description>Resolve <c>committedTree</c> by
        ///   <c>marker.TreeId</c>. Warn-and-return if missing.</description></item>
        ///   <item><description>If <c>ParsekFlight.Instance?.ActiveTreeForSerialization</c>
        ///   matches the same id and is a distinct object, run
        ///   <c>TryUnionActiveReFlyTreeIntoCommitted</c> (via the public
        ///   shim) so any active-only recordings/BPs join the committed
        ///   tree. The recorder's last flush may have added new BPs and
        ///   debris that the committed tree's pre-Re-Fly snapshot lacks.
        ///   </description></item>
        ///   <item><description>Ensure <paramref name="provisional"/> is in
        ///   <c>committedTree.Recordings</c>. Call
        ///   <c>AddOrReplaceRecording</c> if not (overwrite-by-id; the
        ///   record may already have been merged in by step 2).</description></item>
        ///   <item><description>Set <c>committedTree.ActiveRecordingId</c> to
        ///   the fork's id so the next OnSave writes the correct active
        ///   pointer.</description></item>
        /// </list>
        /// </summary>
        internal static void MigrateActiveReFlyForkIntoCommittedTree(
            ReFlySessionMarker marker, Recording provisional)
        {
            if (marker == null) return;
            if (provisional == null) return;

            if (!marker.InPlaceContinuation)
            {
                ParsekLog.Verbose(Tag,
                    $"MigrateActiveReFlyForkIntoCommittedTree: skipped (sess={marker.SessionId ?? "<no-id>"} " +
                    "non-in-place session; fork lives in its own tree, no migration needed)");
                return;
            }

            // 1. Find the committed tree.
            var committedTrees = RecordingStore.CommittedTrees;
            RecordingTree committedTree = null;
            if (committedTrees != null)
            {
                for (int i = 0; i < committedTrees.Count; i++)
                {
                    if (committedTrees[i] != null
                        && string.Equals(committedTrees[i].Id, marker.TreeId, StringComparison.Ordinal))
                    {
                        committedTree = committedTrees[i];
                        break;
                    }
                }
            }
            if (committedTree == null)
            {
                ParsekLog.Warn(Tag,
                    $"MigrateActiveReFlyForkIntoCommittedTree: no committed tree for " +
                    $"marker.TreeId={marker.TreeId ?? "<no-id>"} sess={marker.SessionId ?? "<no-id>"} " +
                    "— merge cannot complete cleanly");
                return;
            }

            int recsBefore = committedTree.Recordings?.Count ?? 0;
            string activeIdBefore = committedTree.ActiveRecordingId;
            int unionedRecs = 0;
            int unionedBps = 0;

            // 2. Union the active tree (if distinct from the committed) so
            //    recorder-flushed state (new BPs, debris, etc.) joins the
            //    canonical committed tree.
            var activeTree = ParsekFlight.Instance?.ActiveTreeForSerialization;
            if (activeTree != null
                && !ReferenceEquals(activeTree, committedTree)
                && string.Equals(activeTree.Id, marker.TreeId, StringComparison.Ordinal))
            {
                TreeCommitService.UnionActiveReFlyTreeIntoCommittedForMerge(
                    committedTree, activeTree, marker,
                    out unionedRecs, out unionedBps);
            }

            // 3. Ensure the fork itself is in committedTree.Recordings.
            //    Step 2's union usually handles this, but the in-place
            //    branch of AtomicMarkerWrite may have attached the fork
            //    only to the active tree (via EnsureForkAttachedToTree)
            //    so the committed dict needs an explicit add.
            if (!string.IsNullOrEmpty(provisional.RecordingId))
            {
                if (committedTree.Recordings == null
                    || !committedTree.Recordings.ContainsKey(provisional.RecordingId))
                {
                    committedTree.AddOrReplaceRecording(provisional);
                    committedTree.RebuildBackgroundMap();
                }
            }

            // 4. Promote ActiveRecordingId to the fork's id. The splitter's
            //    Step 2.12 may have already promoted from HEAD to TIP; this
            //    step refines the pointer to the fork (which is conceptually
            //    the new live recording for the in-place continuation).
            if (!string.IsNullOrEmpty(provisional.RecordingId)
                && !string.Equals(committedTree.ActiveRecordingId,
                                  provisional.RecordingId,
                                  StringComparison.Ordinal))
            {
                committedTree.ActiveRecordingId = provisional.RecordingId;
            }

            int recsAfter = committedTree.Recordings?.Count ?? 0;
            // M1 review fix: downgrade no-op idempotent re-runs to Verbose
            // so a crash-resumed merge doesn't spam Info every time the
            // finisher re-invokes the helper. State-change (recs added,
            // active id moved, union work) keeps Info so the production
            // happy-path stays visible.
            bool didWork = recsAfter != recsBefore
                || !string.Equals(activeIdBefore, committedTree.ActiveRecordingId, StringComparison.Ordinal)
                || unionedRecs != 0
                || unionedBps != 0;
            string msg =
                $"MigrateActiveReFlyForkIntoCommittedTree: fork={provisional.RecordingId ?? "<no-id>"} " +
                $"committedTreeRecsBefore={recsBefore.ToString(CultureInfo.InvariantCulture)} " +
                $"committedTreeRecsAfter={recsAfter.ToString(CultureInfo.InvariantCulture)} " +
                $"activeRecordingIdBefore={activeIdBefore ?? "<null>"} " +
                $"activeRecordingIdAfter={committedTree.ActiveRecordingId ?? "<null>"} " +
                $"unionedRecs={unionedRecs.ToString(CultureInfo.InvariantCulture)} " +
                $"unionedBps={unionedBps.ToString(CultureInfo.InvariantCulture)} " +
                $"sess={marker.SessionId ?? "<no-id>"} " +
                $"didWork={didWork}";
            if (didWork)
                ParsekLog.Info(Tag, msg);
            else
                ParsekLog.Verbose(Tag, msg);
        }

        /// <summary>
        /// Resolves the provisional fork recording for the active Re-Fly
        /// session by looking up <c>marker.ActiveReFlyRecordingId</c> in
        /// <see cref="RecordingStore.CommittedRecordings"/>. Used by the
        /// <see cref="CompleteFromPostDurable"/> drive-forward path to find
        /// the provisional for re-running AppendRelations / CommitTombstones
        /// / FlipMergeStateAndClearTransient on a recovered journal. Returns
        /// <c>null</c> (with a Warn log) if no marker or no committed
        /// recording with that id is found — the caller's downstream code
        /// must tolerate a null provisional (the underlying SupersedeCommit
        /// helpers all early-return on null inputs).
        /// </summary>
        private static Recording ResolveProvisional(ParsekScenario scenario)
        {
            // ReferenceEquals bypasses Unity's Object == null override so a
            // test fixture scenario without a Unity lifecycle still validates.
            var marker = !object.ReferenceEquals(null, scenario)
                ? scenario.ActiveReFlySessionMarker : null;
            if (marker == null)
            {
                ParsekLog.Warn(Tag, "ResolveProvisional: no active marker — cannot resolve provisional");
                return null;
            }
            string id = marker.ActiveReFlyRecordingId;
            if (string.IsNullOrEmpty(id))
            {
                ParsekLog.Warn(Tag, "ResolveProvisional: marker.ActiveReFlyRecordingId is empty");
                return null;
            }
            var committed = RecordingStore.CommittedRecordings;
            if (committed == null)
            {
                ParsekLog.Warn(Tag, $"ResolveProvisional: RecordingStore.CommittedRecordings is null (looking for {id})");
                return null;
            }
            for (int i = 0; i < committed.Count; i++)
            {
                var r = committed[i];
                if (r == null) continue;
                if (string.Equals(r.RecordingId, id, StringComparison.Ordinal))
                    return r;
            }
            ParsekLog.Warn(Tag,
                $"ResolveProvisional: no committed recording with id={id} (marker may name a recording a sweep removed)");
            return null;
        }

        /// <summary>
        /// Fallback subtree-closure rebuild for
        /// <see cref="CompleteFromPostDurable"/>'s Tombstone block when
        /// <c>journal.RecoveredSubtreeIds</c> is null on a fresh load (the
        /// journal field is transient and not persisted). Recomputes the
        /// subtree from the marker's current <c>SupersedeTargetId</c>
        /// (which is TIP if Split has completed durably; origin otherwise)
        /// via <see cref="EffectiveState.ComputeSubtreeClosureInternal"/>.
        /// The walk is deterministic over the live recording-store + tree
        /// state and supersede-relation additions don't affect closure
        /// membership, so recomputation produces the identical subtree.
        /// </summary>
        private static IReadOnlyCollection<string> RebuildSubtree(ParsekScenario scenario)
        {
            // ReferenceEquals bypasses Unity's Object == null override so a
            // test fixture scenario without a Unity lifecycle still validates.
            var marker = !object.ReferenceEquals(null, scenario)
                ? scenario.ActiveReFlySessionMarker : null;
            if (marker == null) return new HashSet<string>(StringComparer.Ordinal);
            string closureRoot = marker.SupersedeTargetId ?? marker.OriginChildRecordingId;
            if (string.IsNullOrEmpty(closureRoot))
                return new HashSet<string>(StringComparer.Ordinal);
            var subtree = EffectiveState.ComputeSubtreeClosureInternal(marker, closureRoot);
            if (subtree == null) return new HashSet<string>(StringComparer.Ordinal);

            // Pass 2 review User-H1: AppendRelations filters the closure
            // walk's chain-sibling enqueue of HEAD (and pre-rewind debris)
            // out of the returned subtree via SupersedeCommit.PreRewindCarveOutFilter.
            // On a fresh-load resume entering
            // CompleteFromPostDurable at Tombstone, RecoveredSubtreeIds is null
            // (transient, never persisted) and this fallback recomputes from
            // scratch — without the same filter, the wider unfiltered subtree
            // would reach CommitTombstones and falsely tombstone HEAD's
            // pre-rewind ledger actions for any tombstone-eligible action
            // type that lands during the launch portion. The same filter
            // runs here.
            int carveOutSkipped;
            List<string> filtered = SupersedeCommit.RemovePreRewindCarveOuts(
                subtree, marker, out carveOutSkipped);
            int recordingsScanned = filtered.Count + carveOutSkipped;
            ParsekLog.Verbose(Tag,
                $"RebuildSubtree: scanned={recordingsScanned.ToString(CultureInfo.InvariantCulture)} " +
                $"carveOutSkipped={carveOutSkipped.ToString(CultureInfo.InvariantCulture)} " +
                $"finalCount={filtered.Count.ToString(CultureInfo.InvariantCulture)}");
            return filtered;
        }
    }
}
