using System;
using System.Reflection;
using HarmonyLib;

namespace Parsek
{
    /// <summary>
    /// Pre-transition merge confirmation: shows the
    /// <see cref="MergeDialog.ShowTreeDialog"/> while the player is still in
    /// flight, before <c>HighLogic.LoadScene</c> tears down the flight scene
    /// for Space Center / Tracking Station / Main Menu / Editor.
    ///
    /// <para>The Harmony Prefix on <see cref="HighLogic.LoadScene(GameScenes)"/>
    /// is a single chokepoint that catches every flight-exit path: PauseMenu's
    /// <c>saveAndExit</c> branch, PauseMenu's <c>CanRestart</c> no-save branch
    /// (direct LoadScene), and FlightResultsDialog's KSC / Menu / TS buttons
    /// (also direct LoadScene). By the time <c>HighLogic.LoadScene</c> runs,
    /// stock confirmation popups (atmosphere / throttle warning, quit-to-main
    /// confirmation) have already been confirmed by the user.</para>
    ///
    /// <para>The prefix does NOT pre-finalize the active tree before showing
    /// the dialog. Pre-finalize would call <c>recorder.ForceStop()</c>
    /// (<c>FlightRecorder.cs:11218</c>) and clear <c>activeTree</c>; if the
    /// popup is dismissed without a button click the player would be stranded
    /// in flight with a dead recorder. Instead, the dialog operates on the
    /// live <c>activeTree</c> and the button-handler wrapper inside
    /// <see cref="MergeDialog.ShowTreeDialog"/> runs preCommitFinalize ->
    /// MergeCommit/Discard -> postChoice in order, so finalize only happens
    /// when the player commits to a choice.</para>
    /// </summary>
    internal static class SceneExitInterceptor
    {
        /// <summary>
        /// One-shot bypass token: set to true by the dialog's postChoice
        /// just before re-invoking <c>HighLogic.LoadScene</c>. Consumed
        /// (with destination match check) by the next prefix entry.
        /// </summary>
        internal static bool s_AllowNextLoadScene;

        /// <summary>
        /// Paired expected-destination for the <see cref="s_AllowNextLoadScene"/>
        /// token. Mismatch on consume means a foreign LoadScene call slipped
        /// in between our set and our prefix entry; we Warn and fall through
        /// to normal handling rather than silently letting the foreign call
        /// bypass the dialog.
        ///
        /// <para><see cref="GameScenes.LOADING"/> is the "not armed"
        /// sentinel: it is never a flight-exit destination so it cannot be
        /// confused with a real armed value. If KSP adds a new flight-exit
        /// destination in a future version, audit this sentinel.</para>
        /// </summary>
        internal static GameScenes s_AllowNextLoadSceneDestination = GameScenes.LOADING;

        /// <summary>
        /// Test seam: when non-null, the prefix invokes this instead of
        /// spawning a real <see cref="MergeDialog.ShowTreeDialog"/> popup.
        /// Receives the destination scene and the dialog variant.
        /// </summary>
        internal static Action<GameScenes, DialogVariant> ShowDialogForTesting;

        /// <summary>
        /// Test seam: when non-null, the prefix invokes this instead of
        /// running <see cref="ParsekFlight.AutoDiscardIdleActiveTree"/>
        /// for the idle-on-pad fast path. Receives the reason string.
        /// </summary>
        internal static Action<string> AutoDiscardIdleForTesting;

        /// <summary>
        /// Test seam: when non-null, the no-op switch-segment fast path invokes
        /// this instead of
        /// <see cref="ParsekFlight.AutoDiscardNoOpStandaloneSwitchSegment"/>.
        /// Receives the destination scene and the live flight controller.
        /// </summary>
        internal static Action<GameScenes, ParsekFlight> AutoDiscardNoOpSwitchSegmentForTesting;

        /// <summary>
        /// Test seam: when non-null, the prefix calls this instead of
        /// <see cref="GamePersistence.SaveGame"/>. Receives the destination
        /// scene; returns true on success, false to simulate save failure.
        /// </summary>
        internal static Func<GameScenes, bool> SafeWritePersistentForTesting;

        /// <summary>
        /// Test seam: when non-null, <see cref="SafeWritePersistent"/> calls this
        /// INSIDE its try instead of the live-save step, so a unit test can make the
        /// save throw and reach the catch. Distinct from
        /// <see cref="SafeWritePersistentForTesting"/>, which replaces the whole
        /// method and therefore never enters the try at all. Null in the game: the
        /// live path is unchanged apart from one null check.
        /// </summary>
        internal static Action<GameScenes> PersistentSaveStepForTesting;

        internal enum DialogVariant
        {
            /// <summary>No dialog needed - prefix returns true.</summary>
            None,
            /// <summary>Regular merge dialog with default labels.</summary>
            RegularMerge,
            /// <summary>Re-Fly attempt-scoped dialog with Re-Fly labels.</summary>
            ReFlyAttempt,
        }

        // Stock saveAndExit calls FlightGlobals.ClearpersistentIdDictionaries
        // (internal) before SaveGame and AnalyticsUtil.LogSaveGameClosed
        // (internal) after SaveGame on MAINMENU. Both are inaccessible from
        // outside Assembly-CSharp; reflect them like the in-game test runner
        // does at RuntimeTests.cs:6566-6568.
        private static readonly MethodInfo s_FlightGlobalsClearPersistentIdDictionariesMethod =
            typeof(FlightGlobals).GetMethod("ClearpersistentIdDictionaries",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

        /// <summary>Test reset: clears all static state and seams.</summary>
        internal static void ResetTestOverrides()
        {
            s_AllowNextLoadScene = false;
            s_AllowNextLoadSceneDestination = GameScenes.LOADING;
            ShowDialogForTesting = null;
            AutoDiscardIdleForTesting = null;
            AutoDiscardNoOpSwitchSegmentForTesting = null;
            SafeWritePersistentForTesting = null;
            PersistentSaveStepForTesting = null;
            CommitWithoutDialogForTesting = null;
            SaveFileLoadIntentRealtimeForTesting = null;
            SaveFileLoadIntentFrameForTesting = null;
            VesselIdTables.ResetForTesting();
            NoSaveSceneExit.ResetForTesting();
        }

        /// <summary>
        /// Pure decision helper. Mirrors the OnLoad logic at
        /// <c>ParsekScenario.cs:1660-1723</c> so the pre-transition gate
        /// matches the existing post-load gate. Pure for unit-testability;
        /// the Prefix collects live state and passes it in.
        ///
        /// <para>Bug C overload: kept for back-compat with existing tests.
        /// New call sites should pass <c>switchSegmentActive</c> through
        /// the four-argument overload below so a pre-transition dialog
        /// fires when a switch-segment session is armed even if the live
        /// active tree has been torn down (rapid-switch races,
        /// vessel-destroyed-during-segment, etc.).</para>
        /// </summary>
        internal static DialogVariant ShouldShowDialogBeforeSceneChange(
            GameScenes destination,
            bool hasActiveTree,
            bool reFlyActive,
            bool isAutoMerge)
        {
            return ShouldShowDialogBeforeSceneChange(
                destination,
                hasActiveTree: hasActiveTree,
                reFlyActive: reFlyActive,
                switchSegmentActive: false,
                isAutoMerge: isAutoMerge);
        }

        /// <summary>
        /// Pure decision helper with the Bug C switch-segment seam (post-#876
        /// playtest 2026-05-17). When an <see cref="SwitchSegmentSession"/>
        /// is armed at scene-exit time, the dialog must fire even if the
        /// live <see cref="ParsekFlight.HasActiveTree"/> check has gone false
        /// (e.g. the focused vessel was destroyed mid-segment so
        /// <see cref="ParsekFlight"/> tore down its active tree on
        /// <see cref="GameEvents.onVesselWillDestroy"/>). Without this the
        /// post-load OnLoad commit fallback runs against the wrong pending tree.
        /// </summary>
        internal static DialogVariant ShouldShowDialogBeforeSceneChange(
            GameScenes destination,
            bool hasActiveTree,
            bool reFlyActive,
            bool switchSegmentActive,
            bool isAutoMerge)
        {
            if (!hasActiveTree && !switchSegmentActive)
                return DialogVariant.None;

            if (reFlyActive)
                return DialogVariant.ReFlyAttempt;

            if (!isAutoMerge)
                return DialogVariant.RegularMerge;

            // #88 folded: under autoMerge the silent commit is now full-fidelity
            // (spawn-at-end preserved), so landed/splashed exits to KSC/TS no longer
            // need an approval dialog — they auto-commit silently. MAINMENU still
            // shows the dialog (game unloading; no destination scene to defer a
            // commit into). See docs/dev/done/plans/silent-full-fidelity-autocommit.md.
            if (destination == GameScenes.MAINMENU)
                return DialogVariant.RegularMerge;

            return DialogVariant.None;
        }

        /// <summary>
        /// Decision helper for trees that were finalized and stashed before
        /// the player picked Space Center / Tracking Station from stock's
        /// flight-results UI. Semantics intentionally mirror the live
        /// active-tree gate above; only the source of terminal-state evidence
        /// differs.
        /// </summary>
        internal static DialogVariant ShouldShowDialogBeforeSceneChangeForPendingTree(
            GameScenes destination,
            bool hasFinalizedPendingTree,
            bool reFlyActive,
            bool isAutoMerge)
        {
            return ShouldShowDialogBeforeSceneChange(
                destination,
                hasActiveTree: hasFinalizedPendingTree,
                reFlyActive: reFlyActive,
                isAutoMerge: isAutoMerge);
        }

        /// <summary>
        /// Live-state wrapper that gathers values from
        /// <see cref="FlightGlobals"/> / <see cref="ParsekScenario"/> and
        /// dispatches to the pure helper. Used by the prefix.
        /// </summary>
        internal static DialogVariant ShouldShowDialogBeforeSceneChangeLive(
            GameScenes destination, ParsekFlight flight)
        {
            bool hasActiveTree = flight != null && flight.HasActiveTree;
            var scenario = ParsekScenario.Instance;
            bool reFlyActive =
                !object.ReferenceEquals(null, scenario)
                && scenario.ActiveReFlySessionMarker != null;
            // Bug C (post-#876 playtest 2026-05-17): include switch-segment
            // sessions in the dialog gate so a torn-down active tree (vessel
            // destroyed mid-segment, rapid-switch fallthrough, etc.) still
            // surfaces the merge decision pre-transition. Without this, the
            // deferred post-load dialog runs against whichever pending tree
            // happens to be in the slot — which can be an orphan from a
            // prior session, the exact symptom Bug A/B were rooted in.
            bool switchSegmentActive =
                !object.ReferenceEquals(null, scenario)
                && scenario.ActiveSwitchSegmentSession != null;
            bool isAutoMerge = IsAutoMergeForSceneExitLive(
                destination, "ShouldShowDialogBeforeSceneChangeLive");

            return ShouldShowDialogBeforeSceneChange(
                destination,
                hasActiveTree: hasActiveTree,
                reFlyActive: reFlyActive,
                switchSegmentActive: switchSegmentActive,
                isAutoMerge: isAutoMerge);
        }

        /// <summary>
        /// Live-state wrapper for an already-finalized pending tree. This is
        /// the post-destruction / flight-results path: the active recorder was
        /// stopped before stock asks where to go next, so the prefix must look
        /// at <see cref="PendingTreeSlot.PendingTree"/> instead of
        /// <see cref="ParsekFlight.HasActiveTree"/>.
        /// </summary>
        internal static DialogVariant ShouldShowPendingTreeDialogBeforeSceneChangeLive(
            GameScenes destination)
        {
            bool hasFinalizedPendingTree =
                PendingTreeSlot.HasPendingTree
                && PendingTreeSlot.PendingTreeStateValue == PendingTreeState.Finalized;
            var scenario = ParsekScenario.Instance;
            bool reFlyActive =
                !object.ReferenceEquals(null, scenario)
                && scenario.ActiveReFlySessionMarker != null;
            bool isAutoMerge = IsAutoMergeForSceneExitLive(
                destination, "ShouldShowPendingTreeDialogBeforeSceneChangeLive");

            return ShouldShowDialogBeforeSceneChangeForPendingTree(
                destination,
                hasFinalizedPendingTree: hasFinalizedPendingTree,
                reFlyActive: reFlyActive,
                isAutoMerge: isAutoMerge);
        }

        /// <summary>
        /// Pure: whether a scene load out of flight is a rewind's own load
        /// (<c>RecordingStore.ExecuteRewindSaveLoad</c> arms the rewind flags, writes the
        /// rewind save over persistent.sfs, then loads the Space Center). Such a load
        /// never waits on a merge dialog (owner ruling 2026-11-01): the rewind is already
        /// half done when it reaches this gate, so a dialog there strands it.
        /// </summary>
        internal static bool IsRewindSceneExit(GameScenes destination, bool isRewinding)
            => isRewinding && destination == GameScenes.SPACECENTER;

        /// <summary>
        /// Pure: the auto-merge value a scene exit acts on. A rewind's own load resolves
        /// the live recording the auto-merge way (drop a no-op, else commit silently)
        /// whatever the setting says; every other exit reads the setting.
        /// </summary>
        internal static bool ResolveSceneExitAutoMerge(bool isAutoMerge, bool rewindSceneExit)
            => isAutoMerge || rewindSceneExit;

        /// <summary>
        /// Live wrapper of <see cref="ResolveSceneExitAutoMerge"/>, read by the
        /// LoadScene prefix and by <c>ParsekFlight.FinalizeTreeOnSceneChange</c> for
        /// the same exit. Logs when the rewind forces auto-merge over the setting.
        /// </summary>
        internal static bool IsAutoMergeForSceneExitLive(GameScenes destination, string site)
        {
            bool isAutoMerge = ParsekScenario.IsAutoMerge;
            bool rewindSceneExit = IsRewindSceneExit(destination, RewindContext.IsRewinding);
            if (rewindSceneExit && !isAutoMerge)
            {
                ParsekLog.Info("SceneExit",
                    $"{site}: rewind scene load dest={destination} - resolving the live " +
                    "recording as auto-merge (setting is off); a rewind never waits on a merge dialog");
            }
            return ResolveSceneExitAutoMerge(isAutoMerge, rewindSceneExit);
        }

        /// <summary>
        /// Pure: a main-menu exit that would show the plain merge dialog commits without it
        /// under auto-merge (owner ruling 2026-11-01: leaving flight commits). The game unloads
        /// on that load, so there is no destination scene to commit in; the prefix runs the
        /// dialog's Merge itself and persists before letting the load through. A Re-Fly
        /// (<see cref="DialogVariant.ReFlyAttempt"/>) keeps its dialog, and so does a merge
        /// journal still finishing (its dialog offers Merge only).
        /// </summary>
        internal static bool ShouldCommitMainMenuExitWithoutDialog(
            GameScenes destination, DialogVariant variant, bool isAutoMerge, bool mergeJournalActive)
        {
            return destination == GameScenes.MAINMENU
                && variant == DialogVariant.RegularMerge
                && isAutoMerge
                && !mergeJournalActive;
        }

        /// <summary>
        /// Pure: the switch-segment session branch (an armed session with no live tree)
        /// follows auto-merge like every other exit instead of always asking. A live Re-Fly
        /// keeps the dialog.
        /// </summary>
        internal static bool ShouldSessionExitFollowAutoMerge(bool isAutoMerge, bool reFlyActive)
            => isAutoMerge && !reFlyActive;

        /// <summary>Test seam for the commit the main-menu exit runs in place of the dialog.</summary>
        internal static Func<Action, string, MergeDialog.PreTransitionOutcome> CommitWithoutDialogForTesting;

        /// <summary>
        /// Live: commit a main-menu exit without the dialog when
        /// <see cref="ShouldCommitMainMenuExitWithoutDialog"/> holds. Returns the prefix's
        /// return value when it handled the exit (true: committed and persisted, let the
        /// load through; false: the save failed, the load is blocked), or null when the
        /// caller must show the dialog (not applicable, or the commit refused / threw).
        /// </summary>
        internal static bool? TryCommitMainMenuExitWithoutDialog(
            GameScenes destination, DialogVariant variant, Action preCommitFinalize, string branch)
        {
            var scenario = ParsekScenario.Instance;
            bool journalActive = !object.ReferenceEquals(null, scenario)
                && scenario.ActiveMergeJournal != null;
            bool isAutoMerge = IsAutoMergeForSceneExitLive(destination, "TryCommitMainMenuExitWithoutDialog");
            if (!ShouldCommitMainMenuExitWithoutDialog(destination, variant, isAutoMerge, journalActive))
                return null;

            ParsekLog.Info("SceneExit",
                $"LoadScene prefix: main-menu exit under auto-merge branch={branch} - committing " +
                "without the merge dialog (leaving flight commits)");
            MergeDialog.PreTransitionOutcome outcome = CommitWithoutDialogForTesting != null
                ? CommitWithoutDialogForTesting(preCommitFinalize, branch)
                : MergeDialog.CommitPreTransitionWithoutDialog(preCommitFinalize, "MainMenuExit:" + branch);
            if (outcome == MergeDialog.PreTransitionOutcome.Completed
                || outcome == MergeDialog.PreTransitionOutcome.NoPendingTree)
            {
                ParsekLog.Info("SceneExit",
                    $"LoadScene prefix: main-menu exit committed without the dialog branch={branch} " +
                    $"outcome={outcome}");
                return SafeWritePersistent(destination);
            }

            ParsekLog.Warn("SceneExit",
                $"LoadScene prefix: main-menu exit commit did not complete branch={branch} " +
                $"outcome={outcome} - falling back to the merge dialog");
            return null;
        }

        /// <summary>
        /// Live: when this load is stock's quit without saving (<see cref="NoSaveSceneExit"/>)
        /// and <see cref="NoSaveSceneExit.ShouldFollowTheSave"/> holds, the flight since the
        /// last save is dropped with the world: no merge dialog, no commit, no persistent.sfs
        /// write. The scene-exit finalize stashes the live tree instead of committing it, and
        /// for the Space Center and the Tracking Station the save-file load intent makes the
        /// destination's reload of persistent.sfs a Cold load, so Parsek rebuilds from the save
        /// as stock does (the main menu unloads the game; the next game's load is cold anyway).
        /// Returns true when it handled the exit (the prefix lets the load through).
        /// </summary>
        internal static bool TryFollowTheSaveOnNoSaveExit(GameScenes destination)
        {
            if (!NoSaveSceneExit.ConsumeAtLoadScene(destination))
                return false;

            var scenario = ParsekScenario.Instance;
            bool hasScenario = !object.ReferenceEquals(null, scenario);
            bool reFlyActive = hasScenario && scenario.ActiveReFlySessionMarker != null;
            bool journalActive = hasScenario && scenario.ActiveMergeJournal != null;
            bool rewinding = RewindContext.IsRewinding;
            if (!NoSaveSceneExit.ShouldFollowTheSave(
                    destination, noSaveExit: true, rewinding, reFlyActive, journalActive))
            {
                ParsekLog.Info("SceneExit",
                    $"LoadScene prefix: quit without saving dest={destination} keeps the usual exit " +
                    $"handling (rewinding={rewinding} reFlyActive={reFlyActive} mergeJournalActive={journalActive})");
                return false;
            }

            ArmFollowTheSave(destination, "quit without saving");
            var flight = ParsekFlight.Instance;
            bool liveTree = flight != null && flight.HasActiveTree;
            ParsekLog.Info("SceneExit",
                $"LoadScene prefix: quit without saving dest={destination} - following the save: the " +
                $"flight since the last save is dropped with the world (liveTree={liveTree} " +
                $"pendingTree={PendingTreeSlot.HasPendingTree}); no merge dialog, no commit, no persistent write");
            return true;
        }

        internal static void ArmFollowTheSave(GameScenes destination, string cause)
        {
            NoSaveSceneExit.Arm(destination);
            if (destination != GameScenes.MAINMENU)
            {
                SaveFileLoadIntent.Arm(double.NaN, "FLIGHT (" + cause + ")",
                    SaveFileLoadIntentRealtime(), SaveFileLoadIntentFrame());
            }
        }

        /// <summary>Test seams for the clock the save-file load intent is armed with.</summary>
        internal static Func<double> SaveFileLoadIntentRealtimeForTesting;
        internal static Func<int> SaveFileLoadIntentFrameForTesting;

        private static double SaveFileLoadIntentRealtime()
            => SaveFileLoadIntentRealtimeForTesting != null
                ? SaveFileLoadIntentRealtimeForTesting()
                : UnityRealtimeSinceStartup();

        private static int SaveFileLoadIntentFrame()
            => SaveFileLoadIntentFrameForTesting != null
                ? SaveFileLoadIntentFrameForTesting()
                : UnityFrameCount();

        // The Unity clock reads stay out of the seam bodies: the .NET Framework JIT refuses a
        // method whose body calls a Unity ECall outside Unity (SecurityException), so each seam
        // must JIT without one.
        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static double UnityRealtimeSinceStartup() => UnityEngine.Time.realtimeSinceStartup;

        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static int UnityFrameCount() => UnityEngine.Time.frameCount;

        /// <summary>
        /// Bug C helper: resolve the in-memory <see cref="RecordingTree"/>
        /// that owns the given <paramref name="session"/>, scanning the
        /// pending slot, the active tree, and the committed-trees list in
        /// that priority order. Returns null when the session's TreeId
        /// resolves to no live tree (degenerate state — the caller falls
        /// back to the normal pending-tree dialog path with a Warn log).
        ///
        /// <para>Priority order: Pending (sealed-but-not-yet-committed) →
        /// Active (live activeTree on <see cref="ParsekFlight"/>, including
        /// clone-restore wrappers) → Committed (terminal storage). The active
        /// slot wins over committed when an in-FLIGHT clone-restore is
        /// mid-flight, ensuring the segment-bearing clone is dialog-ed
        /// instead of the original committed tree. Invariant: no live
        /// <see cref="SwitchSegmentSession"/> should ever share its TreeId
        /// with a non-clone committed tree.</para>
        ///
        /// <para>M3 (PR #876 round-5 review): now delegates to
        /// <see cref="RecordingStore.TryResolveTreeById"/> — the canonical
        /// resolver shared with
        /// <see cref="MergeDialog.ShowPreSwitchDecisionDialog"/>. The two
        /// callers used to walk the same slots with diverging logic; the
        /// helper keeps them in lockstep so a future refactor cannot
        /// recreate the inconsistency.</para>
        /// </summary>
        internal static RecordingTree TryResolveSessionTreeForDialog(SwitchSegmentSession session)
        {
            if (session == null || string.IsNullOrEmpty(session.TreeId))
                return null;

            RecordingStore.TryResolveTreeById(
                session.TreeId,
                out RecordingTree tree,
                out _);
            return tree;
        }

        /// <summary>
        /// Idle-on-pad fast path. Detects via
        /// <see cref="ParsekFlight.IsActiveTreeIdleOnPad"/> and, if idle,
        /// tears down the live recorder / activeTree via
        /// <see cref="ParsekFlight.AutoDiscardIdleActiveTree"/> (which also
        /// clears any armed <see cref="SwitchSegmentSession"/>). On return-true
        /// the caller re-saves persistent.sfs so the torn-down state survives;
        /// stock LoadScene then proceeds with no active tree;
        /// OnSceneChangeRequested no-ops; destination scene loads with no
        /// pending tree, so the OnLoad idle-on-pad branch
        /// (<c>ParsekScenario.cs:1682-1689</c>) does not fire.
        ///
        /// <para>S4.1-IDLE-DISCARD: REFUSES while a re-fly session marker or a
        /// merge journal is live. A live
        /// <see cref="ParsekScenario.ActiveReFlySessionMarker"/> is exactly what
        /// makes step (4) of the prefix return
        /// <see cref="DialogVariant.ReFlyAttempt"/> and therefore what lets
        /// control reach this method at all; tearing the tree down here left a
        /// valid live marker with no tree, no dialog and no conclusion (the
        /// OnLoad <see cref="LoadTimeSweep"/> then validates that marker fine
        /// and spares its provisional forever). On refusal control falls through
        /// to step (6), which shows the ReFlyAttempt dialog - the designed
        /// conclusion path (Commit tolerates an unflown provisional via
        /// <c>AppendRelations outcome=refused-unflown-provisional</c>; Discard
        /// clears the marker via
        /// <see cref="MergeDialog.TryDiscardActiveReFlyAttempt"/>). Mirrors the
        /// sibling <see cref="ParsekFlight.TryEvaluateActiveSwitchSegmentNoOp"/>
        /// guards (<c>refly-active</c> / <c>merge-journal-active</c>).</para>
        ///
        /// <para>The guards run FIRST, before the flight / active-tree /
        /// idle-on-pad checks: production always calls this with a live flight
        /// holding an active tree (the prefix gates on that before step 5), so
        /// guard-first is production-equivalent, it avoids the pointless
        /// recorder flush inside the MUTATING
        /// <see cref="ParsekFlight.IsActiveTreeIdleOnPad"/>, and it makes the
        /// refusal behaviorally testable without a live
        /// <see cref="ParsekFlight"/>.</para>
        /// </summary>
        internal static bool TryAutoDiscardIdleActiveTree(
            GameScenes destination, ParsekFlight flight)
        {
            var scenario = ParsekScenario.Instance;
            if (!object.ReferenceEquals(null, scenario))
            {
                var marker = scenario.ActiveReFlySessionMarker;
                if (marker != null)
                {
                    ParsekLog.Info("SceneExit",
                        "TryAutoDiscardIdleActiveTree: refusing - refly-active " +
                        $"sess={marker.SessionId ?? "<no-id>"} dest={destination} - " +
                        "falling through to conclusion dialog");
                    return false;
                }
                var journal = scenario.ActiveMergeJournal;
                if (journal != null)
                {
                    ParsekLog.Info("SceneExit",
                        "TryAutoDiscardIdleActiveTree: refusing - merge-journal-active " +
                        $"journal={journal.JournalId ?? "<no-id>"} dest={destination} - " +
                        "falling through to conclusion dialog");
                    return false;
                }
            }

            if (flight == null || !flight.HasActiveTree) return false;
            if (PendingRecoveryKeepsLiveTree(
                    flight.ActiveTreeForDisplay, destination, "idle-on-pad"))
                return false;
            if (!flight.IsActiveTreeIdleOnPad()) return false;

            string reason = $"scene-exit idle-on-pad auto-discard dest={destination}";
            ParsekLog.Info("SceneExit",
                $"TryAutoDiscardIdleActiveTree: idle detected dest={destination} - " +
                "tearing down live tree without finalize/stash");

            if (AutoDiscardIdleForTesting != null)
            {
                AutoDiscardIdleForTesting(reason);
            }
            else
            {
                using (SettledSceneNotices.SceneChangeFollows())
                    flight.AutoDiscardIdleActiveTree(reason);
            }
            return true;
        }

        /// <summary>
        /// Shared guard of the three LoadScene-prefix auto-discard fast paths: true when
        /// an armed <see cref="InFlightRecoveryRequest"/> must keep
        /// <paramref name="liveTree"/> (a committed-restore clone holding the recovered
        /// launch's tip) for the scene-exit finalize that stamps it Recovered. The fast
        /// paths run before that finalize, so a discard here would lose the recovery and
        /// let the committed tip spawn the recovered vessel again.
        /// </summary>
        private static bool IsSwitchSegmentSessionArmed()
        {
            var scenario = ParsekScenario.Instance;
            return !object.ReferenceEquals(null, scenario)
                && scenario.ActiveSwitchSegmentSession != null;
        }

        internal static bool PendingRecoveryKeepsLiveTree(
            RecordingTree liveTree, GameScenes destination, string fastPath)
        {
            if (liveTree == null || InFlightRecoveryRequest.Armed == null) return false;
            return InFlightRecoveryRequest.KeepsCommittedRestoreClone(
                liveTree,
                CommittedTreeRestoreAttempt.IsCommittedTreeRestoreAttemptTree(liveTree.Id),
                destination,
                fastPath);
        }

        /// <summary>
        /// No-op resumed-segment fast path. When the armed
        /// <see cref="SwitchSegmentSession"/>'s segment (Tracking-Station Fly /
        /// KSC marker Fly / map Switch-To) changed nothing meaningful, drops it
        /// here so a boring segment that just prolongs the ghost state is not
        /// committed. Mirrors <see cref="TryAutoDiscardIdleActiveTree"/>: on
        /// return-true the caller re-saves persistent.sfs and lets the transition
        /// proceed with no active tree.
        ///
        /// <para>Disposition handling: <see cref="SwitchSegmentDisposition.Standalone"/>
        /// tears down the whole throwaway tree
        /// (<see cref="ParsekFlight.AutoDiscardNoOpStandaloneSwitchSegment"/>).
        /// <see cref="SwitchSegmentDisposition.CommittedRestoreClone"/> tears down
        /// the live clone and reverts to the committed original
        /// (<see cref="ParsekFlight.DiscardActiveSwitchSegmentAttemptRevertingLiveClone"/>)
        /// — the committed mission is preserved, the boring resume dropped, no
        /// dialog. <see cref="SwitchSegmentDisposition.BgMemberOrMixed"/> is
        /// DEFERRED (return false → normal commit path) because the rest of the
        /// live tree must still commit.</para>
        /// </summary>
        internal static bool TryAutoDiscardNoOpSwitchSegment(
            GameScenes destination, ParsekFlight flight)
        {
            if (flight == null) return false;
            // Only an armed session reaches this discard; without one the evaluator
            // refuses on its own (no-session) and the 3.6 path owns the resume.
            if (IsSwitchSegmentSessionArmed()
                && PendingRecoveryKeepsLiveTree(
                    flight.ActiveTreeForDisplay, destination, "noop-switch-segment"))
                return false;
            if (!flight.TryEvaluateActiveSwitchSegmentNoOp(
                    out string reason, out SwitchSegmentDisposition disposition))
            {
                return false;
            }

            if (disposition != SwitchSegmentDisposition.Standalone
                && disposition != SwitchSegmentDisposition.CommittedRestoreClone)
            {
                ParsekLog.Info("SceneExit",
                    $"TryAutoDiscardNoOpSwitchSegment: no-op detected but disposition=" +
                    $"{disposition} is deferred at scene exit dest={destination} - " +
                    "falling through to normal commit");
                return false;
            }

            string discardReason =
                $"scene-exit no-op switch-segment auto-discard dest={destination}";
            ParsekLog.Info("SceneExit",
                $"TryAutoDiscardNoOpSwitchSegment: no-op switch segment ({disposition}) " +
                $"detected dest={destination} - discarding without commit");

            if (AutoDiscardNoOpSwitchSegmentForTesting != null)
            {
                AutoDiscardNoOpSwitchSegmentForTesting(destination, flight);
            }
            else if (disposition == SwitchSegmentDisposition.CommittedRestoreClone)
            {
                // Revert to the committed original (which stays in committedTrees,
                // copy-on-write); the boring resume segment + the clone are dropped.
                flight.DiscardActiveSwitchSegmentAttemptRevertingLiveClone(
                    reason: discardReason,
                    screenMessage: "Recording discarded - vessel unchanged after switch",
                    ledgerRecalcReason: "noop-switch-segment-discard-revert-clone",
                    out _);
            }
            else
            {
                flight.AutoDiscardNoOpStandaloneSwitchSegment(discardReason);
            }
            return true;
        }

        /// <summary>
        /// No-op fast path for the NO-SESSION committed-restore resume (you Fly /
        /// Switch-To a vessel from a committed mission via a scene reload; OnLoad
        /// resumes the committed tree in-place without arming a
        /// <see cref="SwitchSegmentSession"/>). If the resume tail changed
        /// nothing, reverts the clone to the committed original (which survives in
        /// committedTrees) so a do-nothing revisit of a tracked mission is dropped
        /// silently at scene exit instead of prompting / committing. Runs after
        /// the session-based <see cref="TryAutoDiscardNoOpSwitchSegment"/>.
        /// </summary>
        internal static bool TryAutoDiscardNoOpNoSessionCommittedResume(
            GameScenes destination, ParsekFlight flight)
        {
            if (flight == null) return false;
            if (!IsSwitchSegmentSessionArmed()
                && PendingRecoveryKeepsLiveTree(
                    flight.ActiveTreeForDisplay, destination, "noop-no-session-resume"))
                return false;
            if (!flight.TryEvaluateNoSessionCommittedResumeNoOp(out string reason))
                return false;

            string discardReason =
                $"scene-exit no-op no-session committed-resume revert dest={destination}";
            ParsekLog.Info("SceneExit",
                $"TryAutoDiscardNoOpNoSessionCommittedResume: no-op committed-restore resume " +
                $"detected dest={destination} - reverting to committed original");

            // Wrap the teardown: this runs in the HighLogic.LoadScene Harmony
            // prefix, so a throw must not escape and abort the transition.
            try
            {
                if (AutoDiscardNoOpSwitchSegmentForTesting != null)
                    AutoDiscardNoOpSwitchSegmentForTesting(destination, flight);
                else
                    flight.AutoDiscardNoOpNoSessionCommittedResume(discardReason);
                return true;
            }
            catch (Exception ex)
            {
                ParsekLog.Error("SceneExit",
                    $"TryAutoDiscardNoOpNoSessionCommittedResume teardown threw " +
                    $"{ex.GetType().Name}: {ex.Message} - falling through to normal commit");
                return false;
            }
        }

        /// <summary>
        /// True when a stock revert is in flight: its own GameBackup is already in
        /// persistent.sfs for the destination scene to reload. Revert to Launch goes
        /// FLIGHT to FLIGHT and never reaches the scene-exit writes; Revert to VAB / SPH does.
        /// </summary>
        internal static bool ShouldSkipPersistentWriteForPendingRevert(
            RevertKind pendingKind, GameScenes destination)
        {
            return pendingKind != RevertKind.None && destination != GameScenes.MAINMENU;
        }

        /// <summary>
        /// Pre-LoadScene save: persist Parsek's mutations. For paths where
        /// stock <c>saveAndExit</c> already saved (PauseMenu paths), our
        /// re-save runs after our mutations on top of stock's earlier save.
        /// For paths where stock did NOT save (PauseMenu CanRestart no-save,
        /// FlightResultsDialog direct LoadScene), our save is the only
        /// source. Mirrors the full stock saveAndExit prep
        /// (<c>onSceneConfirmExit</c> fire +
        /// <c>ClearpersistentIdDictionaries</c> + <c>SaveGame</c> +
        /// MAINMENU analytics) so paths that bypassed stock prep get the
        /// same prep here.
        ///
        /// <para>Returns false ONLY for MAINMENU on save throw (hard-block
        /// the transition; no later save will run before unload). Other
        /// destinations log Warn and continue (the destination scene's own
        /// save cycle eventually persists).</para>
        /// </summary>
        internal static bool SafeWritePersistent(GameScenes destination)
        {
            return SafeWritePersistent(destination, out _);
        }

        /// <summary>
        /// The same write, for a caller that must know whether persistent.sfs now holds the scene
        /// being left: <paramref name="written"/> is false when the save threw or stock refused it,
        /// and when it was skipped because the file holds a rewind's or a revert's game. The return
        /// value alone does not say so: it is true after a failed save for every destination but
        /// MAINMENU.
        /// </summary>
        internal static bool SafeWritePersistent(GameScenes destination, out bool written)
        {
            written = false;
            if (SafeWritePersistentForTesting != null)
            {
                written = SafeWritePersistentForTesting(destination);
                return written;
            }

            if (RewindContext.IsRewinding && RewindContext.RewindGameWrittenToPersistent)
            {
                // A rewind already wrote its own game to persistent.sfs for the scene start to
                // reload; saving the scene being left would put the old world back.
                ParsekLog.Info("SceneExit",
                    $"SafeWritePersistent: skipped dest={destination} - a rewind wrote its game to persistent.sfs");
                return true;
            }

            if (ShouldSkipPersistentWriteForPendingRevert(RevertDetector.PendingKind, destination))
            {
                // Stock FlightDriver.RevertToPrelaunch wrote PreLaunchState to persistent.sfs
                // just before it called LoadScene(EDITOR), and EditorDriver.Start reloads that
                // file; saving the flight game here would put the reverted flight back.
                ParsekLog.Info("SceneExit",
                    $"SafeWritePersistent: skipped dest={destination} - a stock revert " +
                    $"({RevertDetector.PendingKind}) wrote its state to persistent.sfs");
                return true;
            }

            try
            {
                if (HighLogic.CurrentGame != null)
                    GameEvents.onSceneConfirmExit.Fire(HighLogic.CurrentGame.startScene);

                // Stock saveAndExit calls FlightGlobals.ClearpersistentIdDictionaries
                // before SaveGame to null stale pid pointers. ProtoVessel.Save
                // and friends resolve live Part references through these
                // dictionaries; entries pointing at soon-to-be-destroyed
                // GameObjects could leak into the saved scenario module
                // state. Method is internal to Assembly-CSharp so we
                // reflect it (RuntimeTests.cs:6566 already does the same
                // for stock-fidelity test runs).
                if (s_FlightGlobalsClearPersistentIdDictionariesMethod != null)
                {
                    try
                    {
                        s_FlightGlobalsClearPersistentIdDictionariesMethod.Invoke(null, null);
                    }
                    catch (TargetInvocationException tex)
                    {
                        ParsekLog.Warn("SceneExit",
                            $"FlightGlobals.ClearpersistentIdDictionaries (reflected) threw " +
                            $"{tex.InnerException?.GetType().Name ?? tex.GetType().Name}: " +
                            $"{tex.InnerException?.Message ?? tex.Message}; continuing");
                    }
                    catch (Exception rex)
                    {
                        ParsekLog.Warn("SceneExit",
                            $"FlightGlobals.ClearpersistentIdDictionaries reflection invoke threw " +
                            $"{rex.GetType().Name}: {rex.Message}; continuing");
                    }
                }
                else
                {
                    ParsekLog.Warn("SceneExit",
                        "FlightGlobals.ClearpersistentIdDictionaries reflection unavailable - " +
                        "stale pid mappings may persist into saved scenario state");
                }

                if (PersistentSaveStepForTesting != null)
                {
                    PersistentSaveStepForTesting(destination);
                    written = true;
                    ParsekLog.Info("SceneExit",
                        $"SafeWritePersistent: persistent.sfs written dest={destination}");
                    return true;
                }
                if (HighLogic.CurrentGame == null)
                {
                    ParsekLog.Warn("SceneExit",
                        "SafeWritePersistent: HighLogic.CurrentGame is null - skipping save");
                    return true;
                }
                string savedAs = GamePersistence.SaveGame(
                    HighLogic.CurrentGame.Updated(),
                    "persistent",
                    HighLogic.SaveFolder,
                    SaveMode.OVERWRITE);
                written = !string.IsNullOrEmpty(savedAs);
                if (written)
                    ParsekLog.Info("SceneExit",
                        $"SafeWritePersistent: persistent.sfs written dest={destination}");
                else
                    ParsekLog.Warn("SceneExit",
                        $"SafeWritePersistent: stock wrote no persistent.sfs dest={destination}");
                return true;
            }
            catch (Exception ex)
            {
                if (destination == GameScenes.MAINMENU)
                {
                    ParsekLog.Error("SceneExit",
                        $"SafeWritePersistent threw {ex.GetType().Name}: {ex.Message} " +
                        $"dest={destination} - hard-blocking transition");
                    ShowSaveFailedPopup();
                    return false;
                }
                ParsekLog.Warn("SceneExit",
                    $"SafeWritePersistent threw {ex.GetType().Name}: {ex.Message} " +
                    $"dest={destination} - continuing transition (destination scene's " +
                    "save cycle will eventually persist)");
                return true;
            }
        }

        /// <summary>
        /// The save of a flight that is left for the Space Center without stock's pause menu
        /// (<c>WarpToTimeController.LeaveFlightForWarp</c>): whether persistent.sfs now holds it.
        /// When not, the caller stays in flight, so KSP's id tables, emptied for the save, are
        /// filled again.
        /// </summary>
        internal static bool TryWritePersistentToLeaveFlight()
        {
            SafeWritePersistent(GameScenes.SPACECENTER, out bool written);
            if (!written)
                VesselIdTables.Refill("save-failed");
            return written;
        }

        // INTERNAL, not private, for exactly one automation reader: `UiAction op=raise
        // popup=savefailed` calls it so the GUI census has a picture of this dialog. The
        // alternative was reflection from the seam, which would have made the method
        // silently un-renameable. No production caller changes and no new player-facing
        // surface: the only other call site is still the failed-save path above.
        internal static void ShowSaveFailedPopup()
        {
            try
            {
                PopupDialog.SpawnPopupDialog(
                    new UnityEngine.Vector2(0.5f, 0.5f),
                    new UnityEngine.Vector2(0.5f, 0.5f),
                    new MultiOptionDialog(
                        "ParsekSceneExitSaveFailed",
                        "Could not save before quitting to main menu. " +
                        "Try again, or quit to Space Center first.",
                        "Save failed",
                        HighLogic.UISkin,
                        new DialogGUIButton("OK", () => { }, dismissOnSelect: true)),
                    persistAcrossScenes: false,
                    HighLogic.UISkin);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("SceneExit",
                    $"ShowSaveFailedPopup: SpawnPopupDialog threw " +
                    $"{ex.GetType().Name}: {ex.Message}; player gets no UI feedback");
            }
        }

        /// <summary>
        /// Builds the postChoice closure invoked after the dialog's
        /// preCommitFinalize + MergeCommit/Discard. Persists state and
        /// re-invokes <c>HighLogic.LoadScene</c> with the bypass token set.
        ///
        /// <para>Token-set ordering: <see cref="SafeWritePersistent"/>
        /// fires <c>onSceneConfirmExit</c> BEFORE we set the bypass token.
        /// A foreign listener that synchronously calls
        /// <c>HighLogic.LoadScene</c> from its handler would hit our
        /// prefix without the token armed. By the time postChoice runs,
        /// <c>MergeCommit</c> / <c>MergeDiscard</c> already cleared
        /// <c>activeTree</c> + <c>pendingTree</c>, so the prefix's gate
        /// sees <c>HasActiveTree == false</c> and lets the foreign call
        /// through (no dialog re-prompt). Acceptable fallback.</para>
        /// </summary>
        internal static Action BuildPostChoice(GameScenes destination)
        {
            return () => RunPostChoice(destination, HighLogic.LoadScene);
        }

        /// <summary>
        /// The body of the postChoice closure, with the scene load taken as a
        /// delegate so it can run without a live HighLogic. Same guard, same
        /// order of side effects as the closure it was lifted out of: persist
        /// first and return on failure, then arm the one-shot bypass token and
        /// its destination, then re-enter the scene load.
        /// </summary>
        internal static void RunPostChoice(GameScenes destination, Action<GameScenes> loadScene)
        {
            if (!SafeWritePersistent(destination))
            {
                VesselIdTables.Refill("save-failed");
                RevertInterceptor.CloseLeftoverPauseMenu("Scene exit save failed", null);
                return;
            }
            s_AllowNextLoadScene = true;
            s_AllowNextLoadSceneDestination = destination;
            loadScene(destination);
        }

        /// <summary>
        /// Whether the prefix would ask Merge / Discard before a load of
        /// <paramref name="destination"/> that is about to be asked for, read without changing
        /// anything (<c>SeamlessPatches</c>). Where a no-op visit would be dropped without a
        /// question this can still say yes.
        /// </summary>
        internal static bool WouldAskBeforeExit(GameScenes destination)
        {
            if (HighLogic.LoadedScene != GameScenes.FLIGHT
                || (destination != GameScenes.SPACECENTER && destination != GameScenes.TRACKSTATION
                    && destination != GameScenes.MAINMENU && destination != GameScenes.EDITOR)
                || PendingTreeSlot.IsNextTreeSceneExitCommitSuppressionArmed)
                return false;

            var scenario = ParsekScenario.Instance;
            bool hasScenario = !object.ReferenceEquals(null, scenario);
            bool reFlyActive = hasScenario && scenario.ActiveReFlySessionMarker != null;
            bool journalActive = hasScenario && scenario.ActiveMergeJournal != null;
            if (NoSaveSceneExit.ShouldFollowTheSave(destination, NoSaveSceneExit.IsNoted(),
                    RewindContext.IsRewinding, reFlyActive, journalActive))
                return false;

            var flight = ParsekFlight.Instance;
            bool isAutoMerge = IsAutoMergeForSceneExitLive(destination, "WouldAskBeforeExit");
            DialogVariant variant;
            if (flight != null && flight.HasActiveTree)
            {
                variant = ShouldShowDialogBeforeSceneChangeLive(destination, flight);
            }
            else
            {
                SwitchSegmentSession session = hasScenario ? scenario.ActiveSwitchSegmentSession : null;
                if (session != null && !IsRewindSceneExit(destination, RewindContext.IsRewinding)
                    && !ShouldSessionExitFollowAutoMerge(isAutoMerge, reFlyActive)
                    && TryResolveSessionTreeForDialog(session) != null)
                    return true;
                variant = ShouldShowPendingTreeDialogBeforeSceneChangeLive(destination);
            }
            return variant != DialogVariant.None
                && !ShouldCommitMainMenuExitWithoutDialog(destination, variant, isAutoMerge, journalActive);
        }

        /// <summary>
        /// Pure: whether a scene load leaves the flight running with KSP's id tables emptied.
        /// The pause menu's exits clear them just before the load, on the promise that the scene
        /// is about to go; a load that is refused in FLIGHT breaks that promise.
        /// </summary>
        internal static bool ShouldRefillVesselIdTables(bool loadRan, GameScenes loadedScene)
            => !loadRan && loadedScene == GameScenes.FLIGHT;
    }

    /// <summary>
    /// Harmony Prefix on <see cref="HighLogic.LoadScene(GameScenes)"/>.
    /// Filtered to flight-exit transitions; runs after any other mod
    /// prefix (HarmonyPriority.Last) so we only block when everyone else
    /// allowed it, and the gate takes no one-shot permission for a load another
    /// mod holds back. The priority sits on the method: the installed Harmony
    /// (2.2.1) ignores one on the patch class.
    /// </summary>
    [HarmonyPatch(typeof(HighLogic), nameof(HighLogic.LoadScene), new[] { typeof(GameScenes) })]
    internal static class HighLogic_LoadScene_Patch
    {
        [HarmonyPrefix]
        [HarmonyPriority(Priority.Last)]
        internal static bool Prefix(GameScenes scene)
        {
            // S9 game-mode gate: no Merge / Discard interception in a mission / scenario game.
            if (ParsekGameModeGate.CheckInert("HighLogic_LoadScene_Patch.Prefix")) return true;
            bool runs = AllowsLoad(scene);
            if (!runs) NoSaveSceneExit.NoteOwnRefusal();
            return runs;
        }

        private static bool AllowsLoad(GameScenes scene)
        {
            // (0) Mission Rewatch (design-mission-rewatch.md 6.1): every scene change passes
            //     here, from every scene. In the visit a load other than the rewatch's own would
            //     load the rewound save with the session still running, so it is refused and the
            //     visit leaves instead (the folder put back first); while the save could not be
            //     put back nothing loads. Before the token step, so no foreign load can use it.
            if (!RewatchHooks.CallAllowSceneLoad(scene.ToString()))
                return false;
            // (1) one-shot self-bypass token: our own dialog callback
            //     re-invoked LoadScene. Includes a destination check so
            //     a stray foreign LoadScene between our callback's set
            //     and prefix's consume cannot silently steal the token.
            if (SceneExitInterceptor.s_AllowNextLoadScene)
            {
                var expected = SceneExitInterceptor.s_AllowNextLoadSceneDestination;
                SceneExitInterceptor.s_AllowNextLoadScene = false;
                SceneExitInterceptor.s_AllowNextLoadSceneDestination = GameScenes.LOADING;
                if (expected == scene)
                {
                    ParsekLog.Verbose("SceneExit",
                        $"LoadScene prefix: bypassing via s_AllowNextLoadScene dest={scene}");
                    return true;
                }
                ParsekLog.Warn("SceneExit",
                    $"LoadScene prefix: token consumed for unexpected dest={scene} " +
                    $"(expected {expected}); falling through to normal handling");
                // Fall through intentionally: a foreign caller stole our
                // token. The player's Merge/Discard choice still applies
                // to the CURRENT scene-exit attempt - re-evaluate the
                // dialog gate against `scene`. Do NOT return-true here -
                // that would let the foreign transition skip the merge
                // confirmation.
            }

            // (2) cheap filter - only intercept exits from FLIGHT to a
            //     flight-exit destination. dest == FLIGHT (quickload,
            //     RewindInvoker, vessel switch) passes through.
            if (HighLogic.LoadedScene != GameScenes.FLIGHT) return true;
            if (scene != GameScenes.SPACECENTER
                && scene != GameScenes.TRACKSTATION
                && scene != GameScenes.MAINMENU
                && scene != GameScenes.EDITOR)
            {
                return true;
            }

            // (3) PEEK existing Discard-Re-Fly suppression. If
            //     RevertInterceptor armed ArmNextTreeSceneExitCommitSuppression,
            //     this transition is already owned by Discard Re-Fly - get
            //     out of the way without consuming the flag
            //     (FinalizeTreeOnSceneChange consumes it at
            //     ParsekFlight.cs:2734).
            if (PendingTreeSlot.IsNextTreeSceneExitCommitSuppressionArmed)
            {
                ParsekLog.Info("SceneExit",
                    $"LoadScene prefix: bypassing - existing tree-scene-exit-commit " +
                    $"suppression armed (Discard Re-Fly path) dest={scene}");
                return true;
            }

            // (3.2) stock quit without saving: the recording follows the save (owner ruling
            //     2026-11-01). Runs before every path below that persists, so nothing writes
            //     the world stock chose not to save.
            if (SceneExitInterceptor.TryFollowTheSaveOnNoSaveExit(scene))
                return true;

            var flight = ParsekFlight.Instance;

            // (3.5) no-op resumed-segment fast path. If the armed switch-segment
            //     session's segment (Fly / Switch-To) changed nothing meaningful,
            //     drop it here (mirrors the idle-on-pad fast path) so a boring
            //     segment that only prolongs the ghost state is not committed.
            //     Standalone tears down the throwaway tree; CommittedRestoreClone
            //     reverts to the committed original (which survives in
            //     committedTrees); only BgMemberOrMixed defers. Runs BEFORE the
            //     HasActiveTree routing check so that check is taken on
            //     post-discard state (the teardown nulls activeTree).
            //     All three fast paths (3.5, 3.6, 5) run BEFORE the scene-exit
            //     finalize that applies an in-flight Recover, so each keeps a
            //     committed-restore clone holding the recovered launch's tip
            //     (PendingRecoveryKeepsLiveTree).
            if (flight != null
                && SceneExitInterceptor.TryAutoDiscardNoOpSwitchSegment(scene, flight))
            {
                if (!SceneExitInterceptor.SafeWritePersistent(scene))
                    return false;   // MAINMENU save failed: hard-block
                return true;
            }

            // (3.6) no-op NO-SESSION committed-restore resume: revisiting a
            //     tracked mission (resumed via ResumeCommittedActiveRecording, no
            //     session) and leaving without changing anything reverts the clone
            //     to the committed original. Closes the MAINMENU / scene-exit gap
            //     where the session-based check above sees no session.
            if (flight != null
                && SceneExitInterceptor.TryAutoDiscardNoOpNoSessionCommittedResume(scene, flight))
            {
                if (!SceneExitInterceptor.SafeWritePersistent(scene))
                    return false;   // MAINMENU save failed: hard-block
                return true;
            }

            if (flight == null || !flight.HasActiveTree)
            {
                // Bug C (post-#876 playtest 2026-05-17): an armed
                // SwitchSegmentSession with no live active tree means the
                // session's tree is in a non-active slot — pending tree,
                // saved-pending-during-active-restore, or already committed
                // (the recorder having been torn down by an
                // OnVesselWillDestroy seam mid-segment). Route the dialog
                // to the SESSION'S tree rather than blindly grabbing
                // PendingTreeSlot.PendingTree, which can be an unrelated
                // orphan from a prior switch in the same FLIGHT scene
                // (this was the wrong-tree symptom that surfaced as Bug A).
                var scenarioForSession = ParsekScenario.Instance;
                var session = scenarioForSession?.ActiveSwitchSegmentSession;
                if (session != null
                    && SceneExitInterceptor.IsRewindSceneExit(scene, RewindContext.IsRewinding))
                {
                    // A rewind's own load never asks (owner ruling 2026-11-01). The
                    // session's segment lies in the future the rewind leaves, so the
                    // session is cleared; a tree it pointed at stays where it is (a
                    // committed tree stays committed; a pending tree, which CanRewind
                    // refuses anyway, takes the pending-tree path below as auto-merge).
                    ParsekLog.Info("SceneExit",
                        $"LoadScene prefix: rewind scene load with switch-segment session " +
                        $"sessionId={session.SessionId:D} tree={session.TreeId ?? "<null>"} and no " +
                        $"live tree - clearing the session, no dialog dest={scene}");
                    scenarioForSession.ClearSwitchSegmentSession("rewind-scene-exit");
                    session = null;
                }
                if (session != null
                    && SceneExitInterceptor.ShouldSessionExitFollowAutoMerge(
                        SceneExitInterceptor.IsAutoMergeForSceneExitLive(scene, "LoadScene prefix session branch"),
                        scenarioForSession.ActiveReFlySessionMarker != null))
                {
                    // Leaving flight commits (owner ruling 2026-11-01). A pending session tree
                    // takes the pending-tree path below (committed at the destination, or here
                    // for the main menu; MergeCommit clears the session). A tree already
                    // committed has nothing left to decide, so the session is cleared.
                    bool sessionTreeIsPending = PendingTreeSlot.HasPendingTree
                        && string.Equals(PendingTreeSlot.PendingTree?.Id, session.TreeId, StringComparison.Ordinal);
                    if (sessionTreeIsPending)
                    {
                        ParsekLog.Info("SceneExit",
                            $"LoadScene prefix: switch-segment session sessionId={session.SessionId:D} " +
                            $"tree={session.TreeId ?? "<null>"} is the pending tree - following auto-merge, " +
                            $"no dialog dest={scene}");
                    }
                    else
                    {
                        ParsekLog.Info("SceneExit",
                            $"LoadScene prefix: switch-segment session sessionId={session.SessionId:D} " +
                            $"tree={session.TreeId ?? "<null>"} has no pending tree - following auto-merge, " +
                            $"clearing the session, no dialog dest={scene}");
                        scenarioForSession.ClearSwitchSegmentSession("scene-exit-auto-merge");
                    }
                    session = null;
                }
                if (session != null)
                {
                    RecordingTree sessionTree =
                        SceneExitInterceptor.TryResolveSessionTreeForDialog(session);
                    if (sessionTree != null)
                    {
                        if (SceneExitInterceptor.ShowDialogForTesting != null)
                        {
                            SceneExitInterceptor.ShowDialogForTesting(
                                scene, SceneExitInterceptor.DialogVariant.RegularMerge);
                            return false;
                        }

                        ParsekLog.Info("SceneExit",
                            $"LoadScene prefix: showing pre-transition dialog for " +
                            $"switch-segment session tree '{sessionTree.TreeName ?? "<unnamed>"}' " +
                            $"sessionId={session.SessionId:D} dest={scene}");

                        MergeDialog.ShowTreeDialog(
                            sessionTree,
                            labels: MergeDialog.MergeDialogButtonLabels.Default,
                            preCommitFinalize: () => { },
                            postChoice: SceneExitInterceptor.BuildPostChoice(scene));

                        return false;
                    }
                    ParsekLog.Warn("SceneExit",
                        $"LoadScene prefix: switch-segment session armed but tree " +
                        $"id={session.TreeId ?? "<null>"} resolves to no in-memory tree " +
                        $"sessionId={session.SessionId:D} - falling back to pending-tree branch");
                }

                var pendingVariant =
                    SceneExitInterceptor.ShouldShowPendingTreeDialogBeforeSceneChangeLive(scene);
                if (pendingVariant == SceneExitInterceptor.DialogVariant.None)
                    return true;

                bool? pendingCommitted = SceneExitInterceptor.TryCommitMainMenuExitWithoutDialog(
                    scene, pendingVariant, preCommitFinalize: null, branch: "pending-tree");
                if (pendingCommitted.HasValue)
                    return pendingCommitted.Value;

                if (SceneExitInterceptor.ShowDialogForTesting != null)
                {
                    SceneExitInterceptor.ShowDialogForTesting(scene, pendingVariant);
                    return false;
                }

                var pendingLabels = pendingVariant == SceneExitInterceptor.DialogVariant.ReFlyAttempt
                    ? MergeDialog.MergeDialogButtonLabels.ReFlyAttempt
                    : MergeDialog.MergeDialogButtonLabels.Default;

                ParsekLog.Info("SceneExit",
                    $"LoadScene prefix: showing pre-transition dialog for finalized pending tree " +
                    $"'{PendingTreeSlot.PendingTree?.TreeName ?? "<null>"}' dest={scene}");

                MergeDialog.ShowTreeDialog(
                    PendingTreeSlot.PendingTree,
                    labels: pendingLabels,
                    preCommitFinalize: () => { },
                    postChoice: SceneExitInterceptor.BuildPostChoice(scene));

                return false;
            }

            // (4) decision matrix on LIVE state.
            var variant = SceneExitInterceptor.ShouldShowDialogBeforeSceneChangeLive(
                scene, flight);
            if (variant == SceneExitInterceptor.DialogVariant.None)
                return true;

            // (5) idle-on-pad auto-discard fast path. Both detects AND
            //     mutates: tears down activeTree / recorder /
            //     backgroundRecorder (and clears any armed switch-segment
            //     session) so OnSceneChangeRequested sees nothing to finalize.
            if (SceneExitInterceptor.TryAutoDiscardIdleActiveTree(scene, flight))
            {
                // The pre-exit OnSave (stock saveAndExit, which runs before
                // this prefix) already persisted the now-discarded active tree
                // plus any armed switch-segment session into persistent.sfs.
                // Re-save so the torn-down state is what survives; otherwise a
                // dangling session resurfaces as a deferred merge dialog on the
                // next load. Mirrors BuildPostChoice's post-Discard
                // SafeWritePersistent (the dialog path already re-saves here;
                // the idle fast path historically skipped it).
                if (!SceneExitInterceptor.SafeWritePersistent(scene))
                    return false;   // MAINMENU save failed: hard-block
                return true;
            }

            // (5.5) main-menu exit under auto-merge: run the dialog's Merge without the
            //     dialog, persist, and let the load through. The game unloads on this load,
            //     so the commit cannot wait for a destination scene.
            bool? liveCommitted = SceneExitInterceptor.TryCommitMainMenuExitWithoutDialog(
                scene, variant, () => flight.FinalizeTreeOnSceneChangeForCallback(scene), branch: "live-tree");
            if (liveCommitted.HasValue)
                return liveCommitted.Value;
            if (!flight.HasActiveTree)
            {
                // The attempt above finalized the live tree and then refused or threw: ask
                // about what it left in the pending slot, or persist and go when nothing is left.
                if (!PendingTreeSlot.HasPendingTree)
                {
                    ParsekLog.Warn("SceneExit",
                        $"LoadScene prefix: main-menu exit left no live or pending tree dest={scene} - " +
                        "persisting and letting the load through");
                    return SceneExitInterceptor.SafeWritePersistent(scene);
                }
                if (SceneExitInterceptor.ShowDialogForTesting != null)
                {
                    SceneExitInterceptor.ShowDialogForTesting(scene, variant);
                    return false;
                }
                MergeDialog.ShowTreeDialog(
                    PendingTreeSlot.PendingTree,
                    labels: MergeDialog.MergeDialogButtonLabels.Default,
                    preCommitFinalize: () => { },
                    postChoice: SceneExitInterceptor.BuildPostChoice(scene));
                return false;
            }

            // (6) show dialog on the live activeTree. ShowTreeDialog's
            //     button-handler wrapper runs preCommitFinalize ->
            //     MergeCommit/MergeDiscard -> postChoice in order.
            if (SceneExitInterceptor.ShowDialogForTesting != null)
            {
                SceneExitInterceptor.ShowDialogForTesting(scene, variant);
                return false;
            }

            var labels = variant == SceneExitInterceptor.DialogVariant.ReFlyAttempt
                ? MergeDialog.MergeDialogButtonLabels.ReFlyAttempt
                : MergeDialog.MergeDialogButtonLabels.Default;

            MergeDialog.ShowTreeDialog(
                flight.ActiveTreeForDisplay,
                labels: labels,
                preCommitFinalize: () => flight.FinalizeTreeOnSceneChangeForCallback(scene),
                postChoice: SceneExitInterceptor.BuildPostChoice(scene));

            return false;   // block stock LoadScene; dialog drives it
        }
    }

    /// <summary>
    /// Learns whether a <see cref="HighLogic.LoadScene(GameScenes)"/> ran or was refused by any
    /// prefix (the dialog above, a failed save, another mod). Its own patch with a priority below
    /// Last (on the methods, see the class above), so its prefix comes after every refusal (not
    /// -1, which Harmony reads as "not set" and so as Normal), and the answer goes to the postfix
    /// through <c>__state</c>: the installed
    /// Harmony (2.2.1) hands <c>__runOriginal</c> to prefixes only and gives a postfix a constant
    /// false. A prefix Harmony skips leaves <c>__state</c> false, which is "did not run" too.
    /// </summary>
    [HarmonyPatch(typeof(HighLogic), nameof(HighLogic.LoadScene), new[] { typeof(GameScenes) })]
    internal static class HighLogic_LoadScene_Outcome_Patch
    {
        [HarmonyPrefix]
        [HarmonyPriority(Priority.Last - 100)]
        internal static void Prefix(bool __runOriginal, out bool __state)
        {
            __state = __runOriginal;
        }

        /// <summary>
        /// On a refusal in flight the id tables stock cleared are refilled. A load that ran is told
        /// to the Fly click waiting for one (nothing waits in an inert game: no click arms there).
        /// </summary>
        [HarmonyPostfix]
        [HarmonyPriority(Priority.Last - 100)]
        internal static void Postfix(GameScenes scene, bool __state)
        {
            if (__state)
            {
                StockActionIntentLoadTie.NoteSceneLoadStarted(scene);
                NoSaveSceneExit.NoteLoadStarted();
            }
            else
            {
                StockActionIntentLoadTie.NoteSceneLoadRefused(scene);
                NoSaveSceneExit.NoteLoadRefused(scene);
            }
            if (!SceneExitInterceptor.ShouldRefillVesselIdTables(__state, HighLogic.LoadedScene)) return;
            if (ParsekGameModeGate.CheckInert("HighLogic_LoadScene_Outcome_Patch.Postfix")) return;
            VesselIdTables.Refill("scene-load-refused dest=" + scene);
        }
    }
}
