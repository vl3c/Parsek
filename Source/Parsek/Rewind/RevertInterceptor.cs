using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace Parsek
{
    /// <summary>
    /// Which stock revert entry point the player clicked. Both go through
    /// <see cref="RevertInterceptor"/>'s shared dispatcher; the callback
    /// handlers branch on this value so Discard Re-fly drives the correct
    /// scene transition (Space Center for Launch, VAB / SPH for Prelaunch)
    /// after reloading the origin RP's quicksave.
    /// </summary>
    internal enum RevertTarget
    {
        /// <summary>Esc &gt; Revert to Launch, or the flight-results Revert-to-Launch button. Discard Re-fly reloads the RP quicksave then transitions to <see cref="GameScenes.SPACECENTER"/>.</summary>
        Launch,
        /// <summary>Esc &gt; Revert to VAB / Revert to SPH, or the flight-results equivalent. Discard Re-fly reloads the RP quicksave then transitions to <see cref="GameScenes.EDITOR"/> at the clicked <see cref="EditorFacility"/>.</summary>
        Prelaunch,
    }

    /// <summary>
    /// Phase 12 of Rewind-to-Staging (design §6.7): intercepts
    /// <see cref="FlightDriver.RevertToLaunch"/> AND
    /// <see cref="FlightDriver.RevertToPrelaunch"/> when a re-fly session is
    /// active and routes the player into <see cref="ReFlyRevertDialog"/>
    /// instead of running the stock revert.
    ///
    /// <para>
    /// [ERS-exempt — Phase 12/§6.14] <see cref="DiscardReFlyHandler"/> reads
    /// <see cref="RecordingStore.CommittedRecordings"/> directly to resolve
    /// the session's NotCommitted provisional by
    /// <see cref="ReFlySessionMarker.ActiveReFlyRecordingId"/>. ERS filters
    /// out NotCommitted entries by definition, so the raw read is the only
    /// way to find the provisional we need to remove. See the file-level
    /// entry in <c>scripts/ers-els-audit-allowlist.txt</c>.
    /// </para>
    ///
    /// <para>
    /// The two patch classes <see cref="RevertToLaunchInterceptor"/> and
    /// <see cref="RevertToPrelaunchInterceptor"/> each carry a
    /// <c>[HarmonyPatch]</c> attribute for their respective stock method and
    /// both delegate to <see cref="Prefix"/> here, parameterised by
    /// <see cref="RevertTarget"/>.
    ///
    /// When <see cref="ParsekScenario.ActiveReFlySessionMarker"/> is null the
    /// prefix returns <c>true</c> and the stock revert runs unchanged. When the
    /// marker is non-null, the prefix returns <c>false</c> (blocking stock
    /// revert) and spawns the 3-option dialog. Each dialog branch wires to a
    /// static handler method on this class:
    ///
    /// <list type="bullet">
    ///   <item><description><see cref="RetryHandler"/> — clears the marker, generates a fresh <see cref="Guid"/> session id, and re-invokes <see cref="RewindInvoker.StartInvoke"/> with the same RP + slot captured from the marker. The old provisional becomes a zombie that the load-time sweep (Phase 13) cleans up. Retry is RP-anchored and returns the player to FLIGHT regardless of which revert button was clicked.</description></item>
    ///   <item><description><see cref="DiscardReFlyHandler"/> — removes the current session's provisional recording from <see cref="RecordingStore.CommittedRecordings"/>, promotes the origin RP to persistent so the post-load <see cref="LoadTimeSweep"/> does not reap it, clears marker + journal, bumps the supersede state version, then stages the RP quicksave through the save-root copy path and calls <see cref="GamePersistence.LoadGame"/>, writes that game to persistent.sfs (the scene start reloads it), puts a tree an F9 detached back committed, and calls <see cref="HighLogic.LoadScene"/> to transition to <see cref="GameScenes.SPACECENTER"/> (Launch) or <see cref="GameScenes.EDITOR"/> with the clicked facility (Prelaunch). Does NOT call <see cref="TreeDiscardPurge.PurgeTree"/>; the tree's other RPs, supersede relations, and tombstones are preserved.</description></item>
    ///   <item><description><see cref="CancelHandler"/> — no session state changes; closes the pause menu stock left open, so the flight runs again.</description></item>
    /// </list>
    /// </para>
    /// </summary>
    internal static class RevertInterceptor
    {
        private const string SessionTag = "ReFlySession";
        private const string PatchTag = "RevertInterceptor";
        private const string RewindSaveTag = "RewindSave";

        /// <summary>
        /// The on-screen message of a Discard Re-Fly that could not read or copy the rewind point's
        /// save because another program holds it; the Re-Fly goes on.
        /// </summary>
        internal const string DiscardSaveFileInUseMessage =
            "Cannot discard the Re-Fly: a save file is in use by another program. Try again in a moment.";

        /// <summary>
        /// Test seam: set to non-null in unit tests to observe that the prefix
        /// asked the dialog to spawn. The real prefix path calls
        /// <see cref="ReFlyRevertDialog.Show"/>; tests can short-circuit.
        /// </summary>
        internal static Action<ReFlySessionMarker> DialogShowForTesting;

        /// <summary>
        /// Test seam: set to non-null in unit tests to observe the Retry
        /// handler firing <see cref="RewindInvoker.StartInvoke"/> without
        /// pulling in the full KSP load pipeline. Receives the <c>rp</c> and
        /// <c>slot</c> captured from the marker.
        /// </summary>
        internal static Action<RewindPoint, ChildSlot> RewindInvokeStartForTesting;

        /// <summary>
        /// Test seam: when non-null, suppresses the real
        /// <see cref="GamePersistence.LoadGame"/> call in
        /// <see cref="DiscardReFlyHandler"/>. Receives the resolved
        /// <see cref="RewindPoint"/> + the temp file load name the handler
        /// computed; lets unit tests observe the handler's intent without
        /// pulling in Unity statics.
        /// </summary>
        internal static Action<RewindPoint, string> DiscardReFlyLoadGameForTesting;

        /// <summary>
        /// Test seam: when non-null, suppresses <see cref="HighLogic.LoadScene"/>
        /// plus the <see cref="EditorDriver"/> pre-sets in
        /// <see cref="DiscardReFlyHandler"/>. Receives the target
        /// <see cref="GameScenes"/> value + the <see cref="EditorFacility"/>
        /// (meaningful only for <see cref="RevertTarget.Prelaunch"/>).
        /// </summary>
        internal static Action<GameScenes, EditorFacility> DiscardReFlyLoadSceneForTesting;

        /// <summary>
        /// Test seam: when non-null, overrides only the scene-dispatch result
        /// while still letting <see cref="DiscardReFlyHandler"/> arm its
        /// production one-shot suppressions.
        /// </summary>
        internal static Func<RevertTarget, EditorFacility, bool> DiscardReFlyDispatchSceneResultForTesting;

        /// <summary>
        /// Test seam: when non-null, suppresses the
        /// <see cref="ScreenMessages.PostScreenMessage"/> call the discard path
        /// uses for user-visible error toasts so unit tests can capture the
        /// message text without hitting the live UI.
        /// </summary>
        internal static Action<string> ScreenMessagePostForTesting;

        /// <summary>
        /// Test seam: when non-null, overrides the on-disk
        /// <see cref="File.Exists"/> check the handler runs against the origin
        /// RP's quicksave path before staging the copy. Returning <c>false</c>
        /// simulates a missing source file; returning <c>true</c> forces the
        /// "source present" branch regardless of the actual filesystem state.
        /// </summary>
        internal static Func<RewindPoint, bool> DiscardReFlyQuicksaveExistsForTesting;

        /// <summary>
        /// Test seam: when non-null, replaces the persistent.sfs write of the loaded rewind-point
        /// game (<see cref="WriteRewindPointGameAsPersistent"/>) and returns whether it succeeded.
        /// With it null and <see cref="DiscardReFlyLoadGameForTesting"/> set there is no loaded
        /// game, so the write is skipped.
        /// </summary>
        internal static Func<bool> DiscardReFlyWritePersistentForTesting;

        /// <summary>
        /// Clears all Phase 12 test seams, and the Discard Re-fly load intent a stubbed
        /// LoadGame / LoadScene run arms with no load to consume it (the in-game
        /// ReFlyRevertDialog tests reach the handler through these seams).
        /// </summary>
        internal static void ResetTestOverrides()
        {
            DiscardReFlyLoadIntent.ResetForTesting();
            DialogShowForTesting = null;
            RewindInvokeStartForTesting = null;
            DiscardReFlyLoadGameForTesting = null;
            DiscardReFlyLoadSceneForTesting = null;
            DiscardReFlyDispatchSceneResultForTesting = null;
            ScreenMessagePostForTesting = null;
            DiscardReFlyQuicksaveExistsForTesting = null;
            DiscardReFlyWritePersistentForTesting = null;
            PauseMenuOpenForTesting = null;
            PauseKeyReleasedForTesting = null;
            ClosePauseMenuForTesting = null;
        }

        /// <summary>
        /// Shared prefix dispatcher. Invoked by the two thin patch classes
        /// (<see cref="RevertToLaunchInterceptor"/> and
        /// <see cref="RevertToPrelaunchInterceptor"/>) with the appropriate
        /// <see cref="RevertTarget"/>. Returning <c>false</c> blocks the stock
        /// method body; returning <c>true</c> lets it run. Gate is simple:
        /// <c>ParsekScenario.Instance?.ActiveReFlySessionMarker != null</c>.
        /// </summary>
        /// <param name="target">Which revert button the player clicked.</param>
        /// <param name="facility">For <see cref="RevertTarget.Prelaunch"/>, the
        /// <see cref="EditorFacility"/> value the stock call passed (VAB or SPH).
        /// Captured into the Discard Re-fly closure so the handler's scene
        /// transition lands the player in the correct editor. Ignored when
        /// <paramref name="target"/> is <see cref="RevertTarget.Launch"/>.</param>
        internal static bool Prefix(RevertTarget target, EditorFacility facility = EditorFacility.VAB)
        {
            // S9 game-mode gate: stock revert runs untouched in a mission / scenario game.
            if (ParsekGameModeGate.CheckInert("RevertInterceptor.Prefix")) return true;
            if (!ShouldBlock(out var marker))
            {
                ParsekLog.Verbose(PatchTag,
                    $"Prefix: no active re-fly session — allowing stock RevertTo{target}");
                return true;
            }

            string sessionId = marker.SessionId ?? "<no-id>";
            ParsekLog.Info(PatchTag,
                $"Prefix: blocking stock RevertTo{target} sess={sessionId} target={target} facility={facility} — showing re-fly dialog");

            var dialogHook = DialogShowForTesting;
            if (dialogHook != null)
            {
                dialogHook(marker);
            }
            else
            {
                // Capture the marker + target + facility the handlers need at
                // dialog spawn time; the marker may be cleared by the time a
                // callback fires (Retry mutates it mid-invocation).
                var capturedMarker = marker;
                var capturedTarget = target;
                var capturedFacility = facility;
                ReFlyRevertDialog.Show(
                    marker,
                    capturedTarget,
                    onRetry: () => RetryHandler(capturedMarker, capturedTarget),
                    onDiscardReFly: () => DiscardReFlyHandler(capturedMarker, capturedTarget, capturedFacility),
                    onCancel: () => CancelHandler(capturedMarker, capturedTarget));
            }

            return false;
        }

        /// <summary>
        /// Back-compat overload for existing callers / tests that don't care
        /// about the revert-target context. Defaults to
        /// <see cref="RevertTarget.Launch"/>.
        /// </summary>
        internal static bool Prefix() => Prefix(RevertTarget.Launch);

        /// <summary>
        /// True when the active scenario has a non-null re-fly marker. Pulled
        /// out for direct unit-test invocation without Harmony scaffolding.
        /// </summary>
        internal static bool ShouldBlock(out ReFlySessionMarker marker)
        {
            marker = null;
            var scenario = ParsekScenario.Instance;
            if (ReferenceEquals(null, scenario)) return false;
            marker = scenario.ActiveReFlySessionMarker;
            return marker != null;
        }

        // ------------------------------------------------------------------
        // Callback handlers
        // ------------------------------------------------------------------

        /// <summary>
        /// Retry path: generate a fresh session id and re-invoke rewind with
        /// the same RP + slot. The old provisional + marker are cleared so
        /// <see cref="RewindInvoker.StartInvoke"/> sees a clean slate (its
        /// own precondition rejects a nested session). The old provisional
        /// recording is left in the committed list as a zombie — Phase 13
        /// load-time sweep purges zombies at next load. The attempt's ledger
        /// rows are removed first (<see cref="MergeDialog.RepairSessionBeforeRetry"/>).
        ///
        /// <para>
        /// Retry's semantics are RP-anchored and do not depend on
        /// <paramref name="target"/> — the RP quicksave is a flight-scene
        /// save, so Retry always lands the player back in FLIGHT regardless
        /// of whether they clicked Revert-to-Launch or Revert-to-VAB/SPH.
        /// The target is kept on the log line for symmetry with the other
        /// handlers.
        /// </para>
        /// </summary>
        internal static void RetryHandler(ReFlySessionMarker marker, RevertTarget target = RevertTarget.Launch)
        {
            if (marker == null)
            {
                ParsekLog.Warn(SessionTag, $"RetryHandler: null marker target={target} — cannot retry");
                CloseLeftoverPauseMenu("Retry refused", null);
                return;
            }

            string oldSessionId = marker.SessionId ?? "<no-id>";
            string rpId = marker.RewindPointId ?? "<no-rp>";

            // Look up the RP + slot from scenario by id before clearing the
            // marker, so the later StartInvoke call has valid inputs even
            // though the marker is gone.
            RewindPoint rp = FindRewindPointById(rpId);
            if (rp == null)
            {
                ParsekLog.Error(SessionTag,
                    $"RetryHandler: cannot resolve rp={rpId} for sess={oldSessionId} target={target} — aborting retry");
                ReFlyRevertDialog.ClearLock();
                CloseLeftoverPauseMenu("Retry refused", oldSessionId);
                return;
            }

            ChildSlot slot = FindSlotForMarker(rp, marker);
            if (slot == null)
            {
                ParsekLog.Error(SessionTag,
                    $"RetryHandler: cannot resolve slot for origin={marker.OriginChildRecordingId ?? "<none>"} " +
                    $"in rp={rpId} sess={oldSessionId} target={target} — aborting retry");
                ReFlyRevertDialog.ClearLock();
                CloseLeftoverPauseMenu("Retry refused", oldSessionId);
                return;
            }

            // The future-RP gate (StartInvoke's CanInvoke) runs only after the session
            // below is torn down, so a refusal there would strand the player with no
            // session and no re-fly. Check it first, while the session is still intact.
            // Production cannot reach this (an RP quicksave is written after the RP stamps
            // its UT, so a session starts at or after it); injected fixtures can.
            if (RewindInvoker.IsRewindPointInFutureNow(rp, out double nowUT))
            {
                ParsekLog.Warn(SessionTag,
                    $"RetryHandler: rp={rpId} ut={rp.UT.ToString("R", System.Globalization.CultureInfo.InvariantCulture)} " +
                    $"is in the future of nowUT={nowUT.ToString("R", System.Globalization.CultureInfo.InvariantCulture)} " +
                    $"- refusing retry, session sess={oldSessionId} kept");
                ReFlyRevertDialog.ClearLock();
                CloseLeftoverPauseMenu("Retry refused", oldSessionId);
                return;
            }

            // The reinstall gate (owner ruling 7) is also read by StartInvoke after the teardown;
            // check it first for the same reason. A gap load closes every session, so only an
            // injected fixture reaches this.
            if (RewindLauncher.IsBeforeLatestReinstall(rp.UT, "re-fly retry rp=" + rpId))
            {
                ParsekLog.Warn(SessionTag,
                    $"RetryHandler: rp={rpId} is dated before the latest reinstall - refusing retry, " +
                    $"session sess={oldSessionId} kept");
                ReFlyRevertDialog.ClearLock();
                CloseLeftoverPauseMenu("Retry refused", oldSessionId);
                return;
            }

            ParsekLog.Info(SessionTag,
                $"End reason=retry sess={oldSessionId} rp={rpId} slot={slot.SlotIndex} target={target}");

            // Vessel names (design 7.6, ruling 5): Retry cancels the attempt the way a revert
            // cancels a flight, so the stock renames made inside it are undone. Its load
            // classifies ReFlyStart, which a fresh invoke shares, so the undo runs here.
            VesselNameStore.UndoCurrentFlightEpoch("refly-retry sess=" + oldSessionId);
            ModProgressHooks.RaiseReFlyAttemptUndone(marker.SessionId, "retry");

            // While the marker still names the session: the game before its Re-Fly is what this
            // Restart goes back to when it fails.
            ReFlyReturnSave.TakeBackForRestart(marker.SessionId);

            // Clear the active marker so the new StartInvoke precondition
            // (§7.5) sees no active session. The provisional recording stays
            // in the committed list and will be swept as a zombie.
            var scenario = ParsekScenario.Instance;
            if (!ReferenceEquals(null, scenario))
            {
                scenario.ClearActiveReFlySessionMarker("marker-cleared");
                // Before StartInvoke captures the reconciliation bundle: drop the attempt's
                // ledger rows (the re-invoke's post-load recalculation walks the ledger
                // without them).
                MergeDialog.RepairSessionBeforeRetry(
                    scenario, marker, "RetryHandler", ParsekFlight.Instance?.ActiveTreeForSerialization);
                // Live variant (route-timeline events): Retry is a player click
                // in flight; ERS visibility shifts here must stamp route markers.
                scenario.BumpSupersedeStateVersionLive();
                ReFlyRevertButtonGate.Apply("RetryHandler:marker-cleared");
                // #688 follow-up: drop the captured pre-Re-Fly anchor
                // trajectory snapshot (matches SupersedeCommit's cleanup;
                // retry restarts a fresh session, the previous capture is
                // dead weight).
                SupersedeCommit.ClearPreReFlyAnchorSnapshotsForSession(oldSessionId);
                ParsekLog.Verbose(SessionTag,
                    $"RetryHandler: marker cleared for sess={oldSessionId} target={target}; re-invoking rewind");
            }

            var invokeHook = RewindInvokeStartForTesting;
            if (invokeHook != null)
            {
                invokeHook(rp, slot);
                return;
            }

            RewindInvoker.StartInvoke(rp, slot, saveRunningGame: false);
            // A started invocation stays pending until its loaded scene consumes it. One that was
            // refused or failed has already ended the session this flight belongs to, so the game
            // goes back to the one before the Re-Fly; without that file the player stays here.
            if (!RewindInvokeContext.Pending
                && !(ReFlyReturnSave.AskForReturn() && RewindInvoker.ReturnToGameBeforeReFly()))
            {
                ReFlyReturnSave.Drop("the Restart did not start");
                ParsekScenario.KeepSessionTreeReplaying(marker, null, duringLoad: false, sessionEnd: "retry-did-not-start");
                CloseLeftoverPauseMenu("Retry did not start", oldSessionId);
            }
        }

        /// <summary>
        /// Discard Re-fly path (design §6.14): session-scoped cleanup that
        /// throws away only the current re-fly attempt's artifacts, reloads
        /// the origin RP's quicksave, and transitions to the scene the player
        /// clicked. The tree's other Rewind Points, supersede relations, and
        /// tombstones stay intact; the Unfinished Flights entry for the
        /// origin split stays visible because the origin RP is promoted from
        /// <c>SessionProvisional=true</c> to persistent BEFORE the marker is
        /// cleared (so <see cref="LoadTimeSweep"/>'s post-load RP-discard
        /// pass leaves it alone per <c>LoadTimeSweep.cs:139</c>'s
        /// <c>if (!rp.SessionProvisional) continue;</c> invariant).
        ///
        /// <para>
        /// Steps, each recoverable — a failure in step N must not strand
        /// half-cleared state for step N+1:
        /// <list type="number">
        ///   <item><description>Validate marker + resolve the origin RP.</description></item>
        ///   <item><description>Defensive check: refuse if <see cref="ParsekScenario.ActiveMergeJournal"/> is non-null (dialog gate also hides the button in that case).</description></item>
        ///   <item><description>Stage the origin RP's quicksave: copy it to the save root via <see cref="RewindInvoker.CopyQuicksaveToSaveRoot"/> and keep the copy open. Held by another program to the end of a short wait: one message, nothing changed, the re-fly goes on.</description></item>
        ///   <item><description>Remove the provisional re-fly recording from <see cref="RecordingStore"/> (by-id inline lookup; <see cref="RecordingStore.RemoveCommittedInternal"/> bumps <c>StateVersion</c>).</description></item>
        ///   <item><description>Promote the origin RP: <c>SessionProvisional=false</c>, <c>CreatingSessionId=null</c>.</description></item>
        ///   <item><description>Clear <c>ActiveReFlySessionMarker</c> + <c>ActiveMergeJournal</c>.</description></item>
        ///   <item><description>Bump <c>SupersedeStateVersion</c> (belt-and-braces; <c>RemoveCommittedInternal</c> also bumped <c>StateVersion</c>).</description></item>
        ///   <item><description>Defensively delete the prior session's temp quicksave <c>saves/&lt;save&gt;/Parsek_Rewind_&lt;sessionId&gt;.sfs</c> (99% path: already gone).</description></item>
        ///   <item><description>Check the origin RP's quicksave exists on disk; if missing, show an error toast and leave the player in flight (marker is already cleared so Revert again lands on Continue Flying or Retry).</description></item>
        ///   <item><description><see cref="GamePersistence.LoadGame"/> of the staged copy, delete temp, assign <see cref="HighLogic.CurrentGame"/>.</description></item>
        ///   <item><description>Transition: <see cref="HighLogic.LoadScene(GameScenes)"/> with <see cref="GameScenes.SPACECENTER"/> (Launch) or (for Prelaunch) pre-set <c>EditorDriver.StartupBehaviour=START_CLEAN</c> + <c>EditorDriver.editorFacility=facility</c> then <see cref="GameScenes.EDITOR"/>.</description></item>
        ///   <item><description>Log <c>[ReFlySession] End reason=discardReFly sess=&lt;id&gt; target=&lt;Launch|Prelaunch&gt; facility=&lt;VAB|SPH|--&gt;</c>.</description></item>
        /// </list>
        /// </para>
        /// </summary>
        internal static void DiscardReFlyHandler(
            ReFlySessionMarker marker,
            RevertTarget target = RevertTarget.Launch,
            EditorFacility facility = EditorFacility.VAB)
        {
            if (marker == null)
            {
                ParsekLog.Warn(SessionTag,
                    $"DiscardReFlyHandler: null marker target={target} — cannot discard");
                CloseLeftoverPauseMenu("Discard Re-Fly refused", null);
                return;
            }

            string sessionId = marker.SessionId ?? "<no-id>";
            string rpId = marker.RewindPointId;
            string activeReFlyRecId = marker.ActiveReFlyRecordingId;

            // Defensive: refuse when a merge journal is active. The dialog
            // also hides the Discard button in that case (see
            // ReFlyRevertDialog.Show). Belt-and-braces: any call site that
            // bypasses the dialog (e.g. a test) gets a clear Warn log + user
            // toast instead of a half-run handler.
            var scenario = ParsekScenario.Instance;
            if (!ReferenceEquals(null, scenario) && scenario.ActiveMergeJournal != null)
            {
                ParsekLog.Warn(SessionTag,
                    $"DiscardReFlyHandler: refusing — merge journal active " +
                    $"sess={sessionId} target={target} journal={scenario.ActiveMergeJournal.JournalId ?? "<no-id>"}");
                PostScreenMessage("Discard Re-fly: merge in progress — retry in a moment");
                CloseLeftoverPauseMenu("Discard Re-Fly refused", sessionId);
                return;
            }

            RewindPoint originRp = FindRewindPointById(rpId);
            if (string.IsNullOrEmpty(rpId) || originRp == null)
            {
                ParsekLog.Error(SessionTag,
                    $"DiscardReFlyHandler: unresolvable rp={(rpId ?? "<none>")} sess={sessionId} " +
                    $"target={target} — clearing session artifacts but skipping scene transition");

                // Step 3-6 still run so the session does not strand the
                // player behind the marker; skip 7-10 (no RP to reload).
                MergeDialog.AttemptDiscardSummary unloadedPrune =
                    MergeDialog.PruneActiveReFlyAttemptOwnedTopology(
                        marker, "RevertInterceptor:DiscardReFly:rp-unresolvable",
                        ParsekFlight.Instance?.ActiveTreeForSerialization);
                MergeDialog.ReleaseAttemptTreeFromPendingSlots(
                    marker, unloadedPrune.AttemptIds, "DiscardReFlyHandler:rp-unresolvable");
                if (!ReferenceEquals(null, scenario))
                {
                    // The merge-dialog discard's session-state half: pending science,
                    // marker, journal, supersede caches (live variant: player Discard
                    // click), stock revert gate, pre-Re-Fly anchor snapshots.
                    MergeDialog.EndDiscardedReFlySession(
                        scenario, sessionId, "DiscardReFlyHandler:rp-unresolvable");
                }

                PostScreenMessage("Discard Re-fly failed: rewind point missing");
                ParsekLog.Info(SessionTag,
                    $"End reason=discardReFly sess={sessionId} target={target}" +
                    (target == RevertTarget.Prelaunch ? $" facility={facility}" : " facility=--") +
                    " dispatched=false");
                StayInFlightAfterFailedDiscard(marker, sessionId);
                return;
            }

            // Step 2b: stage the rewind point's quicksave while the session is whole. This is the
            // only file the discard cannot do without; one another program holds is tried again
            // for a moment, and held to the end the click changes nothing and says so. The copy
            // then stays open until step 9 loads it, so nobody can take it after the session has
            // ended. Any other failure (a damaged file, a refused access) still ends the session,
            // and step 9 reports it: it may be there on every click, and a Discard is never
            // refused for good.
            var loadGameHook = DiscardReFlyLoadGameForTesting;
            bool quicksaveExists = QuicksaveExists(originRp);
            string discardSessionId = "discard_" + Guid.NewGuid().ToString("N");
            // Closed and deleted on every way out of this method, an exception included.
            using var staged = new StagedRewindPoint();
            Exception stageFailure = null;
            if (loadGameHook == null && quicksaveExists)
            {
                stageFailure = TryStageRewindPoint(originRp, discardSessionId, staged);
                if (FileIOUtils.IsSharingViolation(stageFailure as IOException))
                {
                    ParsekLog.Warn(RewindSaveTag,
                        $"DiscardReFly: stopped before any change, the rewind point's save is held by another " +
                        $"program rp={rpId} sess={sessionId} target={target}: " +
                        $"{stageFailure.GetType().Name}: {stageFailure.Message}");
                    PostScreenMessage(DiscardSaveFileInUseMessage);
                    CloseLeftoverPauseMenu("Discard Re-Fly stopped", sessionId);
                    return;
                }
            }

            // Step 3: drop the provisional + every other in-memory artifact
            // the abandoned attempt produced (the fork dictionary entry in
            // any in-memory tree, attempt-authored debris children created
            // by ParsekFlight.CreateBreakupChildRecording, session-authored
            // branch points, dangling parent/child id refs on surviving BPs,
            // stale tree.ActiveRecordingId, sidecar files, recorded events).
            // Pre-PR-#734 only the flat CommittedRecordings entry was
            // removed; the committed-tree-attach shape introduced by the
            // post-#734 fork model meant the abandoned attempt could
            // survive in any committed tree that owned the marker's tree id.
            // The shared MergeDialog helper prunes the in-memory tree that
            // HOLDS the fork (MergeDialog.ResolveReFlyAttemptTree): the
            // Pending/Committed/live-active chain FindTreeForReFlyFork uses,
            // except that the live tree wins when the committed original
            // under the same id does not hold the attempt.
            MergeDialog.AttemptDiscardSummary pruneSummary =
                MergeDialog.PruneActiveReFlyAttemptOwnedTopology(
                    marker, "RevertInterceptor:DiscardReFly",
                    ParsekFlight.Instance?.ActiveTreeForSerialization);

            // Step 3b: a re-flown ship that crashed has no live tree for the suppressions below to
            // drop; its finished tree waits in the pending slot. It leaves here, before the exits
            // that keep the player in flight, whose next scene exit would commit it. A mission this
            // puts back stays committed when the scene then does not open: nothing live holds it.
            MergeDialog.ReleaseAttemptTreeFromPendingSlots(
                marker, pruneSummary.AttemptIds, "DiscardReFlyHandler");

            // Step 4: promote the origin RP to persistent BEFORE clearing
            // the marker — LoadTimeSweep's RP-discard pass in the fresh
            // scenario skips any RP with SessionProvisional=false, which is
            // how we keep the Unfinished Flights row visible (the §5.4
            // BranchPoint->RP check requires an RP to resolve).
            if (originRp.SessionProvisional)
            {
                originRp.SessionProvisional = false;
                ParsekLog.Info(SessionTag,
                    $"Origin RP promoted to persistent rp={rpId} sess={sessionId} reason=discardReFly");
            }
            else
            {
                ParsekLog.Verbose(SessionTag,
                    $"Origin RP already persistent rp={rpId} sess={sessionId} — no promotion needed");
            }
            // Always clear CreatingSessionId — defensive against invariant
            // violations where a persistent RP can carry a stale
            // CreatingSessionId from a crashed session.
            originRp.CreatingSessionId = null;

            // Step 5-6: clear scenario session state + bump caches through the
            // merge-dialog discard's session-state half (pending science, marker,
            // journal, live supersede bump, revert gate, anchor snapshots). The
            // gate is applied now so the failure paths in steps 8-9 (which may
            // bail and leave the player in flight) do not strand a forced
            // CanRevertToPostInit; on success the next FlightDriver.Start
            // recomputes it.
            if (!ReferenceEquals(null, scenario))
            {
                MergeDialog.EndDiscardedReFlySession(
                    scenario, sessionId, "DiscardReFlyHandler:marker-cleared");
            }
            ModProgressHooks.RaiseReFlyAttemptUndone(sessionId, "discard");

            // Step 7: defensively clean up the prior session's temp quicksave
            // (the normal path deletes this in RewindInvoker.ConsumePostLoad's
            // finally block; this is belt-and-braces for a crash-resumed
            // session where that finally never ran).
            TryDeletePriorSessionTemp(sessionId);

            // Step 8: verify the origin RP's quicksave is present on disk.
            if (!quicksaveExists)
            {
                ParsekLog.Error(RewindSaveTag,
                    $"DiscardReFly: rewind point quicksave missing rp={rpId} sess={sessionId} " +
                    $"file='{originRp.QuicksaveFilename ?? "<none>"}'");
                PostScreenMessage("Discard Re-fly failed: rewind point quicksave missing");
                ParsekLog.Info(SessionTag,
                    $"End reason=discardReFly sess={sessionId} target={target}" +
                    (target == RevertTarget.Prelaunch ? $" facility={facility}" : " facility=--") +
                    " dispatched=false");
                StayInFlightAfterFailedDiscard(marker, sessionId);
                return;
            }

            // Step 9: LoadGame of the copy step 2b staged, then LoadScene.
            // In unit tests DiscardReFlyLoadGameForTesting short-circuits
            // the staging and the load: we skip the real copy (no KSP
            // filesystem to copy from) and synthesize a fake temp name so
            // the seam still sees the handler's intent.
            bool loadSucceeded;
            if (loadGameHook != null)
            {
                string fakeTempName = "Parsek_Rewind_" + discardSessionId;
                loadGameHook(originRp, fakeTempName);
                loadSucceeded = true;
            }
            else
            {
                if (stageFailure != null)
                {
                    ParsekLog.Error(RewindSaveTag,
                        $"DiscardReFly: copy-to-root threw rp={rpId} sess={sessionId}: " +
                        $"{stageFailure.GetType().Name}: {stageFailure.Message}");
                    PostScreenMessage("Discard Re-fly failed: could not stage rewind point");
                    ParsekLog.Info(SessionTag,
                        $"End reason=discardReFly sess={sessionId} target={target}" +
                        (target == RevertTarget.Prelaunch ? $" facility={facility}" : " facility=--") +
                        " dispatched=false");
                    StayInFlightAfterFailedDiscard(marker, sessionId);
                    return;
                }

                if (string.IsNullOrEmpty(staged.Path) || string.IsNullOrEmpty(staged.LoadName))
                {
                    ParsekLog.Error(RewindSaveTag,
                        $"DiscardReFly: staging returned empty path rp={rpId} sess={sessionId}");
                    PostScreenMessage("Discard Re-fly failed: could not stage rewind point");
                    ParsekLog.Info(SessionTag,
                        $"End reason=discardReFly sess={sessionId} target={target}" +
                        (target == RevertTarget.Prelaunch ? $" facility={facility}" : " facility=--") +
                        " dispatched=false");
                    StayInFlightAfterFailedDiscard(marker, sessionId);
                    return;
                }

                loadSucceeded = TryLoadGameAndAssign(staged, rpId, sessionId);
            }

            if (!loadSucceeded)
            {
                PostScreenMessage("Discard Re-fly failed: could not load rewind point");
                ParsekLog.Info(SessionTag,
                    $"End reason=discardReFly sess={sessionId} target={target}" +
                    (target == RevertTarget.Prelaunch ? $" facility={facility}" : " facility=--") +
                    " dispatched=false");
                StayInFlightAfterFailedDiscard(marker, sessionId);
                return;
            }

            // Step 9a: what the rewind point's quicksave knew (its own PARSEK node, before step 9b
            // splices the live one into it), for the landed load's restored-world reconcile
            // (todo REWIND-LOSES-HISTORY-FLOWN-AFTER-SAVE) and its route reconcile. A test load
            // hook loads no game.
            ConfigNode rewindPointNode = loadGameHook != null ? null : ReadCurrentGameParsekScenarioNode();
            ConfigNode landedRouteState = Logistics.RouteStore.CopySavedRouteState(rewindPointNode);
            ParsekScenario.ParkRestoredWorldSaveInventory(
                rewindPointNode,
                RewindSpawnScope.RestoredWorldContextDiscardReFly,
                marker?.TreeId);

            // Step 9b: the scene this discard opens (SpaceCenterMain.Start / EditorDriver.Start)
            // reloads persistent.sfs, not HighLogic.CurrentGame, and every flight start
            // (FlightDriver.PostInit, an F9 included) rewrote that file during the session. Write
            // the rewind point's game there first, as stock's non-flight quickload does
            // (QuickSaveLoad.onQuickloadPipelineFinished), so the player lands at the rewind point
            // and not at the session's last persistent write (todo
            // DISCARD-REFLY-LANDS-ON-PERSISTENT-NOT-THE-REWIND-POINT). A failed write falls back
            // to the old landing rather than strand the player in an ended session.
            bool persistentWritten = WriteRewindPointGameAsPersistent(
                loadGameHook != null, rpId, sessionId, landedRouteState);
            // Without the write the scene lands in the session's last persistent.sfs, whose own
            // node holds the routes of that world.
            if (!persistentWritten && loadGameHook == null)
                landedRouteState = Logistics.RouteStore.CopySavedRouteState(
                    ParsekScenario.TryLoadCarryForwardSourceParsekNode(out _));

            // Step 9c: an F9 during the session detached the committed copy of its tree, so the
            // pruned tree may be the only instance left; put it back committed before the scene
            // exit below drops the live reference (todo
            // ESC-DISCARD-REFLY-AFTER-A-QUICKLOAD-MAY-LOSE-THE-TREE).
            bool restoredDetachedTree = MergeDialog.RestoreDetachedTreeAfterEscDiscard(
                marker, pruneSummary, "DiscardReFlyHandler");

            // The next OnLoad is this discard's own load; its early classification reads this.
            // Its consumed line compares the scene's loaded clock with the clock of the rewind-point
            // quicksave just loaded (what the persistent write above put on disk).
            DiscardReFlyLoadIntent.Arm(target, sessionId,
                loadGameHook != null ? double.NaN : ReadLoadedGameUT(), landedRouteState);

            string facilityText = target == RevertTarget.Prelaunch
                ? $" facility={facility}"
                : " facility=--";
            bool suppressionArmed = false;
            if (DiscardReFlyLoadSceneForTesting == null)
            {
                PendingTreeSlot.ArmNextTreeSceneExitCommitSuppression(
                    $"discardReFly sess={sessionId} target={target}{facilityText}");
                PendingTreeSlot.ArmNextActiveTreeRestoreSuppression(
                    $"discardReFly sess={sessionId} target={target}{facilityText}");
                suppressionArmed = true;
            }

            // Step 10: scene transition.
            bool dispatched = DispatchScene(target, facility);
            if (!dispatched)
                DiscardReFlyLoadIntent.Clear("DiscardReFly:scene-dispatch-failed");
            if (!dispatched)
                VesselIdTables.Rebuild("Discard Re-Fly scene did not open");
            if (!dispatched && restoredDetachedTree && pruneSummary.Tree != null)
            {
                // The player stays in flight on the live tree; the scene exit that will commit
                // it later must not find a second, committed instance under the same id.
                bool removed = RecordingStore.RemoveCommittedTreeById(
                    pruneSummary.Tree.Id, "DiscardReFly:scene-dispatch-failed");
                ParsekLog.Warn(SessionTag,
                    $"DiscardReFly: scene dispatch failed; took the restored tree back out of the " +
                    $"committed store tree={pruneSummary.Tree.Id ?? "<none>"} removed={removed}");
            }
            if (!dispatched && suppressionArmed)
            {
                if (PendingTreeSlot.TryConsumeNextTreeSceneExitCommitSuppression(
                    target == RevertTarget.Prelaunch ? GameScenes.EDITOR : GameScenes.SPACECENTER,
                    out string consumedReason))
                {
                    ParsekLog.Warn(SessionTag,
                        "DiscardReFly: scene dispatch failed; consumed tree scene-exit " +
                        $"commit suppression to prevent leak reason='{consumedReason}'");
                }
                if (PendingTreeSlot.TryConsumeNextActiveTreeRestoreSuppression(
                    "DiscardReFly:scene-dispatch-failed",
                    out string restoreReason))
                {
                    ParsekLog.Warn(SessionTag,
                        "DiscardReFly: scene dispatch failed; consumed active-tree " +
                        $"restore suppression to prevent leak reason='{restoreReason}'");
                }
            }

            // Step 11: log end line. Append dispatched=<true|false> so greppers can
            // filter on dispatched=<true|false> symmetrically across the
            // success and failure paths.
            ParsekLog.Info(SessionTag,
                $"End reason=discardReFly sess={sessionId} target={target}{facilityText} " +
                $"dispatched={(dispatched ? "true" : "false")} " +
                $"persistentWritten={(persistentWritten ? "true" : "false")} " +
                $"restoredDetachedTree={(restoredDetachedTree ? "true" : "false")}");
            if (!dispatched) StayInFlightAfterFailedDiscard(marker, sessionId);
        }

        /// <summary>
        /// A discard that ended the session and then could not open the rewind point's world: the
        /// player flies on in the session's world, so the mission's other ships keep replaying
        /// (<see cref="ParsekScenario.KeepSessionTreeReplaying(ReFlySessionMarker, Recording, bool, string)"/>).
        /// </summary>
        private static void StayInFlightAfterFailedDiscard(ReFlySessionMarker marker, string sessionId)
        {
            ParsekScenario.KeepSessionTreeReplaying(marker, null, duringLoad: false, sessionEnd: "discard-could-not-load");
            CloseLeftoverPauseMenu("Discard Re-Fly failed", sessionId);
        }

        /// <summary>
        /// Test seams: when non-null, each replaces one live call in <see cref="CloseLeftoverPauseMenu"/>:
        /// the pause menu's open state, the pause key and <c>PauseMenu.Close</c>.
        /// </summary>
        internal static Func<bool> PauseMenuOpenForTesting;
        internal static Func<bool> PauseKeyReleasedForTesting;
        internal static Action ClosePauseMenuForTesting;

        /// <summary>
        /// Cancel path (Continue Flying, or Esc on the dialog): the marker and all session state
        /// are left untouched, and the flight runs again.
        /// </summary>
        internal static void CancelHandler(ReFlySessionMarker marker, RevertTarget target = RevertTarget.Launch)
        {
            string sessionId = marker?.SessionId ?? "<no-id>";
            ParsekLog.Info(SessionTag, $"Revert dialog cancelled sess={sessionId} target={target}");
            CloseLeftoverPauseMenu("Revert dialog cancelled", sessionId);
        }

        /// <summary>
        /// The player stays in flight after a stock pause-menu button whose scene load did not
        /// happen: a cancelled revert dialog, a Retry or Discard Re-Fly that was refused or
        /// failed, a main-menu exit whose save failed. Stock's button dismisses the pause menu's
        /// popup but leaves the menu open and the game paused, because its own scene load ends
        /// both; without that load nothing else would. Does nothing with no pause menu open.
        /// </summary>
        internal static void CloseLeftoverPauseMenu(string after, string sessionId)
        {
            bool menuOpen = PauseMenuOpenForTesting != null ? PauseMenuOpenForTesting() : IsPauseMenuOpen();
            if (!menuOpen) return;
            bool keyReleased = PauseKeyReleasedForTesting != null
                ? PauseKeyReleasedForTesting()
                : ReadPauseKeyReleased();
            bool close = ShouldCloseLeftoverPauseMenu(menuOpen, keyReleased);
            ParsekLog.Info(PatchTag, (after ?? "<none>") + " with the pause menu still open: " +
                (close ? "closing it, the flight runs again"
                    : "stock closes it on this same key press") + $" sess={sessionId ?? "<no-id>"}");
            if (!close) return;
            if (ClosePauseMenuForTesting != null) ClosePauseMenuForTesting();
            else ClosePauseMenu();
        }

        /// <summary>
        /// Pure: whether Parsek closes the pause menu itself. Not in the frame the pause
        /// key is released: stock's <c>PauseMenu.Update</c> closes an open menu on that release,
        /// and one closed here first would be opened again by it.
        /// </summary>
        internal static bool ShouldCloseLeftoverPauseMenu(bool pauseMenuOpen, bool pauseKeyReleasedThisFrame)
            => pauseMenuOpen && !pauseKeyReleasedThisFrame;

        private static bool IsPauseMenuOpen()
        {
            try { return ReadPauseMenuOpen(); }
            catch (Exception ex)
            {
                ParsekLog.Verbose(PatchTag, $"pause menu state unreadable: {ex.GetType().Name}: {ex.Message}");
                return false;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ReadPauseMenuOpen() => PauseMenu.exists && PauseMenu.isOpen;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ReadPauseKeyReleased() => GameSettings.PAUSE.GetKeyUp();

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ClosePauseMenu() => PauseMenu.Close();

        // ------------------------------------------------------------------
        // Discard Re-fly helpers
        // ------------------------------------------------------------------

        // RemoveProvisionalById was deleted - both call sites now route
        // through MergeDialog.PruneActiveReFlyAttemptOwnedTopology so the
        // committed-tree-attach + structural-mutation cleanup runs on the
        // Esc/Revert Discard path too.

        /// <summary>
        /// Discard Re-fly step 8: the origin point's stored quicksave exists under either name
        /// (<c>&lt;rpId&gt;.sfs.gz</c> or <c>&lt;rpId&gt;.sfs</c>). A missing file still ends the
        /// session (steps 3-7), so a reader blind to the compressed name would end every Discard
        /// Re-fly of a compressed point and then refuse the load.
        /// </summary>
        internal static bool QuicksaveExists(RewindPoint rp)
        {
            var override_ = DiscardReFlyQuicksaveExistsForTesting;
            if (override_ != null)
            {
                try { return override_(rp); }
                catch (Exception ex)
                {
                    ParsekLog.Warn(SessionTag,
                        $"DiscardReFlyQuicksaveExistsForTesting threw: {ex.GetType().Name}: {ex.Message}");
                    return false;
                }
            }

            if (rp == null || string.IsNullOrEmpty(rp.QuicksaveFilename))
                return false;
            try
            {
                return !string.IsNullOrEmpty(RewindInvoker.ResolveStoredQuicksavePath(rp));
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(SessionTag,
                    $"DiscardReFly: QuicksaveExists check threw rp={rp.RewindPointId}: {ex.GetType().Name}: {ex.Message}");
                return false;
            }
        }

        private static void TryDeletePriorSessionTemp(string sessionId)
        {
            if (string.IsNullOrEmpty(sessionId)) return;
            try
            {
                string root = KSPUtil.ApplicationRootPath ?? "";
                string saveFolder = HighLogic.SaveFolder ?? "";
                if (string.IsNullOrEmpty(root) || string.IsNullOrEmpty(saveFolder)) return;

                string path = Path.Combine(root, "saves", saveFolder,
                    "Parsek_Rewind_" + sessionId + ".sfs");
                if (File.Exists(path))
                {
                    File.Delete(path);
                    ParsekLog.Verbose(SessionTag,
                        $"DiscardReFly: deleted prior session temp '{path}'");
                }
                else
                {
                    ParsekLog.Verbose(SessionTag,
                        $"DiscardReFly: no prior session temp to delete sess={sessionId}");
                }
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(SessionTag,
                    $"DiscardReFly: prior session temp delete threw sess={sessionId}: {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>
        /// The copy of the rewind point's quicksave in the save root, open for reading until the
        /// load. <see cref="Dispose"/> closes it, then deletes it (Windows does not delete a file
        /// a handle still holds); a second call does nothing.
        /// </summary>
        private sealed class StagedRewindPoint : IDisposable
        {
            internal string Path;
            internal string LoadName;
            internal FileStream Hold;

            public void Dispose()
            {
                Hold?.Dispose();
                Hold = null;
                TryDeleteTemp(Path);
                Path = null;
            }

            internal static void TryDeleteTemp(string tempPath)
            {
                if (string.IsNullOrEmpty(tempPath)) return;
                try
                {
                    if (File.Exists(tempPath))
                    {
                        File.Delete(tempPath);
                        ParsekLog.Verbose(SessionTag,
                            $"DiscardReFly: deleted staging temp '{tempPath}'");
                    }
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn(SessionTag,
                        $"DiscardReFly: staging temp delete threw '{tempPath}': {ex.GetType().Name}: {ex.Message}");
                }
            }
        }

        /// <summary>
        /// Copies the rewind point's quicksave to the save root and keeps the copy open for
        /// reading, which stock's own read of it shares, so no other program can take it before the
        /// load. Waits out another program's short hold on either file
        /// (<see cref="FileIOUtils.RetryWhileHeld"/>). Returns null when it worked (the paths are
        /// empty when there was nothing to copy), else the exception, with no copy left behind, a
        /// half written one included.
        /// </summary>
        private static Exception TryStageRewindPoint(RewindPoint rp, string stagingId, StagedRewindPoint staged)
        {
            int tries = 0;
            try
            {
                FileIOUtils.RetryWhileHeld(last =>
                {
                    tries++;
                    if (string.IsNullOrEmpty(staged.Path))
                        RewindInvoker.CopyQuicksaveToSaveRoot(rp, stagingId, out staged.Path, out staged.LoadName);
                    if (!string.IsNullOrEmpty(staged.Path))
                        staged.Hold = new FileStream(staged.Path, FileMode.Open, FileAccess.Read, FileShare.Read);
                }, new FileIOUtils.HeldFileBudget());
                if (tries > 1)
                    ParsekLog.Info(RewindSaveTag,
                        $"DiscardReFly: rewind point save was locked by another program, staged on attempt {tries} " +
                        $"rp={rp?.RewindPointId ?? "<none>"}");
                return null;
            }
            catch (Exception ex)
            {
                staged.Dispose();
                // A copy that failed half way never handed its path over.
                string saveRoot = RewindInvoker.ResolveStagingSaveRoot(out _, out _);
                if (!string.IsNullOrEmpty(saveRoot))
                    StagedRewindPoint.TryDeleteTemp(Path.Combine(saveRoot, "Parsek_Rewind_" + stagingId + ".sfs"));
                return ex;
            }
        }

        private static bool TryLoadGameAndAssign(StagedRewindPoint staged, string rpId, string sessionId)
        {
            try
            {
                ParsekLog.Info(RewindSaveTag,
                    $"DiscardReFly: loading temp tempPath='{staged.Path}' loadName='{staged.LoadName}' " +
                    $"saveFolder='{HighLogic.SaveFolder ?? "<none>"}'");
                // Parsek's time travel keeps the current difficulty settings (owner ruling Q1);
                // the rewind-point game is written to persistent.sfs from CurrentGame next.
                ConfigNode liveParameters = DifficultySettingsCarry.CaptureLive("DiscardReFly");
                // A rewind keeps every alarm (owner ruling 2026-12-29).
                AlarmCapture liveAlarms = AlarmCarry.CaptureLive("DiscardReFly", GhostMapPresence.IsGhostOrDroneVessel,
                    GhostMapPresence.FindRecordingIdByVesselPid, EffectiveState.ComputeERS);
                // The session world's vessels, for the unrecorded ones the rewind point's world
                // lacks (todo REWIND-RESTORED-WORLD-PHASE-3 part B); vessels only.
                PreRewindWorldCapture.CaptureLiveVessels("DiscardReFly", GhostMapPresence.IsGhostOrDroneVessel,
                    RewindLauncher.ReadPreRewindParsekSpawnPids());
                Game game = GamePersistence.LoadGame(
                    staged.LoadName, HighLogic.SaveFolder, true, false);
                if (game == null)
                {
                    PreRewindWorldCapture.Drop("Discard Re-fly load failed");
                    VesselIdTables.Rebuild("Discard Re-Fly load failed");
                    ParsekLog.Error(RewindSaveTag,
                        $"DiscardReFly: LoadGame returned null rp={rpId} sess={sessionId}");
                    return false;
                }

                DifficultySettingsCarry.ApplyTo(game, liveParameters, "DiscardReFly");
                LaunchCounterCarry.KeepHigher(game, HighLogic.CurrentGame, "DiscardReFly");
                RewindMissingScenarios.AddTo(game, "DiscardReFly");
                AlarmCarry.ApplyTo(game, liveAlarms, "DiscardReFly");
                HighLogic.CurrentGame = game;
                return true;
            }
            catch (Exception ex)
            {
                PreRewindWorldCapture.Drop("Discard Re-fly load threw");
                VesselIdTables.Rebuild("Discard Re-Fly load threw");
                ParsekLog.Error(RewindSaveTag,
                    $"DiscardReFly: LoadGame threw rp={rpId} sess={sessionId}: {ex.GetType().Name}: {ex.Message}");
                return false;
            }
            finally
            {
                staged.Dispose();
            }
        }

        /// <summary>
        /// Writes the rewind-point game the discard just loaded into
        /// <see cref="HighLogic.CurrentGame"/> to persistent.sfs, so the scene start that reloads
        /// that file lands on the rewind point. Returns false (and logs) when the write did not
        /// happen; the caller dispatches the scene anyway, because a Discard is never refused for
        /// it (owner ruling 2026-12-22). A file another program holds is tried again for a moment
        /// first, as the plain rewind does (<c>RewindLauncher.WriteRewindGameAsPersistent</c>).
        /// </summary>
        private static bool WriteRewindPointGameAsPersistent(
            bool loadWasStubbed, string rpId, string sessionId, ConfigNode landedRouteState)
        {
            var seam = DiscardReFlyWritePersistentForTesting;
            if (seam != null)
            {
                bool ok = seam();
                ParsekLog.Info(RewindSaveTag,
                    $"DiscardReFly: rewind point game written to persistent.sfs rp={rpId} sess={sessionId} " +
                    $"ok={(ok ? "true" : "false")} (test seam)");
                return ok;
            }
            if (loadWasStubbed)
            {
                ParsekLog.Verbose(RewindSaveTag,
                    $"DiscardReFly: load was stubbed, no game to write to persistent.sfs rp={rpId} sess={sessionId}");
                return false;
            }

            try
            {
                Game game = HighLogic.CurrentGame;
                if (game == null)
                {
                    ParsekLog.Warn(RewindSaveTag,
                        $"DiscardReFly: no current game to write to persistent.sfs rp={rpId} sess={sessionId} " +
                        "- the scene will reload the session's last persistent.sfs");
                    return false;
                }
                // The live node is read from the same file, and a held file would read as one
                // without a Parsek node.
                if (!FileIOUtils.WaitUntilWritable(RewindLauncher.ResolvePersistentSavePath(), RewindSaveTag))
                {
                    ParsekLog.Warn(RewindSaveTag,
                        $"DiscardReFly: persistent.sfs is held by another program rp={rpId} sess={sessionId} " +
                        "- the scene will reload the session's last persistent.sfs");
                    return false;
                }
                // GamePersistence.SaveGame(Game, ...) copies each scenario's stored node verbatim
                // (no live OnSave), so the loaded game still carries the rewind point's PARSEK
                // node, which lacks every tree committed after the rewind point. A crash before
                // the next live save would cold-load that node and the orphan sweep would delete
                // those trees' sidecars. Carry the last live-saved PARSEK node (the one already in
                // persistent.sfs) instead: the same Parsek state this load read before the write,
                // except the stock pool reference, which stays the rewind point's own because the
                // file carries the rewind point's pools (see SpliceLiveParsekScenarioNode).
                ConfigNode liveParsekNode = ParsekScenario.TryLoadCarryForwardSourceParsekNode(out string persistentPath);
                ConfigNode targetParsekNode = FindParsekScenarioProtoNode(game);
                string spliceRefusal = SpliceLiveParsekScenarioNode(targetParsekNode, liveParsekNode);
                if (spliceRefusal != null)
                {
                    ParsekLog.Warn(RewindSaveTag,
                        $"DiscardReFly: kept the session's persistent.sfs ({spliceRefusal}, " +
                        $"path='{persistentPath ?? "<none>"}') rp={rpId} sess={sessionId} " +
                        "- the scene will reload the session's last persistent.sfs");
                    return false;
                }
                // The carried node's routes are the abandoned session's; a cold load of this file
                // needs the rewind point's own (RouteLoadReconcile.ReconcileColdLoadAfterDiscard).
                if (landedRouteState != null)
                    targetParsekNode.AddNode(landedRouteState.CreateCopy());
                string result = null;
                FileIOUtils.RetryWhileHeld(
                    last => result = GamePersistence.SaveGame(
                        game, "persistent", HighLogic.SaveFolder, SaveMode.OVERWRITE),
                    new FileIOUtils.HeldFileBudget());
                if (string.IsNullOrEmpty(result))
                {
                    ParsekLog.Warn(RewindSaveTag,
                        $"DiscardReFly: writing the rewind point game to persistent.sfs returned empty " +
                        $"rp={rpId} sess={sessionId} - the scene will reload the session's last persistent.sfs");
                    return false;
                }
                ParsekLog.Info(RewindSaveTag,
                    $"DiscardReFly: rewind point game written to persistent.sfs rp={rpId} sess={sessionId} " +
                    $"saveFolder='{HighLogic.SaveFolder ?? "<none>"}'");
                return true;
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(RewindSaveTag,
                    $"DiscardReFly: writing the rewind point game to persistent.sfs threw rp={rpId} sess={sessionId}: " +
                    $"{ex.GetType().Name}: {ex.Message} - the scene will reload the session's last persistent.sfs");
                return false;
            }
        }

        /// <summary>The stored ParsekScenario node of the current game, or null. Kept out of line so a test that never loads a game never touches HighLogic.</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static ConfigNode ReadCurrentGameParsekScenarioNode()
        {
            return FindParsekScenarioProtoNode(HighLogic.CurrentGame);
        }

        /// <summary>The stored ParsekScenario node of <paramref name="game"/>, or null.</summary>
        internal static ConfigNode FindParsekScenarioProtoNode(Game game)
        {
            List<ProtoScenarioModule> protos = game?.scenarios;
            if (protos == null)
                return null;
            for (int i = 0; i < protos.Count; i++)
            {
                ProtoScenarioModule proto = protos[i];
                if (proto != null && string.Equals(proto.moduleName, nameof(ParsekScenario), StringComparison.Ordinal))
                    return proto.GetData();
            }
            return null;
        }

        /// <summary>
        /// Pure: replaces the contents of the rewind-point game's PARSEK node
        /// (<paramref name="target"/>) with the last live-saved one (<paramref name="live"/>),
        /// except the stock pool reference (<see cref="StockPoolReference.NodeName"/>): that one
        /// describes the stock pools of the .sfs that holds it, and the written file carries the
        /// rewind point's pools, so the rewind point's own copy stays (none when it had none, so
        /// each pool starts afresh at its first patch). The live node's copy describes the pools
        /// the session last saved (a Re-Fly start writes them after its full-ledger walk lifted
        /// the committed future in), and measured against the rewind point's pools it reads that
        /// future as a loss (REFLY-DISCARD-AFTER-REWIND-LOSES-COMMITTED-FUTURE). The ledger
        /// held-through UT (<see cref="LedgerHeldWindow.ValueName"/>) stays the rewind point's own
        /// for the same reason: it says which ledger rows the written file's world already holds.
        /// So does the rescue accept deferral list (<see cref="RescueAcceptDeferrals.NodeName"/>):
        /// it names the rescues Active in the written file's world whose stranded vessel that
        /// world lacks, so the landed save's own copy stays (none when it had none) and the landed
        /// load installs it (todo RESCUE-DEFERRAL-LOST-ON-REWIND-LOAD). The landed file's rescue
        /// pickup holds are added to the session's <see cref="RewindVesselHold.NodeName"/> (by
        /// pid, the session's own hold winning): a pod released in the session after that file
        /// was written is still owed in its world, and nothing else would tell the load
        /// (<see cref="RewindVesselHold.AddLandedRescueHolds"/>). So are its holds of the other
        /// ships a saved flight uses later, the landed file's copy winning
        /// (<see cref="RewindVesselHold.AddLandedShipHolds"/>): its world was written while they were
        /// held, so it lacks them. A plain rewind's
        /// <c>RewindLauncher.WriteRewindGameAsPersistent</c> splices through here too. The
        /// <see cref="SavedAtUTStamp.Key"/> stamp stays the landed file's own when it has one: it
        /// names the clock of that file's world, and the session's later stamp would hide a gap.
        /// So do the ships of the alarms (<see cref="AlarmShipLinks.NodeName"/>): they belong to the
        /// alarm list of the written file, and <see cref="AlarmCarry"/> has just put both there.
        /// And the damaged ships (<see cref="DamagedShips.NodeName"/>): their pieces are vessels of
        /// the written file.
        /// Returns null on success, else why it refused (and leaves the target untouched).
        /// </summary>
        internal static string SpliceLiveParsekScenarioNode(ConfigNode target, ConfigNode live)
        {
            if (live == null)
                return "no live Parsek node in persistent.sfs";
            if (target == null)
                return "no Parsek node in the rewind point game";
            if (!string.Equals(live.GetValue("name"), nameof(ParsekScenario), StringComparison.Ordinal))
                return "persistent.sfs node is not ParsekScenario";
            ConfigNode rewindPointPoolReference = target.GetNode(StockPoolReference.NodeName)?.CreateCopy();
            bool liveHadPoolReference = live.HasNode(StockPoolReference.NodeName);
            double rewindPointHeldThroughUT = LedgerHeldWindow.ReadSaved(target);
            ConfigNode landedRescueDeferrals = target.GetNode(RescueAcceptDeferrals.NodeName)?.CreateCopy();
            int landedRescueDeferralCount = CountRescueDeferralValues(landedRescueDeferrals);
            int sessionRescueDeferralCount = CountRescueDeferralValues(live.GetNode(RescueAcceptDeferrals.NodeName));
            List<RewindVesselHold.Hold> landedRescueHolds = RewindVesselHold.ReadRescueHolds(target);
            List<RewindVesselHold.Hold> landedShipHolds = RewindVesselHold.ReadShipHolds(target);
            string landedSavedAtUT = target.GetValue(SavedAtUTStamp.Key);
            ConfigNode landedAlarmShips = target.GetNode(AlarmShipLinks.NodeName)?.CreateCopy();
            ConfigNode landedDamagedShips = target.GetNode(DamagedShips.NodeName)?.CreateCopy();
            target.ClearData();
            live.CopyTo(target);
            // An earlier discard's route copy describes that discard's landing, not this one's.
            target.RemoveNodes(Logistics.RouteStore.SavedRouteStateNodeName);
            if (!string.IsNullOrEmpty(landedSavedAtUT))
                target.SetValue(SavedAtUTStamp.Key, landedSavedAtUT, true);
            target.RemoveNodes(StockPoolReference.NodeName);
            if (rewindPointPoolReference != null)
                target.AddNode(rewindPointPoolReference);
            LedgerHeldWindow.WriteValue(target, rewindPointHeldThroughUT);
            target.RemoveNodes(RescueAcceptDeferrals.NodeName);
            if (landedRescueDeferrals != null)
                target.AddNode(landedRescueDeferrals);
            target.RemoveNodes(AlarmShipLinks.NodeName);
            if (landedAlarmShips != null)
                target.AddNode(landedAlarmShips);
            target.RemoveNodes(DamagedShips.NodeName);
            if (landedDamagedShips != null)
                target.AddNode(landedDamagedShips);
            string rescueLine =
                "persistent.sfs splice kept the landed save's own " + RescueAcceptDeferrals.NodeName + ": landed=" +
                landedRescueDeferralCount.ToString(System.Globalization.CultureInfo.InvariantCulture) + " session=" +
                sessionRescueDeferralCount.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                " (the list describes the world of the file that carries it; the landed load installs it)";
            if (landedRescueDeferralCount > 0 || sessionRescueDeferralCount > 0)
                ParsekLog.Info(RewindSaveTag, rescueLine);
            else
                ParsekLog.Verbose(RewindSaveTag, rescueLine);
            if (landedShipHolds.Count > 0)
            {
                int written = RewindVesselHold.AddLandedShipHolds(target, landedShipHolds);
                ParsekLog.Info(RewindSaveTag, string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "persistent.sfs splice kept the landed save's own holds of ships a saved flight uses later: " +
                    "landed={0} written={1} (its world lacks them; the load checks each against the saved flights)",
                    landedShipHolds.Count, written));
            }
            if (landedRescueHolds.Count > 0)
            {
                int addedRescueHolds = RewindVesselHold.AddLandedRescueHolds(target, landedRescueHolds);
                ParsekLog.Info(RewindSaveTag,
                    "persistent.sfs splice kept the landed save's own rescue pickup holds: landed=" +
                    landedRescueHolds.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) + " added=" +
                    addedRescueHolds.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                    " (a pod released after that save was written is still owed in its world; the load's carry " +
                    "keeps a hold whose pickup is ahead and whose pod the landed world lacks)");
            }
            ParsekLog.Info(RewindSaveTag,
                "DiscardReFly: carried the session's Parsek node, keeping the rewind point's own " +
                StockPoolReference.NodeName + " (rewindPoint=" + (rewindPointPoolReference != null ? "present" : "absent") +
                " session=" + (liveHadPoolReference ? "present" : "absent") +
                (rewindPointPoolReference != null ? "" : "; each pool starts afresh at its first patch") + ")");
            return null;
        }

        private static int CountRescueDeferralValues(ConfigNode listNode)
        {
            return listNode != null ? listNode.GetValues(RescueAcceptDeferrals.ValueName).Length : 0;
        }

        /// <summary>The clock of the game the discard loaded into <see cref="HighLogic.CurrentGame"/>,
        /// NaN when there is none.</summary>
        private static double ReadLoadedGameUT()
        {
            Game game = HighLogic.CurrentGame;
            return game?.flightState != null ? game.flightState.universalTime : double.NaN;
        }

        private static bool DispatchScene(RevertTarget target, EditorFacility facility)
        {
            var resultHook = DiscardReFlyDispatchSceneResultForTesting;
            if (resultHook != null)
                return resultHook(target, facility);

            var hook = DiscardReFlyLoadSceneForTesting;
            if (hook != null)
            {
                hook(target == RevertTarget.Prelaunch ? GameScenes.EDITOR : GameScenes.SPACECENTER,
                    facility);
                return true;
            }

            try
            {
                if (target == RevertTarget.Prelaunch)
                {
                    // Pre-set before LoadScene so EditorDriver.Awake sees the
                    // correct facility when the scene comes up. START_CLEAN
                    // (NOT LOAD_FROM_CACHE) is the right StartupBehaviour
                    // after GamePersistence.LoadGame swapped HighLogic.CurrentGame
                    // — the cached ShipConstruct is stale / from a different
                    // game. See design §6.14 / plan §Approach step 8.
                    EditorDriver.StartupBehaviour = EditorDriver.StartupBehaviours.START_CLEAN;
                    EditorDriver.editorFacility = facility;
                    HighLogic.LoadScene(GameScenes.EDITOR);
                }
                else
                {
                    HighLogic.LoadScene(GameScenes.SPACECENTER);
                }
                return true;
            }
            catch (Exception ex)
            {
                ParsekLog.Error(PatchTag,
                    $"DiscardReFly: scene dispatch threw target={target} facility={facility}: {ex.GetType().Name}: {ex.Message}");
                return false;
            }
        }

        private static void PostScreenMessage(string message)
        {
            if (string.IsNullOrEmpty(message)) return;

            var hook = ScreenMessagePostForTesting;
            if (hook != null)
            {
                try { hook(message); }
                catch (Exception ex)
                {
                    ParsekLog.Warn(PatchTag,
                        $"ScreenMessagePostForTesting threw: {ex.GetType().Name}: {ex.Message}");
                }
                return;
            }

            try
            {
                ScreenMessages.PostScreenMessage(
                    message, 5f, ScreenMessageStyle.UPPER_CENTER);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(PatchTag,
                    $"PostScreenMessage threw: {ex.GetType().Name}: {ex.Message}");
            }
        }

        // ------------------------------------------------------------------
        // Helpers
        // ------------------------------------------------------------------

        private static RewindPoint FindRewindPointById(string rewindPointId)
        {
            if (string.IsNullOrEmpty(rewindPointId)) return null;
            var scenario = ParsekScenario.Instance;
            if (ReferenceEquals(null, scenario) || scenario.RewindPoints == null)
                return null;
            List<RewindPoint> rps = scenario.RewindPoints;
            for (int i = 0; i < rps.Count; i++)
            {
                var rp = rps[i];
                if (rp == null) continue;
                if (string.Equals(rp.RewindPointId, rewindPointId, StringComparison.Ordinal))
                    return rp;
            }
            return null;
        }

        private static ChildSlot FindSlotForMarker(RewindPoint rp, ReFlySessionMarker marker)
        {
            if (rp == null || rp.ChildSlots == null || marker == null) return null;
            string originId = marker.OriginChildRecordingId;
            if (string.IsNullOrEmpty(originId)) return null;
            for (int i = 0; i < rp.ChildSlots.Count; i++)
            {
                var slot = rp.ChildSlots[i];
                if (slot == null) continue;
                if (string.Equals(slot.OriginChildRecordingId, originId, StringComparison.Ordinal))
                    return slot;
            }
            return null;
        }
    }

    /// <summary>
    /// Thin Harmony patch class targeting
    /// <see cref="FlightDriver.RevertToLaunch"/> (Esc &gt; Revert to Launch,
    /// flight-results Revert-to-Launch). Delegates to
    /// <see cref="RevertInterceptor.Prefix(RevertTarget)"/> with
    /// <see cref="RevertTarget.Launch"/>.
    /// </summary>
    [HarmonyPatch(typeof(FlightDriver), nameof(FlightDriver.RevertToLaunch))]
    internal static class RevertToLaunchInterceptor
    {
        [HarmonyPrefix]
        internal static bool Prefix() => RevertInterceptor.Prefix(RevertTarget.Launch);
    }

    /// <summary>
    /// Thin Harmony patch class targeting
    /// <see cref="FlightDriver.RevertToPrelaunch"/> (Esc &gt; Revert to VAB /
    /// Revert to SPH, flight-results equivalent). Delegates to
    /// <see cref="RevertInterceptor.Prefix(RevertTarget, EditorFacility)"/>
    /// with <see cref="RevertTarget.Prelaunch"/>, passing through the
    /// <c>facility</c> argument so the Discard Re-fly closure can drive the
    /// scene transition to the same editor the player originally clicked.
    /// </summary>
    [HarmonyPatch(typeof(FlightDriver), nameof(FlightDriver.RevertToPrelaunch))]
    internal static class RevertToPrelaunchInterceptor
    {
        [HarmonyPrefix]
        internal static bool Prefix(EditorFacility facility) =>
            RevertInterceptor.Prefix(RevertTarget.Prelaunch, facility);
    }
}
